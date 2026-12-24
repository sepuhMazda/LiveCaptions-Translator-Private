using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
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
        private bool _isManagingSpeechPacks;
        private bool _hasPromptedMissingSpeechPacks;
        private Type? _currentPageType;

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
                RootNavigation.Navigated += (_, args) => UpdateBottomDockSelection(args.Page?.GetType());
                DisableNavigationScrollViewer();
                ApplyDisplayProfile(Translator.Setting?.DisplayProfile ?? DisplayProfile.Desktop, fromUserChoice: false);
                SyncDockActionButtons();
                RootNavigation.Navigate(typeof(CaptionPage));
                IsAutoHeight = true;
                CheckForFirstUse();
                if (!Translator.FirstUseFlag)
                {
                    await RunSetupPromptsAsync();
                }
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
                    dsv.PanningMode = PanningMode.None;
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

            SyncDockActionButtons();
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
            SyncDockActionButtons();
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
                welcomeWindow.Closed += async (_, _) => await RunSetupPromptsAsync();
                welcomeWindow.Show();
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        private async Task RunSetupPromptsAsync()
        {
            await PromptDisplayProfileIfNeededAsync();
            await PromptLiveCaptionsConsentIfNeededAsync();
            await PromptMissingSpeechPacksIfNeededAsync();
        }

        /// <summary>The single recovery action behind the alert badge and the reconnect button in Settings.</summary>
        public async Task FixLiveCaptionsAsync()
        {
            switch (Translator.LiveCaptionsIssue)
            {
                case LiveCaptionsIssue.Consent:
                    await PromptLiveCaptionsConsentIfNeededAsync();
                    return;
                case LiveCaptionsIssue.SpeechPack:
                    await ShowSpeechPackManagerDialogAsync(isStartupPrompt: true);
                    return;
                case LiveCaptionsIssue.AudioSource:
                    RootNavigation.Navigate(typeof(SettingPage));
                    break;
            }
            await Translator.RestartLiveCaptionsAsync();
        }

        private async Task PromptLiveCaptionsConsentIfNeededAsync()
        {
            if (!IsLoaded || !Translator.NeedsLiveCaptionsConsent || DialogHostContainer.Visibility == Visibility.Visible)
                return;

            var dialog = new ContentDialog
            {
                Title = AppError.Localize("Loc.LiveCaptions.ConsentTitle", "Allow voice processing?"),
                Content = new System.Windows.Controls.TextBlock
                {
                    Text = AppError.Localize("Loc.LiveCaptions.ConsentBody", string.Empty),
                    TextWrapping = TextWrapping.Wrap
                },
                PrimaryButtonText = AppError.Localize("Loc.LiveCaptions.ConsentAllow", "Allow"),
                CloseButtonText = AppError.Localize("Loc.LiveCaptions.ConsentDecline", "Not now"),
                DialogMaxWidth = 520,
                DialogHost = DialogHostContainer,
                Padding = new Thickness(8, 4, 8, 8)
            };

            DialogHostContainer.Visibility = Visibility.Visible;
            bool allowed = false;
            try
            {
                allowed = await dialog.ShowAsync() == ContentDialogResult.Primary;
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("MainWindow.LiveCaptionsConsent", ex, showSnackbar: true);
            }
            finally
            {
                DialogHostContainer.Visibility = Visibility.Collapsed;
            }

            if (allowed)
                await Translator.GrantLiveCaptionsConsentAsync();
        }

        public void SelectDisplayProfile(DisplayProfile profile, bool fromUserChoice)
        {
            if (Translator.Setting != null)
            {
                Translator.Setting.HasChosenDisplayProfile = true;
                Translator.Setting.DisplayProfile = profile;
            }
            ApplyDisplayProfile(profile, fromUserChoice);
        }

        private void ApplyDisplayProfile(DisplayProfile profile, bool fromUserChoice)
        {
            bool isTv = profile == DisplayProfile.InteractiveTv;
            RootNavigation.IsPaneOpen = false;
            SetNavigationPaneVisible(!isTv);
            BottomTouchDock.Visibility = isTv ? Visibility.Visible : Visibility.Collapsed;
            UpdateBottomDockSelection(_currentPageType);
            SyncDockActionButtons();

            if (fromUserChoice && isTv)
            {
                // Avoid fighting Windows Touch Keyboard or presentation slides on shared interactive panels.
                ToggleTopmost(false);
                WindowState = WindowState.Maximized;
            }
        }

        private void SetNavigationPaneVisible(bool visible)
        {
            // WPF-UI 4.0.1 LeftMinimal template ignores IsPaneVisible; toggle its PaneGrid element directly.
            RootNavigation.ApplyTemplate();
            var stack = new Stack<DependencyObject>();
            stack.Push(RootNavigation);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                if (cur is FrameworkElement { Name: "PaneGrid" } paneGrid)
                {
                    paneGrid.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                    return;
                }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(cur); i++)
                    stack.Push(VisualTreeHelper.GetChild(cur, i));
            }
        }

        private void DockNavButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: string tag })
                return;

            Type? target = tag switch
            {
                "Caption" => typeof(CaptionPage),
                "Setting" => typeof(SettingPage),
                "History" => typeof(HistoryPage),
                "Info" => typeof(InfoPage),
                _ => null
            };
            if (target != null)
                RootNavigation.Navigate(target);
        }

        private void UpdateBottomDockSelection(Type? pageType)
        {
            _currentPageType = pageType ?? _currentPageType ?? typeof(CaptionPage);
            SettingPage.ApplySegmentButtonStyle(DockCaptionButton, _currentPageType == typeof(CaptionPage));
            SettingPage.ApplySegmentButtonStyle(DockSettingButton, _currentPageType == typeof(SettingPage));
            SettingPage.ApplySegmentButtonStyle(DockHistoryButton, _currentPageType == typeof(HistoryPage));
            SettingPage.ApplySegmentButtonStyle(DockInfoButton, _currentPageType == typeof(InfoPage));
        }

        private void SyncDockActionButtons()
        {
            bool paused = Translator.LogOnlyFlag;
            if (DockPauseButton.Icon is SymbolIcon pauseIcon)
            {
                pauseIcon.Symbol = paused ? SymbolRegular.Play20 : SymbolRegular.Pause20;
                pauseIcon.Filled = paused;
            }
            DockPauseButton.SetResourceReference(ContentProperty, paused ? "Loc.Common.Resume" : "Loc.Common.Pause");

            bool isLive = IsPresentationActive;
            if (DockTvButton.Icon is SymbolIcon tvIcon)
                tvIcon.Filled = isLive;
            DockTvButton.SetResourceReference(ContentProperty, isLive ? "Loc.Tv.LiveBadge" : "Loc.Tv.Launch");
            if (isLive)
                DockTvButton.SetResourceReference(ForegroundProperty, "App.StatusListening");
            else
                DockTvButton.ClearValue(ForegroundProperty);
        }

        private async Task PromptDisplayProfileIfNeededAsync()
        {
            var setting = Translator.Setting;
            if (!IsLoaded || setting == null || setting.HasChosenDisplayProfile || DialogHostContainer.Visibility == Visibility.Visible)
                return;

            DisplayProfile chosen = setting.DisplayProfile;
            ContentDialog? dialog = null;

            Button CreateChoiceCard(SymbolRegular icon, string titleKey, string descKey, DisplayProfile profile)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var sym = new SymbolIcon(icon)
                {
                    FontSize = 28,
                    Margin = new Thickness(0, 0, 14, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                sym.SetResourceReference(ForegroundProperty, "AccentTextFillColorPrimaryBrush");
                Grid.SetColumn(sym, 0);

                var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var title = new System.Windows.Controls.TextBlock
                {
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                };
                title.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty, titleKey);
                var desc = new System.Windows.Controls.TextBlock
                {
                    Margin = new Thickness(0, 3, 0, 0),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap
                };
                desc.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty, descKey);
                desc.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                textStack.Children.Add(title);
                textStack.Children.Add(desc);
                Grid.SetColumn(textStack, 1);

                grid.Children.Add(sym);
                grid.Children.Add(textStack);

                var btn = new Button
                {
                    MinHeight = 76,
                    Margin = new Thickness(0, 0, 0, 10),
                    Padding = new Thickness(16, 12, 16, 12),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Appearance = ControlAppearance.Secondary,
                    CornerRadius = new CornerRadius(10),
                    Content = grid
                };
                btn.Click += (_, _) =>
                {
                    chosen = profile;
                    dialog?.Hide(ContentDialogResult.Primary);
                };
                return btn;
            }

            var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            panel.Children.Add(CreateChoiceCard(SymbolRegular.Desktop24, "Loc.Display.Desktop", "Loc.Display.DesktopDesc", DisplayProfile.Desktop));
            panel.Children.Add(CreateChoiceCard(SymbolRegular.Tv24, "Loc.Display.InteractiveTv", "Loc.Display.InteractiveTvDesc", DisplayProfile.InteractiveTv));

            var hint = new System.Windows.Controls.TextBlock
            {
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap
            };
            hint.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty, "Loc.Display.PromptHint");
            hint.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            panel.Children.Add(hint);

            dialog = new ContentDialog
            {
                Title = AppError.Localize("Loc.Display.PromptTitle", "Choose Your Screen Mode"),
                Content = panel,
                IsFooterVisible = false,
                DialogMaxWidth = 520,
                DialogHost = DialogHostContainer,
                Padding = new Thickness(10, 6, 10, 8)
            };

            DialogHostContainer.Visibility = Visibility.Visible;
            try
            {
                var result = await dialog.ShowAsync();
                SelectDisplayProfile(chosen, fromUserChoice: result == ContentDialogResult.Primary);
            }
            catch (Exception ex)
            {
                AppError.Log("MainWindow.PromptDisplayProfile", ex);
                SelectDisplayProfile(DisplayProfile.Desktop, fromUserChoice: false);
            }
            finally
            {
                DialogHostContainer.Visibility = Visibility.Collapsed;
            }
        }

        public Task PromptMissingSpeechPacksIfNeededAsync()
        {
            if (_hasPromptedMissingSpeechPacks || !IsLoaded || !Translator.HasMissingLiveCaptionsSpeechPacks)
                return Task.CompletedTask;

            _hasPromptedMissingSpeechPacks = true;
            return ShowSpeechPackManagerDialogAsync(isStartupPrompt: true);
        }

        public async Task<bool> ShowSpeechPackManagerDialogAsync(bool isStartupPrompt = false)
        {
            if (!IsLoaded || _isManagingSpeechPacks || DialogHostContainer.Visibility == Visibility.Visible)
                return false;

            _isManagingSpeechPacks = true;
            using var dialogCts = new CancellationTokenSource();
            CancellationTokenSource? opCts = null;
            bool anyInstalled = false;

            try
            {
                string title = AppError.Localize(
                    isStartupPrompt ? "Loc.SpeechPack.StartupTitle" : "Loc.SpeechPack.ManagerTitle",
                    isStartupPrompt ? "Install Windows LiveCaptions Language Pack" : "Windows LiveCaptions Language Packs");
                string desc = AppError.Localize(
                    isStartupPrompt ? "Loc.SpeechPack.StartupDesc" : "Loc.SpeechPack.ManagerDesc",
                    isStartupPrompt
                        ? "No Windows LiveCaptions speech pack was found on this device. Select one or more spoken languages to download and install directly from Microsoft."
                        : "Download and install official Microsoft LiveCaptions speech packs without Windows Settings / Store.");

                var descText = new System.Windows.Controls.TextBlock
                {
                    Text = desc,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 10)
                };
                descText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

                var listPanel = new StackPanel();
                var listScroll = new ScrollViewer
                {
                    MaxHeight = 230,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Padding = new Thickness(6, 4, 6, 4),
                    Content = listPanel
                };
                var listBorder = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 0, 10),
                    Child = listScroll
                };
                listBorder.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush");
                listBorder.SetResourceReference(Border.BorderBrushProperty, "ControlElevationBorderBrush");

                var provisionCheck = new CheckBox
                {
                    IsChecked = LiveCaptionsSpeechPackManager.IsCurrentProcessAdmin(),
                    Margin = new Thickness(0, 0, 0, 8),
                    Content = AppError.Localize("Loc.SpeechPack.InstallAllUsers",
                        "Install for all users (recommended when setting up as Administrator)")
                };

                var statusLabel = new System.Windows.Controls.TextBlock
                {
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6),
                    Visibility = Visibility.Collapsed
                };
                statusLabel.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

                var progressBar = new System.Windows.Controls.ProgressBar
                {
                    Height = 6,
                    Minimum = 0,
                    Maximum = 100,
                    Margin = new Thickness(0, 0, 0, 10),
                    Visibility = Visibility.Collapsed
                };

                var installSelectedBtn = new Button
                {
                    Appearance = ControlAppearance.Primary,
                    IsEnabled = false,
                    MinHeight = 36,
                    Padding = new Thickness(16, 0, 16, 0),
                    Content = AppError.Localize("Loc.SpeechPack.InstallBtn", "Download & Install")
                };
                var localFileBtn = new Button
                {
                    Appearance = ControlAppearance.Secondary,
                    MinHeight = 36,
                    Margin = new Thickness(0, 0, 6, 0),
                    Content = AppError.Localize("Loc.SpeechPack.InstallLocalBtn", "From File (.zip / .msix)")
                };
                var winSettingsBtn = new Button
                {
                    Appearance = ControlAppearance.Secondary,
                    MinHeight = 36,
                    Margin = new Thickness(0, 0, 6, 0),
                    Content = AppError.Localize("Loc.SpeechPack.OpenWindowsSettings", "Windows Settings")
                };
                var closeBtn = new Button
                {
                    Appearance = ControlAppearance.Secondary,
                    MinHeight = 36,
                    Margin = new Thickness(6, 0, 0, 0),
                    Content = AppError.Localize("Loc.Common.Cancel", "Close")
                };

                var actionsRow = new WrapPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                actionsRow.Children.Add(localFileBtn);
                actionsRow.Children.Add(winSettingsBtn);
                actionsRow.Children.Add(installSelectedBtn);
                actionsRow.Children.Add(closeBtn);

                var rootPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
                rootPanel.Children.Add(descText);
                rootPanel.Children.Add(listBorder);
                rootPanel.Children.Add(provisionCheck);
                rootPanel.Children.Add(statusLabel);
                rootPanel.Children.Add(progressBar);
                rootPanel.Children.Add(actionsRow);

                var dialog = new ContentDialog
                {
                    Title = title,
                    Content = rootPanel,
                    IsFooterVisible = false,
                    DialogMaxWidth = 560,
                    DialogHost = DialogHostContainer,
                    Padding = new Thickness(10, 6, 10, 8)
                };

                var selectedEntries = new List<(CheckBox Box, SpeechPackCatalogEntry Entry)>();
                bool isWorking = false;

                void UpdateInstallButtonState()
                {
                    if (isWorking)
                    {
                        installSelectedBtn.IsEnabled = true;
                        installSelectedBtn.Appearance = ControlAppearance.Secondary;
                        installSelectedBtn.Content = AppError.Localize("Loc.Common.Cancel", "Cancel");
                    }
                    else
                    {
                        int count = selectedEntries.Count(x => x.Box.IsChecked == true);
                        installSelectedBtn.IsEnabled = count > 0;
                        installSelectedBtn.Appearance = ControlAppearance.Primary;
                        string baseText = AppError.Localize("Loc.SpeechPack.InstallBtn", "Download & Install");
                        installSelectedBtn.Content = count > 0 ? $"{baseText} ({count})" : baseText;
                    }
                    localFileBtn.IsEnabled = !isWorking;
                    winSettingsBtn.IsEnabled = !isWorking;
                    provisionCheck.IsEnabled = !isWorking;
                    foreach (var (box, _) in selectedEntries)
                    {
                        if (box.Tag is not string state || state != "installed")
                            box.IsEnabled = !isWorking;
                    }
                }

                async Task LoadCatalogAsync()
                {
                    selectedEntries.Clear();
                    listPanel.Children.Clear();
                    var loadingText = new System.Windows.Controls.TextBlock
                    {
                        Margin = new Thickness(8, 12, 8, 12),
                        Text = AppError.Localize("Loc.SpeechPack.LoadingCatalog", "Loading official Microsoft speech pack catalog…")
                    };
                    loadingText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                    listPanel.Children.Add(loadingText);
                    UpdateInstallButtonState();

                    try
                    {
                        var installedSet = LiveCaptionsHandler.GetInstalledCaptionLanguages()
                            .Select(o => o.Tag)
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);

                        var catalog = await LiveCaptionsSpeechPackManager.FetchCatalogAsync(
                            Translator.Setting?.LiveCaptionsCatalogUrl, dialogCts.Token);

                        listPanel.Children.Clear();
                        if (catalog.Count == 0)
                        {
                            var emptyText = new System.Windows.Controls.TextBlock
                            {
                                Margin = new Thickness(8, 10, 8, 10),
                                TextWrapping = TextWrapping.Wrap,
                                Text = AppError.Localize("Loc.SpeechPack.CatalogEmpty",
                                    "No compatible packages were found for this CPU architecture. Use local .msix/.zip files or Windows Settings.")
                            };
                            listPanel.Children.Add(emptyText);
                            return;
                        }

                        string installedBadge = AppError.Localize("Loc.TwoWay.WhisperInstalled", "Installed");
                        foreach (var entry in catalog)
                        {
                            bool isInstalled = installedSet.Contains(entry.LanguageTag);
                            var cb = new CheckBox
                            {
                                Margin = new Thickness(4, 3, 4, 3),
                                MinHeight = 32,
                                IsChecked = isInstalled,
                                IsEnabled = !isInstalled,
                                Tag = isInstalled ? "installed" : "available",
                                Content = isInstalled
                                    ? $"{entry.Label}  ({installedBadge})"
                                    : $"{entry.Label}  (v{entry.Version})"
                            };
                            if (!isInstalled)
                            {
                                cb.Checked += (_, _) => UpdateInstallButtonState();
                                cb.Unchecked += (_, _) => UpdateInstallButtonState();
                            }
                            selectedEntries.Add((cb, entry));
                            listPanel.Children.Add(cb);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        AppError.Log("SpeechPack.FetchCatalog", ex);
                        listPanel.Children.Clear();
                        var errStack = new StackPanel { Margin = new Thickness(8) };
                        errStack.Children.Add(new System.Windows.Controls.TextBlock
                        {
                            TextWrapping = TextWrapping.Wrap,
                            Text = $"{AppError.Localize("Loc.SpeechPack.CatalogError", "Could not load online catalog:")} {AppError.FormatUserMessage(ex)}"
                        });
                        var retryBtn = new Button
                        {
                            Margin = new Thickness(0, 8, 0, 0),
                            Content = AppError.Localize("Loc.History.Refresh", "Retry")
                        };
                        retryBtn.Click += async (_, _) => await LoadCatalogAsync();
                        errStack.Children.Add(retryBtn);
                        listPanel.Children.Add(errStack);
                    }
                    finally
                    {
                        UpdateInstallButtonState();
                    }
                }

                Task<bool> ConfirmElevationPromptAsync(string reason)
                {
                    return Dispatcher.InvokeAsync(async () =>
                    {
                        var box = new Wpf.Ui.Controls.MessageBox
                        {
                            Owner = this,
                            Title = AppError.Localize("Loc.SpeechPack.ElevateTitle", "Administrator Permission Needed"),
                            Content = AppError.Localize("Loc.SpeechPack.ElevateBody",
                                "Windows blocked installing this speech pack for a standard user account. Retry as Administrator to install for all users on this device?"),
                            PrimaryButtonText = AppError.Localize("Loc.SpeechPack.ElevateBtn", "Install as Administrator"),
                            CloseButtonText = AppError.Localize("Loc.Common.Cancel", "Cancel")
                        };
                        return await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary;
                    }).Task.Unwrap();
                }

                var progress = new Progress<SpeechPackProgress>(p =>
                {
                    statusLabel.Visibility = Visibility.Visible;
                    progressBar.Visibility = Visibility.Visible;
                    string tagLabel = string.IsNullOrEmpty(p.LanguageTag) ? string.Empty : $" — {p.LanguageTag}";
                    if (p.Stage == "download")
                    {
                        progressBar.IsIndeterminate = !p.TotalBytes.HasValue;
                        progressBar.Value = p.Percent;
                        statusLabel.Text = p.TotalBytes.HasValue
                            ? $"{p.CurrentIndex}/{p.TotalCount}{tagLabel} — {p.Percent:F0}%"
                            : $"{p.CurrentIndex}/{p.TotalCount}{tagLabel} — {p.BytesReceived / (1024.0 * 1024.0):F1} MB";
                    }
                    else if (p.Stage == "extract")
                    {
                        progressBar.IsIndeterminate = true;
                        statusLabel.Text = $"{p.CurrentIndex}/{p.TotalCount}{tagLabel} — {AppError.Localize("Loc.SpeechPack.StageExtract", "Extracting package…")}";
                    }
                    else
                    {
                        progressBar.IsIndeterminate = true;
                        statusLabel.Text = AppError.Localize("Loc.SpeechPack.StageInstall", "Installing Windows LiveCaptions speech pack(s)…");
                    }
                });

                async Task RunInstallFlowAsync(Func<CancellationToken, Task<SpeechPackInstallResult>> work)
                {
                    isWorking = true;
                    opCts = new CancellationTokenSource();
                    statusLabel.Visibility = Visibility.Visible;
                    progressBar.Visibility = Visibility.Visible;
                    progressBar.IsIndeterminate = true;
                    UpdateInstallButtonState();

                    try
                    {
                        var result = await work(opCts.Token);
                        if (result.InstalledTags.Count > 0)
                        {
                            anyInstalled = true;
                            Translator.ApplyInstalledSpeechPacks(result.InstalledTags);
                            string doneTpl = AppError.Localize("Loc.SpeechPack.InstallSuccess",
                                "Installed speech pack(s): {0}");
                            string list = string.Join(", ", result.InstalledTags);
                            SnackbarHost.Show("OK",
                                doneTpl.Contains("{0}", StringComparison.Ordinal) ? string.Format(doneTpl, list) : $"{doneTpl} {list}",
                                SnackbarType.Success,
                                timeout: 4,
                                closeButton: true);
                        }

                        if (result.Succeeded)
                        {
                            dialog.Hide(ContentDialogResult.Primary);
                            return;
                        }

                        if (!result.UserCancelled && !string.IsNullOrWhiteSpace(result.Message))
                        {
                            statusLabel.Text = result.Message;
                            AppError.LogWarn("SpeechPack.Install", result.Message);
                            SnackbarHost.Show(
                                AppError.Localize("Loc.Error.Title", "Error"),
                                result.Message,
                                SnackbarType.Error,
                                timeout: 6,
                                closeButton: true);
                        }
                        await LoadCatalogAsync();
                    }
                    catch (OperationCanceledException)
                    {
                        statusLabel.Text = AppError.Localize("Loc.SpeechPack.Cancelled", "Installation cancelled.");
                    }
                    catch (Exception ex)
                    {
                        statusLabel.Text = AppError.FormatUserMessage(ex);
                        AppError.NotifyOperator("SpeechPack.Install", ex, showSnackbar: true);
                    }
                    finally
                    {
                        opCts?.Dispose();
                        opCts = null;
                        isWorking = false;
                        progressBar.Visibility = Visibility.Collapsed;
                        progressBar.IsIndeterminate = false;
                        UpdateInstallButtonState();
                    }
                }

                installSelectedBtn.Click += async (_, _) =>
                {
                    if (isWorking)
                    {
                        opCts?.Cancel();
                        return;
                    }

                    var chosen = selectedEntries
                        .Where(x => x.Box.IsChecked == true && x.Box.Tag is string s && s != "installed")
                        .Select(x => x.Entry)
                        .ToList();
                    if (chosen.Count == 0)
                        return;

                    bool allUsers = provisionCheck.IsChecked == true;
                    await RunInstallFlowAsync(ct => LiveCaptionsSpeechPackManager.DownloadAndInstallAsync(
                        chosen, allUsers, progress, ConfirmElevationPromptAsync, ct));
                };

                localFileBtn.Click += async (_, _) =>
                {
                    if (isWorking)
                        return;

                    var picker = new OpenFileDialog
                    {
                        Multiselect = true,
                        Filter = "Windows Speech Pack (*.zip;*.msix;*.msixbundle;*.appx;*.cab)|*.zip;*.msix;*.msixbundle;*.appx;*.cab|All files (*.*)|*.*"
                    };
                    if (picker.ShowDialog(this) != true || picker.FileNames.Length == 0)
                        return;

                    bool allUsers = provisionCheck.IsChecked == true;
                    await RunInstallFlowAsync(ct => LiveCaptionsSpeechPackManager.InstallLocalFilesAsync(
                        picker.FileNames, allUsers, progress, ConfirmElevationPromptAsync, ct));
                };

                winSettingsBtn.Click += async (_, _) =>
                {
                    if (isWorking)
                        return;
                    dialog.Hide(ContentDialogResult.None);
                    await OpenWindowsLiveCaptionsSettingsAsync();
                };

                closeBtn.Click += (_, _) =>
                {
                    if (isWorking)
                    {
                        opCts?.Cancel();
                        return;
                    }
                    dialog.Hide(ContentDialogResult.None);
                };

                DialogHostContainer.Visibility = Visibility.Visible;
                _ = LoadCatalogAsync();
                await dialog.ShowAsync();
                return anyInstalled;
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SpeechPack.Dialog", ex, showSnackbar: true);
                return anyInstalled;
            }
            finally
            {
                dialogCts.Cancel();
                opCts?.Cancel();
                opCts?.Dispose();
                DialogHostContainer.Visibility = Visibility.Collapsed;
                _isManagingSpeechPacks = false;

                // Resume LiveCaptions if it was stopped prior to a cancelled/failed install and speech packs exist.
                if (!anyInstalled && !Translator.IsAudioPipelineActive &&
                    !Translator.HasMissingLiveCaptionsSpeechPacks && Translator.Window == null)
                {
                    Translator.ResetLiveCaptionsRestartGuard();
                    _ = Translator.BeginInitializeLiveCaptionsAsync("LiveCaptions.ResumeAfterDialog");
                }
            }
        }

        public static async Task OpenWindowsLiveCaptionsSettingsAsync()
        {
            try
            {
                if (Translator.Window == null)
                {
                    Translator.ResetLiveCaptionsRestartGuard();
                    await Task.Run(() => Translator.InitializeLiveCaptions());
                }

                if (Translator.Window == null)
                    return;

                LiveCaptionsHandler.RestoreLiveCaptions(Translator.Window);
                await Task.Delay(250);
                LiveCaptionsHandler.ClickSettingsButton(Translator.Window);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("OpenWindowsLiveCaptionsSettings", ex, showSnackbar: true);
            }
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