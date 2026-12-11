using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;

using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.models
{
    public class Caption : INotifyPropertyChanged
    {
        public const int MAX_CONTEXTS = 10;
        public const int MAX_SESSION_FEED = 200;

        private static Caption? instance = null;
        public event PropertyChangedEventHandler? PropertyChanged;

        private string displayOriginalCaption = string.Empty;
        private string displayTranslatedCaption = string.Empty;
        private string overlayOriginalCaption = " ";
        private string overlayCurrentTranslation = " ";
        private string overlayNoticePrefix = " ";
        private TranslatorStatus currentStatus = TranslatorStatus.Listening;
        private string operatorAlertMessage = string.Empty;
        private string latestSessionTranslation = string.Empty;

        public string OriginalCaption { get; set; } = string.Empty;
        public string TranslatedCaption { get; set; } = string.Empty;

        public Queue<TranslationHistoryEntry> Contexts { get; } = new(MAX_CONTEXTS);
        public ObservableCollection<ConversationEntry> SessionFeed { get; } = new();

        public IEnumerable<TranslationHistoryEntry> AwareContexts => GetPreviousContexts(Translator.Setting.NumContexts);
        public string AwareContextsCaption => GetPreviousText(Translator.Setting.NumContexts, TextType.Caption);

        public IEnumerable<TranslationHistoryEntry> DisplayLogCards =>
            GetPreviousContexts(Translator.Setting.DisplaySentences).Reverse();

        public string DisplayOriginalCaption
        {
            get => displayOriginalCaption;
            set
            {
                displayOriginalCaption = value;
                OnPropertyChanged("DisplayOriginalCaption");
            }
        }
        public string DisplayTranslatedCaption
        {
            get => displayTranslatedCaption;
            set
            {
                displayTranslatedCaption = value;
                OnPropertyChanged("DisplayTranslatedCaption");
            }
        }

        public string OverlayOriginalCaption
        {
            get => overlayOriginalCaption;
            set
            {
                overlayOriginalCaption = value;
                OnPropertyChanged("OverlayOriginalCaption");
            }
        }
        public string OverlayNoticePrefix
        {
            get => overlayNoticePrefix;
            set
            {
                overlayNoticePrefix = value;
                OnPropertyChanged("OverlayNoticePrefix");
            }
        }
        public string OverlayCurrentTranslation
        {
            get => overlayCurrentTranslation;
            set
            {
                overlayCurrentTranslation = value;
                OnPropertyChanged("OverlayCurrentTranslation");
            }
        }

        public string OverlayPreviousTranslation =>
            GetPreviousText(Translator.Setting.DisplaySentences, TextType.Translation);

        public TranslatorStatus CurrentStatus
        {
            get => currentStatus;
            set
            {
                if (currentStatus == value)
                    return;
                currentStatus = value;
                OnPropertyChanged();
            }
        }
        public string OperatorAlertMessage
        {
            get => operatorAlertMessage;
            set
            {
                if (string.CompareOrdinal(operatorAlertMessage, value) == 0)
                    return;
                operatorAlertMessage = value;
                OnPropertyChanged();
            }
        }
        public string LatestSessionTranslation
        {
            get => latestSessionTranslation;
            private set
            {
                if (string.CompareOrdinal(latestSessionTranslation, value) == 0)
                    return;
                latestSessionTranslation = value;
                OnPropertyChanged();
            }
        }

        public void UpsertSessionEntry(string sourceText, string translatedText, bool isOverwrite, bool isFinal)
        {
            if (string.IsNullOrWhiteSpace(translatedText))
                return;

            if (translatedText.Contains("[ERROR]") || translatedText.Contains("[WARNING]"))
            {
                OperatorAlertMessage = translatedText;
                return;
            }

            string cleanTranslation = RegexPatterns.NoticePrefix().Replace(translatedText, string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(cleanTranslation))
                return;

            OperatorAlertMessage = string.Empty;
            LatestSessionTranslation = cleanTranslation;

            RunOnUI(() =>
            {
                if (SessionFeed.Count > 0 && isOverwrite)
                {
                    var current = SessionFeed[^1];
                    current.SourceText = sourceText;
                    current.TranslatedText = cleanTranslation;
                    current.IsInterim = !isFinal;
                    current.IsActive = true;
                    return;
                }

                if (SessionFeed.Count > 0)
                {
                    SessionFeed[^1].IsActive = false;
                    SessionFeed[^1].IsInterim = false;
                }

                SessionFeed.Add(new ConversationEntry
                {
                    SourceText = sourceText,
                    TranslatedText = cleanTranslation,
                    IsActive = true,
                    IsInterim = !isFinal
                });

                while (SessionFeed.Count > MAX_SESSION_FEED)
                    SessionFeed.RemoveAt(0);
            });
        }

        public void ClearSessionFeed()
        {
            OperatorAlertMessage = string.Empty;
            LatestSessionTranslation = string.Empty;
            DisplayOriginalCaption = string.Empty;
            DisplayTranslatedCaption = string.Empty;

            RunOnUI(() => SessionFeed.Clear());
        }

        private static void RunOnUI(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
                dispatcher.InvokeAsync(action);
            else
                action();
        }

        private Caption()
        {
        }

        public static Caption GetInstance()
        {
            if (instance != null)
                return instance;
            instance = new Caption();
            return instance;
        }

        public string GetPreviousText(int count, TextType textType)
        {
            if (count <= 0 || Contexts.Count == 0)
                return string.Empty;

            var prev = Contexts
                .Reverse().Take(count).Reverse()
                .Select(entry => entry == null || string.CompareOrdinal(entry.TranslatedText, "N/A") == 0 ||
                                 entry.TranslatedText.Contains("[ERROR]") || entry.TranslatedText.Contains("[WARNING]") ?
                    "" : (textType == TextType.Caption ? entry.SourceText : entry.TranslatedText))
                .Aggregate((accu, cur) =>
                {
                    if (!string.IsNullOrEmpty(accu))
                    {
                        if (Array.IndexOf(TextUtil.PUNC_EOS, accu[^1]) == -1)
                            accu += TextUtil.isCJChar(accu[^1]) ? "。" : ". ";
                        else
                            accu += TextUtil.isCJChar(accu[^1]) ? "" : " ";
                    }
                    cur = RegexPatterns.NoticePrefix().Replace(cur, "");
                    return accu + cur;
                });

            if (textType == TextType.Translation)
                prev = RegexPatterns.NoticePrefix().Replace(prev, "");
            if (!string.IsNullOrEmpty(prev) && Array.IndexOf(TextUtil.PUNC_EOS, prev[^1]) == -1)
                prev += TextUtil.isCJChar(prev[^1]) ? "。" : ".";
            if (!string.IsNullOrEmpty(prev) && Encoding.UTF8.GetByteCount(prev[^1].ToString()) < 2)
                prev += " ";
            return prev;
        }

        public IEnumerable<TranslationHistoryEntry> GetPreviousContexts(int count)
        {
            if (count <= 0 || Contexts.Count == 0)
                return [];

            return Contexts
                .Reverse().Take(count).Reverse()
                .Where(entry => entry != null && string.CompareOrdinal(entry.TranslatedText, "N/A") != 0 &&
                                !entry.TranslatedText.Contains("[ERROR]") &&
                                !entry.TranslatedText.Contains("[WARNING]"));
        }

        public void OnPropertyChanged([CallerMemberName] string propName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }

    public enum TextType
    {
        Caption,
        Translation
    }
}