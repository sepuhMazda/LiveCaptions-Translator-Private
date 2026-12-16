using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;

namespace LiveCaptionsTranslator.utils
{
    /// <summary>Centralized diagnostic logging (with size rotation &amp; runtime breadcrumbs) and user-facing error formatting.</summary>
    public static class AppError
    {
        public const long MaxLogBytes = 2 * 1024 * 1024; // Rotate error.log -> error.prev.log at 2 MB.

        private static readonly object _logLock = new();
        private static readonly Dictionary<string, (long LastTickMs, int Suppressed)> _throttleMap = new(StringComparer.Ordinal);
        private static readonly string AppVersion =
            Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.9.0";

        /// <summary>
        /// Real directory containing the executable. Under PublishSingleFile + self-extract,
        /// AppContext.BaseDirectory points to a per-build %TEMP%\.net hash folder, losing settings/DB/logs across updates.
        /// </summary>
        public static string GetAppDirectory()
        {
            string? procPath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(procPath))
            {
                string fileName = Path.GetFileName(procPath);
                if (!fileName.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) &&
                    !fileName.StartsWith("testhost", StringComparison.OrdinalIgnoreCase))
                {
                    string? dir = Path.GetDirectoryName(procPath);
                    if (!string.IsNullOrEmpty(dir))
                        return dir;
                }
            }
            return AppContext.BaseDirectory;
        }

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

        public static string BuildRuntimeSnapshot()
        {
            try
            {
                var s = Translator.Setting;
                if (s == null)
                    return $"v{AppVersion} | init";

                string mode = s.TwoWay.Enabled
                    ? "2-Way"
                    : (Translator.IsOneWaySttFallbackActive ? "1-Way(Whisper)" : "1-Way");
                string dir = s.TwoWay.Enabled ? "<->" : (s.OneWayReversed ? "<-" : "->");
                string pair = $"{s.TwoWay.LanguageA} {dir} {s.TwoWay.LanguageB}";
                return $"v{AppVersion} | {mode} ({pair}) | API={s.ApiName} | STT={s.TwoWay.EngineProvider}";
            }
            catch
            {
                return $"v{AppVersion}";
            }
        }

        public static string Log(string context, Exception ex)
        {
            var root = Unwrap(ex);
            string snapshot = BuildRuntimeSnapshot();
            string entry =
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [ERROR] [{context}] ({snapshot}){Environment.NewLine}" +
                $"{root.GetType().FullName}: {root.Message}{Environment.NewLine}" +
                $"{ex}{Environment.NewLine}" +
                $"{new string('-', 60)}{Environment.NewLine}";
            return WriteLogEntry(entry);
        }

        public static string LogInfo(string context, string message) =>
            LogEvent("INFO", context, message);

        public static string LogWarn(string context, string message) =>
            LogEvent("WARN", context, message);

        public static string LogEvent(string level, string context, string message)
        {
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] [{context}] {message}{Environment.NewLine}";
            return WriteLogEntry(entry);
        }

        public static void LogThrottled(string context, string message, Exception? ex = null, int cooldownSeconds = 10)
        {
            string key = $"{context}|{message}";
            long now = Environment.TickCount64;
            int suppressedBefore = 0;

            lock (_logLock)
            {
                if (_throttleMap.TryGetValue(key, out var prev) &&
                    now - prev.LastTickMs < cooldownSeconds * 1000L)
                {
                    _throttleMap[key] = (prev.LastTickMs, prev.Suppressed + 1);
                    return;
                }

                if (_throttleMap.TryGetValue(key, out var expired))
                    suppressedBefore = expired.Suppressed;

                if (_throttleMap.Count > 64)
                    _throttleMap.Clear();
                _throttleMap[key] = (now, 0);
            }

            string suffix = suppressedBefore > 0 ? $" (+{suppressedBefore} identical repeats suppressed)" : string.Empty;
            if (ex != null)
                Log($"{context}{suffix}", ex);
            else
                LogEvent("ERROR", context, $"{message}{suffix} ({BuildRuntimeSnapshot()})");
        }

        private static string WriteLogEntry(string entry)
        {
            lock (_logLock)
            {
                foreach (string candidate in new[]
                {
                    Path.Combine(GetAppDirectory(), "error.log"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "LiveCaptionsTranslator", "error.log")
                })
                {
                    try
                    {
                        return AppendToLogPath(candidate, entry, MaxLogBytes);
                    }
                    catch
                    {
                        // Fall through to LocalAppData if app directory is read-only.
                    }
                }
            }
            return string.Empty;
        }

        internal static string AppendToLogPath(string logPath, string entry, long maxBytes = MaxLogBytes)
        {
            string? dir = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            if (maxBytes > 0 && File.Exists(logPath) && new FileInfo(logPath).Length >= maxBytes)
            {
                string prevPath = Path.Combine(
                    dir ?? string.Empty,
                    Path.GetFileNameWithoutExtension(logPath) + ".prev" + Path.GetExtension(logPath));
                File.Move(logPath, prevPath, overwrite: true);
            }

            File.AppendAllText(logPath, entry);
            return logPath;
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
