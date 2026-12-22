namespace FCZBroadcaster.Models
{
    public sealed class UpdateCheckResult
    {
        public bool UpdateAvailable { get; init; }
        public string CurrentVersion { get; init; } = AppConstants.Version;
        public string LatestVersion { get; init; } = AppConstants.Version;
        public string Title { get; init; } = "Update available";
        public string Notes { get; init; } = string.Empty;
        public string StoreUrl { get; init; } = string.Empty;
        public string WebUrl { get; init; } = string.Empty;
        public bool HasStorePackageUpdate { get; init; }
        public string? Error { get; init; }
    }

    /// <summary>Remote JSON published when a new Store/EXE release ships.</summary>
    public sealed class UpdateManifest
    {
        public string Version { get; set; } = string.Empty;
        public string Title { get; set; } = "FCZ Broadcaster update available";
        public string Notes { get; set; } = string.Empty;
        public string StoreUrl { get; set; } = string.Empty;
        public string WebUrl { get; set; } = string.Empty;
    }
}
