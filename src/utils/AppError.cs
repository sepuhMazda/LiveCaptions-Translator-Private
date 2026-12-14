using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

namespace LiveCaptionsTranslator.utils
{
    /// <summary>Centralized logging and user-facing error formatting for operator/startup dialogs.</summary>
    public static class AppError
    {
        private static readonly object _logLock = new();

        public static string Localize(string key, string fallback) =>
            Application.Current?.TryFindResource(key) as string ?? fallback;

        public static Exception Unwrap(Exception ex)
        {
            while (ex.InnerException != null &&
                   ex is TypeInitializationException or AggregateException or TargetInvocationException)
            {
                ex = ex.InnerException;
            }
            return ex;
        }

        public static string FormatUserMessage(Exception ex)
        {
            var root = Unwrap(ex);

            if (root is Win32Exception w32 && w32.NativeErrorCode == 5)
            {
                return Localize("Loc.Error.LiveCaptionsAccessDenied",
                    "Access denied while controlling Windows LiveCaptions. Please close old LiveCaptions processes in Task Manager and try again.");
            }
            if (root is COMException com)
            {
                return $"Windows UI Automation error (0x{com.HResult:X8}): {com.Message}";
            }
            return root.Message;
        }

        public static string Log(string context, Exception ex)
        {
            var root = Unwrap(ex);
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{context}] {root.GetType().FullName}: {root.Message}{Environment.NewLine}{ex}{Environment.NewLine}{new string('-', 60)}{Environment.NewLine}";

            lock (_logLock)
            {
                foreach (string candidate in new[]
                {
                    Path.Combine(AppContext.BaseDirectory, "error.log"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "LiveCaptionsTranslator", "error.log")
                })
                {
                    try
                    {
                        string? dir = Path.GetDirectoryName(candidate);
                        if (!string.IsNullOrEmpty(dir))
                            Directory.CreateDirectory(dir);
                        File.AppendAllText(candidate, entry);
                        return candidate;
                    }
                    catch
                    {
                        // Fall through to LocalAppData if app directory is read-only.
                    }
                }
            }
            return string.Empty;
        }

        public static void NotifyOperator(string context, Exception ex, bool showSnackbar = false)
        {
            Log(context, ex);
            string userMsg = FormatUserMessage(ex);
            if (Translator.Caption != null)
                Translator.Caption.OperatorAlertMessage = $"[ERROR] {userMsg}";

            if (showSnackbar)
            {
                string title = Localize("Loc.Error.Title", "LiveCaptions Translator — Error");
                SnackbarHost.Show(title, userMsg, SnackbarType.Error, timeout: 5, closeButton: true);
            }
        }

        public static void ShowMessage(string message, string? logPath = null, MessageBoxImage icon = MessageBoxImage.Error)
        {
            string title = Localize("Loc.Error.Title", "LiveCaptions Translator — Error");
            string body = string.IsNullOrEmpty(logPath)
                ? message
                : $"{message}\n\n{Localize("Loc.Error.LogHint", "Error details saved to:")}\n{logPath}";
            MessageBox.Show(body, title, MessageBoxButton.OK, icon);
        }

        public static void ShowFatal(string context, Exception ex)
        {
            string logPath = Log(context, ex);
            ShowMessage(FormatUserMessage(ex), logPath, MessageBoxImage.Error);
        }
    }
}
