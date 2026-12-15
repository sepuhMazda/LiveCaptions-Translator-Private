using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator
{
    public partial class PresentationWindow : Window
    {
        private readonly DispatcherTimer hideControlsTimer;
        private MonitorInfoModel? activeMonitor;
        private bool _isFitting;
        private bool _fitPending;
        private double _baseActiveFontSize = 64;
        private double _lastFittedHeight = -1;

        public sealed record SplitTvLine(string Text, bool IsActive);

        public ObservableCollection<ConversationEntry> VisibleEntries { get; } = new();
        public ObservableCollection<SplitTvLine> SplitLeftEntries { get; } = new();
        public ObservableCollection<SplitTvLine> SplitRightEntries { get; } = new();

        public PresentationWindow()
        {
            InitializeComponent();
            TvFeedItems.ItemsSource = VisibleEntries;
            TvSplitLeftItems.ItemsSource = SplitLeftEntries;
            TvSplitRightItems.ItemsSource = SplitRightEntries;

            hideControlsTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2.5)
            };
            hideControlsTimer.Tick += (_, _) =>
            {
                if (MiniToolbar.IsMouseOver)
                    return;
                MiniToolbar.Visibility = Visibility.Collapsed;
                Cursor = Cursors.None;
                hideControlsTimer.Stop();
            };

            Loaded += OnLoaded;
            Closed += OnClosed;

            activeMonitor = MonitorManager.MoveWindowToMonitorFullscreen(
                this, Translator.Setting?.TvWindow.TargetMonitorDevice);
            ApplyTvSettings();
            SyncVisibleEntries();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (Translator.Caption != null)
                Translator.Caption.SessionFeed.CollectionChanged += SessionFeed_CollectionChanged;
            if (Translator.Setting?.TvWindow != null)
                Translator.Setting.TvWindow.PropertyChanged += TvWindow_PropertyChanged;
            if (Translator.Setting?.TwoWay != null)
                Translator.Setting.TwoWay.PropertyChanged += TwoWay_PropertyChanged;

            SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
            ResetAutoHideTimer();
            FitToViewport();
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            hideControlsTimer.Stop();
            if (Translator.Caption != null)
                Translator.Caption.SessionFeed.CollectionChanged -= SessionFeed_CollectionChanged;
            if (Translator.Setting?.TvWindow != null)
                Translator.Setting.TvWindow.PropertyChanged -= TvWindow_PropertyChanged;
            if (Translator.Setting?.TwoWay != null)
                Translator.Setting.TwoWay.PropertyChanged -= TwoWay_PropertyChanged;

            SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
        }

        private void SystemEvents_DisplaySettingsChanged(object? sender, EventArgs e)
        {
            Dispatcher.InvokeAsync(() =>
            {
                activeMonitor = MonitorManager.MoveWindowToMonitorFullscreen(
                    this, Translator.Setting?.TvWindow.TargetMonitorDevice);
                ApplyTvSettings();
            });
        }

        private void SessionFeed_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            Dispatcher.InvokeAsync(SyncVisibleEntries);
        }

        private void TwoWay_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(TwoWaySetting.Enabled) or nameof(TwoWaySetting.LanguageA) or nameof(TwoWaySetting.LanguageB))
                Dispatcher.InvokeAsync(ApplyTvSettings);
        }

        private void TvWindow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (e.PropertyName == nameof(TvWindowState.TargetMonitorDevice))
                    activeMonitor = MonitorManager.MoveWindowToMonitorFullscreen(
                        this, Translator.Setting?.TvWindow.TargetMonitorDevice);
                if (e.PropertyName is nameof(TvWindowState.MaxHistoryItems) or nameof(TvWindowState.TwoWayLayout))
                    SyncVisibleEntries();

                ApplyTvSettings();
            });
        }

        public void SyncVisibleEntries()
        {
            VisibleEntries.Clear();
            SplitLeftEntries.Clear();
            SplitRightEntries.Clear();

            var feed = Translator.Caption?.SessionFeed;
            if (feed == null || feed.Count == 0)
            {
                EmptyStateText.Visibility = Visibility.Visible;
                return;
            }

            EmptyStateText.Visibility = Visibility.Collapsed;
            int maxItems = Math.Max(1, Translator.Setting?.TvWindow.MaxHistoryItems ?? 4);
            int start = Math.Max(0, feed.Count - maxItems);
            for (int i = start; i < feed.Count; i++)
            {
                var entry = feed[i];
                VisibleEntries.Add(entry);

                // Left column always shows Language B (e.g. Indonesian); Right column always shows Language A (e.g. Chinese).
                string leftText = entry.SpeakerSide == SpeakerSide.SpeakerB ? entry.SourceText : entry.TranslatedText;
                string rightText = entry.SpeakerSide == SpeakerSide.SpeakerB ? entry.TranslatedText : entry.SourceText;
                SplitLeftEntries.Add(new SplitTvLine(leftText, entry.IsActive));
                SplitRightEntries.Add(new SplitTvLine(rightText, entry.IsActive));
            }

            if (IsSplitTwoWayActive())
            {
                Dispatcher.InvokeAsync(() =>
                {
                    TvSplitLeftScroll.ScrollToEnd();
                    TvSplitRightScroll.ScrollToEnd();
                }, DispatcherPriority.Loaded);
            }
            else
            {
                FitToViewport();
            }
        }

        private bool IsSplitTwoWayActive() =>
            Translator.Setting?.TwoWay.Enabled == true &&
            Translator.Setting.TvWindow.TwoWayLayout == TvTwoWayLayoutMode.SplitBilingual5050;

        public void ApplyTvSettings()
        {
            var tv = Translator.Setting?.TvWindow;
            if (tv == null)
                return;

            var (bgHex, activeHex, historyHex, sourceHex, accentHex, speakerBHex) = tv.Theme switch
            {
                TvTheme.DeepNavy => ("#071324", "#F8FAFC", "#64748B", "#FBBF24", "#38BDF8", "#FBBF24"),
                TvTheme.HighContrastGold => ("#000000", "#FFE600", "#857A3A", "#E2E8F0", "#FFE600", "#38BDF8"),
                _ => ("#000000", "#FFFFFF", "#6B7280", "#38BDF8", "#38BDF8", "#FBBF24"),
            };

            Resources["TvBackgroundBrush"] = CreateFrozenBrush(bgHex);
            Resources["TvActiveTextBrush"] = CreateFrozenBrush(activeHex);
            Resources["TvHistoryTextBrush"] = CreateFrozenBrush(historyHex);
            Resources["TvSourceTextBrush"] = CreateFrozenBrush(sourceHex);
            Resources["TvAccentBrush"] = CreateFrozenBrush(accentHex);
            Resources["TvSpeakerBBrush"] = CreateFrozenBrush(speakerBHex);

            var twoWay = Translator.Setting?.TwoWay;
            bool twoWayEnabled = twoWay?.Enabled == true;
            bool splitActive = IsSplitTwoWayActive();
            ToggleTvLayoutButton.Visibility = twoWayEnabled ? Visibility.Visible : Visibility.Collapsed;
            TvScrollViewer.Visibility = splitActive ? Visibility.Collapsed : Visibility.Visible;
            TvSplitGrid.Visibility = splitActive ? Visibility.Visible : Visibility.Collapsed;

            if (twoWay != null)
            {
                TvSplitLeftHeader.Text = $"{ConversationEntry.FormatShortLanguageTag(twoWay.LanguageB)} ({twoWay.LanguageB})";
                TvSplitRightHeader.Text = $"{ConversationEntry.FormatShortLanguageTag(twoWay.LanguageA)} ({twoWay.LanguageA})";
            }

            int baseSize = Math.Clamp(tv.FontSize, 32, StyleConsts.MAX_TV_FONT_SIZE);
            double scale = (tv.AutoScale4K && activeMonitor != null)
                ? Math.Clamp(activeMonitor.HeightDip / 1080.0, 1.0, 1.6)
                : 1.0;

            _baseActiveFontSize = Math.Round(baseSize * scale);
            Resources["TvSourceVisibility"] = tv.ShowSourceText ? Visibility.Visible : Visibility.Collapsed;
            ApplyFontResources(_baseActiveFontSize);

            // Re-sync so history items that fit at a smaller font size are restored cleanly.
            if (IsLoaded)
                SyncVisibleEntries();
        }

        private void ApplyFontResources(double activeSize)
        {
            Resources["TvActiveFontSize"] = activeSize;
            Resources["TvHistoryFontSize"] = Math.Max(20.0, Math.Round(activeSize * 0.78));
            Resources["TvSourceFontSize"] = Math.Max(16.0, Math.Round(activeSize * 0.58));
            Resources["TvSplitActiveFontSize"] = Math.Max(24.0, Math.Round(activeSize * 0.78));
            Resources["TvSplitHistoryFontSize"] = Math.Max(18.0, Math.Round(activeSize * 0.56));
        }

        private void TvLayout_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_isFitting || _fitPending)
                return;
            if (ReferenceEquals(sender, TvScrollViewer) || Math.Abs(TvFeedItems.ActualHeight - _lastFittedHeight) > 1)
            {
                _fitPending = true;
                Dispatcher.InvokeAsync(FitToViewport, DispatcherPriority.Loaded);
            }
        }

        private void FitToViewport()
        {
            _fitPending = false;
            if (_isFitting || VisibleEntries.Count == 0 || !IsLoaded)
                return;

            double viewportH = TvScrollViewer.ViewportHeight;
            double viewportW = TvScrollViewer.ViewportWidth;
            if (viewportH <= 0 || viewportW <= 0)
                return;

            _isFitting = true;
            try
            {
                ApplyFontResources(_baseActiveFontSize);
                TvFeedItems.UpdateLayout();

                // Drop oldest history items first so the active translation is never pushed off-screen.
                while (VisibleEntries.Count > 1 && TvFeedItems.ActualHeight > viewportH)
                {
                    VisibleEntries.RemoveAt(0);
                    TvFeedItems.UpdateLayout();
                }

                // If the single active item alone still exceeds screen height, scale down just enough to fit.
                double activeSize = _baseActiveFontSize;
                for (int step = 0; step < 10 && TvFeedItems.ActualHeight > viewportH && activeSize > 22; step++)
                {
                    activeSize = Math.Max(22, Math.Round(activeSize * 0.86));
                    ApplyFontResources(activeSize);
                    TvFeedItems.UpdateLayout();
                }

                TvScrollViewer.ScrollToEnd();
                _lastFittedHeight = TvFeedItems.ActualHeight;
            }
            finally
            {
                _isFitting = false;
            }
        }

        private static SolidColorBrush CreateFrozenBrush(string hex)
        {
            var brush = new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private void ResetAutoHideTimer()
        {
            MiniToolbar.Visibility = Visibility.Visible;
            Cursor = Cursors.Arrow;
            hideControlsTimer.Stop();
            hideControlsTimer.Start();
        }

        private void PresentationWindow_MouseMove(object sender, MouseEventArgs e) =>
            ResetAutoHideTimer();

        private void PresentationWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is Key.Escape or Key.F11)
            {
                e.Handled = true;
                Close();
            }
        }

        private void ToggleTvLayout_Click(object sender, RoutedEventArgs e)
        {
            var tv = Translator.Setting.TvWindow;
            tv.TwoWayLayout = tv.TwoWayLayout == TvTwoWayLayoutMode.UnifiedTwoColor
                ? TvTwoWayLayoutMode.SplitBilingual5050
                : TvTwoWayLayoutMode.UnifiedTwoColor;
            ResetAutoHideTimer();
        }

        private void CycleTheme_Click(object sender, RoutedEventArgs e)
        {
            var tv = Translator.Setting.TvWindow;
            tv.Theme = (TvTheme)(((int)tv.Theme + 1) % 3);
            ResetAutoHideTimer();
        }

        private void FontIncrease_Click(object sender, RoutedEventArgs e)
        {
            var tv = Translator.Setting.TvWindow;
            tv.FontSize = Math.Clamp(tv.FontSize + 4, 32, StyleConsts.MAX_TV_FONT_SIZE);
            ResetAutoHideTimer();
        }

        private void FontDecrease_Click(object sender, RoutedEventArgs e)
        {
            var tv = Translator.Setting.TvWindow;
            tv.FontSize = Math.Clamp(tv.FontSize - 4, 32, StyleConsts.MAX_TV_FONT_SIZE);
            ResetAutoHideTimer();
        }

        private void ToggleSource_Click(object sender, RoutedEventArgs e)
        {
            Translator.Setting.TvWindow.ShowSourceText = !Translator.Setting.TvWindow.ShowSourceText;
            ResetAutoHideTimer();
        }

        private void ExitTv_Click(object sender, RoutedEventArgs e) => Close();
    }
}
