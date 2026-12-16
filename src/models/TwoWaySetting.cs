using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.models
{
    public class TwoWaySetting : INotifyPropertyChanged
    {
        public const string DefaultLanguageA = "zh-CN";
        public const string DefaultLanguageB = "id-ID";
        public const string DefaultLocalWhisperModel = "ggml-small-q5_1.bin";
        public const int DefaultLocalWhisperStartupTimeoutSeconds = 90;
        private const string LegacyBrokenWhisperServerUrl =
            "https://github.com/ggml-org/whisper.cpp/releases/latest/download/whisper-bin-x64.zip";
        public const string DefaultLocalWhisperServerUrl =
            "https://api.github.com/repos/ggml-org/whisper.cpp/releases?per_page=15";
        public const string DefaultLocalWhisperModelBaseUrl =
            "https://huggingface.co/ggerganov/whisper.cpp/resolve/main";
        public const string DefaultGeminiApiBaseUrl = "https://generativelanguage.googleapis.com/v1beta";
        public const string DefaultGeminiModel = "gemini-flash-latest";
        public const string DefaultSttApiUrl = "https://api.groq.com/openai/v1/audio/transcriptions";
        public const string DefaultSttModelsUrl = "https://api.groq.com/openai/v1/models";
        public const string DefaultSttModel = "whisper-large-v3-turbo";

        public const string DefaultGeminiPrompt =
            "You are a simultaneous bilingual interpreter for a two-speaker conversation between {0} and {1}. " +
            "Listen to the audio, identify which of those two languages ({0} or {1}) the speaker is using based on both the audio and recent dialogue context, " +
            "transcribe accurately (preserving personal names), and translate naturally into the other language. " +
            "Recent dialogue context:\n{2}\n" +
            "Respond ONLY with a valid JSON object: {\"lang\":\"<BCP-47 tag matching {0} or {1}>\",\"source\":\"<transcript>\",\"translation\":\"<translation>\"}. " +
            "If the audio is silence or unintelligible noise, return {\"lang\":\"\",\"source\":\"\",\"translation\":\"\"}.";

        public const string DefaultBidirectionalPrompt =
            "You are a simultaneous bilingual interpreter. Translate the speaker's utterance enclosed in 🔤 from {1} into {0} in one natural line. " +
            "Use the recent dialogue context below to resolve pronouns, tone, and personal names consistently without translating personal names awkwardly. " +
            "Do not add explanations and remove all 🔤 from output.\n" +
            "Recent dialogue context:\n{2}";

        public event PropertyChangedEventHandler? PropertyChanged;

        private bool enabled = false;
        private string languageA = DefaultLanguageA;
        private string languageB = DefaultLanguageB;
        private AudioInputTopology audioTopology = AudioInputTopology.SingleMicAutoDetect;
        private string micDeviceId = string.Empty;
        private string loopbackDeviceId = string.Empty;
        private TwoWayLayoutMode layoutMode = TwoWayLayoutMode.ChatBubbles;
        private TwoWayEngineProvider engineProvider = TwoWayEngineProvider.LocalWhisper;
        private int contextTurns = 6;

        private double vadSensitivity = 0.015;
        private int silencePauseMs = 500;
        private int minUtteranceMs = 350;
        private int maxUtteranceSeconds = 8;
        private int preRollMs = 300;

        private string localWhisperDirectory = string.Empty;
        private string localWhisperModel = DefaultLocalWhisperModel;
        private string localWhisperServerUrl = DefaultLocalWhisperServerUrl;
        private string localWhisperModelBaseUrl = DefaultLocalWhisperModelBaseUrl;
        private int localWhisperPort = 0;
        private int localWhisperThreads = 0;
        private int localWhisperStartupTimeoutSeconds = DefaultLocalWhisperStartupTimeoutSeconds;

        private string geminiApiBaseUrl = DefaultGeminiApiBaseUrl;
        private string geminiApiKey = string.Empty;
        private string geminiModel = DefaultGeminiModel;
        private string geminiPrompt = DefaultGeminiPrompt;

        private string sttApiUrl = DefaultSttApiUrl;
        private string sttModelsUrl = DefaultSttModelsUrl;
        private string sttApiKey = string.Empty;
        private string sttModel = DefaultSttModel;

        private string bidirectionalPrompt = DefaultBidirectionalPrompt;

        public bool Enabled
        {
            get => enabled;
            set => SetField(ref enabled, value);
        }

        public string LanguageA
        {
            get => languageA;
            set => SetField(ref languageA, value);
        }

        public string LanguageB
        {
            get => languageB;
            set => SetField(ref languageB, value);
        }

        public AudioInputTopology AudioTopology
        {
            get => audioTopology;
            set => SetField(ref audioTopology, value);
        }

        public string MicDeviceId
        {
            get => micDeviceId;
            set => SetField(ref micDeviceId, value);
        }

        public string LoopbackDeviceId
        {
            get => loopbackDeviceId;
            set => SetField(ref loopbackDeviceId, value);
        }

        public TwoWayLayoutMode LayoutMode
        {
            get => layoutMode;
            set => SetField(ref layoutMode, value);
        }

        public TwoWayEngineProvider EngineProvider
        {
            get => engineProvider;
            set => SetField(ref engineProvider, value);
        }

        public int ContextTurns
        {
            get => contextTurns;
            set => SetField(ref contextTurns, Math.Clamp(value, 0, 20));
        }

        public double VadSensitivity
        {
            get => vadSensitivity;
            set => SetField(ref vadSensitivity, Math.Clamp(value, 0.001, 0.5));
        }

        public int SilencePauseMs
        {
            get => silencePauseMs;
            set => SetField(ref silencePauseMs, Math.Clamp(value, 200, 3000));
        }

        public int MinUtteranceMs
        {
            get => minUtteranceMs;
            set => SetField(ref minUtteranceMs, Math.Clamp(value, 100, 2000));
        }

        public int MaxUtteranceSeconds
        {
            get => maxUtteranceSeconds;
            set => SetField(ref maxUtteranceSeconds, Math.Clamp(value, 3, 60));
        }

        public int PreRollMs
        {
            get => preRollMs;
            set => SetField(ref preRollMs, Math.Clamp(value, 0, 1000));
        }

        public string LocalWhisperDirectory
        {
            get => localWhisperDirectory;
            set => SetField(ref localWhisperDirectory, value);
        }

        public string LocalWhisperModel
        {
            get => localWhisperModel;
            set => SetField(ref localWhisperModel, value);
        }

        public string LocalWhisperServerUrl
        {
            get => localWhisperServerUrl;
            set => SetField(ref localWhisperServerUrl, value);
        }

        public string LocalWhisperModelBaseUrl
        {
            get => localWhisperModelBaseUrl;
            set => SetField(ref localWhisperModelBaseUrl, value);
        }

        public int LocalWhisperPort
        {
            get => localWhisperPort;
            set => SetField(ref localWhisperPort, Math.Clamp(value, 0, 65535));
        }

        public int LocalWhisperThreads
        {
            get => localWhisperThreads;
            set => SetField(ref localWhisperThreads, Math.Clamp(value, 0, 32));
        }

        public int LocalWhisperStartupTimeoutSeconds
        {
            get => localWhisperStartupTimeoutSeconds;
            set => SetField(ref localWhisperStartupTimeoutSeconds, Math.Clamp(value, 10, 600));
        }

        public int ResolveLocalWhisperThreads() =>
            localWhisperThreads > 0
                ? Math.Clamp(localWhisperThreads, 1, 32)
                : Math.Clamp(Environment.ProcessorCount / 2, 4, 12);

        public string GeminiApiBaseUrl
        {
            get => geminiApiBaseUrl;
            set => SetField(ref geminiApiBaseUrl, value);
        }

        [JsonConverter(typeof(ProtectedSecretConverter))]
        public string GeminiApiKey
        {
            get => geminiApiKey;
            set => SetField(ref geminiApiKey, value);
        }

        public string GeminiModel
        {
            get => geminiModel;
            set => SetField(ref geminiModel, value);
        }

        public string GeminiPrompt
        {
            get => geminiPrompt;
            set => SetField(ref geminiPrompt, value);
        }

        public string SttApiUrl
        {
            get => sttApiUrl;
            set => SetField(ref sttApiUrl, value);
        }

        public string SttModelsUrl
        {
            get => sttModelsUrl;
            set => SetField(ref sttModelsUrl, value);
        }

        [JsonConverter(typeof(ProtectedSecretConverter))]
        public string SttApiKey
        {
            get => sttApiKey;
            set => SetField(ref sttApiKey, value);
        }

        public string SttModel
        {
            get => sttModel;
            set => SetField(ref sttModel, value);
        }

        public string BidirectionalPrompt
        {
            get => bidirectionalPrompt;
            set => SetField(ref bidirectionalPrompt, value);
        }

        public string ResolveLocalWhisperDirectory()
        {
            if (!string.IsNullOrWhiteSpace(localWhisperDirectory))
                return Path.GetFullPath(localWhisperDirectory.Trim());

            // Prefer a portable side-by-side "whisper" folder next to the exe when pre-bundled.
            string portableDir = Path.Combine(AppError.GetAppDirectory(), "whisper");
            if (Directory.Exists(Path.Combine(portableDir, "bin")) ||
                Directory.Exists(Path.Combine(portableDir, "models")))
            {
                return portableDir;
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LiveCaptionsTranslator",
                "whisper");
        }

        public void NormalizeDefaults()
        {
            languageA = string.IsNullOrWhiteSpace(languageA) ? DefaultLanguageA : languageA.Trim();
            languageB = string.IsNullOrWhiteSpace(languageB) ? DefaultLanguageB : languageB.Trim();
            if (!Enum.IsDefined(typeof(AudioInputTopology), audioTopology))
                audioTopology = AudioInputTopology.SingleMicAutoDetect;
            if (!Enum.IsDefined(typeof(TwoWayLayoutMode), layoutMode))
                layoutMode = TwoWayLayoutMode.ChatBubbles;
            if (!Enum.IsDefined(typeof(TwoWayEngineProvider), engineProvider))
                engineProvider = TwoWayEngineProvider.LocalWhisper;

            micDeviceId ??= string.Empty;
            loopbackDeviceId ??= string.Empty;
            contextTurns = Math.Clamp(contextTurns, 0, 20);
            vadSensitivity = double.IsFinite(vadSensitivity) ? Math.Clamp(vadSensitivity, 0.001, 0.5) : 0.015;
            silencePauseMs = Math.Clamp(silencePauseMs, 200, 3000);
            minUtteranceMs = Math.Clamp(minUtteranceMs, 100, 2000);
            maxUtteranceSeconds = Math.Clamp(maxUtteranceSeconds, 3, 60);
            preRollMs = Math.Clamp(preRollMs, 0, 1000);

            localWhisperDirectory ??= string.Empty;
            localWhisperModel = string.IsNullOrWhiteSpace(localWhisperModel) ? DefaultLocalWhisperModel : localWhisperModel.Trim();
            localWhisperServerUrl = string.IsNullOrWhiteSpace(localWhisperServerUrl) ||
                                    string.Equals(localWhisperServerUrl.Trim(), LegacyBrokenWhisperServerUrl, StringComparison.OrdinalIgnoreCase)
                ? DefaultLocalWhisperServerUrl
                : localWhisperServerUrl.Trim();
            localWhisperModelBaseUrl = string.IsNullOrWhiteSpace(localWhisperModelBaseUrl) ? DefaultLocalWhisperModelBaseUrl : localWhisperModelBaseUrl.Trim();
            localWhisperPort = Math.Clamp(localWhisperPort, 0, 65535);
            localWhisperThreads = Math.Clamp(localWhisperThreads, 0, 32);
            localWhisperStartupTimeoutSeconds = localWhisperStartupTimeoutSeconds <= 0
                ? DefaultLocalWhisperStartupTimeoutSeconds
                : Math.Clamp(localWhisperStartupTimeoutSeconds, 10, 600);

            geminiApiBaseUrl = string.IsNullOrWhiteSpace(geminiApiBaseUrl) ? DefaultGeminiApiBaseUrl : geminiApiBaseUrl.Trim();
            geminiApiKey ??= string.Empty;
            geminiModel = string.IsNullOrWhiteSpace(geminiModel) ? DefaultGeminiModel : geminiModel.Trim();
            geminiPrompt = string.IsNullOrWhiteSpace(geminiPrompt) ? DefaultGeminiPrompt : geminiPrompt;

            sttApiUrl = string.IsNullOrWhiteSpace(sttApiUrl) ? DefaultSttApiUrl : sttApiUrl.Trim();
            sttModelsUrl = string.IsNullOrWhiteSpace(sttModelsUrl) ? DefaultSttModelsUrl : sttModelsUrl.Trim();
            sttApiKey ??= string.Empty;
            sttModel = string.IsNullOrWhiteSpace(sttModel) ? DefaultSttModel : sttModel.Trim();

            bidirectionalPrompt = string.IsNullOrWhiteSpace(bidirectionalPrompt) ? DefaultBidirectionalPrompt : bidirectionalPrompt;
        }

        private void SetField<T>(ref T field, T value, [CallerMemberName] string propName = "")
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return;
            field = value;
            OnPropertyChanged(propName);
        }

        public void OnPropertyChanged([CallerMemberName] string propName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
            Translator.Setting?.RequestSave();
        }
    }
}
