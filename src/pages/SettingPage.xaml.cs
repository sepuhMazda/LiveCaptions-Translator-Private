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
            var twoWayLanguages = TranslateAPIConfig.SupportedLanguages.Keys.ToList();
            TwoWayLangABox.ItemsSource = twoWayLanguages;
            TwoWayLangBBox.ItemsSource = twoWayLanguages;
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
                    TvThemeBox.SelectedIndex = Math.Clamp((int)Translator.Setting.TvWindow.Theme, 0, 2);
                    TvTwoWayLayoutBox.SelectedIndex = Math.Clamp((int)Translator.Setting.TvWindow.TwoWayLayout, 0, 1);
                    PowerUserSwitch.IsChecked = Translator.Setting.IsPowerUserMode;

                    var twoWay = Translator.Setting.TwoWay;
                    TwoWayLangABox.Text = twoWay.LanguageA;
                    TwoWayLangBBox.Text = twoWay.LanguageB;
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

        private void RefreshSourceLanguageList()
        {
            var languages = LiveCaptionsHandler.GetInstalledCaptionLanguages();
            string current = Translator.GetEffectiveOneWaySourceLanguage();
            if (!string.IsNullOrWhiteSpace(current) &&
                !languages.Any(l => string.Equals(l.Tag, current, StringComparison.OrdinalIgnoreCase)))
            {
                languages.Insert(0, new CaptionLanguageOption(current, $"{current} (Whisper)"));
            }

            SourceLangBox.ItemsSource = languages;
            SourceLangBox.SelectedItem = languages.FirstOrDefault(l =>
                string.Equals(l.Tag, current, StringComparison.OrdinalIgnoreCase)) ?? languages.FirstOrDefault();
        }

        private async void SourceLangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || isSwitchingCaptionLanguage || SourceLangBox.SelectedItem is not CaptionLanguageOption option)
                return;

            if (string.Equals(option.Tag, Translator.GetEffectiveOneWaySourceLanguage(), StringComparison.OrdinalIgnoreCase))
                return;

            isSwitchingCaptionLanguage = true;
            SourceLangBox.IsEnabled = false;
            RefreshSourceLangButton.IsEnabled = false;
            AddSourceLangButton.IsEnabled = false;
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
                if (usedFallback)
                {
                    MainWindow.NotifySpeechPackFallback(spoken);
                }
                else
                {
                    string msg = Application.Current?.TryFindResource("Loc.Setting.SourceLanguageSwitched") as string
                                 ?? "LiveCaptions language switched:";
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
                SourceLangBox.IsEnabled = true;
                RefreshSourceLangButton.IsEnabled = true;
                AddSourceLangButton.IsEnabled = true;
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
                UpdateLiveCaptionsButtonLabel();
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.AddSourceLanguage", ex, showSnackbar: true);
            }
        }

        private void UpdateLiveCaptionsButtonLabel()
        {
            if (Translator.Window == null)
                return;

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

        private async void RestartLiveCaptions_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Translator.ResetLiveCaptionsRestartGuard();
                await Task.Run(() => Translator.InitializeLiveCaptions());
                UpdateLiveCaptionsButtonLabel();
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.RestartLiveCaptions", ex, showSnackbar: true);
            }
        }

        private void TranslateAPIBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            LoadAPISetting();

        private void TargetLangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || TargetLangBox.SelectedItem == null || Translator.Setting == null)
                return;
            Translator.SetOneWayTargetLanguage(TargetLangBox.SelectedItem.ToString()!);
        }

        private void TargetLangBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null || string.IsNullOrWhiteSpace(TargetLangBox.Text))
                return;
            Translator.SetOneWayTargetLanguage(TargetLangBox.Text.Trim());
        }

        private void SyncTargetLanguageBox()
        {
            if (Translator.Setting == null)
                return;

            string targetLang = Translator.Setting.TargetLanguage;
            if (TargetLangBox.ItemsSource is IEnumerable<string> keys && keys.Contains(targetLang))
                TargetLangBox.SelectedItem = targetLang;
            else
                TargetLangBox.Text = targetLang;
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
                    }
                    finally
                    {
                        isInitializing = prevInit;
                    }
                });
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

            if (e.PropertyName is nameof(TvWindowState.Theme) or nameof(TvWindowState.TwoWayLayout))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    bool prevInit = isInitializing;
                    isInitializing = true;
                    try
                    {
                        TvThemeBox.SelectedIndex = Math.Clamp((int)Translator.Setting.TvWindow.Theme, 0, 2);
                        TvTwoWayLayoutBox.SelectedIndex = Math.Clamp((int)Translator.Setting.TvWindow.TwoWayLayout, 0, 1);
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
                        TwoWayLangABox.Text = Translator.Setting.TwoWay.LanguageA;
                        TwoWayLangBBox.Text = Translator.Setting.TwoWay.LanguageB;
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
            OneWayModeButton.Appearance = isTwoWay ? ControlAppearance.Transparent : ControlAppearance.Primary;
            TwoWayModeButton.Appearance = isTwoWay ? ControlAppearance.Primary : ControlAppearance.Transparent;
            OneWayControlsPanel.Visibility = isTwoWay ? Visibility.Collapsed : Visibility.Visible;
            TwoWayControlsPanel.Visibility = isTwoWay ? Visibility.Visible : Visibility.Collapsed;
            TvTwoWayLayoutRow.Visibility = isTwoWay ? Visibility.Visible : Visibility.Collapsed;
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
                    UpdateTranslationModePanels();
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
                }
            }
        }

        private void SwapTwoWayLangButton_Click(object sender, RoutedEventArgs e) =>
            Translator.SwapLanguageSlots();

        private void TwoWayLangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null)
                return;

            if (ReferenceEquals(sender, TwoWayLangABox) && TwoWayLangABox.SelectedItem is string a)
                Translator.SetLanguageSlot(isLeftA: true, a);
            else if (ReferenceEquals(sender, TwoWayLangBBox) && TwoWayLangBBox.SelectedItem is string b)
                Translator.SetLanguageSlot(isLeftA: false, b);
        }

        private void TwoWayLangBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (isInitializing || Translator.Setting == null)
                return;

            if (ReferenceEquals(sender, TwoWayLangABox) && !string.IsNullOrWhiteSpace(TwoWayLangABox.Text))
                Translator.SetLanguageSlot(isLeftA: true, TwoWayLangABox.Text.Trim());
            else if (ReferenceEquals(sender, TwoWayLangBBox) && !string.IsNullOrWhiteSpace(TwoWayLangBBox.Text))
                Translator.SetLanguageSlot(isLeftA: false, TwoWayLangBBox.Text.Trim());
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
            WhisperDownloadButton.SetResourceReference(ContentControl.ContentProperty, "Loc.Common.No");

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

        private void WhisperDeleteButton_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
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
            try
            {
                var models = await TwoWayCloudClient.FetchGeminiModelsAsync(twoWay);
                GeminiModelBox.ItemsSource = models;
                SnackbarHost.Show("OK", $"{models.Count} models", SnackbarType.Success);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.FetchGeminiModels", ex, showSnackbar: true);
            }
            finally
            {
                FetchGeminiModelsButton.IsEnabled = true;
            }
        }

        private async void FetchSttModels_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            FetchSttModelsButton.IsEnabled = false;
            try
            {
                var models = await TwoWayCloudClient.FetchOpenAiCompatibleModelsAsync(twoWay);
                SttModelBox.ItemsSource = models;
                SnackbarHost.Show("OK", $"{models.Count} models", SnackbarType.Success);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.FetchSttModels", ex, showSnackbar: true);
            }
            finally
            {
                FetchSttModelsButton.IsEnabled = true;
            }
        }

        private async void TestTwoWayEngine_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            TestTwoWayEngineButton.IsEnabled = false;
            var sw = Stopwatch.StartNew();
            try
            {
                string detail;
                if (twoWay.EngineProvider == TwoWayEngineProvider.LocalWhisper)
                {
                    int port = await LocalWhisperManager.TestServerAsync(twoWay);
                    detail = $"Whisper Server ready on 127.0.0.1:{port} ({sw.ElapsedMilliseconds} ms)";
                }
                else if (twoWay.EngineProvider == TwoWayEngineProvider.GeminiAudio)
                {
                    var models = await TwoWayCloudClient.FetchGeminiModelsAsync(twoWay);
                    GeminiModelBox.ItemsSource = models;
                    detail = $"Gemini OK ({models.Count} models, {sw.ElapsedMilliseconds} ms)";
                }
                else
                {
                    var models = await TwoWayCloudClient.FetchOpenAiCompatibleModelsAsync(twoWay);
                    SttModelBox.ItemsSource = models;
                    detail = $"STT API OK ({models.Count} models, {sw.ElapsedMilliseconds} ms)";
                }

                SnackbarHost.Show("OK", detail, SnackbarType.Success, timeout: 4, closeButton: true);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("SettingPage.TestTwoWayEngine", ex, showSnackbar: true);
            }
            finally
            {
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
        }

        private void FillOpenAiSttPreset_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            twoWay.SttApiUrl = "https://api.openai.com/v1/audio/transcriptions";
            twoWay.SttModelsUrl = "https://api.openai.com/v1/models";
            twoWay.SttModel = "gpt-4o-mini-transcribe";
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
                SnackbarHost.Show("OK", title, SnackbarType.Success);
            }
            catch
            {
                string err = Application.Current?.TryFindResource("Loc.Pin.Invalid") as string
                             ?? "PIN must be 4 digits.";
                SnackbarHost.Show("[ERROR]", err, SnackbarType.Error);
            }
        }

        private void RemovePinButton_Click(object sender, RoutedEventArgs e)
        {
            Translator.Setting?.SetPowerUserPin(null);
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
                PrimaryButtonText = Application.Current?.TryFindResource("Loc.Common.Yes") as string ?? "OK",
                CloseButtonText = Application.Current?.TryFindResource("Loc.Common.No") as string ?? "Cancel",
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

            var supportedLanguages = TranslateAPIConfig.GetSupportedLanguages(
                Translator.Setting[Translator.Setting.ApiName]);
            var keys = new List<string>(supportedLanguages.Keys);
            string targetLang = Translator.Setting.TargetLanguage;
            if (!string.IsNullOrWhiteSpace(targetLang) && !keys.Contains(targetLang))
                keys.Add(targetLang);

            bool prevInit = isInitializing;
            isInitializing = true;
            try
            {
                TargetLangBox.ItemsSource = keys;
                TargetLangBox.SelectedItem = targetLang;
            }
            finally
            {
                isInitializing = prevInit;
            }
        }
    }
}
