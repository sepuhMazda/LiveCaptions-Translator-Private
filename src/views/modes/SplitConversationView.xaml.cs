using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LiveCaptionsTranslator.views.modes
{
    public partial class SplitConversationView : UserControl
    {
        public SplitConversationView()
        {
            InitializeComponent();
        }

        private void SplitRoot_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool isPortrait = ActualWidth < 600;
            if (isPortrait)
            {
                LeftColumn.Width = new GridLength(1, GridUnitType.Star);
                RightColumn.Width = new GridLength(0);
                TopRow.Height = new GridLength(1, GridUnitType.Star);
                BottomRow.Height = new GridLength(1, GridUnitType.Star);
                Grid.SetRow(TranslationPanel, 1);
                Grid.SetColumn(TranslationPanel, 0);
            }
            else
            {
                LeftColumn.Width = new GridLength(1, GridUnitType.Star);
                RightColumn.Width = new GridLength(1, GridUnitType.Star);
                TopRow.Height = new GridLength(1, GridUnitType.Star);
                BottomRow.Height = new GridLength(0);
                Grid.SetRow(TranslationPanel, 0);
                Grid.SetColumn(TranslationPanel, 1);
            }
        }

        private void TextBlock_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
            CaptionPage.CopyTextBlock(sender);

        private void OriginalPanel_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
            CaptionPage.HandleFontWheel(e, isOriginal: true);

        private void TranslatedPanel_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
            CaptionPage.HandleFontWheel(e, isOriginal: false);
    }
}
