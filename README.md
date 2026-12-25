<p align="center">
  <img src="docs/icon.png" width="128" alt="TV Beam icon">
</p>

<h1 align="center">TV Beam</h1>

<p align="center">
  <b>Mirrors your phone's or PC's entire screen, with sound, to Google TV</b><br>
  directly over your local network: <b>no Google Home app, no Google account, no cloud</b>.
</p>

<p align="center">
  <a href="../../releases/latest"><b>⬇ Download the latest release</b></a>
</p>

---

## Contents

- [Screenshots](#screenshots)
- [Features](#features)
- [Why a TV app?](#why-a-tv-app)
- [Installation](#installation)
- [Usage](#usage)
- [Windows app](#windows-app)
- [Linux app](#linux-app)
- [How it works](#how-it-works)
- [Permissions & privacy](#permissions--privacy)
- [Limitations](#limitations)
- [Troubleshooting](#troubleshooting)
- [Languages](#languages)
- [Development](#development)
- [License](#license)

> 🌍 The apps are available in **English, German, French, Spanish, Italian and Dutch** and follow your system language. See [Languages](#languages).

## Screenshots

<table>
  <tr>
    <td align="center" width="25%"><img src="docs/screenshots/compose/idle-en.png" width="200" alt="TV Beam on the phone: two TVs found on the network"></td>
    <td align="center" width="25%"><img src="docs/screenshots/compose/live-dark.png" width="200" alt="TV Beam in dark mode while mirroring to the living room TV"></td>
    <td align="center" width="50%"><img src="docs/screenshots/tv.png" width="400" alt="TV Beam start screen on the TV with name, IP address and QR code"></td>
  </tr>
  <tr>
    <td align="center"><b>Pick a TV</b><br>TVs are found automatically</td>
    <td align="center"><b>Live</b><br>Mirroring at 60 fps</td>
    <td align="center"><b>On the TV</b><br>Name, IP address and a QR code to connect</td>
  </tr>
</table>

<table>
  <tr>
    <td align="center" width="50%"><img src="docs/screenshots/windows-idle.png" width="340" alt="TV Beam for Windows: TVs in the network, screen and quality settings"></td>
    <td align="center" width="50%"><img src="docs/screenshots/windows-live.png" width="340" alt="TV Beam for Windows while mirroring to the living room TV"></td>
  </tr>
  <tr>
    <td align="center" colspan="2"><b>Windows app</b>: mirror your PC to the same TV app</td>
  </tr>
</table>

<sub>Rendered from the real app UI (phone and Windows); the TV screen is a rendering of its layout. Device names and addresses are examples.</sub>

## Features

- 📱 **Entire screen**: everything on your phone appears on the TV, including the home screen, apps, games and videos.
- 💻 **Windows too**: the Windows app mirrors your PC (any monitor) to the same TV app, with sound, or turns the TV into an **extra screen** that extends your desktop. See [Windows app](#windows-app).
- 🐧 **Linux too**: on Ubuntu, Debian and NixOS. GNOME users control TV Beam right from the **quick settings menu**, KDE Plasma users from a small window and the system tray. See [Linux app](#linux-app).
- 🔊 **With sound, where you want it**: *Sound plays on* **TV** (the phone or PC stays silent), **Both**, or **Phone/PC** (only the picture goes to the TV).
- 📡 **Local only**: phone and TV talk directly over your Wi-Fi. Nothing leaves your network.
- ⚡ **Low latency**: hardware H.264 encoding at up to 60 fps and hardware decoding in low-latency mode. On a congested Wi-Fi, stale frames are dropped instead of building up delay.
- 🔍 **Finds your TV automatically** via mDNS *and* a direct UDP search, so it also works with routers and mesh systems that block multicast.
- 📷 **QR code fallback**: if the TV still isn't listed, scan the code on the TV screen, or type its IP address.
- 🟦 **Quick Settings tile**: start and stop mirroring to your last TV right from the notification shade.
- 🔄 **Rotation & foldables**: portrait shows with side bars, landscape fills the TV. The stream adapts on the fly.
- 🎚️ **Three quality levels**: Smooth (720p), Balanced (1080p) and Maximum (1440p), capped automatically to what your TV can display and decode.
- 🪶 **Lightweight**: the TV app is under **100 KB**. The phone app is about 2 MB.
- 🎨 **Material You** on the phone and **Fluent** on Windows: light and dark mode, following the system.

## Why a TV app?

Google TV only accepts screen mirroring from phones through Google Cast, and on most phones (including Samsung, whose *Smart View* uses Miracast, which Google TV doesn't support) that requires the Google Home app. TV Beam avoids this entirely with its own small receiver app on the TV:

| App | Install on | Requires |
|---|---|---|
| `TVBeam-TV-x.y.z.apk` | your Google TV / Android TV | Android 8 or newer |
| `TVBeam-Phone-x.y.z.apk` | your phone | Android 10 or newer |
| `TVBeam-Windows-Setup-x.y.z.exe` | your PC (optional) | Windows 10/11, 64-bit |
| `TVBeam-Linux-x.y.z.deb` | your Linux PC (optional) | Ubuntu 24.04 or newer, Debian 13, with [GNOME or KDE Plasma 6](#linux-app) |
| `github:marvinramm/TV-Beam` ([flake](#nixos)) | your NixOS PC (optional) | NixOS 26.11 with GNOME 51 or Plasma 6 |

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
   adb install TVBeam-TV-1.1.0.apk
   ```
   Confirm the debugging prompt on the TV.

**Option B: without a computer**

1. Install **Downloader** (by AFTVnews) from the Play Store on your TV.
2. Allow it to install apps: *Settings → Apps → Security & restrictions → Unknown sources → Downloader*.
3. In Downloader, enter the download link of `TVBeam-TV-x.y.z.apk` from the [latest release](../../releases/latest) and install it.

### 2. Phone app

1. Download `TVBeam-Phone-x.y.z.apk` from [**Releases**](../../releases/latest) to your phone.
2. Open it and allow installing from this source when Android asks.
3. To update, install the new version over the old one. Your settings are kept.

## Usage

1. Open **TV Beam on the TV**. It shows *Ready to receive*, the TV's name and IP address, and a QR code.
2. Open **TV Beam on the phone**. The TV appears in the list within a few seconds. Tap it.
   - Not listed? Tap **Scan QR code on the TV** and point the phone at the TV, or type the IP address shown on the TV. The phone's camera app can also open the QR code directly.
3. Allow notifications and audio recording (only needed for sound), then choose **Entire screen** and **Start** in Android's dialog.
4. To stop, use **Stop streaming** in the app, the **Stop** button in the notification, or the red recording indicator in the status bar.

**Quick Settings tile:** On Android 13+ the app offers to add a *TV Beam* tile (or add it yourself by editing the Quick Settings panel). Tapping it mirrors to the TV you used last; tapping it again stops.

## Windows app

The Windows app mirrors your PC screen, with sound, to the same TV app.

1. Download **`TVBeam-Windows-Setup-x.y.z.exe`** from [**Releases**](../../releases/latest), run it and follow the installer. It installs TV Beam to *Program Files* with a Start menu entry and adds a Windows Firewall rule so TVs can answer the search (UDP, from the local network only). Updates install over the old version; uninstall via *Settings → Apps*.
   - Windows SmartScreen may warn about an app from an unknown publisher, because the installer isn't code-signed. Click **More info → Run anyway**.
   - Prefer no installation? `TVBeam-Windows-Portable-x.y.z.exe` is the same app in a single file (~100 MB, unpacks itself on first start). Then allow TV Beam for **private networks** when Windows asks.
2. Start **TV Beam**, pick the monitor, quality and sound in the settings, then click **Cast** next to your TV (or enter its IP address).

**TV as an extra screen:** choose *TV as an extra screen (extends the desktop)* under *Screen*. While casting, the TV then behaves like a second monitor: drag windows onto it, the mouse moves across, and it uses exactly the TV's resolution (1920×1080 for a Full HD TV, so nothing is scaled). When you stop, the screen disappears again and its windows move back.
- This uses the free [Parsec Virtual Display Driver](https://github.com/nomi-san/parsec-vdd) (signed, by Parsec). It is not included in TV Beam: the first time, click **Install driver**; TV Beam downloads the official installer from Parsec, checks its signature and installs it (Windows asks for permission once). After that no admin rights are needed.
- If TV Beam closes unexpectedly, the driver removes the extra screen by itself within about a second.
- To remove the driver: *Settings → Apps → Parsec Virtual Display Driver → Uninstall*.

How it works: [FFmpeg](https://ffmpeg.org) (included) captures the screen on the GPU (Desktop Duplication), scales it to exactly the TV's resolution there and, with NVIDIA NVENC, AMD AMF or Intel Quick Sync, hands it to the hardware H.264 encoder without copying it through RAM. Fallbacks, tried in that order: GPU scaling with one copy, CPU scaling (Lanczos), GDI capture, and Windows' own Media Foundation encoder. The working combination is remembered. Sound is captured per app (WASAPI process loopback, Windows 10 2004+), so with *Sound plays on: TV* the PC speakers can be muted while the TV keeps the sound; they are unmuted when casting ends. With *Both*, the speaker output is captured (WASAPI loopback). The app speaks the same protocol as the phone, so the TV doesn't notice a difference.

**Sharpest picture:** TV Beam sends the picture in exactly the TV's resolution (1920×1080 for a Full HD TV) so the TV doesn't scale it again. For text, a desktop resolution that is the TV's resolution or a multiple of it (e.g. 3840×2160 for a 1080p TV) gives the cleanest result; *Smooth* streams 720p on purpose.

## Linux app

TV Beam mirrors your Linux desktop, with sound, to the same TV app, or turns the TV into an extra screen. On GNOME you control it from the **quick settings menu** (top right corner). KDE Plasma and other Wayland desktops get a small **window and an icon in the system tray**.

<p align="center">
  <img src="docs/screenshots/linux-menu.png" width="640" alt="TV Beam in the GNOME quick settings menu: a found TV with the settings for screen, quality and sound, and the same menu while casting">
</p>
<p align="center">
  <img src="docs/screenshots/linux-kde.png" width="640" alt="TV Beam on KDE Plasma: the window with the TV in use and the settings, and the icon in the system tray">
</p>

| System | Desktop | Install |
|---|---|---|
| Ubuntu 24.04, 26.04, 26.10 | GNOME 46, 50, 51 | [`.deb` package](#ubuntu-and-debian) |
| Debian 13 | GNOME 48 | [`.deb` package](#ubuntu-and-debian) |
| Debian 13, Kubuntu 26.04, 26.10 | KDE Plasma 6 | [`.deb` package](#ubuntu-and-debian) |
| NixOS 26.11 | GNOME 51 or Plasma 6 | [flake](#nixos) |

**You need** a Wayland session, which is the default on all of these, and [TV Beam on the TV](#1-tv-app-once). Desktops that only run on X11, like Cinnamon (Linux Mint) and Xfce, don't work. There is no package for Fedora, Arch and openSUSE yet.

**What is tested:** every version runs automatically on GNOME on all systems in the table, and on KDE Plasma on NixOS, always in virtual machines or containers. The `.deb` on KDE Plasma and desktops like Sway and Hyprland use the same code, but have not been tested.

### Ubuntu and Debian

1. Download **`TVBeam-Linux-x.y.z.deb`** from [**Releases**](../../releases/latest).
2. Install it in a terminal. This also installs what it needs:
   ```bash
   cd ~/Downloads
   sudo apt install ./TVBeam-Linux-*.deb
   ```
3. **Log out and in again**, because GNOME only finds new extensions at login.
4. If *TV Beam* is missing in the quick settings menu, switch the extension on once. This is needed if you already use other extensions:
   ```bash
   gnome-extensions enable tv-beam@marvinramm.github.io
   ```

On KDE Plasma, skip steps 3 and 4 and open **TV Beam** from the application launcher.

**Update:** install the new `.deb` the same way, then log out and in again. **Remove:** `sudo apt remove tv-beam`.

### NixOS

1. Add TV Beam to the inputs of your `flake.nix`:
   ```nix
   inputs.tv-beam = {
     url = "github:marvinramm/TV-Beam/v1.6.2";
     inputs.nixpkgs.follows = "nixpkgs"; # uses the packages you already have
   };
   ```
2. Add the module to your system and switch it on:
   ```nix
   outputs = { nixpkgs, tv-beam, ... }: {
     nixosConfigurations.my-pc = nixpkgs.lib.nixosSystem {
       modules = [
         ./configuration.nix
         tv-beam.nixosModules.default
         { programs.tv-beam.enable = true; }
       ];
     };
   };
   ```
3. Rebuild, for example with `sudo nixos-rebuild switch --flake .#my-pc`. Then **log out and in again**.
4. If *TV Beam* is missing in the GNOME menu, switch it on as in step 4 above. If you manage your extensions with Home Manager, add the name there:
   ```nix
   dconf.settings."org/gnome/shell".enabled-extensions = [ "tv-beam@marvinramm.github.io" ];
   ```

**Update:** put the new version into the URL in `flake.nix`, then run `nix flake update tv-beam` and rebuild.

### Use the graphics card

Without a VA-API driver the processor encodes the video, which works but needs more power.

- **Ubuntu and Debian:** the package recommends `va-driver-all`, which `apt` normally installs with it. There is nothing to do.
- **NixOS with Intel graphics since about 2014:**
  ```nix
  hardware.graphics.extraPackages = [ pkgs.intel-media-driver ];
  ```
- AMD needs no extra package, NVIDIA needs its own driver.

`tv-beam encoders` shows what is available, the best one first. If one doesn't work, TV Beam tries the next, down to the processor. *TV as an extra screen* always uses the processor first, because a still picture was reported there with Intel graphics. Encoding on the graphics card has not been tested on real hardware yet, so [reports](../../issues) are welcome.

### Use it on GNOME

1. Open **TV Beam on the TV**.
2. Open the quick settings menu at the top right and click the **arrow** next to *TV Beam*. Your TV appears within a few seconds. Click it.
   - Not listed? Choose **Enter IP address…** and type the address shown on the TV.
3. While casting, *TV Beam* is highlighted and its icon is in the top bar. To stop, click **TV Beam** in the menu.

From the second time on, one click on *TV Beam* itself is enough: it casts to the TV you used last.

### Use it on KDE Plasma and other desktops

1. Open **TV Beam on the TV**, then **TV Beam** on the PC. Click your TV in the list, or enter its IP address.
2. The first time, your desktop asks **which screen to share**. Pick one and allow it. TV Beam remembers the answer. To change it, click **Choose another screen…**.
3. To stop, click **Stop streaming** in the window or in the menu of the tray icon.

Closing the window leaves the icon in the system tray, where you can start and stop with two clicks. Switch on **Show in the system tray after login** to have it there all the time. *Quit* in its menu ends everything. Desktops without a system tray simply close the window, and casting goes on.

### Settings

| Setting | Choices |
|---|---|
| **Screen** | *Main screen*, one of your monitors, or *TV as an extra screen*: the TV becomes a second monitor in its own resolution. Arrange it in the display settings. It disappears when you stop. |
| **Picture quality** | *Smooth* (720p), *Balanced* (1080p) or *Maximum* (1440p) |
| **Sound plays on** | *TV*: the PC is silent. *Both*: TV and PC. *PC*: only the picture goes to the TV. |

You can change settings while casting. The picture is then gone for about 6 seconds, because some TVs need a pause between two casts.

**Command line**, for example for keyboard shortcuts:

```bash
tv-beam list                    # search for TVs
tv-beam cast "Living room"      # by name or IP address, without it the TV used last
tv-beam stop
tv-beam status
tv-beam set screen extra        # quality, sound and screen, see tv-beam set --help
```

**How it works:** a small background service records the screen through PipeWire and encodes it with GStreamer. GNOME hands over the picture directly, other desktops through the desktop portal. D-Bus starts the service when it is needed, and it quits after a minute without work. With *Sound plays on: TV*, the service adds a sound output named *TV Beam* and makes it the default while casting, then puts your old output back, also after a crash. No firewall port has to be opened.

## How it works

```
 Phone                                                         TV
 MediaProjection → VirtualDisplay → H.264 encoder (HW) ─┐
 AudioPlaybackCapture → PCM 48 kHz stereo ──────────────┴─ TCP :47800 ─→ H.264 decoder (HW) → screen
                                                                          AudioTrack         → speakers
                      mDNS "_tvbeam._tcp" + UDP :47801  ←  TV announces itself / answers searches
```

- **Discovery** runs two ways at once: mDNS, and a small UDP query sent to the broadcast address and to every address in the phone's /24 subnet, which the TV answers with its name. The second way gets through networks that filter multicast. The QR code on the TV contains `tvbeam://connect?host=…&port=…&name=…`.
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
| Camera | **Not needed**: the QR scanner runs in Google Play services and only returns the scanned code |
| Foreground service + notifications | Keep mirroring when you switch apps and show the status |
| Wake lock | Keep Wi-Fi in low-latency mode while streaming |

**TV app**

| Permission | Why |
|---|---|
| Network / Wi-Fi state, multicast | Announce itself on the local network, answer searches and receive the stream |
| Wake lock | Keep Wi-Fi in low-latency mode while receiving |

## Limitations

- **Copy-protected content is black on the TV** (Netflix, Disney+, Prime Video, some banking apps). Android blocks such content for *every* screen capture, so no mirroring app can show it. Use the streaming service's own TV app instead.
- **Audio** only works for apps that allow capture (most video players, games and browsers). Calls and apps that opt out don't reach the TV; with *Sound plays on: TV* they are silent everywhere while casting, so choose *Both* for them. With *TV*, the phone's media volume is muted during casting and restored afterwards; pressing the phone's volume keys brings the phone sound back.
- **Windows:** with *Sound plays on: TV* on Windows older than 10 version 2004, the speakers are only muted if the sound device mutes in hardware (otherwise the TV would go silent too); the sound then keeps playing on the PC.
- The **TV app must be open** when you start mirroring.
- When the phone's **screen turns off**, the picture freezes.
- **Linux:** needs Wayland. When mirroring a monitor, moving pictures reach 60 frames per second on GNOME 49 and 51, but only about 40 to 60 on GNOME 46 to 48 and 50, because GNOME skips frames that come slightly early. The extra screen reaches 60 from GNOME 50 on, and fewer on GNOME 46 to 48. On GNOME, locking the screen ends the cast, because GNOME then stops every screen recording. While casting, the screen doesn't turn off by itself.
- **Windows:** copy-protected video in browsers (Netflix etc.) may also stay black, and the mouse pointer is captured as on screen.

## Troubleshooting

**The TV doesn't show up in the list**
- Is TV Beam open on the TV, showing *Ready to receive*?
- Are phone and TV on the **same network**? Guest networks and "AP isolation" / "client isolation" on the router block devices from seeing each other.
- TV Beam searches via mDNS and UDP. If neither gets through, **scan the QR code** on the TV or enter the IP address shown there.
- **Windows:** the installer sets up the firewall rule. With the portable exe, allow TV Beam for *private networks* in the Windows firewall (if you clicked *Cancel* once, Windows blocks it: *Windows Security → Firewall → Allow an app through firewall*). A VPN client on the PC can also hide the local network.

**"… can't be reached"**
Same causes as above. A firewall or a VPN on the phone can also block local connections. Pause the VPN or allow local network access in it.

**The picture stutters or lags**
- Choose **Smooth** under *Picture quality*.
- Use 5 GHz Wi-Fi, or connect the TV via Ethernet.
- Move the phone closer to the router.

**Windows: SmartScreen says "Windows protected your PC"**
The installer isn't code-signed. Click *More info → Run anyway*. Compare the file with its `.sha256` from the release if you want to be sure it's unmodified.

**Windows: the extra screen doesn't appear**
- Click *Install driver* again; if Windows asks for a restart, restart.
- TV Beam logs every attempt to `%APPDATA%\TV Beam\extra-screen.log`; attach it when reporting a problem.
- *Settings → System → Display*: the extra screen should show up as a second monitor while casting. If Windows mirrors it instead, choose *Extend these displays*.

**Windows: "No H.264 video encoder works on this PC"**
Update the graphics driver. On Windows *N* editions, install the *Media Feature Pack* (Settings → Apps → Optional features).

**Linux: *TV Beam* is not in the quick settings menu (GNOME)**
- Log out and in again after installing, then run `gnome-extensions enable tv-beam@marvinramm.github.io`.
- `gnome-extensions info tv-beam@marvinramm.github.io` shows whether GNOME found the extension and whether it reports an error.

**Linux: the picture stutters or the fan gets loud**
Run `tv-beam encoders`. If it only lists *x264*, the processor does the work: install the VA-API driver (see [Use the graphics card](#use-the-graphics-card)) or choose *Smooth*.

**Linux: something else fails**
`journalctl --user -b -g tvbeam` shows what the service did, including the encoder it used. Please attach it when reporting a problem.

**No sound**
- Is *Sound plays on* set to *TV* or *Both*, and was the audio permission allowed?
- Some apps don't allow their sound to be captured. Try a YouTube video to check.

**The TV shows a black picture but sound works**
The app on the phone is copy-protected. See [Limitations](#limitations).

## Languages

| Language | |
|---|---|
| 🇬🇧 English | default (also used for all other system languages) |
| 🇩🇪 German | |
| 🇫🇷 French | |
| 🇪🇸 Spanish | |
| 🇮🇹 Italian | |
| 🇳🇱 Dutch | |

All apps automatically use your system language. On **Android 13+** you can also pick a different language just for TV Beam: *Settings → Apps → TV Beam → Language*.

**Adding a language:** copy `sender/src/main/res/values/strings.xml` and `receiver/src/main/res/values/strings.xml` to `values-<code>/strings.xml` (e.g. `values-fr`), translate the texts (keep placeholders like `%1$s` and `%1$d`), and add the code to `localeFilters` in both `build.gradle.kts` files. The Windows texts are in `windows/src/TvBeam.Core/Strings.cs`, the Linux texts in `linux/extension/strings.json`. Corrections to existing translations are very welcome.

## Development

```bash
./gradlew assembleDebug          # debug APKs   → sender/build/outputs/apk/debug/, receiver/build/outputs/apk/debug/
./gradlew assembleRelease        # release APKs → sender/build/outputs/apk/release/, receiver/build/outputs/apk/release/
./gradlew :protocol:test         # unit tests for the wire protocol
./gradlew :sender:testDebugUnitTest -Pscreenshots   # renders the phone UI in all languages → docs/screenshots/compose/
./gradlew lintDebug              # Android Lint

cd windows
dotnet build                     # Windows app (also builds on Linux/macOS)
dotnet test                      # protocol, discovery and an end-to-end stream through FFmpeg

linux/deb/build.sh out           # Linux app for Ubuntu and Debian
nix build                        # Linux app for NixOS, with unit tests
nix build .#checks.x86_64-linux.desktop -L   # casts a real GNOME desktop between two virtual machines (needs KVM)
nix build .#checks.x86_64-linux.kde -L       # the same with KDE Plasma
```

Requirements: JDK 17+, Android SDK with platform 36; for Windows: .NET 10 SDK, and FFmpeg on the `PATH` (or `FFMPEG_PATH`) for the end-to-end tests; for Linux: Nix with flakes.

| Module / file | Purpose |
|---|---|
| `protocol/` | Pure Kotlin: handshake and packet format shared by both apps, with unit tests |
| `sender/` → `CastService.kt` | Foreground service and notification |
| `sender/` → `CastSession.kt` | MediaProjection → VirtualDisplay → encoder, rotation, resolution choice |
| `sender/` → `VideoEncoder.kt` | Hardware H.264 encoder |
| `sender/` → `AudioCapturer.kt` | System audio capture |
| `sender/` → `StreamConnection.kt` | TCP connection with backpressure and frame dropping |
| `sender/` → `TvDiscovery.kt` | TV discovery via mDNS and UDP |
| `sender/` → `CastTileService.kt` | Quick Settings tile |
| `sender/` → `ui/MainScreen.kt` | User interface (Jetpack Compose, Material 3) |
| `receiver-core/` → `ReceiverEngine.kt` | UI-free receiver: stream server, mDNS announcement, UDP discovery, decoding and sound. Can run in a background service of another TV app |
| `receiver-core/` → `StreamServer.kt` | TCP server on port 47800 |
| `receiver-core/` → `VideoDecoder.kt` | Hardware H.264 decoder in low-latency mode |
| `receiver-core/` → `AudioPlayer.kt` | PCM playback with a small jitter buffer |
| `receiver-core/` → `DiscoveryResponder.kt` | Answers UDP searches |
| `receiver/` → `ReceiverActivity.kt` | TV screen with name, IP address and QR code; shows the picture from `ReceiverEngine` |
| `windows/src/TvBeam.Core/` | Windows: protocol, FFmpeg pipeline, discovery, session (with tests in `windows/tests/`) |
| `windows/src/TvBeam.Desktop/` | Windows: WPF user interface, monitor list, system sound |
| `linux/extension/` | Linux: GNOME Shell extension with the quick settings menu |
| `linux/tvbeam/` | Linux: background service, window and command line (`mutter.py` and `portal.py` record the screen, `capture.py` encodes, `session.py` one cast, `service.py` D-Bus interface, `window.py` and `tray.py` for desktops other than GNOME) |
| `linux/deb/`, `linux/nix/` | Linux: packages, NixOS module and the desktop tests |
| `res/values*/strings.xml` | UI texts per language |

GitHub Actions builds and tests every push (artifacts **TVBeam-debug-apks** and **TVBeam-windows-screenshots**). Releases are created by the release workflow, see [docs/RELEASE.md](docs/RELEASE.md).

Changes are listed in the [CHANGELOG](CHANGELOG.md).

## License

TV Beam is **source-available** under the [PolyForm Noncommercial License 1.0.0](LICENSE.md). The only exception is the GNOME extension in [`linux/extension`](linux/extension), which is free software under the [GNU GPL 2.0 or later](linux/extension/LICENSE), like GNOME Shell itself.

| | |
|---|---|
| ✅ Private use | free |
| ✅ Modifying and further developing it for noncommercial purposes | free, as long as the license and copyright notice are kept |
| ✅ Use by noncommercial organizations (schools, charities, public institutions) | free |
| 💼 **Commercial use** (selling, monetizing, use in or by companies, paid services) | **only with a prior agreement**, e.g. a license fee or revenue share. See [COMMERCIAL.md](COMMERCIAL.md) |

Copyright © 2026 marvinramm

---

The Windows downloads include [FFmpeg](https://ffmpeg.org) (LGPL) and uses NAudio and Zeroconf (MIT). See [windows/THIRD-PARTY-NOTICES.md](windows/THIRD-PARTY-NOTICES.md).

*TV Beam is an independent project and is not affiliated with or endorsed by Google LLC, Samsung Electronics, Microsoft, Canonical, Debian, the NixOS Foundation, the GNOME Foundation or KDE e.V.. "Google TV", "Android TV", "Google Cast", "Samsung", "Windows", "Linux", "Ubuntu", "Debian", "NixOS", "GNOME" and "KDE" are trademarks of their respective owners.*
