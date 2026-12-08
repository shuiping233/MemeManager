#!/usr/bin/env python3
"""Sync GitHub Releases into per-version wiki changelog source files.

Writes docs/wiki/changelog/zh/v*.md with YAML frontmatter. The docs site
aggregates these files into the public changelog page at build time.

Run from anywhere; paths are resolved relative to the repository root.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import sys
import urllib.error
import urllib.request
from datetime import datetime
from pathlib import Path
from typing import Any

REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_REPO = "shuiping233/MemeManager"
DEFAULT_OUTPUT_ROOT = REPO_ROOT / "docs/wiki/changelog/zh"
DOWNLOAD_MARKERS = (
    re.compile(r"(?m)^\s*##\s+下载选择\s*$"),
    re.compile(r"(?m)^\s*##+\s*(?:下载选择|下载)\s*$"),
    re.compile(r"(?m)^\s*###\s+GitHub 下载\s*$"),
)


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--repo",
        default=os.environ.get("GITHUB_REPOSITORY", DEFAULT_REPO),
        help="GitHub repository in owner/name form",
    )
    parser.add_argument(
        "--token",
        default=os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN"),
        help="GitHub token; defaults to GITHUB_TOKEN or GH_TOKEN",
    )
    parser.add_argument(
        "--releases-json",
        default="",
        help="Read release objects from a saved JSON file instead of the API",
    )
    parser.add_argument(
        "--output-root",
        default=str(DEFAULT_OUTPUT_ROOT),
        help="Directory for per-version source Markdown files",
    )
    return parser.parse_args()


def fetch_releases(repo: str, token: str | None) -> list[dict[str, Any]]:
    releases: list[dict[str, Any]] = []
    page = 1
    while True:
        url = f"https://api.github.com/repos/{repo}/releases?per_page=100&page={page}"
        request = urllib.request.Request(url)
        request.add_header("Accept", "application/vnd.github+json")
        request.add_header("User-Agent", "MemeManager-Changelog-Sync")
        request.add_header("X-GitHub-Api-Version", "2022-11-28")
        if token:
            request.add_header("Authorization", f"Bearer {token}")
        try:
            with urllib.request.urlopen(request, timeout=30) as response:
                data = json.load(response)
        except urllib.error.HTTPError as exc:
            detail = exc.read().decode("utf-8", errors="replace")
            raise SystemExit(f"GitHub API 请求失败 ({exc.code}): {detail}") from exc
        if not isinstance(data, list):
            raise SystemExit("GitHub API 返回格式异常: 期望 release 数组")
        releases.extend(item for item in data if isinstance(item, dict))
        if len(data) < 100:
            break
        page += 1
    return releases


def load_releases(path: str) -> list[dict[str, Any]]:
    data = json.loads(Path(path).read_text(encoding="utf-8"))
    if isinstance(data, dict):
        data = data.get("releases", [])
    if not isinstance(data, list):
        raise SystemExit("releases JSON 格式异常: 期望数组或包含 releases 数组的对象")
    return [item for item in data if isinstance(item, dict)]


def release_date(release: dict[str, Any]) -> str:
    raw = release.get("published_at") or release.get("created_at") or ""
    if not raw:
        return ""
    try:
        return datetime.fromisoformat(str(raw).replace("Z", "+00:00")).strftime("%Y-%m-%d")
    except ValueError:
        return str(raw)[:10]


def strip_download_section(body: str) -> str:
    body = body.replace("\r\n", "\n").replace("\r", "\n").strip()
    for pattern in DOWNLOAD_MARKERS:
        match = pattern.search(body)
        if match:
            body = body[: match.start()]
            break
    body = re.sub(r"\n\s*-{3,}\s*$", "", body.strip())
    return body.strip()


def release_slug(tag: str, release_id: Any, used: set[str]) -> str:
    slug = re.sub(r"[^A-Za-z0-9._-]+", "-", tag).strip(".-")
    if not slug:
        slug = f"release-{release_id or 'unknown'}"
    candidate = slug
    suffix = 2
    while candidate in used:
        candidate = f"{slug}-{suffix}"
        suffix += 1
    used.add(candidate)
    return candidate


def render_release_source(release: dict[str, Any], repo: str) -> str:
    tag = str(release.get("tag_name") or "unknown")
    date = release_date(release)
    html_url = release.get("html_url") or f"https://github.com/{repo}/releases/tag/{tag}"
    body = strip_download_section(str(release.get("body") or ""))

    frontmatter = ["---", f"tag: {tag}"]
    if date:
        frontmatter.append(f"date: {date}")
    frontmatter.append(f"url: {html_url}")
    if release.get("prerelease"):
        frontmatter.append("prerelease: true")
    frontmatter.append("---")

    header = "\n".join(frontmatter)
    return f"{header}\n\n{body}\n" if body else f"{header}\n"


def main() -> int:
    args = parse_args()
    releases = load_releases(args.releases_json) if args.releases_json else fetch_releases(args.repo, args.token)
    releases = [release for release in releases if not release.get("draft")]
    releases.sort(key=lambda item: item.get("published_at") or item.get("created_at") or "", reverse=True)

    used_slugs: set[str] = set()
    prepared = []
    for release in releases:
        item = dict(release)
        item["slug"] = release_slug(str(item.get("tag_name") or ""), item.get("id"), used_slugs)
        prepared.append(item)

    output_root = Path(args.output_root)
    output_root.mkdir(parents=True, exist_ok=True)
    for old_page in output_root.glob("*.md"):
        old_page.unlink()

    for release in prepared:
        page_path = output_root / f"{release['slug']}.md"
        page_path.write_text(render_release_source(release, args.repo), encoding="utf-8", newline="\n")

    print(f"已同步 {len(prepared)} 个版本到 {output_root}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
