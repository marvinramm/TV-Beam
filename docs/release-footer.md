
---

### Installation
| File | Install on |
|---|---|
| `TVBeam-Phone-*.apk` | your phone (Android 10+) |
| `TVBeam-TV-*.apk` | your Google TV / Android TV (Android 8+) |
| `TVBeam-Windows-Setup-*.exe` | your PC (Windows 10/11, 64-bit), optional |
| `TVBeam-Windows-Portable-*.exe` | the same without installation, optional |
| `TVBeam-Linux-*.deb` | your PC with Ubuntu 24.04 or newer or Debian 13, optional, see the [instructions](REPO_URL#linux-app) |
| no download, see the [instructions](REPO_URL#nixos) | your NixOS PC, optional |

1. **TV:** install `TVBeam-TV-*.apk`, e.g. with `adb install` over Wi-Fi or the *Downloader* app. See the [README](REPO_URL#installation).
2. **Phone:** download `TVBeam-Phone-*.apk` below, open it and allow installing from this source when Android asks.
3. **PC (optional):** run `TVBeam-Windows-Setup-*.exe` (Start menu entry, firewall rule for the TV search, uninstall via *Settings → Apps*). Or use the portable exe without installing. If SmartScreen warns (not code-signed): *More info → Run anyway*.
4. If an older version is installed, it will be updated and your settings are kept. Coming from **1.4.2 or older**, uninstall the phone and TV app once first: releases are now signed with a new private key.

Use the `.sha256` files to verify that the downloads are unmodified.

Licensed under the [PolyForm Noncommercial License 1.0.0](REPO_URL/blob/main/LICENSE.md). Commercial use requires a prior agreement, see [COMMERCIAL.md](REPO_URL/blob/main/COMMERCIAL.md).
