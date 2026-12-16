using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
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
                "LocalWhisper", "VadSensitivity", "SilencePauseMs", "MinUtteranceMs", "PreRollMs"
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
    }
}
