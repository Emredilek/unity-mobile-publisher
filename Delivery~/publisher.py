"""Private GitHub Actions receiver. Python 3.12+ and standard library only."""
from __future__ import annotations

import base64
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import plistlib
import re
import secrets
import shutil
import subprocess
import sys
import tarfile
import tempfile
import urllib.request
import xml.etree.ElementTree as ET
from contextlib import contextmanager
from dataclasses import dataclass

HERE = Path(__file__).resolve().parent
BT_URL = "https://github.com/google/bundletool/releases/download/1.18.3/bundletool-all-1.18.3.jar"
BT_SHA = "a099cfa1543f55593bc2ed16a70a7c67fe54b1747bb7301f37fdfd6d91028e29"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def secret(name):
    value = os.environ.get(name, "").strip()
    require(value, f"Missing GitHub environment secret or variable {name}.")
    return value


def decode(name):
    return base64.b64decode("".join(secret(name).split()), validate=True)


def run(*args, cwd=None, capture=False, private=False):
    # Do not forward credentials to build scripts, xcodebuild or Ruby.
    env = {k: v for k, v in os.environ.items()
           if not k.startswith(("UMP_", "ACTIONS_", "GH_", "GITHUB_"))}
    out = subprocess.run([str(x) for x in args], cwd=cwd, env=env,
                         stdout=subprocess.PIPE if capture or private else None,
                         stderr=subprocess.PIPE if private else None)
    if out.returncode:
        raise RuntimeError(f"{args[0]} failed (exit {out.returncode}).")
    return out.stdout


@dataclass(frozen=True)
class Plan:
    platform: str
    mode: str
    bundle: str
    version: str
    build: str
    release: str
    asset: str
    digest: str

    @classmethod
    def load(cls):
        with open(os.environ["GITHUB_EVENT_PATH"], encoding="utf-8") as stream:
            event = json.load(stream)
        repo = event["repository"]
        require(repo["private"] is True and os.environ["GITHUB_REF"] == "refs/heads/" + repo["default_branch"],
                "A private repository on its default branch is required.")
        plan = cls(**event["inputs"])
        plan.validate()
        return plan

    def validate(self):
        require(self.platform in ("android", "ios") and self.mode in ("upload", "verify"), "Invalid operation.")
        segment = r"[A-Za-z][A-Za-z0-9_]*" if self.platform == "android" else r"[A-Za-z0-9][A-Za-z0-9-]*"
        require(len(self.bundle) <= 255 and re.fullmatch(segment + r"(\." + segment + ")+", self.bundle),
                "Invalid bundle identifier.")
        require(re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", self.version), "Invalid version.")
        require(re.fullmatch(r"[1-9][0-9]{0,9}", self.build) and int(self.build) <= 2100000000,
                "Invalid build number.")
        require(all(re.fullmatch(r"[1-9][0-9]{0,19}", i) for i in (self.release, self.asset)),
                "Invalid GitHub identifiers.")
        require(re.fullmatch(r"[a-f0-9]{64}", self.digest), "Invalid SHA-256.")

    @property
    def name(self):
        return "game.aab" if self.platform == "android" else "xcode.tar.gz"

    def verify_metadata(self, bundle, version, build):
        require((bundle, version, str(build)) == (self.bundle, self.version, self.build),
                "Bundle ID, version or build differs from the Unity release plan.")


def input_path(plan):
    return Path(os.environ["RUNNER_TEMP"]) / ("ump-" + plan.asset + "-" + plan.name)


def sha256(path):
    with path.open("rb") as src:
        return hashlib.file_digest(src, "sha256").hexdigest()


def stage(plan):
    """Download only our single-use private draft, then consume that exact draft."""
    base = "repos/" + os.environ["GITHUB_REPOSITORY"] + "/releases/"
    url = base + plan.release
    draft = json.loads(subprocess.check_output(["gh", "api", url]))
    require(draft["draft"] is True and re.fullmatch(r"ump-[a-f0-9]{32}", draft["tag_name"])
            and str(draft["id"]) == plan.release and len(draft["assets"]) == 1,
            "Expected a single-use Mobile Publisher draft.")
    asset = draft["assets"][0]
    require(str(asset["id"]) == plan.asset and asset["name"] == plan.name and
            asset["state"] == "uploaded" and 0 < asset["size"] < 2**31, "Unexpected release asset.")
    if asset.get("digest"):
        require(asset["digest"] == "sha256:" + plan.digest, "GitHub asset digest mismatch.")
    path = input_path(plan)
    with path.open("xb") as stream:
        subprocess.run(["gh", "api", base + "assets/" + plan.asset, "-H", "Accept: application/octet-stream"],
                       stdout=stream, check=True)
    require(path.stat().st_size == asset["size"] and sha256(path) == plan.digest, "Download integrity check failed.")
    subprocess.run(["gh", "api", "--method", "DELETE", url], check=True)
    print("Verified the transfer and removed the temporary private draft.")


def unpack(archive, dest):
    # Only ordinary files and folders are expected in a Windows Unity export.
    with tarfile.open(archive, "r:gz") as tar:
        size = 0
        for entry in tar:
            name = PurePosixPath(entry.name)
            require((entry.isfile() or entry.isdir()) and not name.is_absolute() and
                    ".." not in name.parts and "\\" not in entry.name, "Unsafe Xcode archive entry.")
            size += entry.size
            require(size <= 16 * 1024**3, "Expanded Xcode export exceeds 16 GiB.")
            tar.extract(entry, dest, filter="data")
    require((dest / "Unity-iPhone.xcodeproj/project.pbxproj").is_file(), "Missing Unity Xcode project.")
    # Windows exports can lose the executable bit on Unity's native toolchain.
    for tool in ("il2cpp", "bee_backend", "UnityLinker", "usymtool", "dotnet"):
        for file in (dest / "Il2CppOutputProject").rglob(tool):
            if file.is_file():
                file.chmod(file.stat().st_mode | 0o100)


def apple_profile(profile, bundle, team, now):
    exp = profile["ExpirationDate"]
    if exp.tzinfo is None:
        exp = exp.replace(tzinfo=timezone.utc)
    require(exp > now, "The provisioning profile has expired.")
    require(team in profile["TeamIdentifier"], "Provisioning team mismatch.")
    entitlements = profile["Entitlements"]
    require(entitlements["application-identifier"] in
            [prefix + "." + bundle for prefix in profile["ApplicationIdentifierPrefix"]],
            "Use an explicit provisioning profile for the selected bundle ID.")
    require(not entitlements.get("get-task-allow") and "ProvisionedDevices" not in profile and
            not profile.get("ProvisionsAllDevices"), "An App Store distribution profile is required.")
    require(re.fullmatch(r"[a-fA-F0-9-]{36}", profile["UUID"]), "Invalid provisioning UUID.")
    # macOS security find-identity displays the certificate fingerprint in SHA-1 format.
    return [hashlib.sha1(cert, usedforsecurity=False).hexdigest().upper()
            for cert in profile["DeveloperCertificates"]]


@contextmanager
def signing_identity(folder, profile, fingerprints):
    keychain = folder / "ump.keychain-db"
    cert = folder / "distribution.p12"
    cert.write_bytes(decode("UMP_P12_BASE64"))
    password = secrets.token_hex(24)
    original = run("security", "list-keychains", "-d", "user", capture=True).decode().splitlines()
    old = [item.strip().strip('"') for item in original if item.strip()]
    root = Path.home() / "Library/Developer/Xcode/UserData/Provisioning Profiles"
    root.mkdir(parents=True, exist_ok=True)
    installed = root / (profile["UUID"] + ".mobileprovision")
    require(not installed.exists(), "A clean, ephemeral macOS runner is required.")
    run("security", "create-keychain", "-p", password, keychain, private=True)
    try:
        run("security", "set-keychain-settings", "-lut", "10800", keychain)
        run("security", "unlock-keychain", "-p", password, keychain, private=True)
        run("security", "import", cert, "-P", secret("UMP_P12_PASSWORD"), "-k", keychain,
            "-f", "pkcs12", "-T", "/usr/bin/codesign", "-T", "/usr/bin/security", private=True)
        run("security", "set-key-partition-list", "-S", "apple-tool:,apple:,codesign:",
            "-s", "-k", password, keychain, private=True)
        run("security", "list-keychains", "-d", "user", "-s", keychain, *old)
        identities = run("security", "find-identity", "-v", "-p", "codesigning", keychain, capture=True)
        require(any(fp in identities.decode().upper() for fp in fingerprints),
                "No valid signing identity matches the distribution profile.")
        shutil.copyfile(folder / "app.mobileprovision", installed)
        yield
    finally:
        installed.unlink(missing_ok=True)
        try:
            run("security", "list-keychains", "-d", "user", "-s", *old)
        finally:
            run("security", "delete-keychain", keychain)


def ios(plan, source, folder):
    team = secret("UMP_TEAM_ID")
    require(re.fullmatch(r"[A-Z0-9]{10}", team), "Invalid Apple Team ID.")
    profile_file = folder / "app.mobileprovision"
    profile_file.write_bytes(decode("UMP_PROFILE_BASE64"))
    profile = plistlib.loads(run("security", "cms", "-D", "-i", profile_file, capture=True))
    fingerprints = apple_profile(profile, plan.bundle, team, datetime.now(timezone.utc))
    project = folder / "project"
    project.mkdir()
    unpack(source, project)
    with signing_identity(folder, profile, fingerprints):
        print("Provisioning profile, team, application ID and signing identity verified.")
        if plan.mode == "verify":
            return
        require((project / "Unity-iPhone.xcodeproj").is_dir(), "Expected Unity-iPhone target.")
        run("ruby", HERE / "sign.rb", team, profile["UUID"], plan.bundle, cwd=project)
        if (project / "Podfile").exists():
            run("pod", "install", cwd=project)
        workspace = project / "Unity-iPhone.xcworkspace"
        container = ["-workspace", workspace] if workspace.exists() else ["-project", "Unity-iPhone.xcodeproj"]
        archive = folder / "game.xcarchive"
        run("xcodebuild", *container, "-scheme", "Unity-iPhone", "-configuration", "Release",
            "-destination", "generic/platform=iOS", "-archivePath", archive, "archive", cwd=project)
        apps = list((archive / "Products/Applications").glob("*.app"))
        require(len(apps) == 1, "Expected one archived iOS app.")
        info = plistlib.loads((apps[0] / "Info.plist").read_bytes())
        plan.verify_metadata(info["CFBundleIdentifier"], info["CFBundleShortVersionString"], info["CFBundleVersion"])
        options = folder / "ExportOptions.plist"
        options.write_bytes(plistlib.dumps({
            "method": "app-store-connect", "teamID": team, "signingStyle": "manual",
            "provisioningProfiles": {plan.bundle: profile["UUID"]}, "manageAppVersionAndBuildNumber": False,
            "uploadSymbols": True, "destination": "export"
        }))
        export = folder / "export"
        run("xcodebuild", "-exportArchive", "-archivePath", archive, "-exportPath", export,
            "-exportOptionsPlist", options)
        packages = list(export.glob("*.ipa"))
        require(len(packages) == 1, "Expected one exported IPA.")
        shutil.copyfile(packages[0], result_path(plan))


def result_path(plan):
    if plan.platform == "android":
        return input_path(plan)
    return Path(os.environ["RUNNER_TEMP"]) / ("ump-" + plan.asset + "-game.ipa")


def android_manifest(plan, data):
    root = ET.fromstring(data)
    ns = "{http://schemas.android.com/apk/res/android}"
    plan.verify_metadata(root.get("package"), root.get(ns + "versionName"), root.get(ns + "versionCode"))
    application = root.find("application")
    require(application is not None and application.get(ns + "debuggable", "false") == "false",
            "A non-debuggable Android application is required.")


def android(plan, source, folder):
    fingerprint = secret("UMP_ANDROID_CERT_SHA256").replace(":", "").lower()
    require(re.fullmatch(r"[0-9a-f]{64}", fingerprint), "Invalid Android upload certificate SHA-256.")
    run("java", HERE / "CheckBundle.java", source, fingerprint)
    tool = folder / "bundletool.jar"
    urllib.request.urlretrieve(BT_URL, tool)
    require(sha256(tool) == BT_SHA, "Unexpected bundletool checksum.")
    run("java", "-jar", tool, "validate", "--bundle=" + str(source))
    manifest = run("java", "-jar", tool, "dump", "manifest", "--module=base",
                   "--bundle=" + str(source), capture=True)
    android_manifest(plan, manifest)
    print("Verified upload certificate, bundle structure, package name and release numbers.")


def publish(plan, folder):
    require(plan.mode == "upload", "Verification cannot publish.")
    binary = result_path(plan)
    require(binary.is_file(), "Missing prepared release.")
    key = folder / "key.json"
    if plan.platform == "ios":
        key.write_text(json.dumps({
            "key_id": secret("UMP_ASC_KEY_ID"), "issuer_id": secret("UMP_ASC_ISSUER_ID"),
            "key": decode("UMP_ASC_KEY_BASE64").decode(), "in_house": False
        }), encoding="utf-8")
        run("fastlane", "pilot", "upload", "--api_key_path", key, "--ipa", binary,
            "--app_identifier", plan.bundle, "--skip_waiting_for_build_processing", "true",
            "--skip_submission", "true", cwd=folder)
    else:
        require(sha256(binary) == plan.digest, "Android file changed after verification.")
        key.write_bytes(decode("UMP_PLAY_JSON_BASE64"))
        require(json.loads(key.read_bytes())["type"] == "service_account", "Use a Play service account.")
        run("fastlane", "supply", "--json_key", key, "--package_name", plan.bundle, "--aab", binary,
            "--track", "internal", "--release_status", "completed", "--skip_upload_metadata", "true",
            "--skip_upload_images", "true", "--skip_upload_screenshots", "true",
            "--skip_upload_changelogs", "true", cwd=folder)


def main(step):
    os.umask(0o077)
    plan = Plan.load()
    source = input_path(plan)
    if step == "stage":
        stage(plan)
    elif step == "prepare":
        require(sha256(source) == plan.digest, "Input changed after staging.")
        with tempfile.TemporaryDirectory(dir=os.environ["RUNNER_TEMP"]) as temp:
            (android if plan.platform == "android" else ios)(plan, source, Path(temp))
    elif step == "publish":
        with tempfile.TemporaryDirectory(dir=os.environ["RUNNER_TEMP"]) as temp:
            publish(plan, Path(temp))
    elif step == "cleanup":
        for item in {source, result_path(plan)}:
            item.unlink(missing_ok=True)
    else:
        raise ValueError("Unknown step.")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("Usage: python publisher.py stage|prepare|publish|cleanup (inside GitHub Actions)")
    main(sys.argv[1])
