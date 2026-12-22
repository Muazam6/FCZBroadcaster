using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace FCZBroadcaster.Models
{
    /// <summary>
    /// A selectable app theme. <see cref="Key"/> is what gets saved in settings
    /// ("Light"/"Dark" are kept for compatibility with settings saved by older versions).
    /// </summary>
    public sealed class AppTheme
    {
        public string Key { get; }
        public string DisplayName { get; }
        public string Description { get; }
        public bool IsDark { get; }
        public Color Primary { get; }
        public Color Accent { get; }
        public Color BackgroundTop { get; }
        public Color BackgroundBottom { get; }
        public Color Surface { get; }

        public SolidColorBrush PrimaryBrush => Freeze(new SolidColorBrush(Primary));
        public SolidColorBrush AccentBrush => Freeze(new SolidColorBrush(Accent));
        public SolidColorBrush SurfaceBrush => Freeze(new SolidColorBrush(Surface));
        public SolidColorBrush BackgroundBrush => Freeze(new SolidColorBrush(BackgroundBottom));
        public SolidColorBrush PreviewLineBrush => Freeze(new SolidColorBrush(
            IsDark ? Mix(Surface, Colors.White, 0.18) : Mix(Colors.White, Primary, 0.18)));
        public string ModeLabel => IsDark ? "Dark" : "Light";

        private AppTheme(string key, string displayName, string description, bool isDark,
            string primary, string accent, string backgroundTop, string backgroundBottom, string surface)
        {
            Key = key;
            DisplayName = displayName;
            Description = description;
            IsDark = isDark;
            Primary = Parse(primary);
            Accent = Parse(accent);
            BackgroundTop = Parse(backgroundTop);
            BackgroundBottom = Parse(backgroundBottom);
            Surface = Parse(surface);
        }

        // v3.1: light studio by default (cream or clean white), with the graphite dark studio as an option.
        // Colours: primary (buttons / selection), accent (meters, highlights, coloured text), backgrounds, card surface.
        // Light-theme accents are deliberately darker so coloured text stays readable on white.
        public static IReadOnlyList<AppTheme> All { get; } = new[]
        {
            new AppTheme("Cream", "Cream (light)", "Warm cream studio with FriendChatZone blue (default)", false,
                "#0B79A8", "#0A6F9C", "#FBF8F2", "#F4EFE6", "#FFFFFF"),
            new AppTheme("Light", "White (light)", "Clean bright white studio", false,
                "#0B79A8", "#0A6F9C", "#FFFFFF", "#F1F4F8", "#FFFFFF"),
            new AppTheme("LightTeal", "White – Teal", "Bright white studio with a teal accent", false,
                "#0F7D6F", "#0D7366", "#FFFFFF", "#F1F4F8", "#FFFFFF"),
            new AppTheme("LightRose", "Cream – Rose", "Warm cream studio with a rose accent", false,
                "#B23A67", "#A3345E", "#FBF8F2", "#F4EFE6", "#FFFFFF"),
            new AppTheme("Graphite", "Dark – FCZ Cyan", "Graphite dark studio with FriendChatZone cyan", true,
                "#0E86B8", "#1FB6E8", "#101317", "#0C0E12", "#171B21"),
            new AppTheme("GraphiteTeal", "Dark – Teal", "Graphite dark studio with a calm teal accent", true,
                "#14897A", "#2BC4A9", "#101317", "#0C0E12", "#171B21"),
            new AppTheme("GraphiteBlue", "Dark – Blue", "Graphite dark studio with a cool blue accent", true,
                "#3B6BD6", "#6B9BFF", "#101317", "#0C0E12", "#171B21"),
            new AppTheme("GraphiteViolet", "Dark – Violet", "Graphite dark studio with a soft violet accent", true,
                "#7A4FD6", "#A98BFF", "#101317", "#0C0E12", "#171B21"),
            new AppTheme("GraphiteAmber", "Dark – Amber", "Graphite dark studio with a warm amber accent", true,
                "#B8741A", "#F2A33A", "#101317", "#0C0E12", "#171B21"),
            new AppTheme("GraphiteRose", "Dark – Rose", "Graphite dark studio with a rose accent", true,
                "#B8406E", "#F06C9B", "#101317", "#0C0E12", "#171B21"),
        };

        public const string DefaultKey = "Cream";

        /// <summary>Maps theme keys saved by older versions to a current theme.</summary>
        public static string MigrateLegacyKey(string? key) => (key ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "emerald" => "GraphiteTeal",
            "royalpurple" => "GraphiteViolet",
            "rose" => "GraphiteRose",
            "sunset" or "carbon" => "GraphiteAmber",
            "midnight" => "GraphiteBlue",
            "dark" => "Graphite",
            var k when All.Any(t => t.Key.Equals(k, System.StringComparison.OrdinalIgnoreCase)) =>
                All.First(t => t.Key.Equals(k, System.StringComparison.OrdinalIgnoreCase)).Key,
            _ => DefaultKey
        };

        public override string ToString() => DisplayName;

        public static AppTheme Find(string? key) =>
            All.FirstOrDefault(t => string.Equals(t.Key, key, System.StringComparison.OrdinalIgnoreCase)) ?? All[0];

        public static Color Mix(Color a, Color b, double t)
        {
            byte L(byte x, byte y) => (byte)(x + (y - x) * t + 0.5);
            return Color.FromRgb(L(a.R, b.R), L(a.G, b.G), L(a.B, b.B));
        }

        private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        private static SolidColorBrush Freeze(SolidColorBrush b)
        {
            b.Freeze();
            return b;
        }
    }
}
