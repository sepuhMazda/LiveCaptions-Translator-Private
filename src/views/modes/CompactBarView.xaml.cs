using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LiveCaptionsTranslator.views.modes
{
    public partial class CompactBarView : UserControl
    {
        public CompactBarView()
        {
            InitializeComponent();
        }

        private void TextBlock_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
            CaptionPage.CopyTextBlock(sender);

        private void OriginalCard_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
            CaptionPage.HandleFontWheel(e, isOriginal: true);

        private void TranslatedCard_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
            CaptionPage.HandleFontWheel(e, isOriginal: false);
    }
}
