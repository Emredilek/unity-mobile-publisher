"""Run with Python 3.12+ from the repository root. No store accounts required."""
import base64
import io
import json
import os
import subprocess
import sys
import tarfile
import tempfile
import unittest
import zipfile
from dataclasses import replace
from datetime import datetime, timedelta, timezone
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Delivery~"))
import publisher as pub

PLAN = pub.Plan("android", "verify", "org.example.test", "1.2.0", "8", "12", "55", "a" * 64)


class Checks(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        env = patch.dict(os.environ, RUNNER_TEMP=temp.name, GITHUB_REPOSITORY="studio/private",
                         GITHUB_EVENT_PATH=str(self.root / "event.json"), GITHUB_REF="refs/heads/main")
        env.start()
        self.addCleanup(env.stop)

    def test_limits(self):
        PLAN.validate()
        replace(PLAN, bundle="com.demo-game.ios", platform="ios", mode="upload").validate()
        for key, value in [("bundle", "bad/company"), ("mode", "production"), ("platform", "linux"),
                           ("digest", "a" * 63), ("asset", "../1"), ("release", "-1"),
                           ("build", "0"), ("build", "2100000001"), ("build", "01"), ("version", "1.2")]:
            with self.subTest(field=key), self.assertRaises(ValueError):
                replace(PLAN, **{key: value}).validate()

    def test_private_default_branch_only(self):
        event = dict(inputs=vars(PLAN), repository={"private": True, "default_branch": "main"})
        event_file = Path(os.environ["GITHUB_EVENT_PATH"])
        event_file.write_text(json.dumps(event))
        self.assertEqual(pub.Plan.load(), PLAN)
        with patch.dict(os.environ, GITHUB_REF="refs/heads/other"), self.assertRaises(ValueError):
            pub.Plan.load()
        event["repository"]["private"] = False
        event_file.write_text(json.dumps(event))
        with self.assertRaises(ValueError):
            pub.Plan.load()

    def test_no_upload_in_verify(self):
        with self.assertRaisesRegex(ValueError, "cannot publish"):
            pub.publish(PLAN, self.root)

    def test_play_internal_only(self):
        data = base64.b64encode(b'{"type":"service_account"}').decode()
        apk = pub.input_path(PLAN)
        apk.write_bytes(b"fixture")
        with patch.dict(os.environ, UMP_PLAY_JSON_BASE64=data), patch.object(pub, "run") as tool:
            pub.publish(replace(PLAN, digest=pub.sha256(apk), mode="upload"), self.root)
            args = list(tool.call_args.args)
            self.assertEqual(args[args.index("--track") + 1], "internal")
            self.assertNotIn("production", args)
            with self.assertRaisesRegex(ValueError, "changed"):
                pub.publish(replace(PLAN, mode="upload"), self.root)

    def test_testflight_no_submission(self):
        plan = replace(PLAN, platform="ios", mode="upload")
        pub.result_path(plan).write_bytes(b"fixture")
        with patch.dict(os.environ, UMP_ASC_ISSUER_ID="test", UMP_ASC_KEY_ID="test",
                        UMP_ASC_KEY_BASE64="dGVzdA=="), patch.object(pub, "run") as tool:
            pub.publish(plan, self.root)
            args = list(tool.call_args.args)
            self.assertEqual(args[:3], ["fastlane", "pilot", "upload"])
            self.assertEqual(args[args.index("--skip_submission") + 1], "true")

    def test_android_metadata(self):
        xml = ('<manifest xmlns:a="http://schemas.android.com/apk/res/android" package="org.example.test" '
               'a:versionCode="8" a:versionName="1.2.0"><application a:debuggable="false"/></manifest>')
        pub.android_manifest(PLAN, xml)
        for bad in (xml.replace("test", "other"), xml.replace('"8"', '"9"'),
                    xml.replace("1.2.0", "1.2.1"), xml.replace("false", "true")):
            with self.assertRaises(ValueError):
                pub.android_manifest(PLAN, bad)

    def test_apple_distribution(self):
        now = datetime.now(timezone.utc)
        profile = dict(ExpirationDate=now + timedelta(days=1), TeamIdentifier=["TEAM"],
                       ApplicationIdentifierPrefix=["PREFIX"], UUID="12345678-90ab-cdef-1234-567890abcdef",
                       Entitlements={"application-identifier": "PREFIX.org.example.test"},
                       DeveloperCertificates=[b"fixture"])
        self.assertEqual(len(pub.apple_profile(profile, PLAN.bundle, "TEAM", now)), 1)
        for override in [dict(ExpirationDate=now), dict(TeamIdentifier=["OTHER"]),
                         dict(ProvisionedDevices=[]), dict(ProvisionsAllDevices=True),
                         dict(Entitlements={"application-identifier": "PREFIX.*"}),
                         dict(Entitlements={**profile["Entitlements"], "get-task-allow": True})]:
            with self.subTest(field=next(iter(override))), self.assertRaises(ValueError):
                pub.apple_profile({**profile, **override}, PLAN.bundle, "TEAM", now)

    def test_unpack(self):
        for name in ["../outside", "/tmp/absolute", "link", "./Unity-iPhone.xcodeproj/project.pbxproj"]:
            archive = self.root / "input.tar.gz"
            with tarfile.open(archive, "w:gz") as tar:
                entry = tarfile.TarInfo(name)
                if name == "link":
                    entry.type = tarfile.SYMTYPE
                    entry.linkname = "somefile"
                tar.addfile(entry, io.BytesIO())
            if "pbxproj" in name:
                pub.unpack(archive, self.root / "unpack")
                self.assertTrue((self.root / "unpack" / name).is_file())
            else:
                with self.assertRaisesRegex(ValueError, "Unsafe"):
                    pub.unpack(archive, self.root / "unpack")

    def test_draft_scope_and_integrity(self):
        data = b"fixture"
        plan = replace(PLAN, digest=pub.hashlib.sha256(data).hexdigest())
        draft = dict(draft=True, tag_name="ump-" + "a" * 32, id=12,
                     assets=[dict(id=55, name="game.aab", size=len(data), state="uploaded")])
        deletes = []

        def receive(args, **kwargs):
            if "DELETE" in args:
                deletes.append(args[-1])
            else:
                kwargs["stdout"].write(data)

        with patch.object(subprocess, "run", side_effect=receive), patch.object(subprocess, "check_output") as api:
            api.return_value = json.dumps({**draft, "draft": False})
            with self.assertRaises(ValueError):
                pub.stage(plan)
            api.return_value = json.dumps({**draft, "tag_name": "user-manual-draft"})
            with self.assertRaises(ValueError):
                pub.stage(plan)
            api.return_value = json.dumps(draft)
            with self.assertRaises(ValueError):
                pub.stage(replace(plan, asset="999"))
            with self.assertRaisesRegex(ValueError, "integrity"):
                pub.stage(PLAN)
            pub.input_path(PLAN).unlink()
            self.assertEqual(deletes, [])
            pub.stage(plan)
            self.assertEqual(deletes, ["repos/studio/private/releases/12"])

    def test_java_signature(self):
        # Ephemeral fixture only. No Android SDK, network or real key material required.
        jar = self.root / "fake.aab"
        with zipfile.ZipFile(jar, "w") as z:
            z.writestr("base/manifest/AndroidManifest.xml", "fixture")
        password = "local-test-fixture"
        key = self.root / "test-only.p12"

        def call(*cmd, ok=True):
            result = subprocess.run([str(x) for x in cmd], capture_output=True)
            self.assertEqual(result.returncode == 0, ok, result.stderr.decode(errors="replace"))
            return result.stdout

        call("keytool", "-genkeypair", "-alias", "local", "-keyalg", "RSA", "-keysize", "2048",
             "-dname", "CN=Test", "-keystore", key, "-storepass", password, "-validity", "2")
        cert = call("keytool", "-exportcert", "-alias", "local", "-keystore", key, "-storepass", password)
        sha = pub.hashlib.sha256(cert).hexdigest()
        verify = ["java", pub.HERE / "CheckBundle.java", jar]
        call(*verify, sha, ok=False)
        call("jarsigner", "-keystore", key, "-storepass", password, jar, "local")
        call(*verify, sha)
        call(*verify, "0" * 64, ok=False)
        with zipfile.ZipFile(jar, "a") as z:
            z.writestr("base/assets/unsigned.txt", "unsigned")
        call(*verify, sha, ok=False)


if __name__ == "__main__":
    unittest.main()
