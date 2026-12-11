using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace LiveCaptionsTranslator.views.modes
{
    public partial class ConversationFeedView : UserControl
    {
        private bool autoScroll = true;

        public ConversationFeedView()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (Translator.Caption == null)
                return;

            Translator.Caption.SessionFeed.CollectionChanged += SessionFeed_CollectionChanged;
            Translator.Caption.PropertyChanged += Caption_PropertyChanged;
            if (autoScroll)
                ScrollToLatestAsync();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (Translator.Caption == null)
                return;

            Translator.Caption.SessionFeed.CollectionChanged -= SessionFeed_CollectionChanged;
            Translator.Caption.PropertyChanged -= Caption_PropertyChanged;
        }

        private void SessionFeed_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (autoScroll)
                ScrollToLatestAsync();
        }

        private void Caption_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (autoScroll && e.PropertyName == nameof(models.Caption.LatestSessionTranslation))
                ScrollToLatestAsync();
        }

        private void ScrollToLatestAsync()
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (autoScroll)
                    FeedScrollViewer.ScrollToEnd();
            }, DispatcherPriority.Background);
        }

        private void FeedScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.ExtentHeightChange == 0)
            {
                autoScroll = FeedScrollViewer.VerticalOffset >= FeedScrollViewer.ScrollableHeight - 24;
                JumpToLatestButton.Visibility = autoScroll ? Visibility.Collapsed : Visibility.Visible;
            }
            else if (autoScroll)
            {
                FeedScrollViewer.ScrollToEnd();
            }
        }

        private void JumpToLatestButton_Click(object sender, RoutedEventArgs e)
        {
            autoScroll = true;
            JumpToLatestButton.Visibility = Visibility.Collapsed;
            FeedScrollViewer.ScrollToEnd();
        }

        private void TextBlock_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
            CaptionPage.CopyTextBlock(sender);

        private void OriginalText_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
            CaptionPage.HandleFontWheel(e, isOriginal: true);

        private void TranslatedText_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
            CaptionPage.HandleFontWheel(e, isOriginal: false);
    }
}
