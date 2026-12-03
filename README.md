<p align="center">
  <img src="docs/icon.png" width="128" alt="TV Beam icon">
</p>

<h1 align="center">TVB – TV Beam</h1>

<p align="center">
  Android app that <b>mirrors your phone's entire screen, with sound, to Google TV</b><br>
  directly over your local network: <b>no Google Home app, no Google account, no cloud</b>.
</p>

<p align="center">
  <a href="../../releases/latest"><b>⬇ Download the latest release</b></a>
</p>

---

## Contents

- [Screenshots](#screenshots)
- [Features](#features)
- [Why two apps?](#why-two-apps)
- [Installation](#installation)
- [Usage](#usage)
- [How it works](#how-it-works)
- [Permissions & privacy](#permissions--privacy)
- [Limitations](#limitations)
- [Troubleshooting](#troubleshooting)
- [Languages](#languages)
- [Development](#development)
- [License](#license)

> 🌍 The apps are available in **English and German** and follow your device's system language. See [Languages](#languages).

## Screenshots

<table>
  <tr>
    <td align="center" width="25%"><img src="docs/screenshots/home.png" width="200" alt="TV Beam on the phone: two TVs found on the network"></td>
    <td align="center" width="25%"><img src="docs/screenshots/live.png" width="200" alt="TV Beam in dark mode while mirroring to the living room TV"></td>
    <td align="center" width="50%"><img src="docs/screenshots/tv.png" width="400" alt="TV Beam start screen on the TV, showing its name and IP address"></td>
  </tr>
  <tr>
    <td align="center"><b>Pick a TV</b><br>TVs are found automatically</td>
    <td align="center"><b>Live</b><br>Mirroring at 60 fps</td>
    <td align="center"><b>On the TV</b><br>Ready to receive, with name and IP</td>
  </tr>
</table>

<sub>Renderings of the app UI. Device names and addresses are examples.</sub>

## Features

- 📱 **Entire screen**: everything on your phone appears on the TV, including the home screen, apps, games and videos.
- 🔊 **With sound**: media and game audio plays on the TV (Android 10+ playback capture).
- 📡 **Local only**: phone and TV talk directly over your Wi-Fi. Nothing leaves your network.
- ⚡ **Low latency**: hardware H.264 encoding at up to 60 fps and hardware decoding in low-latency mode. On a congested Wi-Fi, stale frames are dropped instead of building up delay.
- 🔍 **Finds your TV automatically** via mDNS. If your router blocks that, connect by IP address.
- 🔄 **Rotation & foldables**: portrait shows with side bars, landscape fills the TV. The stream adapts on the fly.
- 🎚️ **Three quality levels**: Smooth (720p), Balanced (1080p) and Maximum (1440p), capped automatically to what your TV can display and decode.
- 🪶 **Lightweight**: the TV app is about **50 KB** and uses no libraries. The phone app is about 2 MB.
- 🎨 **Material You** on the phone: follows your wallpaper colors, light and dark mode.

## Why two apps?

Google TV only accepts screen mirroring from phones through Google Cast, and on most phones (including Samsung, whose *Smart View* uses Miracast, which Google TV doesn't support) that requires the Google Home app. TV Beam avoids this entirely with its own small receiver app on the TV:

| App | Install on | Requires |
|---|---|---|
| `TVB-Phone-x.y.z.apk` | your phone | Android 10 or newer |
| `TVB-TV-x.y.z.apk` | your Google TV / Android TV | Android 8 or newer |

The TV app also runs on Android tablets, so a tablet can be a receiver too.

## Installation

### 1. TV app (once)

**Option A: ADB over Wi-Fi** (needs a computer with [Platform Tools](https://developer.android.com/tools/releases/platform-tools))

1. On the TV: *Settings → System → About → Android TV OS build*, click it **7 times** to enable developer options.
2. *Settings → System → Developer options → USB debugging*: turn it on.
3. Find the TV's IP address under *Settings → Network & Internet*.
4. On the computer:
   ```bash
   adb connect 192.168.x.x
   adb install TVB-TV-1.0.0.apk
   ```
   Confirm the debugging prompt on the TV.

**Option B: without a computer**

1. Install **Downloader** (by AFTVnews) from the Play Store on your TV.
2. Allow it to install apps: *Settings → Apps → Security & restrictions → Unknown sources → Downloader*.
3. In Downloader, enter the download link of `TVB-TV-x.y.z.apk` from the [latest release](../../releases/latest) and install it.

### 2. Phone app

1. Download `TVB-Phone-x.y.z.apk` from [**Releases**](../../releases/latest) to your phone.
2. Open it and allow installing from this source when Android asks.
3. To update, install the new version over the old one. Your settings are kept.

## Usage

1. Open **TV Beam on the TV**. It shows *Ready to receive*, plus the TV's name and IP address.
2. Open **TV Beam on the phone**. The TV appears in the list within a few seconds. Tap it.
3. Allow notifications and audio recording (only needed for sound), then choose **Entire screen** and **Start** in Android's dialog.
4. To stop, use **Stop streaming** in the app, the **Stop** button in the notification, or the red recording indicator in the status bar.

## How it works

```
 Phone                                                         TV
 MediaProjection → VirtualDisplay → H.264 encoder (HW) ─┐
 AudioPlaybackCapture → PCM 48 kHz stereo ──────────────┴─ TCP :47800 ─→ H.264 decoder (HW) → screen
                                                                          AudioTrack         → speakers
                      mDNS "_tvbeam._tcp"  ←  TV announces itself on the network
```

- When connecting, the TV tells the phone its **panel size and decoder limits**. The phone picks a stream resolution that fits both, its quality level and its own hardware encoder.
- The encoder sends **no B-frames** and repeats the last frame every 100 ms when the screen is static, so the TV never waits. Pings every second let both sides notice a lost connection quickly.
- If more than ~1.5 MB of video queues up (weak Wi-Fi), the phone **drops the backlog and requests a fresh key frame**. The picture skips briefly instead of falling further and further behind.
- On rotation, the phone **restarts the encoder at the new size** (`VirtualDisplay.resize`) and the TV re-creates its decoder.
- Audio is sent as raw PCM in 10 ms chunks. The TV keeps a jitter buffer of ~30–80 ms and trims it when it grows, so sound stays in sync with the picture.

## Permissions & privacy

TV Beam has **no analytics, no ads and no accounts**. The stream only goes to the TV you pick on your local network, and is not stored anywhere.

**Phone app**

| Permission | Why |
|---|---|
| Screen capture (asked each time) | Record the screen to send it to the TV |
| Record audio | Capture the sound of media and games (*not* the microphone) |
| Network / Wi-Fi state, multicast | Find TVs on the local network and stream to them |
| Foreground service + notifications | Keep mirroring when you switch apps and show the status |
| Wake lock | Keep Wi-Fi in low-latency mode while streaming |

**TV app**

| Permission | Why |
|---|---|
| Network / Wi-Fi state, multicast | Announce itself on the local network and receive the stream |
| Wake lock | Keep Wi-Fi in low-latency mode while receiving |

## Limitations

- **Copy-protected content is black on the TV** (Netflix, Disney+, Prime Video, some banking apps). Android blocks such content for *every* screen capture, so no mirroring app can show it. Use the streaming service's own TV app instead.
- **Audio** only works for apps that allow capture (most video players, games and browsers). Calls and apps that opt out stay silent. Sound also keeps playing on the phone; turn the phone volume down.
- The **TV app must be open** when you start mirroring.
- When the phone's **screen turns off**, the picture freezes.

## Troubleshooting

**The TV doesn't show up in the list**
- Is TV Beam open on the TV, showing *Ready to receive*?
- Are phone and TV on the **same network**? Guest networks and "AP isolation" / "client isolation" on the router block devices from seeing each other.
- Some routers block mDNS. Enter the IP address shown on the TV under **TV not found? Connect manually**.

**"… can't be reached"**
Same causes as above. A firewall or a VPN on the phone can also block local connections. Pause the VPN or allow local network access in it.

**The picture stutters or lags**
- Choose **Smooth** under *Picture quality*.
- Use 5 GHz Wi-Fi, or connect the TV via Ethernet.
- Move the phone closer to the router.

**No sound**
- Is *Send audio* turned on, and was the audio permission allowed?
- Some apps don't allow their sound to be captured. Try a YouTube video to check.

**The TV shows a black picture but sound works**
The app on the phone is copy-protected. See [Limitations](#limitations).

## Languages

| Language | |
|---|---|
| 🇬🇧 English | default (also used for all other system languages) |
| 🇩🇪 German | |

Both apps automatically use your device's system language. On **Android 13+** you can also pick a different language just for TV Beam: *Settings → Apps → TV Beam → Language*.

**Adding a language:** copy `sender/src/main/res/values/strings.xml` and `receiver/src/main/res/values/strings.xml` to `values-<code>/strings.xml` (e.g. `values-fr`), translate the texts (keep placeholders like `%1$s` and `%1$d`), and add the code to `localeFilters` in both `build.gradle.kts` files. Corrections to existing translations are very welcome.

## Development

```bash
./gradlew assembleDebug          # debug APKs   → sender/build/outputs/apk/debug/, receiver/build/outputs/apk/debug/
./gradlew assembleRelease        # release APKs → sender/build/outputs/apk/release/, receiver/build/outputs/apk/release/
./gradlew :protocol:test         # unit tests for the wire protocol
./gradlew lintDebug              # Android Lint
```

Requirements: JDK 17+, Android SDK with platform 36.

| Module / file | Purpose |
|---|---|
| `protocol/` | Pure Kotlin: handshake and packet format shared by both apps, with unit tests |
| `sender/` → `CastService.kt` | Foreground service and notification |
| `sender/` → `CastSession.kt` | MediaProjection → VirtualDisplay → encoder, rotation, resolution choice |
| `sender/` → `VideoEncoder.kt` | Hardware H.264 encoder |
| `sender/` → `AudioCapturer.kt` | System audio capture |
| `sender/` → `StreamConnection.kt` | TCP connection with backpressure and frame dropping |
| `sender/` → `TvDiscovery.kt` | mDNS discovery of TVs |
| `sender/` → `ui/MainScreen.kt` | User interface (Jetpack Compose, Material 3) |
| `receiver/` → `StreamServer.kt` | TCP server on port 47800 |
| `receiver/` → `VideoDecoder.kt` | Hardware H.264 decoder in low-latency mode |
| `receiver/` → `AudioPlayer.kt` | PCM playback with a small jitter buffer |
| `receiver/` → `ReceiverActivity.kt` | TV screen, mDNS announcement |
| `res/values*/strings.xml` | UI texts per language |

GitHub Actions builds and tests every push (artifact **TVB-debug-apks**). Releases are created by the release workflow, see [docs/RELEASE.md](docs/RELEASE.md).

Changes are listed in the [CHANGELOG](CHANGELOG.md).

## License

TV Beam is **source-available** under the [PolyForm Noncommercial License 1.0.0](LICENSE.md).

| | |
|---|---|
| ✅ Private use | free |
| ✅ Modifying and further developing it for noncommercial purposes | free, as long as the license and copyright notice are kept |
| ✅ Use by noncommercial organizations (schools, charities, public institutions) | free |
| 💼 **Commercial use** (selling, monetizing, use in or by companies, paid services) | **only with a prior agreement**, e.g. a license fee or revenue share. See [COMMERCIAL.md](COMMERCIAL.md) |

Copyright © 2026 marvinramm

---

*TV Beam is an independent project and is not affiliated with or endorsed by Google LLC or Samsung Electronics. "Google TV", "Android TV", "Google Cast" and "Samsung" are trademarks of their respective owners.*
