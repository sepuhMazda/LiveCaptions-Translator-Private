using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;

namespace LiveCaptionsTranslator.apis
{
    public sealed record SpeechPackCatalogEntry(
        string LanguageTag,
        string Label,
        string Architecture,
        string Version,
        string DownloadUrl);

    public sealed record SpeechPackProgress(
        string Stage,
        string LanguageTag,
        int CurrentIndex,
        int TotalCount,
        long BytesReceived,
        long? TotalBytes)
    {
        public double Percent => TotalBytes is > 0
            ? Math.Clamp((double)BytesReceived * 100.0 / TotalBytes.Value, 0.0, 100.0)
            : 0.0;
    }

    public sealed record SpeechPackInstallResult(
        bool Succeeded,
        bool NeedsElevation,
        bool UserCancelled,
        IReadOnlyList<string> InstalledTags,
        string Message);

    internal sealed record PreparedSpeechPackage(
        string LanguageTag,
        string PackagePath,
        string LicensePath);

    public static class LiveCaptionsSpeechPackManager
    {
        private static readonly HttpClient CatalogClient = new()
        {
            Timeout = TimeSpan.FromSeconds(25)
        };

        private static readonly HttpClient DownloadClient = new()
        {
            Timeout = TimeSpan.FromMinutes(20)
        };

        // Matches official Microsoft Support PreinstallKit (.zip) and direct .msix/.msixbundle links.
        private static readonly Regex SpeechPackageUrlRegex = new(
            @"https://[^""'\s<>]+?MicrosoftWindows\.Speech\.(?<tag>[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8})*)\.(?<variant>(?:qcom\.)?\d+)_(?<ver>\d+(?:\.\d+)+)_(?<arch>x64|arm64|neutral)__cw5n1h2txyewy\.(?:msix_Windows10_PreinstallKit\.zip|msixbundle|msix)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly string[] PackageExtensions = [".msix", ".msixbundle", ".appx", ".appxbundle"];
        private const long MaxLicenseFileBytes = 1024 * 1024;

        public static bool IsCurrentProcessAdmin()
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        public static async Task<List<SpeechPackCatalogEntry>> FetchCatalogAsync(
            string? catalogUrl, CancellationToken token = default)
        {
            string url = LocalWhisperManager.ValidateHttpUrl(
                string.IsNullOrWhiteSpace(catalogUrl) ? Setting.DefaultLiveCaptionsCatalogUrl : catalogUrl,
                nameof(Setting.LiveCaptionsCatalogUrl));

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("LiveCaptionsTranslator/0.9.0");
            request.Headers.AcceptLanguage.ParseAdd("en-US,en;q=0.9");

            using var response = await CatalogClient.SendAsync(request, token);
            string body = await response.Content.ReadAsStringAsync(token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Failed to load speech pack catalog (HTTP {(int)response.StatusCode}).");

            return ParseCatalogContent(body, RuntimeInformation.ProcessArchitecture);
        }

        internal static List<SpeechPackCatalogEntry> ParseCatalogContent(string content, Architecture targetArch)
        {
            if (string.IsNullOrWhiteSpace(content))
                return [];

            var raw = new List<SpeechPackCatalogEntry>();
            string trimmed = content.TrimStart();
            if (trimmed.StartsWith('[') || trimmed.StartsWith('{'))
                ParseJsonCatalog(trimmed, targetArch, raw);

            if (raw.Count == 0)
                ParseHtmlCatalog(content, targetArch, raw);

            var bestByTag = new Dictionary<string, SpeechPackCatalogEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in raw)
            {
                if (!bestByTag.TryGetValue(entry.LanguageTag, out var existing) ||
                    CompareVersionStrings(entry.Version, existing.Version) > 0)
                {
                    bestByTag[entry.LanguageTag] = entry;
                }
            }

            var orderedTags = LocalizationManager.BuildOrderedLanguageOptions(bestByTag.Keys);
            var ordered = new List<SpeechPackCatalogEntry>(orderedTags.Count);
            foreach (var opt in orderedTags)
            {
                if (bestByTag.TryGetValue(opt.Tag, out var entry))
                    ordered.Add(entry);
            }
            return ordered;
        }

        private static void ParseJsonCatalog(string json, Architecture targetArch, List<SpeechPackCatalogEntry> output)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                JsonElement array = doc.RootElement.ValueKind == JsonValueKind.Array
                    ? doc.RootElement
                    : (doc.RootElement.TryGetProperty("packages", out var pkgs) && pkgs.ValueKind == JsonValueKind.Array
                        ? pkgs
                        : default);
                if (array.ValueKind != JsonValueKind.Array)
                    return;

                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;

                    string tag = GetStringProp(item, "tag") ?? GetStringProp(item, "language") ?? string.Empty;
                    string url = GetStringProp(item, "url") ?? GetStringProp(item, "downloadUrl") ?? string.Empty;
                    string arch = GetStringProp(item, "arch") ?? GetStringProp(item, "architecture") ?? "x64";
                    string version = GetStringProp(item, "version") ?? "1.0.0.0";

                    if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(url))
                        continue;
                    if (!IsCompatibleArchitecture(arch, variant: string.Empty, targetArch))
                        continue;
                    if (!TryValidateHttpUrl(url, out string validUrl))
                        continue;

                    output.Add(new SpeechPackCatalogEntry(
                        tag.Trim(),
                        LocalizationManager.FormatLanguageLabel(tag.Trim()),
                        arch.Trim().ToLowerInvariant(),
                        version.Trim(),
                        validUrl));
                }
            }
            catch (JsonException)
            {
            }
        }

        private static void ParseHtmlCatalog(string html, Architecture targetArch, List<SpeechPackCatalogEntry> output)
        {
            foreach (Match match in SpeechPackageUrlRegex.Matches(html))
            {
                string url = match.Value.Trim();
                string tag = match.Groups["tag"].Value.Trim();
                string variant = match.Groups["variant"].Value.Trim();
                string ver = match.Groups["ver"].Value.Trim();
                string arch = match.Groups["arch"].Value.Trim().ToLowerInvariant();

                if (!IsCompatibleArchitecture(arch, variant, targetArch))
                    continue;
                if (!TryValidateHttpUrl(url, out string validUrl))
                    continue;

                output.Add(new SpeechPackCatalogEntry(
                    tag,
                    LocalizationManager.FormatLanguageLabel(tag),
                    arch,
                    ver,
                    validUrl));
            }
        }

        internal static bool IsCompatibleArchitecture(string arch, string variant, Architecture targetArch)
        {
            bool isQcom = variant.Contains("qcom", StringComparison.OrdinalIgnoreCase);
            if (targetArch == Architecture.Arm64)
                return arch.Equals("arm64", StringComparison.OrdinalIgnoreCase) ||
                       (arch.Equals("neutral", StringComparison.OrdinalIgnoreCase) && isQcom);

            return arch.Equals("x64", StringComparison.OrdinalIgnoreCase) && !isQcom;
        }

        /// <summary>
        /// Registers speech packs already provisioned by an Administrator into the current non-admin user profile.
        /// Zero overhead when nothing is missing.
        /// </summary>
        public static int RegisterProvisionedForCurrentUser()
        {
            var missing = LiveCaptionsHandler.GetUnregisteredProvisionedSpeechPackages();
            if (missing.Count == 0)
                return 0;

            string tempDir = CreateTempWorkDir();
            try
            {
                string jobsPath = Path.Combine(tempDir, "register_jobs.json");
                string scriptPath = Path.Combine(tempDir, "register_speech.ps1");
                string resultPath = Path.Combine(tempDir, "register_result.json");

                File.WriteAllText(jobsPath, JsonSerializer.Serialize(missing), Encoding.UTF8);
                File.WriteAllText(scriptPath, BuildRegisterScript(), Encoding.UTF8);

                RunPowerShellScript(scriptPath, jobsPath, resultPath, provisionAllUsers: false, elevate: false, timeoutMs: 60000);

                int registered = 0;
                var nowInstalled = LiveCaptionsHandler.GetInstalledCaptionLanguages()
                    .Select(o => o.Tag)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var pkg in missing)
                {
                    if (nowInstalled.Contains(pkg.Tag))
                        registered++;
                }

                if (registered > 0)
                    AppError.LogInfo("LiveCaptionsSpeechPack", $"Auto-registered {registered} provisioned speech pack(s) for current user.");
                return registered;
            }
            catch (Exception ex)
            {
                AppError.Log("LiveCaptionsSpeechPack.RegisterProvisioned", ex);
                return 0;
            }
            finally
            {
                TryDeleteDirectory(tempDir);
            }
        }

        public static async Task<SpeechPackInstallResult> DownloadAndInstallAsync(
            IReadOnlyList<SpeechPackCatalogEntry> entries,
            bool provisionAllUsers,
            IProgress<SpeechPackProgress>? progress = null,
            Func<string, Task<bool>>? confirmElevationAsync = null,
            CancellationToken token = default)
        {
            if (entries.Count == 0)
                return new SpeechPackInstallResult(false, false, false, [], "No speech packs selected.");

            string tempDir = CreateTempWorkDir();
            try
            {
                var prepared = new List<PreparedSpeechPackage>(entries.Count);
                for (int i = 0; i < entries.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var entry = entries[i];
                    string url = LocalWhisperManager.ValidateHttpUrl(entry.DownloadUrl, nameof(entry.DownloadUrl));
                    string ext = Path.GetExtension(new Uri(url).AbsolutePath);
                    if (string.IsNullOrWhiteSpace(ext))
                        ext = ".zip";

                    string downloadFile = Path.Combine(tempDir, $"dl_{i}_{SanitizeToken(entry.LanguageTag)}{ext}");
                    string partFile = downloadFile + ".part";

                    await DownloadFileAsync(url, partFile, entry.LanguageTag, i + 1, entries.Count, progress, token);
                    File.Move(partFile, downloadFile, overwrite: true);

                    progress?.Report(new SpeechPackProgress("extract", entry.LanguageTag, i + 1, entries.Count, 0, null));
                    string extractDir = Path.Combine(tempDir, $"pkg_{i}_{SanitizeToken(entry.LanguageTag)}");
                    var pkg = await Task.Run(() => PreparePackageFile(downloadFile, extractDir, entry.LanguageTag), token);
                    prepared.Add(pkg);
                }

                return await ExecuteInstallWithOptionalElevationAsync(
                    prepared, tempDir, provisionAllUsers, progress, confirmElevationAsync, token);
            }
            finally
            {
                TryDeleteDirectory(tempDir);
            }
        }

        public static async Task<SpeechPackInstallResult> InstallLocalFilesAsync(
            IReadOnlyList<string> filePaths,
            bool provisionAllUsers,
            IProgress<SpeechPackProgress>? progress = null,
            Func<string, Task<bool>>? confirmElevationAsync = null,
            CancellationToken token = default)
        {
            if (filePaths.Count == 0)
                return new SpeechPackInstallResult(false, false, false, [], "No files selected.");

            string tempDir = CreateTempWorkDir();
            try
            {
                var prepared = new List<PreparedSpeechPackage>(filePaths.Count);
                for (int i = 0; i < filePaths.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    string src = filePaths[i];
                    if (!File.Exists(src))
                        throw new FileNotFoundException($"File not found: {src}", src);

                    string guessedTag = GuessTagFromFileName(Path.GetFileName(src));
                    progress?.Report(new SpeechPackProgress("extract", guessedTag, i + 1, filePaths.Count, 0, null));
                    string extractDir = Path.Combine(tempDir, $"local_{i}");
                    var pkg = await Task.Run(() => PreparePackageFile(src, extractDir, guessedTag), token);
                    prepared.Add(pkg);
                }

                return await ExecuteInstallWithOptionalElevationAsync(
                    prepared, tempDir, provisionAllUsers, progress, confirmElevationAsync, token);
            }
            finally
            {
                TryDeleteDirectory(tempDir);
            }
        }

        private static async Task<SpeechPackInstallResult> ExecuteInstallWithOptionalElevationAsync(
            IReadOnlyList<PreparedSpeechPackage> prepared,
            string tempDir,
            bool provisionAllUsers,
            IProgress<SpeechPackProgress>? progress,
            Func<string, Task<bool>>? confirmElevationAsync,
            CancellationToken token)
        {
            progress?.Report(new SpeechPackProgress("install", prepared[0].LanguageTag, 1, prepared.Count, 0, null));

            // Stop LiveCaptions.exe before Appx deployment to prevent 0x80073D02 (resources in use) lock errors.
            Translator.StopLiveCaptions();

            bool isAdmin = IsCurrentProcessAdmin();
            bool shouldElevate = provisionAllUsers && !isAdmin;

            var result = await Task.Run(
                () => RunInstallJobs(prepared, tempDir, provisionAllUsers, elevate: shouldElevate), token);
            bool usedElevation = shouldElevate;

            // If per-user install was blocked by Windows policy / non-admin restrictions, offer 1-click elevated retry
            // reusing the already-downloaded & extracted packages without re-downloading.
            if (!result.Succeeded && result.NeedsElevation && !shouldElevate && !isAdmin && confirmElevationAsync != null)
            {
                bool allowElevate = await confirmElevationAsync(result.Message);
                if (!allowElevate)
                    return result with { UserCancelled = true };

                progress?.Report(new SpeechPackProgress("install", prepared[0].LanguageTag, 1, prepared.Count, 0, null));
                usedElevation = true;
                result = await Task.Run(
                    () => RunInstallJobs(prepared, tempDir, provisionAllUsers: true, elevate: true), token);
            }

            // When a non-admin user elevated via another Admin account's UAC, register the newly provisioned
            // packages into the current non-admin user profile so LiveCaptions sees them immediately.
            if (usedElevation && !isAdmin && result.InstalledTags.Count > 0)
                await Task.Run(RegisterProvisionedForCurrentUser, token);

            return result;
        }

        internal static PreparedSpeechPackage PreparePackageFile(string sourceFilePath, string stagingDir, string fallbackTag)
        {
            Directory.CreateDirectory(stagingDir);
            string ext = Path.GetExtension(sourceFilePath).ToLowerInvariant();

            if (PackageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            {
                string tag = ResolveTag(Path.GetFileName(sourceFilePath), fallbackTag);
                return new PreparedSpeechPackage(tag, Path.GetFullPath(sourceFilePath), string.Empty);
            }

            if (ext == ".zip")
            {
                ExtractSpeechZipSafely(sourceFilePath, stagingDir);
            }
            else if (ext == ".cab")
            {
                ExtractCabFile(sourceFilePath, stagingDir);
                foreach (string innerZip in Directory.EnumerateFiles(stagingDir, "*.zip", SearchOption.AllDirectories).ToList())
                    ExtractSpeechZipSafely(innerZip, Path.Combine(stagingDir, "inner"));
            }
            else
            {
                throw new InvalidOperationException($"Unsupported speech package format '{ext}'. Expected .zip, .msix, .msixbundle, or .cab.");
            }

            string? packagePath = FindPrimaryPackageFile(stagingDir);
            if (string.IsNullOrEmpty(packagePath))
                throw new InvalidOperationException("Archive did not contain a valid .msix / .appx speech package.");

            string licensePath = FindLicenseXmlFile(stagingDir);
            string finalTag = ResolveTag(Path.GetFileName(packagePath), fallbackTag);
            return new PreparedSpeechPackage(finalTag, packagePath, licensePath);
        }

        internal static void ExtractSpeechZipSafely(string zipPath, string destinationDir)
        {
            string fullRoot = Path.GetFullPath(destinationDir);
            if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
                fullRoot += Path.DirectorySeparatorChar;
            Directory.CreateDirectory(fullRoot);

            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name))
                    continue;

                string destPath = Path.GetFullPath(Path.Combine(fullRoot, entry.FullName));
                if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Unsafe archive entry path rejected: {entry.FullName}");

                if (!IsAllowedSpeechArchiveFile(entry.Name, entry.Length))
                    continue;

                string? parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);

                entry.ExtractToFile(destPath, overwrite: true);
            }
        }

        private static bool IsAllowedSpeechArchiveFile(string fileName, long entryLength)
        {
            string ext = Path.GetExtension(fileName);
            if (PackageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                return true;
            if (ext.Equals(".xml", StringComparison.OrdinalIgnoreCase) &&
                entryLength <= MaxLicenseFileBytes &&
                fileName.Contains("license", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private static void ExtractCabFile(string cabPath, string destinationDir)
        {
            string expandExe = Path.Combine(Environment.SystemDirectory, "expand.exe");
            var psi = new ProcessStartInfo
            {
                FileName = File.Exists(expandExe) ? expandExe : "expand.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-F:*");
            psi.ArgumentList.Add(cabPath);
            psi.ArgumentList.Add(destinationDir);

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start expand.exe for .cab extraction.");
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(120000);
            if (proc.ExitCode != 0)
                throw new InvalidOperationException($"Failed to extract .cab archive (exit {proc.ExitCode}): {stderr.Trim()}");
        }

        private static string? FindPrimaryPackageFile(string dir)
        {
            foreach (string ext in PackageExtensions)
            {
                var found = Directory.EnumerateFiles(dir, "*" + ext, SearchOption.AllDirectories)
                    .OrderByDescending(f => Path.GetFileName(f).StartsWith("MicrosoftWindows.Speech.", StringComparison.OrdinalIgnoreCase))
                    .FirstOrDefault();
                if (!string.IsNullOrEmpty(found))
                    return found;
            }
            return null;
        }

        private static string FindLicenseXmlFile(string dir) =>
            Directory.EnumerateFiles(dir, "*.xml", SearchOption.AllDirectories)
                .FirstOrDefault(f => Path.GetFileName(f).Contains("license", StringComparison.OrdinalIgnoreCase))
            ?? string.Empty;

        private static SpeechPackInstallResult RunInstallJobs(
            IReadOnlyList<PreparedSpeechPackage> jobs,
            string tempDir,
            bool provisionAllUsers,
            bool elevate)
        {
            string jobsPath = Path.Combine(tempDir, "install_jobs.json");
            string scriptPath = Path.Combine(tempDir, "install_speech.ps1");
            string resultPath = Path.Combine(tempDir, "install_result.json");

            File.WriteAllText(jobsPath, JsonSerializer.Serialize(jobs), Encoding.UTF8);
            File.WriteAllText(scriptPath, BuildInstallScript(), Encoding.UTF8);

            var (exitCode, stdErr, userCancelled) = RunPowerShellScript(
                scriptPath, jobsPath, resultPath, provisionAllUsers, elevate, timeoutMs: 300000);

            if (userCancelled)
                return new SpeechPackInstallResult(false, false, true, [], "Administrator prompt was cancelled.");

            if (File.Exists(resultPath))
            {
                try
                {
                    string json = File.ReadAllText(resultPath, Encoding.UTF8);
                    return ParseInstallScriptResult(json);
                }
                catch (Exception ex)
                {
                    AppError.Log("LiveCaptionsSpeechPack.ParseResult", ex);
                }
            }

            string errMsg = string.IsNullOrWhiteSpace(stdErr)
                ? $"PowerShell installer exited with code {exitCode}."
                : stdErr.Trim();
            return new SpeechPackInstallResult(
                Succeeded: false,
                NeedsElevation: LooksLikeElevationError(errMsg),
                UserCancelled: false,
                InstalledTags: [],
                Message: errMsg);
        }

        internal static SpeechPackInstallResult ParseInstallScriptResult(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            bool ok = root.TryGetProperty("Succeeded", out var sProp) && sProp.ValueKind == JsonValueKind.True;
            string message = root.TryGetProperty("Message", out var mProp) && mProp.ValueKind == JsonValueKind.String
                ? (mProp.GetString() ?? string.Empty)
                : string.Empty;

            var tags = new List<string>();
            if (root.TryGetProperty("InstalledTags", out var tProp) && tProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in tProp.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                        tags.Add(item.GetString()!);
                }
            }

            bool needsElevation = !ok && LooksLikeElevationError(message);
            return new SpeechPackInstallResult(ok, needsElevation, false, tags, message);
        }

        internal static bool LooksLikeElevationError(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return false;

            return message.Contains("0x80070005", StringComparison.OrdinalIgnoreCase) ||
                   message.Contains("0x80073CFF", StringComparison.OrdinalIgnoreCase) ||
                   message.Contains("0x80073CF9", StringComparison.OrdinalIgnoreCase) ||
                   message.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) ||
                   message.Contains("requires elevation", StringComparison.OrdinalIgnoreCase) ||
                   message.Contains("Administrator", StringComparison.OrdinalIgnoreCase) ||
                   message.Contains("blocked by policy", StringComparison.OrdinalIgnoreCase);
        }

        private static (int ExitCode, string StdErr, bool UserCancelled) RunPowerShellScript(
            string scriptPath,
            string jobsPath,
            string resultPath,
            bool provisionAllUsers,
            bool elevate,
            int timeoutMs)
        {
            string psExe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(psExe))
                psExe = "powershell.exe";

            if (elevate)
            {
                var psi = new ProcessStartInfo
                {
                    FileName = psExe,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                    Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\" " +
                                $"-JobsPath \"{jobsPath}\" -ResultPath \"{resultPath}\"" +
                                (provisionAllUsers ? " -ProvisionAllUsers" : string.Empty)
                };
                try
                {
                    using var proc = Process.Start(psi)
                        ?? throw new InvalidOperationException("Failed to start elevated PowerShell installer.");
                    if (!proc.WaitForExit(timeoutMs))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        throw new TimeoutException("Speech pack installation timed out.");
                    }
                    return (proc.ExitCode, string.Empty, false);
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
                {
                    // ERROR_CANCELLED: user clicked No on UAC prompt.
                    return (-1, string.Empty, true);
                }
            }

            var directPsi = new ProcessStartInfo
            {
                FileName = psExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            directPsi.ArgumentList.Add("-NoProfile");
            directPsi.ArgumentList.Add("-NonInteractive");
            directPsi.ArgumentList.Add("-ExecutionPolicy");
            directPsi.ArgumentList.Add("Bypass");
            directPsi.ArgumentList.Add("-File");
            directPsi.ArgumentList.Add(scriptPath);
            directPsi.ArgumentList.Add("-JobsPath");
            directPsi.ArgumentList.Add(jobsPath);
            directPsi.ArgumentList.Add("-ResultPath");
            directPsi.ArgumentList.Add(resultPath);
            if (provisionAllUsers)
                directPsi.ArgumentList.Add("-ProvisionAllUsers");

            using var directProc = Process.Start(directPsi)
                ?? throw new InvalidOperationException("Failed to start PowerShell installer.");
            var stdOutTask = directProc.StandardOutput.ReadToEndAsync();
            var stdErrTask = directProc.StandardError.ReadToEndAsync();

            if (!directProc.WaitForExit(timeoutMs))
            {
                try { directProc.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException("Speech pack installation timed out.");
            }

            string err = stdErrTask.GetAwaiter().GetResult();
            _ = stdOutTask.GetAwaiter().GetResult();
            return (directProc.ExitCode, err, false);
        }

        private static string BuildInstallScript() => """
            param(
                [Parameter(Mandatory=$true)][string]$JobsPath,
                [Parameter(Mandatory=$true)][string]$ResultPath,
                [switch]$ProvisionAllUsers
            )
            $ErrorActionPreference = 'Stop'
            $installed = New-Object System.Collections.Generic.List[string]
            $errors = New-Object System.Collections.Generic.List[string]

            function Is-AlreadyHigherVersion([string]$msg) {
                return ($msg -match '0x80073D06') -or ($msg -match 'higher version')
            }

            try {
                $raw = Get-Content -LiteralPath $JobsPath -Raw -Encoding UTF8
                $jobs = ConvertFrom-Json -InputObject $raw
                if ($jobs -isnot [System.Array]) { $jobs = @($jobs) }

                foreach ($job in $jobs) {
                    $pkg = [string]$job.PackagePath
                    $lic = [string]$job.LicensePath
                    $tag = [string]$job.LanguageTag
                    if ([string]::IsNullOrWhiteSpace($pkg) -or -not (Test-Path -LiteralPath $pkg)) {
                        $errors.Add("Missing package file for $tag")
                        continue
                    }

                    try {
                        if ($ProvisionAllUsers) {
                            $provisioned = $false
                            if (-not [string]::IsNullOrWhiteSpace($lic) -and (Test-Path -LiteralPath $lic)) {
                                try {
                                    Add-AppxProvisionedPackage -Online -PackagePath $pkg -LicensePath $lic | Out-Null
                                    $provisioned = $true
                                } catch {
                                    if (Is-AlreadyHigherVersion $_.Exception.Message) {
                                        $provisioned = $true
                                    }
                                }
                            }
                            if (-not $provisioned) {
                                try {
                                    Add-AppxProvisionedPackage -Online -PackagePath $pkg -SkipLicense | Out-Null
                                } catch {
                                    if (-not (Is-AlreadyHigherVersion $_.Exception.Message)) { throw }
                                }
                            }
                        }

                        try {
                            Add-AppxPackage -Path $pkg | Out-Null
                        } catch {
                            if (-not (Is-AlreadyHigherVersion $_.Exception.Message)) { throw }
                        }

                        $installed.Add($tag)
                    } catch {
                        $errors.Add("$($tag): $($_.Exception.Message)")
                    }
                }
            } catch {
                $errors.Add($_.Exception.Message)
            }

            $outObj = [PSCustomObject]@{
                Succeeded = ($installed.Count -gt 0 -and $errors.Count -eq 0)
                InstalledTags = @($installed)
                Message = ($errors -join ' | ')
            }
            $outObj | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $ResultPath -Encoding UTF8
            """;

        private static string BuildRegisterScript() => """
            param(
                [Parameter(Mandatory=$true)][string]$JobsPath,
                [Parameter(Mandatory=$true)][string]$ResultPath,
                [switch]$ProvisionAllUsers
            )
            $ErrorActionPreference = 'Continue'
            $raw = Get-Content -LiteralPath $JobsPath -Raw -Encoding UTF8
            $jobs = ConvertFrom-Json -InputObject $raw
            if ($jobs -isnot [System.Array]) { $jobs = @($jobs) }

            foreach ($job in $jobs) {
                $pfn = [string]$job.PackageFamilyName
                $manifest = [string]$job.ManifestPath
                $done = $false
                if (-not [string]::IsNullOrWhiteSpace($pfn)) {
                    try {
                        Add-AppxPackage -RegisterByFamilyName -MainPackage $pfn -ErrorAction Stop | Out-Null
                        $done = $true
                    } catch { }
                }
                if (-not $done -and -not [string]::IsNullOrWhiteSpace($manifest) -and (Test-Path -LiteralPath $manifest)) {
                    try {
                        Add-AppxPackage -DisableDevelopmentMode -Register $manifest -ErrorAction Stop | Out-Null
                    } catch { }
                }
            }
            """;

        private static async Task DownloadFileAsync(
            string url,
            string destinationPath,
            string languageTag,
            int currentIndex,
            int totalCount,
            IProgress<SpeechPackProgress>? progress,
            CancellationToken token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("LiveCaptionsTranslator/0.9.0");

            using var response = await DownloadClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Download failed ({languageTag}, HTTP {(int)response.StatusCode}).");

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
                progress?.Report(new SpeechPackProgress("download", languageTag, currentIndex, totalCount, received, totalBytes));
            }
        }

        private static string ResolveTag(string fileName, string fallbackTag)
        {
            string guessed = GuessTagFromFileName(fileName);
            return !string.IsNullOrEmpty(guessed) ? guessed : fallbackTag;
        }

        internal static string GuessTagFromFileName(string fileName)
        {
            if (LiveCaptionsHandler.TryExtractSpeechLanguageTag(fileName, out string tag))
                return tag;

            var match = Regex.Match(fileName, @"Speech\.(?<tag>[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8})*)\.", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups["tag"].Value : string.Empty;
        }

        private static string? GetStringProp(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
                ? prop.GetString()
                : null;

        private static bool TryValidateHttpUrl(string url, out string normalized)
        {
            normalized = string.Empty;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return false;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                return false;
            normalized = uri.ToString();
            return true;
        }

        private static int CompareVersionStrings(string a, string b)
        {
            if (Version.TryParse(a, out var va) && Version.TryParse(b, out var vb))
                return va.CompareTo(vb);
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static string SanitizeToken(string raw)
        {
            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
                    sb.Append(c);
            }
            return sb.Length > 0 ? sb.ToString() : "pack";
        }

        private static string CreateTempWorkDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"lct_speech_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
            }
            catch
            {
            }
        }
    }
}
