using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.audio;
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
        private PassiveMicMeter? passiveMicMeter;
        private DispatcherTimer? micMeterTimer;
        private double smoothedMicLevel;
        private int micEqPhase;
        private int lastMicVisualState = -1;
        private string lastMicTooltip = string.Empty;
        private LiveCaptionsAudioSource audioSource = LiveCaptionsAudioSource.SystemAudio;

        public CaptionPage()
        {
            InitializeComponent();
            DataContext = Translator.Caption;
            instance = this;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            SizeChanged += (_, _) => UpdateToolbarWrap();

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
            Translator.CaptionLanguageChanged -= OnCaptionLanguageChanged;
            Translator.CaptionLanguageChanged += OnCaptionLanguageChanged;

            ApplyActiveLayout();
            UpdateTouchToolbarSizing();
            UpdateStatusVisuals();
            UpdateTwoWayPill();
            StartMicActivityMeter();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            StopMicActivityMeter();

            if (Translator.Caption != null)
                Translator.Caption.PropertyChanged -= Caption_PropertyChanged;
            if (Translator.Setting != null)
            {
                Translator.Setting.PropertyChanged -= Setting_PropertyChanged;
                Translator.Setting.TwoWay.PropertyChanged -= TwoWay_PropertyChanged;
            }
            Translator.CaptionLanguageChanged -= OnCaptionLanguageChanged;

            if (Application.Current.MainWindow is MainWindow mw)
                mw.CaptionLogButton.Visibility = Visibility.Collapsed;
        }

        private void Caption_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Caption.CurrentStatus) or nameof(Caption.OperatorAlertMessage))
                Dispatcher.InvokeAsync(UpdateStatusVisuals);
        }

        private void OnCaptionLanguageChanged() =>
            Dispatcher.InvokeAsync(UpdateTwoWayPill);

        private void Setting_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Setting.ViewMode))
                Dispatcher.InvokeAsync(ApplyActiveLayout);
            else if (e.PropertyName is nameof(Setting.TargetLanguage) or nameof(Setting.ApiName)
                or nameof(Setting.OneWaySourceLanguage) or nameof(Setting.OneWayReversed))
                Dispatcher.InvokeAsync(UpdateTwoWayPill);
            else if (e.PropertyName == nameof(Setting.DisplayProfile))
                Dispatcher.InvokeAsync(UpdateTouchToolbarSizing);
            else if (e.PropertyName == nameof(Setting.LiveCaptionsAudioSource))
                Dispatcher.InvokeAsync(UpdateAudioSourceButtons);
        }

        private void UpdateToolbarWrap()
        {
            // Below this width the audio and language buttons would be cut off; a very short window keeps its room for captions.
            bool wrap = ActualWidth < 560 && ActualHeight >= 220;
            Grid.SetRow(ToolbarActions, wrap ? 1 : 0);
            Grid.SetColumn(ToolbarActions, wrap ? 0 : 1);
            Grid.SetColumnSpan(ToolbarActions, wrap ? 2 : 1);
            ToolbarActions.Margin = new Thickness(0, wrap ? 6 : 0, 0, 0);
        }

        private void UpdateTouchToolbarSizing()
        {
            bool isTv = Translator.Setting?.DisplayProfile == DisplayProfile.InteractiveTv;
            double pillH = isTv ? 38 : 24;
            double actionH = isTv ? 38 : 28;
            double labelSize = isTv ? 13.5 : 11.5;

            foreach (var button in new[] { PcAudioButton, MicAudioButton })
            {
                button.Height = pillH;
                button.MinWidth = isTv ? 44 : 28;
            }
            LangAButton.Height = pillH;
            LangAButton.FontSize = labelSize;
            DirectionModeButton.Height = pillH;
            DirectionModeButton.MinWidth = isTv ? 36 : 26;
            DirectionModeButton.FontSize = isTv ? 15 : 12.5;
            LangBButton.Height = pillH;
            LangBButton.FontSize = labelSize;
            ViewModeButton.Height = actionH;
            ViewModeButton.FontSize = isTv ? 13.5 : 12;
            ClearSessionButton.Height = actionH;
            ClearSessionButton.FontSize = isTv ? 13.5 : 12;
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

            AlertBadge.Visibility = string.IsNullOrWhiteSpace(Translator.Caption.OperatorAlertMessage)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private async void AlertBadge_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            string msg = Translator.Caption?.OperatorAlertMessage ?? string.Empty;
            if (string.IsNullOrWhiteSpace(msg))
                return;

            string title = AppError.Localize("Loc.Error.Title", "LiveCaptions Translator");
            var type = msg.Contains("[ERROR]") ? SnackbarType.Error : SnackbarType.Warning;
            SnackbarHost.Show(title, msg, type, timeout: 6, closeButton: true);
            if (Translator.LiveCaptionsIssue != LiveCaptionsIssue.None && Translator.IsLiveCaptionsAlert(msg) &&
                Application.Current.MainWindow is MainWindow mainWindow)
            {
                // Keep the alert until captions really work again.
                try { await mainWindow.FixLiveCaptionsAsync(); }
                catch (Exception ex) { AppError.NotifyOperator("CaptionPage.FixLiveCaptions", ex); }
                return;
            }
            Translator.Caption!.OperatorAlertMessage = string.Empty;
        }

        private void UpdateTwoWayPill()
        {
            var setting = Translator.Setting;
            var twoWay = setting?.TwoWay;
            if (setting == null || twoWay == null)
                return;

            UpdateAudioSourceButtons();
            var mode = Translator.GetDirectionMode(setting);
            string tagA = string.IsNullOrWhiteSpace(twoWay.LanguageA)
                ? Translator.GetEffectiveOneWaySourceLanguage()
                : twoWay.LanguageA;
            string tagB = string.IsNullOrWhiteSpace(twoWay.LanguageB)
                ? setting.TargetLanguage
                : twoWay.LanguageB;

            string shortA = string.IsNullOrWhiteSpace(tagA) ? "AUTO" : ConversationEntry.FormatShortLanguageTag(tagA);
            string shortB = string.IsNullOrWhiteSpace(tagB) ? "EN" : ConversationEntry.FormatShortLanguageTag(tagB);

            LangAButton.Content = shortA;
            LangBButton.Content = shortB;

            if (mode == TranslationDirectionMode.TwoWay)
            {
                DirectionModeButton.Content = "⇄";
                DirectionModeButton.Appearance = ControlAppearance.Primary;
                DirectionModeButton.ClearValue(Control.ForegroundProperty);
                DirectionModeButton.ToolTip = AppError.Localize(
                    "Loc.Mode.ClickToOneWayTip",
                    "2-Way Mode — Click to return to 1-Way (→)");
                LangAButton.ToolTip = $"{AppError.Localize("Loc.Mode.SpeakerALangTip", "Speaker A")}: {tagA}";
                LangBButton.ToolTip = $"{AppError.Localize("Loc.Mode.SpeakerBLangTip", "Speaker B")}: {tagB}";
            }
            else
            {
                bool reversed = mode == TranslationDirectionMode.OneWayReversed;
                bool fallback = Translator.IsOneWaySttFallbackActive;
                DirectionModeButton.Content = reversed ? "←" : "→";
                DirectionModeButton.Appearance = fallback ? ControlAppearance.Caution : ControlAppearance.Transparent;
                if (!fallback)
                    DirectionModeButton.ClearValue(Control.ForegroundProperty);

                string tipKey = reversed ? "Loc.Mode.ClickToTwoWayTip" : "Loc.Mode.ClickToReverseTip";
                string tipDefault = reversed
                    ? "1-Way Reversed (←) — Click for 2-Way Mode (⇄)"
                    : "1-Way Mode (→) — Click to reverse direction (←)";
                string baseTip = AppError.Localize(tipKey, tipDefault);
                if (fallback)
                {
                    string fbTitle = AppError.Localize("Loc.Mode.SpeechPackFallbackTitle", "Windows Speech Pack Not Installed");
                    DirectionModeButton.ToolTip = $"{baseTip}\n⚠ {fbTitle} (Whisper)";
                }
                else
                {
                    DirectionModeButton.ToolTip = baseTip;
                }

                string spokenLabel = AppError.Localize("Loc.Mode.SpokenLangTip", "Spoken Language");
                string targetLabel = AppError.Localize("Loc.Mode.TargetLangTip", "Target Language");
                LangAButton.ToolTip = reversed ? $"{targetLabel}: {tagA}" : $"{spokenLabel}: {tagA}";
                LangBButton.ToolTip = reversed ? $"{spokenLabel}: {tagB}" : $"{targetLabel}: {tagB}";
            }
        }


        private void LangAMenu_Opened(object sender, RoutedEventArgs e) =>
            PopulateSlotLanguageMenu(LangAMenu, isLeftA: true);

        private void LangBMenu_Opened(object sender, RoutedEventArgs e) =>
            PopulateSlotLanguageMenu(LangBMenu, isLeftA: false);

        private void PopulateSlotLanguageMenu(ContextMenu menu, bool isLeftA)
        {
            var setting = Translator.Setting;
            if (setting == null)
                return;

            var twoWay = setting.TwoWay;
            var mode = Translator.GetDirectionMode(setting);
            bool isSpokenSideInOneWay = (mode == TranslationDirectionMode.OneWayForward && isLeftA)
                                        || (mode == TranslationDirectionMode.OneWayReversed && !isLeftA);

            var installedTags = LiveCaptionsHandler.GetInstalledCaptionLanguages()
                .Select(o => o.Tag)
                .ToList();
            var supported = TranslateAPIConfig.GetSupportedLanguages(
                setting.Configs.ContainsKey(setting.ApiName) ? setting[setting.ApiName] : null);

            string current = isLeftA ? twoWay.LanguageA : twoWay.LanguageB;

            var allCandidates = new List<string>(supported.Keys);
            foreach (string osTag in installedTags)
            {
                if (!allCandidates.Contains(osTag, StringComparer.OrdinalIgnoreCase))
                    allCandidates.Add(osTag);
            }

            var priority = new List<string>();
            var others = new List<string>();
            foreach (string key in LocalizationManager.PriorityLanguages)
            {
                if (allCandidates.Contains(key, StringComparer.OrdinalIgnoreCase))
                    priority.Add(key);
            }
            foreach (string key in allCandidates)
            {
                if (!priority.Contains(key, StringComparer.OrdinalIgnoreCase))
                    others.Add(key);
            }
            if (!string.IsNullOrWhiteSpace(current) &&
                !priority.Contains(current, StringComparer.OrdinalIgnoreCase) &&
                !others.Contains(current, StringComparer.OrdinalIgnoreCase))
            {
                priority.Insert(0, current);
            }

            menu.Items.Clear();
            foreach (string tag in priority)
                menu.Items.Add(CreateSlotLanguageMenuItem(tag, isLeftA, string.Equals(tag, current, StringComparison.OrdinalIgnoreCase), isSpokenSideInOneWay, installedTags));

            if (priority.Count > 0 && others.Count > 0)
                menu.Items.Add(new Separator());

            foreach (string tag in others)
                menu.Items.Add(CreateSlotLanguageMenuItem(tag, isLeftA, string.Equals(tag, current, StringComparison.OrdinalIgnoreCase), isSpokenSideInOneWay, installedTags));
        }

        private Wpf.Ui.Controls.MenuItem CreateSlotLanguageMenuItem(
            string tag,
            bool isLeftA,
            bool isActive,
            bool isSpokenSideInOneWay,
            IReadOnlyList<string> installedTags)
        {
            string header = LocalizationManager.FormatLanguageLabel(tag);
            if (isSpokenSideInOneWay && Translator.NeedsSttFallbackForSpokenLanguage(tag, installedTags))
                header += " (Whisper)";

            var item = new Wpf.Ui.Controls.MenuItem
            {
                Header = header,
                Tag = (isLeftA, tag),
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                Icon = isActive ? new SymbolIcon(SymbolRegular.Checkmark16) : null
            };
            if (isActive)
                item.SetResourceReference(Control.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
            item.Click += SlotLanguageMenuItem_Click;
            return item;
        }

        private async void SlotLanguageMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting == null || sender is not FrameworkElement { Tag: ValueTuple<bool, string> choice })
                return;

            var (isLeftA, tag) = choice;
            if (string.IsNullOrWhiteSpace(tag))
                return;

            string existing = isLeftA ? Translator.Setting.TwoWay.LanguageA : Translator.Setting.TwoWay.LanguageB;
            if (string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase))
                return;

            LanguageModePill.IsEnabled = false;
            try
            {
                if (Translator.NeedsSttEngineForSlot(isLeftA, tag) &&
                    Application.Current.MainWindow is MainWindow mw)
                {
                    if (!await mw.EnsureSttEngineReadyAsync())
                        return;
                }

                var (usedFallback, spoken) = Translator.SetLanguageSlot(isLeftA, tag);
                if (usedFallback)
                    MainWindow.NotifySpeechPackFallback(spoken);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("CaptionPage.SlotLanguage", ex, showSnackbar: true);
            }
            finally
            {
                LanguageModePill.IsEnabled = true;
                UpdateTwoWayPill();
                ApplyActiveLayout();
            }
        }

        private void UpdateAudioSourceButtons()
        {
            // 2-Way and Whisper record through their own devices, so only the microphone meter applies there.
            bool usesLiveCaptions = !Translator.IsAudioPipelineActive;
            audioSource = usesLiveCaptions ? Translator.EffectiveAudioSource : LiveCaptionsAudioSource.Microphone;
            bool pcAudioOn = audioSource.HasFlag(LiveCaptionsAudioSource.SystemAudio);

            PcAudioButton.Visibility = usesLiveCaptions ? Visibility.Visible : Visibility.Collapsed;
            PcAudioButton.SetResourceReference(ToolTipProperty,
                pcAudioOn ? "Loc.LiveCaptions.PcAudioOnTip" : "Loc.LiveCaptions.PcAudioOffTip");
            PcAudioIcon.Symbol = pcAudioOn ? SymbolRegular.Speaker216 : SymbolRegular.SpeakerOff16;
            PcAudioIcon.Opacity = pcAudioOn ? 1.0 : 0.72;
            SettingPage.ApplySegmentButtonStyle(PcAudioButton, pcAudioOn);
            SettingPage.ApplySegmentButtonStyle(MicAudioButton, audioSource.HasFlag(LiveCaptionsAudioSource.Microphone));
        }

        private async void PcAudioButton_Click(object sender, RoutedEventArgs e) =>
            await ToggleAudioSourceAsync(LiveCaptionsAudioSource.SystemAudio);

        private async void MicAudioButton_Click(object sender, RoutedEventArgs e)
        {
            if (!Translator.IsAudioPipelineActive)
                await ToggleAudioSourceAsync(LiveCaptionsAudioSource.Microphone);

            // Touch screens never show tooltips, so say out loud why the microphone cannot be heard.
            UpdateMicActivityVisual();
            if (lastMicVisualState is 0 or 1)
                SnackbarHost.Show(AppError.Localize("Loc.LiveCaptions.AudioMicrophone", "Microphone"), lastMicTooltip,
                    SnackbarType.Warning, timeout: 6, closeButton: true);
        }

        private async Task ToggleAudioSourceAsync(LiveCaptionsAudioSource source)
        {
            var next = audioSource ^ source;
            if (next == 0)
            {
                SnackbarHost.Show(AppError.Localize("Loc.LiveCaptions.AudioSource", "Audio Source"),
                    AppError.Localize("Loc.LiveCaptions.AudioKeepOne",
                        "Keep at least one audio source on. To stop for a while, use Pause."),
                    SnackbarType.Info, timeout: 4, closeButton: true);
                return;
            }

            PcAudioButton.IsEnabled = MicAudioButton.IsEnabled = false;
            try
            {
                await Translator.SetAudioSourceAsync(next);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("CaptionPage.AudioSource", ex, showSnackbar: true);
            }
            finally
            {
                PcAudioButton.IsEnabled = MicAudioButton.IsEnabled = true;
                UpdateAudioSourceButtons();
            }
        }

        private void StartMicActivityMeter()
        {
            passiveMicMeter ??= new PassiveMicMeter();
            if (micMeterTimer == null)
            {
                micMeterTimer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromMilliseconds(80)
                };
                micMeterTimer.Tick += (_, _) => UpdateMicActivityVisual();
            }

            if (!micMeterTimer.IsEnabled)
                micMeterTimer.Start();
            UpdateMicActivityVisual();
        }

        private void StopMicActivityMeter()
        {
            micMeterTimer?.Stop();
            passiveMicMeter?.Dispose();
            passiveMicMeter = null;
            smoothedMicLevel = 0.0;
        }

        private void UpdateMicActivityVisual()
        {
            if (Application.Current?.MainWindow?.WindowState == WindowState.Minimized)
                return;

            var twoWay = Translator.Setting?.TwoWay;
            string? preferredMicId = Translator.IsAudioPipelineActive ? twoWay?.MicDeviceId : null;
            var snapshot = passiveMicMeter?.Sample(preferredMicId) ?? new MicActivitySnapshot(false, false, 0.0, string.Empty);

            bool micOn = audioSource.HasFlag(LiveCaptionsAudioSource.Microphone);
            double rawLevel = 0.0;
            if (micOn && !Translator.LogOnlyFlag && snapshot.HasDevice && !snapshot.IsMuted && !snapshot.IsBlocked)
            {
                double twoWayLevel = Translator.IsAudioPipelineActive ? (Translator.Caption?.AudioInputLevel ?? 0.0) : 0.0;
                rawLevel = Math.Max(twoWayLevel, snapshot.PeakLevel);
            }

            smoothedMicLevel = rawLevel >= smoothedMicLevel
                ? rawLevel
                : (smoothedMicLevel * 0.62) + (rawLevel * 0.38);
            if (smoothedMicLevel < 0.01)
                smoothedMicLevel = 0.0;

            Span<double> heights = stackalloc double[4];
            PassiveMicMeter.ComputeEqualizerBars(smoothedMicLevel, ++micEqPhase, heights);
            EqBar1.Height = heights[0];
            EqBar2.Height = heights[1];
            EqBar3.Height = heights[2];
            EqBar4.Height = heights[3];

            // Visual states: 0=NoDevice or blocked, 1=Muted, 2=Idle, 3=Active, 4=Turned off.
            int state = !micOn ? 4
                : !snapshot.HasDevice || snapshot.IsBlocked ? 0
                : snapshot.IsMuted ? 1
                : smoothedMicLevel >= 0.05 ? 3 : 2;

            if (state != lastMicVisualState)
            {
                lastMicVisualState = state;
                string brushKey = state switch
                {
                    0 or 1 => "App.StatusError",
                    3 => "App.StatusListening",
                    _ => "App.StatusStandby"
                };

                MicActivityIcon.Symbol = state switch
                {
                    0 or 1 => SymbolRegular.MicProhibited16,
                    4 => SymbolRegular.MicOff16,
                    _ => SymbolRegular.Mic16
                };
                MicActivityIcon.Filled = state == 3;
                MicActivityIcon.Opacity = state is 0 or 1 or 3 ? 1.0 : 0.72;
                MicActivityIcon.SetResourceReference(IconElement.ForegroundProperty, brushKey);

                double barOpacity = state == 3 ? 0.95 : 0.40;
                foreach (var bar in new[] { EqBar1, EqBar2, EqBar3, EqBar4 })
                {
                    bar.SetResourceReference(Border.BackgroundProperty, brushKey);
                    bar.Opacity = barOpacity;
                }
            }

            string tooltip;
            if (!micOn)
            {
                tooltip = AppError.Localize("Loc.LiveCaptions.MicOffTip", "Microphone is off. Click to turn it on.");
            }
            else if (snapshot.IsBlocked)
            {
                tooltip = AppError.Localize("Loc.Mic.Blocked", "Windows is blocking microphone access.");
            }
            else if (!snapshot.HasDevice)
            {
                tooltip = AppError.Localize("Loc.Mic.NoDevice", "No microphone detected");
            }
            else if (snapshot.IsMuted)
            {
                string mutedLabel = AppError.Localize("Loc.Mic.Muted", "Muted");
                tooltip = $"{snapshot.DeviceName} ({mutedLabel})";
            }
            else if (state == 3)
            {
                string activeLabel = AppError.Localize("Loc.Mic.Active", "Sound detected");
                tooltip = $"{snapshot.DeviceName} — {activeLabel} ({Math.Round(smoothedMicLevel * 100)}%)";
            }
            else
            {
                string idleLabel = AppError.Localize("Loc.Mic.IdleTip", "Microphone ready (no sound detected)");
                tooltip = string.IsNullOrWhiteSpace(snapshot.DeviceName)
                    ? idleLabel
                    : $"{snapshot.DeviceName} — {idleLabel}";
            }

            if (state is 2 or 3 && !Translator.IsAudioPipelineActive)
                tooltip += "\n" + AppError.Localize("Loc.LiveCaptions.MicOnTip", "Click to turn the microphone off.");

            if (!string.Equals(tooltip, lastMicTooltip, StringComparison.Ordinal))
            {
                lastMicTooltip = tooltip;
                MicAudioButton.ToolTip = tooltip;
            }
        }

        private async void DirectionModeButton_Click(object sender, RoutedEventArgs e)
        {
            if (Translator.Setting == null)
                return;

            var nextMode = Translator.NextDirectionMode(Translator.GetDirectionMode());
            LanguageModePill.IsEnabled = false;
            try
            {
                if (Translator.NeedsSttEngineForMode(nextMode) &&
                    Application.Current.MainWindow is MainWindow mw)
                {
                    if (!await mw.EnsureSttEngineReadyAsync())
                        return;
                }

                var (usedFallback, spoken) = Translator.ApplyTranslationMode(nextMode);
                if (usedFallback)
                    MainWindow.NotifySpeechPackFallback(spoken);
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("CaptionPage.DirectionMode", ex, showSnackbar: true);
            }
            finally
            {
                LanguageModePill.IsEnabled = true;
                UpdateTwoWayPill();
                ApplyActiveLayout();
            }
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

        private void ClearSessionButton_Click(object sender, RoutedEventArgs e) =>
            Translator.ClearSession();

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
                SnackbarHost.Show(AppError.Localize("Loc.Common.CopyFailed", "Copy Failed."), string.Empty, SnackbarType.Error, 100);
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
