using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
        private double _effectiveActiveFontSize = 64;
        private Size _lastMetricsRootSize;
        private bool _lastInputWasTouch;

        public ObservableCollection<ConversationEntry> HistoryEntries { get; } = new();
        public ConversationEntry? ActiveEntry { get; private set; }

        public PresentationWindow()
        {
            InitializeComponent();
            TvHistoryItems.ItemsSource = HistoryEntries;
            TvSplitHistoryItems.ItemsSource = HistoryEntries;

            hideControlsTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5.0)
            };
            hideControlsTimer.Tick += (_, _) =>
            {
                // Ignore synthetic mouse hover left behind after a touchscreen tap so the toolbar can still auto-hide.
                if (!_lastInputWasTouch && MiniToolbar.IsMouseOver)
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
            UpdateLayoutMetrics();
            SyncVisibleEntries(allowAnimation: false);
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
            Dispatcher.InvokeAsync(() => SyncVisibleEntries(allowAnimation: true));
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

                ApplyTvSettings();
            });
        }

        public void SyncVisibleEntries(bool allowAnimation = true)
        {
            var feed = Translator.Caption?.SessionFeed;
            var previousActive = ActiveEntry;

            if (feed == null || feed.Count == 0)
            {
                HistoryEntries.Clear();
                SetActiveEntry(null);
                UpdateStageVisibility();
                return;
            }

            var nextActive = feed[^1];
            bool activeChanged = !ReferenceEquals(previousActive, nextActive);
            SetActiveEntry(nextActive);
            UpdateStageVisibility();

            int maxItems = Math.Max(1, Translator.Setting?.TvWindow.MaxHistoryItems ?? 4);
            int historyEnd = feed.Count - 1;
            int historyTake = Math.Max(0, maxItems - 1);
            int historyStart = Math.Max(0, historyEnd - historyTake);

            for (int i = HistoryEntries.Count - 1; i >= 0; i--)
            {
                bool keep = false;
                for (int j = historyStart; j < historyEnd; j++)
                {
                    if (ReferenceEquals(HistoryEntries[i], feed[j]))
                    {
                        keep = true;
                        break;
                    }
                }
                if (!keep)
                    HistoryEntries.RemoveAt(i);
            }

            for (int j = historyStart; j < historyEnd; j++)
            {
                int targetIdx = j - historyStart;
                if (targetIdx >= HistoryEntries.Count || !ReferenceEquals(HistoryEntries[targetIdx], feed[j]))
                    HistoryEntries.Insert(targetIdx, feed[j]);
            }

            FitHistoryToViewport();

            bool graduatedToHistory = allowAnimation &&
                                      IsLoaded &&
                                      activeChanged &&
                                      previousActive != null &&
                                      HistoryEntries.Count > 0 &&
                                      ReferenceEquals(HistoryEntries[^1], previousActive);
            if (graduatedToHistory)
                PlayGraduationGlide();
        }

        private void SetActiveEntry(ConversationEntry? nextActive)
        {
            if (ReferenceEquals(ActiveEntry, nextActive))
                return;

            ActiveEntry = nextActive;
            TvActiveSourceRow.MinHeight = 0;
            TvLiveDeckCard.DataContext = nextActive;
            TvSplitLiveDeckCard.DataContext = nextActive;
            TvActiveScrollViewer.ScrollToHome();
            TvSplitLeftActiveScroll.ScrollToHome();
            TvSplitRightActiveScroll.ScrollToHome();
        }

        private void UpdateStageVisibility()
        {
            bool hasContent = ActiveEntry != null;
            bool splitActive = IsSplitTwoWayActive();
            EmptyStateText.Visibility = hasContent ? Visibility.Collapsed : Visibility.Visible;
            TvUnifiedGrid.Visibility = hasContent && !splitActive ? Visibility.Visible : Visibility.Collapsed;
            TvSplitGrid.Visibility = hasContent && splitActive ? Visibility.Visible : Visibility.Collapsed;
        }

        private bool IsSplitTwoWayActive() =>
            Translator.Setting?.TwoWay.Enabled == true &&
            Translator.Setting.TvWindow.TwoWayLayout == TvTwoWayLayoutMode.SplitBilingual5050;

        internal readonly record struct TvThemePalette(
            string BgHex,
            string ActiveHex,
            string HistoryHex,
            string SourceHex,
            string AccentHex,
            string SpeakerBHex,
            string DeckBgHex,
            string DeckBorderHex,
            string DeckSpeakerBBorderHex);

        internal static TvThemePalette GetThemePalette(TvTheme theme) => theme switch
        {
            TvTheme.DeepNavy => new("#071324", "#F8FAFC", "#64748B", "#FBBF24", "#38BDF8", "#FBBF24", "#0D1F38", "#4538BDF8", "#4DFBBF24"),
            TvTheme.HighContrastGold => new("#000000", "#FFE600", "#857A3A", "#E2E8F0", "#FFE600", "#38BDF8", "#121006", "#52FFE600", "#5238BDF8"),
            _ => new("#000000", "#FFFFFF", "#6B7280", "#38BDF8", "#38BDF8", "#FBBF24", "#111318", "#4538BDF8", "#4DFBBF24"),
        };

        public void ApplyTvSettings()
        {
            var tv = Translator.Setting?.TvWindow;
            if (tv == null)
                return;

            var p = GetThemePalette(tv.Theme);

            Resources["TvBackgroundBrush"] = CreateFrozenBrush(p.BgHex);
            Resources["TvActiveTextBrush"] = CreateFrozenBrush(p.ActiveHex);
            Resources["TvHistoryTextBrush"] = CreateFrozenBrush(p.HistoryHex);
            Resources["TvSourceTextBrush"] = CreateFrozenBrush(p.SourceHex);
            Resources["TvAccentBrush"] = CreateFrozenBrush(p.AccentHex);
            Resources["TvSpeakerBBrush"] = CreateFrozenBrush(p.SpeakerBHex);
            Resources["TvLiveDeckBgBrush"] = CreateFrozenBrush(p.DeckBgHex);
            Resources["TvLiveDeckBorderBrush"] = CreateFrozenBrush(p.DeckBorderHex);
            Resources["TvLiveDeckSpeakerBBorderBrush"] = CreateFrozenBrush(p.DeckSpeakerBBorderHex);

            var twoWay = Translator.Setting?.TwoWay;
            bool twoWayEnabled = twoWay?.Enabled == true;
            ToggleTvLayoutButton.Visibility = twoWayEnabled ? Visibility.Visible : Visibility.Collapsed;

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

            UpdateLayoutMetrics();
            SyncVisibleEntries(allowAnimation: false);
        }

        public void UpdateLayoutMetrics()
        {
            var tv = Translator.Setting?.TvWindow;
            bool showSource = tv?.ShowSourceText ?? true;
            int maxItems = Math.Max(1, tv?.MaxHistoryItems ?? 4);

            double usableH;
            if (TvRootContentGrid.ActualHeight > 0)
            {
                usableH = TvRootContentGrid.ActualHeight;
            }
            else
            {
                double windowH = ActualHeight > 0
                    ? ActualHeight
                    : (activeMonitor?.HeightDip ?? (!double.IsNaN(Height) && Height > 0 ? Height : 1080.0));
                usableH = Math.Max(240.0, windowH - 88.0);
            }

            // Lock font sizes & Live Deck height solely from viewport + user font setting so live word revisions never pump font sizes.
            double maxUnifiedDeckBudget = maxItems <= 1 ? usableH * 0.86 : usableH * 0.56;
            double min2LineCoeff = showSource ? 3.55 : 2.75;
            double min2LineDeck = (_baseActiveFontSize * min2LineCoeff) + 52.0;
            _effectiveActiveFontSize = min2LineDeck <= maxUnifiedDeckBudget
                ? _baseActiveFontSize
                : Math.Max(26.0, Math.Floor((maxUnifiedDeckBudget - 52.0) / min2LineCoeff));

            ApplyFontResources(_effectiveActiveFontSize);

            // Reserve space for up to 2 lines of source + 3 full lines of active translation (+ card border/padding) so 1..3-line revisions never scroll.
            double idealUnifiedDeck = (_effectiveActiveFontSize * (showSource ? 5.55 : 4.15)) + 56.0;
            double unifiedDeckHeight = Math.Round(Math.Clamp(idealUnifiedDeck, 140.0, Math.Max(140.0, maxUnifiedDeckBudget)));
            TvLiveDeckRow.Height = new GridLength(unifiedDeckHeight);

            double splitAvailH = Math.Max(200.0, usableH - 56.0);
            double maxSplitDeckBudget = maxItems <= 1 ? splitAvailH * 0.86 : splitAvailH * 0.56;
            double splitActiveSize = (double)Resources["TvSplitActiveFontSize"];
            double idealSplitDeck = (splitActiveSize * 5.40) + 52.0;
            double splitDeckHeight = Math.Round(Math.Clamp(idealSplitDeck, 130.0, Math.Max(130.0, maxSplitDeckBudget)));
            TvSplitLiveDeckRow.Height = new GridLength(splitDeckHeight);

            TvActiveSourceRow.MinHeight = 0;
        }

        private void ApplyFontResources(double activeSize)
        {
            Resources["TvActiveFontSize"] = activeSize;
            Resources["TvHistoryFontSize"] = Math.Max(20.0, Math.Round(activeSize * 0.78));
            Resources["TvSourceFontSize"] = Math.Max(16.0, Math.Round(activeSize * 0.58));
            Resources["TvSplitActiveFontSize"] = Math.Max(24.0, Math.Round(activeSize * 0.78));
            Resources["TvSplitHistoryFontSize"] = Math.Max(18.0, Math.Round(activeSize * 0.56));
        }

        private void TvRootContentGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (Math.Abs(e.NewSize.Width - _lastMetricsRootSize.Width) < 1.0 &&
                Math.Abs(e.NewSize.Height - _lastMetricsRootSize.Height) < 1.0)
                return;

            _lastMetricsRootSize = e.NewSize;
            UpdateLayoutMetrics();
            ScheduleFitHistory();
        }

        private void TvActiveSourceRow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // Monotonic per-utterance height prevents TranslatedText below from bouncing when ASR revises SourceText near a wrap edge.
            if (e.HeightChanged && TvActiveSourceRow.ActualHeight > TvActiveSourceRow.MinHeight)
                TvActiveSourceRow.MinHeight = TvActiveSourceRow.ActualHeight;
        }

        private void TvActiveContent_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.HeightChanged)
                SyncLiveDeckScroll(TvActiveScrollViewer, TvActiveContentGrid);
        }

        private void TvSplitLeftActive_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.HeightChanged)
                SyncLiveDeckScroll(TvSplitLeftActiveScroll, TvSplitLeftActiveText);
        }

        private void TvSplitRightActive_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.HeightChanged)
                SyncLiveDeckScroll(TvSplitRightActiveScroll, TvSplitRightActiveText);
        }

        private static void SyncLiveDeckScroll(ScrollViewer scrollViewer, FrameworkElement content)
        {
            if (scrollViewer.ViewportHeight <= 0)
                return;

            if (content.ActualHeight > scrollViewer.ViewportHeight + 1.0)
                scrollViewer.ScrollToEnd();
            else if (scrollViewer.VerticalOffset > 0)
                scrollViewer.ScrollToHome();
        }

        private void ScheduleFitHistory()
        {
            if (_isFitting || _fitPending)
                return;
            _fitPending = true;
            Dispatcher.InvokeAsync(FitHistoryToViewport, DispatcherPriority.Loaded);
        }

        public void FitHistoryToViewport()
        {
            _fitPending = false;
            if (_isFitting || HistoryEntries.Count == 0)
                return;

            bool splitActive = IsSplitTwoWayActive();
            var scrollViewer = splitActive ? TvSplitHistoryScroll : TvHistoryScrollViewer;
            var itemsControl = splitActive ? TvSplitHistoryItems : TvHistoryItems;
            double historyFont = (double)Resources[splitActive ? "TvSplitHistoryFontSize" : "TvHistoryFontSize"];

            _isFitting = true;
            try
            {
                itemsControl.UpdateLayout();
                double viewportH = scrollViewer.ViewportHeight;
                if (viewportH <= 0)
                    return;

                if (viewportH < historyFont * 1.45)
                {
                    HistoryEntries.Clear();
                    return;
                }

                while (HistoryEntries.Count > 1 && itemsControl.ActualHeight > viewportH + 1.0)
                {
                    HistoryEntries.RemoveAt(0);
                    itemsControl.UpdateLayout();
                }

                scrollViewer.ScrollToEnd();
            }
            finally
            {
                _isFitting = false;
            }
        }

        private void PlayGraduationGlide()
        {
            var targetTransform = IsSplitTwoWayActive() ? TvSplitHistoryTranslate : TvHistoryTranslate;
            var slideAnim = new DoubleAnimation
            {
                From = 22.0,
                To = 0.0,
                Duration = TimeSpan.FromMilliseconds(220),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            targetTransform.BeginAnimation(TranslateTransform.YProperty, slideAnim);
        }

        internal static SolidColorBrush CreateFrozenBrush(string hex)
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

        private void PresentationWindow_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.StylusDevice == null)
                _lastInputWasTouch = false;
            ResetAutoHideTimer();
        }

        private void PresentationWindow_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            _lastInputWasTouch = e.StylusDevice != null;
            ResetAutoHideTimer();
        }

        private void PresentationWindow_PreviewTouchDown(object sender, TouchEventArgs e)
        {
            _lastInputWasTouch = true;
            ResetAutoHideTimer();
        }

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
            if (Translator.Setting?.TvWindow is not { } tv)
                return;
            tv.TwoWayLayout = tv.TwoWayLayout == TvTwoWayLayoutMode.UnifiedTwoColor
                ? TvTwoWayLayoutMode.SplitBilingual5050
                : TvTwoWayLayoutMode.UnifiedTwoColor;
            ResetAutoHideTimer();
        }

        private void CycleTheme_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting?.TvWindow is not { } tv)
                return;
            tv.Theme = (TvTheme)(((int)tv.Theme + 1) % 3);
            ResetAutoHideTimer();
        }

        private void FontIncrease_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting?.TvWindow is not { } tv)
                return;
            tv.FontSize = Math.Clamp(tv.FontSize + 4, 32, StyleConsts.MAX_TV_FONT_SIZE);
            ResetAutoHideTimer();
        }

        private void FontDecrease_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting?.TvWindow is not { } tv)
                return;
            tv.FontSize = Math.Clamp(tv.FontSize - 4, 32, StyleConsts.MAX_TV_FONT_SIZE);
            ResetAutoHideTimer();
        }

        private void ToggleSource_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting?.TvWindow is not { } tv)
                return;
            tv.ShowSourceText = !tv.ShowSourceText;
            ResetAutoHideTimer();
        }

        private void ExitTv_Click(object sender, RoutedEventArgs e) => Close();
    }
}
