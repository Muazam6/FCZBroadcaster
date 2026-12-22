using System.Collections.Generic;
using System.Windows.Media;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.Configuration
{
    public interface IThemeService
    {
        IReadOnlyList<AppTheme> AvailableThemes { get; }
        AppTheme CurrentTheme { get; }

        void ApplyTheme(string? key);
        void SetTheme(bool isDark);
        void SetPrimaryColor(Color color);
        void ApplyPolishDecorTheme(bool isDark);
        void ApplySettings();
    }
}
