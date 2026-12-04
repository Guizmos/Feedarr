"""Registry write scenarios. All subprocesses and registry lookups are mocked."""

import io
import json
import os
from pathlib import Path
import runpy
import tempfile
import unittest
from unittest.mock import Mock, patch
from urllib.error import HTTPError

script = runpy.run_path(str(Path(__file__).with_name("publish-beta.py")))
run = script["run"]
Image = script["Image"]
NEW = "a" * 40
OLD = "b" * 40
VERSION = "3.0.1-beta.102.sha.aaaaaaa"
TAG = "beta-aaaaaaa"
OLD_IMAGE = Image("sha256:" + "1" * 64, OLD, "3.0.1-beta.100.sha.bbbbbbb")
NEW_IMAGE = Image("sha256:" + "2" * 64, NEW, VERSION)


class PublicationTests(unittest.TestCase):
    def setUp(self):
        self.head = Mock()
        self.registry = Mock()
        self.enterContext(patch.dict(run.__globals__, require_current=self.head, registry_inspector=self.registry))
        self.process = self.enterContext(patch.object(run.__globals__["subprocess"], "run"))
        self.images = {"beta": OLD_IMAGE, TAG: None}
        self.registry.return_value.side_effect = self.images.get
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.archive = Path(folder.name) / "beta.tar"
        self.archive.touch()
        self.output = Path(folder.name) / "output"
        self.enterContext(patch.dict(os.environ, BETA_ARCHIVE=str(self.archive), GITHUB_OUTPUT=str(self.output)))

    def test_prepare_without_candidate_requests_build(self):
        run("prepare", NEW, VERSION)
        self.assertEqual(self.output.read_text(), "build=true\npublish=true\n")
        self.process.assert_not_called()

    def test_upload_and_promote_by_digest(self):
        def command(args, **_):
            if args[0] == "skopeo":
                self.assertEqual(self.head.call_count, 2)
                self.images[TAG] = NEW_IMAGE
            else:
                self.assertEqual(self.head.call_count, 3)
                self.assertEqual(args[-1], "docker.io/guizmos/feedarr@" + NEW_IMAGE.digest)
        self.process.side_effect = command
        run("publish", NEW, VERSION)
        self.assertEqual(self.process.call_count, 2)

    def test_stale_before_upload(self):
        self.head.side_effect = [None, ValueError("beta moved")]
        with self.assertRaisesRegex(ValueError, "beta moved"):
            run("publish", NEW, VERSION)
        self.process.assert_not_called()

    def test_stale_during_upload_does_not_move_alias(self):
        self.head.side_effect = [None, None, ValueError("beta moved")]
        self.process.side_effect = lambda *a, **k: self.images.update({TAG: NEW_IMAGE})
        with self.assertRaisesRegex(ValueError, "beta moved"):
            run("publish", NEW, VERSION)
        self.assertEqual(self.process.call_count, 1)
        self.assertEqual(self.process.call_args.args[0][0], "skopeo")

    def test_rerun_finishes_promotion_without_upload(self):
        self.images[TAG] = NEW_IMAGE
        run("prepare", NEW, VERSION)
        self.assertEqual(self.output.read_text(), "build=false\npublish=true\n")
        self.archive.unlink()
        run("publish", NEW, VERSION)
        self.process.assert_called_once()
        self.assertEqual(self.process.call_args.args[0][0], "docker")

    def test_rerun_already_published_does_not_write(self):
        self.images.update({TAG: NEW_IMAGE, "beta": NEW_IMAGE})
        run("prepare", NEW, VERSION)
        self.assertEqual(self.output.read_text(), "build=false\npublish=false\n")
        run("publish", NEW, VERSION)
        self.process.assert_not_called()

    def test_older_version_cannot_replace_alias(self):
        self.images["beta"] = OLD_IMAGE._replace(version="3.0.1-beta.103.sha.bbbbbbb")
        with self.assertRaisesRegex(ValueError, "older or equal"):
            run("publish", NEW, VERSION)
        self.process.assert_not_called()

    def test_short_sha_collision(self):
        self.images[TAG] = NEW_IMAGE._replace(revision="a" * 7 + "b" * 33)
        with self.assertRaisesRegex(ValueError, "short-SHA"):
            run("publish", NEW, VERSION)
        self.process.assert_not_called()

    def test_registry_failure_does_not_publish(self):
        self.registry.return_value.side_effect = HTTPError("https://registry-1.docker.io", 503, "", {}, None)
        with self.assertRaises(HTTPError):
            run("publish", NEW, VERSION)
        self.process.assert_not_called()


class RegistryTests(unittest.TestCase):
    @staticmethod
    def response(data, digest=None):
        response = io.BytesIO(json.dumps(data).encode())
        response.headers = {"Docker-Content-Digest": digest}
        return response

    def test_only_explicit_manifest_unknown_is_absent(self):
        for status, code in ((404, "MANIFEST_UNKNOWN"), (404, "NAME_UNKNOWN"), (429, "TOOMANYREQUESTS")):
            error = HTTPError("https://registry-1.docker.io", status, "", {},
                              self.response({"errors": [{"code": code}]}))
            with self.subTest(status=status, code=code), patch.dict(
                run.__globals__, {"urlopen": lambda *a, **k: self.response({"token": "test"})}
            ):
                inspect = run.__globals__["registry_inspector"]()
                with patch.dict(run.__globals__, {"urlopen": self.fail_request(error)}):
                    if code == "MANIFEST_UNKNOWN":
                        self.assertIsNone(inspect("beta"))
                    else:
                        with self.assertRaises(HTTPError):
                            inspect("beta")

    def test_partial_index_is_rejected(self):
        manifest = {"manifests": [{"digest": "amd", "platform": {"os": "linux", "architecture": "amd64"}}]}
        config = {"config": {"Labels": {"org.opencontainers.image.revision": NEW,
                                       "org.opencontainers.image.version": VERSION}}}
        responses = [self.response({"token": "test"}), self.response(manifest, NEW_IMAGE.digest),
                     self.response({"config": {"digest": "config"}}), self.response(config)]
        with patch.dict(run.__globals__, urlopen=Mock(side_effect=responses)):
            with self.assertRaisesRegex(ValueError, "AMD64 and ARM64"):
                run.__globals__["registry_inspector"]()("beta")

    @staticmethod
    def fail_request(error):
        def fail(*args, **kwargs):
            raise error
        return fail


if __name__ == "__main__":
    unittest.main()
