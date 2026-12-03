# Changelog

All notable changes to TV Beam are documented here. The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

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

[Unreleased]: ../../compare/v1.0.0...HEAD
[1.0.0]: ../../releases/tag/v1.0.0
