"""RS-H01 classifier tests — a scratch fixture branch, precise contract naming.

The fixture is a throw-away git repository under ``.scratch/rs-h01/fixture``
(never pushed, ignored by .git/info/exclude) that carries the real
ServerConfig.cs and MissileLockUpdate.cs plus the RS2 inventory inputs. One
fixture commit changes exactly one config property line and one wire codec
line; the classifier must emit exactly two outstanding rows naming
``config:ServerConfig.Port`` and ``wire:204``.
"""

from __future__ import annotations

import csv
import json
import shutil
import subprocess
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
MANIFEST_SCRIPT = ROOT / "tools/rs-oracle/build_manifest.py"
CLASSIFIER = ROOT / "tools/rs-oracle/classify_changes.py"
LEDGER = ROOT / "docs/plans/rust-server/ledger"
SCRATCH = ROOT / ".scratch/rs-h01"
FIXTURE = SCRATCH / "fixture"
CONFIG_LINE = 1303  # src/Allegiance.Server/ServerConfig.cs:1303 -> config:ServerConfig.Port
WIRE_LINE = 57      # src/Allegiance.Core/Wire/MissileLockUpdate.cs:57 -> wire:204

FIXTURE_FILES = [
    "src/Allegiance.Server/ServerConfig.cs",
    "src/Allegiance.Core/Wire/MissileLockUpdate.cs",
    "docs/plans/rust-server/rs2/surface-inventory.json",
    "docs/plans/rust-server/rs2/wire-inventory.csv",
    "docs/plans/rust-server/rs2/wire-matrix-gaps.csv",
    "docs/parity/fedmsg-wiring.csv",
]


def git(repo: Path, *args: str, check: bool = True) -> str:
    proc = subprocess.run(["git", "-C", str(repo), *args], capture_output=True, text=True)
    if check and proc.returncode != 0:
        raise AssertionError(f"git {' '.join(args)}: {proc.stderr}")
    return proc.stdout.strip()


def run(*args: str) -> tuple[int, str, str]:
    proc = subprocess.run([sys.executable, *args], cwd=str(ROOT), capture_output=True, text=True)
    return proc.returncode, proc.stdout, proc.stderr


def parse_rows(text: str) -> list[dict[str, str]]:
    return list(csv.DictReader(text.splitlines()))


def replace_line(path: Path, number: int, suffix: str) -> None:
    lines = path.read_text(encoding="utf-8").split("\n")
    lines[number - 1] = lines[number - 1].rstrip() + suffix
    path.write_text("\n".join(lines), encoding="utf-8")


class ClassifierTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        if FIXTURE.exists():
            shutil.rmtree(FIXTURE)
        FIXTURE.mkdir(parents=True)
        for relative in FIXTURE_FILES:
            target = FIXTURE / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / relative, target)
        (FIXTURE / "docs/notes.md").write_text("# outside the watched set\n", encoding="utf-8")
        git(FIXTURE, "init", "-q")
        git(FIXTURE, "config", "user.name", "rs-h01 fixture")
        git(FIXTURE, "config", "user.email", "noreply@example.invalid")
        git(FIXTURE, "add", "-A")
        git(FIXTURE, "commit", "-q", "-m", "fixture base")
        cls.base = git(FIXTURE, "rev-parse", "HEAD")
        cls.base_date = git(FIXTURE, "show", "-s", "--format=%cI", cls.base)
        cls.manifest = SCRATCH / "fixture-manifest.json"
        code, _, err = run(str(MANIFEST_SCRIPT), "--repo", str(FIXTURE), "--sha", cls.base,
                           "--inventory-ref", cls.base, "--out", str(cls.manifest))
        assert code == 0, err

        # One commit: one config property line and one wire codec line.
        replace_line(FIXTURE / "src/Allegiance.Server/ServerConfig.cs", CONFIG_LINE,
                     "  // fixture: changed default")
        replace_line(FIXTURE / "src/Allegiance.Core/Wire/MissileLockUpdate.cs", WIRE_LINE,
                     "  // fixture: codec change")
        git(FIXTURE, "commit", "-q", "-am", "fixture: one config property and one wire codec")
        cls.head = git(FIXTURE, "rev-parse", "HEAD")

    @classmethod
    def tearDownClass(cls) -> None:
        if FIXTURE.exists():
            shutil.rmtree(FIXTURE)

    def classify(self, start: str, end: str) -> list[dict[str, str]]:
        code, out, err = run(str(CLASSIFIER), "--repo", str(FIXTURE),
                             "--manifest", str(self.manifest), "--ledger", str(LEDGER),
                             "--from", start, "--to", end)
        self.assertEqual(code, 0, err)
        return parse_rows(out)

    def test_changed_config_and_codec_produce_exact_rows(self) -> None:
        rows = self.classify(self.base, self.head)
        self.assertEqual(len(rows), 2, rows)
        descriptors = sorted(row["direction_or_parity_id"] for row in rows)
        self.assertEqual(descriptors, ["config:ServerConfig.Port", "wire:204"])
        for row in rows:
            self.assertEqual(row["impact"], "unclassified")
            self.assertEqual(row["status"], "outstanding")
            self.assertEqual(row["commit"], self.head)
            self.assertTrue(row["symbol_contract"].startswith(("src/Allegiance.Server/ServerConfig.cs:",
                                                              "src/Allegiance.Core/Wire/MissileLockUpdate.cs:")))
        owners = {row["direction_or_parity_id"]: row["task_owner"] for row in rows}
        self.assertEqual(owners["config:ServerConfig.Port"], "RS-H17")
        self.assertEqual(owners["wire:204"], "RS-H16")

    def test_change_outside_watched_set_produces_none(self) -> None:
        (FIXTURE / "docs/notes.md").write_text("# outside the watched set, second edit\n",
                                               encoding="utf-8")
        git(FIXTURE, "commit", "-q", "-am", "fixture: docs only")
        head = git(FIXTURE, "rev-parse", "HEAD")
        rows = self.classify(self.head, head)
        self.assertEqual(rows, [])

    def test_audit_clean_records_impact_none(self) -> None:
        previous = git(FIXTURE, "rev-parse", "HEAD")
        (FIXTURE / "docs/notes.md").write_text("# third edit\n", encoding="utf-8")
        git(FIXTURE, "commit", "-q", "-am", "fixture: docs only again")
        head = git(FIXTURE, "rev-parse", "HEAD")
        code, out, err = run(str(CLASSIFIER), "--repo", str(FIXTURE),
                             "--manifest", str(self.manifest), "--ledger", str(LEDGER),
                             "--from", previous, "--to", head, "--audit-clean")
        self.assertEqual(code, 0, err)
        rows = parse_rows(out)
        self.assertEqual(len(rows), 1)
        self.assertEqual(rows[0]["impact"], "none")
        self.assertEqual(rows[0]["direction_or_parity_id"], "none")

    def test_check_flags_rows_older_than_two_cycles(self) -> None:
        ledger = SCRATCH / "check-changes.csv"
        header = ["commit", "symbol_contract", "direction_or_parity_id",
                  "native_citation_or_port_only_reason", "fixture", "impact", "task_owner",
                  "due_cycle", "implemented_sha", "verifier", "status"]
        with ledger.open("w", encoding="utf-8", newline="") as target:
            writer = csv.writer(target, lineterminator="\n")
            writer.writerow(header)
            writer.writerow([self.base, "stale", "wire:204", "", "", "unclassified",
                             "RS-H16", "last", "", "", "outstanding"])
            writer.writerow([self.base, "closed", "wire:204", "", "", "codec",
                             "RS-H16", "last", "abc", "Claude", "classified"])
        from datetime import datetime, timedelta
        base = datetime.fromisoformat(self.base_date)
        young = (base + timedelta(days=1)).isoformat()
        old = (base + timedelta(days=30)).isoformat()
        code, out, _ = run(str(CLASSIFIER), "--check", "--repo", str(FIXTURE),
                           "--changes", str(ledger), "--now", young)
        self.assertEqual(code, 0, out)
        code, out, _ = run(str(CLASSIFIER), "--check", "--repo", str(FIXTURE),
                           "--changes", str(ledger), "--now", old)
        self.assertEqual(code, 1, out)
        self.assertIn("stale", out)

    def test_sensitivity_broken_expectation_fails(self) -> None:
        """The assertions above are sensitive: a deliberately wrong expectation fails."""
        rows = self.classify(self.base, self.head)
        descriptors = sorted(row["direction_or_parity_id"] for row in rows)
        with self.assertRaises(AssertionError):
            self.assertEqual(descriptors, ["config:ServerConfig.Nope", "wire:999"])
        with self.assertRaises(AssertionError):
            self.assertEqual(len(rows), 3)


if __name__ == "__main__":
    unittest.main()
