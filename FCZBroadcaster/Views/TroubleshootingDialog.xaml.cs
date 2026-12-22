using System.Collections.ObjectModel;
using System.Windows;
using MaterialDesignThemes.Wpf;

namespace FCZBroadcaster.Views
{
    public partial class TroubleshootingDialog : Window
    {
        public class TroubleshootingItem
        {
            public string Question { get; set; } = string.Empty;
            public string Answer { get; set; } = string.Empty;
            public PackIconKind IconKind { get; set; }
        }

        public TroubleshootingDialog()
        {
            InitializeComponent();
            LoadTroubleshootingItems();
        }

        private void LoadTroubleshootingItems()
        {
            var items = new ObservableCollection<TroubleshootingItem>
            {
                new TroubleshootingItem
                {
                    Question = "🚀 Quick start: going live in 4 steps",
                    Answer = "1. Servers (menu) → Add server → enter host, port, mount and password → Test.\n" +
                             "2. Studio → Microphone card → click 'Mic is OFF' to turn your mic on (it starts off after every restart).\n" +
                             "3. Pick Show mode: Normal (music + mic) or Caller (also sends your callers / browser audio).\n" +
                             "4. Off air card → 'Connect & go live'. It turns red (ON AIR) and shows your show time.\n" +
                             "\n" +
                             "To stop: click 'Disconnect' in the same card.",
                    IconKind = PackIconKind.RocketLaunch
                },
                new TroubleshootingItem
                {
                    Question = "❓ Where is everything now?",
                    Answer = "The menu on the left folds to icons — hover an icon to see its name, or click ☰ to open it (it folds back after you choose).\n" +
                             "\n" +
                             "• Studio — Go live, microphone, show mode, decks, play queue and history\n" +
                             "• Live stats — levels, connection details and the custom 'now playing' title\n" +
                             "• Servers — add / test servers, automatic reconnection\n" +
                             "• Audio & effects — mic device, monitoring, caller audio, EQ, compressor, voice effects\n" +
                             "• Quality & recording — bitrate, sample rate, recording folder and format\n" +
                             "• Station profiles — optional, for running more than one station\n" +
                             "• Settings — your on-air profile, theme, startup, hotkeys, chatroom\n" +
                             "• Logs — connection and error history, diagnostics\n" +
                             "\n" +
                             "The app always opens on Studio.",
                    IconKind = PackIconKind.MapOutline
                },
                new TroubleshootingItem
                {
                    Question = "❓ Normal show vs Caller show — what's the difference?",
                    Answer = "NORMAL: music plays on your speakers and on the stream, plus your mic.\n" +
                             "\n" +
                             "CALLER: your mic, music AND the sound your PC plays (callers in the chatroom, Skype / Zoom / Discord, browser tabs) all go to the stream. Use headphones so callers don't echo.\n" +
                             "\n" +
                             "Switch: Studio → Show mode card → Normal / Caller. You can switch while live — songs keep playing.\n" +
                             "In Caller mode the caller controls appear inside the Microphone card.",
                    IconKind = PackIconKind.AccountVoice
                },
                new TroubleshootingItem
                {
                    Question = "❓ What is the 'Callers on stream' switch?",
                    Answer = "It only appears in Caller mode (inside the Microphone card).\n" +
                             "\n" +
                             "• ON — listeners hear your callers / browser audio\n" +
                             "• OFF — callers are muted on the stream; your mic and music still play\n" +
                             "\n" +
                             "The meter shows the caller's voice level while you are live, and the slider sets how loud callers are on the stream.",
                    IconKind = PackIconKind.PhoneInTalk
                },
                new TroubleshootingItem
                {
                    Question = "❓ Can't hear the caller on the stream",
                    Answer = "1. Make sure Show mode is 'Caller' (Studio).\n" +
                             "2. In the Microphone card, 'Callers on stream' must be ON and its volume above 0.\n" +
                             "3. The caller's sound must play through your normal Windows speakers / headphones (the default output device).\n" +
                             "4. Audio & effects → Browser / caller audio → check the level meter moves when the caller talks.",
                    IconKind = PackIconKind.PhoneOff
                },
                new TroubleshootingItem
                {
                    Question = "❓ Echo or feedback in Caller mode",
                    Answer = "Use headphones. With speakers, your mic picks up the caller and sends them back.\n" +
                             "Also check 'Mic monitoring' (Audio & effects) is not playing into your speakers.",
                    IconKind = PackIconKind.Headphones
                },
                new TroubleshootingItem
                {
                    Question = "❓ Microphone too quiet / too loud / 'TOO LOUD' warning",
                    Answer = "• Studio → Microphone card → Volume slider (up to 200%).\n" +
                             "• Speak normally: the meter should reach the yellow zone and only rarely touch red.\n" +
                             "• 'TOO LOUD' means the signal is already clipping before the app — lower it in Windows: Sound settings → Recording → your mic → Levels.\n" +
                             "• Audio & effects → Input device: make sure the right microphone is selected.",
                    IconKind = PackIconKind.Microphone
                },
                new TroubleshootingItem
                {
                    Question = "❓ Mic sounds distorted, noisy or has hiss",
                    Answer = "Audio & effects → Voice processing:\n" +
                             "• Rumble filter (80 Hz) removes desk bumps and hum\n" +
                             "• Mic limiter (−3 dBFS) catches shouts; Master limiter (−1 dBFS) stops the stream clipping\n" +
                             "• Noise gate (mic) silences background hiss between words — raise the threshold slightly\n" +
                             "• Compressor (mic) evens out loud and soft speech",
                    IconKind = PackIconKind.Waveform
                },
                new TroubleshootingItem
                {
                    Question = "❓ Music gets quieter when I talk",
                    Answer = "That is auto-duck. Turn it off in Studio → Microphone card → 'Lower music while I talk' (or Audio & effects → Auto-duck).",
                    IconKind = PackIconKind.VolumeLow
                },
                new TroubleshootingItem
                {
                    Question = "❓ Deck: pause then play",
                    Answer = "Pause keeps your place: the deck shows PAUSED, and Play continues from the same second.\n" +
                             "Stop (■) goes back to the start of the song.\n" +
                             "Next (⏭) loads and plays the next song from the queue.\n" +
                             "Repeat (🔁) plays the same song again without a gap, and the timer restarts from 0:00.",
                    IconKind = PackIconKind.PauseCircleOutline
                },
                new TroubleshootingItem
                {
                    Question = "❓ Mute a deck on my speakers but keep it on the stream",
                    Answer = "Click the small headphones icon at the top right of the deck (before Shuffle / Repeat).\n" +
                             "Headphones crossed out = silent on your PC, but listeners still hear it on the stream.\n" +
                             "The deck volume slider still controls how loud it is on the stream. Click again to hear it.",
                    IconKind = PackIconKind.HeadphonesOff
                },
                new TroubleshootingItem
                {
                    Question = "❓ How do I load songs onto the decks?",
                    Answer = "• Studio → Play queue → 'Add songs', or drop audio files onto the queue.\n" +
                             "• Drag a song from the queue onto Deck A or Deck B, or press ▶ next to a song.\n" +
                             "• Press ▶ on an empty deck and it takes the next song from the queue automatically.\n" +
                             "• When a deck finishes, the next song from the queue plays automatically (Auto-DJ).\n" +
                             "• Shuffle / Repeat buttons are at the top right of each deck.\n" +
                             "On small screens, scroll the Studio page down to see the whole queue.",
                    IconKind = PackIconKind.PlaylistMusic
                },
                new TroubleshootingItem
                {
                    Question = "❓ How does Play history work?",
                    Answer = "Studio → 'Play history' tab lists every song that played, with the time and deck.\n" +
                             "History is saved automatically and kept when you update the app.",
                    IconKind = PackIconKind.History
                },
                new TroubleshootingItem
                {
                    Question = "❓ Show a custom 'now playing' title (e.g. 'Live: Evening Show')",
                    Answer = "Live stats → type your title at the top → 'Send title'.\n" +
                             "Listeners see it in their players. Normally the next deck song replaces it.\n" +
                             "To keep it (e.g. your DJ name for the whole show): tick 'Lock title' under the box. Untick it to show song titles again.",
                    IconKind = PackIconKind.TextBoxEditOutline
                },
                new TroubleshootingItem
                {
                    Question = "❓ Stream won't connect / connection failed",
                    Answer = "1. Servers → press 'Test' on the server. The message tells you what's wrong.\n" +
                             "2. 'Mount in use' = someone else (or an old session) is already streaming to that mount. Wait a minute or use another mount.\n" +
                             "3. 'Authentication failed' = wrong password (Shoutcast needs only the password).\n" +
                             "4. Check host and port with your hosting provider.\n" +
                             "5. Logs page shows the exact error with the time.",
                    IconKind = PackIconKind.LanDisconnect
                },
                new TroubleshootingItem
                {
                    Question = "❓ Stream keeps dropping",
                    Answer = "Servers → Automatic reconnection: keep it ON. The app retries by itself; other servers keep streaming meanwhile.\n" +
                             "If it happens often: lower the bitrate in Quality & recording (e.g. 96 kbps), and use a wired connection if possible.\n" +
                             "Logs → 'Broadcast sessions' shows drops and reconnects.",
                    IconKind = PackIconKind.Autorenew
                },
                new TroubleshootingItem
                {
                    Question = "❓ Change stream quality (bitrate)",
                    Answer = "Quality & recording → Bitrate / Sample rate / Channels.\n" +
                             "128 kbps, 44.1 kHz stereo suits most stations; talk shows can use 64 kbps mono.\n" +
                             "Changes save automatically and are used the next time you go live.",
                    IconKind = PackIconKind.TuneVariant
                },
                new TroubleshootingItem
                {
                    Question = "❓ Recording my show",
                    Answer = "• Header → REC starts and stops recording; it shows the recording time while recording.\n" +
                             "• Quality & recording → choose the folder, format (MP3 / WAV) and MP3 bitrate.\n" +
                             "• Turn on 'Record automatically when I go live' to never forget.\n" +
                             "Files are named Prefix_YYYYMMDD_HHMMSS.",
                    IconKind = PackIconKind.RecordRec
                },
                new TroubleshootingItem
                {
                    Question = "❓ Set my RJ / DJ name and picture",
                    Answer = "Settings → 'Your on-air profile': choose RJ / DJ / Host / Presenter / Guest, type your name and pick a picture.\n" +
                             "It shows at the top right of the window (click it to change). Saved automatically.",
                    IconKind = PackIconKind.AccountCircleOutline
                },
                new TroubleshootingItem
                {
                    Question = "❓ Change the theme (light / dark)",
                    Answer = "Settings → Appearance → click a theme. It changes instantly.\n" +
                             "Light: Cream (default), White, White – Teal, Cream – Rose. Dark: FCZ Cyan, Teal, Blue, Violet, Amber, Rose.",
                    IconKind = PackIconKind.Palette
                },
                new TroubleshootingItem
                {
                    Question = "❓ Do I need to press Save in Settings?",
                    Answer = "No. Settings save automatically — a small '✓ Saved' message confirms it.\n" +
                             "'Reset to defaults…' at the bottom of Settings restores default preferences (servers, profiles, playlist and effects are kept).",
                    IconKind = PackIconKind.ContentSave
                },
                new TroubleshootingItem
                {
                    Question = "❓ What are Station profiles for?",
                    Answer = "Optional. A profile stores a whole station setup — station name, genre, which servers, and quality — so you can switch everything in one click.\n" +
                             "Only useful if you run more than one station or show. With one station you can ignore it; Servers is all you need.",
                    IconKind = PackIconKind.RadioTower
                },
                new TroubleshootingItem
                {
                    Question = "❓ Hotkeys and push-to-talk",
                    Answer = "Settings → Hotkeys: click a box and press the keys (Backspace clears).\n" +
                             "Defaults: Ctrl+Alt+M mic on/off, Ctrl+Alt+R recording, Ctrl+Alt+C chatroom panel. You can also set Go live and a push-to-talk key (hold to talk).\n" +
                             "Hotkeys work even while you type in the chatroom.",
                    IconKind = PackIconKind.KeyboardOutline
                },
                new TroubleshootingItem
                {
                    Question = "❓ Chatroom panel: resize, hide, second tab",
                    Answer = "• Drag the thin bar on the left edge of the chatroom to make it wider or narrower.\n" +
                             "• » collapses it to a strip; click the strip to bring it back (hotkey Ctrl+Alt+C).\n" +
                             "• Settings → Chatroom panel: set the name and address of the second tab, then 'Apply chatroom'.",
                    IconKind = PackIconKind.ChatProcessingOutline
                },
                new TroubleshootingItem
                {
                    Question = "❓ Chatroom is blank or not loading",
                    Answer = "• Click ↻ (reload) at the top of the chatroom.\n" +
                             "• Check your internet connection.\n" +
                             "• The chatroom needs Microsoft Edge WebView2 Runtime — the installer adds it; if it was removed, reinstall FCZBroadcaster.\n" +
                             "• Logs → System shows the WebView2 version.",
                    IconKind = PackIconKind.WebOff
                },
                new TroubleshootingItem
                {
                    Question = "❓ Closing / minimizing the window",
                    Answer = "Closing the window exits the app (if you are live it asks first).\n" +
                             "Minimizing keeps it on the taskbar. To hide it next to the clock instead, turn on Settings → 'Minimize to the system tray'.",
                    IconKind = PackIconKind.WindowMinimize
                },
                new TroubleshootingItem
                {
                    Question = "❓ Audio stutters or the PC is slow",
                    Answer = "• Close heavy apps (games, many browser tabs).\n" +
                             "• Use a lower bitrate in Quality & recording.\n" +
                             "• Turn off voice effects you don't use (Audio & effects).\n" +
                             "• The status bar at the bottom shows CPU and RAM use.",
                    IconKind = PackIconKind.Speedometer
                },
                new TroubleshootingItem
                {
                    Question = "❓ App won't start or crashes",
                    Answer = "• Restart the PC and try again.\n" +
                             "• Reinstall the latest version — your settings, servers and playlist are kept.\n" +
                             "• Logs are saved in %LOCALAPPDATA%\\FCZBroadcaster\\Logs — send them to support.\n" +
                             "• Logs page → 'Copy diagnostics' copies a report (passwords are masked).",
                    IconKind = PackIconKind.AlertCircleOutline
                },
                new TroubleshootingItem
                {
                    Question = "❓ Install / update — will I lose my settings?",
                    Answer = "No. Settings, servers (passwords stay encrypted), profiles, playlist and history are kept in %LOCALAPPDATA%\\FCZBroadcaster.\n" +
                             "Install with FCZBroadcaster_v" + AppConstants.Version + "_Setup.exe or from the Microsoft Store.\n" +
                             "Settings → 'Check for updates now' looks for a newer version.",
                    IconKind = PackIconKind.Update
                },
                new TroubleshootingItem
                {
                    Question = "ℹ️ Version " + AppConstants.Version + " - What's New?",
                    Answer = "v" + AppConstants.Version + " Highlights:\n" +
                             "✅ Lock title: keep your DJ name (or any custom title) on listeners' players\n" +
                             "✅ Repeat plays the song again with no gap\n" +
                             "✅ Deck timers follow what you actually hear, right to the end of the song\n" +
                             "✅ Fixed decks sometimes freezing or the timer stopping when songs change (Normal and Caller mode)\n" +
                             "✅ Easy Studio screen: Go live, mic, Normal/Caller mode, decks and queue in one place\n" +
                             "✅ Caller controls inside the Microphone card in Caller mode\n" +
                             "✅ Your on-air profile (RJ / DJ name and picture) in the header\n" +
                             "✅ Light Cream theme by default, dark themes in Settings → Appearance\n" +
                             "✅ Full-height chatroom on the right, compact menu that folds to icons\n" +
                             "✅ Settings save automatically\n" +
                             "✅ Deck pause → play resumes from the same spot\n" +
                             "✅ Switching Caller → Normal keeps the song playing\n" +
                             "✅ Minimize-to-tray is off by default; the app always opens on Studio\n\n" +
                             "Check your version: About page, or the title bar.",
                    IconKind = PackIconKind.Update
                }
            };

            _allItems = items;
            TroubleshootingItems.ItemsSource = items;
            UpdateResultCount(items.Count);
        }

        private System.Collections.Generic.IList<TroubleshootingItem> _allItems = new System.Collections.Generic.List<TroubleshootingItem>();

        private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            var query = SearchBox.Text?.Trim() ?? string.Empty;
            if (query.Length == 0)
            {
                TroubleshootingItems.ItemsSource = _allItems;
                UpdateResultCount(_allItems.Count);
                return;
            }

            var words = query.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
            var filtered = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(_allItems, item =>
                System.Linq.Enumerable.All(words, w =>
                    item.Question.Contains(w, System.StringComparison.OrdinalIgnoreCase) ||
                    item.Answer.Contains(w, System.StringComparison.OrdinalIgnoreCase))));
            TroubleshootingItems.ItemsSource = filtered;
            UpdateResultCount(filtered.Count);
        }

        private void UpdateResultCount(int count)
        {
            ResultCountText.Text = count == 1 ? "1 topic" : $"{count} topics";
            NoResultsPanel.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}
