# Creating a release

Releases are built by GitHub Actions (`.github/workflows/release.yml`). Each release contains two APKs, `TVBeam-Phone-x.y.z.apk` and `TVBeam-TV-x.y.z.apk`, plus the Windows app as installer `TVBeam-Windows-Setup-x.y.z.exe` and as portable single exe `TVBeam-Windows-Portable-x.y.z.exe`. The Linux app comes as `TVBeam-Linux-x.y.z.deb`. NixOS builds it from the tagged source (`flake.nix`).

## Steps

1. Bump the version in **both** `sender/build.gradle.kts` and `receiver/build.gradle.kts`:
   - `versionCode` must be **higher** than in the previous release, otherwise Android rejects the update.
   - `versionName` is the displayed version, e.g. `1.1.0`. Keep both apps on the same version, since they speak the same protocol.
   - Also set `<Version>` in `windows/Directory.Build.props` (the release workflow passes the tag version to the Windows build anyway).
   - And the Linux app: `VERSION` in `linux/tvbeam/__init__.py`, `version-name` in `linux/extension/metadata.json` and the version in the install instructions of `README.md`. The release workflow stops if one of them is wrong.
2. In `CHANGELOG.md`, rename `## [Unreleased]` to `## [1.1.0] - YYYY-MM-DD` (or add that section). It becomes the release notes automatically.
3. Commit and push to `main`.
4. Start the release, either way works:
   - **On GitHub:** *Actions → Release → "Run workflow"* on `main`. The tag `v<versionName>` is created automatically.
   - **Via tag:**
     ```bash
     git tag v1.1.0
     git push origin v1.1.0
     ```
5. After about 6 minutes, the APKs, the Windows installer and portable exe and their SHA-256 checksums appear under **Releases**.

If the wire protocol changes incompatibly, bump `Proto.VERSION` in `protocol/` and `Proto.Version` in `windows/src/TvBeam.Core/Protocol.cs`. Old and new apps then refuse each other with a clear error instead of showing garbage.

## Signing

Android only installs an update if it is signed with the **same key** as the installed version.

| Build | Key |
|---|---|
| Official releases (release workflow in this repository) | private release key from the repository secrets. The workflow **fails** if the secrets are missing, so no release is ever signed with the public key. |
| Local builds on the maintainer's machine | the same private key, read from `~/.tvbeam/signing.properties` (never committed) |
| Everyone else (forks, CI builds, development) | the public development key `signing/tvbeam-shared.keystore` (password `android`) |

The development key is public on purpose, like Android's debug key: builds signed with it can't replace the official app.

### Creating the private key (once)

```bash
keytool -genkeypair -v -keystore tvbeam-release.jks -alias tvbeam \
        -keyalg RSA -keysize 4096 -validity 10000
base64 -w0 tvbeam-release.jks   # copy the output
```

Create these repository secrets under *GitHub → Settings → Secrets and variables → Actions*:

| Secret | Value |
|---|---|
| `TVBEAM_KEYSTORE_BASE64` | Base64 output from above |
| `TVBEAM_KEYSTORE_PASSWORD` | keystore password |
| `TVBEAM_KEY_ALIAS` | `tvbeam` |
| `TVBEAM_KEY_PASSWORD` | key password |

Keep the `.jks` file and its passwords safe, e.g. in a password manager. **Without them, no further updates of the installed app are possible.**

### Local signing

`~/.tvbeam/signing.properties`:

```properties
storeFile=tvbeam-release.jks
storePassword=…
keyAlias=tvbeam
keyPassword=…
```

`storeFile` is relative to that folder. Alternatively set the environment variables `TVBEAM_KEYSTORE_FILE`, `TVBEAM_KEYSTORE_PASSWORD`, `TVBEAM_KEY_ALIAS` and `TVBEAM_KEY_PASSWORD`, which take precedence.

## Linux app

`linux/deb/build.sh <directory>` builds the package for Ubuntu and Debian, `nix build` the one for NixOS, with the unit tests. The *Build* workflow tests both on real desktops:

- `linux/tests/gnome-session.sh` installs the `.deb` in fresh Ubuntu and Debian containers and casts from the quick settings menu of a headless GNOME.
- `linux/nix/test.nix` (GNOME) and `linux/nix/kde-test.nix` (KDE Plasma) cast between two virtual machines.

The app depends on GNOME's internals, so every GNOME version has to be tested before it is allowed. For a new version: add the Ubuntu release to the matrix in `.github/workflows/build.yml`, or change `nixpkgs` in `flake.nix` and run `nix flake update` and `nix build .#checks.x86_64-linux.desktop -L`. Look at the screenshots, then add the GNOME version to `shell-version` in `linux/extension/metadata.json`.

## Windows app

The Windows app is built on a Windows runner by `.github/scripts/build-windows-packages.ps1`. It takes the newest stable LGPL FFmpeg build from [BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds) (`windows/ffmpeg/`), then

1. publishes a self-contained, ReadyToRun-compiled folder (.NET runtime, app, FFmpeg, license texts, see `windows/THIRD-PARTY-NOTICES.md`),
2. packs it with [Inno Setup 6](https://jrsoftware.org/isinfo.php) using `windows/installer/TvBeam.iss` into `TVBeam-Windows-Setup-x.y.z.exe`,
3. publishes the portable single exe (`-p:Portable=true`),
4. and tests for real: every exe must pass `--self-test` (built-in FFmpeg found, an H.264 encoder works); the installer is installed silently, the installed app self-tested, the firewall rule and Start menu entry checked, and everything uninstalled again.

To build it yourself on Windows: put `ffmpeg.exe` into `windows/ffmpeg/`, run `dotnet publish windows/src/TvBeam.Desktop -c Release -r win-x64 -o publish`, then `ISCC /DAppVersion=1.2.0 /DPublishDir=..\..\publish windows\installer\TvBeam.iss` (paths relative to the .iss file).
