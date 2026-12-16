using System.IO;
using System.IO.Compression;
using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.models;
using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    public sealed class LocalWhisperTests
    {
        [Fact]
        public void ExtractZipSafely_RejectsZipSlipTraversal()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_zipslip_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string zipPath = Path.Combine(tempDir, "evil.zip");
                string extractDir = Path.Combine(tempDir, "out");
                Directory.CreateDirectory(extractDir);

                using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    var entry = archive.CreateEntry("../../escaped.exe");
                    using var writer = new StreamWriter(entry.Open());
                    writer.Write("evil");
                }

                Assert.Throws<InvalidOperationException>(() => LocalWhisperManager.ExtractZipSafely(zipPath, extractDir));
                Assert.False(File.Exists(Path.Combine(tempDir, "escaped.exe")));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void ExtractZipSafely_ExtractsOnlyWhisperServerAndRequiredDlls()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_zipfilter_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string zipPath = Path.Combine(tempDir, "release.zip");
                string extractDir = Path.Combine(tempDir, "bin");
                Directory.CreateDirectory(extractDir);

                using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    AddEntry(archive, "Release/whisper-server.exe", "server");
                    AddEntry(archive, "Release/whisper.dll", "dll");
                    AddEntry(archive, "Release/ggml-cpu.dll", "dll");
                    AddEntry(archive, "Release/vcruntime140.dll", "dll");
                    AddEntry(archive, "Release/wchess.exe", "bloat");
                    AddEntry(archive, "Release/whisper-cli.exe", "bloat");
                    AddEntry(archive, "Release/test-vad.exe", "bloat");
                    AddEntry(archive, "Release/SDL2.dll", "bloat");
                }

                LocalWhisperManager.ExtractZipSafely(zipPath, extractDir);

                Assert.True(File.Exists(Path.Combine(extractDir, "Release", "whisper-server.exe")));
                Assert.True(File.Exists(Path.Combine(extractDir, "Release", "whisper.dll")));
                Assert.True(File.Exists(Path.Combine(extractDir, "Release", "ggml-cpu.dll")));
                Assert.True(File.Exists(Path.Combine(extractDir, "Release", "vcruntime140.dll")));

                Assert.False(File.Exists(Path.Combine(extractDir, "Release", "wchess.exe")));
                Assert.False(File.Exists(Path.Combine(extractDir, "Release", "whisper-cli.exe")));
                Assert.False(File.Exists(Path.Combine(extractDir, "Release", "test-vad.exe")));
                Assert.False(File.Exists(Path.Combine(extractDir, "Release", "SDL2.dll")));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void SwitchDirectory_MovesFilesAndRejectsNestedPaths()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), $"lct_switch_{Guid.NewGuid():N}");
            string dirA = Path.Combine(tempRoot, "dirA");
            string dirB = Path.Combine(tempRoot, "dirB");
            Directory.CreateDirectory(Path.Combine(dirA, "bin"));
            Directory.CreateDirectory(Path.Combine(dirA, "models"));
            try
            {
                File.WriteAllText(Path.Combine(dirA, "bin", "whisper-server.exe"), "bin");
                File.WriteAllText(Path.Combine(dirA, "models", "ggml-small-q5_1.bin"), "model");

                var setting = new TwoWaySetting { LocalWhisperDirectory = dirA };

                // Parent/child paths must be rejected.
                Assert.Throws<ArgumentException>(() => LocalWhisperManager.SwitchDirectory(setting, Path.Combine(dirA, "nested")));
                Assert.Throws<ArgumentException>(() => LocalWhisperManager.SwitchDirectory(setting, tempRoot));

                LocalWhisperManager.SwitchDirectory(setting, dirB, moveExisting: true);
                Assert.Equal(Path.GetFullPath(dirB), setting.LocalWhisperDirectory);
                Assert.True(LocalWhisperManager.GetStatus(setting).IsReady);
                Assert.False(Directory.Exists(dirA));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Fact]
        public void ParseWhisperJson_NormalizesNewlines_AndDropsHighNoSpeechHallucinations()
        {
            string multilineJson = """
                {
                  "text": "I agree that it isn't fast\n  so we need to update\r\n quickly ",
                  "language": "en",
                  "segments": [{ "no_speech_prob": 0.12 }]
                }
                """;
            var clean = LocalWhisperManager.ParseWhisperJson(multilineJson);
            Assert.Equal("I agree that it isn't fast so we need to update quickly", clean.Text);
            Assert.Equal("en", clean.DetectedLanguage);

            string hallucinationJson = """
                {
                  "text": "一下就",
                  "language": "zh",
                  "segments": [{ "no_speech_prob": 0.65, "avg_logprob": -0.4 }]
                }
                """;
            var dropped = LocalWhisperManager.ParseWhisperJson(hallucinationJson);
            Assert.Equal(string.Empty, dropped.Text);

            string lowLogProbJson = """
                {
                  "text": "e dice le itte",
                  "detected_language": "italian",
                  "language_probabilities": { "it": 0.45, "id": 0.12, "ms": 0.08, "en": 0.04 },
                  "segments": [{ "no_speech_prob": 0.25, "avg_logprob": -1.22 }]
                }
                """;
            var droppedLogProb = LocalWhisperManager.ParseWhisperJson(lowLogProbJson);
            Assert.Equal(string.Empty, droppedLogProb.Text);
            Assert.Equal("italian", droppedLogProb.DetectedLanguage);
            Assert.NotNull(droppedLogProb.LanguageProbabilities);
            Assert.Equal(0.12, droppedLogProb.LanguageProbabilities!["id"], 3);

            // Empty body degrades cleanly; malformed HTML/non-JSON throws clear InvalidOperationException.
            Assert.Equal(string.Empty, LocalWhisperManager.ParseWhisperJson("   ").Text);
            var ex = Assert.Throws<InvalidOperationException>(() => LocalWhisperManager.ParseWhisperJson("<html>502 Bad Gateway</html>"));
            Assert.Contains("invalid JSON", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void InstallServerArchiveAtomically_RollsBackIncompleteOrCorruptArchive_WithoutLeavingBrokenInstall()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), $"lct_atomic_zip_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempRoot);
            try
            {
                var setting = new TwoWaySetting { LocalWhisperDirectory = tempRoot };

                // 1) Archive without whisper-server.exe must fail and leave ServerInstalled = false + no staging dirs.
                string missingExeZip = Path.Combine(tempRoot, "no-server.zip");
                using (var archive = ZipFile.Open(missingExeZip, ZipArchiveMode.Create))
                    AddEntry(archive, "Release/ggml.dll", "dll-only");

                Assert.Throws<InvalidOperationException>(() =>
                    LocalWhisperManager.InstallServerArchiveAtomically(missingExeZip, tempRoot));
                Assert.False(LocalWhisperManager.GetStatus(setting, includeTotalBytes: false).ServerInstalled);
                Assert.Empty(Directory.GetDirectories(tempRoot, "bin*"));

                // 2) Truncated/corrupt archive that fails mid-extraction must not mark ServerInstalled = true.
                string corruptZip = Path.Combine(tempRoot, "corrupt.zip");
                using (var archive = ZipFile.Open(corruptZip, ZipArchiveMode.Create))
                {
                    AddEntry(archive, "Release/whisper-server.exe", new string('A', 4096));
                    AddEntry(archive, "Release/whisper.dll", new string('B', 4096));
                }
                byte[] fullBytes = File.ReadAllBytes(corruptZip);
                File.WriteAllBytes(corruptZip, fullBytes.AsSpan(0, fullBytes.Length / 2).ToArray());

                Assert.ThrowsAny<Exception>(() =>
                    LocalWhisperManager.InstallServerArchiveAtomically(corruptZip, tempRoot));
                Assert.False(LocalWhisperManager.GetStatus(setting, includeTotalBytes: false).ServerInstalled);
                Assert.Empty(Directory.GetDirectories(tempRoot, "bin*"));

                // 3) Complete valid archive installs atomically into bin/.
                string validZip = Path.Combine(tempRoot, "valid.zip");
                using (var archive = ZipFile.Open(validZip, ZipArchiveMode.Create))
                {
                    AddEntry(archive, "Release/whisper-server.exe", "server-bin");
                    AddEntry(archive, "Release/whisper.dll", "dll-bin");
                }
                LocalWhisperManager.InstallServerArchiveAtomically(validZip, tempRoot);
                Assert.True(LocalWhisperManager.GetStatus(setting, includeTotalBytes: false).ServerInstalled);
                Assert.Empty(Directory.GetDirectories(tempRoot, "bin.tmp*"));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        private static void AddEntry(ZipArchive archive, string path, string content)
        {
            var entry = archive.CreateEntry(path);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }
    }
}
