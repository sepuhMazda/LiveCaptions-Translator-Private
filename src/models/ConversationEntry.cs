using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LiveCaptionsTranslator.models
{
    public class ConversationEntry : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private string sourceText = string.Empty;
        private string translatedText = string.Empty;
        private bool isActive = true;
        private bool isInterim = true;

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

        private void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }
}
