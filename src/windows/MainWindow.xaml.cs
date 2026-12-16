using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.apis;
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
        private bool _isAutoSettingUpTwoWay;

        public MainWindow()
        {
            InitializeComponent();

            Loaded += async (s, e) =>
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
                await CheckForUpdates();
                NotifyProtectedSettingLoadIfNeeded();
            };
            Closed += (_, _) => ApplicationThemeManager.Changed -= OnApplicationThemeChanged;

            var windowState = WindowHandler.LoadState(this, Translator.Setting);
            if (!WindowHandler.IsWithinVirtualScreen(windowState))
            {
                double screenWidth = SystemParameters.PrimaryScreenWidth;
                double screenHeight = SystemParameters.PrimaryScreenHeight;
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

                    var windowState = WindowHandler.LoadState(OverlayWindow, Translator.Setting);
                    if (!WindowHandler.IsWithinVirtualScreen(windowState))
                    {
                        double screenWidth = SystemParameters.PrimaryScreenWidth;
                        double screenHeight = SystemParameters.PrimaryScreenHeight;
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
            Translator.SetPaused(!Translator.LogOnlyFlag);
            if (LogOnlyButton.Icon is SymbolIcon symbolIcon)
            {
                symbolIcon.Symbol = Translator.LogOnlyFlag ? SymbolRegular.Play16 : SymbolRegular.Pause16;
                symbolIcon.Filled = Translator.LogOnlyFlag;
            }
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
                SnackbarHost.Show(
                    AppError.Localize("Loc.Update.CheckFailed", "Update Check Failed"),
                    ex.Message,
                    SnackbarType.Error,
                    timeout: 2,
                    closeButton: true);

                return;
            }

            var currentVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString();
            var ignoredVersion = Translator.Setting.IgnoredUpdateVersion;
            if (!string.IsNullOrEmpty(ignoredVersion) && ignoredVersion == latestVersion)
                return;
            if (!string.IsNullOrEmpty(latestVersion) && latestVersion != currentVersion)
            {
                string bodyTemplate = AppError.Localize(
                    "Loc.Update.Body",
                    "A new version has been detected: {0}\nCurrent version: {1}\nPlease visit GitHub to download the latest release.");
                var dialog = new Wpf.Ui.Controls.MessageBox
                {
                    Title = AppError.Localize("Loc.Update.Title", "New Version Available"),
                    Content = string.Format(bodyTemplate, latestVersion, currentVersion),
                    PrimaryButtonText = AppError.Localize("Loc.Update.PrimaryBtn", "Update"),
                    CloseButtonText = AppError.Localize("Loc.Update.IgnoreBtn", "Ignore this version")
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
                        SnackbarHost.Show(
                            AppError.Localize("Loc.Update.OpenBrowserFailed", "Failed to Open Browser"),
                            ex.Message,
                            SnackbarType.Error,
                            timeout: 2,
                            closeButton: true);
                    }
                }
                else
                    Translator.Setting.IgnoredUpdateVersion = latestVersion;
            }
        }

        public async Task<bool> EnsureSttEngineReadyAsync()
        {
            var setting = Translator.Setting;
            if (setting == null || _isAutoSettingUpTwoWay)
                return false;

            var twoWay = setting.TwoWay;

            // Out-of-the-box guarantee: in Simple Mode, if a cloud engine has no key, fall back to the free local engine.
            if (!Translator.IsTwoWayEngineReady(twoWay))
            {
                if (twoWay.EngineProvider != TwoWayEngineProvider.LocalWhisper)
                {
                    if (setting.IsPowerUserMode)
                    {
                        string title = Application.Current?.TryFindResource("Loc.TwoWay.NotConfiguredTitle") as string
                                       ?? "Two-Way Mode Not Ready";
                        string msg = Application.Current?.TryFindResource("Loc.TwoWay.NotConfiguredMsg") as string
                                     ?? "Enter an API key for the selected engine or switch to Local Whisper.";
                        SnackbarHost.Show(title, msg, SnackbarType.Info, timeout: 4, closeButton: true);
                        return false;
                    }

                    twoWay.EngineProvider = TwoWayEngineProvider.LocalWhisper;
                }

                if (!LocalWhisperManager.GetStatus(twoWay, includeTotalBytes: false).IsReady)
                {
                    bool downloaded = await RunFriendlyTwoWaySetupDialogAsync(twoWay);
                    if (!downloaded)
                        return false;
                }
            }

            return true;
        }

        public async Task<bool> EnableTwoWayWithAutoSetupAsync()
        {
            if (!await EnsureSttEngineReadyAsync())
                return false;

            Translator.SetTwoWayEnabled(true);
            return true;
        }

        public static void NotifyProtectedSettingLoadIfNeeded()
        {
            if (Translator.Setting is not { HasUnbackedUpLoadFailure: true })
                return;

            SnackbarHost.Show(
                AppError.Localize("Loc.Error.Title", "LiveCaptions Translator"),
                AppError.Localize("Loc.Setting.LoadProtectedWarning",
                    "Could not read setting.json; running with defaults without overwriting your file. Close any app locking setting.json and restart."),
                SnackbarType.Warning,
                timeout: 10,
                closeButton: true);
        }

        public static void NotifySpeechPackFallback(string spokenLanguageTag)
        {
            string title = AppError.Localize(
                "Loc.Mode.SpeechPackFallbackTitle",
                "Windows Speech Pack Not Installed");
            string template = AppError.Localize(
                "Loc.Mode.SpeechPackFallbackMsg",
                "Windows Speech Pack for {0} is not installed — using offline Whisper fallback for 1-Way mode.");
            string msg = template.Contains("{0}", StringComparison.Ordinal)
                ? string.Format(template, spokenLanguageTag)
                : $"{template} ({spokenLanguageTag})";
            SnackbarHost.Show(title, msg, SnackbarType.Warning, timeout: 6, closeButton: true);
        }

        private async Task<bool> RunFriendlyTwoWaySetupDialogAsync(models.TwoWaySetting twoWay)
        {
            _isAutoSettingUpTwoWay = true;
            using var cts = new CancellationTokenSource();
            bool succeeded = false;

            try
            {
                string title = Application.Current?.TryFindResource("Loc.TwoWay.AutoSetupTitle") as string
                               ?? "Preparing Two-Way Conversation";
                string desc = Application.Current?.TryFindResource("Loc.TwoWay.AutoSetupDesc") as string
                              ?? "Downloading the free offline speech pack once. Two-Way mode will start automatically when ready.";
                string cancelText = Application.Current?.TryFindResource("Loc.Common.No") as string ?? "Cancel";

                var statusLabel = new System.Windows.Controls.TextBlock
                {
                    Margin = new Thickness(0, 8, 0, 6),
                    FontSize = 12,
                    Opacity = 0.78,
                    Text = "1/2 — 0%"
                };
                var progressBar = new System.Windows.Controls.ProgressBar
                {
                    Height = 6,
                    Minimum = 0,
                    Maximum = 100,
                    IsIndeterminate = true
                };

                var panel = new StackPanel();
                panel.Children.Add(new System.Windows.Controls.TextBlock { Text = desc, TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(statusLabel);
                panel.Children.Add(progressBar);

                var dialog = new ContentDialog
                {
                    Title = title,
                    Content = panel,
                    CloseButtonText = cancelText,
                    DialogHost = DialogHostContainer,
                    Padding = new Thickness(8, 4, 8, 8)
                };

                var progress = new Progress<LocalWhisperDownloadProgress>(p =>
                {
                    string step = string.Equals(p.Stage, "server", StringComparison.OrdinalIgnoreCase) ? "1/2" : "2/2";
                    progressBar.IsIndeterminate = !p.TotalBytes.HasValue;
                    progressBar.Value = p.Percent;
                    statusLabel.Text = p.TotalBytes.HasValue
                        ? $"{step} — {p.Percent:F0}%"
                        : $"{step} — {p.BytesReceived / (1024.0 * 1024.0):F1} MB";
                });

                DialogHostContainer.Visibility = Visibility.Visible;
                var dialogTask = dialog.ShowAsync();
                Exception? downloadError = null;

                var downloadTask = Task.Run(async () =>
                {
                    try
                    {
                        await LocalWhisperManager.DownloadAsync(twoWay, progress, cts.Token);
                        succeeded = true;
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        downloadError = ex;
                    }
                    finally
                    {
                        await Dispatcher.InvokeAsync(() =>
                        {
                            try { dialog.Hide(); } catch { }
                        });
                    }
                });

                await dialogTask;
                if (!succeeded && downloadError == null)
                    cts.Cancel();

                await downloadTask;
                DialogHostContainer.Visibility = Visibility.Collapsed;

                if (downloadError != null)
                {
                    AppError.NotifyOperator("TwoWay.AutoSetup", downloadError, showSnackbar: true);
                    return false;
                }

                if (succeeded)
                {
                    string doneMsg = Application.Current?.TryFindResource("Loc.TwoWay.AutoSetupDone") as string
                                     ?? "Two-Way mode is ready.";
                    SnackbarHost.Show("OK", doneMsg, SnackbarType.Success);
                }
                return succeeded;
            }
            finally
            {
                DialogHostContainer.Visibility = Visibility.Collapsed;
                _isAutoSettingUpTwoWay = false;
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
            bool isCompact = Translator.Setting?.TwoWay.Enabled == true
                ? Translator.Setting.TwoWay.LayoutMode == TwoWayLayoutMode.Compact
                : Translator.Setting?.ViewMode == ConversationViewMode.Compact;
            if (!isCompact)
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