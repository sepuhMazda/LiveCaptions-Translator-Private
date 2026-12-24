using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;
using Button = Wpf.Ui.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using PasswordBox = Wpf.Ui.Controls.PasswordBox;
using TextBlock = Wpf.Ui.Controls.TextBlock;

namespace LiveCaptionsTranslator
{
    public partial class SettingWindow : FluentWindow
    {
        private System.Windows.Controls.Button? currentSelected;
        private Dictionary<string, FrameworkElement?> sectionReferences = [];
        private bool isInitialized;
        private bool isSyncingSecrets;

        public SettingWindow()
        {
            InitializeComponent();
            DataContext = Translator.Setting;

            // Avoid fighting the Windows Touch Keyboard on 75"+ interactive panels.
            bool isInteractiveTv = Translator.Setting?.DisplayProfile == DisplayProfile.InteractiveTv;
            Topmost = !isInteractiveTv &&
                (Application.Current?.MainWindow?.Topmost ?? Translator.Setting?.MainWindow.Topmost ?? true);

            Loaded += (_, _) =>
            {
                ThemeManager.AttachWindow(
                    this,
                    Translator.Setting?.AppTheme ?? AppThemeMode.System,
                    Translator.Setting?.UseSystemAccent ?? true);
                if (!isInitialized)
                    Initialize();
                if (currentSelected == null)
                    SelectButton(PromptButton);
            };
        }

        internal void Initialize()
        {
            sectionReferences = new Dictionary<string, FrameworkElement?>
            {
                { "General", ContentPanel },
                { "Prompt", PromptSection }
            };

            var setting = Translator.Setting;
            if (setting != null)
            {
                foreach (var apiName in TranslateAPI.TRANSLATE_FUNCTIONS.Keys.Where(apiName =>
                             !TranslateAPI.NO_CONFIG_APIS.Contains(apiName)))
                {
                    sectionReferences[apiName] = FindName($"{apiName}Section") as StackPanel;
                    if (!setting.Configs.TryGetValue(apiName, out var configs) || configs.Count == 0)
                        continue;

                    int idx = Math.Clamp(setting.ConfigIndices.GetValueOrDefault(apiName), 0, configs.Count - 1);
                    SwitchConfig(apiName, idx, notify: false);
                }
            }

            isInitialized = true;
        }

        internal void AddConfig(string apiName)
        {
            var setting = Translator.Setting;
            if (setting == null || !setting.Configs.TryGetValue(apiName, out var configs))
                return;

            var type = Type.GetType($"LiveCaptionsTranslator.models.{apiName}Config");
            if (type == null || Activator.CreateInstance(type) is not TranslateAPIConfig config)
                return;

            int configIndex = Math.Clamp(setting.ConfigIndices.GetValueOrDefault(apiName), 0, Math.Max(0, configs.Count - 1));
            int insertIndex = configs.Count == 0 ? 0 : configIndex + 1;
            configs.Insert(insertIndex, config);
            SwitchConfig(apiName, insertIndex);
            setting.OnPropertyChanged("Configs");
        }

        internal bool DeleteConfig(string apiName)
        {
            var setting = Translator.Setting;
            if (setting == null || !setting.Configs.TryGetValue(apiName, out var configs))
                return false;

            if (configs.Count <= 1)
            {
                (FindName($"{apiName}DeleteFlyout") as Flyout)?.Show();
                return false;
            }

            int configIndex = Math.Clamp(setting.ConfigIndices.GetValueOrDefault(apiName), 0, configs.Count - 1);
            configs.RemoveAt(configIndex);
            SwitchConfig(apiName, Math.Clamp(configIndex, 0, configs.Count - 1));
            setting.OnPropertyChanged("Configs");
            return true;
        }

        private void NewButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string apiName })
                AddConfig(apiName);
        }

        private void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string apiName })
                DeleteConfig(apiName);
        }

        private void PriorButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string apiName } && Translator.Setting != null)
                SwitchConfig(apiName, Translator.Setting.ConfigIndices.GetValueOrDefault(apiName) - 1);
        }

        private void NextButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string apiName } && Translator.Setting != null)
                SwitchConfig(apiName, Translator.Setting.ConfigIndices.GetValueOrDefault(apiName) + 1);
        }

        private void NavigationButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button button)
            {
                SelectButton(button);
                if (button.Tag is string targetSection &&
                    sectionReferences.TryGetValue(targetSection, out FrameworkElement? element) &&
                    element != null)
                {
                    element.BringIntoView();
                }
            }
        }

        private void InfoFlyoutButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: string flyoutName } && FindName(flyoutName) is Flyout flyout)
            {
                if (flyout.IsOpen)
                    flyout.Hide();
                else
                    flyout.Show();
            }
        }

        private void SecretBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (isSyncingSecrets || !isInitialized || Translator.Setting == null || sender is not PasswordBox box)
                return;

            string value = box.Password;
            var setting = Translator.Setting;
            if (ReferenceEquals(box, OpenAIApiKeyBox) && setting["OpenAI"] is OpenAIConfig openAi)
                openAi.ApiKey = value;
            else if (ReferenceEquals(box, OpenRouterApiKeyBox) && setting["OpenRouter"] is OpenRouterConfig openRouter)
                openRouter.ApiKey = value;
            else if (ReferenceEquals(box, DeepLApiKeyBox) && setting["DeepL"] is DeepLConfig deepL)
                deepL.ApiKey = value;
            else if (ReferenceEquals(box, YoudaoAppKeyBox) && setting["Youdao"] is YoudaoConfig youdaoKey)
                youdaoKey.AppKey = value;
            else if (ReferenceEquals(box, YoudaoAppSecretBox) && setting["Youdao"] is YoudaoConfig youdaoSecret)
                youdaoSecret.AppSecret = value;
            else if (ReferenceEquals(box, MTranServerApiKeyBox) && setting["MTranServer"] is MTranServerConfig mtran)
                mtran.ApiKey = value;
            else if (ReferenceEquals(box, BaiduAppSecretBox) && setting["Baidu"] is BaiduConfig baidu)
                baidu.AppSecret = value;
            else if (ReferenceEquals(box, LibreTranslateApiKeyBox) && setting["LibreTranslate"] is LibreTranslateConfig libre)
                libre.ApiKey = value;
        }

        private void SyncSecrets(string apiName, Setting setting)
        {
            isSyncingSecrets = true;
            try
            {
                switch (apiName)
                {
                    case "OpenAI":
                        SetSecret(OpenAIApiKeyBox, (setting["OpenAI"] as OpenAIConfig)?.ApiKey);
                        break;
                    case "OpenRouter":
                        SetSecret(OpenRouterApiKeyBox, (setting["OpenRouter"] as OpenRouterConfig)?.ApiKey);
                        break;
                    case "DeepL":
                        SetSecret(DeepLApiKeyBox, (setting["DeepL"] as DeepLConfig)?.ApiKey);
                        break;
                    case "Youdao":
                        var youdao = setting["Youdao"] as YoudaoConfig;
                        SetSecret(YoudaoAppKeyBox, youdao?.AppKey);
                        SetSecret(YoudaoAppSecretBox, youdao?.AppSecret);
                        break;
                    case "MTranServer":
                        SetSecret(MTranServerApiKeyBox, (setting["MTranServer"] as MTranServerConfig)?.ApiKey);
                        break;
                    case "Baidu":
                        SetSecret(BaiduAppSecretBox, (setting["Baidu"] as BaiduConfig)?.AppSecret);
                        break;
                    case "LibreTranslate":
                        SetSecret(LibreTranslateApiKeyBox, (setting["LibreTranslate"] as LibreTranslateConfig)?.ApiKey);
                        break;
                }
            }
            finally
            {
                isSyncingSecrets = false;
            }
        }

        private static void SetSecret(PasswordBox box, string? value)
        {
            string next = value ?? string.Empty;
            if (box.Password != next)
                box.Password = next;
        }

        private async void LoadModelsButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: "LMStudio" } button || Translator.Setting == null)
                return;

            string title = AppError.Localize("Loc.ApiWindow.LoadModels", "Load Models");
            string baseUrl = (Translator.Setting["LMStudio"] as LMStudioConfig)?.ApiUrl ?? "";
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                ShowDialog(
                    AppError.Localize("Loc.ApiWindow.MissingApiUrl", "Please set the API URL first."),
                    title,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }

            button.IsEnabled = false;
            button.Content = AppError.Localize("Loc.Common.Working", "Working…");
            try
            {
                var models = await ModelsApiService.FetchModelsAsync("LMStudio", baseUrl);
                LMStudioModelComboBox.ItemsSource = models;
                if (models.Count > 0)
                {
                    string fmt = AppError.Localize("Loc.TwoWay.ModelsLoaded", "Loaded {0} models.");
                    ShowDialog(string.Format(fmt, models.Count), title, System.Windows.MessageBoxImage.Information);
                }
                else
                {
                    ShowDialog(
                        AppError.Localize("Loc.ApiWindow.NoModelsFound", "No models found or unable to connect. Check that the server is running."),
                        title,
                        System.Windows.MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                AppError.Log("SettingWindow.LoadModels", ex);
                ShowDialog(AppError.FormatUserMessage(ex), title, System.Windows.MessageBoxImage.Error);
            }
            finally
            {
                button.SetResourceReference(ContentProperty, "Loc.ApiWindow.LoadModels");
                button.IsEnabled = true;
            }
        }

        private void ShowDialog(string message, string title, System.Windows.MessageBoxImage icon)
        {
            if (IsLoaded)
                System.Windows.MessageBox.Show(this, message, title, System.Windows.MessageBoxButton.OK, icon);
            else
                System.Windows.MessageBox.Show(message, title, System.Windows.MessageBoxButton.OK, icon);
        }

        private void LMStudioModelComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.AddedItems.Count > 0 && e.AddedItems[0] is ModelsApiService.ModelInfo mi &&
                Translator.Setting?["LMStudio"] is LMStudioConfig config)
            {
                config.ModelName = mi.Id;
                if (sender is ComboBox cb)
                    cb.Text = mi.Id;
            }
        }

        internal void SwitchConfig(string apiName, int index, bool notify = true)
        {
            var setting = Translator.Setting;
            if (setting == null || !setting.Configs.TryGetValue(apiName, out var configs) || index < 0 || index >= configs.Count)
                return;

            if (setting.ConfigIndices.GetValueOrDefault(apiName, -1) != index)
                setting.ConfigIndices[apiName] = index;

            if (FindName($"{apiName}Index") is TextBlock indexTextBlock)
                indexTextBlock.Text = $"{index + 1}/{configs.Count}";

            SyncSecrets(apiName, setting);

            if (notify)
                setting.OnPropertyChanged(null);
        }

        internal void SelectButton(System.Windows.Controls.Button button)
        {
            if (currentSelected != null)
            {
                currentSelected.Background = Brushes.Transparent;
                currentSelected.BorderBrush = Brushes.Transparent;
                currentSelected.ClearValue(FontWeightProperty);
            }

            button.SetResourceReference(BackgroundProperty, "App.ActiveCardBg");
            button.SetResourceReference(BorderBrushProperty, "App.ActiveCardBorder");
            button.FontWeight = FontWeights.SemiBold;
            currentSelected = button;
        }
    }
}
