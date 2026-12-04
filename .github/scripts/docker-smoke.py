"""Exercise the packaged Feedarr application on an ephemeral Docker volume."""

import hashlib
import http.cookiejar
import json
from pathlib import Path
import sqlite3
import struct
import subprocess
import sys
import tempfile
import time
from urllib.error import URLError
from urllib.request import HTTPCookieProcessor, ProxyHandler, Request, build_opener
import zlib


def docker(*args):
    return subprocess.check_output(["docker", *args], text=True).strip()


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def wait_for_health(container, request):
    deadline = time.monotonic() + 90
    while time.monotonic() < deadline:
        state = json.loads(docker("inspect", "--format", "{{json .State}}", container))
        require(state["Running"], f"Container exited with code {state['ExitCode']}")
        if state["Health"]["Status"] == "healthy":
            require(json.loads(request("/health"))["status"] == "up", "HTTP health failed")
            return
        time.sleep(1)
    raise RuntimeError("Docker healthcheck never reported healthy")


def stop(container):
    docker("stop", "--timeout", "30", container)
    require(docker("inspect", "--format", "{{.State.ExitCode}}", container) == "0",
            "Feedarr did not shut down gracefully")


def sqlite_state(db):
    require(db.execute("PRAGMA journal_mode").fetchone()[0] == "wal", "Expected WAL")
    require(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)], "Integrity check failed")
    require(not db.execute("PRAGMA foreign_key_check").fetchall(), "Foreign key check failed")
    return db.execute("SELECT COUNT(*) FROM schema_migrations").fetchone()[0]


def poster_fixture():
    # A small PNG that the real poster pipeline can decode and resize offline.
    def chunk(name, data):
        return struct.pack("!I", len(data)) + name + data + struct.pack("!I", zlib.crc32(name + data))

    width, height = 640, 960
    rows = b"".join(b"\x00" + bytes([i % 255, i * 3 % 255, i * 7 % 255]) * width
                    for i in range(height))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack("!2I5B", width, height, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b""))


def seed_volume(path):
    poster = "tmdb-movie-9001-v2-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.jpg"
    (path / "posters" / poster).write_bytes(poster_fixture())
    with sqlite3.connect(path / "feedarr.db") as db:
        count = sqlite_state(db)
        db.execute("""INSERT INTO sources(id,name,torznab_url,api_key,auth_mode,enabled,created_at_ts,updated_at_ts)
                      VALUES(9001,'ci-fixture','https://fixture.invalid/api','','query',0,1,1)""")
        db.execute("""INSERT INTO media_entities(
                      id,unified_category,title_clean,year,poster_file,created_at_ts,updated_at_ts,retention_origin,
                      tmdb_id,tmdb_media_type,ext_provider,ext_provider_id,ext_snapshot_version,poster_key)
                      VALUES(9001,'Film','Fixture',2026,?,1,1,'automatic',9001,'movie','tmdb','9001',1,'tmdb:movie:9001')""",
                   (poster,))
        db.execute("""INSERT INTO releases(id,source_id,guid,title,created_at_ts,entity_id,unified_category,year)
                      VALUES(9001,9001,'ci-fixture','Fixture',1,9001,'Film',2026)""")
    return count


def run(image, arch):
    require(docker("image", "inspect", "--format", "{{.Architecture}}", image) == arch,
            f"Expected a {arch} image")
    daemon_arch = docker("info", "--format", "{{.Architecture}}")
    require(daemon_arch in {"amd64": ("x86_64", "amd64"), "arm64": ("aarch64", "arm64")}[arch],
            f"Docker daemon architecture {daemon_arch} is incompatible with {arch} native qualification")
    opener = build_opener(ProxyHandler({}), HTTPCookieProcessor(http.cookiejar.CookieJar()))
    volume = docker("volume", "create")
    container = None
    try:
        container = docker("create", "--publish", "127.0.0.1::8080", "--volume", f"{volume}:/app/data",
                           "--env", "App__Updates__Enabled=false", image)

        def start():
            docker("start", container)
            base = "http://" + docker("port", container, "8080/tcp")
            return base

        def request(path, data=None, csrf=None):
            headers = {"Origin": base, "X-Feedarr-Web": "1", "X-Feedarr-Request": "1",
                       "Content-Type": "application/json"}
            if csrf:
                headers["X-Feedarr-CSRF"] = csrf
            body = json.dumps(data).encode() if data is not None else None
            try:
                with opener.open(Request(base + path, data=body, headers=headers), timeout=10) as response:
                    require(response.status == 200, f"Unexpected response for {path}")
                    return response.read()
            except URLError as error:
                raise RuntimeError(f"HTTP request failed for {path}: {error}") from error

        base = start()
        wait_for_health(container, request)
        migrations = Path("src/Feedarr.Api/Data/Migrations")
        expected = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in migrations.glob("*.sql")}
        hashes = docker("exec", container, "sh", "-c", "cd /app/Data/Migrations && sha256sum *.sql")
        actual = {name: digest for digest, name in (line.split() for line in hashes.splitlines())}
        require(expected and actual == expected, "Packaged migrations differ from source")
        print(f"Healthy on a new volume, verified {len(actual)} packaged SQL files", flush=True)

        # The initial password is synthetic and used only on the disposable volume.
        request("/api/auth/create-admin", {"username": "ci-fixture", "password": "CI disposable login 2026!",
                                          "passwordConfirmation": "CI disposable login 2026!"})
        stop(container)
        with tempfile.TemporaryDirectory() as tmp:
            snapshot = Path(tmp) / "snapshot"
            snapshot.mkdir()
            docker("cp", f"{container}:/app/data/.", str(snapshot))
            count = seed_volume(snapshot)
            require(count == len(expected), f"Only {count} migrations were applied")
            docker("cp", str(snapshot) + "/.", f"{container}:/app/data/")

        base = start()
        wait_for_health(container, request)
        session = json.loads(request("/api/auth/session"))
        require(session["authenticated"], "Session did not survive container restart")
        require(json.loads(request("/api/maintenance/vacuum", {}, session["csrfToken"]))["ok"],
                "SQLite maintenance write failed")
        for width in (342, 500, 780):
            data = request(f"/api/posters/release/9001/thumb/{width}")
            require(data[:4] == b"RIFF" and data[8:12] == b"WEBP", f"Missing WebP thumbnail {width}")
        docker("exec", container, "sh", "-ec",
               'test -s "$(find /app/data/posters -path "*/tmdb-movie-9001/original.jpg" -print -quit)"')
        modules = docker("exec", "--user", "10001:10001", container, "cat", "/proc/1/maps")
        for library in ("libe_sqlite3.so", "libSkiaSharp.so"):
            require(library in modules, f"Feedarr did not load {library}")
        print("Healthy on restart, SQLite and SkiaSharp loaded, poster and three WebP thumbnails generated",
              flush=True)
        stop(container)
        with tempfile.TemporaryDirectory() as tmp:
            snapshot = Path(tmp) / "snapshot"
            snapshot.mkdir()
            docker("cp", f"{container}:/app/data/.", str(snapshot))
            with sqlite3.connect(snapshot / "feedarr.db") as db:
                require(sqlite_state(db) == count, "Migration count changed after restart")
                logs = db.execute("SELECT COUNT(*) FROM activity_log WHERE message='Database optimized (VACUUM)'")
                require(logs.fetchone()[0] == 1, "SQLite write did not persist")
        print("Graceful shutdown, persistent WAL write, integrity and foreign keys verified", flush=True)
    finally:
        if container:
            try:
                if sys.exc_info()[0]:
                    subprocess.run(["docker", "logs", "--tail", "100", container], check=False)
            finally:
                subprocess.run(["docker", "rm", "-f", container], stdout=subprocess.DEVNULL, check=True)
        docker("volume", "rm", volume)


if __name__ == "__main__":
    run(*sys.argv[1:])
