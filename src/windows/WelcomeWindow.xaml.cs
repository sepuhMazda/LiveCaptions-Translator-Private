using System.Windows;
using System.Diagnostics;
using System.Windows.Navigation;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator
{
    public partial class WelcomeWindow : FluentWindow
    {
        public WelcomeWindow()
        {
            InitializeComponent();

            Loaded += (s, e) =>
            {
                ThemeManager.AttachWindow(
                    this,
                    Translator.Setting?.AppTheme ?? AppThemeMode.System,
                    Translator.Setting?.UseSystemAccent ?? true);
            };
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        }
    }
}

