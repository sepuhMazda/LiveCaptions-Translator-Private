using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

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

        private bool isInitializing = true;
        private bool isSwitchingCaptionLanguage = false;

        public SettingPage()
        {
            InitializeComponent();
            DataContext = Translator.Setting;

            Loaded += (_, _) =>
            {
                (Application.Current.MainWindow as MainWindow)?.AutoHeightAdjust(
                    maxHeight: (int)Application.Current.MainWindow.MinHeight);
                if (Translator.Setting != null)
                    Translator.Setting.PropertyChanged += OnSettingPropertyChanged;
                RefreshControlsState();
            };
            Unloaded += (_, _) =>
            {
                if (Translator.Setting != null)
                    Translator.Setting.PropertyChanged -= OnSettingPropertyChanged;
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
                    TvThemeBox.SelectedIndex = Math.Clamp((int)Translator.Setting.TvWindow.Theme, 0, 2);
                    PowerUserSwitch.IsChecked = Translator.Setting.IsPowerUserMode;
                }

                RefreshMonitorList();
                RefreshSourceLanguageList();
                UpdateLiveCaptionsButtonLabel();
                UpdateDbPathDisplay();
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
            SourceLangBox.ItemsSource = languages;
            string current = LiveCaptionsHandler.GetCurrentCaptionLanguage();
            SourceLangBox.SelectedItem = languages.FirstOrDefault(l =>
                string.Equals(l.Tag, current, StringComparison.OrdinalIgnoreCase)) ?? languages.FirstOrDefault();
        }

        private async void SourceLangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isInitializing || isSwitchingCaptionLanguage || SourceLangBox.SelectedItem is not CaptionLanguageOption option)
                return;

            if (string.Equals(option.Tag, LiveCaptionsHandler.GetCurrentCaptionLanguage(), StringComparison.OrdinalIgnoreCase))
                return;

            isSwitchingCaptionLanguage = true;
            SourceLangBox.IsEnabled = false;
            RefreshSourceLangButton.IsEnabled = false;
            AddSourceLangButton.IsEnabled = false;
            try
            {
                await Task.Run(() => Translator.SwitchCaptionLanguage(option.Tag));
                UpdateLiveCaptionsButtonLabel();
                string msg = Application.Current?.TryFindResource("Loc.Setting.SourceLanguageSwitched") as string
                             ?? "LiveCaptions language switched:";
                SnackbarHost.Show("OK", $"{msg} {option.Label}", SnackbarType.Success);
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
                    await Task.Run(() => Translator.InitializeLiveCaptions());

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
                bool isHidden = Translator.Window.Current.BoundingRectangle == Rect.Empty;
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

        private void LiveCaptionsButton_click(object sender, RoutedEventArgs e)
        {
            if (Translator.Window == null)
                return;

            try
            {
                bool isHide = Translator.Window.Current.BoundingRectangle == Rect.Empty;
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
            if (TargetLangBox.SelectedItem != null && Translator.Setting != null)
                Translator.Setting.TargetLanguage = TargetLangBox.SelectedItem.ToString()!;
        }

        private void TargetLangBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting != null && !string.IsNullOrWhiteSpace(TargetLangBox.Text))
                Translator.Setting.TargetLanguage = TargetLangBox.Text;
        }

        private void OnSettingPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(Setting.AppTheme) || Translator.Setting == null)
                return;

            Dispatcher.InvokeAsync(() =>
            {
                isInitializing = true;
                AppThemeBox.SelectedIndex = Math.Clamp((int)Translator.Setting.AppTheme, 0, 2);
                isInitializing = false;
            });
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
                    : Directory.GetCurrentDirectory()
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
            var result = await dialog.ShowAsync();
            host.Visibility = Visibility.Collapsed;

            return result == ContentDialogResult.Primary ? pinBox.Password : null;
        }

        public void LoadAPISetting()
        {
            if (Translator.Setting == null)
                return;

            var configType = Translator.Setting[Translator.Setting.ApiName].GetType();
            var languagesProp = configType.GetProperty(
                "SupportedLanguages", BindingFlags.Public | BindingFlags.Static);

            while (configType != null && languagesProp == null)
            {
                configType = configType.BaseType;
                languagesProp = configType?.GetProperty(
                    "SupportedLanguages", BindingFlags.Public | BindingFlags.Static);
            }
            languagesProp ??= typeof(TranslateAPIConfig).GetProperty(
                "SupportedLanguages", BindingFlags.Public | BindingFlags.Static);

            var supportedLanguages = (Dictionary<string, string>)languagesProp!.GetValue(null)!;
            TargetLangBox.ItemsSource = supportedLanguages.Keys;

            string targetLang = Translator.Setting.TargetLanguage;
            if (!supportedLanguages.ContainsKey(targetLang))
                supportedLanguages[targetLang] = targetLang;
            TargetLangBox.SelectedItem = targetLang;
        }
    }
}
