# Unity Mobile Publisher

[![Checks](https://github.com/Emredilek/unity-mobile-publisher/actions/workflows/checks.yml/badge.svg)](https://github.com/Emredilek/unity-mobile-publisher/actions/workflows/checks.yml)
[![Unity 6](https://img.shields.io/badge/Unity-6-364456)](https://unity.com/)
[![License MIT](https://img.shields.io/badge/license-MIT-16816a)](LICENSE.md)

Build a mobile game from the Unity Editor and send test builds through a private GitHub Actions repository. A Windows developer can export an Xcode project locally and let a macOS runner sign, archive and upload it to TestFlight. Android developers can verify their signed AAB and deliver it to Google Play internal testing.

**[Download the Unity package](https://github.com/Emredilek/unity-mobile-publisher/releases/download/v0.1.0/com.emredilek.mobile-publisher.tgz)** · **[Download the private workflow kit](https://github.com/Emredilek/unity-mobile-publisher/releases/download/v0.1.0/mobile-publisher-delivery.zip)** · [Türkçe kurulum](Documentation~/TR.md)

> **0.1.0 · Preview**
>
> The editor sources were compiled against Unity 6000.6. Automated tests exercise the planner, simulated GitHub transfers, archive checks and signing fixtures. Full game builds and store submissions with live credentials have not been verified. Try a disposable testing app first.

## Quick start

1. Use Unity 6 with the appropriate Android or iOS Build Support modules. Select your target and enable the required scenes in **File → Build Profiles**.
2. In **Window → Package Management → Package Manager**, open the **+** menu and choose **Install package from tarball**. Select the downloaded `.tgz`. You can also use **Install package from Git URL** with the tagged source below.
3. Open **Tools → Mobile Publisher**. Check your application ID, version and build number. Keep **Local** selected for the first build.
4. Choose **Build Android App Bundle** or **Export Xcode project**. Find the output with **Builds**. Local mode works without a GitHub account.
5. To use signing checks and test uploads, set up the [private workflow kit](https://github.com/Emredilek/unity-mobile-publisher/blob/v0.1.0/Delivery~/README.md) in a separate private repository. Do not use this public repository as your delivery target.

```text
https://github.com/Emredilek/unity-mobile-publisher.git#v0.1.0
```

## Choose a destination

| Mode | Android | iOS |
| --- | --- | --- |
| **Local** | Build an AAB with the current Unity signing settings | Export a device Xcode project |
| **Check signing** | Verify every payload entry against the upload certificate, run bundletool, compare ID and versions | Check profile type, expiration, application ID, team and matching signing identity |
| **Test upload** | Repeat checks and publish to Play **internal** only | Repeat checks, archive with Xcode, verify metadata, export an IPA and upload it to TestFlight |

Remote actions require confirmation. The editor links to GitHub Actions once a run is queued. Check that run for the result and allow time for store processing. TestFlight submission to external testers and production releases are outside this tool.

### How the transfer works

```mermaid
flowchart LR
    U[Unity Editor] -->|Export| D[Local disk]
    D -->|Confirmed transfer| R[Private GitHub draft]
    R -->|Verify SHA-256 and remove draft| C{Runner}
    C -->|Android| L[Linux · AAB check]
    C -->|iOS| M[macOS · Signing check]
    L -->|Test upload| P[Play internal]
    M -->|Test upload| T[Xcode · TestFlight]
```

Unity runs on the developer's computer. GitHub does not need a Unity license. The editor sends one signed AAB or a compressed Xcode export. **The Xcode export can include game code, libraries and assets.** Only send trusted exports to a private repository you control.

### Build numbers and reuse

- **Next** selects the next integer above the current Unity value, local high-water mark and existing output folders for that app and platform. The marketing version stays editable. Enter the next store-safe number manually when switching machines or migrating from a dotted iOS build number.
- Output goes under `Builds/MobilePublisher/<platform>/<application-id>/<build>/`. Existing directories are reserved, even if a build was interrupted. Ignore `Builds/` in your game's source control.
- After a local build, select **Check signing** or **Test upload** and enable **Reuse last build** in the same window. Leave the output unmodified. Reuse does not include later changes to your game.
- Version, target-specific numbering, AAB export options and iOS device SDK selection are scoped to the build and restored in a finally block. The package does not switch platforms or edit scene lists.

### Requirements and boundaries

- GitHub.com only. A private delivery repository, GitHub Actions minutes, and either [GitHub CLI authentication](https://cli.github.com/manual/gh_auth_login) on PATH or a process environment variable named `UMP_GITHUB_TOKEN` are needed for remote modes. Prefer a token scoped to the recipient repo with **Contents** and **Actions** read/write. The package stores the repository name and counters in EditorPrefs. Credentials are read on demand.
- iOS transfer requires system `tar` (Windows 10/11 or macOS), a standard single-app `Unity-iPhone` project and manual Apple distribution signing. App extensions, custom schemes, symlinks and extra signing targets are unsupported. CocoaPods projects require a working Podfile for the runner.
- Each transfer must be [under 2 GiB](https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases). Expanded Xcode exports are capped at 16 GiB and must fit the available runner space. Large IL2CPP games can exceed hosted runner limits.
- Do not run concurrent deliveries for one app. A new pending run can replace an older pending run. Interrupted transfers can leave a private `ump-` draft. Check Actions before removing any remaining publisher draft or retrying an upload.

## Development

The package is editor-only and has no player runtime dependencies. The private workflow lives in [Delivery~](Delivery~/). Automated tests live in [Tests~](Tests~/). Run them offline with Python 3.12+, a JDK 17+ on PATH, system tar and .NET SDK 10 or 11.

```shell
python -B -m unittest discover -s Tests~ -v
dotnet run --project Tests~/Core.csproj
ruby -c Delivery~/sign.rb
```

For contributions, see [CONTRIBUTING.md](CONTRIBUTING.md). For credential handling, see [SECURITY.md](SECURITY.md). This independent project is released under the [MIT license](LICENSE.md).

### References

[Unity package installation](https://docs.unity3d.com/6000.6/Documentation/Manual/upm-ui-tarball.html) · [Unity iOS setup](https://docs.unity3d.com/6000.6/Documentation/Manual/ios-environment-setup.html) · [GitHub workflow dispatch](https://docs.github.com/en/rest/actions/workflows#create-a-workflow-dispatch-event) · [fastlane pilot](https://docs.fastlane.tools/actions/pilot/) · [fastlane supply](https://docs.fastlane.tools/actions/supply/)
