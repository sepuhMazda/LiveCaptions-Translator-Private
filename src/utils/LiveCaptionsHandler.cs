using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;

using LiveCaptionsTranslator.apis;

namespace LiveCaptionsTranslator.utils
{
    public static class LiveCaptionsHandler
    {
        public static readonly string PROCESS_NAME = "LiveCaptions";

        private static AutomationElement? captionsTextBlock = null;

        public static AutomationElement LaunchLiveCaptions()
        {
            captionsTextBlock = null;
            KillAllProcessesByPName(PROCESS_NAME);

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

            AutomationElement? window = null;
            for (int attemptCount = 0; attemptCount < 200; attemptCount++)
            {
                if (process.HasExited)
                    break;

                try
                {
                    window = FindWindowByPId(process.Id);
                    if (window != null && window.Current.ClassName == "LiveCaptionsDesktopWindow")
                        return window;
                }
                catch (ElementNotAvailableException)
                {
                    window = null;
                }

                Thread.Sleep(50);
            }

            throw new TimeoutException(
                AppError.Localize("Loc.Error.LiveCaptionsTimeout",
                    "Windows LiveCaptions did not respond in time."));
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

        public static void HideLiveCaptions(AutomationElement? window)
        {
            if (window == null)
                return;

            try
            {
                nint hWnd = new nint((long)window.Current.NativeWindowHandle);
                int exStyle = WindowsAPI.GetWindowLong(hWnd, WindowsAPI.GWL_EXSTYLE);

                WindowsAPI.ShowWindow(hWnd, WindowsAPI.SW_MINIMIZE);
                WindowsAPI.SetWindowLong(hWnd, WindowsAPI.GWL_EXSTYLE, exStyle | WindowsAPI.WS_EX_TOOLWINDOW);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
            {
            }
        }

        public static void RestoreLiveCaptions(AutomationElement? window)
        {
            if (window == null)
                return;

            try
            {
                nint hWnd = new nint((long)window.Current.NativeWindowHandle);
                int exStyle = WindowsAPI.GetWindowLong(hWnd, WindowsAPI.GWL_EXSTYLE);

                WindowsAPI.SetWindowLong(hWnd, WindowsAPI.GWL_EXSTYLE, exStyle & ~WindowsAPI.WS_EX_TOOLWINDOW);
                WindowsAPI.ShowWindow(hWnd, WindowsAPI.SW_RESTORE);
                WindowsAPI.SetForegroundWindow(hWnd);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
            {
            }
        }

        public static void FixLiveCaptions(AutomationElement? window)
        {
            if (window == null)
                return;

            nint hWnd = new nint((long)window.Current.NativeWindowHandle);

            RECT rect;
            if (!WindowsAPI.GetWindowRect(hWnd, out rect))
                throw new InvalidOperationException("Unable to read the Windows LiveCaptions window position.");
            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            int x = rect.Left;
            int y = rect.Top;

            bool isSuccess = true;
            if (x < 0 || y < 0 || width < 100 || height < 100)
                isSuccess = WindowsAPI.MoveWindow(hWnd, 800, 600, 600, 200, true);
            if (!isSuccess)
                throw new InvalidOperationException("Unable to reposition the Windows LiveCaptions window.");
        }

        public static string GetCaptions(AutomationElement window)
        {
            if (captionsTextBlock == null)
                captionsTextBlock = FindElementByAId(window, "CaptionsTextBlock");
            try
            {
                return captionsTextBlock?.Current.Name ?? string.Empty;
            }
            catch (ElementNotAvailableException)
            {
                captionsTextBlock = null;
                throw;
            }
        }

        private static AutomationElement FindWindowByPId(int processId)
        {
            var condition = new PropertyCondition(AutomationElement.ProcessIdProperty, processId);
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
