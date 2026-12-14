using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LiveCaptionsTranslator.views.modes
{
    public partial class ConversationFeedView : UserControl
    {
        private readonly FeedAutoScroll _autoScroll;

        public ConversationFeedView()
        {
            InitializeComponent();
            _autoScroll = new FeedAutoScroll(FeedScrollViewer, JumpToLatestButton);
            Loaded += (_, _) => _autoScroll.Attach();
            Unloaded += (_, _) => _autoScroll.Detach();
        }

        private void JumpToLatestButton_Click(object sender, RoutedEventArgs e) =>
            _autoScroll.JumpToLatest();

        private void TextBlock_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
            CaptionPage.CopyTextBlock(sender);

        private void OriginalText_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
            CaptionPage.HandleFontWheel(e, isOriginal: true);

        private void TranslatedText_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
            CaptionPage.HandleFontWheel(e, isOriginal: false);
    }
}
