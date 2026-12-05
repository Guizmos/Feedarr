#!/usr/bin/env python3
"""Publish a validated beta from a local OCI archive, or finish a previous upload."""

import json
import os
import re
import subprocess
import sys
from pathlib import Path
from typing import NamedTuple
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
from urllib.request import Request, urlopen

REPOSITORY = "guizmos/feedarr"
IMAGE = f"docker.io/{REPOSITORY}"
REGISTRY = f"https://registry-1.docker.io/v2/{REPOSITORY}"
VERSION = re.compile(r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)-beta\.([1-9][0-9]*)\.sha\.([0-9a-f]{7})")
MANIFEST_TYPES = ", ".join((
    "application/vnd.oci.image.index.v1+json",
    "application/vnd.oci.image.manifest.v1+json",
    "application/vnd.docker.distribution.manifest.list.v2+json",
    "application/vnd.docker.distribution.manifest.v2+json",
))


class Image(NamedTuple):
    digest: str
    revision: str
    version: str


def registry_inspector():
    query = urlencode({"service": "registry.docker.io", "scope": f"repository:{REPOSITORY}:pull"})
    with urlopen(f"https://auth.docker.io/token?{query}", timeout=15) as response:
        token = json.load(response)["token"]

    def fetch(path, allow_missing=False):
        request = Request(f"{REGISTRY}/{path}", headers={
            "Authorization": f"Bearer {token}", "Accept": MANIFEST_TYPES,
        })
        try:
            with urlopen(request, timeout=15) as response:
                return json.load(response), response.headers.get("Docker-Content-Digest")
        except HTTPError as error:
            if allow_missing and error.code == 404:
                errors = json.load(error).get("errors", [])
                if any(item.get("code") == "MANIFEST_UNKNOWN" for item in errors):
                    return None, None
            raise

    def inspect(tag):
        index, digest = fetch(f"manifests/{tag}", allow_missing=True)
        if index is None:
            return None
        if not digest or not re.fullmatch(r"sha256:[0-9a-f]{64}", digest):
            raise ValueError(f"No valid registry digest for {tag}")
        platforms = []
        versions = set()
        for item in index["manifests"]:
            platform = item.get("platform", {})
            if platform.get("os") != "linux" or platform.get("architecture") not in ("amd64", "arm64"):
                continue
            platforms.append(platform["architecture"])
            manifest, _ = fetch(f"manifests/{item['digest']}")
            config, _ = fetch(f"blobs/{manifest['config']['digest']}")
            labels = config["config"]["Labels"]
            versions.add((labels["org.opencontainers.image.revision"], labels["org.opencontainers.image.version"]))
        if sorted(platforms) != ["amd64", "arm64"] or len(versions) != 1:
            raise ValueError(f"{tag} does not have matching AMD64 and ARM64 beta metadata")
        revision, version = versions.pop()
        version_key(version, revision)
        return Image(digest, revision, version)

    return inspect


def version_key(version, revision):
    match = VERSION.fullmatch(version)
    if not match or not re.fullmatch(r"[0-9a-f]{40}", revision) or match[5] != revision[:7]:
        raise ValueError(f"Invalid beta version or revision: {version} ({revision})")
    return tuple(int(match[i]) for i in range(1, 5))


def plan(candidate, alias, sha, version):
    """Return whether to build/upload and whether the beta alias needs promotion."""
    requested = version_key(version, sha)
    if candidate and candidate.revision != sha:
        raise ValueError("The short-SHA tag belongs to a different commit")
    if alias and candidate and alias.digest == candidate.digest:
        return False, False
    if alias and alias.revision == sha:
        raise ValueError("Beta already refers to this commit with a different digest")
    proposed = version_key(candidate.version, sha) if candidate else requested
    if alias and proposed <= version_key(alias.version, alias.revision):
        raise ValueError("Refusing to move beta to an older or equal version")
    return candidate is None, True


def require_current(sha):
    ref = "refs/heads/beta"
    remote = subprocess.check_output(["git", "ls-remote", "--exit-code", "origin", ref], text=True)
    if remote.split() != [sha, ref]:
        raise ValueError("Beta has moved since this workflow's validated push")


def run(mode, sha, version):
    require_current(sha)
    tag = f"beta-{sha[:7]}"
    inspect = registry_inspector()
    candidate, alias = inspect(tag), inspect("beta")
    build, publish = plan(candidate, alias, sha, version)
    if mode == "prepare":
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            print(f"build={str(build).lower()}\npublish={str(publish).lower()}", file=output)
    if not publish:
        print(f"Beta already points to {sha}; nothing to publish")
        return
    if mode == "prepare":
        return

    if build:
        archive = Path(os.environ["BETA_ARCHIVE"])
        if not archive.is_file():
            raise ValueError("The validated job does not have a local OCI archive")
        auth = Path(os.environ.get("DOCKER_CONFIG", Path.home() / ".docker")) / "config.json"
        require_current(sha)
        subprocess.run(["skopeo", "copy", "--all", "--preserve-digests", "--dest-authfile",
                        str(auth), f"oci-archive:{archive}", f"docker://{IMAGE}:{tag}"], check=True)
        candidate = inspect(tag)
        if not candidate or candidate.revision != sha or candidate.version != version:
            raise ValueError("The uploaded index does not match the validated build")
        if not plan(candidate, inspect("beta"), sha, version)[1]:
            return

    require_current(sha)
    subprocess.run(["docker", "buildx", "imagetools", "create", "--tag", f"{IMAGE}:beta",
                    f"{IMAGE}@{candidate.digest}"], check=True)


if __name__ == "__main__":
    try:
        mode = sys.argv[1]
        if mode not in ("prepare", "publish"):
            raise ValueError("Expected prepare or publish")
        run(mode, os.environ["GITHUB_SHA"], os.environ["BETA_VERSION"])
    except (ValueError, KeyError, TypeError, IndexError, OSError, URLError, subprocess.CalledProcessError) as error:
        sys.exit(str(error))
