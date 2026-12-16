using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;

namespace LiveCaptionsTranslator.apis
{
    public sealed record LocalWhisperStatus(
        bool ServerInstalled,
        bool ModelInstalled,
        string ServerExecutablePath,
        string ModelFilePath,
        long TotalBytes)
    {
        public bool IsReady => ServerInstalled && ModelInstalled;
    }

    public sealed record LocalWhisperDownloadProgress(
        string Stage,
        long BytesReceived,
        long? TotalBytes)
    {
        public double Percent => TotalBytes is > 0
            ? Math.Clamp((double)BytesReceived * 100.0 / TotalBytes.Value, 0.0, 100.0)
            : 0.0;
    }

    public sealed record SttTranscriptionResult(
        string Text,
        string DetectedLanguage,
        IReadOnlyDictionary<string, double>? LanguageProbabilities = null,
        double AvgLogProb = 0.0,
        double NoSpeechProb = 0.0);

    public static class LocalWhisperManager
    {
        private static readonly HttpClient DownloadClient = new()
        {
            Timeout = TimeSpan.FromMinutes(30)
        };

        private static readonly HttpClient InferenceClient = new()
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        private static readonly SemaphoreSlim ServerGate = new(1, 1);
        private static readonly object StartupCtsLock = new();
        private static readonly Regex MultiWhitespaceRegex = new(@"\s+", RegexOptions.Compiled);
        private static CancellationTokenSource? _startupCts;
        private static Process? _serverProcess;
        private static string? _runningModelPath;
        private static int _runningPort;
        private static int _runningThreads;

        public static LocalWhisperStatus GetStatus(TwoWaySetting setting, bool includeTotalBytes = true)
        {
            string rootDir = setting.ResolveLocalWhisperDirectory();
            string serverExe = FindServerExecutable(Path.Combine(rootDir, "bin"));
            string modelPath = ResolveModelFilePath(setting, rootDir);

            bool serverOk = !string.IsNullOrEmpty(serverExe) && File.Exists(serverExe);
            bool modelOk = File.Exists(modelPath) && new FileInfo(modelPath).Length > 0;
            long totalBytes = 0;

            if (includeTotalBytes && Directory.Exists(rootDir))
            {
                try
                {
                    foreach (string file in Directory.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories))
                    {
                        try { totalBytes += new FileInfo(file).Length; } catch { }
                    }
                }
                catch
                {
                }
            }

            return new LocalWhisperStatus(serverOk, modelOk, serverExe, modelPath, totalBytes);
        }

        public static async Task DownloadAsync(
            TwoWaySetting setting,
            IProgress<LocalWhisperDownloadProgress>? progress = null,
            CancellationToken token = default)
        {
            string rootDir = setting.ResolveLocalWhisperDirectory();
            Directory.CreateDirectory(rootDir);

            string modelsDir = Path.Combine(rootDir, "models");
            Directory.CreateDirectory(modelsDir);

            var status = GetStatus(setting, includeTotalBytes: false);

            if (!status.ServerInstalled)
            {
                string configuredUrl = ValidateHttpUrl(setting.LocalWhisperServerUrl, nameof(setting.LocalWhisperServerUrl));
                string serverUrl = await ResolveServerDownloadUrlAsync(configuredUrl, token);
                string zipPath = Path.Combine(rootDir, "whisper-server.zip.part");
                try
                {
                    await DownloadFileAsync(serverUrl, zipPath, "server", progress, token);
                    InstallServerArchiveAtomically(zipPath, rootDir);
                }
                finally
                {
                    TryDeleteFile(zipPath);
                }
            }

            string modelPath = ResolveModelFilePath(setting, rootDir);
            if (!File.Exists(modelPath) || new FileInfo(modelPath).Length == 0)
            {
                string modelFileName = SanitizeFileName(setting.LocalWhisperModel);
                string baseUrl = ValidateHttpUrl(setting.LocalWhisperModelBaseUrl, nameof(setting.LocalWhisperModelBaseUrl)).TrimEnd('/');
                string modelUrl = $"{baseUrl}/{Uri.EscapeDataString(modelFileName)}";
                string partPath = modelPath + ".part";

                try
                {
                    await DownloadFileAsync(modelUrl, partPath, "model", progress, token);
                    File.Move(partPath, modelPath, overwrite: true);
                }
                catch
                {
                    TryDeleteFile(partPath);
                    throw;
                }
            }
        }

        public static void DeleteLocalEngine(TwoWaySetting setting)
        {
            StopServer();

            string rootDir = setting.ResolveLocalWhisperDirectory();
            if (Directory.Exists(rootDir))
                Directory.Delete(rootDir, recursive: true);
        }

        public static void SwitchDirectory(TwoWaySetting setting, string? newDirectory, bool moveExisting = true)
        {
            string oldDir = setting.ResolveLocalWhisperDirectory();
            string normalizedTarget = string.IsNullOrWhiteSpace(newDirectory)
                ? string.Empty
                : Path.GetFullPath(newDirectory.Trim());
            string resolvedNewDir = string.IsNullOrEmpty(normalizedTarget)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "LiveCaptionsTranslator",
                    "whisper")
                : normalizedTarget;

            if (string.Equals(oldDir, resolvedNewDir, StringComparison.OrdinalIgnoreCase))
            {
                setting.LocalWhisperDirectory = normalizedTarget;
                return;
            }

            string oldDirWithSep = oldDir.EndsWith(Path.DirectorySeparatorChar) ? oldDir : oldDir + Path.DirectorySeparatorChar;
            string newDirWithSep = resolvedNewDir.EndsWith(Path.DirectorySeparatorChar) ? resolvedNewDir : resolvedNewDir + Path.DirectorySeparatorChar;
            if (newDirWithSep.StartsWith(oldDirWithSep, StringComparison.OrdinalIgnoreCase) ||
                oldDirWithSep.StartsWith(newDirWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Target folder cannot be inside or a parent of the current Whisper folder.");
            }

            Directory.CreateDirectory(resolvedNewDir);
            string probePath = Path.Combine(resolvedNewDir, $".lct_write_test_{Guid.NewGuid():N}");
            using (File.Create(probePath, 1, FileOptions.DeleteOnClose))
            {
            }

            StopServer();

            if (moveExisting && Directory.Exists(oldDir))
            {
                CopySubdirIfExists(Path.Combine(oldDir, "bin"), Path.Combine(resolvedNewDir, "bin"));
                CopySubdirIfExists(Path.Combine(oldDir, "models"), Path.Combine(resolvedNewDir, "models"));

                // Remove old files only after copy succeeds across drives (e.g. C: -> D:).
                try
                {
                    Directory.Delete(oldDir, recursive: true);
                }
                catch (Exception ex)
                {
                    AppError.LogWarn("LocalWhisperManager.SwitchDirectory",
                        $"Copied Whisper files to '{resolvedNewDir}', but could not remove old folder '{oldDir}': {ex.Message}");
                }
            }

            setting.LocalWhisperDirectory = normalizedTarget;
        }

        private static void CopySubdirIfExists(string sourceDir, string targetDir)
        {
            if (!Directory.Exists(sourceDir))
                return;

            foreach (string file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(sourceDir, file);
                string dest = Path.Combine(targetDir, rel);
                string? destParent = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(destParent))
                    Directory.CreateDirectory(destParent);
                File.Copy(file, dest, overwrite: true);
            }
        }

        public static async Task<SttTranscriptionResult> TranscribeAsync(
            byte[] wavBytes,
            TwoWaySetting setting,
            string? forcedLanguage,
            string? initialPrompt,
            CancellationToken token = default)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int port = await EnsureServerRunningAsync(setting, token);
                try
                {
                    return await SendInferenceRequestAsync(port, wavBytes, forcedLanguage, initialPrompt, token);
                }
                catch (HttpRequestException) when (attempt == 0 && (_serverProcess == null || _serverProcess.HasExited))
                {
                    // Warm whisper-server died mid-session; recycle and retry once transparently.
                    StopServer();
                }
            }

            throw new InvalidOperationException("Local Whisper server failed to respond after restart.");
        }

        private static async Task<SttTranscriptionResult> SendInferenceRequestAsync(
            int port,
            byte[] wavBytes,
            string? forcedLanguage,
            string? initialPrompt,
            CancellationToken token)
        {
            string url = $"http://127.0.0.1:{port}/inference";

            using var form = new MultipartFormDataContent();
            using var fileContent = new ByteArrayContent(wavBytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(fileContent, "file", "utterance.wav");
            form.Add(new StringContent("verbose_json"), "response_format");
            form.Add(new StringContent("0.0"), "temperature");
            form.Add(new StringContent(string.IsNullOrWhiteSpace(forcedLanguage) ? "auto" : forcedLanguage), "language");

            if (!string.IsNullOrWhiteSpace(initialPrompt))
                form.Add(new StringContent(initialPrompt), "prompt");

            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
            using var response = await InferenceClient.SendAsync(request, token);
            string body = await response.Content.ReadAsStringAsync(token);

            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Local Whisper HTTP {(int)response.StatusCode}: {body}");

            return ParseWhisperJson(body);
        }

        public static Task<int> TestServerAsync(TwoWaySetting setting, CancellationToken token = default) =>
            EnsureServerRunningAsync(setting, token);

        public static void StopServer()
        {
            // Abort any in-flight model-load startup wait immediately so ServerGate is released cleanly with zero orphans.
            lock (StartupCtsLock)
            {
                try { _startupCts?.Cancel(); } catch (ObjectDisposedException) { }
            }

            bool acquired = ServerGate.Wait(TimeSpan.FromSeconds(5));
            if (!acquired)
            {
                AppError.LogWarn("LocalWhisperManager.StopServer", "Timed out waiting for ServerGate; skipping unsafe unlock.");
                return;
            }

            try
            {
                StopServerUnlocked();
            }
            finally
            {
                ServerGate.Release();
            }
        }

        internal static SttTranscriptionResult ParseWhisperJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new SttTranscriptionResult(string.Empty, string.Empty);

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                string preview = json.Length > 120 ? json.Substring(0, 120) + "..." : json;
                throw new InvalidOperationException($"STT engine returned invalid JSON: {preview}", ex);
            }

            using (doc)
            {
                var root = doc.RootElement;
                string text = root.TryGetProperty("text", out var tProp) && tProp.ValueKind == JsonValueKind.String
                    ? NormalizeTranscriptText(tProp.GetString())
                    : string.Empty;

                string lang = string.Empty;
                if (root.TryGetProperty("detected_language", out var dlProp) && dlProp.ValueKind == JsonValueKind.String)
                    lang = (dlProp.GetString() ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(lang) && root.TryGetProperty("language", out var lProp) && lProp.ValueKind == JsonValueKind.String)
                    lang = (lProp.GetString() ?? string.Empty).Trim();

                Dictionary<string, double>? langProbs = null;
                if (root.TryGetProperty("language_probabilities", out var probsProp) && probsProp.ValueKind == JsonValueKind.Object)
                {
                    langProbs = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    foreach (var prop in probsProp.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Number)
                            langProbs[prop.Name] = prop.Value.GetDouble();
                    }
                }

                double maxNoSpeech = 0.0;
                double minAvgLogProb = 0.0;
                bool isLowConfidenceNoise = false;
                if (root.TryGetProperty("segments", out var segments) && segments.ValueKind == JsonValueKind.Array)
                    isLowConfidenceNoise = AnalyzeSegments(segments, out maxNoSpeech, out minAvgLogProb);

                if (!string.IsNullOrEmpty(text) && isLowConfidenceNoise)
                    return new SttTranscriptionResult(string.Empty, lang, langProbs, minAvgLogProb, maxNoSpeech);

                return new SttTranscriptionResult(text, lang, langProbs, minAvgLogProb, maxNoSpeech);
            }
        }

        internal static string NormalizeTranscriptText(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;
            return MultiWhitespaceRegex.Replace(raw.Trim(), " ");
        }

        private static bool AnalyzeSegments(JsonElement segments, out double maxNoSpeech, out double minAvgLogProb)
        {
            maxNoSpeech = 0.0;
            minAvgLogProb = 0.0;
            int count = 0;
            bool allNoise = true;

            foreach (var seg in segments.EnumerateArray())
            {
                count++;
                bool hasNoSpeech = seg.TryGetProperty("no_speech_prob", out var nsProp) && nsProp.ValueKind == JsonValueKind.Number;
                bool hasLogProb = seg.TryGetProperty("avg_logprob", out var lpProp) && lpProp.ValueKind == JsonValueKind.Number;

                double ns = hasNoSpeech ? nsProp.GetDouble() : 0.0;
                double lp = hasLogProb ? lpProp.GetDouble() : 0.0;

                if (hasNoSpeech && ns > maxNoSpeech)
                    maxNoSpeech = ns;
                if (hasLogProb && (count == 1 || lp < minAvgLogProb))
                    minAvgLogProb = lp;

                bool segLooksNoise = (hasNoSpeech && ns >= 0.60) || (hasLogProb && lp < -1.05);
                if (!segLooksNoise)
                    allNoise = false;
            }

            return count > 0 && allNoise;
        }

        private static async Task<int> EnsureServerRunningAsync(TwoWaySetting setting, CancellationToken token)
        {
            var status = GetStatus(setting, includeTotalBytes: false);
            if (!status.IsReady)
            {
                throw new InvalidOperationException(
                    "Local Whisper engine or model is not installed. Download it in Settings (Power User Mode) or choose a cloud engine.");
            }

            int desiredThreads = setting.ResolveLocalWhisperThreads();

            await ServerGate.WaitAsync(token);
            CancellationTokenSource? startupCts = null;
            try
            {
                if (_serverProcess != null && !_serverProcess.HasExited &&
                    string.Equals(_runningModelPath, status.ModelFilePath, StringComparison.OrdinalIgnoreCase) &&
                    _runningThreads == desiredThreads &&
                    (setting.LocalWhisperPort == 0 || setting.LocalWhisperPort == _runningPort))
                {
                    return _runningPort;
                }

                StopServerUnlocked();

                startupCts = new CancellationTokenSource();
                lock (StartupCtsLock)
                    _startupCts = startupCts;

                int port = setting.LocalWhisperPort > 0 ? setting.LocalWhisperPort : AllocateLoopbackPort();
                var startInfo = new ProcessStartInfo
                {
                    FileName = status.ServerExecutablePath,
                    WorkingDirectory = Path.GetDirectoryName(status.ServerExecutablePath) ?? string.Empty,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                startInfo.ArgumentList.Add("--host");
                startInfo.ArgumentList.Add("127.0.0.1");
                startInfo.ArgumentList.Add("--port");
                startInfo.ArgumentList.Add(port.ToString());
                startInfo.ArgumentList.Add("--model");
                startInfo.ArgumentList.Add(status.ModelFilePath);
                startInfo.ArgumentList.Add("--threads");
                startInfo.ArgumentList.Add(desiredThreads.ToString());
                // Greedy decode without 6x temperature fallback retries cuts CPU latency ~5x on live speech.
                startInfo.ArgumentList.Add("--best-of");
                startInfo.ArgumentList.Add("1");
                startInfo.ArgumentList.Add("--no-fallback");
                startInfo.ArgumentList.Add("--no-timestamps");
                startInfo.ArgumentList.Add("--suppress-nst");

                var proc = Process.Start(startInfo)
                    ?? throw new InvalidOperationException("Failed to start whisper-server.exe.");

                var recentStderr = new Queue<string>(6);
                object stderrLock = new();
                proc.ErrorDataReceived += (_, e) =>
                {
                    if (string.IsNullOrWhiteSpace(e.Data))
                        return;
                    lock (stderrLock)
                    {
                        if (recentStderr.Count >= 6)
                            recentStderr.Dequeue();
                        recentStderr.Enqueue(e.Data.Trim());
                    }
                };

                // Drain stdout/stderr asynchronously so pipe buffers never deadlock the server.
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                _serverProcess = proc;
                _runningModelPath = status.ModelFilePath;
                _runningPort = port;
                _runningThreads = desiredThreads;

                int startupTimeoutSec = setting.LocalWhisperStartupTimeoutSeconds <= 0
                    ? TwoWaySetting.DefaultLocalWhisperStartupTimeoutSeconds
                    : Math.Clamp(setting.LocalWhisperStartupTimeoutSeconds, 10, 600);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token, startupCts.Token);
                await WaitForServerReadyAsync(proc, port, startupTimeoutSec, () =>
                {
                    lock (stderrLock)
                        return string.Join(" | ", recentStderr);
                }, linkedCts.Token);

                AppError.LogInfo("LocalWhisperManager", $"Server ready on 127.0.0.1:{port} (model={Path.GetFileName(status.ModelFilePath)}, threads={desiredThreads})");
                return port;
            }
            catch
            {
                StopServerUnlocked();
                throw;
            }
            finally
            {
                if (startupCts != null)
                {
                    lock (StartupCtsLock)
                    {
                        if (ReferenceEquals(_startupCts, startupCts))
                            _startupCts = null;
                    }
                    startupCts.Dispose();
                }
                ServerGate.Release();
            }
        }

        private static async Task WaitForServerReadyAsync(
            Process proc, int port, int startupTimeoutSeconds, Func<string> getStderrTail, CancellationToken token)
        {
            // /health returns 503 while loading the GGML model and 200 once ready (404 on older builds).
            string healthUrl = $"http://127.0.0.1:{port}/health";
            var deadline = DateTime.UtcNow.AddSeconds(startupTimeoutSeconds);

            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();
                if (proc.HasExited)
                {
                    string detail = getStderrTail();
                    string suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : $" — {detail}";
                    throw new InvalidOperationException($"Local Whisper server exited unexpectedly (code {proc.ExitCode}){suffix}");
                }

                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, healthUrl);
                    using var resp = await InferenceClient.SendAsync(req, token);
                    if ((int)resp.StatusCode < 500)
                        return;
                }
                catch (HttpRequestException)
                {
                }

                await Task.Delay(200, token);
            }

            string tail = getStderrTail();
            string msg = string.IsNullOrWhiteSpace(tail)
                ? $"Local Whisper server did not become ready within {startupTimeoutSeconds} seconds."
                : $"Local Whisper server timed out after {startupTimeoutSeconds}s: {tail}";
            throw new TimeoutException(msg);
        }

        private static void StopServerUnlocked()
        {
            if (_serverProcess != null)
            {
                try
                {
                    if (!_serverProcess.HasExited)
                    {
                        _serverProcess.Kill(entireProcessTree: true);
                        _serverProcess.WaitForExit(2000);
                    }
                }
                catch (Exception ex)
                {
                    AppError.Log("LocalWhisperManager.StopServer", ex);
                }
                finally
                {
                    _serverProcess.Dispose();
                    _serverProcess = null;
                }
            }

            _runningModelPath = null;
            _runningPort = 0;
            _runningThreads = 0;
        }

        private static async Task<string> ResolveServerDownloadUrlAsync(string configuredUrl, CancellationToken token)
        {
            var uri = new Uri(configuredUrl);
            bool isReleasesApi = uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) ||
                                 (!uri.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                                  uri.AbsolutePath.Contains("/releases", StringComparison.OrdinalIgnoreCase));

            if (!isReleasesApi)
                return configuredUrl;

            using var request = new HttpRequestMessage(HttpMethod.Get, configuredUrl);
            request.Headers.UserAgent.ParseAdd("LiveCaptionsTranslator/0.9.0");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var response = await InferenceClient.SendAsync(request, token);
            string body = await response.Content.ReadAsStringAsync(token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Failed to query Whisper releases (HTTP {(int)response.StatusCode}).");

            string[] preferredAssets = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                ? ["whisper-bin-win-cpu-arm64.zip", "whisper-bin-x64.zip"]
                : ["whisper-bin-x64.zip", "whisper-blas-bin-x64.zip"];

            using var doc = JsonDocument.Parse(body);
            var releases = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToList()
                : new List<JsonElement> { doc.RootElement };

            foreach (var release in releases)
            {
                if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (string targetName in preferredAssets)
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        if (asset.TryGetProperty("name", out var nameProp) &&
                            string.Equals(nameProp.GetString(), targetName, StringComparison.OrdinalIgnoreCase) &&
                            asset.TryGetProperty("browser_download_url", out var urlProp) &&
                            !string.IsNullOrWhiteSpace(urlProp.GetString()))
                        {
                            return ValidateHttpUrl(urlProp.GetString(), nameof(TwoWaySetting.LocalWhisperServerUrl));
                        }
                    }
                }
            }

            throw new InvalidOperationException(
                $"No compatible Windows binary archive ({string.Join(" / ", preferredAssets)}) found at '{configuredUrl}'.");
        }

        private static async Task DownloadFileAsync(
            string url,
            string destinationPath,
            string stage,
            IProgress<LocalWhisperDownloadProgress>? progress,
            CancellationToken token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("LiveCaptionsTranslator/0.9.0");

            using var response = await DownloadClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Download failed ({stage}, HTTP {(int)response.StatusCode}): {url}");

            long? totalBytes = response.Content.Headers.ContentLength;
            await using var src = await response.Content.ReadAsStreamAsync(token);
            await using var dst = File.Create(destinationPath);

            var buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, token)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), token);
                received += read;
                progress?.Report(new LocalWhisperDownloadProgress(stage, received, totalBytes));
            }
        }

        internal static void ExtractZipSafely(string zipPath, string destinationDir)
        {
            string fullRoot = Path.GetFullPath(destinationDir);
            if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
                fullRoot += Path.DirectorySeparatorChar;

            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name))
                    continue;

                string destPath = Path.GetFullPath(Path.Combine(fullRoot, entry.FullName));
                if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Unsafe archive entry path rejected: {entry.FullName}");

                if (!IsRequiredWhisperBinary(entry.Name))
                    continue;

                string? entryDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(entryDir))
                    Directory.CreateDirectory(entryDir);

                entry.ExtractToFile(destPath, overwrite: true);
            }
        }

        private static bool IsRequiredWhisperBinary(string fileName)
        {
            if (fileName.Equals("whisper-server.exe", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                return false;

            return fileName.StartsWith("whisper", StringComparison.OrdinalIgnoreCase) ||
                   fileName.StartsWith("ggml", StringComparison.OrdinalIgnoreCase) ||
                   fileName.StartsWith("vcruntime", StringComparison.OrdinalIgnoreCase) ||
                   fileName.StartsWith("msvcp", StringComparison.OrdinalIgnoreCase);
        }

        internal static void InstallServerArchiveAtomically(string zipPath, string rootDir)
        {
            Directory.CreateDirectory(rootDir);
            string binDir = Path.Combine(rootDir, "bin");
            string stagingDir = Path.Combine(rootDir, $"bin.tmp.{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(stagingDir);
                ExtractZipSafely(zipPath, stagingDir);

                if (string.IsNullOrEmpty(FindServerExecutable(stagingDir)))
                    throw new InvalidOperationException("Downloaded archive did not contain whisper-server.exe.");

                if (Directory.Exists(binDir))
                    Directory.Delete(binDir, recursive: true);
                Directory.Move(stagingDir, binDir);
            }
            finally
            {
                if (Directory.Exists(stagingDir))
                {
                    try { Directory.Delete(stagingDir, recursive: true); } catch { }
                }
            }
        }

        private static string FindServerExecutable(string dir)
        {
            if (!Directory.Exists(dir))
                return string.Empty;

            return Directory.EnumerateFiles(dir, "whisper-server.exe", SearchOption.AllDirectories)
                .FirstOrDefault() ?? string.Empty;
        }

        private static string ResolveModelFilePath(TwoWaySetting setting, string rootDir)
        {
            string fileName = SanitizeFileName(setting.LocalWhisperModel);
            return Path.Combine(rootDir, "models", fileName);
        }

        private static string SanitizeFileName(string? name)
        {
            string candidate = string.IsNullOrWhiteSpace(name) ? TwoWaySetting.DefaultLocalWhisperModel : name.Trim();
            string clean = Path.GetFileName(candidate);
            if (string.IsNullOrWhiteSpace(clean) || clean is "." or "..")
                throw new ArgumentException($"Invalid model file name: '{name}'.", nameof(name));
            return clean;
        }

        internal static string ValidateHttpUrl(string? url, string paramName)
        {
            if (string.IsNullOrWhiteSpace(url) ||
                !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new ArgumentException($"Invalid HTTP/HTTPS URL in {paramName}.", paramName);
            }
            return uri.ToString();
        }

        private static int AllocateLoopbackPort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
            }
        }
    }
}
