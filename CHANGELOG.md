# Changelog

All notable changes to TV Beam are documented here. The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [1.6.2] - 2026-12-25

### Fixed
- **Linux:** the picture on the TV froze when a setting was changed while casting, for example from the main screen to *TV as an extra screen*. TV Beam now waits 5 seconds before it casts to the same TV again.

The phone, TV and Windows apps work as in 1.6.1.

## [1.6.1] - 2026-12-25

### Fixed
- **Linux, TV as an extra screen:** the picture on the TV froze when the screens were rearranged or scaled in the display settings while casting. Windows moved to the TV didn't show up there.
- **Linux, TV as an extra screen:** the processor now encodes the picture instead of the graphics card, because a still picture was reported with Intel graphics. The cause there is not confirmed yet. Mirroring a monitor still uses the graphics card.

The phone, TV and Windows apps work as in 1.6.0.

## [1.6.0] - 2026-12-25

### Added
- **Linux app for Ubuntu and Debian** as a `.deb` package, for Ubuntu 24.04, 26.04 and 26.10 and Debian 13. See [Linux app](README.md).
- **GNOME 46 to 51** instead of only GNOME 51.
- **KDE Plasma 6 and other Wayland desktops** get a small window and an icon in the system tray. The desktop asks once which screen to share.

### Fixed
- Linux: in some networks, it could take several seconds longer until the TV was found.

### Changed
- The GNOME extension in `linux/extension` is now licensed under the GPL 2.0 or later. Everything else stays under the PolyForm Noncommercial License.

The phone, TV and Windows apps work as in 1.5.0.

## [1.5.0] - 2026-12-24

### Added
- **Linux app for NixOS with GNOME 51.** TV Beam sits in the quick settings menu: one click casts to the last TV, the arrow opens the list of TVs and the settings. It mirrors a monitor or adds the TV as an extra screen, sends the sound to the TV, to both or not at all, and has the same three quality levels as the other apps. Installed as a flake with a NixOS module, see [Linux app](README.md). The command `tv-beam` does the same from a terminal or a keyboard shortcut.

The phone, TV and Windows apps work as in 1.4.4.

## [1.4.4] - 2026-12-22

### Fixed
- **Phone: sound no longer drops out mid-session.** The audio capture thread used to die permanently on a single transient error (audio route change, Bluetooth connect/disconnect, audio server hiccup). It now retries for up to one second before giving up, so brief glitches no longer kill the sound for the rest of the cast.
- **Phone: sound recovers faster after Wi-Fi congestion.** When the network can't keep up and queued video frames are discarded, stale audio packets that were stuck behind the video are now discarded too. Fresh audio arrives in sync with the new picture instead of being blocked by old audio filling the queue.
- **TV: fewer audio glitches on a choppy connection.** The receiver used to pause and flush its audio track after just 200 ms without data, then had to rebuffer before playing again. It now stays in play state for up to one second (the hardware produces silence on its own), so brief Wi-Fi hiccups don't cause repeated stop/start cycles.

## [1.4.3] - 2026-12-15

### Added
- **Open-source licenses:** at the bottom of the phone app, and with OK on the idle screen of the TV app. They are included in the APKs, so this works offline.
- **Windows:** releases include the source code of the shipped FFmpeg version, as the LGPL requires.

### Security
- **Android:** releases are signed with a private key stored as GitHub secrets. Until 1.4.2 they used the public key from this repository. **Uninstall the phone and TV app once before installing the next version.**

## [1.4.2] - 2026-12-14

### Changed
- Logo without the soft circle behind the screen.

## [1.4.1] - 2026-12-14

### Fixed
- **Windows, TV as an extra screen:** if Windows remembered *Duplicate* or *PC screen only* for this set of monitors, the extra screen wasn't added ("Windows didn't add the extra screen"). TV Beam now switches Windows to *Extend*, like Win+P does. Each attempt is logged to `%APPDATA%\TV Beam\extra-screen.log`, and the error message names that file.

### Changed
- New logo in the style of the other apps (gradient tile, white screen with cast waves, yellow accent) for the phone app, TV app and banner, Windows app and README.

## [1.4.0] - 2026-12-14

### Added
- **Windows: TV as an extra screen.** New option under *Screen*: *TV as an extra screen (extends the desktop)*. While casting, the TV behaves like a second monitor (drag windows onto it, the mouse moves across), in exactly the TV's resolution so nothing is scaled. It is plugged in when casting starts and removed when it ends, also if TV Beam closes unexpectedly.
  - Uses the free, signed [Parsec Virtual Display Driver](https://github.com/nomi-san/parsec-vdd). It is not bundled: on first use TV Beam downloads the official installer from Parsec, verifies its checksum and Parsec's signature, and installs it after Windows asks for permission. Controlling it needs no admin rights.

## [1.3.0] - 2026-12-09

### Added
- **Choose where the sound plays** (phone and Windows): *Sound plays on* **TV**, **Both** or **Phone/PC**, replacing the on/off switch. Before, the sound always played on the TV *and* on the phone or PC at the same time.
  - **TV** (new default): the phone's media sound / the PC speakers are muted while casting and unmuted when it ends (also after a crash, at the next start).
  - **Both**: as before.
  - **Phone/PC**: only the picture goes to the TV (was "Send audio" off).
  - Windows now captures the sound per app (WASAPI process loopback, Windows 10 2004+), which muting the speakers doesn't affect.

### Changed
- **The TV receiver is now a reusable library** (`receiver-core`). `ReceiverEngine` bundles the stream server, discovery (mDNS and UDP), hardware decoding and sound without any UI, so other TV apps can embed TV Beam, for example a launcher that keeps the receiver running in the background. The TV app works exactly as before.

## [1.2.0] - 2026-12-03

### Added
- **Windows installer** (`TVBeam-Windows-Setup-x.y.z.exe`): installs TV Beam to *Program Files* with a Start menu entry (desktop icon optional), sets up the Windows Firewall rule TVs need to answer the search (UDP, local network only), and can be removed again via *Settings → Apps*. Updates install over the old version and keep your settings. The single-file exe is still available as `TVBeam-Windows-Portable-x.y.z.exe`.

### Fixed
- **Windows: TVs are found automatically again.** The UDP search listened on a socket that wasn't bound yet, so .NET stopped the receiver right away and only the manual IP address worked. The socket is now bound first, Windows' "port unreachable" errors from other devices no longer interrupt receiving, and the search restarts itself after network changes.
- **Sharper picture when the screen resolution differs from the TV's.** Stream sizes were rounded to multiples of 16, so 1080 became 1072 (and 1366 became 1360) and the TV had to stretch the whole picture by a few pixels. Now the picture is fitted exactly to the TV's panel (e.g. 2560×1440 → 1920×1080, 1920×1200 → 1728×1080), and screens smaller than the TV are scaled up on the PC with a sharp Lanczos filter instead of by the TV. Applies to the phone app too (rounded only as far as its encoder requires).
- **Correct colours at every resolution (Windows).** The stream now states its colour space; before, the TV guessed it from the resolution, which shifted colours slightly.

### Changed
- **Windows app is much lighter on CPU and memory:**
  - The screen is scaled on the GPU, and with NVIDIA, AMD and Intel graphics the picture goes straight to the hardware encoder without ever being copied through RAM (fallbacks: GPU scaling with one copy, CPU scaling, GDI). The method that worked is remembered for next time.
  - Video and audio buffers are reused instead of allocated per frame; each frame is copied exactly once on its way to the network.
  - The encoder test runs only once, not at every start (repeated when FFmpeg or the graphics hardware changes).
  - The TV search pauses while you are casting, and the window no longer animates while live (each redraw was extra work for capture and encoder).
  - The installed app is precompiled (ReadyToRun) and starts without unpacking anything.

## [1.1.1] - 2026-12-03

### Changed
- **The Windows app is now a single `.exe`** (`TVBeam-Windows-x.y.z.exe`): download, double-click, done. .NET and FFmpeg are built in, so nothing needs to be installed and there is no ZIP to extract. The licenses of the included software can be opened from the link at the bottom of the window.

## [1.1.0] - 2026-12-03

### Added
- **Windows app** (Windows 10/11, 64-bit): mirrors the PC screen with sound to the same TV app.
  - GPU screen capture (Desktop Duplication) with GDI as fallback, choice of monitor.
  - Hardware H.264 encoding via NVIDIA NVENC, Intel Quick Sync, AMD AMF or Windows Media Foundation, picked automatically.
  - System sound via WASAPI loopback. Fluent design that follows the Windows light/dark mode.
- **QR code on the TV**: if the TV isn't found automatically, scan the code on the TV screen with the phone app (or the camera app) instead of typing the IP address. No camera permission needed.
- **Quick Settings tile** on the phone: start and stop mirroring to the last TV right from the notification shade. Android 13+ offers to add it from the app.
- French, Spanish, Italian and Dutch, in addition to English and German.

### Fixed
- **TVs are now found on many more networks.** Besides mDNS, the apps now also search via UDP (broadcast and a direct query to every address of the local subnet), which works with routers, mesh systems and TVs that filter multicast.
- Discovery could stop for good when the system never answered an mDNS lookup.
- The middle *Picture quality* button was far too wide in German ("Ausgewogen"); labels now shrink to fit.

### Changed
- The project is now called just **TV Beam**. Release files are named `TVBeam-Phone-x.y.z.apk`, `TVBeam-TV-x.y.z.apk` and `TVBeam-Windows-x.y.z.zip`.

## [1.0.0] - 2026-12-03

First release.

### Added
- **Phone app** (Android 10+): mirrors the entire screen to a TV on the local network.
  - Hardware H.264 encoding at up to 60 fps, three quality levels (720p / 1080p / 1440p).
  - System audio (media and games) via Android's playback capture.
  - Automatic TV discovery via mDNS, manual connection by IP address as fallback.
  - Follows rotation and foldables by restarting the encoder at the new resolution.
  - Picks the stream resolution to fit the TV's panel and decoder.
  - Drops stale frames instead of building up delay when Wi-Fi is congested.
  - Persistent notification with a stop button.
  - Material You design, light and dark mode.
- **TV app** (Google TV / Android TV, Android 8+): receives and shows the stream.
  - Hardware decoding in low-latency mode, small jitter buffer for audio.
  - Start screen shows the TV's name and IP address.
  - Appears in the Google TV launcher with its own banner. Only ~50 KB, no libraries.
- English and German, following the system language (per-app language on Android 13+).
- License: [PolyForm Noncommercial 1.0.0](LICENSE.md). Commercial use requires a prior agreement, see [COMMERCIAL.md](COMMERCIAL.md).

[Unreleased]: ../../compare/v1.6.2...HEAD
[1.6.2]: ../../compare/v1.6.1...v1.6.2
[1.6.1]: ../../compare/v1.6.0...v1.6.1
[1.6.0]: ../../compare/v1.5.0...v1.6.0
[1.5.0]: ../../compare/v1.4.4...v1.5.0
[1.4.4]: ../../compare/v1.4.3...v1.4.4
[1.4.3]: ../../compare/v1.4.2...v1.4.3
[1.4.2]: ../../compare/v1.4.1...v1.4.2
[1.4.1]: ../../compare/v1.4.0...v1.4.1
[1.4.0]: ../../compare/v1.3.0...v1.4.0
[1.3.0]: ../../compare/v1.2.0...v1.3.0
[1.2.0]: ../../compare/v1.1.1...v1.2.0
[1.1.1]: ../../compare/v1.1.0...v1.1.1
[1.1.0]: ../../compare/v1.0.0...v1.1.0
[1.0.0]: ../../releases/tag/v1.0.0
