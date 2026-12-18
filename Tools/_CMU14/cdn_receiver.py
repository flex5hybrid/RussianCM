"""Single synchronous worker behind nginx. Only the existing publish token is accepted."""
import hashlib
import hmac
import http.client
import json
import os
import re
import tempfile
from pathlib import Path

from cdn_delta import CHUNK, FILES, MAX_PATCH, PREFIX, decode, digest, index

BUILDS = Path(os.environ.get("DELTA_BUILDS", "/builds"))
WORK = Path(os.environ.get("DELTA_WORK", "/tmp"))
CDN = ("127.0.0.1", 8080)
SHA = "[0-9a-f]{40}"
KEY = "[0-9a-f]{64}"


def published():
    conn = http.client.HTTPConnection(*CDN, timeout=10)
    try:
        conn.request("GET", "/fork/rumc/manifest")
        response = conn.getresponse()
        if response.status != 200:
            raise RuntimeError("Manifest unavailable")
        return json.loads(response.read())["builds"]
    finally:
        conn.close()


def forward(folder, version, auth):
    for name in FILES:
        path = folder / name
        conn = http.client.HTTPConnection(*CDN, timeout=60, blocksize=256 * 1024)
        try:
            with path.open("rb") as f:
                conn.request("POST", "/fork/rumc/publish/file", f, {
                    "Host": "cdn.rumc.dev",
                    "Authorization": auth,
                    "Content-Type": "application/octet-stream",
                    "Content-Length": str(path.stat().st_size),
                    "Robust-Cdn-Publish-File": name,
                    "Robust-Cdn-Publish-Version": version,
                })
                response = conn.getresponse()
                if response.status not in (200, 201, 204):
                    raise RuntimeError(f"CDN rejected {name}: HTTP {response.status}")
        finally:
            conn.close()


def handle(env):
    auth = env.get("HTTP_AUTHORIZATION", "")
    if not hmac.compare_digest(hashlib.sha256(auth.encode()).hexdigest(), os.environ["DELTA_AUTH_SHA256"]):
        return "403 Forbidden", b""
    path = env["PATH_INFO"]
    if env["REQUEST_METHOD"] != "POST" or not path.startswith(PREFIX):
        return "404 Not Found", b""
    route = path[len(PREFIX):]
    if route == "index":
        builds = published()
        base = max(builds, key=lambda v: builds[v]["time"])
        if not re.fullmatch(SHA, base):
            return "409 Conflict", b""
        return "200 OK", base.encode() + b"".join(h for h, _ in index(BUILDS / base))

    # One bounded staging slot per worker. Retransmitting a chunk overwrites
    # that offset. A stale or concurrent upload cannot pass the full digest.
    patch = WORK / "release.patch"
    chunk = re.fullmatch(f"chunk/({KEY})/([0-9]+)", route)
    if chunk:
        offset = int(chunk[2])
        size = int(env.get("CONTENT_LENGTH") or 0)
        if not 0 < size <= CHUNK or offset % CHUNK or offset + size > MAX_PATCH:
            return "413 Content Too Large", b""
        data = env["wsgi.input"].read(size)
        if len(data) != size:
            return "400 Bad Request", b""
        with patch.open("wb" if not offset else "r+b") as f:
            f.seek(offset)
            f.write(data)
        return "200 OK", b""

    match = re.fullmatch(f"(verify|apply)/({KEY})/({SHA})/({SHA})", route)
    if not match:
        return "404 Not Found", b""
    action, key, base, version = match.groups()
    builds = published()
    if base not in builds or digest(patch).hex() != key or (action == "apply" and version in builds):
        return "409 Conflict", b""
    with tempfile.TemporaryDirectory(dir=WORK) as temp:
        folder = Path(temp)
        with patch.open("rb") as stream:
            decode(BUILDS / base, stream, folder)
        hashes = {name: digest(folder / name).hex() for name in FILES}
        if action == "apply":
            forward(folder, version, auth)
        patch.unlink()
        return "200 OK", json.dumps(hashes).encode()


def application(env, start_response):
    try:
        status, data = handle(env)
    except Exception as exc:
        print(f"Delta failed: {type(exc).__name__}", flush=True)
        status, data = "500 Internal Server Error", b""
    start_response(status, [("Content-Type", "application/octet-stream"),
                            ("Content-Length", str(len(data))), ("Cache-Control", "no-store")])
    return [data]
