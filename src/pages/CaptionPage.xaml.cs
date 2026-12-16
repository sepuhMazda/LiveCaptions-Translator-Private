using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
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
        private TwoWayDualColumnView? dualColumnView;

        public CaptionPage()
        {
            InitializeComponent();
            DataContext = Translator.Caption;
            instance = this;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;

            ApplyActiveLayout();
            UpdateStatusVisuals();
            UpdateTwoWayPill();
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
                Translator.Setting.TwoWay.PropertyChanged -= TwoWay_PropertyChanged;
                Translator.Setting.TwoWay.PropertyChanged += TwoWay_PropertyChanged;
            }

            ApplyActiveLayout();
            UpdateStatusVisuals();
            UpdateTwoWayPill();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (Translator.Caption != null)
                Translator.Caption.PropertyChanged -= Caption_PropertyChanged;
            if (Translator.Setting != null)
            {
                Translator.Setting.PropertyChanged -= Setting_PropertyChanged;
                Translator.Setting.TwoWay.PropertyChanged -= TwoWay_PropertyChanged;
            }

            if (Application.Current.MainWindow is MainWindow mw)
                mw.CaptionLogButton.Visibility = Visibility.Collapsed;
        }

        private void Caption_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Caption.CurrentStatus) or nameof(Caption.OperatorAlertMessage))
                Dispatcher.InvokeAsync(UpdateStatusVisuals);
        }

        private void Setting_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Setting.ViewMode))
                Dispatcher.InvokeAsync(ApplyActiveLayout);
        }

        private void TwoWay_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(TwoWaySetting.Enabled) or nameof(TwoWaySetting.LayoutMode)
                or nameof(TwoWaySetting.LanguageA) or nameof(TwoWaySetting.LanguageB))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    UpdateTwoWayPill();
                    ApplyActiveLayout();
                });
            }
        }

        private void UpdateStatusVisuals()
        {
            if (Translator.Caption == null)
                return;

            var status = Translator.Caption.CurrentStatus;
            StatusText.SetResourceReference(TextBlock.TextProperty, $"Loc.Status.{status}");
            string statusBrushKey = status switch
            {
                TranslatorStatus.Listening => "App.StatusListening",
                TranslatorStatus.Speaking => "App.StatusListening",
                TranslatorStatus.Translating => "App.StatusTranslating",
                TranslatorStatus.Standby => "App.StatusStandby",
                TranslatorStatus.Paused => "App.StatusPaused",
                TranslatorStatus.Reconnecting => "App.StatusError",
                _ => "App.StatusStandby"
            };
            StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, statusBrushKey);

            if (PauseToggleButton.Icon is SymbolIcon pauseIcon)
            {
                pauseIcon.Symbol = Translator.LogOnlyFlag ? SymbolRegular.Play16 : SymbolRegular.Pause16;
                pauseIcon.Filled = Translator.LogOnlyFlag;
            }

            AlertBadge.Visibility = string.IsNullOrWhiteSpace(Translator.Caption.OperatorAlertMessage)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void AlertBadge_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            string msg = Translator.Caption?.OperatorAlertMessage ?? string.Empty;
            if (string.IsNullOrWhiteSpace(msg))
                return;

            string title = AppError.Localize("Loc.Error.Title", "LiveCaptions Translator");
            var type = msg.Contains("[ERROR]") ? SnackbarType.Error : SnackbarType.Warning;
            SnackbarHost.Show(title, msg, type, timeout: 6, closeButton: true);
            Translator.Caption!.OperatorAlertMessage = string.Empty;
        }

        private void UpdateTwoWayPill()
        {
            var twoWay = Translator.Setting?.TwoWay;
            bool active = twoWay?.Enabled == true;
            AudioLevelBar.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

            if (active && twoWay != null)
            {
                string a = ConversationEntry.FormatShortLanguageTag(twoWay.LanguageA);
                string b = ConversationEntry.FormatShortLanguageTag(twoWay.LanguageB);
                TwoWayToggleLabel.Text = $"{a} ⇄ {b}";
                TwoWayToggleButton.Appearance = ControlAppearance.Primary;
            }
            else
            {
                TwoWayToggleLabel.SetResourceReference(TextBlock.TextProperty, "Loc.TwoWay.OffLabel");
                TwoWayToggleButton.Appearance = ControlAppearance.Secondary;
            }
        }

        private async void TwoWayToggleButton_Click(object sender, RoutedEventArgs e)
        {
            var twoWay = Translator.Setting?.TwoWay;
            if (twoWay == null)
                return;

            if (twoWay.Enabled)
            {
                twoWay.Enabled = false;
                Translator.SyncTwoWayPipeline();
                UpdateTwoWayPill();
                ApplyActiveLayout();
                return;
            }

            if (Application.Current.MainWindow is MainWindow mw)
            {
                TwoWayToggleButton.IsEnabled = false;
                try
                {
                    await mw.EnableTwoWayWithAutoSetupAsync();
                }
                catch (Exception ex)
                {
                    AppError.NotifyOperator("CaptionPage.TwoWayToggle", ex, showSnackbar: true);
                }
                finally
                {
                    TwoWayToggleButton.IsEnabled = true;
                }
            }

            UpdateTwoWayPill();
            ApplyActiveLayout();
        }

        private void ApplyActiveLayout()
        {
            if (Translator.Setting == null)
                return;

            bool twoWayActive = Translator.Setting.TwoWay.Enabled;
            ModeFeedMenuItem.Visibility = twoWayActive ? Visibility.Collapsed : Visibility.Visible;
            ModeSplitMenuItem.Visibility = twoWayActive ? Visibility.Collapsed : Visibility.Visible;
            ModeCompactMenuItem.Visibility = twoWayActive ? Visibility.Collapsed : Visibility.Visible;

            TwoWayBubblesMenuItem.Visibility = twoWayActive ? Visibility.Visible : Visibility.Collapsed;
            TwoWayCardsMenuItem.Visibility = twoWayActive ? Visibility.Visible : Visibility.Collapsed;
            TwoWayDualColMenuItem.Visibility = twoWayActive ? Visibility.Visible : Visibility.Collapsed;
            TwoWayCompactMenuItem.Visibility = twoWayActive ? Visibility.Visible : Visibility.Collapsed;

            if (twoWayActive)
                ApplyTwoWayLayout(Translator.Setting.TwoWay.LayoutMode);
            else
                ApplyViewMode(Translator.Setting.ViewMode);
        }

        private void ApplyTwoWayLayout(TwoWayLayoutMode layout)
        {
            var (locKey, symbol) = layout switch
            {
                TwoWayLayoutMode.FeedWithBadges => ("Loc.TwoWay.LayoutCards", SymbolRegular.Chat16),
                TwoWayLayoutMode.DualColumn => ("Loc.TwoWay.LayoutDualCol", SymbolRegular.BoardSplit16),
                TwoWayLayoutMode.Compact => ("Loc.Mode.Compact", SymbolRegular.PanelBottom20),
                _ => ("Loc.TwoWay.LayoutBubbles", SymbolRegular.ChatMultiple16),
            };
            ViewModeButton.SetResourceReference(ContentControl.ContentProperty, locKey);
            if (ViewModeButton.Icon is SymbolIcon buttonIcon)
                buttonIcon.Symbol = symbol;

            UpdateModeMenuItemVisual(TwoWayBubblesMenuItem, layout == TwoWayLayoutMode.ChatBubbles);
            UpdateModeMenuItemVisual(TwoWayCardsMenuItem, layout == TwoWayLayoutMode.FeedWithBadges);
            UpdateModeMenuItemVisual(TwoWayDualColMenuItem, layout == TwoWayLayoutMode.DualColumn);
            UpdateModeMenuItemVisual(TwoWayCompactMenuItem, layout == TwoWayLayoutMode.Compact);

            if (layout is TwoWayLayoutMode.ChatBubbles or TwoWayLayoutMode.FeedWithBadges)
            {
                feedView ??= new ConversationFeedView();
                feedView.IsBubbleMode = layout == TwoWayLayoutMode.ChatBubbles;
                ModeHost.Content = feedView;
            }
            else if (layout == TwoWayLayoutMode.DualColumn)
            {
                ModeHost.Content = dualColumnView ??= new TwoWayDualColumnView();
            }
            else
            {
                ModeHost.Content = compactView ??= new CompactBarView();
            }

            if (Application.Current.MainWindow is MainWindow mw)
            {
                mw.CaptionLogButton.Visibility = layout == TwoWayLayoutMode.Compact
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }

            AutoHeight();
        }

        private void ApplyViewMode(ConversationViewMode mode)
        {
            var (locKey, symbol) = mode switch
            {
                ConversationViewMode.Split => ("Loc.Mode.Split", SymbolRegular.BoardSplit16),
                ConversationViewMode.Compact => ("Loc.Mode.Compact", SymbolRegular.PanelBottom20),
                _ => ("Loc.Mode.Feed", SymbolRegular.Chat16),
            };
            ViewModeButton.SetResourceReference(ContentControl.ContentProperty, locKey);
            if (ViewModeButton.Icon is SymbolIcon buttonIcon)
                buttonIcon.Symbol = symbol;

            UpdateModeMenuItemVisual(ModeFeedMenuItem, mode == ConversationViewMode.Feed);
            UpdateModeMenuItemVisual(ModeSplitMenuItem, mode == ConversationViewMode.Split);
            UpdateModeMenuItemVisual(ModeCompactMenuItem, mode == ConversationViewMode.Compact);

            if (mode == ConversationViewMode.Feed)
            {
                feedView ??= new ConversationFeedView();
                feedView.IsBubbleMode = false;
                ModeHost.Content = feedView;
            }
            else
            {
                ModeHost.Content = mode == ConversationViewMode.Split
                    ? (splitView ??= new SplitConversationView())
                    : (compactView ??= new CompactBarView());
            }

            if (Application.Current.MainWindow is MainWindow mw)
            {
                mw.CaptionLogButton.Visibility = mode == ConversationViewMode.Compact
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }

            AutoHeight();
        }

        private static void UpdateModeMenuItemVisual(Wpf.Ui.Controls.MenuItem item, bool isActive)
        {
            item.FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal;
            if (item.Icon is SymbolIcon icon)
                icon.Filled = isActive;
            if (isActive)
                item.SetResourceReference(Control.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
            else
                item.ClearValue(Control.ForegroundProperty);
        }

        private void ModeMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting == null || sender is not FrameworkElement { Tag: string tag } || !int.TryParse(tag, out int index))
                return;

            Translator.Setting.ViewMode = (ConversationViewMode)Math.Clamp(index, 0, 2);
        }

        private void TwoWayLayoutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting == null || sender is not FrameworkElement { Tag: string tag } || !int.TryParse(tag, out int index))
                return;

            Translator.Setting.TwoWay.LayoutMode = (TwoWayLayoutMode)Math.Clamp(index, 0, 3);
        }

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
            bool isCompact = Translator.Setting.TwoWay.Enabled
                ? Translator.Setting.TwoWay.LayoutMode == TwoWayLayoutMode.Compact
                : Translator.Setting.ViewMode == ConversationViewMode.Compact;
            if (!isCompact)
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
