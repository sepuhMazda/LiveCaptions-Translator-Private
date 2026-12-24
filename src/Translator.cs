using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.audio;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator
{
    public static class Translator
    {
        private static AutomationElement? window = null;
        private static Caption? caption = null;
        private static Setting? setting = null;

        private static readonly ConcurrentQueue<string> pendingTextQueue = new();
        private static readonly TranslationTaskQueue translationTaskQueue = new();
        private static readonly LiveCaptionsRestartGuard liveCaptionsRestartGuard = new();
        private static readonly object liveCaptionsLifecycleLock = new();
        private static readonly object twoWayPipelineLock = new();
        private static int liveCaptionsTransitioning = 0;
        private static int audioReconnectRunning = 0;
        private static long twoWaySessionVersion = 0;
        private static TwoWayAudioPipeline? twoWayPipeline = null;
        private static CancellationTokenSource? twoWayCts = null;
        private static volatile bool oneWaySttFallbackActive = false;
        private static volatile LiveCaptionsIssue liveCaptionsIssue = LiveCaptionsIssue.None;
        private static volatile LiveCaptionsAudioSource launchedAudioSource = LiveCaptionsAudioSource.WindowsDefault;
        private static long lastMicrophoneCheckTick = 0;

        public static AutomationElement? Window
        {
            get => window;
            set => window = value;
        }
        public static Caption? Caption => caption;
        public static Setting? Setting => setting;
        public static TwoWayAudioPipeline? TwoWayPipeline => twoWayPipeline;
        public static bool IsTwoWayActive => setting?.TwoWay?.Enabled == true;
        public static bool IsOneWaySttFallbackActive => setting != null && !setting.TwoWay.Enabled && oneWaySttFallbackActive;
        public static bool IsAudioPipelineActive => IsTwoWayActive || IsOneWaySttFallbackActive;
        public static bool HasMissingLiveCaptionsSpeechPacks =>
            !IsAudioPipelineActive && LiveCaptionsHandler.GetInstalledCaptionLanguages().Count == 0;

        /// <summary>Why LiveCaptions is not captioning right now, if it is not.</summary>
        public static LiveCaptionsIssue LiveCaptionsIssue => liveCaptionsIssue;
        public static bool NeedsLiveCaptionsConsent =>
            !IsAudioPipelineActive && setting?.LiveCaptionsConsentBy != ConsentOwner && !LiveCaptionsHandler.HasUserConsent();
        public static LiveCaptionsAudioSource EffectiveAudioSource => LiveCaptionsHandler.ResolveAudioSource(
            setting?.LiveCaptionsAudioSource ?? LiveCaptionsAudioSource.WindowsDefault,
            LiveCaptionsHandler.GetCurrentAudioSource());
        private static string ConsentOwner => $@"{Environment.MachineName}\{Environment.UserName}";

        public static bool LogOnlyFlag { get; set; } = false;
        public static bool FirstUseFlag { get; set; } = false;

        public static event Action? TranslationLogged;
        public static event Action? CaptionLanguageChanged;

        static Translator()
        {
            if (!File.Exists(models.Setting.DefaultFilePath))
                FirstUseFlag = true;

            caption = Caption.GetInstance();
            setting = Setting.Load();
        }

        public static bool IsLiveCaptionsTransitioning => Volatile.Read(ref liveCaptionsTransitioning) > 0;

        public static void InitializeLiveCaptions()
        {
            Interlocked.Increment(ref liveCaptionsTransitioning);
            try
            {
                lock (liveCaptionsLifecycleLock)
                {
                    if (IsAudioPipelineActive)
                        return;

                    Window = null;
                    PrepareLiveCaptionsLaunch();
                    var win = LiveCaptionsHandler.LaunchLiveCaptions();
                    LiveCaptionsHandler.HideLiveCaptions(win);
                    var issue = LiveCaptionsHandler.WaitUntilReady(win);
                    LiveCaptionsHandler.HideLiveCaptions(win);

                    // If user switched to 2-Way or 1-Way Whisper fallback while LiveCaptions was launching, close it immediately.
                    if (IsAudioPipelineActive)
                    {
                        LiveCaptionsHandler.KillLiveCaptions(win);
                        LiveCaptionsHandler.KillAllLiveCaptions();
                        return;
                    }

                    if (issue != LiveCaptionsIssue.None)
                    {
                        LiveCaptionsHandler.KillAllLiveCaptions();
                        throw new LiveCaptionsNotReadyException(issue);
                    }

                    Window = win;
                    liveCaptionsIssue = LiveCaptionsIssue.None;
                }
            }
            finally
            {
                Interlocked.Decrement(ref liveCaptionsTransitioning);
            }
        }

        private static void PrepareLiveCaptionsLaunch()
        {
            if (setting == null)
                return;

            // Without consent or a language, LiveCaptions opens a setup page nobody can see. Never launch it like that.
            if (NeedsLiveCaptionsConsent)
                throw new LiveCaptionsNotReadyException(LiveCaptionsIssue.Consent);
            string language = MatchInstalledCaptionLanguage(GetEffectiveOneWaySourceLanguage())
                              ?? throw new LiveCaptionsNotReadyException(LiveCaptionsIssue.SpeechPack);

            setting.LiveCaptionsConsentBy = ConsentOwner;
            var chosen = EffectiveAudioSource;
            launchedAudioSource = ResolveLaunchAudioSource(chosen, AudioDeviceManager.IsMicrophoneUsable());
            if (launchedAudioSource != chosen)
                setting.LiveCaptionsAudioSource = chosen; // Windows is about to forget it, so the app has to remember it.
            LiveCaptionsHandler.ApplyLaunchSettings(language, launchedAudioSource);
        }

        /// <summary>With both sources on but no usable microphone, LiveCaptions hears nothing, not even PC audio.</summary>
        internal static LiveCaptionsAudioSource ResolveLaunchAudioSource(LiveCaptionsAudioSource chosen, bool microphoneUsable) =>
            chosen == LiveCaptionsAudioSource.Both && !microphoneUsable ? LiveCaptionsAudioSource.SystemAudio : chosen;

        private static bool HasMicrophoneAvailabilityChanged()
        {
            if (Environment.TickCount64 - lastMicrophoneCheckTick < 2500)
                return false;
            lastMicrophoneCheckTick = Environment.TickCount64;
            return EffectiveAudioSource == LiveCaptionsAudioSource.Both &&
                   ResolveLaunchAudioSource(LiveCaptionsAudioSource.Both, AudioDeviceManager.IsMicrophoneUsable()) != launchedAudioSource;
        }

        public static Task GrantLiveCaptionsConsentAsync()
        {
            if (setting != null)
                setting.LiveCaptionsConsentBy = ConsentOwner;
            return RestartLiveCaptionsAsync();
        }

        public static Task SetAudioSourceAsync(LiveCaptionsAudioSource source)
        {
            if (setting != null)
                setting.LiveCaptionsAudioSource = source;
            return RestartLiveCaptionsAsync();
        }

        public static async Task RestartLiveCaptionsAsync()
        {
            // Held across the hand-over so TranslateLoop does not mistake this for a crash.
            Interlocked.Increment(ref liveCaptionsTransitioning);
            try
            {
                Window = null;
                liveCaptionsRestartGuard.Reset();
                await BeginInitializeLiveCaptionsAsync("LiveCaptions.Restart");
            }
            finally
            {
                Interlocked.Decrement(ref liveCaptionsTransitioning);
            }
        }

        private static void ReportLiveCaptionsReady()
        {
            if (IsAudioPipelineActive || Caption == null || Window == null)
                return;
            if (IsLiveCaptionsAlert(Caption.OperatorAlertMessage))
                Caption.OperatorAlertMessage = string.Empty;
            Caption.CurrentStatus = LogOnlyFlag ? TranslatorStatus.Paused : TranslatorStatus.Listening;
        }

        private static void ReportLiveCaptionsFailure(string context, Exception ex)
        {
            if (IsAudioPipelineActive)
                return;

            var issue = (ex as LiveCaptionsNotReadyException)?.Issue ?? LiveCaptionsIssue.Launch;
            liveCaptionsIssue = issue;
            if (ex is LiveCaptionsNotReadyException)
                AppError.LogWarn(context, $"LiveCaptions is not ready: {issue}");
            else
                AppError.Log(context, ex);

            // Only the user can solve these two, so wait for them; everything else keeps retrying in TranslateLoop.
            if (issue is LiveCaptionsIssue.Consent or LiveCaptionsIssue.SpeechPack)
                liveCaptionsRestartGuard.Trip();
            if (Caption != null)
                Caption.CurrentStatus = ResolveActiveIdleStatus();
            ShowLiveCaptionsAlert(ex is LiveCaptionsNotReadyException ? ex.Message : AppError.FormatUserMessage(ex));
        }

        // The prefix keeps the alert recognizable to IsLiveCaptionsAlert in every UI language.
        private static void ShowLiveCaptionsAlert(string message)
        {
            if (Caption != null)
                Caption.OperatorAlertMessage = $"[WARNING] LiveCaptions: {message}";
        }

        public static Task BeginInitializeLiveCaptionsAsync(string errorContext = "Startup.LiveCaptions")
        {
            if (IsAudioPipelineActive || Window != null)
                return Task.CompletedTask;

            if (Caption != null)
                Caption.CurrentStatus = TranslatorStatus.Reconnecting;

            // Hold transition guard before scheduling background launch so TranslateLoop never logs a false crash warning.
            Interlocked.Increment(ref liveCaptionsTransitioning);
            return Task.Run(() =>
            {
                try
                {
                    if (!IsAudioPipelineActive && Window == null)
                    {
                        InitializeLiveCaptions();
                        ReportLiveCaptionsReady();
                    }
                }
                catch (Exception ex)
                {
                    ReportLiveCaptionsFailure(errorContext, ex);
                }
                finally
                {
                    Interlocked.Decrement(ref liveCaptionsTransitioning);
                }
            });
        }

        public static void ResetLiveCaptionsRestartGuard() => liveCaptionsRestartGuard.Reset();

        public static void StopLiveCaptions()
        {
            Interlocked.Increment(ref liveCaptionsTransitioning);
            try
            {
                lock (liveCaptionsLifecycleLock)
                {
                    var win = Interlocked.Exchange(ref window, null);
                    if (win != null)
                        LiveCaptionsHandler.KillLiveCaptions(win);
                    LiveCaptionsHandler.KillAllLiveCaptions();
                }
            }
            finally
            {
                Interlocked.Decrement(ref liveCaptionsTransitioning);
            }
        }

        internal static void SyncTwoWayLanguagesFromOneWay(Setting setting, string? currentSourceLanguage)
        {
            var twoWay = setting.TwoWay;
            string source = (currentSourceLanguage ?? string.Empty).Trim();
            string target = (setting.TargetLanguage ?? string.Empty).Trim();

            if (!string.IsNullOrEmpty(source) && !string.IsNullOrEmpty(target))
            {
                if (!string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
                {
                    twoWay.LanguageA = source;
                    twoWay.LanguageB = target;
                    return;
                }

                // Prevent identical A <-> A pairs when 1-Way source equals target.
                twoWay.LanguageA = source;
                if (string.IsNullOrWhiteSpace(twoWay.LanguageB) ||
                    string.Equals(twoWay.LanguageB, source, StringComparison.OrdinalIgnoreCase))
                {
                    twoWay.LanguageB = source.StartsWith("id", StringComparison.OrdinalIgnoreCase)
                        ? "en-US"
                        : TwoWaySetting.DefaultLanguageB;
                }
                // Translate into the language the pill shows, not back into the spoken one.
                setting.TargetLanguage = twoWay.LanguageB;
                return;
            }

            if (!string.IsNullOrEmpty(target) &&
                !string.Equals(target, twoWay.LanguageA, StringComparison.OrdinalIgnoreCase))
            {
                twoWay.LanguageB = target;
            }
        }

        private static string? FindInstalledLanguageMatch(string candidate, IReadOnlyList<string> installed)
        {
            if (string.IsNullOrWhiteSpace(candidate) || installed.Count == 0)
                return null;

            foreach (string tag in installed)
            {
                if (string.Equals(tag, candidate, StringComparison.OrdinalIgnoreCase))
                    return tag;
            }

            string? candidatePrimary = LanguagePairRouter.ExtractPrimarySubtag(candidate);
            if (string.IsNullOrEmpty(candidatePrimary))
                return null;

            foreach (string tag in installed)
            {
                if (string.Equals(LanguagePairRouter.ExtractPrimarySubtag(tag), candidatePrimary, StringComparison.OrdinalIgnoreCase))
                    return tag;
            }

            return null;
        }

        public static TranslationDirectionMode GetDirectionMode(Setting? targetSetting = null)
        {
            var s = targetSetting ?? setting;
            if (s == null)
                return TranslationDirectionMode.OneWayForward;
            if (s.TwoWay.Enabled)
                return TranslationDirectionMode.TwoWay;
            return s.OneWayReversed
                ? TranslationDirectionMode.OneWayReversed
                : TranslationDirectionMode.OneWayForward;
        }

        public static TranslationDirectionMode NextDirectionMode(TranslationDirectionMode current) => current switch
        {
            TranslationDirectionMode.OneWayForward => TranslationDirectionMode.OneWayReversed,
            TranslationDirectionMode.OneWayReversed => TranslationDirectionMode.TwoWay,
            _ => TranslationDirectionMode.OneWayForward
        };

        public static string GetEffectiveOneWaySourceLanguage()
        {
            if (setting != null && !string.IsNullOrWhiteSpace(setting.OneWaySourceLanguage))
                return setting.OneWaySourceLanguage;
            return LiveCaptionsHandler.GetCurrentCaptionLanguage();
        }

        public static string? MatchInstalledCaptionLanguage(string? languageTag)
        {
            if (string.IsNullOrWhiteSpace(languageTag))
                return null;
            var installed = LiveCaptionsHandler.GetInstalledCaptionLanguages().Select(o => o.Tag).ToList();
            return FindInstalledLanguageMatch(languageTag.Trim(), installed);
        }

        internal static (string LanguageA, string LanguageB) ResolveSlotUpdate(
            TwoWaySetting twoWay, bool isLeftA, string newTag)
        {
            string trimmed = (newTag ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
                return (twoWay.LanguageA, twoWay.LanguageB);

            if (isLeftA)
            {
                return string.Equals(trimmed, twoWay.LanguageB, StringComparison.OrdinalIgnoreCase)
                    ? (trimmed, twoWay.LanguageA)
                    : (trimmed, twoWay.LanguageB);
            }

            return string.Equals(trimmed, twoWay.LanguageA, StringComparison.OrdinalIgnoreCase)
                ? (twoWay.LanguageB, trimmed)
                : (twoWay.LanguageA, trimmed);
        }

        internal static bool NeedsSttFallbackForSpokenLanguage(
            string? spokenLanguage, IReadOnlyList<string> installedSourceTags) =>
            FindInstalledLanguageMatch((spokenLanguage ?? string.Empty).Trim(), installedSourceTags) == null;

        public static bool NeedsSttEngineForMode(TranslationDirectionMode mode)
        {
            if (setting == null)
                return false;
            if (mode == TranslationDirectionMode.TwoWay)
                return true;

            string spoken = mode == TranslationDirectionMode.OneWayReversed
                ? setting.TwoWay.LanguageB
                : setting.TwoWay.LanguageA;
            return MatchInstalledCaptionLanguage(spoken) == null;
        }

        public static bool NeedsSttEngineForSlot(bool isLeftA, string languageTag)
        {
            if (setting == null)
                return false;
            if (setting.TwoWay.Enabled)
                return false;

            var (nextA, nextB) = ResolveSlotUpdate(setting.TwoWay, isLeftA, languageTag);
            string nextSpoken = setting.OneWayReversed ? nextB : nextA;
            return MatchInstalledCaptionLanguage(nextSpoken) == null;
        }

        public static void InitializeLanguageSyncOnStartup()
        {
            if (setting == null)
                return;

            // Ensure speech packs previously provisioned by an Admin are registered into this non-admin user profile.
            LiveCaptionsSpeechPackManager.RegisterProvisionedForCurrentUser();

            var twoWay = setting.TwoWay;
            var installedTags = LiveCaptionsHandler.GetInstalledCaptionLanguages().Select(o => o.Tag).ToList();
            string osSource = LiveCaptionsHandler.GetCurrentCaptionLanguage();
            string defaultInstalled = FindInstalledLanguageMatch(osSource, installedTags)
                                      ?? installedTags.FirstOrDefault()
                                      ?? string.Empty;

            if (twoWay.Enabled)
            {
                oneWaySttFallbackActive = false;
                if (IsTwoWayEngineReady(twoWay))
                    return;

                // Saved 2-Way engine is missing (e.g. portable move or deleted whisper folder): degrade cleanly to 1-Way OS.
                AppError.LogWarn("Startup.TwoWayDegrade",
                    $"Saved 2-Way engine ({twoWay.EngineProvider}) is not ready on startup; reverting cleanly to 1-Way LiveCaptions.");
                twoWay.Enabled = false;
                setting.OneWayReversed = false;
                setting.OneWaySourceLanguage = !string.IsNullOrEmpty(defaultInstalled) ? defaultInstalled : osSource;
                SyncTwoWayLanguagesFromOneWay(setting, setting.OneWaySourceLanguage);
                return;
            }
            if (string.IsNullOrWhiteSpace(setting.OneWaySourceLanguage))
            {
                string initialSource = !string.IsNullOrEmpty(defaultInstalled)
                    ? defaultInstalled
                    : (!string.IsNullOrWhiteSpace(osSource) ? osSource : "en-US");
                setting.OneWaySourceLanguage = initialSource;
                setting.OneWayReversed = false;
                SyncTwoWayLanguagesFromOneWay(setting, initialSource);
                oneWaySttFallbackActive = false;
                return;
            }

            // Repairs setting.json files saved before source == target was resolved on first start.
            if (!setting.OneWayReversed &&
                string.Equals(setting.OneWaySourceLanguage, setting.TargetLanguage, StringComparison.OrdinalIgnoreCase))
                SyncTwoWayLanguagesFromOneWay(setting, setting.OneWaySourceLanguage);

            if (FindInstalledLanguageMatch(setting.OneWaySourceLanguage, installedTags) != null)
            {
                oneWaySttFallbackActive = false;
                return;
            }

            // Saved 1-Way source has no Windows Speech Pack: use STT fallback only if ready, else stay on 1-Way
            // (and if OS has 0 speech packs, MainWindow will prompt the Speech Pack Installer instead of launching stuck LiveCaptions).
            if (IsTwoWayEngineReady(twoWay))
            {
                oneWaySttFallbackActive = true;
            }
            else
            {
                oneWaySttFallbackActive = false;
                if (!string.IsNullOrEmpty(defaultInstalled))
                {
                    setting.OneWayReversed = false;
                    setting.OneWaySourceLanguage = defaultInstalled;
                    SyncTwoWayLanguagesFromOneWay(setting, defaultInstalled);
                }
            }
        }

        public static void ApplyInstalledSpeechPacks(IReadOnlyList<string> newlyInstalledTags)
        {
            var installedTags = LiveCaptionsHandler.GetInstalledCaptionLanguages().Select(o => o.Tag).ToList();
            if (installedTags.Count == 0 || setting == null)
            {
                CaptionLanguageChanged?.Invoke();
                return;
            }

            string preferredNew = newlyInstalledTags
                .Select(t => FindInstalledLanguageMatch(t, installedTags))
                .FirstOrDefault(m => !string.IsNullOrEmpty(m))
                ?? installedTags[0];

            if (!IsTwoWayActive)
            {
                string currentSpoken = GetEffectiveOneWaySourceLanguage();
                string? currentMatch = FindInstalledLanguageMatch(currentSpoken, installedTags);
                if (currentMatch == null || Window == null)
                {
                    string tagToActivate = currentMatch ?? preferredNew;
                    bool isLeftA = !setting.OneWayReversed;
                    var (nextA, nextB) = ResolveSlotUpdate(setting.TwoWay, isLeftA, tagToActivate);
                    setting.TwoWay.LanguageA = nextA;
                    setting.TwoWay.LanguageB = nextB;
                    setting.OneWaySourceLanguage = tagToActivate;
                    string nextTarget = isLeftA ? nextB : nextA;
                    if (!string.IsNullOrWhiteSpace(nextTarget))
                        setting.TargetLanguage = nextTarget;

                    oneWaySttFallbackActive = false;
                    try { LiveCaptionsHandler.SetCaptionLanguage(tagToActivate); }
                    catch (Exception ex) { AppError.Log("ApplyInstalledSpeechPacks.SetCaptionLanguage", ex); }

                    StopLiveCaptions();
                    liveCaptionsRestartGuard.Reset();
                    if (Caption != null && IsLiveCaptionsAlert(Caption.OperatorAlertMessage))
                        Caption.OperatorAlertMessage = string.Empty;
                    SyncTwoWayPipeline(resumeLiveCaptionsWhenDisabled: true);
                }
            }

            CaptionLanguageChanged?.Invoke();
        }

        /// <summary>
        /// Single authority for switching between 1-Way (A -> B), 1-Way Reversed (A &lt;- B), and 2-Way (A &lt;-&gt; B).
        /// Falls back automatically to WASAPI+STT when the 1-Way spoken language has no Windows LiveCaptions speech pack.
        /// </summary>
        public static (bool UsedSttFallback, string SpokenLanguage) ApplyTranslationMode(TranslationDirectionMode mode)
        {
            var twoWay = setting?.TwoWay;
            if (setting == null || twoWay == null)
                return (false, string.Empty);

            Interlocked.Increment(ref twoWaySessionVersion);
            Interlocked.Increment(ref liveCaptionsTransitioning);
            try
            {
                if (Caption != null && IsLiveCaptionsAlert(Caption.OperatorAlertMessage))
                    Caption.OperatorAlertMessage = string.Empty;

                if (mode == TranslationDirectionMode.TwoWay)
                {
                    ResetPendingOneWayWork();
                    oneWaySttFallbackActive = false;
                    twoWay.Enabled = true;
                    ClearContexts();
                    AppError.LogInfo("ModeSwitch", $"-> 2-Way ({twoWay.LanguageA} <-> {twoWay.LanguageB}, {twoWay.EngineProvider})");
                    SyncTwoWayPipeline(resumeLiveCaptionsWhenDisabled: false);
                    return (false, string.Empty);
                }

                bool reversed = mode == TranslationDirectionMode.OneWayReversed;
                string spoken = reversed ? twoWay.LanguageB : twoWay.LanguageA;
                string target = reversed ? twoWay.LanguageA : twoWay.LanguageB;

                ResetPendingOneWayWork();
                setting.OneWayReversed = reversed;
                setting.OneWaySourceLanguage = spoken;
                if (!string.IsNullOrWhiteSpace(target) &&
                    !string.Equals(setting.TargetLanguage, target, StringComparison.OrdinalIgnoreCase))
                {
                    setting.TargetLanguage = target;
                }
                twoWay.Enabled = false;
                ClearContexts();

                string? installedMatch = MatchInstalledCaptionLanguage(spoken);
                if (installedMatch != null)
                {
                    oneWaySttFallbackActive = false;
                    string currentOsLang = LiveCaptionsHandler.GetCurrentCaptionLanguage();
                    if (!string.Equals(installedMatch, currentOsLang, StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            LiveCaptionsHandler.SetCaptionLanguage(installedMatch);
                            CaptionLanguageChanged?.Invoke();
                            if (Window != null)
                                StopLiveCaptions();
                        }
                        catch (Exception ex)
                        {
                            AppError.Log("ApplyTranslationMode.SetCaptionLanguage", ex);
                        }
                    }

                    AppError.LogInfo("ModeSwitch", $"-> 1-Way Native ({installedMatch} -> {target})");
                    SyncTwoWayPipeline(resumeLiveCaptionsWhenDisabled: true);
                    return (false, installedMatch);
                }

                oneWaySttFallbackActive = true;
                CaptionLanguageChanged?.Invoke();
                AppError.LogWarn("ModeSwitch", $"-> 1-Way Whisper Fallback ({spoken} -> {target}; Windows Speech Pack missing)");
                SyncTwoWayPipeline(resumeLiveCaptionsWhenDisabled: false);
                return (true, spoken);
            }
            finally
            {
                Interlocked.Decrement(ref liveCaptionsTransitioning);
            }
        }

        public static (bool UsedSttFallback, string SpokenLanguage) SetLanguageSlot(bool isLeftA, string languageTag)
        {
            var twoWay = setting?.TwoWay;
            if (setting == null || twoWay == null || string.IsNullOrWhiteSpace(languageTag))
                return (false, string.Empty);

            var (nextA, nextB) = ResolveSlotUpdate(twoWay, isLeftA, languageTag);
            bool changed = !string.Equals(twoWay.LanguageA, nextA, StringComparison.OrdinalIgnoreCase) ||
                           !string.Equals(twoWay.LanguageB, nextB, StringComparison.OrdinalIgnoreCase);
            bool oneWayInSync = twoWay.Enabled ||
                                (string.Equals(setting.TargetLanguage, setting.OneWayReversed ? nextA : nextB, StringComparison.OrdinalIgnoreCase) &&
                                 string.Equals(GetEffectiveOneWaySourceLanguage(), setting.OneWayReversed ? nextB : nextA, StringComparison.OrdinalIgnoreCase));
            if (!changed && oneWayInSync)
                return (false, string.Empty);

            twoWay.LanguageA = nextA;
            twoWay.LanguageB = nextB;

            if (twoWay.Enabled)
            {
                Interlocked.Increment(ref twoWaySessionVersion);
                ResetPendingOneWayWork();
                twoWayPipeline?.ResetBufferedAudio();
                ClearContexts();
                return (false, string.Empty);
            }

            return ApplyTranslationMode(GetDirectionMode());
        }

        public static (bool UsedSttFallback, string SpokenLanguage) SwapLanguageSlots()
        {
            var twoWay = setting?.TwoWay;
            if (setting == null || twoWay == null)
                return (false, string.Empty);

            (twoWay.LanguageA, twoWay.LanguageB) = (twoWay.LanguageB, twoWay.LanguageA);
            if (twoWay.Enabled)
            {
                Interlocked.Increment(ref twoWaySessionVersion);
                ResetPendingOneWayWork();
                twoWayPipeline?.ResetBufferedAudio();
                ClearContexts();
                return (false, string.Empty);
            }

            return ApplyTranslationMode(GetDirectionMode());
        }

        public static void ResetPendingOneWayWork()
        {
            while (pendingTextQueue.TryDequeue(out _))
            {
            }
            translationTaskQueue.Reset();
        }

        public static void ClearSession()
        {
            Interlocked.Increment(ref twoWaySessionVersion);
            ResetPendingOneWayWork();
            twoWayPipeline?.ResetBufferedAudio();
            Caption?.ClearSessionFeed();
            ClearContexts();
        }

        public static void SetPaused(bool paused)
        {
            if (LogOnlyFlag == paused)
                return;

            LogOnlyFlag = paused;
            if (paused)
                Interlocked.Increment(ref twoWaySessionVersion);
            ResetPendingOneWayWork();
            twoWayPipeline?.ResetBufferedAudio();
            ClearContexts();

            if (Caption == null)
                return;

            if (paused)
            {
                Caption.CurrentStatus = TranslatorStatus.Paused;
                Caption.TranslatedCaption = string.Empty;
                Caption.DisplayTranslatedCaption = "[Paused]";
                Caption.OverlayNoticePrefix = "[Paused]";
                Caption.OverlayCurrentTranslation = string.Empty;
                return;
            }

            string restored = Caption.LatestSessionTranslation;
            Caption.TranslatedCaption = restored;
            Caption.DisplayTranslatedCaption = string.IsNullOrEmpty(restored)
                ? string.Empty
                : TextUtil.ShortenDisplaySentence(restored, TextUtil.VERYLONG_THRESHOLD);
            Caption.OverlayNoticePrefix = string.Empty;
            Caption.OverlayCurrentTranslation = restored;
            Caption.CurrentStatus = ResolveActiveIdleStatus();
        }

        internal static TranslatorStatus ResolveActiveIdleStatus()
        {
            if (LogOnlyFlag)
                return TranslatorStatus.Paused;
            if (IsAudioPipelineActive)
                return twoWayPipeline?.IsRunning == true ? TranslatorStatus.Listening : TranslatorStatus.Standby;
            if (Window != null)
                return TranslatorStatus.Listening;
            return liveCaptionsRestartGuard.IsTripped ? TranslatorStatus.Standby : TranslatorStatus.Reconnecting;
        }

        public static (bool UsedSttFallback, string SpokenLanguage) SetOneWaySourceLanguage(string languageTag)
        {
            if (setting == null || string.IsNullOrWhiteSpace(languageTag))
                return (false, string.Empty);
            return SetLanguageSlot(isLeftA: !setting.OneWayReversed, languageTag);
        }

        public static void SetOneWayTargetLanguage(string languageTag)
        {
            if (setting == null || string.IsNullOrWhiteSpace(languageTag))
                return;
            SetLanguageSlot(isLeftA: setting.OneWayReversed, languageTag);
        }

        /// <summary>
        /// Atomic mode switch between 1-Way (Windows LiveCaptions or STT fallback) and 2-Way (WASAPI/STT).
        /// </summary>
        public static void SetTwoWayEnabled(bool enabled)
        {
            var twoWay = setting?.TwoWay;
            if (setting == null || twoWay == null)
                return;

            if (enabled)
            {
                if (string.IsNullOrWhiteSpace(twoWay.LanguageA) || string.IsNullOrWhiteSpace(twoWay.LanguageB))
                    SyncTwoWayLanguagesFromOneWay(setting, GetEffectiveOneWaySourceLanguage());
                ApplyTranslationMode(TranslationDirectionMode.TwoWay);
            }
            else
            {
                ApplyTranslationMode(setting.OneWayReversed
                    ? TranslationDirectionMode.OneWayReversed
                    : TranslationDirectionMode.OneWayForward);
            }
        }

        public static bool IsTwoWayEngineReady(TwoWaySetting? twoWay)
        {
            if (twoWay == null)
                return false;

            return twoWay.EngineProvider switch
            {
                TwoWayEngineProvider.LocalWhisper => LocalWhisperManager.GetStatus(twoWay, includeTotalBytes: false).IsReady,
                TwoWayEngineProvider.GeminiAudio => !string.IsNullOrWhiteSpace(twoWay.GeminiApiKey),
                TwoWayEngineProvider.OpenAiCompatibleStt => !string.IsNullOrWhiteSpace(twoWay.SttApiKey),
                _ => false
            };
        }

        public static void SyncTwoWayPipeline(bool resumeLiveCaptionsWhenDisabled = false, bool forceRestartPipeline = false)
        {
            lock (twoWayPipelineLock)
            {
                var twoWay = setting?.TwoWay;
                if (twoWay == null || !IsAudioPipelineActive)
                {
                    StopTwoWayPipelineCore(stopWhisperServer: false);
                    _ = Task.Run(() =>
                    {
                        if (!IsAudioPipelineActive || setting?.TwoWay.EngineProvider != TwoWayEngineProvider.LocalWhisper)
                            LocalWhisperManager.StopServer();
                    });
                    if (!resumeLiveCaptionsWhenDisabled)
                        return;

                    liveCaptionsRestartGuard.Reset();
                    if (Caption != null)
                    {
                        if (IsLiveCaptionsAlert(Caption.OperatorAlertMessage))
                            Caption.OperatorAlertMessage = string.Empty;
                        if (Window != null)
                            Caption.CurrentStatus = LogOnlyFlag ? TranslatorStatus.Paused : TranslatorStatus.Listening;
                    }

                    if (Window == null)
                        _ = BeginInitializeLiveCaptionsAsync("LiveCaptions.Resume");
                    return;
                }

                try
                {
                    // WASAPI audio pipeline (2-Way or 1-Way Whisper fallback): stop Windows LiveCaptions to avoid mic conflicts.
                    StopLiveCaptions();
                    liveCaptionsRestartGuard.Reset();

                    if (!forceRestartPipeline && twoWayPipeline != null && twoWayPipeline.IsRunning)
                    {
                        if (Caption != null)
                        {
                            if (IsLiveCaptionsAlert(Caption.OperatorAlertMessage))
                                Caption.OperatorAlertMessage = string.Empty;
                            Caption.CurrentStatus = LogOnlyFlag ? TranslatorStatus.Paused : TranslatorStatus.Listening;
                        }
                        return;
                    }

                    StopTwoWayPipelineCore();
                    twoWayPipeline = CreateTwoWayPipeline();
                    twoWayCts = new CancellationTokenSource();
                    twoWayPipeline.Start(twoWay);

                    var pipeline = twoWayPipeline;
                    var token = twoWayCts.Token;
                    Task.Run(() => RunTwoWayConsumerLoopAsync(pipeline, token));

                    if (Caption != null)
                    {
                        Caption.OperatorAlertMessage = string.Empty;
                        Caption.CurrentStatus = LogOnlyFlag ? TranslatorStatus.Paused : TranslatorStatus.Listening;
                    }
                }
                catch (Exception ex)
                {
                    StopTwoWayPipelineCore();
                    if (Caption != null)
                        Caption.CurrentStatus = ResolveActiveIdleStatus();
                    AppError.NotifyOperator("TwoWayAudio", ex);
                }
            }
        }

        internal static bool IsLiveCaptionsAlert(string? message) =>
            !string.IsNullOrEmpty(message) &&
            message.Contains("LiveCaptions", StringComparison.OrdinalIgnoreCase);

        public static void ShutdownTwoWayPipeline()
        {
            lock (twoWayPipelineLock)
            {
                StopTwoWayPipelineCore(stopWhisperServer: true);
            }
        }

        private static bool IsTwoWayTurnStale(long capturedVersion) =>
            LogOnlyFlag || Volatile.Read(ref twoWaySessionVersion) != capturedVersion;

        public static async Task<TwoWayTurnResult?> ProcessTwoWayUtteranceAsync(
            UtteranceChunk chunk, CancellationToken token = default)
        {
            var twoWay = setting?.TwoWay;
            long capturedVersion = Volatile.Read(ref twoWaySessionVersion);
            if (twoWay == null || Caption == null || chunk.WavBytes.Length <= 44 || LogOnlyFlag)
                return null;

            string dialogueContext = Caption.GetBidirectionalContextSummary(twoWay.ContextTurns);
            string recentPrompt = Caption.GetRecentSourcePrompt(Math.Min(twoWay.ContextTurns, 3));
            SpeakerSide lastSpeaker = Caption.LastSpeakerSide;

            if (!LogOnlyFlag)
                Caption.CurrentStatus = TranslatorStatus.Translating;

            bool previewShown = false;
            try
            {
                TwoWayTurnResult? result;
                string apiLabel;

                bool isOneWayFallback = !twoWay.Enabled;
                string oneWaySource = GetEffectiveOneWaySourceLanguage();
                string oneWayTarget = setting?.TargetLanguage ?? twoWay.LanguageB;

                if (twoWay.EngineProvider == TwoWayEngineProvider.GeminiAudio)
                {
                    var channelHint = isOneWayFallback
                        ? (setting?.OneWayReversed == true ? SpeakerSide.SpeakerB : SpeakerSide.SpeakerA)
                        : chunk.ChannelHint;
                    result = await TwoWayCloudClient.ProcessWithGeminiAudioAsync(
                        chunk.WavBytes, twoWay, channelHint, dialogueContext, lastSpeaker, token);
                    if (IsTwoWayTurnStale(capturedVersion))
                        return null;
                    if (isOneWayFallback && result != null)
                        result = result with { SpeakerSide = SpeakerSide.None, SourceLanguage = oneWaySource, TargetLanguage = oneWayTarget };
                    apiLabel = $"GeminiAudio/{twoWay.GeminiModel}";
                }
                else
                {
                    string? forcedLang = isOneWayFallback
                        ? LanguagePairRouter.ExtractPrimarySubtag(oneWaySource)
                        : LanguagePairRouter.GetForcedSttLanguage(chunk.ChannelHint, twoWay);
                    // Only pass prior source prompt when channel language is fixed; cross-language prompts poison Whisper auto-detect.
                    string? sttPrompt = forcedLang != null ? recentPrompt : null;
                    SttTranscriptionResult stt = twoWay.EngineProvider == TwoWayEngineProvider.LocalWhisper
                        ? await LocalWhisperManager.TranscribeAsync(chunk.WavBytes, twoWay, forcedLang, sttPrompt, token)
                        : await TwoWayCloudClient.TranscribeOpenAiCompatibleAsync(chunk.WavBytes, twoWay, forcedLang, sttPrompt, token);
                    if (IsTwoWayTurnStale(capturedVersion))
                        return null;

                    // When auto-detect drifts to a 3rd language (e.g. Italian/Spanish/Tagalog on EN <-> ID),
                    // drop weak noise or re-decode once constrained to the winning language inside {A, B}.
                    if (!isOneWayFallback &&
                        forcedLang == null &&
                        !string.IsNullOrWhiteSpace(stt.Text) &&
                        !string.IsNullOrWhiteSpace(stt.DetectedLanguage) &&
                        !LanguagePairRouter.IsLanguageInPair(stt.DetectedLanguage, twoWay))
                    {
                        if (twoWay.EngineProvider != TwoWayEngineProvider.LocalWhisper)
                            return null;

                        string? bestPairLang = LanguagePairRouter.SelectBestPairLanguage(
                            stt.LanguageProbabilities, twoWay, out double pairProbSum);
                        if (string.IsNullOrEmpty(bestPairLang) || pairProbSum < 0.08)
                            return null;

                        var constrained = await LocalWhisperManager.TranscribeAsync(
                            chunk.WavBytes, twoWay, bestPairLang, null, token);
                        if (IsTwoWayTurnStale(capturedVersion))
                            return null;
                        stt = constrained with { DetectedLanguage = bestPairLang };
                    }

                    if (LanguagePairRouter.IsIgnorableTranscript(stt.Text) ||
                        (!isOneWayFallback && LanguagePairRouter.IsOutOfPairHallucination(stt.Text, stt.DetectedLanguage, twoWay)))
                    {
                        return null;
                    }

                    var route = isOneWayFallback
                        ? new LanguageRouteResult(SpeakerSide.None, oneWaySource, oneWayTarget)
                        : LanguagePairRouter.Resolve(stt.Text, stt.DetectedLanguage, chunk.ChannelHint, twoWay, lastSpeaker);

                    // Progressive preview: surface source transcript immediately while translation is in flight.
                    Caption.OriginalCaption = stt.Text;
                    Caption.DisplayOriginalCaption = TextUtil.ShortenDisplaySentence(stt.Text, TextUtil.VERYLONG_THRESHOLD);
                    Caption.UpsertSessionEntry(
                        stt.Text,
                        "…",
                        isOverwrite: false,
                        isFinal: false,
                        speakerSide: route.SpeakerSide,
                        sourceLanguage: route.SourceLanguage,
                        targetLanguage: route.TargetLanguage);
                    previewShown = true;

                    string translated = await TranslateAPI.TranslateWithTargetAsync(
                        stt.Text, route.TargetLanguage, route.SourceLanguage, dialogueContext, token);
                    if (IsTwoWayTurnStale(capturedVersion))
                        return null;

                    if (string.IsNullOrWhiteSpace(translated))
                    {
                        Caption.DiscardLastInterimEntry();
                        return null;
                    }

                    if (translated.Contains("[ERROR]") || translated.Contains("[WARNING]"))
                    {
                        Caption.DiscardLastInterimEntry();
                        Caption.OperatorAlertMessage = translated;
                        AppError.LogThrottled($"TranslateAPI.{setting?.ApiName ?? "Unknown"}", translated);
                        return null;
                    }

                    translated = translated.Replace("🔤", string.Empty).Trim();
                    result = new TwoWayTurnResult(route.SpeakerSide, route.SourceLanguage, route.TargetLanguage, stt.Text, translated);
                    apiLabel = $"{twoWay.EngineProvider}+{setting?.ApiName ?? "Google"}";
                }

                if (result == null)
                    return null;

                Caption.OperatorAlertMessage = string.Empty;
                Caption.OriginalCaption = result.SourceText;
                Caption.TranslatedCaption = result.TranslatedText;
                Caption.DisplayOriginalCaption = TextUtil.ShortenDisplaySentence(result.SourceText, TextUtil.VERYLONG_THRESHOLD);
                Caption.DisplayTranslatedCaption = TextUtil.ShortenDisplaySentence(result.TranslatedText, TextUtil.VERYLONG_THRESHOLD);
                Caption.OverlayOriginalCaption = result.SourceText;
                Caption.OverlayNoticePrefix = string.Empty;
                Caption.OverlayCurrentTranslation = result.TranslatedText;

                Caption.UpsertSessionEntry(
                    result.SourceText,
                    result.TranslatedText,
                    isOverwrite: previewShown,
                    isFinal: true,
                    speakerSide: result.SpeakerSide,
                    sourceLanguage: result.SourceLanguage,
                    targetLanguage: result.TargetLanguage);
                previewShown = false;

                try
                {
                    await SQLiteHistoryLogger.LogTranslation(
                        result.SourceText,
                        result.TranslatedText,
                        result.TargetLanguage,
                        apiLabel,
                        result.SourceLanguage,
                        result.SpeakerSide.ToString(),
                        token);
                    TranslationLogged?.Invoke();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception logEx)
                {
                    AppError.Log("TwoWay.LogHistory", logEx);
                }

                return result;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppError.Log("TwoWay.ProcessUtterance", ex);
                if (!IsTwoWayTurnStale(capturedVersion))
                    Caption.OperatorAlertMessage = $"[ERROR] {AppError.FormatUserMessage(ex)}";
                return null;
            }
            finally
            {
                if (previewShown)
                    Caption?.DiscardLastInterimEntry();

                if (Caption != null)
                {
                    if (LogOnlyFlag)
                        Caption.CurrentStatus = TranslatorStatus.Paused;
                    else if (Caption.CurrentStatus == TranslatorStatus.Translating)
                        Caption.CurrentStatus = ResolveActiveIdleStatus();
                }
            }
        }

        private static async Task RunTwoWayConsumerLoopAsync(TwoWayAudioPipeline pipeline, CancellationToken token)
        {
            try
            {
                await foreach (var chunk in pipeline.Utterances.ReadAllAsync(token))
                {
                    if (LogOnlyFlag || !IsAudioPipelineActive)
                        continue;

                    await ProcessTwoWayUtteranceAsync(chunk, token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                AppError.NotifyOperator("TwoWayLoop", ex);
            }
        }

        private static TwoWayAudioPipeline CreateTwoWayPipeline()
        {
            var pipeline = new TwoWayAudioPipeline();
            pipeline.SpeakingStateChanged += speaking =>
            {
                if (Caption == null || LogOnlyFlag || !IsAudioPipelineActive)
                    return;

                if (speaking)
                    Caption.CurrentStatus = TranslatorStatus.Speaking;
                else if (Caption.CurrentStatus == TranslatorStatus.Speaking)
                    Caption.CurrentStatus = TranslatorStatus.Listening;
            };
            pipeline.AudioLevelChanged += level =>
            {
                if (Caption != null)
                    Caption.AudioInputLevel = level;
            };
            pipeline.PipelineError += alert =>
            {
                if (Caption != null)
                {
                    Caption.OperatorAlertMessage = alert;
                    if (!LogOnlyFlag && IsAudioPipelineActive)
                        Caption.CurrentStatus = TranslatorStatus.Reconnecting;
                }
            };
            pipeline.PipelineStoppedUnexpectedly += _ =>
            {
                if (IsAudioPipelineActive)
                    Task.Run(TryAutoReconnectAudioPipelineAsync);
            };
            return pipeline;
        }

        private static async Task TryAutoReconnectAudioPipelineAsync()
        {
            if (Interlocked.CompareExchange(ref audioReconnectRunning, 1, 0) != 0)
                return;

            int[] retryDelaysMs = [2000, 4000, 6000];
            try
            {
                for (int attempt = 0; attempt < retryDelaysMs.Length; attempt++)
                {
                    await Task.Delay(retryDelaysMs[attempt]);
                    if (!IsAudioPipelineActive)
                        return;

                    if (twoWayPipeline?.IsRunning == true)
                        return;

                    AppError.LogWarn("TwoWayAudio.Reconnect", $"Attempting audio pipeline reconnect ({attempt + 1}/{retryDelaysMs.Length})...");
                    SyncTwoWayPipeline(forceRestartPipeline: true);
                    if (twoWayPipeline?.IsRunning == true)
                    {
                        AppError.LogInfo("TwoWayAudio.Reconnect", $"Reconnected on attempt {attempt + 1}.");
                        return;
                    }
                }

                if (IsAudioPipelineActive && Caption != null)
                {
                    AppError.LogWarn("TwoWayAudio.Reconnect", "All 3 reconnect attempts failed; entering Standby.");
                    Caption.CurrentStatus = TranslatorStatus.Standby;
                }
            }
            catch (Exception ex)
            {
                AppError.Log("TwoWayAudio.Reconnect", ex);
            }
            finally
            {
                Interlocked.Exchange(ref audioReconnectRunning, 0);
            }
        }

        private static void StopTwoWayPipelineCore(bool stopWhisperServer = false)
        {
            if (twoWayCts != null)
            {
                try { twoWayCts.Cancel(); } catch { }
                twoWayCts.Dispose();
                twoWayCts = null;
            }

            if (twoWayPipeline != null)
            {
                twoWayPipeline.Dispose();
                twoWayPipeline = null;
            }

            if (stopWhisperServer)
                LocalWhisperManager.StopServer();

            if (Caption != null)
                Caption.AudioInputLevel = 0.0;
        }

        public static void SyncLoop()
        {
            int idleCount = 0;
            int syncCount = 0;
            AutomationElement? lastWindow = null;
            string lastRawFullText = string.Empty;
            int lastDisplaySentences = -1;
            int lastContextCount = -1;

            while (true)
            {
                try
                {
                    if (IsAudioPipelineActive)
                    {
                        lastRawFullText = string.Empty;
                        var pipeline = twoWayPipeline;
                        if (!LogOnlyFlag && pipeline != null && pipeline.IsRunning)
                            pipeline.FlushStaleUtterances(DateTime.UtcNow);
                        if (!LogOnlyFlag && Caption != null && pipeline != null &&
                            pipeline.IsRunning && !pipeline.IsSpeaking &&
                            Caption.CurrentStatus == TranslatorStatus.Listening)
                        {
                            double idleMs = (DateTime.UtcNow - pipeline.LastActivityUtc).TotalMilliseconds;
                            if (idleMs >= Setting.MaxIdleInterval * 25)
                                Caption.CurrentStatus = TranslatorStatus.Standby;
                        }
                        Thread.Sleep(200);
                        continue;
                    }

                    var currentWindow = Window;
                    if (currentWindow == null)
                    {
                        lastWindow = null;
                        lastRawFullText = string.Empty;
                        Thread.Sleep(500);
                        continue;
                    }

                    if (!ReferenceEquals(currentWindow, lastWindow))
                    {
                        lastWindow = currentWindow;
                        lastRawFullText = string.Empty;
                    }

                    string fullText = string.Empty;
                    try
                    {
                        // Check LiveCaptions.exe still alive
                        var info = currentWindow.Current;
                        var name = info.Name;
                        LiveCaptionsHandler.EnsureHiddenIfRequested(currentWindow);
                        // Get the text recognized by LiveCaptions (10-20ms)
                        fullText = LiveCaptionsHandler.GetCaptions(currentWindow);
                    }
                    catch (Exception ex) when (ex is ElementNotAvailableException ||
                                               (!ReferenceEquals(Window, currentWindow) &&
                                                ex is COMException or ArgumentOutOfRangeException))
                    {
                        lastRawFullText = string.Empty;
                        Interlocked.CompareExchange(ref window, null, currentWindow);
                        continue;
                    }
                    if (string.IsNullOrEmpty(fullText))
                    {
                        lastRawFullText = string.Empty;
                        idleCount++;
                        if (!LogOnlyFlag && Caption != null && idleCount >= Setting.MaxIdleInterval)
                            Caption.CurrentStatus = TranslatorStatus.Standby;
                        Thread.Sleep(25);
                        continue;
                    }

                    // Fast path: skip 5 regexes + string splits at 40 Hz while LiveCaptions buffer is unchanged.
                    int curDisplaySentences = Setting.DisplaySentences;
                    int curContextCount = Caption.ContextCount;
                    if (string.CompareOrdinal(fullText, lastRawFullText) == 0 &&
                        curDisplaySentences == lastDisplaySentences &&
                        curContextCount == lastContextCount)
                    {
                        idleCount++;
                        if (!LogOnlyFlag && idleCount >= Setting.MaxIdleInterval)
                            Caption.CurrentStatus = TranslatorStatus.Standby;

                        if ((syncCount > Setting.MaxSyncInterval || idleCount == Setting.MaxIdleInterval) &&
                            !string.IsNullOrEmpty(Caption.OriginalCaption))
                        {
                            syncCount = 0;
                            pendingTextQueue.Enqueue(Caption.OriginalCaption);
                        }

                        Thread.Sleep(25);
                        continue;
                    }

                    lastRawFullText = fullText;
                    lastDisplaySentences = curDisplaySentences;
                    lastContextCount = curContextCount;

                    // Preprocess
                    fullText = RegexPatterns.Acronym().Replace(fullText, "$1$2");
                    fullText = RegexPatterns.AcronymWithWords().Replace(fullText, "$1 $2");
                    fullText = RegexPatterns.PunctuationSpace().Replace(fullText, "$1 ");
                    fullText = RegexPatterns.CJPunctuationSpace().Replace(fullText, "$1");
                    // Note: For certain languages (such as Japanese), LiveCaptions excessively uses `\n`.
                    // Replace redundant `\n` within sentences with comma or period.
                    fullText = TextUtil.ReplaceNewlines(fullText, TextUtil.MEDIUM_THRESHOLD);

                    // Prevent adding the last sentence from previous running to log cards
                    // before the first sentence is completed.
                    if (fullText.IndexOfAny(TextUtil.PUNC_EOS) == -1 && Caption.ContextCount > 0)
                        ClearContexts();

                    // Get the last sentence.
                    int lastEOSIndex;
                    if (Array.IndexOf(TextUtil.PUNC_EOS, fullText[^1]) != -1)
                        lastEOSIndex = fullText[0..^1].LastIndexOfAny(TextUtil.PUNC_EOS);
                    else
                        lastEOSIndex = fullText.LastIndexOfAny(TextUtil.PUNC_EOS);
                    string latestCaption = fullText.Substring(lastEOSIndex + 1);

                    // If the last sentence is too short, extend it by adding the previous sentence.
                    // Note: LiveCaptions may generate multiple characters including EOS at once.
                    if (lastEOSIndex > 0 && Encoding.UTF8.GetByteCount(latestCaption) < TextUtil.SHORT_THRESHOLD)
                    {
                        lastEOSIndex = fullText[0..lastEOSIndex].LastIndexOfAny(TextUtil.PUNC_EOS);
                        latestCaption = fullText.Substring(lastEOSIndex + 1);
                    }

                    // `OverlayOriginalCaption`: The sentence to be displayed on Overlay Window.
                    Caption.OverlayOriginalCaption = latestCaption;
                    for (int historyCount = Math.Min(Setting.DisplaySentences, Caption.ContextCount);
                         historyCount > 0 && lastEOSIndex > 0;
                         historyCount--)
                    {
                        lastEOSIndex = fullText[0..lastEOSIndex].LastIndexOfAny(TextUtil.PUNC_EOS);
                        Caption.OverlayOriginalCaption = fullText.Substring(lastEOSIndex + 1);
                    }

                    // `DisplayOriginalCaption`: The sentence to be displayed on Main Window.
                    if (string.CompareOrdinal(Caption.DisplayOriginalCaption, latestCaption) != 0)
                    {
                        Caption.DisplayOriginalCaption = latestCaption;
                        // If the last sentence is too long, truncate it when displayed.
                        Caption.DisplayOriginalCaption =
                            TextUtil.ShortenDisplaySentence(Caption.DisplayOriginalCaption, TextUtil.VERYLONG_THRESHOLD);
                    }

                    // Prepare for `OriginalCaption`. If Expanded, only retain the complete sentence.
                    int lastEOS = latestCaption.LastIndexOfAny(TextUtil.PUNC_EOS);
                    if (lastEOS != -1)
                        latestCaption = latestCaption.Substring(0, lastEOS + 1);
                    // `OriginalCaption`: The sentence to be really translated.
                    if (string.CompareOrdinal(Caption.OriginalCaption, latestCaption) != 0)
                    {
                        Caption.OriginalCaption = latestCaption;
                        if (!LogOnlyFlag && Caption.CurrentStatus != TranslatorStatus.Translating)
                            Caption.CurrentStatus = TranslatorStatus.Listening;

                        idleCount = 0;
                        if (Array.IndexOf(TextUtil.PUNC_EOS, Caption.OriginalCaption[^1]) != -1)
                        {
                            syncCount = 0;
                            pendingTextQueue.Enqueue(Caption.OriginalCaption);
                        }
                        else if (Encoding.UTF8.GetByteCount(Caption.OriginalCaption) >= TextUtil.SHORT_THRESHOLD)
                            syncCount++;
                    }
                    else
                    {
                        idleCount++;
                        if (!LogOnlyFlag && idleCount >= Setting.MaxIdleInterval)
                            Caption.CurrentStatus = TranslatorStatus.Standby;
                    }

                    // `TranslateFlag` determines whether this sentence should be translated.
                    // When `OriginalCaption` remains unchanged, `idleCount` +1; when `OriginalCaption` changes, `MaxSyncInterval` +1.
                    if (syncCount > Setting.MaxSyncInterval ||
                        idleCount == Setting.MaxIdleInterval)
                    {
                        syncCount = 0;
                        pendingTextQueue.Enqueue(Caption.OriginalCaption);
                    }

                    Thread.Sleep(25);
                }
                catch (Exception ex)
                {
                    if (IsAudioPipelineActive || IsLiveCaptionsTransitioning)
                    {
                        Thread.Sleep(200);
                        continue;
                    }
                    AppError.NotifyOperator("SyncLoop", ex);
                    Window = null;
                    Thread.Sleep(1000);
                }
            }
        }

        public static async Task TranslateLoop()
        {
            while (true)
            {
                try
                {
                    if (IsAudioPipelineActive)
                    {
                        if (Caption != null && IsLiveCaptionsAlert(Caption.OperatorAlertMessage))
                            Caption.OperatorAlertMessage = string.Empty;
                        await Task.Delay(200);
                        continue;
                    }

                    if (IsLiveCaptionsTransitioning)
                    {
                        await Task.Delay(150);
                        continue;
                    }

                    // Check LiveCaptions.exe still alive (with growing pauses against OS crash loops).
                    if (Window == null)
                    {
                        if (liveCaptionsRestartGuard.IsTripped)
                        {
                            await Task.Delay(1000);
                            continue;
                        }

                        int delayMs = liveCaptionsRestartGuard.RecordFailureAndGetDelayMs(DateTime.UtcNow);
                        if (Caption != null)
                            Caption.CurrentStatus = TranslatorStatus.Reconnecting;
                        if (liveCaptionsIssue == LiveCaptionsIssue.None)
                        {
                            AppError.LogWarn("TranslateLoop", $"LiveCaptions closed unexpectedly; restarting in {delayMs / 1000}s.");
                            if (delayMs >= 10000)
                            {
                                liveCaptionsIssue = LiveCaptionsIssue.Launch;
                                ShowLiveCaptionsAlert(LiveCaptionsHandler.DescribeIssue(LiveCaptionsIssue.Launch));
                            }
                            else
                                ShowLiveCaptionsAlert(AppError.Localize("Loc.LiveCaptions.Restarting", "Closed unexpectedly, restarting…"));
                        }

                        // Stop waiting as soon as the user, a mode switch or a finished launch changes the situation.
                        for (var wait = Stopwatch.StartNew();
                             wait.ElapsedMilliseconds < delayMs && Window == null &&
                             !IsAudioPipelineActive && !IsLiveCaptionsTransitioning;)
                            await Task.Delay(150);
                        if (IsAudioPipelineActive || Window != null || IsLiveCaptionsTransitioning)
                            continue;

                        try
                        {
                            InitializeLiveCaptions();
                            ReportLiveCaptionsReady();
                        }
                        catch (Exception restartEx)
                        {
                            ReportLiveCaptionsFailure("TranslateLoop.RestartLiveCaptions", restartEx);
                        }
                        continue;
                    }

                    // A microphone was plugged in or removed: switch between "both" and "PC audio only".
                    if (HasMicrophoneAvailabilityChanged())
                    {
                        await RestartLiveCaptionsAsync();
                        continue;
                    }

                    // Translate
                    if (pendingTextQueue.TryDequeue(out var originalSnapshot))
                    {
                        if (LogOnlyFlag)
                        {
                            Caption.CurrentStatus = TranslatorStatus.Paused;
                            bool isOverwrite = await IsOverwrite(originalSnapshot);
                            await LogOnly(originalSnapshot, isOverwrite);
                        }
                        else
                        {
                            Caption.CurrentStatus = TranslatorStatus.Translating;
                            translationTaskQueue.Enqueue(token => Task.Run(
                                () => Translate(originalSnapshot, token), token), originalSnapshot);
                        }
                    }

                    await Task.Delay(40);
                }
                catch (Exception ex)
                {
                    AppError.NotifyOperator("TranslateLoop", ex);
                    Caption.CurrentStatus = TranslatorStatus.Reconnecting;
                    await Task.Delay(3000);
                }
            }
        }

        public static async Task DisplayLoop()
        {
            while (true)
            {
                try
                {
                    if (LogOnlyFlag)
                    {
                        Caption.CurrentStatus = TranslatorStatus.Paused;
                        Caption.TranslatedCaption = string.Empty;
                        Caption.DisplayTranslatedCaption = "[Paused]";
                        Caption.OverlayNoticePrefix = "[Paused]";
                        Caption.OverlayCurrentTranslation = string.Empty;
                        await Task.Delay(100);
                        continue;
                    }

                    if (IsAudioPipelineActive)
                    {
                        await Task.Delay(200);
                        continue;
                    }

                    var (translatedText, isChoke) = translationTaskQueue.Output;
                    if (!string.IsNullOrEmpty(RegexPatterns.NoticePrefix().Replace(
                            translatedText, string.Empty).Trim()) &&
                        string.CompareOrdinal(Caption.TranslatedCaption, translatedText) != 0)
                    {
                        // Main page
                        Caption.TranslatedCaption = translatedText;
                        if (translatedText.Contains("[ERROR]") || translatedText.Contains("[WARNING]"))
                            Caption.OperatorAlertMessage = translatedText;
                        else
                        {
                            Caption.OperatorAlertMessage = string.Empty;
                            Caption.DisplayTranslatedCaption =
                                TextUtil.ShortenDisplaySentence(Caption.TranslatedCaption, TextUtil.VERYLONG_THRESHOLD);
                        }

                        // Overlay window
                        if (Caption.TranslatedCaption.Contains("[ERROR]") || Caption.TranslatedCaption.Contains("[WARNING]"))
                            Caption.OverlayCurrentTranslation = Caption.TranslatedCaption;
                        else
                        {
                            var match = RegexPatterns.NoticePrefixAndTranslation().Match(Caption.TranslatedCaption);
                            Caption.OverlayNoticePrefix = match.Groups[1].Value.Trim();
                            Caption.OverlayCurrentTranslation = match.Groups[2].Value.Trim();
                        }
                    }

                    // If the original sentence is a complete sentence, choke for better visual experience.
                    if (isChoke)
                        await Task.Delay(720);
                    await Task.Delay(40);
                }
                catch (Exception ex)
                {
                    AppError.NotifyOperator("DisplayLoop", ex);
                    await Task.Delay(200);
                }
            }
        }

        public static async Task<(string, bool)> Translate(string text, CancellationToken token = default)
        {
            string translatedText;
            bool isChoke = Array.IndexOf(TextUtil.PUNC_EOS, text[^1]) != -1;

            try
            {
                var sw = Setting.MainWindow.LatencyShow ? Stopwatch.StartNew() : null;

                if (Setting.ContextAware && !TranslateAPI.IsLLMBased)
                {
                    translatedText = await TranslateAPI.TranslateFunction($"{Caption.AwareContextsCaption} 🔤 {text} 🔤", token);
                    translatedText = RegexPatterns.TargetSentence().Match(translatedText).Groups[1].Value;
                }
                else
                {
                    translatedText = await TranslateAPI.TranslateFunction(text, token);
                    translatedText = translatedText.Replace("🔤", "");
                }

                if (translatedText.Contains("[ERROR]") || translatedText.Contains("[WARNING]"))
                {
                    AppError.LogThrottled($"TranslateAPI.{Setting?.ApiName ?? "Unknown"}", translatedText);
                }
                else if (sw != null)
                {
                    sw.Stop();
                    translatedText = $"[{sw.ElapsedMilliseconds,4} ms] " + translatedText;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppError.LogThrottled($"Translator.Translate.{Setting?.ApiName ?? "Unknown"}", ex.Message, ex);
                return ($"[ERROR] Translation Failed: {ex.Message}", isChoke);
            }

            return (translatedText, isChoke);
        }

        public static async Task Log(string originalText, string translatedText,
            bool isOverwrite = false, CancellationToken token = default)
        {
            string targetLanguage, apiName, sourceLanguage;
            if (Setting != null)
            {
                targetLanguage = Setting.TargetLanguage;
                apiName = Setting.ApiName;
                sourceLanguage = GetEffectiveOneWaySourceLanguage();
            }
            else
            {
                targetLanguage = "N/A";
                apiName = "N/A";
                sourceLanguage = string.Empty;
            }

            try
            {
                if (isOverwrite)
                    await SQLiteHistoryLogger.DeleteLastTranslation(token);
                await SQLiteHistoryLogger.LogTranslation(
                    originalText, translatedText, targetLanguage, apiName, sourceLanguage, string.Empty, token);
                TranslationLogged?.Invoke();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                AppError.Log("Translator.LogHistory", ex);
                SnackbarHost.Show("[ERROR] Logging history failed.", ex.Message, SnackbarType.Error,
                    timeout: 2, closeButton: true);
            }
        }

        public static async Task LogOnly(string originalText,
            bool isOverwrite = false, CancellationToken token = default)
        {
            try
            {
                if (isOverwrite)
                    await SQLiteHistoryLogger.DeleteLastTranslation(token);
                await SQLiteHistoryLogger.LogTranslation(
                    originalText, "N/A", "N/A", "LogOnly", GetEffectiveOneWaySourceLanguage(), string.Empty, token);
                TranslationLogged?.Invoke();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                AppError.Log("Translator.LogOnly", ex);
                SnackbarHost.Show("[ERROR] Logging history failed.", ex.Message, SnackbarType.Error,
                    timeout: 2, closeButton: true);
            }
        }

        public static async Task AddContexts(CancellationToken token = default)
        {
            var lastLog = await SQLiteHistoryLogger.LoadLastTranslation(token);
            if (lastLog == null)
                return;

            Caption?.AddContext(lastLog);

            Caption?.OnPropertyChanged("DisplayLogCards");
            Caption?.OnPropertyChanged("OverlayPreviousTranslation");
        }

        public static void ClearContexts()
        {
            Caption?.ClearContexts();
            Caption?.ClearDialogueContext();

            Caption?.OnPropertyChanged("DisplayLogCards");
            Caption?.OnPropertyChanged("OverlayPreviousTranslation");
        }

        // If this text is too similar to the last one, overwrite it when logging.
        public static async Task<bool> IsOverwrite(string originalText, CancellationToken token = default)
        {
            string lastOriginalText = await SQLiteHistoryLogger.LoadLastSourceText(token);
            if (lastOriginalText == null)
                return false;

            int minLen = Math.Min(originalText.Length, lastOriginalText.Length);
            originalText = originalText.Substring(0, minLen);
            lastOriginalText = lastOriginalText.Substring(0, minLen);

            double similarity = TextUtil.Similarity(originalText, lastOriginalText);
            return similarity > TextUtil.SIM_THRESHOLD;
        }
    }

    internal sealed class LiveCaptionsRestartGuard
    {
        private static readonly int[] BackoffDelaysMs = [2000, 5000, 10000, 60000];
        private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
        private readonly object _sync = new();
        private readonly Queue<DateTime> _recentFailures = new();
        private bool _isTripped;

        /// <summary>True while only the user can fix the problem, so automatic retries would be pointless.</summary>
        public bool IsTripped
        {
            get
            {
                lock (_sync)
                    return _isTripped;
            }
        }

        public int RecordFailureAndGetDelayMs(DateTime nowUtc)
        {
            lock (_sync)
            {
                while (_recentFailures.Count > 0 && nowUtc - _recentFailures.Peek() > Window)
                    _recentFailures.Dequeue();

                _recentFailures.Enqueue(nowUtc);
                int idx = Math.Min(_recentFailures.Count - 1, BackoffDelaysMs.Length - 1);
                return BackoffDelaysMs[idx];
            }
        }

        public void Trip()
        {
            lock (_sync)
                _isTripped = true;
        }

        public void Reset()
        {
            lock (_sync)
            {
                _recentFailures.Clear();
                _isTripped = false;
            }
        }
    }
}
