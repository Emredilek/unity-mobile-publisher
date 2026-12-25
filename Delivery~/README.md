# Private delivery repository

This is the receiving half of [Unity Mobile Publisher](https://github.com/Emredilek/unity-mobile-publisher). Keep it in a **dedicated private GitHub.com repository**. Treat everyone who can change the workflow or approve builds as trusted with the signing credentials and game exports.

## Install once

1. Create an empty private repository you control. Expand [mobile-publisher-delivery.zip](https://github.com/Emredilek/unity-mobile-publisher/releases/download/v0.1.0/mobile-publisher-delivery.zip) into its root, including the hidden `.github` directory. Alternatively copy the *contents* of `Delivery~` from the source. Keep the MIT license. Commit to the default branch.
2. Confirm that **Actions → Mobile Publisher** is enabled and policy allows the workflow to request `contents: write` for removing its input draft. Protect the default branch. Restrict push and workflow dispatch access to trusted maintainers.
3. In **Settings → Environments**, create `mobile-ios`, `mobile-android` or both. Limit deployments to the default branch. Require approval when available. Set the variables and secrets below on their matching environment. If environments are unavailable, use a private repository with equivalent access controls and repository-level variables/secrets. Remove the workflow's `environment` line only when repository-level protection is appropriate.
4. On your development machine sign in using [GitHub CLI](https://cli.github.com/manual/gh_auth_login) or set `UMP_GITHUB_TOKEN` in the launching process before opening Unity. Use a fine-grained token restricted to this repository with **Contents** and **Actions** read/write. The private repository is selected in Unity as `owner/name`. Never paste credentials into the Unity fields.
5. In **Tools → Mobile Publisher** run **Check signing** first. If it passes, select **Test upload**, enable **Reuse last build** and confirm the destination. Watch the Actions run. A check consumes a runner and transfers the game, even though it does not call either store.

## Android

Set an existing upload keystore, alias and both passwords in Unity's Android Publishing Settings. Keep the keystore on the developer machine. The runner uses a certificate fingerprint to verify the signed AAB. With Play App Signing, use the **upload key certificate** fingerprint.

| Type | Name | Value |
| --- | --- | --- |
| Variable | `UMP_ANDROID_CERT_SHA256` | SHA-256 of the upload certificate, with or without colons |
| Secret | `UMP_PLAY_JSON_BASE64` | Base64 of the Play service account JSON, needed for uploads only |

Create the Play app, complete initial store setup, grant the service account access to release to testing tracks and upload an initial build manually if required by [supply](https://docs.fastlane.tools/actions/supply/#setup). Use a build code higher than any already submitted. Internal testers can receive the new release. The workflow skips metadata, artwork, changelogs and production.

## iOS

Use an explicit App ID, an App Store distribution profile for that ID, and the matching Apple Distribution identity with its private key. Create the app in App Store Connect and use a team API key authorized to upload builds. The hosted macOS runner uses its default Xcode installation.

| Type | Name | Value |
| --- | --- | --- |
| Variable | `UMP_TEAM_ID` | 10-character Apple team ID |
| Secret | `UMP_PROFILE_BASE64` | Base64 of the App Store `.mobileprovision` |
| Secret | `UMP_P12_BASE64` | Base64 of the password-protected distribution `.p12` |
| Secret | `UMP_P12_PASSWORD` | Password for that certificate export |
| Secret | `UMP_ASC_KEY_ID` | App Store Connect API key ID, upload only |
| Secret | `UMP_ASC_ISSUER_ID` | API issuer ID, upload only |
| Secret | `UMP_ASC_KEY_BASE64` | Base64 of the entire `.p8` file, upload only |

The check verifies the signing material and Xcode project layout. For a test upload, the runner also prepares the main app target, runs CocoaPods if needed, archives the device app, compares the actual Info.plist with the plan, exports and uploads the IPA with [pilot](https://docs.fastlane.tools/actions/pilot/). Processing and tester assignment are handled in App Store Connect. No App Store review submission is made.

## Setting file secrets

Base64 is an encoding. Treat it as sensitive. Use a trusted local terminal outside the checkout. These examples pipe the value directly into GitHub CLI. Change the paths, environment and destination for each file.

**PowerShell**

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes("C:\secure\profile.mobileprovision")) |
    gh secret set UMP_PROFILE_BASE64 --env mobile-ios --repo owner/private-repository
```

**macOS**

```sh
base64 < /secure/profile.mobileprovision | tr -d '\n' | gh secret set UMP_PROFILE_BASE64 --env mobile-ios --repo owner/private-repository
```

## Recovery

| Symptom | Check |
| --- | --- |
| No workflow or 404 | Workflow filename, default branch, private access, token permissions |
| Android certificate mismatch | Compare Play Console's upload certificate with the local keystore alias |
| Apple profile rejected | Use an unexpired distribution profile containing the exact team, bundle and certificate |
| Xcode archive fails | Check Podfile dependencies, disk space, scheme, signing requirements and the runner's Xcode version |
| Transfer interrupted or workflow not started | Check Actions and Releases. Remove only the stale `ump-` draft after confirming no run needs it |
| Store upload uncertain | Check App Store Connect or Play Console before retrying. An accepted version cannot be uploaded twice |

Runner hours may be billable. Hosted runners are ephemeral. Files are verified and removed from the temporary GitHub draft before processing. If a run fails after this point, retry through the editor using the local build. The workflow does not retain IPA or dSYM artifacts. Customize artifact retention privately if your crash reporting requires it.
