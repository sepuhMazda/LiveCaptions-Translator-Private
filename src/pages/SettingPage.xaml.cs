using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.audio;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator
{
    public partial class SettingPage : Page
    {
        private static SettingWindow? SettingWindow;

        private sealed class MonitorOption
        {
            public string DeviceName { get; init; } = string.Empty;
            public string Label { get; init; } = string.Empty;
        }

        private sealed class AudioOption
        {
            public string DeviceId { get; init; } = string.Empty;
            public string Label { get; init; } = string.Empty;
        }

        private bool isInitializing = true;
        private bool isSwitchingCaptionLanguage = false;
        private bool isOneWaySourceFallback = false;
        private bool? isCompactWidth;
        private bool? isMediumWidth;
        private CancellationTokenSource? whisperDownloadCts;

        public SettingPage()
        {
            InitializeComponent();
            DataContext = Translator.Setting;

            Loaded += (_, _) =>
            {
                (Application.Current.MainWindow as MainWindow)?.AutoHeightAdjust(
                    maxHeight: (int)Application.Current.MainWindow.MinHeight);
                if (Translator.Setting != null)
                {
                    Translator.Setting.PropertyChanged -= OnSettingPropertyChanged;
                    Translator.Setting.PropertyChanged += OnSettingPropertyChanged;
                    Translator.Setting.TwoWay.PropertyChanged -= OnTwoWayPropertyChanged;
                    Translator.Setting.TwoWay.PropertyChanged += OnTwoWayPropertyChanged;
                    Translator.Setting.TvWindow.PropertyChanged -= OnTvWindowPropertyChanged;
                    Translator.Setting.TvWindow.PropertyChanged += OnTvWindowPropertyChanged;
                }
                Translator.CaptionLanguageChanged -= OnCaptionLanguageChanged;
                Translator.CaptionLanguageChanged += OnCaptionLanguageChanged;
                RefreshControlsState();
                ApplyResponsiveLayout(ActualWidth);
                MainWindow.NotifyProtectedSettingLoadIfNeeded();
            };
            Unloaded += (_, _) =>
            {
                if (Translator.Setting != null)
                {
                    Translator.Setting.PropertyChanged -= OnSettingPropertyChanged;
                    Translator.Setting.TwoWay.PropertyChanged -= OnTwoWayPropertyChanged;
                    Translator.Setting.TvWindow.PropertyChanged -= OnTvWindowPropertyChanged;
                }
                Translator.CaptionLanguageChanged -= OnCaptionLanguageChanged;
            };

            UILangBox.ItemsSource = LocalizationManager.SupportedUILanguages;
            TranslateAPIBox.ItemsSource = Translator.Setting?.Configs.Keys;
            LoadAPISetting();
            RefreshControlsState();
            isInitializing = false;
        }

        private void RefreshControlsState()
        {
            isInitializing = true;
            try
            {
                if (Translator.Setting != null)
                {
                    AppThemeBox.SelectedIndex = Math.Clamp((int)Translator.Setting.AppTheme, 0, 2);
                    DisplayProfileBox.SelectedIndex = Math.Clamp((int)Translator.Setting.DisplayProfile, 0, 1);
                    UpdateDisplayProfileLayout();
                    TvThemeBox.SelectedIndex = Math.Clamp((int)Translator.Setting.TvWindow.Theme, 0, 2);
                    TvTwoWayLayoutBox.SelectedIndex = Math.Clamp((int)Translator.Setting.TvWindow.TwoWayLayout, 0, 1);
                    PowerUserSwitch.IsChecked = Translator.Setting.IsPowerUserMode;
                    UpdatePowerUserLockBadge();

                    var twoWay = Translator.Setting.TwoWay;
                    SyncTwoWayLanguageBoxes();
                    TwoWayTopologyBox.SelectedIndex = Math.Clamp((int)twoWay.AudioTopology, 0, 1);
                    TwoWayEngineBox.SelectedIndex = Math.Clamp((int)twoWay.EngineProvider, 0, 2);
                    GeminiApiKeyBox.Password = twoWay.GeminiApiKey;
                    SttApiKeyBox.Password = twoWay.SttApiKey;
                    UpdateTranslationModePanels();
                    UpdateTwoWayEnginePanels();
                    UpdateWhisperStatusDisplay();
                }

                RefreshMonitorList();
                RefreshSourceLanguageList();
                SyncTargetLanguageBox();
                RefreshAudioDeviceLists();
                LiveCaptionsAudioBox.SelectedIndex = (int)Translator.EffectiveAudioSource - 1;
                UpdateLiveCaptionsButtonLabel();
                UpdateDbPathDisplay();
                UpdateWhisperPathDisplay();
            }
            finally
            {
                isInitializing = false;
            }
        }

        private void RefreshMonitorList()
        {
            string autoLabel = Application.Current?.TryFindResource("Loc.Setting.TvAutoMonitor") as string
                               ?? "Auto (External TV / Primary)";
            var options = new List<MonitorOption>
            {
                new() { DeviceName = string.Empty, Label = autoLabel }
            };
            foreach (var mon in MonitorManager.GetMonitors())
                options.Add(new MonitorOption { DeviceName = mon.DeviceName, Label = mon.FriendlyName });

            TvMonitorBox.ItemsSource = options;
            string selected = Translator.Setting?.TvWindow.TargetMonitorDevice ?? string.Empty;
            TvMonitorBox.SelectedItem = options.FirstOrDefault(o =>
                string.Equals(o.DeviceName, selected, StringComparison.OrdinalIgnoreCase)) ?? options[0];
        }

        private static Dictionary<string, string> GetActiveSupportedLanguages()
        {
            var setting = Translator.Setting;
            var config = setting != null && setting.Configs.ContainsKey(setting.ApiName)
                ? setting[setting.ApiName]
                : null;
            return TranslateAPIConfig.GetSupportedLanguages(config);
        }

        private static void PopulateLanguageBox(
            ComboBox box,
            IEnumerable<string> candidateTags,
            string? selectedTag,
            Func<string, string>? formatLabel = null)
        {
            var options = LocalizationManager.BuildOrderedLanguageOptions(candidateTags, selectedTag, formatLabel);
            box.ItemsSource = options;
            box.SelectedItem = options.FirstOrDefault(o =>
                string.Equals(o.Tag, selectedTag, StringComparison.OrdinalIgnoreCase)) ?? options.FirstOrDefault();
        }

        private void SyncTwoWayLanguageBoxes()
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;
            var keys = TranslateAPIConfig.SupportedLanguages.Keys;
            PopulateLanguageBox(TwoWayLangABox, keys, twoWay.LanguageA);
            PopulateLanguageBox(TwoWayLangBBox, keys, twoWay.LanguageB);
        }

        private void SetOneWayControlsEnabled(bool enabled)
        {
            SourceLangBox.IsEnabled = enabled;
            RefreshSourceLangButton.IsEnabled = enabled;
            AddSourceLangButton.IsEnabled = enabled;
            SwapOneWayLangButton.IsEnabled = enabled;
            TargetLangBox.IsEnabled = enabled;
        }

        private void RefreshSourceLanguageList()
        {
            var installedTags = LiveCaptionsHandler.GetInstalledCaptionLanguages().Select(l => l.Tag).ToList();
            var candidates = GetActiveSupportedLanguages().Keys.Concat(installedTags);
            string current = Translator.GetEffectiveOneWaySourceLanguage();

            PopulateLanguageBox(SourceLangBox, candidates, current, tag =>
            {
                string label = LocalizationManager.FormatLanguageLabel(tag);
                return Translator.NeedsSttFallbackForSpokenLanguage(tag, installedTags)
                    ? $"{label} (Whisper)"
                    : label;
            });

            isOneWaySourceFallback = Translator.IsOneWaySttFallbackActive ||
                                     (!string.IsNullOrWhiteSpace(current) && Translator.NeedsSttFallbackForSpokenLanguage(current, installedTags));
            SourceLangLabel.SetResourceReference(
                System.Windows.Controls.TextBlock.TextProperty,
                isOneWaySourceFallback ? "Loc.Setting.SourceLanguageFallback" : "Loc.Setting.SourceLanguage");
            UpdateActiveEngineStatus();
        }

        private void UpdateActiveEngineStatus()
        {
            var setting = Translator.Setting;
            if (setting == null)
                return;

            string api = string.IsNullOrWhiteSpace(setting.ApiName) ? "Google" : setting.ApiName;
            var provider = setting.TwoWay.EngineProvider;
            string sttSummary = provider switch
            {
                TwoWayEngineProvider.GeminiAudio => "Gemini Audio",
                TwoWayEngineProvider.OpenAiCompatibleStt => $"{api} · STT API",
                _ => $"{api} · Whisper"
            };

            bool useStt = setting.TwoWay.Enabled || isOneWaySourceFallback || Translator.IsOneWaySttFallbackActive;
            string prefix = AppError.Localize("Loc.Setting.ActiveEnginePrefix", "Engine");
            string text = $"{prefix}: {(useStt ? sttSummary : api)}";
            ActiveEngineText.Text = text;
            ActiveEngineBadge.ToolTip = text;
        }

        private async void SourceLangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || isSwitchingCaptionLanguage || SourceLangBox.SelectedItem is not CaptionLanguageOption option)
                return;

            if (string.Equals(option.Tag, Translator.GetEffectiveOneWaySourceLanguage(), StringComparison.OrdinalIgnoreCase))
                return;

            isSwitchingCaptionLanguage = true;
            SetOneWayControlsEnabled(false);
            try
            {
                bool isLeftA = Translator.Setting?.OneWayReversed != true;
                if (Translator.NeedsSttEngineForSlot(isLeftA, option.Tag) &&
                    Application.Current.MainWindow is MainWindow mw)
                {
                    if (!await mw.EnsureSttEngineReadyAsync())
                    {
                        bool prevInit = isInitializing;
                        isInitializing = true;
                        RefreshSourceLanguageList();
                        isInitializing = prevInit;
                        return;
                    }
                }

                var (usedFallback, spoken) = Translator.SetOneWaySourceLanguage(option.Tag);
                UpdateLiveCaptionsButtonLabel();
                isOneWaySourceFallback = usedFallback;
                UpdateActiveEngineStatus();
                if (usedFallback)
                {
                    MainWindow.NotifySpeechPackFallback(spoken);
                }
                else
                {
                    string msg = AppError.Localize("Loc.Setting.SourceLanguageSwitched", "LiveCaptions language switched:");
                    SnackbarHost.Show("OK", $"{msg} {option.Label}", SnackbarType.Success);
                }
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.ChangeCaptionLanguage", ex, showSnackbar: true);
                isInitializing = true;
                RefreshSourceLanguageList();
                isInitializing = false;
            }
            finally
            {
                SetOneWayControlsEnabled(true);
                isSwitchingCaptionLanguage = false;
            }
        }

        private void RefreshSourceLanguages_Click(object sender, RoutedEventArgs e)
        {
            isInitializing = true;
            RefreshSourceLanguageList();
            isInitializing = false;
        }

        private async void AddSourceLanguage_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (Application.Current.MainWindow is MainWindow mw)
                {
                    await mw.ShowSpeechPackManagerDialogAsync(isStartupPrompt: false);
                }
                else
                {
                    await MainWindow.OpenWindowsLiveCaptionsSettingsAsync();
                }

                bool prevInit = isInitializing;
                isInitializing = true;
                RefreshSourceLanguageList();
                SyncTargetLanguageBox();
                isInitializing = prevInit;
                UpdateLiveCaptionsButtonLabel();
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.AddSourceLanguage", ex, showSnackbar: true);
            }
        }

        private void ResetLiveCaptionsCatalogUrl_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting == null)
                return;
            Translator.Setting.LiveCaptionsCatalogUrl = Setting.DefaultLiveCaptionsCatalogUrl;
        }

        private void UpdateLiveCaptionsButtonLabel()
        {
            if (Translator.Window == null)
            {
                LiveCaptionsButton.IsEnabled = false;
                ButtonText.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty, "Loc.Setting.Show");
                return;
            }

            LiveCaptionsButton.IsEnabled = true;
            try
            {
                bool isHidden = LiveCaptionsHandler.IsLiveCaptionsHidden(Translator.Window);
                ButtonText.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty,
                    isHidden ? "Loc.Setting.Show" : "Loc.Setting.Hide");
            }
            catch
            {
                ButtonText.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty, "Loc.Setting.Show");
            }
        }

        private void UpdateDbPathDisplay()
        {
            string path = SQLiteHistoryLogger.GetDatabaseFilePath();
            DbPathText.Text = path;
            DbPathText.ToolTip = path;
        }

        private void UpdateWhisperPathDisplay()
        {
            string path = Translator.Setting?.TwoWay.ResolveLocalWhisperDirectory() ?? string.Empty;
            WhisperPathText.Text = path;
            WhisperPathText.ToolTip = path;
        }

        private void LiveCaptionsButton_click(object sender, RoutedEventArgs e)
        {
            if (Translator.Window == null)
                return;

            try
            {
                bool isHide = LiveCaptionsHandler.IsLiveCaptionsHidden(Translator.Window);
                if (isHide)
                    LiveCaptionsHandler.RestoreLiveCaptions(Translator.Window);
                else
                    LiveCaptionsHandler.HideLiveCaptions(Translator.Window);

                UpdateLiveCaptionsButtonLabel();
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.ToggleLiveCaptions", ex, showSnackbar: true);
            }
        }

        private async void RestartLiveCaptions_Click(object sender, RoutedEventArgs e) =>
            await ReconnectLiveCaptionsAsync(() => (Application.Current.MainWindow as MainWindow)?.FixLiveCaptionsAsync()
                                                   ?? Task.CompletedTask);

        private async void LiveCaptionsAudioBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || LiveCaptionsAudioBox.SelectedIndex < 0)
                return;

            var source = (LiveCaptionsAudioSource)(LiveCaptionsAudioBox.SelectedIndex + 1);
            await ReconnectLiveCaptionsAsync(() => Translator.SetAudioSourceAsync(source));
        }

        private async Task ReconnectLiveCaptionsAsync(Func<Task> reconnect)
        {
            LiveCaptionsAudioBox.IsEnabled = false;
            RestartLiveCaptionsButton.IsEnabled = false;
            RestartLiveCaptionsButton.SetResourceReference(ContentControl.ContentProperty, "Loc.Common.Working");
            try
            {
                await reconnect();
                UpdateLiveCaptionsButtonLabel();
                string alert = Translator.Caption?.OperatorAlertMessage ?? string.Empty;
                if (Translator.Window != null)
                    SnackbarHost.Show("OK", AppError.Localize("Loc.LiveCaptions.Ready", "Captions are ready."), SnackbarType.Success);
                else if (Translator.IsLiveCaptionsAlert(alert))
                    SnackbarHost.Show(AppError.Localize("Loc.Error.Title", "LiveCaptions Translator"), alert, SnackbarType.Warning,
                        timeout: 6, closeButton: true);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.RestartLiveCaptions", ex, showSnackbar: true);
            }
            finally
            {
                RestartLiveCaptionsButton.SetResourceReference(ContentControl.ContentProperty, "Loc.Setting.Restart");
                RestartLiveCaptionsButton.IsEnabled = true;
                LiveCaptionsAudioBox.IsEnabled = true;
            }
        }

        private void TranslateAPIBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            LoadAPISetting();

        private async void TargetLangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || isSwitchingCaptionLanguage || Translator.Setting == null ||
                TargetLangBox.SelectedItem is not CaptionLanguageOption option)
                return;

            if (string.Equals(option.Tag, Translator.Setting.TargetLanguage, StringComparison.OrdinalIgnoreCase))
                return;

            isSwitchingCaptionLanguage = true;
            SetOneWayControlsEnabled(false);
            try
            {
                bool isLeftA = Translator.Setting.OneWayReversed;
                if (Translator.NeedsSttEngineForSlot(isLeftA, option.Tag) &&
                    Application.Current.MainWindow is MainWindow mw &&
                    !await mw.EnsureSttEngineReadyAsync())
                {
                    bool prevInit = isInitializing;
                    isInitializing = true;
                    SyncTargetLanguageBox();
                    isInitializing = prevInit;
                    return;
                }

                var (usedFallback, spoken) = Translator.SetLanguageSlot(isLeftA, option.Tag);
                UpdateLiveCaptionsButtonLabel();
                isOneWaySourceFallback = usedFallback;
                UpdateActiveEngineStatus();
                if (usedFallback)
                    MainWindow.NotifySpeechPackFallback(spoken);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.ChangeTargetLanguage", ex, showSnackbar: true);
                isInitializing = true;
                SyncTargetLanguageBox();
                isInitializing = false;
            }
            finally
            {
                SetOneWayControlsEnabled(true);
                isSwitchingCaptionLanguage = false;
            }
        }

        private async void SwapOneWayLangButton_Click(object sender, RoutedEventArgs e)
        {
            var setting = Translator.Setting;
            if (isInitializing || isSwitchingCaptionLanguage || setting == null)
                return;

            isSwitchingCaptionLanguage = true;
            SetOneWayControlsEnabled(false);
            try
            {
                if (Translator.NeedsSttEngineForSlot(!setting.OneWayReversed, setting.TargetLanguage) &&
                    Application.Current.MainWindow is MainWindow mw &&
                    !await mw.EnsureSttEngineReadyAsync())
                    return;

                var (usedFallback, spoken) = Translator.SwapLanguageSlots();
                bool prevInit = isInitializing;
                isInitializing = true;
                RefreshSourceLanguageList();
                SyncTargetLanguageBox();
                isInitializing = prevInit;
                UpdateLiveCaptionsButtonLabel();
                isOneWaySourceFallback = usedFallback;
                UpdateActiveEngineStatus();
                if (usedFallback)
                    MainWindow.NotifySpeechPackFallback(spoken);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.SwapOneWayLanguage", ex, showSnackbar: true);
            }
            finally
            {
                SetOneWayControlsEnabled(true);
                isSwitchingCaptionLanguage = false;
            }
        }

        private void SyncTargetLanguageBox()
        {
            if (Translator.Setting == null)
                return;

            PopulateLanguageBox(TargetLangBox, GetActiveSupportedLanguages().Keys, Translator.Setting.TargetLanguage);
        }

        private void OnCaptionLanguageChanged()
        {
            Dispatcher.InvokeAsync(() =>
            {
                bool prevInit = isInitializing;
                isInitializing = true;
                try
                {
                    RefreshSourceLanguageList();
                }
                finally
                {
                    isInitializing = prevInit;
                }
            });
        }

        private void OnSettingPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (Translator.Setting == null)
                return;

            if (e.PropertyName == nameof(Setting.AppTheme))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    bool prevInit = isInitializing;
                    isInitializing = true;
                    try
                    {
                        AppThemeBox.SelectedIndex = Math.Clamp((int)Translator.Setting.AppTheme, 0, 2);
                    }
                    finally
                    {
                        isInitializing = prevInit;
                    }
                });
            }
            else if (e.PropertyName == nameof(Setting.DisplayProfile))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    bool prevInit = isInitializing;
                    isInitializing = true;
                    try
                    {
                        DisplayProfileBox.SelectedIndex = Math.Clamp((int)Translator.Setting.DisplayProfile, 0, 1);
                        UpdateDisplayProfileLayout();
                    }
                    finally
                    {
                        isInitializing = prevInit;
                    }
                });
            }
            else if (e.PropertyName == nameof(Setting.UILanguage))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    bool prevInit = isInitializing;
                    isInitializing = true;
                    try
                    {
                        RefreshMonitorList();
                        RefreshAudioDeviceLists();
                        UpdateActiveEngineStatus();
                        UpdateTvPreview();
                    }
                    finally
                    {
                        isInitializing = prevInit;
                    }
                });
            }
            else if (e.PropertyName == nameof(Setting.ApiName))
            {
                Dispatcher.InvokeAsync(UpdateActiveEngineStatus);
            }
            else if (e.PropertyName is nameof(Setting.TargetLanguage) or nameof(Setting.OneWaySourceLanguage) or nameof(Setting.OneWayReversed))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    bool prevInit = isInitializing;
                    isInitializing = true;
                    try
                    {
                        RefreshSourceLanguageList();
                        SyncTargetLanguageBox();
                    }
                    finally
                    {
                        isInitializing = prevInit;
                    }
                });
            }
        }

        private void OnTvWindowPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (Translator.Setting == null)
                return;

            if (e.PropertyName is nameof(TvWindowState.Theme) or nameof(TvWindowState.TwoWayLayout)
                or nameof(TvWindowState.FontSize) or nameof(TvWindowState.AutoScale4K)
                or nameof(TvWindowState.ShowSourceText))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    bool prevInit = isInitializing;
                    isInitializing = true;
                    try
                    {
                        TvThemeBox.SelectedIndex = Math.Clamp((int)Translator.Setting.TvWindow.Theme, 0, 2);
                        TvTwoWayLayoutBox.SelectedIndex = Math.Clamp((int)Translator.Setting.TvWindow.TwoWayLayout, 0, 1);
                        UpdateTvPreview();
                    }
                    finally
                    {
                        isInitializing = prevInit;
                    }
                });
            }
        }

        private void OnTwoWayPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (Translator.Setting == null)
                return;

            if (e.PropertyName == nameof(TwoWaySetting.Enabled))
            {
                Dispatcher.InvokeAsync(UpdateTranslationModePanels);
            }
            else if (e.PropertyName is nameof(TwoWaySetting.LanguageA) or nameof(TwoWaySetting.LanguageB))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    bool prevInit = isInitializing;
                    isInitializing = true;
                    try
                    {
                        SyncTwoWayLanguageBoxes();
                        UpdateTvPreview();
                    }
                    finally
                    {
                        isInitializing = prevInit;
                    }
                });
            }
            else if (e.PropertyName == nameof(TwoWaySetting.EngineProvider))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    bool prevInit = isInitializing;
                    isInitializing = true;
                    try
                    {
                        TwoWayEngineBox.SelectedIndex = Math.Clamp((int)Translator.Setting.TwoWay.EngineProvider, 0, 2);
                        UpdateTwoWayEnginePanels();
                        UpdateWhisperStatusDisplay();
                        UpdateActiveEngineStatus();
                    }
                    finally
                    {
                        isInitializing = prevInit;
                    }
                });
            }
            else if (e.PropertyName is nameof(TwoWaySetting.LocalWhisperModel) or nameof(TwoWaySetting.LocalWhisperDirectory))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    UpdateWhisperStatusDisplay();
                    UpdateWhisperPathDisplay();
                });
            }
        }

        private void AppThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || AppThemeBox.SelectedIndex < 0)
                return;
            Translator.Setting.AppTheme = (AppThemeMode)AppThemeBox.SelectedIndex;
        }

        private void DisplayProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || DisplayProfileBox.SelectedIndex < 0)
                return;
            var profile = (DisplayProfile)DisplayProfileBox.SelectedIndex;
            if (Application.Current.MainWindow is MainWindow mw)
                mw.SelectDisplayProfile(profile, fromUserChoice: true);
            else
            {
                Translator.Setting.HasChosenDisplayProfile = true;
                Translator.Setting.DisplayProfile = profile;
            }
            UpdateDisplayProfileLayout();
        }

        private void UpdateDisplayProfileLayout()
        {
            bool isTv = Translator.Setting?.DisplayProfile == DisplayProfile.InteractiveTv;
            SettingContentPanel.VerticalAlignment = isTv ? VerticalAlignment.Center : VerticalAlignment.Top;
        }

        private void TvFontDecrease_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting?.TvWindow is { } tv)
                tv.FontSize = Math.Clamp(tv.FontSize - 4, 32, StyleConsts.MAX_TV_FONT_SIZE);
        }

        private void TvFontIncrease_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting?.TvWindow is { } tv)
                tv.FontSize = Math.Clamp(tv.FontSize + 4, 32, StyleConsts.MAX_TV_FONT_SIZE);
        }

        private void ToggleRow_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is not Panel panel)
                return;
            for (var cur = e.OriginalSource as DependencyObject; cur != null && cur != panel;)
            {
                if (cur is ToggleSwitch)
                    return;
                cur = cur is System.Windows.Media.Visual
                    ? System.Windows.Media.VisualTreeHelper.GetParent(cur)
                    : LogicalTreeHelper.GetParent(cur);
            }

            var toggle = panel.Children.OfType<ToggleSwitch>().FirstOrDefault();
            if (toggle is { IsEnabled: true })
            {
                toggle.IsChecked = toggle.IsChecked != true;
                e.Handled = true;
            }
        }

        private void TvThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || TvThemeBox.SelectedIndex < 0)
                return;
            Translator.Setting.TvWindow.Theme = (TvTheme)TvThemeBox.SelectedIndex;
        }

        private void TvTwoWayLayoutBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || TvTwoWayLayoutBox.SelectedIndex < 0)
                return;
            Translator.Setting.TvWindow.TwoWayLayout = (TvTwoWayLayoutMode)TvTwoWayLayoutBox.SelectedIndex;
        }

        private void RefreshAudioDeviceLists()
        {
            string defaultMicLabel = Application.Current?.TryFindResource("Loc.TwoWay.DefaultDevice") as string
                                     ?? "System Default";
            var micOptions = new List<AudioOption> { new() { DeviceId = string.Empty, Label = defaultMicLabel } };
            foreach (var d in AudioDeviceManager.GetCaptureDevices())
                micOptions.Add(new AudioOption { DeviceId = d.Id, Label = d.FriendlyName });

            TwoWayMicBox.ItemsSource = micOptions;
            string savedMic = Translator.Setting?.TwoWay.MicDeviceId ?? string.Empty;
            TwoWayMicBox.SelectedItem = micOptions.FirstOrDefault(o =>
                string.Equals(o.DeviceId, savedMic, StringComparison.OrdinalIgnoreCase)) ?? micOptions[0];

            var loopOptions = new List<AudioOption> { new() { DeviceId = string.Empty, Label = defaultMicLabel } };
            foreach (var d in AudioDeviceManager.GetPlaybackDevices())
                loopOptions.Add(new AudioOption { DeviceId = d.Id, Label = d.FriendlyName });

            TwoWayLoopbackBox.ItemsSource = loopOptions;
            string savedLoop = Translator.Setting?.TwoWay.LoopbackDeviceId ?? string.Empty;
            TwoWayLoopbackBox.SelectedItem = loopOptions.FirstOrDefault(o =>
                string.Equals(o.DeviceId, savedLoop, StringComparison.OrdinalIgnoreCase)) ?? loopOptions[0];
        }

        private void RefreshAudioDevices_Click(object sender, RoutedEventArgs e)
        {
            isInitializing = true;
            RefreshAudioDeviceLists();
            isInitializing = false;
        }

        private void UpdateTranslationModePanels()
        {
            bool isTwoWay = Translator.Setting?.TwoWay.Enabled == true;
            OneWayModeButton.IsChecked = !isTwoWay;
            TwoWayModeButton.IsChecked = isTwoWay;
            OneWayControlsPanel.Visibility = isTwoWay ? Visibility.Collapsed : Visibility.Visible;
            TwoWayControlsPanel.Visibility = isTwoWay ? Visibility.Visible : Visibility.Collapsed;
            TvTwoWayLayoutRow.Visibility = isTwoWay ? Visibility.Visible : Visibility.Collapsed;
            UpdateLiveCaptionsButtonLabel();
            UpdateActiveEngineStatus();
            UpdateTvPreview();
        }

        private void UpdateTvPreview()
        {
            var setting = Translator.Setting;
            if (setting == null)
                return;

            var tv = setting.TvWindow;
            var p = PresentationWindow.GetThemePalette(tv.Theme);
            var bg = PresentationWindow.CreateFrozenBrush(p.BgHex);
            var active = PresentationWindow.CreateFrozenBrush(p.ActiveHex);
            var history = PresentationWindow.CreateFrozenBrush(p.HistoryHex);
            var source = PresentationWindow.CreateFrozenBrush(p.SourceHex);
            var accent = PresentationWindow.CreateFrozenBrush(p.AccentHex);
            var speakerB = PresentationWindow.CreateFrozenBrush(p.SpeakerBHex);
            var deckBg = PresentationWindow.CreateFrozenBrush(p.DeckBgHex);
            var deckBorder = PresentationWindow.CreateFrozenBrush(p.DeckBorderHex);
            var deckBBorder = PresentationWindow.CreateFrozenBrush(p.DeckSpeakerBBorderHex);

            TvPreviewFrame.Background = bg;
            TvPreviewFrame.BorderBrush = deckBorder;

            int pt = Math.Clamp(tv.FontSize, 32, StyleConsts.MAX_TV_FONT_SIZE);
            double t = (pt - 32.0) / (StyleConsts.MAX_TV_FONT_SIZE - 32.0);
            double activeSize = Math.Round(12.0 + t * 14.0, 1);
            double sourceSize = Math.Round(Math.Max(9.5, activeSize * 0.62), 1);
            double historySize = Math.Round(Math.Max(9.5, activeSize * 0.56), 1);

            string tag4K = AppError.Localize("Loc.Setting.TvPreview4KTag", "4K Auto");
            TvPreviewMetaText.Text = tv.AutoScale4K ? $"{pt} pt · {tag4K}" : $"{pt} pt";

            bool isSplit = setting.TwoWay.Enabled && tv.TwoWayLayout == TvTwoWayLayoutMode.SplitBilingual5050;
            TvPreviewUnified.Visibility = isSplit ? Visibility.Collapsed : Visibility.Visible;
            TvPreviewSplit.Visibility = isSplit ? Visibility.Visible : Visibility.Collapsed;

            if (!isSplit)
            {
                TvPreviewHistory.Foreground = history;
                TvPreviewHistory.FontSize = historySize;
                TvPreviewDeck.Background = deckBg;
                TvPreviewDeck.BorderBrush = deckBorder;
                TvPreviewSource.Foreground = source;
                TvPreviewSource.FontSize = sourceSize;
                TvPreviewSource.Visibility = tv.ShowSourceText ? Visibility.Visible : Visibility.Collapsed;
                TvPreviewActive.Foreground = active;
                TvPreviewActive.FontSize = activeSize;
            }
            else
            {
                double splitActive = Math.Round(Math.Max(11.0, activeSize * 0.85), 1);
                TvPreviewSplitDivider.Background = history;
                TvPreviewSplitLeftHeader.Text = ConversationEntry.FormatShortLanguageTag(setting.TwoWay.LanguageB);
                TvPreviewSplitLeftHeader.Foreground = speakerB;
                TvPreviewSplitLeftHistory.Foreground = history;
                TvPreviewSplitLeftHistory.FontSize = historySize;
                TvPreviewSplitLeftDeck.Background = deckBg;
                TvPreviewSplitLeftDeck.BorderBrush = deckBBorder;
                TvPreviewSplitLeftActive.Foreground = active;
                TvPreviewSplitLeftActive.FontSize = splitActive;

                TvPreviewSplitRightHeader.Text = ConversationEntry.FormatShortLanguageTag(setting.TwoWay.LanguageA);
                TvPreviewSplitRightHeader.Foreground = accent;
                TvPreviewSplitRightHistory.Foreground = history;
                TvPreviewSplitRightHistory.FontSize = historySize;
                TvPreviewSplitRightDeck.Background = deckBg;
                TvPreviewSplitRightDeck.BorderBrush = deckBorder;
                TvPreviewSplitRightActive.Foreground = active;
                TvPreviewSplitRightActive.FontSize = splitActive;
            }
        }

        internal static void ApplySegmentButtonStyle(Wpf.Ui.Controls.Button button, bool isActive)
        {
            button.Appearance = ControlAppearance.Transparent;
            button.BorderThickness = new Thickness(1);
            button.FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal;
            if (isActive)
            {
                button.SetResourceReference(Control.BackgroundProperty, "App.ActiveCardBg");
                button.SetResourceReference(Control.BorderBrushProperty, "App.ActiveCardBorder");
                button.SetResourceReference(Wpf.Ui.Controls.Button.MouseOverBackgroundProperty, "App.ActiveCardBg");
                button.SetResourceReference(Wpf.Ui.Controls.Button.MouseOverBorderBrushProperty, "App.ActiveCardBorder");
                button.SetResourceReference(Wpf.Ui.Controls.Button.PressedBackgroundProperty, "App.ActiveCardBg");
                button.SetResourceReference(Wpf.Ui.Controls.Button.PressedBorderBrushProperty, "App.ActiveCardBorder");
                button.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");
            }
            else
            {
                button.Background = System.Windows.Media.Brushes.Transparent;
                button.BorderBrush = System.Windows.Media.Brushes.Transparent;
                button.SetResourceReference(Wpf.Ui.Controls.Button.MouseOverBackgroundProperty, "SubtleFillColorSecondaryBrush");
                button.SetResourceReference(Wpf.Ui.Controls.Button.MouseOverBorderBrushProperty, "ControlElevationBorderBrush");
                button.SetResourceReference(Wpf.Ui.Controls.Button.PressedBackgroundProperty, "SubtleFillColorTertiaryBrush");
                button.PressedBorderBrush = System.Windows.Media.Brushes.Transparent;
                button.SetResourceReference(Control.ForegroundProperty, "TextFillColorSecondaryBrush");
            }
        }

        private async void OneWayModeButton_Click(object sender, RoutedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || !Translator.Setting.TwoWay.Enabled)
                return;

            var targetMode = Translator.Setting.OneWayReversed
                ? TranslationDirectionMode.OneWayReversed
                : TranslationDirectionMode.OneWayForward;

            OneWayModeButton.IsEnabled = false;
            TwoWayModeButton.IsEnabled = false;
            try
            {
                if (Translator.NeedsSttEngineForMode(targetMode) &&
                    Application.Current.MainWindow is MainWindow mw)
                {
                    if (!await mw.EnsureSttEngineReadyAsync())
                        return;
                }

                var (usedFallback, spoken) = Translator.ApplyTranslationMode(targetMode);
                if (usedFallback)
                    MainWindow.NotifySpeechPackFallback(spoken);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.OneWayMode", ex, showSnackbar: true);
            }
            finally
            {
                OneWayModeButton.IsEnabled = true;
                TwoWayModeButton.IsEnabled = true;
                UpdateTranslationModePanels();
            }
        }

        private async void TwoWayModeButton_Click(object sender, RoutedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || Translator.Setting.TwoWay.Enabled)
                return;

            if (Application.Current.MainWindow is MainWindow mw)
            {
                OneWayModeButton.IsEnabled = false;
                TwoWayModeButton.IsEnabled = false;
                try
                {
                    await mw.EnableTwoWayWithAutoSetupAsync();
                    UpdateWhisperStatusDisplay();
                }
                catch (Exception ex)
                {
                    AppError.NotifyOperator("SettingPage.TwoWayMode", ex, showSnackbar: true);
                }
                finally
                {
                    OneWayModeButton.IsEnabled = true;
                    TwoWayModeButton.IsEnabled = true;
                    UpdateTranslationModePanels();
                }
            }
        }

        private void SwapTwoWayLangButton_Click(object sender, RoutedEventArgs e) =>
            Translator.SwapLanguageSlots();

        private void TwoWayLangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null)
                return;

            if (ReferenceEquals(sender, TwoWayLangABox) && TwoWayLangABox.SelectedItem is CaptionLanguageOption a)
                Translator.SetLanguageSlot(isLeftA: true, a.Tag);
            else if (ReferenceEquals(sender, TwoWayLangBBox) && TwoWayLangBBox.SelectedItem is CaptionLanguageOption b)
                Translator.SetLanguageSlot(isLeftA: false, b.Tag);
        }

        private void TwoWayTopologyBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || TwoWayTopologyBox.SelectedIndex < 0)
                return;

            Translator.Setting.TwoWay.AudioTopology = (AudioInputTopology)TwoWayTopologyBox.SelectedIndex;
            if (Translator.IsAudioPipelineActive)
                Translator.SyncTwoWayPipeline(forceRestartPipeline: true);
        }

        private void TwoWayMicBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || TwoWayMicBox.SelectedItem is not AudioOption opt)
                return;

            Translator.Setting.TwoWay.MicDeviceId = opt.DeviceId;
            if (Translator.IsAudioPipelineActive)
                Translator.SyncTwoWayPipeline(forceRestartPipeline: true);
        }

        private void TwoWayLoopbackBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || TwoWayLoopbackBox.SelectedItem is not AudioOption opt)
                return;

            Translator.Setting.TwoWay.LoopbackDeviceId = opt.DeviceId;
            if (Translator.IsAudioPipelineActive)
                Translator.SyncTwoWayPipeline(forceRestartPipeline: true);
        }

        private void TwoWayEngineBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || TwoWayEngineBox.SelectedIndex < 0)
                return;

            var nextProvider = (TwoWayEngineProvider)TwoWayEngineBox.SelectedIndex;
            Translator.Setting.TwoWay.EngineProvider = nextProvider;
            if (nextProvider != TwoWayEngineProvider.LocalWhisper)
            {
                _ = Task.Run(() =>
                {
                    if (Translator.Setting?.TwoWay.EngineProvider != TwoWayEngineProvider.LocalWhisper)
                        LocalWhisperManager.StopServer();
                });
            }

            UpdateTwoWayEnginePanels();
            UpdateWhisperStatusDisplay();
        }

        private void UpdateTwoWayEnginePanels()
        {
            var provider = Translator.Setting?.TwoWay.EngineProvider ?? TwoWayEngineProvider.LocalWhisper;
            LocalWhisperPanel.Visibility = provider == TwoWayEngineProvider.LocalWhisper ? Visibility.Visible : Visibility.Collapsed;
            GeminiPanel.Visibility = provider == TwoWayEngineProvider.GeminiAudio ? Visibility.Visible : Visibility.Collapsed;
            SttPanel.Visibility = provider == TwoWayEngineProvider.OpenAiCompatibleStt ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateWhisperStatusDisplay()
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            var status = LocalWhisperManager.GetStatus(twoWay);
            if (status.IsReady)
            {
                double mb = status.TotalBytes / (1024.0 * 1024.0);
                string readyText = Application.Current?.TryFindResource("Loc.TwoWay.WhisperInstalled") as string
                                   ?? "Installed";
                WhisperStatusText.Text = $"{readyText} ({mb:F1} MB)";
            }
            else
            {
                string notReadyText = Application.Current?.TryFindResource("Loc.TwoWay.WhisperNotInstalled") as string
                                      ?? "Not installed (optional on-demand download)";
                WhisperStatusText.Text = notReadyText;
            }
            WhisperDeleteButton.IsEnabled = status.ServerInstalled || status.ModelInstalled;
        }

        private async void WhisperDownloadButton_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            if (whisperDownloadCts != null)
            {
                whisperDownloadCts.Cancel();
                return;
            }

            whisperDownloadCts = new CancellationTokenSource();
            WhisperDownloadBar.Value = 0;
            WhisperDownloadBar.Visibility = Visibility.Visible;
            WhisperDeleteButton.IsEnabled = false;
            WhisperDownloadButton.SetResourceReference(ContentControl.ContentProperty, "Loc.Common.Cancel");

            try
            {
                var progress = new Progress<LocalWhisperDownloadProgress>(p =>
                {
                    WhisperDownloadBar.IsIndeterminate = !p.TotalBytes.HasValue;
                    WhisperDownloadBar.Value = p.Percent;
                    WhisperStatusText.Text = p.TotalBytes.HasValue
                        ? $"{p.Stage}: {p.Percent:F0}%"
                        : $"{p.Stage}: {p.BytesReceived / (1024.0 * 1024.0):F1} MB";
                });

                await LocalWhisperManager.DownloadAsync(twoWay, progress, whisperDownloadCts.Token);
                SnackbarHost.Show("OK", twoWay.LocalWhisperModel, SnackbarType.Success);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.WhisperDownload", ex, showSnackbar: true);
            }
            finally
            {
                whisperDownloadCts.Dispose();
                whisperDownloadCts = null;
                WhisperDownloadBar.Visibility = Visibility.Collapsed;
                WhisperDownloadBar.IsIndeterminate = false;
                WhisperDownloadButton.SetResourceReference(ContentControl.ContentProperty, "Loc.TwoWay.DownloadWhisper");
                UpdateWhisperStatusDisplay();
            }
        }

        private async void WhisperDeleteButton_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            if (!await ConfirmActionAsync("Loc.TwoWay.DeleteWhisperConfirmTitle", "Loc.TwoWay.DeleteWhisperConfirmBody", "Loc.TwoWay.DeleteWhisper"))
                return;

            try
            {
                if (Translator.IsAudioPipelineActive && twoWay.EngineProvider == TwoWayEngineProvider.LocalWhisper)
                {
                    // Revert cleanly to native Windows LiveCaptions before deleting Local Whisper files.
                    string osLang = LiveCaptionsHandler.GetCurrentCaptionLanguage();
                    if (!string.IsNullOrWhiteSpace(osLang) && Translator.MatchInstalledCaptionLanguage(twoWay.LanguageA) == null)
                    {
                        var (a, b) = Translator.ResolveSlotUpdate(twoWay, isLeftA: true, osLang);
                        twoWay.LanguageA = a;
                        twoWay.LanguageB = b;
                    }
                    Translator.ApplyTranslationMode(TranslationDirectionMode.OneWayForward);
                    UpdateTranslationModePanels();
                }

                LocalWhisperManager.DeleteLocalEngine(twoWay);
                UpdateWhisperStatusDisplay();
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.WhisperDelete", ex, showSnackbar: true);
            }
        }

        private void OpenWhisperDir_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            try
            {
                string dir = twoWay.ResolveLocalWhisperDirectory();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.OpenWhisperDir", ex, showSnackbar: true);
            }
        }

        private async void BrowseWhisperDir_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting == null)
                return;

            var dialog = new OpenFolderDialog
            {
                InitialDirectory = Directory.Exists(Translator.Setting.TwoWay.ResolveLocalWhisperDirectory())
                    ? Translator.Setting.TwoWay.ResolveLocalWhisperDirectory()
                    : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            };
            if (dialog.ShowDialog() != true)
                return;

            await SwitchWhisperFolderAsync(dialog.FolderName);
        }

        private async void ResetWhisperDir_Click(object sender, RoutedEventArgs e) =>
            await SwitchWhisperFolderAsync(string.Empty);

        private async Task SwitchWhisperFolderAsync(string targetFolder)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            BrowseWhisperDirButton.IsEnabled = false;
            ResetWhisperDirButton.IsEnabled = false;
            BrowseWhisperDirButton.SetResourceReference(ContentControl.ContentProperty, "Loc.Common.Working");
            try
            {
                await Task.Run(() => LocalWhisperManager.SwitchDirectory(twoWay, targetFolder, moveExisting: true));
                UpdateWhisperPathDisplay();
                UpdateWhisperStatusDisplay();
                SnackbarHost.Show("OK", twoWay.ResolveLocalWhisperDirectory(), SnackbarType.Success);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.SwitchWhisperDir", ex, showSnackbar: true);
            }
            finally
            {
                BrowseWhisperDirButton.SetResourceReference(ContentControl.ContentProperty, "Loc.Setting.Browse");
                BrowseWhisperDirButton.IsEnabled = true;
                ResetWhisperDirButton.IsEnabled = true;
            }
        }

        private void GeminiApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null)
                return;
            Translator.Setting.TwoWay.GeminiApiKey = GeminiApiKeyBox.Password;
        }

        private void SttApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null)
                return;
            Translator.Setting.TwoWay.SttApiKey = SttApiKeyBox.Password;
        }

        private async void FetchGeminiModels_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            FetchGeminiModelsButton.IsEnabled = false;
            FetchGeminiModelsButton.SetResourceReference(ContentControl.ContentProperty, "Loc.Common.Working");
            try
            {
                var models = await TwoWayCloudClient.FetchGeminiModelsAsync(twoWay);
                GeminiModelBox.ItemsSource = models;
                string msg = string.Format(AppError.Localize("Loc.TwoWay.ModelsLoaded", "Loaded {0} models."), models.Count);
                SnackbarHost.Show("OK", msg, SnackbarType.Success);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.FetchGeminiModels", ex, showSnackbar: true);
            }
            finally
            {
                FetchGeminiModelsButton.SetResourceReference(ContentControl.ContentProperty, "Loc.TwoWay.FetchModels");
                FetchGeminiModelsButton.IsEnabled = true;
            }
        }

        private async void FetchSttModels_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            FetchSttModelsButton.IsEnabled = false;
            FetchSttModelsButton.SetResourceReference(ContentControl.ContentProperty, "Loc.Common.Working");
            try
            {
                var models = await TwoWayCloudClient.FetchOpenAiCompatibleModelsAsync(twoWay);
                SttModelBox.ItemsSource = models;
                string msg = string.Format(AppError.Localize("Loc.TwoWay.ModelsLoaded", "Loaded {0} models."), models.Count);
                SnackbarHost.Show("OK", msg, SnackbarType.Success);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.FetchSttModels", ex, showSnackbar: true);
            }
            finally
            {
                FetchSttModelsButton.SetResourceReference(ContentControl.ContentProperty, "Loc.TwoWay.FetchModels");
                FetchSttModelsButton.IsEnabled = true;
            }
        }

        private async void TestTwoWayEngine_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            TestTwoWayEngineButton.IsEnabled = false;
            TestTwoWayEngineButton.SetResourceReference(ContentControl.ContentProperty, "Loc.Common.Working");
            var sw = Stopwatch.StartNew();
            try
            {
                string detail;
                if (twoWay.EngineProvider == TwoWayEngineProvider.LocalWhisper)
                {
                    int port = await LocalWhisperManager.TestServerAsync(twoWay);
                    detail = string.Format(
                        AppError.Localize("Loc.TwoWay.TestWhisperOk", "Whisper Server ready on 127.0.0.1:{0} ({1} ms)"),
                        port, sw.ElapsedMilliseconds);
                }
                else if (twoWay.EngineProvider == TwoWayEngineProvider.GeminiAudio)
                {
                    var models = await TwoWayCloudClient.FetchGeminiModelsAsync(twoWay);
                    GeminiModelBox.ItemsSource = models;
                    detail = string.Format(
                        AppError.Localize("Loc.TwoWay.TestCloudOk", "{0} OK ({1} models, {2} ms)"),
                        "Gemini", models.Count, sw.ElapsedMilliseconds);
                }
                else
                {
                    var models = await TwoWayCloudClient.FetchOpenAiCompatibleModelsAsync(twoWay);
                    SttModelBox.ItemsSource = models;
                    detail = string.Format(
                        AppError.Localize("Loc.TwoWay.TestCloudOk", "{0} OK ({1} models, {2} ms)"),
                        "STT API", models.Count, sw.ElapsedMilliseconds);
                }

                SnackbarHost.Show("OK", detail, SnackbarType.Success, timeout: 4, closeButton: true);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.TestTwoWayEngine", ex, showSnackbar: true);
            }
            finally
            {
                TestTwoWayEngineButton.SetResourceReference(ContentControl.ContentProperty, "Loc.TwoWay.TestEngine");
                TestTwoWayEngineButton.IsEnabled = true;
            }
        }

        private void FillGroqPreset_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            twoWay.SttApiUrl = "https://api.groq.com/openai/v1/audio/transcriptions";
            twoWay.SttModelsUrl = "https://api.groq.com/openai/v1/models";
            twoWay.SttModel = "whisper-large-v3-turbo";
            SnackbarHost.Show("OK", string.Format(AppError.Localize("Loc.TwoWay.PresetApplied", "Preset applied: {0}."), "Groq"), SnackbarType.Info);
        }

        private void FillOpenAiSttPreset_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            twoWay.SttApiUrl = "https://api.openai.com/v1/audio/transcriptions";
            twoWay.SttModelsUrl = "https://api.openai.com/v1/models";
            twoWay.SttModel = "gpt-4o-mini-transcribe";
            SnackbarHost.Show("OK", string.Format(AppError.Localize("Loc.TwoWay.PresetApplied", "Preset applied: {0}."), "OpenAI"), SnackbarType.Info);
        }

        private void ResetGeminiPrompt_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting != null)
                Translator.Setting.TwoWay.GeminiPrompt = TwoWaySetting.DefaultGeminiPrompt;
        }

        private void ResetBidirectionalPrompt_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting != null)
                Translator.Setting.TwoWay.BidirectionalPrompt = TwoWaySetting.DefaultBidirectionalPrompt;
        }

        private void OpenDbFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string? dir = Path.GetDirectoryName(SQLiteHistoryLogger.GetDatabaseFilePath());
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                    Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.OpenDbFolder", ex, showSnackbar: true);
            }
        }

        private void OpenSettingJson_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Translator.Setting?.Save();
                if (File.Exists(Setting.DefaultFilePath))
                    Process.Start(new ProcessStartInfo { FileName = Setting.DefaultFilePath, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.OpenSettingJson", ex, showSnackbar: true);
            }
        }

        private void OpenErrorLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string[] candidates =
                [
                    Path.Combine(AppError.GetAppDirectory(), "error.log"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "LiveCaptionsTranslator", "error.log")
                ];
                string? found = candidates.FirstOrDefault(File.Exists);
                if (found != null)
                {
                    Process.Start(new ProcessStartInfo { FileName = found, UseShellExecute = true });
                }
                else
                {
                    string msg = Application.Current?.TryFindResource("Loc.TwoWay.NoErrorLog") as string
                                 ?? "No error log recorded yet.";
                    SnackbarHost.Show("OK", msg, SnackbarType.Info);
                }
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.OpenErrorLog", ex, showSnackbar: true);
            }
        }

        private void TvMonitorBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || TvMonitorBox.SelectedItem is not MonitorOption opt)
                return;
            Translator.Setting.TvWindow.TargetMonitorDevice = opt.DeviceName;
        }

        private void RefreshMonitors_Click(object sender, RoutedEventArgs e)
        {
            isInitializing = true;
            RefreshMonitorList();
            isInitializing = false;
        }

        private void APISettingButton_click(object sender, RoutedEventArgs e)
        {
            if (SettingWindow != null && SettingWindow.IsLoaded)
                SettingWindow.Activate();
            else
            {
                SettingWindow = new SettingWindow();
                SettingWindow.Closed += (_, _) => SettingWindow = null;
                SettingWindow.Show();
            }
        }

        private void Contexts_ValueChanged(object sender, NumberBoxValueChangedEventArgs args)
        {
            if (Translator.Setting != null && Translator.Setting.DisplaySentences > Translator.Setting.NumContexts)
                Translator.Setting.DisplaySentences = Translator.Setting.NumContexts;
        }

        private void DisplaySentences_ValueChanged(object sender, NumberBoxValueChangedEventArgs args)
        {
            if (Translator.Setting == null)
                return;
            if (Translator.Setting.DisplaySentences > Translator.Setting.NumContexts)
                Translator.Setting.NumContexts = Translator.Setting.DisplaySentences;
            Translator.Caption?.OnPropertyChanged("DisplayLogCards");
            Translator.Caption?.OnPropertyChanged("OverlayPreviousTranslation");
        }

        private async void BrowseDbFolder_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog
            {
                InitialDirectory = Directory.Exists(Translator.Setting?.DatabaseDirectory)
                    ? Translator.Setting!.DatabaseDirectory
                    : AppError.GetAppDirectory()
            };
            if (dialog.ShowDialog() != true)
                return;

            await SwitchDatabaseFolder(dialog.FolderName);
        }

        private async void ResetDbFolder_Click(object sender, RoutedEventArgs e) =>
            await SwitchDatabaseFolder(string.Empty);

        private async Task SwitchDatabaseFolder(string targetFolder)
        {
            try
            {
                await SQLiteHistoryLogger.SwitchDatabaseDirectoryAsync(targetFolder, copyExistingDb: true);
                UpdateDbPathDisplay();
                SnackbarHost.Show("OK", SQLiteHistoryLogger.GetDatabaseFilePath(), SnackbarType.Success);
            }
            catch (Exception ex)
            {
                SnackbarHost.Show("[ERROR]", ex.Message, SnackbarType.Error, timeout: 3, closeButton: true);
            }
        }

        private async void PowerUserSwitch_Checked(object sender, RoutedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null)
                return;

            if (Translator.Setting.HasPowerUserPin)
            {
                string prompt = Application.Current?.TryFindResource("Loc.Pin.EnterPrompt") as string
                                ?? "Enter 4-digit PIN:";
                string? entered = await PromptPinDialogAsync(prompt);
                if (entered == null)
                {
                    isInitializing = true;
                    PowerUserSwitch.IsChecked = false;
                    isInitializing = false;
                    return;
                }
                if (!Translator.Setting.VerifyPowerUserPin(entered))
                {
                    isInitializing = true;
                    PowerUserSwitch.IsChecked = false;
                    isInitializing = false;
                    string err = Application.Current?.TryFindResource("Loc.Pin.Invalid") as string
                                 ?? "Invalid PIN.";
                    SnackbarHost.Show("[ERROR]", err, SnackbarType.Error);
                    return;
                }
            }

            Translator.Setting.IsPowerUserMode = true;
        }

        private void PowerUserSwitch_Unchecked(object sender, RoutedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null)
                return;
            Translator.Setting.IsPowerUserMode = false;
        }

        private async void SetPinButton_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting == null)
                return;

            string title = Application.Current?.TryFindResource("Loc.Pin.Title") as string ?? "PIN";
            string prompt = Application.Current?.TryFindResource("Loc.Pin.SetPrompt") as string
                            ?? "Enter a new 4-digit PIN:";
            string? pin = await PromptPinDialogAsync(prompt);
            if (pin == null)
                return;

            try
            {
                Translator.Setting.SetPowerUserPin(pin);
                UpdatePowerUserLockBadge();
                SnackbarHost.Show("OK", title, SnackbarType.Success);
            }
            catch
            {
                string err = Application.Current?.TryFindResource("Loc.Pin.Invalid") as string
                             ?? "PIN must be 4 digits.";
                SnackbarHost.Show("[ERROR]", err, SnackbarType.Error);
            }
        }

        private async void RemovePinButton_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting == null || !Translator.Setting.HasPowerUserPin)
                return;

            if (!await ConfirmActionAsync("Loc.Pin.RemoveConfirmTitle", "Loc.Pin.RemoveConfirmBody", "Loc.Pin.RemoveBtn"))
                return;

            Translator.Setting.SetPowerUserPin(null);
            UpdatePowerUserLockBadge();
            SnackbarHost.Show("OK", AppError.Localize("Loc.Pin.Removed", "Power User PIN removed."), SnackbarType.Success);
        }

        private void UpdatePowerUserLockBadge() =>
            PowerUserLockIcon.Visibility = Translator.Setting?.HasPowerUserPin == true
                ? Visibility.Visible
                : Visibility.Collapsed;

        private void SettingPage_SizeChanged(object sender, SizeChangedEventArgs e) =>
            ApplyResponsiveLayout(e.NewSize.Width);

        internal void ApplyResponsiveLayout(double width)
        {
            if (width <= 0 || double.IsNaN(width))
                return;

            bool compact = width < 560;
            bool medium = width < 620;
            if (isCompactWidth == compact && isMediumWidth == medium)
                return;

            isCompactWidth = compact;
            isMediumWidth = medium;
            RootScrollViewer.Padding = compact ? new Thickness(12, 12, 12, 20) : new Thickness(20, 16, 20, 24);
            ModeSegmentedBorder.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;

            // 1-Way & 2-Way language grids with center swap button
            SetSwapPairStacked(OneWayLangGrid, SourceLangLabel, SourceLangRow, SwapOneWayLangButton, TargetLangLabel, TargetLangBox, compact, new Thickness(12, 0, 10, 0));
            SetSwapPairStacked(TwoWayLangGrid, TwoWayLangALabel, TwoWayLangABox, SwapTwoWayLangButton, TwoWayLangBLabel, TwoWayLangBBox, compact, new Thickness(8, 0, 8, 0));

            // Standard 2-column grids
            SetTwoColPairStacked(TwoWayAudioGrid, TwoWayTopologyLabel, TwoWayTopologyBox, TwoWayMicLabel, TwoWayMicRow, compact);
            SetTwoColPairStacked(AppearanceGrid, UILangLabel, UILangBox, AppThemeLabel, AppThemeBox, compact);
            SetTwoColPairStacked(ContextNumericGrid, ContextsLabel, ContextsNumberBox, DisplaySentencesLabel, DisplaySentencesNumberBox, compact);

            // TV theme + font grid (has extra hint row under font controls)
            TvThemeFontGrid.ColumnDefinitions[1].Width = compact ? new GridLength(0) : new GridLength(14);
            TvThemeFontGrid.ColumnDefinitions[2].Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetRow(TvFontHeaderRow, compact ? 2 : 0);
            Grid.SetColumn(TvFontHeaderRow, compact ? 0 : 2);
            TvFontHeaderRow.Margin = compact ? new Thickness(0, 12, 0, 5) : new Thickness(0, 0, 0, 5);
            Grid.SetRow(TvFontControlsRow, compact ? 3 : 1);
            Grid.SetColumn(TvFontControlsRow, compact ? 0 : 2);
            Grid.SetRow(TvFontHintText, compact ? 4 : 2);
            Grid.SetColumn(TvFontHintText, compact ? 0 : 2);

            // Single-row label + trailing control/actions
            SetTrailingStacked(TvTwoWayLayoutGrid, TvTwoWayLayoutBox, compact, stretch: compact);
            SetTrailingStacked(DisplayProfileRowGrid, DisplayProfileBox, compact, stretch: compact);
            SetTrailingStacked(WhisperStatusRowGrid, WhisperStatusActions, compact, stretch: false);
            SetTrailingStacked(WhisperDirRowGrid, WhisperDirActions, medium, stretch: false);
            SetTrailingStacked(LiveCaptionsRowGrid, LiveCaptionsActions, medium, stretch: false);
            SetTrailingStacked(DbDirRowGrid, DbDirActions, medium, stretch: false);
            SetTrailingStacked(DiagnosticsRowGrid, DiagnosticsActions, medium, stretch: false);
            SetTrailingStacked(PinRowGrid, PinActions, medium, stretch: false);

            // Whisper 3-column numeric grid
            WhisperNumericGrid.ColumnDefinitions[1].Width = medium ? new GridLength(0) : new GridLength(10);
            WhisperNumericGrid.ColumnDefinitions[2].Width = medium ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            WhisperNumericGrid.ColumnDefinitions[3].Width = medium ? new GridLength(0) : new GridLength(10);
            WhisperNumericGrid.ColumnDefinitions[4].Width = medium ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetRow(WhisperThreadsPanel, medium ? 1 : 0);
            Grid.SetColumn(WhisperThreadsPanel, medium ? 0 : 2);
            WhisperThreadsPanel.Margin = medium ? new Thickness(0, 8, 0, 0) : new Thickness(0);
            Grid.SetRow(WhisperTimeoutPanel, medium ? 2 : 0);
            Grid.SetColumn(WhisperTimeoutPanel, medium ? 0 : 4);
            WhisperTimeoutPanel.Margin = medium ? new Thickness(0, 8, 0, 0) : new Thickness(0);

            // VAD 2x3 numeric grid
            VadNumericGrid.ColumnDefinitions[1].Width = compact ? new GridLength(0) : new GridLength(12);
            VadNumericGrid.ColumnDefinitions[2].Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            FrameworkElement[] vadPanels = [VadSensPanel, VadSilencePanel, VadMinPanel, VadPreRollPanel, VadMaxPanel, VadTurnsPanel];
            for (int i = 0; i < vadPanels.Length; i++)
            {
                Grid.SetRow(vadPanels[i], compact ? i : i / 2);
                Grid.SetColumn(vadPanels[i], compact ? 0 : (i % 2 == 0 ? 0 : 2));
                vadPanels[i].Margin = i < vadPanels.Length - (compact ? 1 : 2) ? new Thickness(0, 0, 0, 8) : new Thickness(0);
            }
        }

        private static void SetSwapPairStacked(
            Grid grid,
            FrameworkElement leftLabel,
            FrameworkElement leftCtrl,
            FrameworkElement swapBtn,
            FrameworkElement rightLabel,
            FrameworkElement rightCtrl,
            bool stacked,
            Thickness wideSwapMargin)
        {
            grid.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : GridLength.Auto;
            grid.ColumnDefinitions[2].Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetRow(leftLabel, 0);
            Grid.SetColumn(leftLabel, 0);
            Grid.SetRow(leftCtrl, 1);
            Grid.SetColumn(leftCtrl, 0);
            Grid.SetRow(swapBtn, stacked ? 2 : 1);
            Grid.SetColumn(swapBtn, stacked ? 0 : 1);
            swapBtn.HorizontalAlignment = stacked ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            swapBtn.VerticalAlignment = stacked ? VerticalAlignment.Center : VerticalAlignment.Stretch;
            swapBtn.Height = stacked ? 32 : double.NaN;
            swapBtn.Margin = stacked ? new Thickness(0, 8, 0, 2) : wideSwapMargin;
            Grid.SetRow(rightLabel, stacked ? 3 : 0);
            Grid.SetColumn(rightLabel, stacked ? 0 : 2);
            rightLabel.Margin = stacked ? new Thickness(0, 4, 0, 5) : new Thickness(0, 0, 0, 5);
            Grid.SetRow(rightCtrl, stacked ? 4 : 1);
            Grid.SetColumn(rightCtrl, stacked ? 0 : 2);
        }

        private static void SetTwoColPairStacked(
            Grid grid,
            FrameworkElement leftLabel,
            FrameworkElement leftCtrl,
            FrameworkElement rightLabel,
            FrameworkElement rightCtrl,
            bool stacked)
        {
            grid.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(14);
            grid.ColumnDefinitions[2].Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Grid.SetRow(leftLabel, 0);
            Grid.SetColumn(leftLabel, 0);
            Grid.SetRow(leftCtrl, 1);
            Grid.SetColumn(leftCtrl, 0);
            Grid.SetRow(rightLabel, stacked ? 2 : 0);
            Grid.SetColumn(rightLabel, stacked ? 0 : 2);
            rightLabel.Margin = stacked ? new Thickness(0, 10, 0, 5) : new Thickness(0, 0, 0, 5);
            Grid.SetRow(rightCtrl, stacked ? 3 : 1);
            Grid.SetColumn(rightCtrl, stacked ? 0 : 2);
        }

        private static void SetTrailingStacked(Grid grid, FrameworkElement trailing, bool stacked, bool stretch)
        {
            grid.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : GridLength.Auto;
            Grid.SetRow(trailing, stacked ? 1 : 0);
            Grid.SetColumn(trailing, stacked ? 0 : 1);
            trailing.HorizontalAlignment = stacked && !stretch ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            trailing.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(0);
        }

        private static async Task<bool> ConfirmActionAsync(string titleKey, string bodyKey, string confirmBtnKey)
        {
            var host = (Application.Current.MainWindow as MainWindow)?.DialogHostContainer;
            if (host == null || host.Visibility == Visibility.Visible)
                return false;

            var dialog = new ContentDialog
            {
                Title = AppError.Localize(titleKey, "Confirm"),
                Content = new System.Windows.Controls.TextBlock
                {
                    Text = AppError.Localize(bodyKey, string.Empty),
                    TextWrapping = TextWrapping.Wrap
                },
                PrimaryButtonText = AppError.Localize(confirmBtnKey, "OK"),
                PrimaryButtonAppearance = ControlAppearance.Danger,
                CloseButtonText = AppError.Localize("Loc.Common.Cancel", "Cancel"),
                DefaultButton = ContentDialogButton.Close,
                DialogHost = host,
                Padding = new Thickness(8, 4, 8, 8)
            };

            host.Visibility = Visibility.Visible;
            try
            {
                return await dialog.ShowAsync() == ContentDialogResult.Primary;
            }
            finally
            {
                host.Visibility = Visibility.Collapsed;
            }
        }

        private static async Task<string?> PromptPinDialogAsync(string promptText)
        {
            var host = (Application.Current.MainWindow as MainWindow)?.DialogHostContainer;
            if (host == null)
                return null;

            var pinBox = new Wpf.Ui.Controls.PasswordBox { MaxLength = 4, Margin = new Thickness(0, 8, 0, 0) };
            var panel = new StackPanel();
            panel.Children.Add(new System.Windows.Controls.TextBlock { Text = promptText, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(pinBox);

            var dialog = new ContentDialog
            {
                Title = Application.Current?.TryFindResource("Loc.Pin.Title") as string ?? "PIN",
                Content = panel,
                PrimaryButtonText = AppError.Localize("Loc.Common.Ok", "OK"),
                CloseButtonText = AppError.Localize("Loc.Common.Cancel", "Cancel"),
                DefaultButton = ContentDialogButton.Primary,
                DialogHost = host,
                Padding = new Thickness(8, 4, 8, 8)
            };

            host.Visibility = Visibility.Visible;
            ContentDialogResult result;
            try
            {
                result = await dialog.ShowAsync();
            }
            finally
            {
                host.Visibility = Visibility.Collapsed;
            }

            return result == ContentDialogResult.Primary ? pinBox.Password : null;
        }

        public void LoadAPISetting()
        {
            if (Translator.Setting == null)
                return;

            bool prevInit = isInitializing;
            isInitializing = true;
            try
            {
                SyncTargetLanguageBox();
                UpdateActiveEngineStatus();
            }
            finally
            {
                isInitializing = prevInit;
            }
        }
    }
}
