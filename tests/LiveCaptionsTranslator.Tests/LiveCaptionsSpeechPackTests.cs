using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    public sealed class LiveCaptionsSpeechPackTests
    {
        [Fact]
        public void LiveCaptionsHandler_ExtractsLanguageTagAndPackageFamilyName_Safely()
        {
            Assert.True(LiveCaptionsHandler.TryExtractSpeechLanguageTag(
                "MicrosoftWindows.Speech.en-US.1_1.0.28.0_x64__cw5n1h2txyewy", out string enTag));
            Assert.Equal("en-US", enTag);

            Assert.True(LiveCaptionsHandler.TryExtractSpeechLanguageTag(
                "MicrosoftWindows.Speech.zh-CN.1_1.0.23.0_x64__cw5n1h2txyewy", out string zhTag));
            Assert.Equal("zh-CN", zhTag);

            Assert.True(LiveCaptionsHandler.TryExtractSpeechLanguageTag(
                "MicrosoftWindows.Speech.en-US.qcom.1_1.0.22.0_neutral__cw5n1h2txyewy", out string qcomTag));
            Assert.Equal("en-US", qcomTag);

            Assert.False(LiveCaptionsHandler.TryExtractSpeechLanguageTag("Microsoft.XboxSpeechToTextOverlay_1.0_x64__abc", out _));
            Assert.False(LiveCaptionsHandler.TryExtractSpeechLanguageTag("MicrosoftWindows.Speech.bad tag.1", out _));

            Assert.True(LiveCaptionsHandler.TryExtractPackageFamilyName(
                "MicrosoftWindows.Speech.zh-CN.1_1.0.22.0_x64__cw5n1h2txyewy", out string pfn));
            Assert.Equal("MicrosoftWindows.Speech.zh-CN.1_cw5n1h2txyewy", pfn);

            Assert.False(LiveCaptionsHandler.TryExtractPackageFamilyName("invalid_without_double_underscore", out _));
        }

        [Fact]
        public void ParseCatalogContent_ParsesMicrosoftHtmlAndJson_ByArchitectureAndPriority()
        {
            const string sampleHtml = """
                <a href="https://download.microsoft.com/download/abc/MicrosoftWindows.Speech.ja-JP.1_1.0.21.0_x64__cw5n1h2txyewy.msix_Windows10_PreinstallKit.zip">ja</a>
                <a href="https://download.microsoft.com/download/abc/MicrosoftWindows.Speech.en-US.1_1.0.20.0_x64__cw5n1h2txyewy.msix_Windows10_PreinstallKit.zip">en old</a>
                <a href="https://download.microsoft.com/download/abc/MicrosoftWindows.Speech.en-US.1_1.0.24.0_x64__cw5n1h2txyewy.msix_Windows10_PreinstallKit.zip">en new</a>
                <a href="https://download.microsoft.com/download/abc/MicrosoftWindows.Speech.en-US.qcom.1_1.0.22.0_neutral__cw5n1h2txyewy.msix_Windows10_PreinstallKit.zip">en arm</a>
                <a href="https://download.microsoft.com/download/abc/MicrosoftWindows.Speech.zh-CN.1_1.0.22.0_x64__cw5n1h2txyewy.msix_Windows10_PreinstallKit.zip">zh</a>
                """;

            var x64Entries = LiveCaptionsSpeechPackManager.ParseCatalogContent(sampleHtml, Architecture.X64);
            Assert.Equal(["en-US", "zh-CN", "ja-JP"], x64Entries.Select(e => e.LanguageTag).ToArray());
            Assert.Equal("1.0.24.0", x64Entries[0].Version);

            var armEntries = LiveCaptionsSpeechPackManager.ParseCatalogContent(sampleHtml, Architecture.Arm64);
            Assert.Single(armEntries);
            Assert.Equal("en-US", armEntries[0].LanguageTag);
            Assert.Equal("1.0.22.0", armEntries[0].Version);

            const string customJson = """
                [
                  { "tag": "zh-TW", "url": "https://mirror.local/zh-tw.zip", "arch": "x64", "version": "1.0.13.0" },
                  { "tag": "en-US", "url": "file:///C:/evil.zip", "arch": "x64", "version": "1.0.0.0" }
                ]
                """;
            var jsonEntries = LiveCaptionsSpeechPackManager.ParseCatalogContent(customJson, Architecture.X64);
            Assert.Single(jsonEntries);
            Assert.Equal("zh-TW", jsonEntries[0].LanguageTag);
            Assert.Equal("https://mirror.local/zh-tw.zip", jsonEntries[0].DownloadUrl);
        }

        [Fact]
        public void PreparePackageFile_ExtractsMsixAndLicenseOnly_AndBlocksZipSlip()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_speech_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string validZip = Path.Combine(tempDir, "valid_preinstall.zip");
                using (var archive = ZipFile.Open(validZip, ZipArchiveMode.Create))
                {
                    var msix = archive.CreateEntry("MicrosoftWindows.Speech.zh-CN.1_1.0.22.0_x64__cw5n1h2txyewy.msix");
                    using (var w = new StreamWriter(msix.Open()))
                        w.Write("dummy-msix");

                    var lic = archive.CreateEntry("MicrosoftWindows.Speech.zh-CN.1_License1.xml");
                    using (var w = new StreamWriter(lic.Open()))
                        w.Write("<License />");

                    var unwanted = archive.CreateEntry("setup.exe");
                    using (var w = new StreamWriter(unwanted.Open()))
                        w.Write("should-be-ignored");
                }

                string stageDir = Path.Combine(tempDir, "stage");
                var prepared = LiveCaptionsSpeechPackManager.PreparePackageFile(validZip, stageDir, "fallback");
                Assert.Equal("zh-CN", prepared.LanguageTag);
                Assert.True(File.Exists(prepared.PackagePath));
                Assert.True(File.Exists(prepared.LicensePath));
                Assert.False(File.Exists(Path.Combine(stageDir, "setup.exe")));

                // Zip-Slip path traversal must be rejected.
                string evilZip = Path.Combine(tempDir, "evil.zip");
                using (var archive = ZipFile.Open(evilZip, ZipArchiveMode.Create))
                {
                    var bad = archive.CreateEntry("../../escape.msix");
                    using var w = new StreamWriter(bad.Open());
                    w.Write("bad");
                }

                Assert.Throws<InvalidOperationException>(() =>
                    LiveCaptionsSpeechPackManager.ExtractSpeechZipSafely(evilZip, Path.Combine(tempDir, "evil_out")));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void ParseInstallScriptResult_DetectsElevationErrors_AndSettingPersistsCatalogUrl()
        {
            var ok = LiveCaptionsSpeechPackManager.ParseInstallScriptResult(
                """{"Succeeded":true,"InstalledTags":["en-US","zh-CN"],"Message":""}""");
            Assert.True(ok.Succeeded);
            Assert.False(ok.NeedsElevation);
            Assert.Equal(["en-US", "zh-CN"], ok.InstalledTags);

            var denied = LiveCaptionsSpeechPackManager.ParseInstallScriptResult(
                """{"Succeeded":false,"InstalledTags":[],"Message":"en-US: Deployment failed with HRESULT: 0x80073CFF, blocked by policy"}""");
            Assert.False(denied.Succeeded);
            Assert.True(denied.NeedsElevation);

            // Setting.LiveCaptionsCatalogUrl defaults safely on legacy setting.json and persists custom URL.
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_cat_url_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string path = Path.Combine(tempDir, "setting.json");
                File.WriteAllText(path, """{ "ApiName": "Google", "LiveCaptionsCatalogUrl": "" }""");
                var loaded = Setting.Load(path);
                Assert.Equal(Setting.DefaultLiveCaptionsCatalogUrl, loaded.LiveCaptionsCatalogUrl);

                loaded.LiveCaptionsCatalogUrl = "https://intranet.local/speech-catalog.json";
                loaded.Save(path);

                var reloaded = Setting.Load(path);
                Assert.Equal("https://intranet.local/speech-catalog.json", reloaded.LiveCaptionsCatalogUrl);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
