using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.Utils;
using LiveCaptionsTranslator.views.modes;
using TextBlock = System.Windows.Controls.TextBlock;

namespace LiveCaptionsTranslator
{
    public partial class CaptionPage : Page
    {
        public const int CARD_HEIGHT = 110;

        private static CaptionPage? instance;
        public static CaptionPage? Instance => instance;

        private ConversationFeedView? feedView;
        private SplitConversationView? splitView;
        private CompactBarView? compactView;

        public CaptionPage()
        {
            InitializeComponent();
            DataContext = Translator.Caption;
            instance = this;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;

            ApplyViewMode(Translator.Setting.ViewMode);
            UpdateStatusVisuals();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (Translator.Caption != null)
            {
                Translator.Caption.PropertyChanged -= Caption_PropertyChanged;
                Translator.Caption.PropertyChanged += Caption_PropertyChanged;
            }
            if (Translator.Setting != null)
            {
                Translator.Setting.PropertyChanged -= Setting_PropertyChanged;
                Translator.Setting.PropertyChanged += Setting_PropertyChanged;
            }
            if (Application.Current.MainWindow is MainWindow mw)
            {
                mw.PresentationStateChanged -= UpdateTvLaunchVisual;
                mw.PresentationStateChanged += UpdateTvLaunchVisual;
            }

            ApplyViewMode(Translator.Setting.ViewMode);
            UpdateStatusVisuals();
            UpdateTvLaunchVisual();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (Translator.Caption != null)
                Translator.Caption.PropertyChanged -= Caption_PropertyChanged;
            if (Translator.Setting != null)
                Translator.Setting.PropertyChanged -= Setting_PropertyChanged;

            if (Application.Current.MainWindow is MainWindow mw)
            {
                mw.CaptionLogButton.Visibility = Visibility.Collapsed;
                mw.PresentationStateChanged -= UpdateTvLaunchVisual;
            }
        }

        private void Caption_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Caption.CurrentStatus) or nameof(Caption.OperatorAlertMessage))
                Dispatcher.InvokeAsync(UpdateStatusVisuals);
        }

        private void Setting_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Setting.ViewMode))
                Dispatcher.InvokeAsync(() => ApplyViewMode(Translator.Setting.ViewMode));
        }

        private void UpdateStatusVisuals()
        {
            if (Translator.Caption == null)
                return;

            var status = Translator.Caption.CurrentStatus;
            StatusText.SetResourceReference(TextBlock.TextProperty, $"Loc.Status.{status}");
            StatusDot.Fill = status switch
            {
                TranslatorStatus.Listening => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x22, 0xC5, 0x5E)),
                TranslatorStatus.Translating => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8)),
                TranslatorStatus.Standby => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8)),
                TranslatorStatus.Paused => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF5, 0x9E, 0x0B)),
                TranslatorStatus.Reconnecting => new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEF, 0x44, 0x44)),
                _ => Brushes.Gray
            };

            if (PauseToggleButton.Icon is SymbolIcon pauseIcon)
            {
                pauseIcon.Symbol = Translator.LogOnlyFlag ? SymbolRegular.Play16 : SymbolRegular.Pause16;
                pauseIcon.Filled = Translator.LogOnlyFlag;
            }

            AlertBadge.Visibility = string.IsNullOrWhiteSpace(Translator.Caption.OperatorAlertMessage)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void ApplyViewMode(ConversationViewMode mode)
        {
            ModeFeedButton.Appearance = mode == ConversationViewMode.Feed
                ? ControlAppearance.Primary : ControlAppearance.Transparent;
            ModeSplitButton.Appearance = mode == ConversationViewMode.Split
                ? ControlAppearance.Primary : ControlAppearance.Transparent;
            ModeCompactButton.Appearance = mode == ConversationViewMode.Compact
                ? ControlAppearance.Primary : ControlAppearance.Transparent;

            ModeHost.Content = mode switch
            {
                ConversationViewMode.Split => splitView ??= new SplitConversationView(),
                ConversationViewMode.Compact => compactView ??= new CompactBarView(),
                _ => feedView ??= new ConversationFeedView(),
            };

            if (Application.Current.MainWindow is MainWindow mw)
            {
                mw.CaptionLogButton.Visibility = mode == ConversationViewMode.Compact
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }

            AutoHeight();
        }

        private void ModeFeedButton_Click(object sender, RoutedEventArgs e) =>
            Translator.Setting.ViewMode = ConversationViewMode.Feed;

        private void ModeSplitButton_Click(object sender, RoutedEventArgs e) =>
            Translator.Setting.ViewMode = ConversationViewMode.Split;

        private void ModeCompactButton_Click(object sender, RoutedEventArgs e) =>
            Translator.Setting.ViewMode = ConversationViewMode.Compact;

        private void PauseToggleButton_Click(object sender, RoutedEventArgs e)
        {
            (Application.Current.MainWindow as MainWindow)?.TogglePauseState();
            UpdateStatusVisuals();
        }

        private void ClearSessionButton_Click(object sender, RoutedEventArgs e)
        {
            Translator.Caption?.ClearSessionFeed();
            Translator.ClearContexts();
        }

        private void TvLaunchButton_Click(object sender, RoutedEventArgs e)
        {
            (Application.Current.MainWindow as MainWindow)?.TogglePresentationWindow();
            UpdateTvLaunchVisual();
        }

        private void UpdateTvLaunchVisual()
        {
            bool isLive = (Application.Current.MainWindow as MainWindow)?.IsPresentationActive == true;
            TvLaunchButton.Appearance = isLive ? ControlAppearance.Success : ControlAppearance.Secondary;
            TvLaunchButton.SetResourceReference(ContentControl.ContentProperty,
                isLive ? "Loc.Tv.LiveBadge" : "Loc.Tv.Launch");
            if (TvLaunchButton.Icon is SymbolIcon icon)
                icon.Filled = isLive;
        }

        internal static void CopyTextBlock(object sender)
        {
            if (sender is not TextBlock textBlock || string.IsNullOrWhiteSpace(textBlock.Text))
                return;

            try
            {
                Clipboard.SetText(textBlock.Text);
                string title = Application.Current?.TryFindResource("Loc.Common.Copied") as string ?? "Copied.";
                SnackbarHost.Show(title, textBlock.Text, SnackbarType.Info, 100);
            }
            catch
            {
                SnackbarHost.Show("Copy Failed.", string.Empty, SnackbarType.Error, 100);
            }
        }

        internal static void HandleFontWheel(MouseWheelEventArgs e, bool isOriginal)
        {
            if (Keyboard.Modifiers != ModifierKeys.Control)
                return;

            int delta = e.Delta > 0 ? StyleConsts.DELTA_FONT_SIZE : -StyleConsts.DELTA_FONT_SIZE;
            if (isOriginal)
            {
                Translator.Setting.MainWindow.OriginalFontSize = Math.Clamp(
                    Translator.Setting.MainWindow.OriginalFontSize + delta,
                    StyleConsts.MIN_FONT_SIZE, StyleConsts.MAX_MAIN_FONT_SIZE);
            }
            else
            {
                Translator.Setting.MainWindow.TranslatedFontSize = Math.Clamp(
                    Translator.Setting.MainWindow.TranslatedFontSize + delta,
                    StyleConsts.MIN_FONT_SIZE, StyleConsts.MAX_MAIN_FONT_SIZE);
            }
            e.Handled = true;
        }

        public void CollapseTranslatedCaption(bool isCollapsed)
        {
            if (compactView == null)
                return;

            var converter = new GridLengthConverter();
            compactView.TranslatedCaption_Row.Height = (GridLength)converter.ConvertFromString(isCollapsed ? "Auto" : "*")!;
        }

        public void AutoHeight()
        {
            if (Translator.Setting.ViewMode != ConversationViewMode.Compact)
                return;
            if (Application.Current.MainWindow is not MainWindow mw)
                return;

            if (Translator.Setting.MainWindow.CaptionLogEnabled)
                mw.AutoHeightAdjust(
                    minHeight: CARD_HEIGHT * (Translator.Setting.DisplaySentences + 1),
                    maxHeight: CARD_HEIGHT * (Translator.Setting.DisplaySentences + 1));
            else
                mw.AutoHeightAdjust(
                    minHeight: (int)mw.MinHeight,
                    maxHeight: (int)mw.MinHeight);
        }
    }

    internal sealed class FeedAutoScroll
    {
        private readonly ScrollViewer _scrollViewer;
        private readonly UIElement _jumpButton;
        private bool _autoScroll = true;

        public FeedAutoScroll(ScrollViewer scrollViewer, UIElement jumpButton)
        {
            _scrollViewer = scrollViewer;
            _jumpButton = jumpButton;
            _scrollViewer.ScrollChanged += OnScrollChanged;
        }

        public void Attach()
        {
            if (Translator.Caption == null)
                return;
            Translator.Caption.SessionFeed.CollectionChanged += OnFeedChanged;
            Translator.Caption.PropertyChanged += OnCaptionPropertyChanged;
            if (_autoScroll)
                ScrollToLatestAsync();
        }

        public void Detach()
        {
            if (Translator.Caption == null)
                return;
            Translator.Caption.SessionFeed.CollectionChanged -= OnFeedChanged;
            Translator.Caption.PropertyChanged -= OnCaptionPropertyChanged;
        }

        public void JumpToLatest()
        {
            _autoScroll = true;
            _jumpButton.Visibility = Visibility.Collapsed;
            _scrollViewer.ScrollToEnd();
        }

        private void OnFeedChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (_autoScroll)
                ScrollToLatestAsync();
        }

        private void OnCaptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_autoScroll && e.PropertyName == nameof(Caption.LatestSessionTranslation))
                ScrollToLatestAsync();
        }

        private void ScrollToLatestAsync()
        {
            _scrollViewer.Dispatcher.InvokeAsync(() =>
            {
                if (_autoScroll)
                    _scrollViewer.ScrollToEnd();
            }, DispatcherPriority.Background);
        }

        private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.ExtentHeightChange == 0)
            {
                _autoScroll = _scrollViewer.VerticalOffset >= _scrollViewer.ScrollableHeight - 24;
                _jumpButton.Visibility = _autoScroll ? Visibility.Collapsed : Visibility.Visible;
            }
            else if (_autoScroll)
            {
                _scrollViewer.ScrollToEnd();
            }
        }
    }
}
