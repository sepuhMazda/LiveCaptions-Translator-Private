using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace LiveCaptionsTranslator.utils
{
    public static class UpdateUtil
    {
        public const string GitHubRepoUrl = "https://github.com/sepuhMazda/LiveCaptions-Translator-Private";
        public const string GitHubReleasesUrl = "https://github.com/sepuhMazda/LiveCaptions-Translator-Private/releases";
        public const string GitHubLatestReleaseApi = "https://api.github.com/repos/sepuhMazda/LiveCaptions-Translator-Private/releases/latest";

        public static async Task<string> GetLatestVersion()
        {
            using var client = new HttpClient()
            {
                Timeout = TimeSpan.FromSeconds(3)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("LiveCaptions-Translator");

            using var response = await client.GetAsync(GitHubLatestReleaseApi);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
                return string.Empty;

            response.EnsureSuccessStatusCode();
            string payload = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(payload);
            var latestVersionRaw = doc.RootElement.GetProperty("tag_name").GetString();
            return string.IsNullOrEmpty(latestVersionRaw)
                ? string.Empty
                : RegexPatterns.VersionNumber().Replace(latestVersionRaw, "");
        }
    }
}
