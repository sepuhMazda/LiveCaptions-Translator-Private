using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using Microsoft.Win32;

using LiveCaptionsTranslator.apis;

namespace LiveCaptionsTranslator.utils
{
    public sealed record CaptionLanguageOption(string Tag, string Label);

    public static class LiveCaptionsHandler
    {
        public static readonly string PROCESS_NAME = "LiveCaptions";

        // shortcut: relies on Windows 11 LiveCaptions registry key and AppModel speech package naming, update if Windows changes them.
        private const string LiveCaptionsUiRegPath = @"Software\Microsoft\LiveCaptions\UI";
        private const string CaptionLanguageRegValue = "CaptionLanguage";
        private const string AppModelPackagesRegPath =
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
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

        public static void PrintAllElementsAId(AutomationElement window)
        {
            var treeWalker = TreeWalker.RawViewWalker;
            var stack = new Stack<AutomationElement>();
            stack.Push(window);

            while (stack.Count > 0)
            {
                var element = stack.Pop();
                if (!string.IsNullOrEmpty(element.Current.AutomationId))
                    Console.WriteLine(element.Current.AutomationId);

                var child = treeWalker.GetFirstChild(element);
                while (child != null)
                {
                    stack.Push(child);
                    child = treeWalker.GetNextSibling(child);
                }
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
                        if (!name.StartsWith(SpeechPackagePrefix, StringComparison.OrdinalIgnoreCase))
                            continue;

                        string rest = name.Substring(SpeechPackagePrefix.Length);
                        int dotIndex = rest.IndexOf('.');
                        string tag = dotIndex > 0 ? rest.Substring(0, dotIndex) : rest;
                        if (LanguageTagRegex.IsMatch(tag))
                            tags.Add(tag);
                    }
                }
            }
            catch (Exception ex)
            {
                AppError.Log("GetInstalledCaptionLanguages", ex);
            }

            string current = GetCurrentCaptionLanguage();
            if (!string.IsNullOrWhiteSpace(current) && LanguageTagRegex.IsMatch(current))
                tags.Add(current);

            return tags
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .Select(t => new CaptionLanguageOption(t, FormatLanguageLabel(t)))
                .ToList();
        }

        public static bool TryDismissContinuePrompt(AutomationElement? window, int timeoutMs = 1500)
        {
            if (window == null)
                return false;

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    if (FindElementByAId(window, "CaptionsTextBlock") != null ||
                        FindElementByAId(window, "ReadyToCaptionTextBlock") != null)
                        return false;

                    // shortcut: relies on Windows 11 LiveCaptions UIA AutomationId "ContinueButton", update if Windows renames it.
                    var continueButton = FindElementByAId(window, "ContinueButton");
                    if (continueButton != null && continueButton.Current.IsEnabled &&
                        continueButton.TryGetCurrentPattern(InvokePattern.Pattern, out object patternObj) &&
                        patternObj is InvokePattern invokePattern)
                    {
                        invokePattern.Invoke();
                        Thread.Sleep(250);
                        return true;
                    }
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
                {
                    return false;
                }

                Thread.Sleep(150);
            }

            return false;
        }

        private static string FormatLanguageLabel(string tag)
        {
            try
            {
                var culture = CultureInfo.GetCultureInfo(tag);
                if (!string.IsNullOrWhiteSpace(culture.NativeName) &&
                    !string.Equals(culture.NativeName, tag, StringComparison.OrdinalIgnoreCase))
                {
                    return $"{culture.NativeName} — {tag}";
                }
            }
            catch (CultureNotFoundException)
            {
            }
            return tag;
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
