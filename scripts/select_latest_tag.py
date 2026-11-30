from __future__ import annotations

import argparse
import json
import re
from dataclasses import dataclass
from functools import cmp_to_key
from pathlib import Path

_TAG_PATTERN = re.compile(
    r"^[vV]?(?P<major>0|[1-9]\d*)"
    r"(?:\.(?P<minor>0|[1-9]\d*))?"
    r"(?:\.(?P<patch>0|[1-9]\d*))?"
    r"(?:-(?P<prerelease>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?"
    r"(?:\+(?P<build>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$"
)


@dataclass(frozen=True)
class ReleaseTag:
    tag: str
    version: str
    major: int
    minor: int
    patch: int
    prerelease: tuple[str, ...]

    @classmethod
    def parse(cls, tag: str) -> "ReleaseTag | None":
        match = _TAG_PATTERN.fullmatch(tag.strip())
        if match is None:
            return None

        prerelease = tuple((match.group("prerelease") or "").split(".")) if match.group("prerelease") else ()
        for identifier in prerelease:
            if identifier.isdigit() and len(identifier) > 1 and identifier.startswith("0"):
                return None

        major = int(match.group("major"))
        minor = int(match.group("minor") or 0)
        patch = int(match.group("patch") or 0)
        version = f"{major}.{minor}.{patch}"
        if prerelease:
            version += "-" + ".".join(prerelease)
        return cls(tag.strip(), version, major, minor, patch, prerelease)


def _compare_prerelease(left: tuple[str, ...], right: tuple[str, ...]) -> int:
    if not left and not right:
        return 0
    if not left:
        return 1
    if not right:
        return -1

    for left_id, right_id in zip(left, right):
        if left_id == right_id:
            continue
        left_numeric = left_id.isdigit()
        right_numeric = right_id.isdigit()
        if left_numeric and right_numeric:
            return (int(left_id) > int(right_id)) - (int(left_id) < int(right_id))
        if left_numeric != right_numeric:
            return -1 if left_numeric else 1
        return (left_id > right_id) - (left_id < right_id)

    return (len(left) > len(right)) - (len(left) < len(right))


def _compare_versions(left: ReleaseTag, right: ReleaseTag) -> int:
    left_core = (left.major, left.minor, left.patch)
    right_core = (right.major, right.minor, right.patch)
    if left_core != right_core:
        return (left_core > right_core) - (left_core < right_core)
    return _compare_prerelease(left.prerelease, right.prerelease)


def _compare_tags(left: ReleaseTag, right: ReleaseTag) -> int:
    version_order = _compare_versions(left, right)
    if version_order != 0:
        return version_order
    return (left.tag > right.tag) - (left.tag < right.tag)


def select_latest_tag(tags: list[str], current_tag: str) -> dict[str, object]:
    candidates = [parsed for tag in tags if (parsed := ReleaseTag.parse(tag)) is not None]
    if not candidates:
        raise ValueError("没有找到有效的版本 Tag")

    latest = max(candidates, key=cmp_to_key(_compare_tags))
    return {
        "tag": latest.tag,
        "version": latest.version,
        "is_latest": latest.tag == current_tag,
    }


def _write_github_output(path: Path, result: dict[str, object]) -> None:
    lines = [
        f"tag={result['tag']}",
        f"version={result['version']}",
        f"is_latest={str(result['is_latest']).lower()}",
    ]
    with path.open("a", encoding="utf-8") as output:
        output.write("\n".join(lines) + "\n")


def main() -> None:
    parser = argparse.ArgumentParser(description="Select the latest semantic version tag for release.")
    parser.add_argument("--current", required=True, help="Tag that triggered this workflow run.")
    parser.add_argument("--github-output", type=Path, help="Append outputs to GitHub Actions output file.")
    args = parser.parse_args()

    import subprocess

    completed = subprocess.run(
        ["git", "tag", "--list"],
        check=True,
        capture_output=True,
        text=True,
    )
    result = select_latest_tag(completed.stdout.splitlines(), args.current)
    print(json.dumps(result, ensure_ascii=False))
    if args.github_output is not None:
        _write_github_output(args.github_output, result)


if __name__ == "__main__":
    main()
