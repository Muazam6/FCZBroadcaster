# FCZ Broadcaster

A Windows radio studio for **FriendChatZone (FCZ)** RJs and DJs: two music decks, a microphone, a caller mode for live callers, and streaming to Icecast / Shoutcast servers, with the FCZ chatroom built in on the right.

**Current version: 3.2.0**

## Features

- **Studio screen**: connect & go live, microphone on/off with level meter, Normal / Caller show mode, both decks and the play queue in one place
- **Two decks + Auto-DJ**: pause/resume, shuffle, repeat, play-from-queue on an empty deck, per-deck "mute on my headphones only"
- **Caller mode**: callers' audio mixed into the stream, with its own on/off switch, volume and level meter
- **Streaming**: multiple Icecast / Shoutcast servers, connection test, automatic reconnect, station profiles
- **Audio**: EQ, compressor, noise gate, limiters, voice effects, auto-duck
- **Recording** (MP3 / WAV), play history, broadcast session history, logs and diagnostics
- **On-air profile**: RJ / DJ name and picture in the header
- **Themes**: light (Cream default, White) and dark; settings save automatically
- **Hotkeys and push-to-talk**, update notifications

## Requirements

- Windows 10 (1809+) or Windows 11, x64
- Microsoft Edge WebView2 Runtime (the installer adds it)
- To build: .NET 8 SDK or newer

## Building

From the `FCZBroadcaster` folder:

| Script | What it does |
| --- | --- |
| `RUN_FCZ_TEST.cmd` | Builds a Release copy and opens it for testing |
| `build_v3.cmd` | Compile check only (log in `build_v3_log.txt`) |
| `build_release_v3.cmd` | Builds the EXE installer (`installer_output\`) and the Microsoft Store MSIX (`store-packaging\output\`) |

The EXE installer needs [Inno Setup 6](https://jrsoftware.org/isinfo.php). The MSIX is built with the Windows SDK tools; Microsoft signs it when uploaded to Partner Center.

## Releasing an update

1. Bump the version in `FCZBroadcaster.csproj`, `Properties/AssemblyInfo.cs`, `FCZBroadcaster_Setup.iss`, `build_installer.ps1`, and `store-packaging/Package.appxmanifest` + `partner-identity.json`.
2. Run `build_release_v3.cmd`.
3. Upload the `.msix` to Partner Center; share the `_Setup.exe`.
4. After the Store approves it, upload `update-manifest.json` (with the new version) to `https://friendchatzone.com/updates/fcz-broadcaster.json` so existing users get the in-app update notice.

See `CHANGES-v3.2.0.md` and the other `CHANGES-*.md` files for release notes.

## License

MIT, see [LICENSE](LICENSE).
