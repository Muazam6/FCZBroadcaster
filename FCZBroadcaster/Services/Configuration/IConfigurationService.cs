using FCZBroadcaster.Models.Configuration;

namespace FCZBroadcaster.Services.Configuration
{
    public interface IConfigurationService
    {
        AppSettings Settings { get; }
        void LoadSettings();
        /// <summary>Write settings to disk now (atomic).</summary>
        void SaveSettings();
        /// <summary>Debounced save for rapid changes such as fader drags.</summary>
        void RequestSave();
        /// <summary>Write any pending debounced change immediately.</summary>
        void FlushPendingSave();
        void ResetSettings();
    }
}
