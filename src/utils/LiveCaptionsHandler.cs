using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using Microsoft.Win32;

using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.utils
{
    public sealed record CaptionLanguageOption(string Tag, string Label);

    public sealed record ProvisionedSpeechPackage(string Tag, string PackageFamilyName, string ManifestPath);

    public sealed class LiveCaptionsNotReadyException(LiveCaptionsIssue issue)
        : Exception(LiveCaptionsHandler.DescribeIssue(issue))
    {
        public LiveCaptionsIssue Issue { get; } = issue;
    }

    public static class LiveCaptionsHandler
    {
        public static readonly string PROCESS_NAME = "LiveCaptions";

        // shortcut: relies on Windows 11 LiveCaptions registry key and AppModel speech package naming, update if Windows changes them.
        private const string LiveCaptionsUiRegPath = @"Software\Microsoft\LiveCaptions\UI";
        private const string CaptionLanguageRegValue = "CaptionLanguage";
        private const string UserConsentRegValue = "HasUserConsented";
        private const string AudioCaptureModeRegValue = "AudioCaptureMode";
        private const string AppModelPackagesRegPath =
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
        private static readonly string[] AllUserStoreRegPaths =
        [
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore\Applications",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore\Staged"
        ];
        private const string SpeechPackagePrefix = "MicrosoftWindows.Speech.";
        private static readonly Regex LanguageTagRegex = new(@"^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$", RegexOptions.Compiled);

        private static AutomationElement? captionsTextBlock = null;
        private static long lastLookupTickMs = 0;

        public static AutomationElement LaunchLiveCaptions()
        {
            captionsTextBlock = null;
            KillAllProcessesByPName(PROCESS_NAME);

            using Process? process = StartLiveCaptionsProcess();
            var sw = Stopwatch.StartNew();

            // Intercept HWND via EnumWindows (~120ms, before IsWindowVisible turns true) to prevent visible startup flash.
            nint hWnd = nint.Zero;
            while (sw.ElapsedMilliseconds < 10000)
            {
                hWnd = FindLiveCaptionsWindowHandle();
                if (hWnd != nint.Zero)
                {
                    HideWindowHandle(hWnd, updateGraceAnchor: true);
                    break;
                }

                // Allow time for Windows 11 AppModel/broker handoff when the initial stub exits immediately.
                if (sw.ElapsedMilliseconds >= 2000 && process.HasExited && !HasRunningLiveCaptionsProcess())
                    break;

                Thread.Sleep(10);
            }

            if (hWnd != nint.Zero)
            {
                // Keep enforcing off-screen + 0-alpha briefly while WinUI finishes layout & first ShowWindow (~450ms).
                var settleSw = Stopwatch.StartNew();
                while (settleSw.ElapsedMilliseconds < 500)
                {
                    HideWindowHandle(hWnd, updateGraceAnchor: true);
                    if (WindowsAPI.IsWindowVisible(hWnd) && settleSw.ElapsedMilliseconds >= 200)
                        break;
                    Thread.Sleep(15);
                }

                try
                {
                    var fromHandle = AutomationElement.FromHandle(hWnd);
                    if (fromHandle != null)
                        return fromHandle;
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException or ArgumentException)
                {
                    AppError.LogThrottled("LaunchLiveCaptions.FromHandle", ex.Message, ex, cooldownSeconds: 15);
                }
            }

            for (int attemptCount = 0; attemptCount < 60; attemptCount++)
            {
                try
                {
                    var window = FindLiveCaptionsWindow();
                    if (window != null)
                    {
                        HideLiveCaptions(window);
                        return window;
                    }
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException)
                {
                }

                Thread.Sleep(50);
            }

            throw new TimeoutException(
                AppError.Localize("Loc.Error.LiveCaptionsTimeout",
                    "Windows LiveCaptions did not respond in time."));
        }

        private static nint FindLiveCaptionsWindowHandle()
        {
            nint found = nint.Zero;
            var className = new StringBuilder(64);
            WindowsAPI.EnumWindows((h, _) =>
            {
                className.Clear();
                if (WindowsAPI.GetClassName(h, className, className.Capacity) > 0 &&
                    string.Equals(className.ToString(), "LiveCaptionsDesktopWindow", StringComparison.Ordinal))
                {
                    found = h;
                    return false;
                }
                return true;
            }, nint.Zero);
            return found;
        }

        private static bool HasRunningLiveCaptionsProcess()
        {
            var processes = Process.GetProcessesByName(PROCESS_NAME);
            bool any = processes.Length > 0;
            foreach (var p in processes)
                p.Dispose();
            return any;
        }

        private static Process StartLiveCaptionsProcess()
        {
            Process? process;
            try
            {
                process = Process.Start(PROCESS_NAME);
            }
            catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
            {
                throw new FileNotFoundException(
                    AppError.Localize("Loc.Error.LiveCaptionsNotFound",
                        "Windows LiveCaptions could not be started. Windows 11 (22H2+) Live Captions is required."),
                    ex);
            }

            if (process == null)
            {
                throw new InvalidOperationException(
                    AppError.Localize("Loc.Error.LiveCaptionsNotFound",
                        "Windows LiveCaptions could not be started."));
            }

            return process;
        }

        public static void KillLiveCaptions(AutomationElement? window)
        {
            if (window == null)
                return;

            try
            {
                nint hWnd = new nint((long)window.Current.NativeWindowHandle);
                WindowsAPI.GetWindowThreadProcessId(hWnd, out int processId);
                if (processId <= 0)
                    return;

                using var process = Process.GetProcessById(processId);
                process.Kill();
                process.WaitForExit(3000);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or ArgumentException or InvalidOperationException or Win32Exception)
            {
                AppError.Log("KillLiveCaptions", ex);
            }
        }

        private const int HiddenExStyleMask =
            WindowsAPI.WS_EX_TOOLWINDOW | WindowsAPI.WS_EX_TRANSPARENT | WindowsAPI.WS_EX_NOACTIVATE;
        private const int OffScreenCoord = -32000;
        private const int OffScreenThreshold = -10000;

        private static volatile bool shouldKeepHidden = true;
        private static long lastHideAppliedTickMs = 0;
        private static long lastHideCheckTickMs = 0;
        private static RECT? lastVisibleRect = null;

        public static void HideLiveCaptions(AutomationElement? window) =>
            HideLiveCaptionsCore(window, updateGraceAnchor: true);

        private static void HideLiveCaptionsCore(AutomationElement? window, bool updateGraceAnchor)
        {
            if (window == null)
                return;

            try
            {
                nint hWnd = new nint((long)window.Current.NativeWindowHandle);
                HideWindowHandle(hWnd, updateGraceAnchor);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
            {
                AppError.LogThrottled("LiveCaptionsHandler.Hide", ex.Message, ex, cooldownSeconds: 15);
            }
        }

        private static void HideWindowHandle(nint hWnd, bool updateGraceAnchor)
        {
            if (hWnd == nint.Zero)
                return;

            shouldKeepHidden = true;
            if (WindowsAPI.GetWindowRect(hWnd, out RECT rect) &&
                rect.Left > OffScreenThreshold && rect.Top > OffScreenThreshold &&
                (rect.Right - rect.Left) >= 150 && (rect.Bottom - rect.Top) >= 60)
            {
                lastVisibleRect = rect;
            }

            int exStyle = WindowsAPI.GetWindowLong(hWnd, WindowsAPI.GWL_EXSTYLE);

            // Never call SW_MINIMIZE: on Windows 11 24H2/25H2 WinUI 3 LiveCaptions crashes in CoreMessaging.dll (0xc000027b)
            // when speech updates a minimized 0x0 XAML Island surface. Move off-screen at full size + 0-alpha click-through.
            WindowsAPI.SetWindowLong(hWnd, WindowsAPI.GWL_EXSTYLE, exStyle | HiddenExStyleMask | WindowsAPI.WS_EX_LAYERED);
            WindowsAPI.SetLayeredWindowAttributes(hWnd, 0, 0, WindowsAPI.LWA_ALPHA);
            WindowsAPI.SetWindowPos(
                hWnd,
                nint.Zero,
                OffScreenCoord,
                OffScreenCoord,
                0,
                0,
                WindowsAPI.SWP_NOSIZE | WindowsAPI.SWP_NOZORDER | WindowsAPI.SWP_NOACTIVATE);
            if (updateGraceAnchor)
                lastHideAppliedTickMs = Environment.TickCount64;
        }

        public static void RestoreLiveCaptions(AutomationElement? window)
        {
            if (window == null)
                return;

            shouldKeepHidden = false;
            try
            {
                nint hWnd = new nint((long)window.Current.NativeWindowHandle);
                int exStyle = WindowsAPI.GetWindowLong(hWnd, WindowsAPI.GWL_EXSTYLE);

                WindowsAPI.SetLayeredWindowAttributes(hWnd, 0, 255, WindowsAPI.LWA_ALPHA);
                WindowsAPI.SetWindowLong(hWnd, WindowsAPI.GWL_EXSTYLE, exStyle & ~HiddenExStyleMask);

                if (WindowsAPI.GetWindowRect(hWnd, out RECT cur))
                {
                    int w = cur.Right - cur.Left;
                    int h = cur.Bottom - cur.Top;
                    bool offScreen = cur.Left <= OffScreenThreshold || cur.Top <= OffScreenThreshold;
                    bool tooSmall = w < 150 || h < 60;
                    if (offScreen || tooSmall)
                    {
                        int restoreX = lastVisibleRect is { Left: > OffScreenThreshold } r ? r.Left : 300;
                        int restoreY = lastVisibleRect is { Top: > OffScreenThreshold } r2 ? r2.Top : 100;
                        if (tooSmall)
                            WindowsAPI.MoveWindow(hWnd, restoreX, restoreY, 600, 200, true);
                        else
                            WindowsAPI.SetWindowPos(
                                hWnd, nint.Zero, restoreX, restoreY, 0, 0,
                                WindowsAPI.SWP_NOSIZE | WindowsAPI.SWP_NOZORDER | WindowsAPI.SWP_SHOWWINDOW);
                    }
                }

                WindowsAPI.ShowWindow(hWnd, WindowsAPI.SW_RESTORE);
                WindowsAPI.SetForegroundWindow(hWnd);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
            {
                AppError.LogThrottled("LiveCaptionsHandler.Restore", ex.Message, ex, cooldownSeconds: 15);
            }
        }

        /// <summary>
        /// Windows 11 LiveCaptions asynchronously resets LWA_ALPHA back to ~234 (and/or repositions) during startup
        /// and UI refreshes. Cheaply re-applies hide if user has not explicitly shown the window.
        /// </summary>
        public static void EnsureHiddenIfRequested(AutomationElement? window)
        {
            if (!shouldKeepHidden || window == null)
                return;

            long now = Environment.TickCount64;
            bool inStartupGrace = now - lastHideAppliedTickMs < 4000;
            long minInterval = inStartupGrace ? 80 : 400;
            if (now - lastHideCheckTickMs < minInterval)
                return;
            lastHideCheckTickMs = now;

            try
            {
                nint hWnd = new nint((long)window.Current.NativeWindowHandle);
                bool isOffScreen = WindowsAPI.GetWindowRect(hWnd, out RECT rect) &&
                                   (rect.Left <= OffScreenThreshold || rect.Top <= OffScreenThreshold);
                bool isZeroAlpha = WindowsAPI.GetLayeredWindowAttributes(hWnd, out _, out byte alpha, out uint flags) &&
                                   (flags & WindowsAPI.LWA_ALPHA) != 0 &&
                                   alpha == 0;

                if ((!isOffScreen && !isZeroAlpha) || (inStartupGrace && (!isOffScreen || !isZeroAlpha)))
                    HideLiveCaptionsCore(window, updateGraceAnchor: false);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
            {
                AppError.LogThrottled("LiveCaptionsHandler.EnsureHidden", ex.Message, ex, cooldownSeconds: 15);
            }
        }

        public static bool IsLiveCaptionsHidden(AutomationElement? window)
        {
            if (window == null)
                return true;

            try
            {
                nint hWnd = new nint((long)window.Current.NativeWindowHandle);
                int exStyle = WindowsAPI.GetWindowLong(hWnd, WindowsAPI.GWL_EXSTYLE);
                bool hasStyle = (exStyle & (WindowsAPI.WS_EX_TOOLWINDOW | WindowsAPI.WS_EX_TRANSPARENT)) ==
                                (WindowsAPI.WS_EX_TOOLWINDOW | WindowsAPI.WS_EX_TRANSPARENT);
                if (!hasStyle)
                    return false;

                bool isOffScreen = WindowsAPI.GetWindowRect(hWnd, out RECT rect) &&
                                   (rect.Left <= OffScreenThreshold || rect.Top <= OffScreenThreshold);
                if (isOffScreen)
                    return true;

                return WindowsAPI.GetLayeredWindowAttributes(hWnd, out _, out byte alpha, out uint flags) &&
                       (flags & WindowsAPI.LWA_ALPHA) != 0 &&
                       alpha == 0;
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
            {
                AppError.LogThrottled("LiveCaptionsHandler.IsHidden", ex.Message, ex, cooldownSeconds: 15);
                return true;
            }
        }

        public static string GetCaptions(AutomationElement window)
        {
            if (captionsTextBlock == null)
            {
                // Throttle expensive UIA tree walks while LiveCaptions is idle/initializing.
                long now = Environment.TickCount64;
                if (now - lastLookupTickMs < 250)
                    return string.Empty;
                lastLookupTickMs = now;
                captionsTextBlock = FindElementByAId(window, "CaptionsTextBlock");
            }
            try
            {
                return captionsTextBlock?.Current.Name ?? string.Empty;
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException)
            {
                captionsTextBlock = null;
                lastLookupTickMs = 0;
                throw;
            }
        }

        private static AutomationElement? FindLiveCaptionsWindow()
        {
            var condition = new PropertyCondition(
                AutomationElement.ClassNameProperty, "LiveCaptionsDesktopWindow");
            return AutomationElement.RootElement.FindFirst(TreeScope.Children, condition);
        }

        public static AutomationElement? FindElementByAId(
            AutomationElement window, string automationId, CancellationToken token = default)
        {
            try
            {
                PropertyCondition condition = new PropertyCondition(
                    AutomationElement.AutomationIdProperty, automationId);
                return window.FindFirst(TreeScope.Descendants, condition);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (NullReferenceException)
            {
                return null;
            }
        }

        public static bool ClickSettingsButton(AutomationElement window)
        {
            var settingsButton = FindElementByAId(window, "SettingsButton");
            if (settingsButton != null)
            {
                var invokePattern = settingsButton.GetCurrentPattern(InvokePattern.Pattern) as InvokePattern;
                if (invokePattern != null)
                {
                    invokePattern.Invoke();
                    return true;
                }
            }
            return false;
        }

        public static string GetCurrentCaptionLanguage()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(LiveCaptionsUiRegPath);
                return key?.GetValue(CaptionLanguageRegValue) as string ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        public static void SetCaptionLanguage(string languageTag)
        {
            if (string.IsNullOrWhiteSpace(languageTag) || !LanguageTagRegex.IsMatch(languageTag))
                throw new ArgumentException($"Invalid LiveCaptions language tag: '{languageTag}'.", nameof(languageTag));

            using var key = Registry.CurrentUser.CreateSubKey(LiveCaptionsUiRegPath)
                            ?? throw new InvalidOperationException("Unable to open Windows LiveCaptions registry key.");
            key.SetValue(CaptionLanguageRegValue, languageTag, RegistryValueKind.String);
        }

        private static int? ReadUiDword(string valueName)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(LiveCaptionsUiRegPath);
                return key?.GetValue(valueName) as int?;
            }
            catch
            {
                return null;
            }
        }

        public static bool HasUserConsent() => ReadUiDword(UserConsentRegValue) == 1;

        public static LiveCaptionsAudioSource GetCurrentAudioSource() =>
            ReadUiDword(AudioCaptureModeRegValue) is int mode and >= 1 and <= 3
                ? (LiveCaptionsAudioSource)mode
                : LiveCaptionsAudioSource.SystemAudio;

        /// <summary>
        /// Writes everything LiveCaptions would otherwise ask for, so it opens straight on its caption page.
        /// Only call after the user has given consent.
        /// </summary>
        public static void ApplyLaunchSettings(string languageTag, LiveCaptionsAudioSource audioSource)
        {
            string windowsLanguage = GetCurrentCaptionLanguage();
            int? windowsConsent = ReadUiDword(UserConsentRegValue);
            var audio = ResolveAudioSource(audioSource, GetCurrentAudioSource());

            SetCaptionLanguage(languageTag);
            using (var key = Registry.CurrentUser.CreateSubKey(LiveCaptionsUiRegPath))
            {
                key.SetValue(UserConsentRegValue, 1, RegistryValueKind.DWord);
                key.SetValue(AudioCaptureModeRegValue, (int)audio, RegistryValueKind.DWord);
            }

            // Shows from the log alone whether this device forgets its LiveCaptions setup between runs.
            AppError.LogInfo("LiveCaptions.Prepare",
                $"Windows had consent={windowsConsent?.ToString() ?? "none"}, language={(windowsLanguage.Length > 0 ? windowsLanguage : "none")}; " +
                $"using language={languageTag}, audio={audio}");
        }

        internal static LiveCaptionsAudioSource ResolveAudioSource(
            LiveCaptionsAudioSource chosen, LiveCaptionsAudioSource windowsCurrent) =>
            chosen == LiveCaptionsAudioSource.WindowsDefault ? windowsCurrent : chosen;

        public static string DescribeIssue(LiveCaptionsIssue issue) => issue switch
        {
            LiveCaptionsIssue.Consent => AppError.Localize("Loc.LiveCaptions.IssueConsent",
                "Permission to process voice on this device is still needed."),
            LiveCaptionsIssue.SpeechPack => AppError.Localize("Loc.SpeechPack.MissingAlert",
                "No Windows LiveCaptions speech pack is installed. Click '+' in Settings to install language packs."),
            LiveCaptionsIssue.AudioSource => AppError.Localize("Loc.LiveCaptions.IssueAudioSource",
                "No audio source found. Connect a microphone or change the audio source in Settings."),
            _ => AppError.Localize("Loc.LiveCaptions.IssueLaunch",
                "Not ready yet, retrying automatically. If the audio source includes the microphone, try PC audio.")
        };

        internal static bool TryExtractSpeechLanguageTag(string? packageName, out string tag)
        {
            tag = string.Empty;
            if (string.IsNullOrWhiteSpace(packageName) ||
                !packageName.StartsWith(SpeechPackagePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string rest = packageName.Substring(SpeechPackagePrefix.Length);
            int dotIndex = rest.IndexOf('.');
            string candidate = dotIndex > 0 ? rest.Substring(0, dotIndex) : rest;
            if (!LanguageTagRegex.IsMatch(candidate))
                return false;

            tag = candidate;
            return true;
        }

        internal static bool TryExtractPackageFamilyName(string? packageFullName, out string familyName)
        {
            familyName = string.Empty;
            if (string.IsNullOrWhiteSpace(packageFullName))
                return false;

            int firstUnderscore = packageFullName.IndexOf('_');
            int lastDoubleUnderscore = packageFullName.LastIndexOf("__", StringComparison.Ordinal);
            if (firstUnderscore <= 0 || lastDoubleUnderscore <= firstUnderscore)
                return false;

            string name = packageFullName.Substring(0, firstUnderscore);
            string publisherId = packageFullName.Substring(lastDoubleUnderscore + 2);
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(publisherId))
                return false;

            familyName = $"{name}_{publisherId}";
            return true;
        }

        public static List<CaptionLanguageOption> GetInstalledCaptionLanguages()
        {
            var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using var packagesKey = Registry.CurrentUser.OpenSubKey(AppModelPackagesRegPath);
                if (packagesKey != null)
                {
                    foreach (string name in packagesKey.GetSubKeyNames())
                    {
                        if (TryExtractSpeechLanguageTag(name, out string tag))
                            tags.Add(tag);
                    }
                }
            }
            catch (Exception ex)
            {
                AppError.Log("GetInstalledCaptionLanguages", ex);
            }

            // Do not blindly include HKCU CaptionLanguage registry value: on Windows 11 IoT or fresh profiles
            // CaptionLanguage may exist even when no MicrosoftWindows.Speech.* package is actually installed.
            return tags
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .Select(t => new CaptionLanguageOption(t, LocalizationManager.FormatLanguageLabel(t)))
                .ToList();
        }

        public static List<ProvisionedSpeechPackage> GetProvisionedSpeechPackages()
        {
            var byTag = new Dictionary<string, ProvisionedSpeechPackage>(StringComparer.OrdinalIgnoreCase);
            foreach (string regPath in AllUserStoreRegPaths)
            {
                try
                {
                    using var storeKey = Registry.LocalMachine.OpenSubKey(regPath);
                    if (storeKey == null)
                        continue;

                    foreach (string fullName in storeKey.GetSubKeyNames())
                    {
                        if (!TryExtractSpeechLanguageTag(fullName, out string tag) ||
                            !TryExtractPackageFamilyName(fullName, out string familyName))
                        {
                            continue;
                        }

                        string manifestPath = string.Empty;
                        try
                        {
                            using var pkgKey = storeKey.OpenSubKey(fullName);
                            manifestPath = pkgKey?.GetValue("Path") as string ?? string.Empty;
                        }
                        catch
                        {
                        }

                        if (!byTag.ContainsKey(tag) ||
                            (string.IsNullOrEmpty(byTag[tag].ManifestPath) && !string.IsNullOrEmpty(manifestPath)))
                        {
                            byTag[tag] = new ProvisionedSpeechPackage(tag, familyName, manifestPath);
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppError.LogThrottled("GetProvisionedSpeechPackages", ex.Message, ex, cooldownSeconds: 30);
                }
            }

            return byTag.Values
                .OrderBy(p => p.Tag, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static List<ProvisionedSpeechPackage> GetUnregisteredProvisionedSpeechPackages()
        {
            var installed = GetInstalledCaptionLanguages()
                .Select(o => o.Tag)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            return GetProvisionedSpeechPackages()
                .Where(p => !installed.Contains(p.Tag))
                .ToList();
        }

        /// <summary>
        /// Waits until LiveCaptions can actually caption, or reports which of its pages is waiting for the user.
        /// </summary>
        public static LiveCaptionsIssue WaitUntilReady(AutomationElement window, int timeoutMs = 15000)
        {
            var sw = Stopwatch.StartNew();
            var pending = LiveCaptionsIssue.None;
            long pendingSinceMs = 0;
            long respondedAtMs = -1;

            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                var seen = LiveCaptionsIssue.None;
                try
                {
                    // shortcut: relies on Windows 11 LiveCaptions UIA AutomationIds, update if Windows renames them.
                    if (FindElementByAId(window, "CaptionsTextBlock") != null ||
                        FindElementByAId(window, "ReadyToCaptionTextBlock") != null)
                        return LiveCaptionsIssue.None;

                    if (FindElementByAId(window, "NoAudioSourceMessageTextBlock") != null ||
                        FindElementByAId(window, "AudioDeviceErrorTextBlock") != null)
                        seen = LiveCaptionsIssue.AudioSource;
                    else if (FindElementByAId(window, "DownloadButton") != null)
                        seen = LiveCaptionsIssue.SpeechPack;
                    else if ((FindElementByAId(window, "AgreeButton") ?? FindElementByAId(window, "ContinueButton")) is { } confirmButton)
                    {
                        // Consent and language were settled in this app before launch, so only repeat those answers here.
                        if (confirmButton.Current.IsEnabled &&
                            confirmButton.TryGetCurrentPattern(InvokePattern.Pattern, out object pattern))
                            ((InvokePattern)pattern).Invoke();
                    }
                    else if (respondedAtMs < 0 && FindElementByAId(window, "SettingsButton") != null)
                        respondedAtMs = sw.ElapsedMilliseconds;
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
                {
                    // UIA fails briefly while LiveCaptions switches pages; keep trying until the timeout.
                }

                // Pages can flash by during startup, so only trust one that stays.
                if (seen != pending)
                {
                    pending = seen;
                    pendingSinceMs = sw.ElapsedMilliseconds;
                }
                else if (seen != LiveCaptionsIssue.None && sw.ElapsedMilliseconds - pendingSinceMs >= 1500)
                    return seen;

                // A page we do not know (e.g. another Windows build) is not proof of failure: carry on as before.
                if (respondedAtMs >= 0 && seen == LiveCaptionsIssue.None && sw.ElapsedMilliseconds - respondedAtMs >= 4000)
                {
                    AppError.LogWarn("LiveCaptions.WaitUntilReady", "Unrecognized LiveCaptions page; continuing.");
                    return LiveCaptionsIssue.None;
                }

                Thread.Sleep(150);
            }

            return pending == LiveCaptionsIssue.None ? LiveCaptionsIssue.Launch : pending;
        }

        public static void KillAllLiveCaptions()
        {
            try
            {
                KillAllProcessesByPName(PROCESS_NAME);
            }
            catch (Exception ex)
            {
                AppError.Log("KillAllLiveCaptions", ex);
            }
        }

        private static void KillAllProcessesByPName(string processName)
        {
            var processes = Process.GetProcessesByName(processName);
            foreach (Process process in processes)
            {
                using (process)
                {
                    try
                    {
                        process.Kill();
                        process.WaitForExit(3000);
                    }
                    catch (InvalidOperationException)
                    {
                        // Process already exited.
                    }
                    catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
                    {
                        throw new UnauthorizedAccessException(
                            AppError.Localize("Loc.Error.LiveCaptionsAccessDenied",
                                "Cannot close existing Windows LiveCaptions (Access Denied). Please end LiveCaptions in Task Manager and try again."),
                            ex);
                    }
                }
            }
        }
    }
}
