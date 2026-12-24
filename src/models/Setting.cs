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
        public const string DefaultLiveCaptionsCatalogUrl =
            "https://support.microsoft.com/en-us/windows/troubleshooting-live-captions-or-voice-access-setup-issues-4adeb98b-9d74-4559-8bc9-3aa05903f0f9";
        public static string DefaultFilePath => Path.Combine(AppError.GetAppDirectory(), FILENAME);
        private static readonly object _saveLock = new();
        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            WriteIndented = true,
            Converters = { new ConfigDictConverter() }
        };
        private const int AutoSaveDebounceMs = 250;
        private static Timer? _autoSaveTimer;
        private static volatile Setting? _pendingSaveTarget;

        public event PropertyChangedEventHandler? PropertyChanged;

        private int maxIdleInterval = 50;
        private int maxSyncInterval = 3;
        private int numContexts = 2;
        private int displaySentences = 1;
        private bool contextAware = false;

        private string apiName;
        private string targetLanguage;
        private string oneWaySourceLanguage = "";
        private bool oneWayReversed = false;
        private string prompt;
        private string? ignoredUpdateVersion;
        private string uiLanguage = "en-US";
        private AppThemeMode appTheme = AppThemeMode.System;
        private bool useSystemAccent = true;
        private DisplayProfile displayProfile = DisplayProfile.Desktop;
        private bool hasChosenDisplayProfile = false;
        private bool isPowerUserMode = false;
        private ConversationViewMode viewMode = ConversationViewMode.Feed;
        private string databaseDirectory = "";
        private string liveCaptionsCatalogUrl = DefaultLiveCaptionsCatalogUrl;
        private LiveCaptionsAudioSource liveCaptionsAudioSource = LiveCaptionsAudioSource.WindowsDefault;
        private string liveCaptionsConsentBy = "";
        private string? powerUserPinHash;

        private MainWindowState mainWindowState;
        private OverlayWindowState overlayWindowState;
        private TvWindowState tvWindowState;
        private TwoWaySetting twoWaySetting;
        private Dictionary<string, string> windowBounds;

        private Dictionary<string, List<TranslateAPIConfig>> configs;
        private Dictionary<string, int> configIndices;
        private string? _protectedLoadFailurePath;
        private bool _warnedProtectedSave;

        [JsonIgnore]
        public bool HasUnbackedUpLoadFailure => !string.IsNullOrEmpty(_protectedLoadFailurePath);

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
        public string OneWaySourceLanguage
        {
            get => oneWaySourceLanguage;
            set
            {
                string next = value ?? string.Empty;
                if (oneWaySourceLanguage == next)
                    return;
                oneWaySourceLanguage = next;
                OnPropertyChanged();
            }
        }
        public bool OneWayReversed
        {
            get => oneWayReversed;
            set
            {
                if (oneWayReversed == value)
                    return;
                oneWayReversed = value;
                OnPropertyChanged();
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
        public AppThemeMode AppTheme
        {
            get => appTheme;
            set
            {
                appTheme = value;
                if (Translator.Setting != null)
                    ThemeManager.ApplyTheme(appTheme, useSystemAccent);
                OnPropertyChanged();
            }
        }
        public bool UseSystemAccent
        {
            get => useSystemAccent;
            set
            {
                useSystemAccent = value;
                if (Translator.Setting != null)
                    ThemeManager.ApplyTheme(appTheme, useSystemAccent);
                OnPropertyChanged();
            }
        }
        public DisplayProfile DisplayProfile
        {
            get => displayProfile;
            set
            {
                if (displayProfile == value)
                    return;
                displayProfile = value;
                OnPropertyChanged();
            }
        }
        public bool HasChosenDisplayProfile
        {
            get => hasChosenDisplayProfile;
            set
            {
                if (hasChosenDisplayProfile == value)
                    return;
                hasChosenDisplayProfile = value;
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
        public string LiveCaptionsCatalogUrl
        {
            get => liveCaptionsCatalogUrl;
            set
            {
                string next = string.IsNullOrWhiteSpace(value) ? DefaultLiveCaptionsCatalogUrl : value.Trim();
                if (liveCaptionsCatalogUrl == next)
                    return;
                liveCaptionsCatalogUrl = next;
                OnPropertyChanged();
            }
        }
        public LiveCaptionsAudioSource LiveCaptionsAudioSource
        {
            get => liveCaptionsAudioSource;
            set
            {
                if (liveCaptionsAudioSource == value)
                    return;
                liveCaptionsAudioSource = value;
                OnPropertyChanged();
            }
        }
        /// <summary>
        /// "Device\User" that allowed LiveCaptions to process voice data. Kept here because some devices lose the
        /// Windows copy; tied to the device and user so copying setting.json elsewhere never carries consent along.
        /// </summary>
        public string LiveCaptionsConsentBy
        {
            get => liveCaptionsConsentBy;
            set
            {
                string next = value ?? string.Empty;
                if (liveCaptionsConsentBy == next)
                    return;
                liveCaptionsConsentBy = next;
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
        public TwoWaySetting TwoWay
        {
            get => twoWaySetting;
            set
            {
                twoWaySetting = value;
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
            twoWaySetting = new TwoWaySetting();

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
                { "Google2", [new Google2Config()] },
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
            try
            {
                return Load(DefaultFilePath);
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
            string fullJsonPath = Path.GetFullPath(jsonPath);

            // Load from JSON file if it exists; only corrupt JSON resets to defaults after a verified backup.
            if (File.Exists(fullJsonPath))
            {
                try
                {
                    for (int attempt = 0; ; attempt++)
                    {
                        try
                        {
                            using FileStream fileStream = File.Open(fullJsonPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            setting = JsonSerializer.Deserialize<Setting>(fileStream, SerializerOptions) ?? new Setting();
                            break;
                        }
                        catch (IOException) when (attempt < 2 && File.Exists(fullJsonPath))
                        {
                            Thread.Sleep(50);
                        }
                    }
                }
                catch (JsonException ex)
                {
                    AppError.Log("Setting.Load.CorruptJson", ex);
                    setting = new Setting();
                    try
                    {
                        string backupPath = $"{fullJsonPath}.corrupt.{DateTime.Now:yyyyMMdd_HHmmss}.bak";
                        File.Copy(fullJsonPath, backupPath, overwrite: true);
                    }
                    catch (Exception backupEx)
                    {
                        AppError.Log("Setting.Load.BackupFailed", backupEx);
                        setting._protectedLoadFailurePath = fullJsonPath;
                    }
                }
                catch (Exception ex)
                {
                    AppError.Log("Setting.Load.ReadFailed", ex);
                    setting = new Setting { _protectedLoadFailurePath = fullJsonPath };
                }
            }
            else
                // Only a brand-new install starts with the microphone on; an existing one keeps what Windows has.
                setting = new Setting { liveCaptionsAudioSource = LiveCaptionsAudioSource.Both };

            // Ensure upgrade safety when older setting.json contains explicit nulls
            setting.uiLanguage = string.IsNullOrWhiteSpace(setting.uiLanguage) ? "en-US" : setting.uiLanguage;
            if (!Enum.IsDefined(typeof(AppThemeMode), setting.appTheme))
                setting.appTheme = AppThemeMode.System;
            if (!Enum.IsDefined(typeof(DisplayProfile), setting.displayProfile))
                setting.displayProfile = DisplayProfile.Desktop;
            setting.databaseDirectory ??= "";
            setting.liveCaptionsCatalogUrl = string.IsNullOrWhiteSpace(setting.liveCaptionsCatalogUrl)
                ? DefaultLiveCaptionsCatalogUrl
                : setting.liveCaptionsCatalogUrl.Trim();
            if (!Enum.IsDefined(typeof(LiveCaptionsAudioSource), setting.liveCaptionsAudioSource))
                setting.liveCaptionsAudioSource = LiveCaptionsAudioSource.WindowsDefault;
            setting.mainWindowState ??= new MainWindowState();
            setting.overlayWindowState ??= new OverlayWindowState();
            setting.tvWindowState ??= new TvWindowState();
            if (!Enum.IsDefined(typeof(TvTwoWayLayoutMode), setting.tvWindowState.TwoWayLayout))
                setting.tvWindowState.TwoWayLayout = TvTwoWayLayoutMode.UnifiedTwoColor;
            setting.twoWaySetting ??= new TwoWaySetting();
            setting.twoWaySetting.NormalizeDefaults();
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

        public void RequestSave()
        {
            if (HasUnbackedUpLoadFailure)
                return;

            _pendingSaveTarget = this;
            lock (_saveLock)
            {
                if (_autoSaveTimer == null)
                    _autoSaveTimer = new Timer(static _ => FlushPendingSave(), null, AutoSaveDebounceMs, Timeout.Infinite);
                else
                    _autoSaveTimer.Change(AutoSaveDebounceMs, Timeout.Infinite);
            }
        }

        public static void FlushPendingSave()
        {
            var target = Interlocked.Exchange(ref _pendingSaveTarget, null);
            target?.Save();
        }

        public void Save()
        {
            try
            {
                Interlocked.CompareExchange(ref _pendingSaveTarget, null, this);
                Save(DefaultFilePath);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("Setting.Save", ex);
            }
        }

        public void Save(string jsonPath)
        {
            lock (_saveLock)
            {
                string fullPath = Path.GetFullPath(jsonPath);
                if (!string.IsNullOrEmpty(_protectedLoadFailurePath) &&
                    string.Equals(fullPath, _protectedLoadFailurePath, StringComparison.OrdinalIgnoreCase))
                {
                    if (!_warnedProtectedSave)
                    {
                        _warnedProtectedSave = true;
                        AppError.LogWarn("Setting.Save",
                            $"Skipped overwriting '{fullPath}' because initial load failed without a backup.");
                    }
                    return;
                }

                string? dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                // Write to a sibling temp file first so crashes or concurrent saves never truncate setting.json.
                string tempPath = fullPath + ".tmp";
                using (FileStream fileStream = File.Open(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(fileStream, this, SerializerOptions);
                    fileStream.Flush(flushToDisk: true);
                }

                File.Move(tempPath, fullPath, overwrite: true);
            }
        }

        public void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
            if (ReferenceEquals(Translator.Setting, this))
                RequestSave();
        }

        public static bool IsConfigExist() => File.Exists(DefaultFilePath);
    }
}