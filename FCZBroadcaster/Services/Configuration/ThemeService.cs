using System.Collections.Generic;
using FCZBroadcaster.Models;
using MaterialDesignThemes.Wpf;
using System.Windows;
using System.Windows.Media;

namespace FCZBroadcaster.Services.Configuration
{
    public class ThemeService : IThemeService
    {
        private static readonly Color White = Colors.White;
        private static readonly Color Black = Colors.Black;

        private readonly IConfigurationService _configurationService;
        private readonly PaletteHelper _paletteHelper = new PaletteHelper();

        public ThemeService(IConfigurationService configurationService)
        {
            _configurationService = configurationService;
        }

        public IReadOnlyList<AppTheme> AvailableThemes => AppTheme.All;

        public AppTheme CurrentTheme { get; private set; } = AppTheme.All[0];

        public void SetTheme(bool isDark)
        {
            ITheme theme = _paletteHelper.GetTheme();
            theme.SetBaseTheme(isDark ? Theme.Dark : Theme.Light);
            _paletteHelper.SetTheme(theme);
        }

        public void SetPrimaryColor(Color color)
        {
            ITheme theme = _paletteHelper.GetTheme();
            theme.SetPrimaryColor(color);
            _paletteHelper.SetTheme(theme);
        }

        public void ApplySettings()
        {
            ApplyTheme(_configurationService.Settings.Theme);
        }

        public void ApplyTheme(string? key)
        {
            var t = AppTheme.Find(key);
            CurrentTheme = t;

            ITheme theme = _paletteHelper.GetTheme();
            theme.SetBaseTheme(t.IsDark ? Theme.Dark : Theme.Light);
            theme.SetPrimaryColor(t.Primary);
            theme.SetSecondaryColor(t.Accent);
            _paletteHelper.SetTheme(theme);

            ApplyStudioBrushes(t);
            try { ThemeApplied?.Invoke(t); } catch { }
        }

        /// <summary>Raised after a theme is applied (title bar, custom-drawn controls repaint).</summary>
        public static event System.Action<AppTheme>? ThemeApplied;

        public void ApplyPolishDecorTheme(bool isDark)
        {
            ApplyStudioBrushes(AppTheme.Find(isDark ? "Graphite" : "Light"));
        }

        /// <summary>
        /// Premium graphite studio palette. Every brush key used by the main window, dialogs and the
        /// older shared styles is set here, so the whole app stays consistent when the accent changes.
        /// </summary>
        private static void ApplyStudioBrushes(AppTheme t)
        {
            var r = Application.Current.Resources;
            var p = t.Primary;
            var a = t.Accent;

            bool dark = t.IsDark;
            bool cream = t.BackgroundBottom.R > t.BackgroundBottom.B + 6; // warm (cream) light themes

            Color bg0, bg1, card, cardHi, cardHi2, stroke, strokeSoft, ink, inkSoft, inkMute, live, warn, ok;
            if (dark)
            {
                bg0 = C("#0C0E12");     // window
                bg1 = C("#111419");     // navigation / chat chrome
                card = C("#161A20");    // cards
                cardHi = C("#1C2129");  // inner panels / hover
                cardHi2 = C("#232933"); // pressed / inputs
                stroke = C("#2C333E");
                strokeSoft = C("#20262E");
                ink = C("#ECEFF3");
                inkSoft = C("#B4BDC8");
                inkMute = C("#8A94A1");
                live = C("#E5484D");
                warn = C("#F5A524");
                ok = C("#3DD68C");
            }
            else if (cream)
            {
                bg0 = C("#F4EFE6");
                bg1 = C("#FBF8F2");
                card = C("#FFFFFF");
                cardHi = C("#F7F3EC");
                cardHi2 = C("#EDE7DC");
                stroke = C("#E0D8CA");
                strokeSoft = C("#EBE5DA");
                ink = C("#1E2227");
                inkSoft = C("#454C55");
                inkMute = C("#6E757E");
                live = C("#D2353B");
                warn = C("#B26A00");
                ok = C("#1B8A50");
            }
            else
            {
                bg0 = C("#F1F4F8");
                bg1 = C("#FFFFFF");
                card = C("#FFFFFF");
                cardHi = C("#F5F7FA");
                cardHi2 = C("#E8ECF1");
                stroke = C("#D9DFE7");
                strokeSoft = C("#E6EAF0");
                ink = C("#1A1F26");
                inkSoft = C("#434B56");
                inkMute = C("#6B7480");
                live = C("#D2353B");
                warn = C("#B26A00");
                ok = C("#1B8A50");
            }
            byte softA = dark ? (byte)0x26 : (byte)0x1A;

            // ---- v3 studio keys ----
            r["StudioBg0"] = Solid(bg0);
            r["StudioBg1"] = Solid(bg1);
            r["StudioCard"] = Solid(card);
            r["StudioCardHi"] = Solid(cardHi);
            r["StudioCardHi2"] = Solid(cardHi2);
            r["StudioStroke"] = Solid(stroke);
            r["StudioStrokeSoft"] = Solid(strokeSoft);
            r["StudioInkMute"] = Solid(inkMute);
            r["StudioLiveBrush"] = Solid(live);
            r["StudioLiveSoft"] = Solid(Color.FromArgb(dark ? (byte)0x2E : (byte)0x1C, live.R, live.G, live.B));
            r["StudioWarnBrush"] = Solid(warn);
            r["StudioWarnSoft"] = Solid(Color.FromArgb(softA, warn.R, warn.G, warn.B));
            r["StudioOkBrush"] = Solid(ok);
            r["StudioOkSoft"] = Solid(Color.FromArgb(softA, ok.R, ok.G, ok.B));
            r["StudioAccentSoft"] = Solid(Color.FromArgb(softA, a.R, a.G, a.B));
            r["StudioAccentSofter"] = Solid(Color.FromArgb(dark ? (byte)0x14 : (byte)0x0E, a.R, a.G, a.B));
            r["StudioPrimaryHover"] = Solid(AppTheme.Mix(p, dark ? Colors.White : Colors.Black, 0.12));
            r["StudioCardGradient"] = dark ? (Brush)Gradient(AppTheme.Mix(card, Colors.White, 0.025), card) : Solid(card);
            r["StudioHeroGradient"] = Horizontal(AppTheme.Mix(card, a, dark ? 0.10 : 0.06), card);
            r["StudioLiveGradient"] = Horizontal(AppTheme.Mix(card, live, dark ? 0.22 : 0.10), card);
            // scrollbars, meters, toasts, inputs
            r["StudioScrollThumb"] = Solid(dark ? C("#3A424D") : AppTheme.Mix(stroke, ink, 0.18));
            r["StudioScrollThumbHover"] = Solid(dark ? C("#5A6573") : AppTheme.Mix(stroke, ink, 0.38));
            r["StudioMeterOff"] = Solid(dark ? Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x16, 0x00, 0x00, 0x00));
            r["StudioMeterHold"] = Solid(dark ? C("#F2F5F8") : C("#3A424D"));
            r["StudioInputBg"] = Solid(dark ? cardHi : Colors.White);
            r["StudioToastBg"] = Solid(dark ? C("#222831") : Colors.White);
            r["StudioOnLiveText"] = Solid(dark ? C("#FF8C8F") : live);

            // ---- keys shared with dialogs and older styles ----
            r["PolishWashCool"] = Brushes.Transparent;
            r["PolishWashWarm"] = Brushes.Transparent;
            r["PolishWaveTileBrush"] = Brushes.Transparent;
            r["PolishWorkspaceGradient"] = Solid(bg0);
            r["StudioHeaderGradient"] = Horizontal(AppTheme.Mix(p, Colors.Black, 0.15), AppTheme.Mix(p, a, 0.5));
            r["StudioPrimary"] = Solid(p);
            r["StudioAccentBright"] = Solid(a);
            r["PolishCardFrost"] = Solid(card);
            r["PolishCardBorderBrush"] = Solid(stroke);
            r["PolishSplitterBrush"] = Solid(strokeSoft);
            r["PolishCardSurface"] = Solid(card);
            r["StudioDialogBackground"] = Solid(bg1);
            r["StudioInk"] = Solid(ink);
            r["StudioInkSoft"] = Solid(inkSoft);
            r["StudioBorder"] = Solid(stroke);
            r["StudioDivider"] = Solid(strokeSoft);
            r["StudioAccentLight"] = Solid(Color.FromArgb(0x22, a.R, a.G, a.B));
            r["StudioStatusFooterBg"] = Solid(bg1);
            r["StudioLiveBadgeBg"] = Solid(cardHi);
            r["StudioDataGridHeaderBg"] = Solid(cardHi);
            r["StudioDataGridAltRow"] = Solid(dark ? Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x07, 0x00, 0x00, 0x00));
            r["StudioDataGridHover"] = Solid(Color.FromArgb(0x16, a.R, a.G, a.B));
            r["StudioDataGridSelected"] = Solid(Color.FromArgb(0x30, a.R, a.G, a.B));
            r["StudioDeckToggleBg"] = Solid(cardHi);
            r["StudioDeckToggleHover"] = Solid(cardHi2);
            r["StudioMutedText"] = Solid(inkMute);
            r["StudioMicAccent"] = Solid(dark ? AppTheme.Mix(a, Colors.White, 0.15) : a);
            r["StudioChromeAccent"] = Solid(dark ? C("#6EA8FE") : C("#2F6FD0"));
            r["StudioAccent"] = Solid(a);
            r["StudioLive"] = Solid(live);
            r["StudioSignal"] = Solid(ok);
            r["StudioWarm"] = Solid(dark ? C("#F07C9A") : C("#C2456A"));
            r["StudioDeck2"] = Solid(warn);

            // Material Design surfaces used by built-in controls
            r["MaterialDesignPaper"] = Solid(card); // outlined-field hints sit on cards, so match the card colour
            r["MaterialDesignTextFieldBoxBackground"] = Solid(cardHi);
            r["MaterialDesignSelection"] = Solid(Color.FromArgb(0x30, a.R, a.G, a.B));
            r["MaterialDesignCardBackground"] = Solid(card);
            r["MaterialDesignToolBarBackground"] = Solid(bg1);
            r["MaterialDesignBody"] = Solid(ink);
            r["MaterialDesignBodyLight"] = Solid(inkSoft);
            r["MaterialDesignDivider"] = Solid(stroke);
            r["MaterialDesignTextBoxBorder"] = Solid(AppTheme.Mix(stroke, ink, 0.12));
            r["MaterialDesignCheckBoxOff"] = Solid(inkMute);
        }

        private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        private static SolidColorBrush Solid(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static LinearGradientBrush Gradient(params Color[] colors)
        {
            var stops = new GradientStopCollection();
            for (int i = 0; i < colors.Length; i++)
                stops.Add(new GradientStop(colors[i], colors.Length == 1 ? 0 : (double)i / (colors.Length - 1)));
            var b = new LinearGradientBrush(stops, new Point(0, 0), new Point(0, 1));
            b.Freeze();
            return b;
        }

        private static LinearGradientBrush Horizontal(Color from, Color to)
        {
            var b = new LinearGradientBrush(from, to, new Point(0, 0), new Point(1, 1));
            b.Freeze();
            return b;
        }
    }
}
