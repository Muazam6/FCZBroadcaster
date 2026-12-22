# FCZBroadcaster 3.1.0 — "Easy Studio"

## Main screen
- New **Studio** screen (opens by default) has everything for a show in one place:
  - **Connect & go live / Disconnect**, with how many servers are connected and a shortcut to Servers.
  - **Microphone**: a big Mic ON/OFF button, level meter, volume and "lower music while I talk".
  - **Show mode**: Normal / Caller buttons, caller audio on/off and volume, and the master volume.
  - Both decks, the custom "now playing" title, and the play queue and history.
- The Studio page scrolls on short screens (for example 1366×768), so the queue is always reachable.
- The menu is simpler: Studio, Live stats, Servers, Audio & effects, Quality & recording, Station profiles, Settings, Logs, About.

## Look
- The **light Cream theme is now the default**. White, White–Teal and Cream–Rose are also available, and all the dark themes are still under Settings → Appearance.
- The window title bar, level meters, scrollbars and toasts follow the theme.
- Text is larger and settings pages are one column, so labels are no longer squeezed or cut off.
- The big Save/Reset cards are gone. **Settings save automatically**, a small "Saved" note confirms it, and there is a small "Reset to defaults…" link.

## Behaviour
- **Minimize to tray is now off by default.** Closing the window exits the app; minimizing keeps it on the taskbar.
- When upgrading, the theme is set to Cream once and tray mode is turned off once. Both can be changed back in Settings.

## Fixes
- **Deck pause → play now resumes from the same point.** Before, it restarted the song, mainly while on air or after a show-mode switch.
- **Switching Caller → Normal no longer stops the playing song.** Decks keep playing, and a paused deck stays paused.
- A paused deck now shows **PAUSED**.
