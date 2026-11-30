from __future__ import annotations

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from select_latest_tag import ReleaseTag, select_latest_tag


class SelectLatestTagTests(unittest.TestCase):
    def test_selects_highest_semantic_version(self) -> None:
        result = select_latest_tag(["v1.2.0", "v1.10.0", "v2.0.0", "not-a-version"], "v2.0.0")

        self.assertEqual(result, {"tag": "v2.0.0", "version": "2.0.0", "is_latest": True})

    def test_normalizes_short_and_numeric_tags(self) -> None:
        self.assertEqual(ReleaseTag.parse("v1.2").version, "1.2.0")
        self.assertEqual(ReleaseTag.parse("10").version, "10.0.0")

    def test_stable_release_is_newer_than_prerelease(self) -> None:
        result = select_latest_tag(["v1.0.0-beta.1", "v1.0.0"], "v1.0.0")

        self.assertEqual(result["tag"], "v1.0.0")
        self.assertTrue(result["is_latest"])

    def test_prerelease_identifiers_follow_semver_order(self) -> None:
        result = select_latest_tag(["v1.0.0-beta.2", "v1.0.0-beta.10"], "v1.0.0-beta.10")

        self.assertEqual(result["tag"], "v1.0.0-beta.10")

    def test_older_trigger_tag_does_not_build(self) -> None:
        result = select_latest_tag(["v1.0.0", "v1.1.0"], "v1.0.0")

        self.assertEqual(result["tag"], "v1.1.0")
        self.assertFalse(result["is_latest"])

    def test_ignores_invalid_tags(self) -> None:
        result = select_latest_tag(["release", "v1.0", "v1.0.0-01"], "v1.0")

        self.assertEqual(result, {"tag": "v1.0", "version": "1.0.0", "is_latest": True})

    def test_fails_when_no_valid_tag_exists(self) -> None:
        with self.assertRaises(ValueError):
            select_latest_tag(["release", "latest"], "release")


if __name__ == "__main__":
    unittest.main()
