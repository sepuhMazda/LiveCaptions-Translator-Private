using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using LiveCaptionsTranslator.utils;
using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    public sealed class LocalizationAndIsolationTests
    {
        private static readonly string[] SupportedCultures = ["en-US", "id-ID", "zh-CN", "zh-TW"];

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "LiveCaptionsTranslator.csproj")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root containing LiveCaptionsTranslator.csproj.");
        }

        [Fact]
        public void AllFourLocalizationDictionaries_HaveIdenticalKeys_AndCoverAllXamlReferences()
        {
            string root = FindRepoRoot();
            string locDir = Path.Combine(root, "src", "resources", "localization");
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var keysByCulture = new Dictionary<string, HashSet<string>>();
            foreach (string culture in SupportedCultures)
            {
                string path = Path.Combine(locDir, $"Strings.{culture}.xaml");
                Assert.True(File.Exists(path), $"Missing localization dictionary: {path}");

                var doc = XDocument.Load(path);
                var keys = doc.Descendants()
                    .Select(e => e.Attribute(xNs + "Key")?.Value)
                    .Where(k => !string.IsNullOrWhiteSpace(k))
                    .Cast<string>()
                    .ToHashSet(StringComparer.Ordinal);

                Assert.NotEmpty(keys);
                keysByCulture[culture] = keys;
            }

            var baseline = keysByCulture["en-US"];
            foreach (string culture in SupportedCultures.Skip(1))
            {
                var missing = baseline.Except(keysByCulture[culture]).ToList();
                var extra = keysByCulture[culture].Except(baseline).ToList();
                Assert.True(missing.Count == 0 && extra.Count == 0,
                    $"Localization mismatch in {culture}: missing=[{string.Join(", ", missing)}], extra=[{string.Join(", ", extra)}]");
            }

            // Every {DynamicResource Loc.*} referenced in XAML must exist in Strings.en-US.xaml.
            var regex = new Regex(@"\{DynamicResource\s+(Loc\.[A-Za-z0-9_.]+)\}", RegexOptions.Compiled);
            var missingRefs = new List<string>();
            foreach (string xamlFile in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.xaml", SearchOption.AllDirectories))
            {
                string content = File.ReadAllText(xamlFile);
                foreach (Match match in regex.Matches(content))
                {
                    string key = match.Groups[1].Value;
                    if (!baseline.Contains(key))
                        missingRefs.Add($"{Path.GetFileName(xamlFile)}:{key}");
                }
            }

            // Every "Loc.*" string literal referenced in C# code must also exist in Strings.en-US.xaml.
            var csLocRegex = new Regex(@"""(Loc\.[A-Za-z0-9_.]+)""", RegexOptions.Compiled);
            foreach (string csFile in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
            {
                string content = File.ReadAllText(csFile);
                foreach (Match match in csLocRegex.Matches(content))
                {
                    string key = match.Groups[1].Value;
                    if (!baseline.Contains(key))
                        missingRefs.Add($"{Path.GetFileName(csFile)}:{key}");
                }
            }

            Assert.Empty(missingRefs);
        }

        [Fact]
        public void SettingPage_KeepsAllSensitiveAndPowerUserControls_StrictlyInsidePowerUserSection()
        {
            string root = FindRepoRoot();
            string settingPagePath = Path.Combine(root, "src", "pages", "SettingPage.xaml");
            var doc = XDocument.Load(settingPagePath);
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var powerSection = doc.Descendants()
                .FirstOrDefault(e => e.Attribute(xNs + "Name")?.Value == "PowerUserSection");
            Assert.NotNull(powerSection);

            string[] powerOnlyControls =
            [
                "TranslateAPIBox",
                "APISettingButton",
                "TwoWayPowerCard",
                "TwoWayEngineBox",
                "TestTwoWayEngineButton",
                "LocalWhisperPanel",
                "WhisperDownloadButton",
                "WhisperDeleteButton",
                "GeminiPanel",
                "GeminiApiKeyBox",
                "SttPanel",
                "SttApiKeyBox",
                "DbPathText",
                "WhisperPathText",
                "LiveCaptionsCatalogUrlBox",
                "RemovePinButton"
            ];

            foreach (string controlName in powerOnlyControls)
            {
                var element = doc.Descendants()
                    .FirstOrDefault(e => e.Attribute(xNs + "Name")?.Value == controlName);
                Assert.NotNull(element);
                Assert.True(element!.Ancestors().Contains(powerSection),
                    $"Control '{controlName}' must stay strictly inside PowerUserSection (Invariant #9).");
            }

            // No element outside PowerUserSection may bind to API keys, endpoints, prompts, Whisper, or VAD settings.
            string[] forbiddenSimpleBindings =
            [
                "GeminiApiKey", "GeminiApiBaseUrl", "GeminiPrompt",
                "SttApiKey", "SttApiUrl", "BidirectionalPrompt",
                "LocalWhisper", "LiveCaptionsCatalogUrl", "VadSensitivity", "SilencePauseMs", "MinUtteranceMs", "PreRollMs"
            ];
            foreach (var element in doc.Descendants())
            {
                if (element == powerSection || element.Ancestors().Contains(powerSection))
                    continue;
                foreach (var attr in element.Attributes())
                {
                    foreach (string forbidden in forbiddenSimpleBindings)
                    {
                        Assert.DoesNotContain(forbidden, attr.Value, StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
        }

        [Fact]
        public void LocalizationManager_FormatsAndOrdersLanguages_WithPriorityAndCustomTagPreserved()
        {
            Assert.Equal("Bahasa Indonesia — id-ID", LocalizationManager.FormatLanguageLabel("id-ID"));
            Assert.Equal("English (US) — en-US", LocalizationManager.FormatLanguageLabel("en-US"));
            Assert.Equal("中文 (简体) — zh-CN", LocalizationManager.FormatLanguageLabel("zh-CN"));
            Assert.Equal("中文 (繁體) — zh-TW", LocalizationManager.FormatLanguageLabel("zh-TW"));
            Assert.Equal("xx-CUSTOM", LocalizationManager.FormatLanguageLabel("xx-CUSTOM"));

            var options = LocalizationManager.BuildOrderedLanguageOptions(
                ["ja-JP", "en-us", "ko-KR", "ID-id", "en-US", "zh-TW", "zh-CN"],
                ensureSelectedTag: "xx-CUSTOM");

            Assert.Equal(["xx-CUSTOM", "ID-id", "en-us", "zh-CN", "zh-TW", "ja-JP", "ko-KR"],
                options.Select(o => o.Tag).ToArray());
            Assert.Equal("English (US) — en-US", options[2].Label);
        }

        [Fact]
        public void SettingPage_StacksGridsAtNarrowWidth_AndKeepsWhisperDirInsideLocalWhisperPanel()
        {
            string root = FindRepoRoot();
            var doc = XDocument.Load(Path.Combine(root, "src", "pages", "SettingPage.xaml"));
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
            var whisperPanel = doc.Descendants().First(e => e.Attribute(xNs + "Name")?.Value == "LocalWhisperPanel");
            var whisperPath = doc.Descendants().First(e => e.Attribute(xNs + "Name")?.Value == "WhisperPathText");
            Assert.Contains(whisperPanel, whisperPath.Ancestors());

            Exception? captured = null;
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    var page = new SettingPage();
                    page.ApplyResponsiveLayout(1200);
                    Assert.Equal(2, System.Windows.Controls.Grid.GetColumn(page.TargetLangBox));
                    Assert.Equal(2, System.Windows.Controls.Grid.GetColumn(page.WhisperThreadsPanel));
                    Assert.Equal(4, System.Windows.Controls.Grid.GetColumn(page.WhisperTimeoutPanel));

                    page.ApplyResponsiveLayout(372);
                    Assert.Equal(0, System.Windows.Controls.Grid.GetColumn(page.TargetLangBox));
                    Assert.True(System.Windows.Controls.Grid.GetRow(page.TargetLangBox) > System.Windows.Controls.Grid.GetRow(page.SourceLangRow));
                    Assert.Equal(0, System.Windows.Controls.Grid.GetColumn(page.WhisperThreadsPanel));
                    Assert.Equal(1, System.Windows.Controls.Grid.GetRow(page.WhisperThreadsPanel));
                    Assert.Equal(2, System.Windows.Controls.Grid.GetRow(page.WhisperTimeoutPanel));
                    Assert.Equal(1, System.Windows.Controls.Grid.GetRow(page.DbDirActions));
                    Assert.False(page.LiveCaptionsButton.IsEnabled);
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
                finally
                {
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.Start();
            t.Join();
            Assert.Null(captured);
        }
    }
}
