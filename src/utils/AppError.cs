using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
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
                if (unchecked((uint)com.HResult) == 0x88890004)
                    return "Audio device was disconnected or changed. Please check your microphone/speaker connection.";
                if (unchecked((uint)com.HResult) == 0x8889000A)
                    return "Audio device is busy in exclusive mode by another application.";
                return $"Windows UI Automation / Audio error (0x{com.HResult:X8}): {com.Message}";
            }
            if (root is TaskCanceledException or TimeoutException)
            {
                return $"Request timed out: {root.Message}";
            }
            if (root is HttpRequestException httpEx)
            {
                return httpEx.StatusCode.HasValue
                    ? $"Network/API error (HTTP {(int)httpEx.StatusCode}): {httpEx.Message}"
                    : $"Network connection failed: {httpEx.Message}";
            }
            if (root is JsonException)
            {
                return $"Invalid response/config format: {root.Message}";
            }
            if (root is UnauthorizedAccessException)
            {
                return $"Permission denied: {root.Message}";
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
