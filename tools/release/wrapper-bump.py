#!/usr/bin/env python3
"""Points RemoteUrls.json at a published EchokrauTTS release (CI job wrapper-bump).

    python3 tools/release/wrapper-bump.py <tag>

Started from echokrautts' manual job plugin-bump (docs/claude/release-pipeline.md > EchokrauTTS bump).
Refuses before writing unless: the tag has four numbers, the GitHub release of the tag is published
(a draft is invisible without a token, so 404) with EchokrauTTS.zip, the download URL and engines.json
at the tag answer, and the tag is newer than the current echokrauTtsVersion. Then it rewrites only the
two values in place, so the rest of the file keeps its exact bytes. Standard library only.
"""

from __future__ import annotations

import json
import re
import sys
import urllib.error
import urllib.request
from pathlib import Path

ASSET = "EchokrauTTS.zip"
TAG_PATTERN = re.compile(r"^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$")
REMOTE_URLS = Path(__file__).resolve().parent.parent.parent / "Echokraut" / "Resources" / "RemoteUrls.json"
TIMEOUT_SECONDS = 30


class BumpError(Exception):
    pass


def version_key(version: str) -> tuple[int, ...]:
    return tuple(int(part) for part in version.split("."))


def fetch(url: str, accept: str = "*/*") -> tuple[int, bytes]:
    request = urllib.request.Request(url, headers={"Accept": accept, "User-Agent": "echokraut-wrapper-bump"})
    try:
        with urllib.request.urlopen(request, timeout=TIMEOUT_SECONDS) as response:
            return response.status, response.read()
    except urllib.error.HTTPError as exc:
        return exc.code, b""


def github_repo(urls: dict) -> str:
    match = re.match(r"^https://github\.com/([^/]+/[^/]+)/releases/download/", urls["echokrauTtsUrl"])
    if not match:
        raise BumpError(f"echokrauTtsUrl {urls['echokrauTtsUrl']!r} is not a GitHub release download URL")
    return match.group(1)


def check(tag: str, urls: dict, get=fetch) -> str:
    """Returns the new download URL, or raises BumpError with the reason."""
    if not TAG_PATTERN.match(tag):
        raise BumpError(f"tag {tag!r} is not four dot-separated numbers")
    current = urls["echokrauTtsVersion"]
    if version_key(tag) <= version_key(current):
        raise BumpError(f"tag {tag} is not newer than the current echokrauTtsVersion {current}")

    repo = github_repo(urls)
    status, body = get(f"https://api.github.com/repos/{repo}/releases/tags/{tag}", "application/vnd.github+json")
    if status != 200:
        raise BumpError(f"GitHub has no published release {tag} in {repo} (HTTP {status}); run github-release first")
    release = json.loads(body)
    if release.get("draft"):
        raise BumpError(f"release {tag} is still a draft")
    if ASSET not in [a.get("name") for a in release.get("assets", [])]:
        raise BumpError(f"release {tag} has no asset {ASSET}")

    download = f"https://github.com/{repo}/releases/download/{tag}/{ASSET}"
    status, _ = get(download)
    if status != 200:
        raise BumpError(f"{download} answers HTTP {status}")
    engines = urls["echokrauTtsEnginesUrl"].replace("{version}", tag)
    status, _ = get(engines)
    if status != 200:
        raise BumpError(f"{engines} answers HTTP {status}")
    return download


def rewrite(text: str, tag: str, download: str) -> str:
    for key, value in (("echokrauTtsVersion", tag), ("echokrauTtsUrl", download)):
        text, count = re.subn(rf'("{key}"\s*:\s*)"[^"]*"', lambda m: f'{m.group(1)}"{value}"', text)
        if count != 1:
            raise BumpError(f"RemoteUrls.json has {count} '{key}' entries, expected 1")
    return text


def main(argv: list[str]) -> int:
    if len(argv) != 1:
        print("usage: wrapper-bump.py <tag>", file=sys.stderr)
        return 64
    tag = argv[0]
    text = REMOTE_URLS.read_text(encoding="utf-8")
    try:
        download = check(tag, json.loads(text))
        REMOTE_URLS.write_text(rewrite(text, tag, download), encoding="utf-8")
    except BumpError as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 1
    print(f"RemoteUrls.json now points at EchokrauTTS {tag}: {download}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
