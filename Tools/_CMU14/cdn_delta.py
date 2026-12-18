"""CMU14: reuse unchanged compressed ZIP members without repacking either release."""
import gzip
import hashlib
import http.client
import json
import re
import struct
import tempfile
import time
import zipfile
from pathlib import Path
from urllib.parse import urlsplit

FILES = ("SS14.Server_linux-x64.zip", "SS14.Client.zip")
CHUNK = 4 * 1024**2
MAX_PATCH = 256 * 1024**2
MAX_FILE = 1536 * 1024**2
PREFIX = "/fork/rumc/delta/v1/"
RECORD = struct.Struct("<II")  # literal length, one-based index of next copied member (0 ends file)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").digest()


def members(path):
    with path.open("rb") as f, zipfile.ZipFile(f) as z:
        for entry in sorted(z.infolist(), key=lambda e: e.header_offset):
            size = entry.compress_size
            if not 512 < size <= 64 * 1024**2:
                continue
            f.seek(entry.header_offset + 26)
            offset = entry.header_offset + 30 + sum(struct.unpack("<HH", f.read(4)))
            f.seek(offset)
            yield hashlib.sha256(f.read(size)).digest(), (path, offset, size)


def index(folder):
    return [item for name in FILES for item in members(folder / name)]


def encode(paths, hashes, destination):
    # Index ordering is shared by sender and receiver. The new server ZIP also
    # supplies shared assemblies for the client once it has been verified.
    lookup = {h: i for i, h in enumerate(hashes, 1)}
    with gzip.GzipFile(fileobj=destination, mode="wb", compresslevel=3, mtime=0) as out:
        for name in FILES:
            path = paths[name]
            out.write(digest(path))
            cursor = 0
            with path.open("rb") as src:
                for h, (_, offset, size) in members(path):
                    if h not in lookup:
                        continue
                    out.write(RECORD.pack(offset - cursor, lookup[h]))
                    src.seek(cursor)
                    out.write(src.read(offset - cursor))
                    cursor = offset + size
                out.write(RECORD.pack(path.stat().st_size - cursor, 0))
                src.seek(cursor)
                while data := src.read(CHUNK):
                    out.write(data)
            if name == FILES[0]:
                for i, (h, _) in enumerate(members(path), len(hashes) + 1):
                    lookup[h] = i


def decode(base, patch, folder):
    from contextlib import ExitStack

    refs = [ref for _, ref in index(base)]
    with ExitStack() as stack:
        sources = {}
        stream = stack.enter_context(gzip.GzipFile(fileobj=patch, mode="rb"))
        for name in FILES:
            expected = stream.read(32)
            path = folder / name
            with path.open("xb") as dst:
                while True:
                    length, number = RECORD.unpack(stream.read(RECORD.size))
                    if dst.tell() + length > MAX_FILE or number > len(refs):
                        raise ValueError("Invalid delta record")
                    while length:
                        data = stream.read(min(length, CHUNK))
                        if not data:
                            raise ValueError("Truncated literal")
                        dst.write(data)
                        length -= len(data)
                    if not number:
                        break
                    source, offset, size = refs[number - 1]
                    if dst.tell() + size > MAX_FILE:
                        raise ValueError("Oversized file")
                    if source not in sources:
                        sources[source] = stack.enter_context(source.open("rb"))
                    src = sources[source]
                    src.seek(offset)
                    dst.write(src.read(size))
            if digest(path) != expected:
                raise ValueError("Reconstructed ZIP digest mismatch")
            if name == FILES[0]:
                refs.extend(ref for _, ref in members(path))
        if stream.read(1):
            raise ValueError("Trailing data")


def request(host, token, route, body, attempts=3):
    for attempt in range(attempts):
        conn = http.client.HTTPSConnection(host, timeout=120)
        try:
            conn.request("POST", PREFIX + route, body, {"Authorization": "Bearer " + token})
            response = conn.getresponse()
            if response.status == 200:
                return response.read()
            if response.status not in (408, 429, 500, 502, 503, 504):
                raise ValueError(f"Delta HTTP {response.status}")
            raise OSError(f"Delta HTTP {response.status}")
        except (OSError, http.client.HTTPException):
            if attempt + 1 == attempts:
                raise
            time.sleep(2 ** attempt)
        finally:
            conn.close()


def upload(url, token, version, files, verify=False, transport=request):
    paths = {Path(f).name: Path(f) for f in files}
    endpoint = urlsplit(url)
    if (set(paths) != set(FILES) or len(files) != 2 or not token or
            not re.fullmatch("[0-9a-f]{40}", version) or endpoint.scheme != "https"):
        return False
    host = endpoint.netloc
    try:
        response = transport(host, token, "index", b"")
        base = response[:40].decode("ascii")
        if not re.fullmatch("[0-9a-f]{40}", base) or len(response[40:]) % 32:
            raise ValueError("Invalid delta index")
        hashes = [h for (h,) in struct.iter_unpack("32s", response[40:])]
        with tempfile.TemporaryFile() as patch:
            encode(paths, hashes, patch)
            size = patch.tell()
            original = sum(p.stat().st_size for p in paths.values())
            if size > MAX_PATCH or size >= original:
                return False
            print(f"Delta from {base}: {size:,} of {original:,} bytes", flush=True)
            patch.seek(0)
            key = hashlib.file_digest(patch, "sha256").hexdigest()
            patch.seek(0)
            while data := patch.read(CHUNK):
                offset = patch.tell() - len(data)
                transport(host, token, f"chunk/{key}/{offset}", data)
                print(f"Uploaded {patch.tell():,}/{size:,}", flush=True)
    except (OSError, ValueError, http.client.HTTPException) as exc:
        print(f"Delta staging unavailable ({type(exc).__name__}), using normal upload.")
        return False

    # After forwarding begins the transaction may be partially populated.
    # Never silently retry or mix two upload strategies in this state.
    action = "verify" if verify else "apply"
    result = transport(host, token, f"{action}/{key}/{base}/{version}", b"", attempts=1)
    expected = {name: digest(path).hex() for name, path in paths.items()}
    if json.loads(result) != expected:
        raise ValueError("CDN returned unexpected SHA-256")
    print(f"Verified both ZIPs ({action}).")
    return True
