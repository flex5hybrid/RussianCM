import hashlib
import io
import os
import sys
import tempfile
import threading
import unittest
import zipfile
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
import cdn_delta as delta
import cdn_receiver as receiver


class Transfer(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.base = "a" * 40
        self.release = "b" * 40
        previous = self.root / self.base
        previous.mkdir()
        shared = os.urandom(10000)
        changed = os.urandom(7000)
        self.files = [self.root / name for name in delta.FILES]
        for f in self.files:
            for folder in (previous, self.root):
                with zipfile.ZipFile(folder / f.name, "w", zipfile.ZIP_DEFLATED) as z:
                    z.writestr("common", shared)
                    z.writestr("assembly", changed if folder == self.root else b"old")
                    z.writestr("small", f.name)
        self.enterContext(patch.multiple(receiver, BUILDS=self.root, WORK=self.root, CHUNK=4096))
        self.enterContext(patch.object(delta, "CHUNK", 4096))
        self.enterContext(patch.dict(os.environ, DELTA_AUTH_SHA256=hashlib.sha256(b"Bearer test").hexdigest()))
        self.enterContext(patch.object(receiver, "published", return_value={self.base: {"time": "1"}}))
        self.forward = self.enterContext(patch.object(receiver, "forward"))

    def send(self, host, token, route, data, attempts=3):
        env = dict(PATH_INFO=delta.PREFIX + route, HTTP_AUTHORIZATION="Bearer " + token,
                   REQUEST_METHOD="POST", CONTENT_LENGTH=str(len(data)))
        status = []
        for _ in range(2 if route.startswith("chunk/") else 1):
            env["wsgi.input"] = io.BytesIO(data)
            result = receiver.application(env, lambda s, h: status.append(s))[0]
            if status[-1] != "200 OK":
                raise ValueError(status[-1])
        return result

    def upload(self, **kwargs):
        return delta.upload("https://example.invalid/", "test", self.release, self.files,
                            transport=kwargs.pop("transport", self.send), **kwargs)

    def test_pair_including_duplicate_chunks(self):
        def check(folder, version, auth):
            self.assertEqual(version, self.release)
            for path in self.files:
                self.assertEqual(path.read_bytes(), (folder / path.name).read_bytes())
        self.forward.side_effect = check
        self.assertTrue(self.upload())
        self.forward.assert_called_once()

    def test_verify_does_not_publish(self):
        self.assertTrue(self.upload(verify=True))
        self.forward.assert_not_called()

    def test_no_fallback_on_corruption(self):
        def corrupt(host, token, route, body, **kw):
            if route.startswith("apply/"):
                (self.root / "release.patch").write_bytes(b"wrong")
            return self.send(host, token, route, body, **kw)
        with self.assertRaisesRegex(ValueError, "409"):
            self.upload(transport=corrupt)
        self.forward.assert_not_called()

    def test_changed_baseline_blocks_forwarding(self):
        def swap(host, token, route, body, **kw):
            if route.startswith("apply/"):
                (self.root / self.base / delta.FILES[0]).write_bytes(b"missing")
            return self.send(host, token, route, body, **kw)
        with self.assertRaisesRegex(ValueError, "500"):
            self.upload(transport=swap)
        self.forward.assert_not_called()

    def test_missing_receiver_falls_back(self):
        self.assertFalse(self.upload(transport=lambda *a: b""))
        self.forward.assert_not_called()

    def test_reject_credentials_and_paths(self):
        with self.assertRaisesRegex(ValueError, "403"):
            self.send("", "wrong", "index", b"")
        with self.assertRaisesRegex(ValueError, "404"):
            self.send("", "test", "chunk/../0", b"")

    def test_partial_forward_never_falls_back(self):
        self.forward.side_effect = OSError()
        with self.assertRaisesRegex(ValueError, "500"):
            self.upload()
        self.forward.assert_called_once()

    def test_loopback_cdn_receives_verified_files_only(self):
        received = []

        class Handler(BaseHTTPRequestHandler):
            def do_POST(self):
                received.append((self.path, self.headers["Robust-Cdn-Publish-File"],
                                 self.headers["Robust-Cdn-Publish-Version"], self.headers["Authorization"],
                                 self.rfile.read(int(self.headers["Content-Length"]))))
                self.send_response(204)
                self.end_headers()

        with HTTPServer(("127.0.0.1", 0), Handler) as http, patch.object(receiver, "CDN", http.server_address):
            worker = threading.Thread(target=http.serve_forever, daemon=True)
            worker.start()
            try:
                self.forward.side_effect = forward_to_cdn
                self.assertTrue(self.upload())
            finally:
                http.shutdown()
                worker.join()
        self.assertEqual(received, [("/fork/rumc/publish/file", p.name, self.release, "Bearer test",
                                     p.read_bytes()) for p in self.files])


forward_to_cdn = receiver.forward
