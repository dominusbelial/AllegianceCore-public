"""RS-H01 manifest tests — deterministic re-scan and frozen digest checks.

Run from the repo root (or via tools/rs-oracle/tests/run.sh):
    python3 -m unittest discover -s tools/rs-oracle/tests -v

Each test drives the real CLI in a fresh subprocess. Scratch data lives under
.scratch/ (never committed; .git/info/exclude ignores it).
"""

from __future__ import annotations

import hashlib
import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
SCRIPT = ROOT / "tools/rs-oracle/build_manifest.py"
MANIFEST = ROOT / "tools/rs-oracle/manifest/manifest.json"
ORACLE = "85ec8623"
SCRATCH = ROOT / ".scratch/rs-h01"


def run(*args: str, cwd: Path = ROOT) -> subprocess.CompletedProcess:
    return subprocess.run([sys.executable, *args], cwd=str(cwd), capture_output=True, text=True)


def sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


class ManifestTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        SCRATCH.mkdir(parents=True, exist_ok=True)
        # .scratch/ is already ignored by .gitignore; assert it so scratch data
        # can never leak into the working-tree diff.
        probe = SCRATCH / "ignore-probe"
        probe.write_text("probe\n", encoding="utf-8")
        result = subprocess.run(["git", "-C", str(ROOT), "check-ignore", "-q", str(probe)])
        probe.unlink()
        assert result.returncode == 0, ".scratch/ must stay git-ignored"

    def test_rescan_is_byte_identical(self) -> None:
        """Two fresh generator runs over the same tree are byte-identical."""
        first = SCRATCH / "manifest-run1.json"
        second = SCRATCH / "manifest-run2.json"
        for out in (first, second):
            result = run(str(SCRIPT), "--sha", ORACLE, "--out", str(out))
            self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(first.read_bytes(), second.read_bytes())
        self.assertEqual(sha256(first), sha256(MANIFEST),
                         "committed manifest is stale; regenerate with build_manifest.py")
        with tempfile.TemporaryDirectory() as tmp:
            third = Path(tmp) / "manifest-run3.json"
            result = run(str(SCRIPT), "--sha", ORACLE, "--out", str(third))
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(third.read_bytes(), first.read_bytes())

    def test_manifest_shape_and_frozen_digests(self) -> None:
        manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
        self.assertEqual(manifest["schema"], "rs-oracle-manifest/1")
        self.assertTrue(manifest["oracle_sha"].startswith(ORACLE))
        paths = [entry["path"] for entry in manifest["watched"]["files"]]
        self.assertEqual(paths, sorted(paths), "watched files must be sorted")
        self.assertEqual(len(paths), len(set(paths)), "watched files must be unique")
        for area in ("server", "core", "update", "lobby", "client_protocol_readers",
                     "mcp", "parsers", "deployment", "config_examples", "data_assets", "parity"):
            self.assertGreater(manifest["watched"]["areas"][area]["files"], 0, area)
        # Every file is present at the pinned commit with the recorded blob id.
        result = subprocess.run(
            ["git", "-C", str(ROOT), "ls-tree", "-r", "--full-tree", manifest["oracle_sha"],
             "--", "src/Allegiance.Server", "src/Allegiance.Core"],
            capture_output=True, text=True, check=True)
        blobs = {}
        for line in result.stdout.split("\n"):
            parts = line.split("\t")
            if len(parts) == 2:
                blobs[parts[1]] = parts[0].split(" ")[2]
        for entry in manifest["watched"]["files"]:
            if entry["path"].startswith(("src/Allegiance.Server/", "src/Allegiance.Core/")):
                self.assertEqual(blobs.get(entry["path"]), entry["git_blob"], entry["path"])

    def test_area_digest_matches_git_tree(self) -> None:
        manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
        result = subprocess.run(
            ["git", "-C", str(ROOT), "ls-tree", "-r", "--full-tree", manifest["oracle_sha"]],
            capture_output=True, text=True, check=True)
        blobs = {}
        for line in result.stdout.split("\n"):
            parts = line.split("\t")
            if len(parts) == 2:
                blobs[parts[1]] = parts[0].split(" ")[2]
        records = []
        for entry in manifest["watched"]["files"]:
            if entry["area"] == "server":
                records.append(f"{entry['path']}\t{blobs[entry['path']]}")
        digest = hashlib.sha256("\n".join(records).encode("utf-8")).hexdigest()
        self.assertEqual(digest, manifest["watched"]["areas"]["server"]["tree_digest"])
        self.assertEqual(manifest["watched"]["areas"]["server"]["files"], len(records))

    def test_inventory_counts_recomputed(self) -> None:
        manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
        counts = {entry["name"]: entry for entry in manifest["counts"]}
        for name in ("server_cs_files", "server_physical_lines", "core_cs_files",
                     "core_physical_lines", "wire_ids_union", "wire_codec_ids",
                     "codec_constant_declarations", "config_properties",
                     "cli_override_labels", "cli_override_sites", "log_text_sites",
                     "deployment_file_hashes", "compose_interpolation_names"):
            self.assertEqual(counts[name]["status"], "match", name)
        self.assertEqual(counts["wire_ids_union"]["recomputed"], 157)
        self.assertEqual(counts["config_properties"]["recomputed"], 266)
        # Mismatches are reported, never silently fixed.
        mismatches = [entry for entry in manifest["counts"] if entry["status"] != "match"]
        for entry in mismatches:
            self.assertTrue(entry["delta"].strip(), f"{entry['name']} mismatch needs a delta note")
        self.assertEqual({entry["name"] for entry in mismatches},
                         {"environment_names", "log_tag_literals",
                          "server_project_reference_sites"})


if __name__ == "__main__":
    unittest.main()
