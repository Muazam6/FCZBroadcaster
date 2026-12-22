using System;
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.Configuration;

namespace FCZBroadcaster.Services.UpdateService
{
    public sealed class UpdateService : IUpdateService
    {
        private static readonly HttpClient Http = CreateClient();
        private readonly IConfigurationService _configurationService;

        public UpdateService(IConfigurationService configurationService)
        {
            _configurationService = configurationService;
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"FCZBroadcaster/{AppConstants.Version}");
            client.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true
            };
            return client;
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
        {
            var current = AppConstants.Version;
            try
            {
                // Bust CDN/cache so a new Store release + manifest bump is seen quickly
                var url = $"{AppConstants.UpdateManifestUrl}?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
                using var response = await Http.GetAsync(url, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult
                    {
                        UpdateAvailable = false,
                        CurrentVersion = current,
                        Error = $"Update check HTTP {(int)response.StatusCode}"
                    };
                }

                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var manifest = JsonSerializer.Deserialize<UpdateManifest>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version))
                {
                    return new UpdateCheckResult
                    {
                        UpdateAvailable = false,
                        CurrentVersion = current,
                        Error = "Invalid update manifest"
                    };
                }

                var latest = manifest.Version.Trim();
                var available = IsNewerVersion(latest, current);

                // Don't nag again for a version the user already dismissed
                var skipped = _configurationService.Settings.SkippedUpdateVersion;
                if (available &&
                    !string.IsNullOrWhiteSpace(skipped) &&
                    string.Equals(skipped.Trim(), latest, StringComparison.OrdinalIgnoreCase))
                {
                    available = false;
                }

                _configurationService.Settings.LastUpdateCheckUtc = DateTime.UtcNow;
                try { _configurationService.SaveSettings(); } catch { /* ignore */ }

                return new UpdateCheckResult
                {
                    UpdateAvailable = available,
                    CurrentVersion = current,
                    LatestVersion = latest,
                    Title = string.IsNullOrWhiteSpace(manifest.Title)
                        ? "Update available"
                        : manifest.Title.Trim(),
                    Notes = manifest.Notes?.Trim() ?? string.Empty,
                    StoreUrl = string.IsNullOrWhiteSpace(manifest.StoreUrl)
                        ? AppConstants.DefaultStoreUrl
                        : manifest.StoreUrl.Trim(),
                    WebUrl = manifest.WebUrl?.Trim() ?? string.Empty
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    UpdateAvailable = false,
                    CurrentVersion = current,
                    Error = ex.Message
                };
            }
        }

        public void OpenUpdatePage(UpdateCheckResult result)
        {
            // The manifest comes from the internet: only ever open Store links or https web pages,
            // never file paths, UNC shares or other protocols (protects users if the site is compromised).
            var url = IsSafeLaunchUrl(result.StoreUrl) ? result.StoreUrl!
                : IsSafeLaunchUrl(result.WebUrl) ? result.WebUrl!
                : AppConstants.DefaultStoreUrl;

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch
            {
                // Fallback to web search if ms-windows-store: protocol fails
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "https://apps.microsoft.com/search?query=FCZ%20Broadcaster",
                        UseShellExecute = true
                    });
                }
                catch { /* ignore */ }
            }
        }

        internal static bool IsSafeLaunchUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
            if (uri.Scheme.Equals("ms-windows-store", StringComparison.OrdinalIgnoreCase)) return true;
            return uri.Scheme == Uri.UriSchemeHttps && !uri.IsUnc && !string.IsNullOrEmpty(uri.Host);
        }

        /// <summary>Returns true if <paramref name="latest"/> is greater than <paramref name="current"/>.</summary>
        public static bool IsNewerVersion(string latest, string current)
        {
            if (!TryParseVersion(latest, out var latestV))
                return false;
            if (!TryParseVersion(current, out var currentV))
                return true;
            return latestV > currentV;
        }

        private static bool TryParseVersion(string value, out Version version)
        {
            version = new Version(0, 0, 0, 0);
            if (string.IsNullOrWhiteSpace(value))
                return false;

            var cleaned = value.Trim();
            var space = cleaned.IndexOf(' ');
            if (space > 0) cleaned = cleaned[..space];
            cleaned = cleaned.TrimStart('v', 'V');

            // Accept 2.3.0 or 2.3.0.0
            if (Version.TryParse(cleaned, out version!))
                return true;

            var parts = cleaned.Split('.');
            if (parts.Length >= 2 &&
                int.TryParse(parts[0], out var major) &&
                int.TryParse(parts[1], out var minor))
            {
                var build = parts.Length > 2 && int.TryParse(parts[2], out var b) ? b : 0;
                var rev = parts.Length > 3 && int.TryParse(parts[3], out var r) ? r : 0;
                version = new Version(major, minor, build, rev);
                return true;
            }

            return false;
        }
    }
}
