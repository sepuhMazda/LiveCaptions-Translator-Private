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
        private double audioInputLevel = 0.0;

        public string OriginalCaption { get; set; } = string.Empty;
        public string TranslatedCaption { get; set; } = string.Empty;

        public Queue<TranslationHistoryEntry> Contexts { get; } = new(MAX_CONTEXTS);
        public ObservableCollection<ConversationEntry> SessionFeed { get; } = new();

        private readonly object _contextsLock = new();
        private readonly object _dialogueLock = new();

        public int ContextCount
        {
            get
            {
                lock (_contextsLock)
                    return Contexts.Count;
            }
        }

        public void AddContext(TranslationHistoryEntry entry)
        {
            lock (_contextsLock)
            {
                if (Contexts.Count >= MAX_CONTEXTS)
                    Contexts.Dequeue();
                Contexts.Enqueue(entry);
            }
        }

        public void ClearContexts()
        {
            lock (_contextsLock)
                Contexts.Clear();
        }

        public void ClearDialogueContext()
        {
            lock (_dialogueLock)
                _recentDialogue.Clear();
        }
        private readonly List<(SpeakerSide Side, string SourceLang, string TargetLang, string SourceText, string TranslatedText)> _recentDialogue = new();

        public SpeakerSide LastSpeakerSide
        {
            get
            {
                lock (_dialogueLock)
                    return _recentDialogue.Count > 0 ? _recentDialogue[^1].Side : SpeakerSide.None;
            }
        }

        public IEnumerable<TranslationHistoryEntry> AwareContexts => GetPreviousContexts(Translator.Setting.NumContexts);
        public string AwareContextsCaption => GetPreviousText(Translator.Setting.NumContexts, TextType.Caption);

        public IEnumerable<TranslationHistoryEntry> DisplayLogCards =>
            GetPreviousContexts(Translator.Setting.DisplaySentences).Reverse();

        public string DisplayOriginalCaption
        {
            get => displayOriginalCaption;
            set
            {
                if (string.CompareOrdinal(displayOriginalCaption, value) == 0)
                    return;
                displayOriginalCaption = value;
                OnPropertyChanged("DisplayOriginalCaption");
            }
        }
        public string DisplayTranslatedCaption
        {
            get => displayTranslatedCaption;
            set
            {
                if (string.CompareOrdinal(displayTranslatedCaption, value) == 0)
                    return;
                displayTranslatedCaption = value;
                OnPropertyChanged("DisplayTranslatedCaption");
            }
        }

        public string OverlayOriginalCaption
        {
            get => overlayOriginalCaption;
            set
            {
                if (string.CompareOrdinal(overlayOriginalCaption, value) == 0)
                    return;
                overlayOriginalCaption = value;
                OnPropertyChanged("OverlayOriginalCaption");
            }
        }
        public string OverlayNoticePrefix
        {
            get => overlayNoticePrefix;
            set
            {
                if (string.CompareOrdinal(overlayNoticePrefix, value) == 0)
                    return;
                overlayNoticePrefix = value;
                OnPropertyChanged("OverlayNoticePrefix");
            }
        }
        public string OverlayCurrentTranslation
        {
            get => overlayCurrentTranslation;
            set
            {
                if (string.CompareOrdinal(overlayCurrentTranslation, value) == 0)
                    return;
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
        public double AudioInputLevel
        {
            get => audioInputLevel;
            set
            {
                double clamped = Math.Clamp(value, 0.0, 1.0);
                if (Math.Abs(audioInputLevel - clamped) < 0.01 && clamped > 0.0)
                    return;
                if (audioInputLevel == clamped)
                    return;
                audioInputLevel = clamped;
                OnPropertyChanged();
            }
        }

        public void UpsertSessionEntry(
            string sourceText,
            string translatedText,
            bool isOverwrite,
            bool isFinal,
            SpeakerSide speakerSide = SpeakerSide.None,
            string sourceLanguage = "",
            string targetLanguage = "")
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
            bool isPreviewPlaceholder = !isFinal && cleanTranslation == "…";
            if (!isPreviewPlaceholder)
            {
                LatestSessionTranslation = cleanTranslation;

                lock (_dialogueLock)
                {
                    var turn = (speakerSide, sourceLanguage ?? string.Empty, targetLanguage ?? string.Empty, sourceText, cleanTranslation);
                    if (isOverwrite && _recentDialogue.Count > 0)
                        _recentDialogue[^1] = turn;
                    else
                    {
                        _recentDialogue.Add(turn);
                        if (_recentDialogue.Count > MAX_CONTEXTS * 2)
                            _recentDialogue.RemoveAt(0);
                    }
                }
            }

            RunOnUI(() =>
            {
                if (SessionFeed.Count > 0 && isOverwrite)
                {
                    var current = SessionFeed[^1];
                    current.SourceText = sourceText;
                    current.TranslatedText = cleanTranslation;
                    current.IsInterim = !isFinal;
                    current.IsActive = true;
                    current.SpeakerSide = speakerSide;
                    current.SourceLanguage = sourceLanguage ?? string.Empty;
                    current.TargetLanguage = targetLanguage ?? string.Empty;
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
                    IsInterim = !isFinal,
                    SpeakerSide = speakerSide,
                    SourceLanguage = sourceLanguage ?? string.Empty,
                    TargetLanguage = targetLanguage ?? string.Empty
                });

                while (SessionFeed.Count > MAX_SESSION_FEED)
                    SessionFeed.RemoveAt(0);
            });
        }

        public void DiscardLastInterimEntry()
        {
            RunOnUI(() =>
            {
                if (SessionFeed.Count > 0 && SessionFeed[^1].IsInterim)
                {
                    SessionFeed.RemoveAt(SessionFeed.Count - 1);
                    if (SessionFeed.Count > 0)
                        SessionFeed[^1].IsActive = true;
                }
            });
        }

        public string GetBidirectionalContextSummary(int turns)
        {
            if (turns <= 0)
                return string.Empty;

            List<(SpeakerSide Side, string SourceLang, string TargetLang, string SourceText, string TranslatedText)> snapshot;
            lock (_dialogueLock)
            {
                if (_recentDialogue.Count == 0)
                    return string.Empty;
                int skip = Math.Max(0, _recentDialogue.Count - turns);
                snapshot = _recentDialogue.Skip(skip).ToList();
            }

            var sb = new StringBuilder();
            foreach (var item in snapshot)
            {
                string label = item.Side switch
                {
                    SpeakerSide.SpeakerA => "Speaker A",
                    SpeakerSide.SpeakerB => "Speaker B",
                    _ => "Speaker"
                };
                string langInfo = !string.IsNullOrWhiteSpace(item.SourceLang) && !string.IsNullOrWhiteSpace(item.TargetLang)
                    ? $" ({item.SourceLang} -> {item.TargetLang})"
                    : string.Empty;
                sb.AppendLine($"- {label}{langInfo}: \"{item.SourceText}\" => \"{item.TranslatedText}\"");
            }
            return sb.ToString().TrimEnd();
        }

        public string GetRecentSourcePrompt(int turns, int maxChars = 220)
        {
            if (turns <= 0 || maxChars <= 0)
                return string.Empty;

            string combined;
            lock (_dialogueLock)
            {
                if (_recentDialogue.Count == 0)
                    return string.Empty;
                int skip = Math.Max(0, _recentDialogue.Count - turns);
                combined = string.Join(" ", _recentDialogue.Skip(skip).Select(x => x.SourceText));
            }

            combined = combined.Trim();
            if (combined.Length > maxChars)
                combined = combined.Substring(combined.Length - maxChars);
            return combined;
        }

        public void ClearSessionFeed()
        {
            OperatorAlertMessage = string.Empty;
            LatestSessionTranslation = string.Empty;
            TranslatedCaption = string.Empty;
            DisplayOriginalCaption = string.Empty;
            DisplayTranslatedCaption = string.Empty;
            OverlayOriginalCaption = " ";
            OverlayNoticePrefix = " ";
            OverlayCurrentTranslation = " ";

            ClearDialogueContext();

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
            if (count <= 0)
                return string.Empty;

            List<TranslationHistoryEntry> snapshot;
            lock (_contextsLock)
            {
                if (Contexts.Count == 0)
                    return string.Empty;
                snapshot = Contexts.ToList();
            }

            var prev = snapshot
                .TakeLast(count)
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
            if (count <= 0)
                return [];

            List<TranslationHistoryEntry> snapshot;
            lock (_contextsLock)
            {
                if (Contexts.Count == 0)
                    return [];
                snapshot = Contexts.ToList();
            }

            return snapshot
                .TakeLast(count)
                .Where(entry => entry != null && string.CompareOrdinal(entry.TranslatedText, "N/A") != 0 &&
                                !entry.TranslatedText.Contains("[ERROR]") &&
                                !entry.TranslatedText.Contains("[WARNING]"))
                .ToList();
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