using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using MicDog.Config;

namespace MicDog.Core.Updates
{
    public sealed class UpdateCheckResult
    {
        public bool Success { get; init; }
        public bool IsUpdateAvailable { get; init; }
        public string CurrentVersion { get; init; } = AppConfig.Version;
        public string LatestVersion { get; init; } = string.Empty;
        public string ReleaseUrl { get; init; } = AppConfig.GitHubLatestReleaseUrl;
        public string? ErrorMessage { get; init; }
    }

    /// <summary>
    /// Checks GitHub Releases for newer versions using the SSOT GitHubUrl from AppConfig.
    /// </summary>
    public static class UpdateChecker
    {
        private static readonly HttpClient Http = new()
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        static UpdateChecker()
        {
            Http.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppConfig.AppName}/{AppConfig.Version}");
            Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        }

        public static async Task<UpdateCheckResult> CheckForUpdatesAsync()
        {
            string apiUrl = AppConfig.GitHubApiLatestReleaseUrl;
            if (string.IsNullOrWhiteSpace(apiUrl))
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    ErrorMessage = "Invalid GitHub repository URL in configuration."
                };
            }

            try
            {
                using var response = await Http.GetAsync(apiUrl);
                if (!response.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult
                    {
                        Success = false,
                        ErrorMessage = $"GitHub returned {(int)response.StatusCode} ({response.ReasonPhrase})."
                    };
                }

                string json = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                string tagName = root.TryGetProperty("tag_name", out var tagProp)
                    ? tagProp.GetString() ?? string.Empty
                    : string.Empty;

                string htmlUrl = root.TryGetProperty("html_url", out var urlProp)
                    ? urlProp.GetString() ?? AppConfig.GitHubLatestReleaseUrl
                    : AppConfig.GitHubLatestReleaseUrl;

                string normalizedLatest = NormalizeVersionString(tagName);
                string normalizedCurrent = NormalizeVersionString(AppConfig.Version);

                bool hasUpdate = TryParseNormalizedVersion(normalizedLatest, out var latestVer) &&
                                 TryParseNormalizedVersion(normalizedCurrent, out var currentVer) &&
                                 latestVer > currentVer;

                return new UpdateCheckResult
                {
                    Success = true,
                    IsUpdateAvailable = hasUpdate,
                    CurrentVersion = AppConfig.Version,
                    LatestVersion = string.IsNullOrWhiteSpace(normalizedLatest) ? tagName : normalizedLatest,
                    ReleaseUrl = htmlUrl
                };
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    ErrorMessage = ex.Message
                };
            }
        }

        private static string NormalizeVersionString(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string cleaned = raw.Trim().TrimStart('v', 'V');
            int dashIdx = cleaned.IndexOf('-');
            if (dashIdx > 0) cleaned = cleaned[..dashIdx];
            return cleaned;
        }

        private static bool TryParseNormalizedVersion(string verStr, out Version result)
        {
            result = new Version(0, 0, 0, 0);
            if (!Version.TryParse(verStr, out var parsed)) return false;

            result = new Version(
                Math.Max(0, parsed.Major),
                Math.Max(0, parsed.Minor),
                Math.Max(0, parsed.Build),
                Math.Max(0, parsed.Revision));
            return true;
        }
    }
}
