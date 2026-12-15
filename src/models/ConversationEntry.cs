using System.ComponentModel;
using System.Runtime.CompilerServices;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.models
{
    public class ConversationEntry : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private string sourceText = string.Empty;
        private string translatedText = string.Empty;
        private bool isActive = true;
        private bool isInterim = true;
        private SpeakerSide speakerSide = SpeakerSide.None;
        private string sourceLanguage = string.Empty;
        private string targetLanguage = string.Empty;

        public DateTime Timestamp { get; init; } = DateTime.Now;
        public string TimeDisplay => Timestamp.ToString("HH:mm");

        public string SourceText
        {
            get => sourceText;
            set
            {
                if (string.CompareOrdinal(sourceText, value) == 0)
                    return;
                sourceText = value;
                OnPropertyChanged();
            }
        }

        public string TranslatedText
        {
            get => translatedText;
            set
            {
                if (string.CompareOrdinal(translatedText, value) == 0)
                    return;
                translatedText = value;
                OnPropertyChanged();
            }
        }

        public bool IsActive
        {
            get => isActive;
            set
            {
                if (isActive == value)
                    return;
                isActive = value;
                OnPropertyChanged();
            }
        }

        public bool IsInterim
        {
            get => isInterim;
            set
            {
                if (isInterim == value)
                    return;
                isInterim = value;
                OnPropertyChanged();
            }
        }

        public SpeakerSide SpeakerSide
        {
            get => speakerSide;
            set
            {
                if (speakerSide == value)
                    return;
                speakerSide = value;
                OnPropertyChanged();
            }
        }

        public string SourceLanguage
        {
            get => sourceLanguage;
            set
            {
                string next = value ?? string.Empty;
                if (string.CompareOrdinal(sourceLanguage, next) == 0)
                    return;
                sourceLanguage = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DirectionBadge));
            }
        }

        public string TargetLanguage
        {
            get => targetLanguage;
            set
            {
                string next = value ?? string.Empty;
                if (string.CompareOrdinal(targetLanguage, next) == 0)
                    return;
                targetLanguage = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DirectionBadge));
            }
        }

        public string DirectionBadge =>
            string.IsNullOrWhiteSpace(sourceLanguage) || string.IsNullOrWhiteSpace(targetLanguage)
                ? string.Empty
                : $"{FormatShortLanguageTag(sourceLanguage)} → {FormatShortLanguageTag(targetLanguage)}";

        public static string FormatShortLanguageTag(string? tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
                return string.Empty;

            string trimmed = tag.Trim();
            if (trimmed.Equals("zh-CN", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("zh-Hans", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("zh", StringComparison.OrdinalIgnoreCase))
                return "中文";
            if (trimmed.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("zh-Hant", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("zh-HK", StringComparison.OrdinalIgnoreCase))
                return "繁中";

            int dash = trimmed.IndexOf('-');
            string primary = dash > 0 ? trimmed.Substring(0, dash) : trimmed;
            return primary.ToUpperInvariant();
        }

        private void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }
}
