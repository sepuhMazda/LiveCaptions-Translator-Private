using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.Utils;
using Wpf.Ui.Controls;
using PasswordBox = Wpf.Ui.Controls.PasswordBox;

namespace LiveCaptionsTranslator.utils
{
    /// <summary>
    /// Enables native WPF touch panning (preserving WPF-UI's template and making empty gutters hit-testable)
    /// plus pointer drag-to-scroll with inertia for stylus/pen, promoted touch, and mouse-emulating 75"+ IFPs.
    /// </summary>
    internal static class TouchScrollHelper
    {
        internal const double DragThreshold = 10.0;
        private const double MinInertiaVelocity = 80.0;
        private const double StopInertiaVelocity = 20.0;
        private const double MaxVelocity = 4500.0;
        private const double InertiaDecayPerSecond = 0.004;
        private const double MaxPauseBeforeLiftSec = 0.08;

        // shortcut: approximate row height for item-scrolling containers without VirtualizingPanel.ScrollUnit=Pixel, refine if a taller item-scrolling list is added.
        private const double FallbackItemHeight = 32.0;

        private static readonly ConditionalWeakTable<ScrollViewer, DragState> States = new();
        private static int _registered;

        private sealed class DragState
        {
            public bool Pending;
            public bool IsDragging;
            public bool NativeManipulationActive;
            public Point Start;
            public double AnchorY;
            public double AnchorOffset;
            public double LastY;
            public long LastTimestamp;
            public double Velocity;
            public double Scale = 1.0;
            public DispatcherTimer? InertiaTimer;
        }

        public static void Register()
        {
            if (Interlocked.Exchange(ref _registered, 1) != 0)
                return;

            EventManager.RegisterClassHandler(typeof(ScrollViewer), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));
            EventManager.RegisterClassHandler(typeof(ScrollViewer), FrameworkElement.UnloadedEvent, new RoutedEventHandler(OnUnloaded));
            EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.ManipulationDeltaEvent, new EventHandler<ManipulationDeltaEventArgs>(OnManipulationDelta), handledEventsToo: true);
            EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.ManipulationCompletedEvent, new EventHandler<ManipulationCompletedEventArgs>(OnManipulationCompleted), handledEventsToo: true);
            EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.ManipulationBoundaryFeedbackEvent, new EventHandler<ManipulationBoundaryFeedbackEventArgs>(OnManipulationBoundaryFeedback));
            EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnPreviewMouseLeftButtonDown));
            EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseMoveEvent, new MouseEventHandler(OnPreviewMouseMove));
            EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnPreviewMouseLeftButtonUp));
            EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.LostMouseCaptureEvent, new MouseEventHandler(OnLostMouseCapture));
            EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnPreviewMouseWheel));
        }

        internal static void ConfigureScrollViewer(ScrollViewer sv)
        {
            if (IsIgnoredScrollViewer(sv))
                return;

            if (sv.PanningMode == PanningMode.None && sv.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled)
            {
                sv.PanningMode = sv.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled
                    ? PanningMode.VerticalOnly
                    : PanningMode.VerticalFirst;
            }

            // WPF-UI's default ScrollViewer template omits a root Grid Background, leaving side gutters un-hittable.
            if (sv.Background == null)
                sv.Background = Brushes.Transparent;
            if (VisualTreeHelper.GetChildrenCount(sv) > 0 &&
                VisualTreeHelper.GetChild(sv, 0) is Grid rootGrid &&
                rootGrid.Background == null)
            {
                rootGrid.Background = Brushes.Transparent;
            }
        }

        internal static bool ShouldAllowPointerDrag(DisplayProfile profile, bool hasStylusDevice, long messageExtraInfo) =>
            profile == DisplayProfile.InteractiveTv ||
            hasStylusDevice ||
            unchecked(((ulong)messageExtraInfo) & 0xFFFFFF00UL) == 0xFF515700UL;

        internal static bool ShouldStartDrag(double dx, double dy) =>
            Math.Abs(dy) >= DragThreshold && Math.Abs(dy) > Math.Abs(dx);

        internal static double ComputeNextOffset(double anchorOffset, double deltaY, double scale, double scrollableHeight) =>
            Math.Clamp(anchorOffset - deltaY * scale, 0.0, Math.Max(0.0, scrollableHeight));

        private static bool IsIgnoredScrollViewer(ScrollViewer sv) =>
            sv.Name == "PART_ContentHost" ||
            (sv is DynamicScrollViewer &&
             VisualTreeHelper.GetParent(sv) is FrameworkElement { Name: "PART_NavigationViewContentPresenter" });

        private static bool IsScrollable(ScrollViewer sv) =>
            !IsIgnoredScrollViewer(sv) &&
            sv.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled &&
            sv.ScrollableHeight > 0.5;

        private static double GetScrollScale(ScrollViewer sv)
        {
            if (!sv.CanContentScroll)
                return 1.0;
            if (sv.TemplatedParent is DependencyObject tp &&
                VirtualizingPanel.GetScrollUnit(tp) == ScrollUnit.Pixel)
                return 1.0;
            return 1.0 / FallbackItemHeight;
        }

        private static void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is ScrollViewer sv)
                ConfigureScrollViewer(sv);
        }

        private static void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is ScrollViewer sv && States.TryGetValue(sv, out var state))
            {
                state.NativeManipulationActive = false;
                CancelDrag(sv, state);
                StopInertia(state);
            }
        }

        private static void OnManipulationDelta(object? sender, ManipulationDeltaEventArgs e)
        {
            if (sender is not ScrollViewer sv || IsIgnoredScrollViewer(sv))
                return;
            if (Math.Abs(e.DeltaManipulation.Translation.Y) <= 0.5)
                return;

            var state = States.GetOrCreateValue(sv);
            state.NativeManipulationActive = true;
            CancelDrag(sv, state);
            StopInertia(state);
        }

        private static void OnManipulationCompleted(object? sender, ManipulationCompletedEventArgs e)
        {
            if (sender is ScrollViewer sv && States.TryGetValue(sv, out var state))
                state.NativeManipulationActive = false;
        }

        private static void OnManipulationBoundaryFeedback(object? sender, ManipulationBoundaryFeedbackEventArgs e) =>
            e.Handled = true;

        private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ScrollViewer sv || !IsScrollable(sv))
                return;

            var state = States.GetOrCreateValue(sv);
            StopInertia(state);

            long extraInfo = WindowsAPI.GetMessageExtraInfo().ToInt64();
            bool hasStylus = e.StylusDevice != null;
            bool isTouchMsg = hasStylus || unchecked(((ulong)extraInfo) & 0xFFFFFF00UL) == 0xFF515700UL;
            if (!isTouchMsg)
                state.NativeManipulationActive = false;

            var profile = Translator.Setting?.DisplayProfile ?? DisplayProfile.Desktop;
            if (state.NativeManipulationActive || !ShouldAllowPointerDrag(profile, hasStylus, extraInfo))
                return;

            if (e.OriginalSource is not DependencyObject source)
                return;
            if (!ReferenceEquals(FindNearestScrollable(source), sv) || StartsOnExcludedControl(source, sv))
                return;

            var pos = e.GetPosition(sv);
            state.Pending = true;
            state.IsDragging = false;
            state.Start = pos;
            state.AnchorY = pos.Y;
            state.AnchorOffset = sv.VerticalOffset;
            state.LastY = pos.Y;
            state.LastTimestamp = Stopwatch.GetTimestamp();
            state.Velocity = 0.0;
            state.Scale = GetScrollScale(sv);
        }

        private static void OnPreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (sender is not ScrollViewer sv || !States.TryGetValue(sv, out var state) || (!state.Pending && !state.IsDragging))
                return;

            if (e.LeftButton != MouseButtonState.Pressed || state.NativeManipulationActive)
            {
                CancelDrag(sv, state);
                return;
            }

            var pos = e.GetPosition(sv);
            if (!state.IsDragging)
            {
                if (!ShouldStartDrag(pos.X - state.Start.X, pos.Y - state.Start.Y))
                    return;
                if (!sv.CaptureMouse())
                {
                    state.Pending = false;
                    return;
                }

                // Re-anchor at threshold crossing so content glides immediately without a 10 DIP jump.
                state.IsDragging = true;
                state.AnchorY = pos.Y;
                state.AnchorOffset = sv.VerticalOffset;
                state.LastY = pos.Y;
                state.LastTimestamp = Stopwatch.GetTimestamp();
                state.Velocity = 0.0;
                e.Handled = true;
                return;
            }

            double next = ComputeNextOffset(state.AnchorOffset, pos.Y - state.AnchorY, state.Scale, sv.ScrollableHeight);
            sv.ScrollToVerticalOffset(next);

            long now = Stopwatch.GetTimestamp();
            double dt = (now - state.LastTimestamp) / (double)Stopwatch.Frequency;
            if (dt > 0.002 && dt < 0.2)
            {
                double instant = Math.Clamp((pos.Y - state.LastY) / dt, -MaxVelocity, MaxVelocity);
                state.Velocity = state.Velocity * 0.4 + instant * 0.6;
            }
            else if (dt >= 0.2)
            {
                state.Velocity = 0.0;
            }
            state.LastY = pos.Y;
            state.LastTimestamp = now;
            e.Handled = true;
        }

        private static void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ScrollViewer sv || !States.TryGetValue(sv, out var state))
                return;

            bool wasDragging = state.IsDragging;
            state.Pending = false;
            state.IsDragging = false;
            if (wasDragging)
            {
                if (sv.IsMouseCaptured)
                    sv.ReleaseMouseCapture();
                e.Handled = true;

                double idleSec = (Stopwatch.GetTimestamp() - state.LastTimestamp) / (double)Stopwatch.Frequency;
                if (idleSec < MaxPauseBeforeLiftSec && Math.Abs(state.Velocity) > MinInertiaVelocity && sv.ScrollableHeight > 0.5)
                    StartInertia(sv, state);
            }
        }

        private static void OnLostMouseCapture(object sender, MouseEventArgs e)
        {
            if (sender is ScrollViewer sv && States.TryGetValue(sv, out var state) && state.IsDragging)
            {
                state.Pending = false;
                state.IsDragging = false;
            }
        }

        private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is ScrollViewer sv && States.TryGetValue(sv, out var state))
                StopInertia(state);
        }

        private static void StartInertia(ScrollViewer sv, DragState state)
        {
            StopInertia(state);
            state.LastTimestamp = Stopwatch.GetTimestamp();
            var timer = new DispatcherTimer(DispatcherPriority.Render, sv.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            timer.Tick += (_, _) =>
            {
                if (!sv.IsLoaded || sv.ScrollableHeight <= 0.5)
                {
                    StopInertia(state);
                    return;
                }

                long now = Stopwatch.GetTimestamp();
                double dt = Math.Clamp((now - state.LastTimestamp) / (double)Stopwatch.Frequency, 0.001, 0.05);
                state.LastTimestamp = now;

                double raw = sv.VerticalOffset - state.Velocity * dt * state.Scale;
                double clamped = Math.Clamp(raw, 0.0, sv.ScrollableHeight);
                sv.ScrollToVerticalOffset(clamped);
                state.Velocity *= Math.Pow(InertiaDecayPerSecond, dt);

                if (Math.Abs(state.Velocity) < StopInertiaVelocity || Math.Abs(clamped - raw) > 0.5)
                    StopInertia(state);
            };
            state.InertiaTimer = timer;
            timer.Start();
        }

        private static void StopInertia(DragState state)
        {
            state.InertiaTimer?.Stop();
            state.InertiaTimer = null;
        }

        private static void CancelDrag(ScrollViewer sv, DragState state)
        {
            bool wasDragging = state.IsDragging;
            state.Pending = false;
            state.IsDragging = false;
            if (wasDragging && sv.IsMouseCaptured)
                sv.ReleaseMouseCapture();
        }

        private static ScrollViewer? FindNearestScrollable(DependencyObject source)
        {
            for (var cur = source; cur != null; cur = GetParent(cur))
            {
                if (cur is ScrollViewer sv && IsScrollable(sv))
                    return sv;
            }
            return null;
        }

        private static bool StartsOnExcludedControl(DependencyObject source, ScrollViewer boundary)
        {
            for (var cur = source; cur != null && !ReferenceEquals(cur, boundary); cur = GetParent(cur))
            {
                if (cur is ScrollBar or Thumb or RepeatButton or Slider or TextBoxBase or PasswordBox
                    or ComboBox or ComboBoxItem or NumberBox or ToggleSwitch or DataGridColumnHeader or Hyperlink)
                {
                    return true;
                }
            }
            return false;
        }

        private static DependencyObject? GetParent(DependencyObject element) =>
            element is Visual or Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
    }
}
