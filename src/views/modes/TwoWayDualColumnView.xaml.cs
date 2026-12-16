using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.views.modes
{
    public partial class TwoWayDualColumnView : UserControl
    {
        public ObservableCollection<ConversationEntry> SpeakerAFeed { get; } = new();
        public ObservableCollection<ConversationEntry> SpeakerBFeed { get; } = new();

        public TwoWayDualColumnView()
        {
            InitializeComponent();
            SpeakerAItems.ItemsSource = SpeakerAFeed;
            SpeakerBItems.ItemsSource = SpeakerBFeed;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (Translator.Caption != null)
            {
                Translator.Caption.SessionFeed.CollectionChanged -= SessionFeed_CollectionChanged;
                Translator.Caption.SessionFeed.CollectionChanged += SessionFeed_CollectionChanged;
            }
            if (Translator.Setting?.TwoWay != null)
            {
                Translator.Setting.TwoWay.PropertyChanged -= TwoWay_PropertyChanged;
                Translator.Setting.TwoWay.PropertyChanged += TwoWay_PropertyChanged;
            }

            UpdateHeaders();
            SyncColumns();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (Translator.Caption != null)
                Translator.Caption.SessionFeed.CollectionChanged -= SessionFeed_CollectionChanged;
            if (Translator.Setting?.TwoWay != null)
                Translator.Setting.TwoWay.PropertyChanged -= TwoWay_PropertyChanged;
        }

        private void TwoWay_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(TwoWaySetting.LanguageA) or nameof(TwoWaySetting.LanguageB))
                Dispatcher.InvokeAsync(UpdateHeaders);
        }

        private void SessionFeed_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems != null)
            {
                var added = e.NewItems.OfType<ConversationEntry>().ToList();
                Dispatcher.InvokeAsync(() =>
                {
                    bool touchedA = false, touchedB = false;
                    foreach (var entry in added)
                    {
                        if (entry.SpeakerSide == SpeakerSide.SpeakerB)
                        {
                            SpeakerBFeed.Add(entry);
                            touchedB = true;
                        }
                        else
                        {
                            SpeakerAFeed.Add(entry);
                            touchedA = true;
                        }
                    }

                    if (touchedA)
                        LeftScrollViewer.ScrollToEnd();
                    if (touchedB)
                        RightScrollViewer.ScrollToEnd();
                });
                return;
            }

            if (e.Action == NotifyCollectionChangedAction.Remove && e.OldItems != null)
            {
                var removed = e.OldItems.OfType<ConversationEntry>().ToList();
                Dispatcher.InvokeAsync(() =>
                {
                    foreach (var entry in removed)
                    {
                        if (entry.SpeakerSide == SpeakerSide.SpeakerB)
                            SpeakerBFeed.Remove(entry);
                        else
                            SpeakerAFeed.Remove(entry);
                    }
                });
                return;
            }

            Dispatcher.InvokeAsync(SyncColumns);
        }

        private void UpdateHeaders()
        {
            var twoWay = Translator.Setting?.TwoWay;
            string a = ConversationEntry.FormatShortLanguageTag(twoWay?.LanguageA ?? TwoWaySetting.DefaultLanguageA);
            string b = ConversationEntry.FormatShortLanguageTag(twoWay?.LanguageB ?? TwoWaySetting.DefaultLanguageB);
            SpeakerAHeader.Text = $"{a} → {b}";
            SpeakerBHeader.Text = $"{b} → {a}";
        }

        private void SyncColumns()
        {
            SpeakerAFeed.Clear();
            SpeakerBFeed.Clear();
            var feed = Translator.Caption?.SessionFeed;
            if (feed == null)
                return;

            foreach (var entry in feed)
            {
                if (entry.SpeakerSide == SpeakerSide.SpeakerB)
                    SpeakerBFeed.Add(entry);
                else
                    SpeakerAFeed.Add(entry);
            }

            Dispatcher.InvokeAsync(() =>
            {
                LeftScrollViewer.ScrollToEnd();
                RightScrollViewer.ScrollToEnd();
            }, DispatcherPriority.Background);
        }

        private void TextBlock_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
            CaptionPage.CopyTextBlock(sender);

        private void OriginalText_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
            CaptionPage.HandleFontWheel(e, isOriginal: true);

        private void TranslatedText_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
            CaptionPage.HandleFontWheel(e, isOriginal: false);
    }
}
