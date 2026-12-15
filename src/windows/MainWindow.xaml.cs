using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;
using Button = Wpf.Ui.Controls.Button;

namespace LiveCaptionsTranslator
{
    public partial class MainWindow : FluentWindow
    {
        public OverlayWindow? OverlayWindow { get; set; } = null;
        public PresentationWindow? PresentationWindow { get; set; } = null;
        public bool IsAutoHeight { get; set; } = true;
        public bool IsPresentationActive => PresentationWindow != null && PresentationWindow.IsLoaded;

        public MainWindow()
        {
            InitializeComponent();

            Loaded += (s, e) =>
            {
                ThemeManager.AttachWindow(
                    this,
                    Translator.Setting?.AppTheme ?? AppThemeMode.System,
                    Translator.Setting?.UseSystemAccent ?? true);
                UpdateThemeToggleIcon();
                ApplicationThemeManager.Changed += OnApplicationThemeChanged;
                DisableNavigationScrollViewer();
                RootNavigation.Navigate(typeof(CaptionPage));
                IsAutoHeight = true;
                CheckForFirstUse();
                CheckForUpdates();
            };
            Closed += (_, _) => ApplicationThemeManager.Changed -= OnApplicationThemeChanged;

            double screenWidth = SystemParameters.PrimaryScreenWidth;
            double screenHeight = SystemParameters.PrimaryScreenHeight;

            var windowState = WindowHandler.LoadState(this, Translator.Setting);
            if (windowState.Left <= 0 || windowState.Left >= screenWidth ||
                windowState.Top <= 0 || windowState.Top >= screenHeight)
            {
                WindowHandler.RestoreState(this, new Rect(
                    (screenWidth - 680) / 2, (screenHeight - 480) / 2, 680, 480));
            }
            else
            {
                WindowHandler.RestoreState(this, windowState);
                if (Translator.Setting.ViewMode != ConversationViewMode.Compact && Height < 220)
                    Height = 480;
            }

            ToggleTopmost(Translator.Setting.MainWindow.Topmost);
            ShowLogCard(Translator.Setting.MainWindow.CaptionLogEnabled);
        }

        private void OnApplicationThemeChanged(ApplicationTheme currentTheme, System.Windows.Media.Color systemAccent) =>
            Dispatcher.InvokeAsync(UpdateThemeToggleIcon);

        private void UpdateThemeToggleIcon()
        {
            if (ThemeToggleButton.Icon is SymbolIcon icon)
                icon.Symbol = ThemeManager.IsDarkActive() ? SymbolRegular.WeatherSunny16 : SymbolRegular.WeatherMoon16;
        }

        private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting == null)
                return;
            Translator.Setting.AppTheme = ThemeManager.IsDarkActive() ? AppThemeMode.Light : AppThemeMode.Dark;
            UpdateThemeToggleIcon();
        }

        private void DisableNavigationScrollViewer()
        {
            // NavigationView wraps pages in a DynamicScrollViewer (Height=Infinity), breaking inner ScrollViewers.
            var stack = new Stack<DependencyObject>();
            stack.Push(RootNavigation);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                if (cur is DynamicScrollViewer dsv &&
                    VisualTreeHelper.GetParent(dsv) is FrameworkElement parent &&
                    parent.Name == "PART_NavigationViewContentPresenter")
                {
                    dsv.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    return;
                }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(cur); i++)
                    stack.Push(VisualTreeHelper.GetChild(cur, i));
            }
        }

        private void TopmostButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleTopmost(!this.Topmost);
        }

        private void TvModeButton_Click(object sender, RoutedEventArgs e)
        {
            TogglePresentationWindow();
        }

        public void TogglePresentationWindow() =>
            SetPresentationWindowOpen(!IsPresentationActive);

        public void SetPresentationWindowOpen(bool open)
        {
            try
            {
                if (open)
                {
                    if (PresentationWindow == null || !PresentationWindow.IsLoaded)
                    {
                        PresentationWindow = new PresentationWindow();
                        PresentationWindow.Closed += (_, _) =>
                        {
                            PresentationWindow = null;
                            UpdateTvButtonVisual();
                        };
                        PresentationWindow.Show();
                    }
                }
                else if (PresentationWindow != null)
                {
                    PresentationWindow.Close();
                    PresentationWindow = null;
                }
            }
            catch (Exception ex)
            {
                PresentationWindow = null;
                AppError.NotifyOperator("PresentationWindow", ex, showSnackbar: true);
            }

            UpdateTvButtonVisual();
        }

        private void UpdateTvButtonVisual()
        {
            bool isLive = IsPresentationActive;
            if (TvModeButton.Icon is SymbolIcon icon)
                icon.Filled = isLive;

            TvModeButton.SetResourceReference(ToolTipProperty, isLive ? "Loc.Tv.LiveBadge" : "Loc.Tv.Launch");
            if (isLive)
                TvModeButton.SetResourceReference(ForegroundProperty, "App.StatusListening");
            else
                TvModeButton.ClearValue(ForegroundProperty);
        }

        private void OverlayModeButton_Click(object sender, RoutedEventArgs e) =>
            SetOverlayWindowOpen(OverlayWindow == null);

        public void SetOverlayWindowOpen(bool open)
        {
            var symbolIcon = OverlayModeButton?.Icon as SymbolIcon;

            try
            {
                if (open)
                {
                    if (OverlayWindow != null)
                        return;

                    if (symbolIcon != null)
                    {
                        symbolIcon.Symbol = SymbolRegular.ClosedCaption24;
                        symbolIcon.Filled = true;
                    }

                    OverlayWindow = new OverlayWindow();
                    OverlayWindow.SizeChanged +=
                        (s, e) => WindowHandler.SaveState(OverlayWindow, Translator.Setting);
                    OverlayWindow.LocationChanged +=
                        (s, e) => WindowHandler.SaveState(OverlayWindow, Translator.Setting);

                    double screenWidth = SystemParameters.PrimaryScreenWidth;
                    double screenHeight = SystemParameters.PrimaryScreenHeight;

                    var windowState = WindowHandler.LoadState(OverlayWindow, Translator.Setting);
                    if (windowState.Left <= 0 || windowState.Left >= screenWidth ||
                        windowState.Top <= 0 || windowState.Top >= screenHeight)
                    {
                        WindowHandler.RestoreState(OverlayWindow, new Rect(
                            (screenWidth - 650) / 2, screenHeight * 5 / 6 - 135, 650, 135));
                    }
                    else
                        WindowHandler.RestoreState(OverlayWindow, windowState);

                    OverlayWindow.Show();
                }
                else if (OverlayWindow != null)
                {
                    if (symbolIcon != null)
                    {
                        symbolIcon.Symbol = SymbolRegular.ClosedCaptionOff24;
                        symbolIcon.Filled = false;
                    }

                    switch (OverlayWindow.OnlyMode)
                    {
                        case CaptionVisible.TranslationOnly:
                            OverlayWindow.OnlyMode = CaptionVisible.SubtitleOnly;
                            OverlayWindow.OnlyMode = CaptionVisible.Both;
                            break;
                        case CaptionVisible.SubtitleOnly:
                            OverlayWindow.OnlyMode = CaptionVisible.Both;
                            break;
                    }

                    OverlayWindow.Close();
                    OverlayWindow = null;
                }
            }
            catch (Exception ex)
            {
                OverlayWindow = null;
                if (symbolIcon != null)
                {
                    symbolIcon.Symbol = SymbolRegular.ClosedCaptionOff24;
                    symbolIcon.Filled = false;
                }
                AppError.NotifyOperator("OverlayWindow", ex, showSnackbar: true);
            }
        }

        private void LogOnlyButton_Click(object sender, RoutedEventArgs e)
        {
            TogglePauseState();
        }

        public void TogglePauseState()
        {
            Translator.LogOnlyFlag = !Translator.LogOnlyFlag;
            if (LogOnlyButton.Icon is SymbolIcon symbolIcon)
                symbolIcon.Filled = Translator.LogOnlyFlag;

            if (Translator.Caption != null)
                Translator.Caption.CurrentStatus =
                    Translator.LogOnlyFlag ? TranslatorStatus.Paused : TranslatorStatus.Listening;

            Translator.ClearContexts();
        }

        private void CaptionLogButton_Click(object sender, RoutedEventArgs e)
        {
            Translator.Setting.MainWindow.CaptionLogEnabled = !Translator.Setting.MainWindow.CaptionLogEnabled;
            ShowLogCard(Translator.Setting.MainWindow.CaptionLogEnabled);
            CaptionPage.Instance?.AutoHeight();
        }

        private void MainWindow_LocationChanged(object sender, EventArgs e)
        {
            var window = sender as Window;
            WindowHandler.SaveState(window, Translator.Setting);
        }

        private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            MainWindow_LocationChanged(sender, e);
            IsAutoHeight = false;
        }

        public void ToggleTopmost(bool enabled)
        {
            var button = TopmostButton as Button;
            var symbolIcon = button?.Icon as SymbolIcon;
            symbolIcon.Filled = enabled;
            this.Topmost = enabled;
            Translator.Setting.MainWindow.Topmost = enabled;
        }

        private void CheckForFirstUse()
        {
            if (!Translator.FirstUseFlag)
                return;

            RootNavigation.Navigate(typeof(SettingPage));
            LiveCaptionsHandler.RestoreLiveCaptions(Translator.Window);

            Dispatcher.InvokeAsync(() =>
            {
                var welcomeWindow = new WelcomeWindow
                {
                    Owner = this
                };
                welcomeWindow.Show();
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        private async Task CheckForUpdates()
        {
            if (Translator.FirstUseFlag)
                return;

            string latestVersion = string.Empty;
            try
            {
                latestVersion = await UpdateUtil.GetLatestVersion();
            }
            catch (Exception ex)
            {
                SnackbarHost.Show("[ERROR] Update Check Failed.", ex.Message, SnackbarType.Error,
                    timeout: 2, closeButton: true);

                return;
            }

            var currentVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString();
            var ignoredVersion = Translator.Setting.IgnoredUpdateVersion;
            if (!string.IsNullOrEmpty(ignoredVersion) && ignoredVersion == latestVersion)
                return;
            if (!string.IsNullOrEmpty(latestVersion) && latestVersion != currentVersion)
            {
                var dialog = new Wpf.Ui.Controls.MessageBox
                {
                    Title = "New Version Available",
                    Content = $"A new version has been detected: {latestVersion}\n" +
                              $"Current version: {currentVersion}\n" +
                              $"Please visit GitHub to download the latest release.",
                    PrimaryButtonText = "Update",
                    CloseButtonText = "Ignore this version"
                };
                var result = await dialog.ShowDialogAsync();

                if (result == Wpf.Ui.Controls.MessageBoxResult.Primary)
                {
                    var url = UpdateUtil.GitHubReleasesUrl;
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = url,
                            UseShellExecute = true
                        });
                    }
                    catch (Exception ex)
                    {
                        SnackbarHost.Show("[ERROR] Open Browser Failed.", ex.Message, SnackbarType.Error,
                            timeout: 2, closeButton: true);
                    }
                }
                else
                    Translator.Setting.IgnoredUpdateVersion = latestVersion;
            }
        }

        public void ShowLogCard(bool enabled)
        {
            if (CaptionLogButton.Icon is SymbolIcon icon)
            {
                if (enabled)
                    icon.Symbol = SymbolRegular.History24;
                else
                    icon.Symbol = SymbolRegular.HistoryDismiss24;
                CaptionPage.Instance?.CollapseTranslatedCaption(enabled);
            }
        }

        public void AutoHeightAdjust(int minHeight = -1, int maxHeight = -1)
        {
            if (Translator.Setting?.ViewMode != ConversationViewMode.Compact)
                return;

            if (minHeight > 0 && Height < minHeight)
            {
                Height = minHeight;
                IsAutoHeight = true;
            }

            if (IsAutoHeight && maxHeight > 0 && Height > maxHeight)
                Height = maxHeight;
        }
    }
}