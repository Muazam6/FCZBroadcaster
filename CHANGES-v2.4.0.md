# FCZ Broadcaster 2.4.0 — what changed

## Sound and mic
- **Mic capture follows the microphone's own clock.** The old timer padded short reads with silence (tiny dropouts in the voice) and slowly drifted against the mic. Blocks now go out as soon as the mic delivers them.
- **Event-driven WASAPI** with a 20 ms device buffer gives steadier, lower-latency voice. It falls back to polling mode on drivers that don't support event mode.
- **Mic auto-recovery:** after a driver hiccup or sleep/resume the mic restarts by itself. Music and the stream keep running meanwhile.
- **Default mic** now uses Windows' "Default Device" (Multimedia role) rather than the Communications device.
- **Mono-fold distortion fixed.** The old code switched between left and right channels on every sample, which made stereo/array mics sound harsh. It now follows the stronger channel with a smooth crossfade.
- **4th-order 80 Hz high-pass** removes rumble, desk thumps and plosive pops more cleanly.
- **Gentler background noise gate** (-20 dB floor) so room tone doesn't "breathe". When you enable the Noise Gate it closes harder (-30 dB).
- **No zipper noise or clicks:** the mic fader, mic mute, master fader, deck faders and auto-duck all ramp smoothly.
- **Master volume is applied before the master limiter**, so a raised master can't clip the stream or the recording.
- **The stream encoder takes 32-bit float** (no 16-bit truncation), CBR joint-stereo, and writes no bogus VBR header at the start of the stream.
- **Recordings:** MP3 is encoded from float; WAV is 16-bit with TPDF dither. Every sample is clamped, so the wrap-around "crack" on hot peaks is gone. Recording bitrate can go up to 320 kbps.
- Denormal flushing in the filters prevents CPU spikes and crackle after long silences.

## Streaming
- **"Now playing" works:** song titles from the decks are pushed to Icecast (`/admin/metadata`) and Shoutcast (`admin.cgi`, v1 and v2 `sid`). Titles are re-sent after a reconnect.
- **Each server has its own send queue and task**, so one slow server no longer causes gaps on the others. When the network falls behind, the oldest audio is dropped to stay live.
- **All servers connect at the same time** at Go Live.
- **Stop now really stops** a reconnect in progress.
- **Timeouts:** 10 s connect, 10 s handshake, 15 s stalled-send detection (which triggers a reconnect).
- **Icecast:** the reply status line is parsed properly, and errors are clear (wrong password / mount in use / not found). The real bitrate and sample rate are sent. "Username" left at its default is sent as `source`. Header values are sanitized.
- **Shoutcast** advertises the encoder's real bitrate.
- A pasted URL like `http://host:8000/` in the server field now works.

## Reliability and security
- **Settings are saved atomically** (temp file, then swap) and the previous good copy is kept as `settings.json.bak`. A damaged settings file is set aside as `settings.corrupt-*.json` and the backup is loaded, so your servers aren't lost.
- **Saves are debounced:** dragging a fader no longer rewrites settings.json dozens of times a second.
- **Stream passwords are encrypted with Windows DPAPI** in settings.json. Old plain-text passwords are migrated automatically on first save.
- **Update links are restricted:** the update file can only open Store links or https pages.
- **A UI error no longer closes the app mid-show.** It's logged and the broadcast keeps running. The app only closes if errors repeat rapidly.
- Fixed the recorder deadlocking on its own lock and leaking the previous file when a new recording started.

## Build
- **.NET 8** (.NET 7 is out of support). Adds the `System.Security.Cryptography.ProtectedData` package.
- Version 2.4.0 everywhere. `AppConstants.Version` now reads from the assembly, so there's one place to change it.
- The GitHub MSIX workflow reads the version from the .csproj instead of a hardcoded 2.0.1.

Original files are backed up in `..\backup_before_v2.4.0\`.
