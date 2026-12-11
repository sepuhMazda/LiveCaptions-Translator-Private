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

        public ObservableCollection<ConversationEntry> VisibleEntries { get; } = new();

        public PresentationWindow()
        {
            InitializeComponent();
            TvFeedItems.ItemsSource = VisibleEntries;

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

            SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
            ResetAutoHideTimer();
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            hideControlsTimer.Stop();
            if (Translator.Caption != null)
                Translator.Caption.SessionFeed.CollectionChanged -= SessionFeed_CollectionChanged;
            if (Translator.Setting?.TvWindow != null)
                Translator.Setting.TvWindow.PropertyChanged -= TvWindow_PropertyChanged;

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

        private void TvWindow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (e.PropertyName == nameof(TvWindowState.TargetMonitorDevice))
                    activeMonitor = MonitorManager.MoveWindowToMonitorFullscreen(
                        this, Translator.Setting?.TvWindow.TargetMonitorDevice);
                if (e.PropertyName == nameof(TvWindowState.MaxHistoryItems))
                    SyncVisibleEntries();

                ApplyTvSettings();
            });
        }

        public void SyncVisibleEntries()
        {
            VisibleEntries.Clear();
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
                VisibleEntries.Add(feed[i]);
        }

        public void ApplyTvSettings()
        {
            var tv = Translator.Setting?.TvWindow;
            if (tv == null)
                return;

            var (bgHex, activeHex, historyHex, sourceHex, accentHex) = tv.Theme switch
            {
                TvTheme.DeepNavy => ("#071324", "#F8FAFC", "#64748B", "#FBBF24", "#FBBF24"),
                TvTheme.HighContrastGold => ("#000000", "#FFE600", "#857A3A", "#E2E8F0", "#FFE600"),
                _ => ("#000000", "#FFFFFF", "#6B7280", "#38BDF8", "#38BDF8"),
            };

            Resources["TvBackgroundBrush"] = CreateFrozenBrush(bgHex);
            Resources["TvActiveTextBrush"] = CreateFrozenBrush(activeHex);
            Resources["TvHistoryTextBrush"] = CreateFrozenBrush(historyHex);
            Resources["TvSourceTextBrush"] = CreateFrozenBrush(sourceHex);
            Resources["TvAccentBrush"] = CreateFrozenBrush(accentHex);

            int baseSize = Math.Clamp(tv.FontSize, 32, StyleConsts.MAX_TV_FONT_SIZE);
            double scale = (tv.AutoScale4K && activeMonitor != null)
                ? Math.Clamp(activeMonitor.HeightDip / 1080.0, 1.0, 1.6)
                : 1.0;

            double activeSize = Math.Round(baseSize * scale);
            Resources["TvActiveFontSize"] = activeSize;
            Resources["TvHistoryFontSize"] = Math.Max(20.0, Math.Round(activeSize * 0.78));
            Resources["TvSourceFontSize"] = Math.Max(16.0, Math.Round(activeSize * 0.58));
            Resources["TvSourceVisibility"] = tv.ShowSourceText ? Visibility.Visible : Visibility.Collapsed;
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
