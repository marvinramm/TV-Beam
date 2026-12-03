# Creating a release

Releases are built by GitHub Actions (`.github/workflows/release.yml`). Each release contains two APKs: `TVB-Phone-x.y.z.apk` and `TVB-TV-x.y.z.apk`.

## Steps

1. Bump the version in **both** `sender/build.gradle.kts` and `receiver/build.gradle.kts`:
   - `versionCode` must be **higher** than in the previous release, otherwise Android rejects the update.
   - `versionName` is the displayed version, e.g. `1.1.0`. Keep both apps on the same version, since they speak the same protocol.
2. In `CHANGELOG.md`, rename `## [Unreleased]` to `## [1.1.0] - YYYY-MM-DD` (or add that section). It becomes the release notes automatically.
3. Commit and push to `main`.
4. Start the release, either way works:
   - **On GitHub:** *Actions → Release → "Run workflow"* on `main`. The tag `v<versionName>` is created automatically.
   - **Via tag:**
     ```bash
     git tag v1.1.0
     git push origin v1.1.0
     ```
5. After 3–4 minutes, both APKs and their SHA-256 checksums appear under **Releases**.

If the wire protocol changes incompatibly, bump `Proto.VERSION` in `protocol/`. Old and new apps then refuse each other with a clear error instead of showing garbage.

## Signing

Android only installs an update if it is signed with the **same key** as the installed version.

**Default:** All builds (debug, release, local and on GitHub Actions) are signed with the project key `signing/tvb-shared.keystore`. This way every build can be installed as an update of every other build.

> ⚠️ This key is stored in the repository with the default password `android`. Anyone with access to the repository can sign an APK that Android accepts as an update of TV Beam. For personal use that's fine. If you distribute the app more widely, switch to your own key.

### Using your own key (optional)

```bash
keytool -genkeypair -v -keystore tvb-release.jks -alias tvb \
        -keyalg RSA -keysize 4096 -validity 10000
base64 -w0 tvb-release.jks   # copy the output
```

Create these repository secrets under *GitHub → Settings → Secrets and variables → Actions*:

| Secret | Value |
|---|---|
| `TVB_KEYSTORE_BASE64` | Base64 output from above |
| `TVB_KEYSTORE_PASSWORD` | Keystore password |
| `TVB_KEY_ALIAS` | `tvb` |
| `TVB_KEY_PASSWORD` | Key password |

From then on the release workflow signs with your key. **Important:** switching keys requires uninstalling the old apps once. Keep the `.jks` file and passwords safe. Without them, no further updates are possible.

To sign locally with the same key, set the environment variables `TVB_KEYSTORE_FILE`, `TVB_KEYSTORE_PASSWORD`, `TVB_KEY_ALIAS` and `TVB_KEY_PASSWORD`.
