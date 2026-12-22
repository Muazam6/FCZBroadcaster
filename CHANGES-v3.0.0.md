# FCZBroadcaster 3.0.0 — Studio Edition

## Interface
- New graphite studio design: dark theme, FCZ cyan accent (5 other accents in General Settings), consistent cards, buttons, inputs, slim scrollbars and a dark Windows title bar.
- Layout: top status bar (ON AIR/OFFLINE, uptime, encoder, servers, output kbps, MIC, REC, GO LIVE) · left navigation · page content · **chatroom WebView on the right**.
- Chatroom panel: resizable (width remembered), collapsible to a thin strip (stays signed in, no reload), tabs switch without reloading, back / reload / open-in-browser buttons, loading and error states with "Try again", WebView2-missing message with download link.
- Nine pages: Studio Dashboard, Broadcasting, Audio Settings, Encoder Settings, Server Connections, Station Profiles, Logs & Diagnostics, General Settings, About. Navigation can collapse to icons.
- New app icon and startup splash screen; toast notifications.
- Removed controls that did nothing: Bit-depth box, unbound buffer slider, unused "Default format" list, auto-split checkboxes, "Advanced settings coming soon", network-interface box, per-server codec list (one encoder feeds every server).

## Broadcasting & connections
- Real **Test connection** (same Icecast/Shoutcast login as Go Live, then disconnect) in the server dialog and on each server card.
- Per-server live stats: uptime, current kbps, data sent, dropped chunks, reconnect count; "Retry now" while live.
- Reconnection policy: on/off, first-retry delay, max attempts or unlimited; back-off to 60 s.
- Station identity (name, genre, description, website, public listing) sent in ice-*/icy-* headers.
- Station Profiles: identity + servers + encoder, switch in one click (not while live).
- Custom "now playing" title from the Broadcasting page.
- Stream health indicator, network loss/restore detection, end-of-broadcast confirmation, confirmation before closing while on air.

## Audio & encoder
- Stereo output meters (L/R, dB scale, peak hold, clip LED) and mic meter.
- Off-air microphone test; headphone mic monitoring (while live) with output device and volume.
- Encoder: MP3 32–320 kbps, 22.05/32/44.1/48 kHz, stereo or **mono**; validation of invalid combinations.

## Studio features
- Global hotkeys (mic, recording, chat panel, go live) and push-to-talk; configurable.
- Event log (connection, reconnect, metadata, audio device, encoder, recording) with filters, search, export, copy-diagnostics; written to `%LocalAppData%\FCZBroadcaster\Logs`. Passwords are masked.
- Broadcast session history (`sessions.json`).
- Tray menu: open, mic on/off, exit; tray balloons for problems while minimized.
- Single instance: starting the app again brings the running window to the front.

## Data & compatibility
- Settings, servers, encrypted passwords, playlist, effects, chatroom logins (WebView2 profile) are kept. First start copies the old file to `settings.v2-backup.json`.
- "Reset preferences" keeps servers, profiles, playlist and effects and saves a backup first.
- Same installer AppId (upgrades in place) and Store identity; version 3.0.0 / 3.0.0.0.
- Source backup of v2.4.0: `..\backup_before_v3.0.0\FCZBroadcaster_source_backup_before_v3.0.0.zip`.

## Build
- `build_v3.cmd` — compile check (log: build_v3_log.txt)
- `build_release_v3.cmd` — EXE installer + Store MSIX (log: release_v3_log.txt)
