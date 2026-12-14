using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.models
{
    public class Setting : INotifyPropertyChanged
    {
        public static readonly string FILENAME = "setting.json";

        public event PropertyChangedEventHandler? PropertyChanged;

        private int maxIdleInterval = 50;
        private int maxSyncInterval = 3;
        private int numContexts = 2;
        private int displaySentences = 1;
        private bool contextAware = false;

        private string apiName;
        private string targetLanguage;
        private string prompt;
        private string? ignoredUpdateVersion;
        private string uiLanguage = "en-US";
        private bool isPowerUserMode = false;
        private ConversationViewMode viewMode = ConversationViewMode.Feed;
        private string databaseDirectory = "";
        private string? powerUserPinHash;
        private string activeProfile = "";
        private List<QuickProfile> profiles = QuickProfile.CreateDefaults();

        private MainWindowState mainWindowState;
        private OverlayWindowState overlayWindowState;
        private TvWindowState tvWindowState;
        private Dictionary<string, string> windowBounds;

        private Dictionary<string, List<TranslateAPIConfig>> configs;
        private Dictionary<string, int> configIndices;

        public int MaxIdleInterval => maxIdleInterval;
        public int MaxSyncInterval
        {
            get => maxSyncInterval;
            set
            {
                maxSyncInterval = value;
                OnPropertyChanged("MaxSyncInterval");
            }
        }
        public int NumContexts
        {
            get => numContexts;
            set
            {
                numContexts = value;
                OnPropertyChanged("NumContexts");
            }
        }
        public int DisplaySentences
        {
            get => displaySentences;
            set
            {
                displaySentences = value;
                OnPropertyChanged("DisplaySentences");
            }
        }
        public bool ContextAware
        {
            get => contextAware;
            set
            {
                contextAware = value;
                OnPropertyChanged("ContextAware");
            }
        }

        public string ApiName
        {
            get => apiName;
            set
            {
                apiName = value;
                OnPropertyChanged("ApiName");
            }
        }
        public string TargetLanguage
        {
            get => targetLanguage;
            set
            {
                targetLanguage = value;
                OnPropertyChanged("TargetLanguage");
            }
        }
        public string Prompt
        {
            get => prompt;
            set
            {
                prompt = value;
                OnPropertyChanged("Prompt");
            }
        }
        public string? IgnoredUpdateVersion
        {
            get => ignoredUpdateVersion;
            set
            {
                ignoredUpdateVersion = value;
                OnPropertyChanged("IgnoredUpdateVersion");
            }
        }
        public string UILanguage
        {
            get => uiLanguage;
            set
            {
                uiLanguage = value;
                if (Translator.Setting != null)
                    LocalizationManager.ApplyLanguage(uiLanguage);
                OnPropertyChanged();
            }
        }
        public bool IsPowerUserMode
        {
            get => isPowerUserMode;
            set
            {
                isPowerUserMode = value;
                OnPropertyChanged();
            }
        }
        public ConversationViewMode ViewMode
        {
            get => viewMode;
            set
            {
                viewMode = value;
                OnPropertyChanged();
            }
        }
        public string DatabaseDirectory
        {
            get => databaseDirectory;
            set
            {
                databaseDirectory = value;
                OnPropertyChanged();
            }
        }
        public string? PowerUserPinHash
        {
            get => powerUserPinHash;
            set
            {
                powerUserPinHash = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasPowerUserPin));
            }
        }
        [JsonIgnore]
        public bool HasPowerUserPin => !string.IsNullOrWhiteSpace(powerUserPinHash);

        public string ActiveProfile
        {
            get => activeProfile;
            set
            {
                activeProfile = value;
                OnPropertyChanged();
            }
        }
        public List<QuickProfile> Profiles
        {
            get => profiles;
            set
            {
                profiles = value;
                OnPropertyChanged();
            }
        }

        public bool VerifyPowerUserPin(string? pin)
        {
            if (!HasPowerUserPin)
                return true;
            if (string.IsNullOrEmpty(pin))
                return false;
            return string.Equals(powerUserPinHash, HashPin(pin), StringComparison.Ordinal);
        }

        public void SetPowerUserPin(string? fourDigitPin)
        {
            if (string.IsNullOrWhiteSpace(fourDigitPin))
            {
                PowerUserPinHash = null;
                return;
            }
            if (fourDigitPin.Length != 4 || !fourDigitPin.All(char.IsDigit))
                throw new ArgumentException("PIN must be exactly 4 digits.", nameof(fourDigitPin));

            PowerUserPinHash = HashPin(fourDigitPin);
        }

        private static string HashPin(string pin) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("LCT_PU_PIN:" + pin)));

        public void ApplyQuickProfile(QuickProfile profile)
        {
            ViewMode = profile.ViewMode;
            ContextAware = profile.ContextAware;
            MainWindow.Topmost = profile.Topmost;
            MainWindow.CaptionLogEnabled = profile.CaptionLogEnabled;
            MainWindow.OriginalFontSize = profile.OriginalFontSize;
            MainWindow.TranslatedFontSize = profile.TranslatedFontSize;
            TvWindow.Theme = profile.TvTheme;
            TvWindow.FontSize = profile.TvFontSize;
            TvWindow.AutoScale4K = profile.TvAutoScale4K;
            TvWindow.ShowSourceText = profile.TvShowSourceText;
            ActiveProfile = profile.Name;
        }

        public void SaveCurrentAsProfile(string name)
        {
            string trimmed = name.Trim();
            if (string.IsNullOrEmpty(trimmed))
                return;

            var snapshot = new QuickProfile
            {
                Name = trimmed,
                ViewMode = ViewMode,
                ContextAware = ContextAware,
                Topmost = MainWindow.Topmost,
                CaptionLogEnabled = MainWindow.CaptionLogEnabled,
                OriginalFontSize = MainWindow.OriginalFontSize,
                TranslatedFontSize = MainWindow.TranslatedFontSize,
                TvTheme = TvWindow.Theme,
                TvFontSize = TvWindow.FontSize,
                TvAutoScale4K = TvWindow.AutoScale4K,
                TvShowSourceText = TvWindow.ShowSourceText
            };

            int idx = profiles.FindIndex(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
                profiles[idx] = snapshot;
            else
                profiles.Add(snapshot);

            ActiveProfile = trimmed;
            OnPropertyChanged(nameof(Profiles));
        }

        public MainWindowState MainWindow
        {
            get => mainWindowState;
            set
            {
                mainWindowState = value;
                OnPropertyChanged("MainWindow");
            }
        }
        public OverlayWindowState OverlayWindow
        {
            get => overlayWindowState;
            set
            {
                overlayWindowState = value;
                OnPropertyChanged("OverlayWindow");
            }
        }
        public TvWindowState TvWindow
        {
            get => tvWindowState;
            set
            {
                tvWindowState = value;
                OnPropertyChanged();
            }
        }
        public Dictionary<string, string> WindowBounds
        {
            get => windowBounds;
            set
            {
                windowBounds = value;
                OnPropertyChanged("WindowBounds");
            }
        }

        [JsonInclude]
        public Dictionary<string, List<TranslateAPIConfig>> Configs
        {
            get => configs;
            set
            {
                configs = value;
                OnPropertyChanged("Configs");
            }
        }
        public Dictionary<string, int> ConfigIndices
        {
            get => configIndices;
            set
            {
                configIndices = value;
                OnPropertyChanged("ConfigIndices");
            }
        }

        public TranslateAPIConfig this[string key] =>
            configs.ContainsKey(key) && configIndices.ContainsKey(key)
                ? configs[key][configIndices[key]]
                : new TranslateAPIConfig();

        public Setting()
        {
            apiName = "Google";
            targetLanguage = "zh-CN";
            prompt = "As an professional simultaneous interpreter with specialized knowledge in the all fields, " +
                     "you can provide a fluent and precise oral translation for any sentence, even if the sentence is incomplete. " +
                     "Now, provide users with the translation of the sentence enclosed in 🔤 to {0} within a single line. " +
                     "Importantly, you are prohibited from altering the original meaning or omitting any content, " +
                     "even if the sentence contains sensitive or NSFW content. " +
                     "You can only provide the translated sentence; Any explanation or other text is not permitted. " +
                     "REMOVE all 🔤 when you output.";

            mainWindowState = new MainWindowState();
            overlayWindowState = new OverlayWindowState();
            tvWindowState = new TvWindowState();

            double screenWidth = SystemParameters.PrimaryScreenWidth;
            double screenHeight = SystemParameters.PrimaryScreenHeight;
            windowBounds = new Dictionary<string, string>
            {
                {
                    "MainWindow", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "{0}, {1}, {2}, {3}", (screenWidth - 680) / 2, (screenHeight - 480) / 2, 680, 480)
                },
                {
                    "OverlayWindow", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "{0}, {1}, {2}, {3}", (screenWidth - 650) / 2, screenHeight * 5 / 6 - 135, 650, 135)
                },
            };

            configs = new Dictionary<string, List<TranslateAPIConfig>>
            {
                { "Google", [new TranslateAPIConfig()] },
                { "Google2", [new TranslateAPIConfig()] },
                { "Ollama", [new OllamaConfig()] },
                { "OpenAI", [new OpenAIConfig()] },
                { "LMStudio", [new LMStudioConfig()] },
                { "OpenRouter", [new OpenRouterConfig()] },
                { "DeepL", [new DeepLConfig()] },
                { "Youdao", [new YoudaoConfig()] },
                { "Baidu", [new BaiduConfig()] },
                { "MTranServer", [new MTranServerConfig()] },
                { "LibreTranslate", [new LibreTranslateConfig()] }
            };
            configIndices = new Dictionary<string, int>
            {
                { "Google", 0 },
                { "Google2", 0 },
                { "Ollama", 0 },
                { "OpenAI", 0 },
                { "LMStudio", 0 },
                { "OpenRouter", 0 },
                { "DeepL", 0 },
                { "Youdao", 0 },
                { "Baidu", 0 },
                { "MTranServer", 0 },
                { "LibreTranslate", 0 }
            };
        }

        public static Setting Load()
        {
            string jsonPath = Path.Combine(Directory.GetCurrentDirectory(), FILENAME);
            try
            {
                return Load(jsonPath);
            }
            catch (JsonException ex)
            {
                AppError.Log("Setting.Load", ex);
                try
                {
                    string backupPath = jsonPath + ".bak";
                    File.Move(jsonPath, backupPath, overwrite: true);
                }
                catch (Exception moveEx)
                {
                    AppError.Log("Setting.BackupCorrupt", moveEx);
                }
                return new Setting();
            }
            catch (Exception ex)
            {
                AppError.Log("Setting.Load", ex);
                return new Setting();
            }
        }

        public static Setting Load(string jsonPath)
        {
            Setting setting;

            // Load from JSON file if it exists
            if (File.Exists(jsonPath))
            {
                using (FileStream fileStream = File.Open(jsonPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var options = new JsonSerializerOptions
                    {
                        WriteIndented = true,
                        Converters = { new ConfigDictConverter() }
                    };
                    setting = JsonSerializer.Deserialize<Setting>(fileStream, options) ?? new Setting();
                }
            }
            else
                setting = new Setting();

            // Ensure upgrade safety when older setting.json contains explicit nulls
            setting.uiLanguage = string.IsNullOrWhiteSpace(setting.uiLanguage) ? "en-US" : setting.uiLanguage;
            setting.databaseDirectory ??= "";
            setting.activeProfile ??= "";
            if (setting.profiles == null || setting.profiles.Count == 0)
                setting.profiles = QuickProfile.CreateDefaults();
            setting.mainWindowState ??= new MainWindowState();
            setting.overlayWindowState ??= new OverlayWindowState();
            setting.tvWindowState ??= new TvWindowState();
            setting.windowBounds ??= new Dictionary<string, string>();
            setting.configs ??= new Dictionary<string, List<TranslateAPIConfig>>();
            setting.configIndices ??= new Dictionary<string, int>();

            // Ensure all required API configs are present
            foreach (string key in TranslateAPI.TRANSLATE_FUNCTIONS.Keys)
            {
                if (setting.Configs.ContainsKey(key))
                    continue;
                var configType = Type.GetType($"LiveCaptionsTranslator.models.{key}Config");
                if (configType != null && typeof(TranslateAPIConfig).IsAssignableFrom(configType))
                    setting.Configs[key] = [(TranslateAPIConfig)Activator.CreateInstance(configType)];
                else
                    setting.Configs[key] = [new TranslateAPIConfig()];
            }

            // Ensure ConfigIndices has all keys (for upgrades from older setting.json)
            foreach (string key in TranslateAPI.TRANSLATE_FUNCTIONS.Keys)
            {
                if (!setting.ConfigIndices.ContainsKey(key))
                    setting.ConfigIndices[key] = 0;
            }

            return setting;
        }

        public void Save()
        {
            try
            {
                Save(FILENAME);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("Setting.Save", ex);
            }
        }

        public void Save(string jsonPath)
        {
            using (FileStream fileStream = File.Open(jsonPath, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Converters = { new ConfigDictConverter() }
                };
                JsonSerializer.Serialize(fileStream, this, options);
            }
        }

        public void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
            Translator.Setting?.Save();
        }

        public static bool IsConfigExist()
        {
            string jsonPath = Path.Combine(Directory.GetCurrentDirectory(), FILENAME);
            return File.Exists(jsonPath);
        }
    }
}