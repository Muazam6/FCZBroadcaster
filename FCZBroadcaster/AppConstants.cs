using System.Reflection;

namespace FCZBroadcaster
{
    public static class AppConstants
    {
        /// <summary>
        /// Read from the assembly (Properties/AssemblyInfo.cs) so the version lives in one place.
        /// </summary>
        public static readonly string Version = ReadVersion();
        public static readonly string VersionDisplay = $"{Version} Studio Edition";
        public const string ProductName = "FCZBroadcaster";

        /// <summary>
        /// Hosted JSON on friendchatzone.com — upload/replace this file when a new Store release ships.
        /// Example: { "version":"2.4.0", "title":"...", "notes":"...", "storeUrl":"ms-windows-store://..." }
        /// </summary>
        public const string UpdateManifestUrl =
            "https://friendchatzone.com/updates/fcz-broadcaster.json";

        /// <summary>Opens Microsoft Store listing / search for FCZ Broadcaster.</summary>
        public const string DefaultStoreUrl =
            "ms-windows-store://search/?query=FCZ%20Broadcaster";

        private static string ReadVersion()
        {
            var asm = typeof(AppConstants).Assembly;
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plus = info.IndexOf('+'); // strip source-link commit hash if present
                return plus > 0 ? info.Substring(0, plus) : info;
            }
            var v = asm.GetName().Version;
            return v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
        }
    }
}
