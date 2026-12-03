# Changelog

All notable changes to TV Beam are documented here. The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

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

[Unreleased]: ../../compare/v1.1.1...HEAD
[1.1.1]: ../../compare/v1.1.0...v1.1.1
[1.1.0]: ../../compare/v1.0.0...v1.1.0
[1.0.0]: ../../releases/tag/v1.0.0
