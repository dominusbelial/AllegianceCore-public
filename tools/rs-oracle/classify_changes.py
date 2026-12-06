#!/usr/bin/env python3
"""RS-H01 — changed-path classifier for the Rust server oracle.

Diffs the watched path set frozen in the oracle manifest and emits *draft*
ledger rows. It never decides impact: a changed file is a review trigger, not
proof of impact (RUST_SERVER_PLAN.md §7). Every emitted row carries
``impact=unclassified`` and ``status=outstanding`` so a human classifies it.

The crosswalk tables (docs/plans/rust-server/ledger/{rules,wire,config,consumers}.csv)
turn a changed file into likely contracts: parity row ids, wire ids, config
keys and external consumers, by line number. Line-precise hunks are preferred;
a file change that touches no crosswalk site still yields one review row naming
the file only.

Usage:
    classify_changes.py --from 85ec8623 --to f88420d6
    classify_changes.py --from 85ec8623 --to f88420d6 --audit-clean --append changes.csv
    classify_changes.py --from a1100f47 --to WORKTREE --audit-clean
    classify_changes.py --check [--max-cycles 2] [--cycle-days 3.5]

``--check`` exits non-zero when outstanding ledger rows are older than N review
cycles (plan §7: classify within two working days, review twice weekly). It
never edits CI; RS-H79 wires the job.

Stdlib only, no network, deterministic output (rows sorted by commit then path).
"""

from __future__ import annotations

import argparse
import csv
import re
import subprocess
import sys
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
LEDGER = ROOT / "docs/plans/rust-server/ledger"
MANIFEST = ROOT / "tools/rs-oracle/manifest/manifest.json"

ROW_COLUMNS = [
    "commit",
    "symbol_contract",
    "direction_or_parity_id",
    "native_citation_or_port_only_reason",
    "fixture",
    "impact",
    "task_owner",
    "due_cycle",
    "implemented_sha",
    "verifier",
    "status",
]

CITE_RE = re.compile(r"((?:src|tools|tests|scripts|docker|data)/[A-Za-z0-9_./-]+\.(?:cs|py|json|yml|yaml|sh|cjs|js|md|txt|alr))(?::(\d+))?")


# ---------------------------------------------------------------------------
# git helpers
# ---------------------------------------------------------------------------


def git(repo: Path, *args: str, check: bool = True) -> bytes:
    proc = subprocess.run(["git", "-C", str(repo), *args], stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, check=False)
    if check and proc.returncode != 0:
        raise RuntimeError(f"git {' '.join(args)} failed: {proc.stderr.decode(errors='replace').strip()}")
    return proc.stdout


def commits_between(repo: Path, start: str, end: str) -> list[str]:
    out = git(repo, "rev-list", "--reverse", f"{start}..{end}").decode().split()
    return [sha for sha in out if sha]


def changed_paths(repo: Path, commit: str) -> list[tuple[str, str]]:
    """[(status, path)] with renames disabled (a rename is add+delete here)."""
    out = git(repo, "diff-tree", "--root", "-r", "--no-renames", "--name-status",
              "-z", "--no-commit-id", commit)
    parts = out.split(b"\0")
    result: list[tuple[str, str]] = []
    index = 0
    while index + 1 < len(parts):
        status = parts[index].decode("ascii", "replace").strip()
        path = parts[index + 1].decode("utf-8", "replace")
        if status:
            result.append((status, path))
        index += 2
    return result


def worktree_paths(repo: Path, start: str) -> list[tuple[str, str]]:
    """Read tracked and untracked WIP without staging or creating a commit."""
    parts = git(repo, "diff", "--no-renames", "--name-status", "-z", start).split(b"\0")
    paths = [(parts[i].decode(), parts[i + 1].decode())
             for i in range(0, len(parts) - 1, 2)]
    tracked = {path for _, path in paths}
    paths.extend(("A", path.decode()) for path in
                 git(repo, "ls-files", "--others", "--exclude-standard", "-z").split(b"\0")
                 if path and path.decode() not in tracked)
    return paths


@dataclass(frozen=True)
class Hunk:
    old_start: int
    old_count: int
    new_start: int
    new_count: int


HUNK_RE = re.compile(r"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")


def hunks_for(repo: Path, commit: str, path: str, worktree_base: str | None = None) -> list[Hunk]:
    args = ("diff", "-U0", worktree_base, "--", path) if worktree_base else (
        "diff-tree", "--root", "-r", "-p", "-U0", "--no-commit-id", commit, "--", path)
    out = git(repo, *args).decode("utf-8", "replace")
    result: list[Hunk] = []
    for line in out.split("\n"):
        match = HUNK_RE.match(line)
        if not match:
            continue
        old_start = int(match.group(1))
        old_count = int(match.group(2) or "1")
        new_start = int(match.group(3))
        new_count = int(match.group(4) or "1")
        result.append(Hunk(old_start, old_count, new_start, new_count))
    return result


# ---------------------------------------------------------------------------
# crosswalk index
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class Site:
    line: int
    descriptor: str
    native: str
    owner: str
    kind: str


def parse_cites(text: str) -> list[tuple[str, int]]:
    """(path, line); line 0 is a file-level cite (the crosswalk row names the file only)."""
    return [(match.group(1), int(match.group(2) or "0")) for match in CITE_RE.finditer(text or "")]


def add_sites(index: dict[str, list[Site]], cites: str, descriptor: str, native: str,
              owner: str, kind: str) -> None:
    for path, line in parse_cites(cites):
        bucket = index.setdefault(path, [])
        if not any(s.line == line and s.descriptor == descriptor for s in bucket):
            bucket.append(Site(line, descriptor, native, owner, kind))


def load_index(ledger: Path) -> dict[str, list[Site]]:
    index: dict[str, list[Site]] = {}
    rules = ledger / "rules.csv"
    if rules.is_file():
        for row in read_rows(rules):
            add_sites(index, row.get("csharp_cite", ""), f"rule:{row['row_id']}",
                      row.get("native_cite", ""), row.get("owning_rs_h", ""), "rule")
    wire = ledger / "wire.csv"
    if wire.is_file():
        for row in read_rows(wire):
            cites = "; ".join(value for value in (row.get("codec_sources", ""),
                                                  row.get("server_sites", "")) if value)
            add_sites(index, cites, f"wire:{row['id']}", row.get("native_cite", ""),
                      row.get("owning_rs_h", ""), "wire")
    config = ledger / "config.csv"
    if config.is_file():
        for row in read_rows(config):
            descriptor = f"config:{row['owner_class']}.{row['name']}"
            add_sites(index, row.get("source", ""), descriptor, "",
                      row.get("owning_rs_h", ""), "config")
    consumers = ledger / "consumers.csv"
    if consumers.is_file():
        for row in read_rows(consumers):
            add_sites(index, row.get("sources", ""), f"consumer:{row['consumer']}", "",
                      row.get("owning_rs_h", ""), "consumer")
    for sites in index.values():
        sites.sort(key=lambda s: (s.line, s.descriptor))
    return index


def read_rows(path: Path) -> list[dict[str, str]]:
    with path.open(encoding="utf-8-sig", newline="") as source:
        return list(csv.DictReader(source))


SEQUENCE = ROOT / "docs/plans/rust-server/hermes-task-sequence.md"


def scope_owners(path: Path) -> dict[str, list[str]]:
    """basename -> RS-H rows whose 'Scope and files' cell names that file."""
    mapping: dict[str, list[str]] = {}
    if not path.is_file():
        return mapping
    for line in path.read_text(encoding="utf-8").split("\n"):
        if not line.startswith("| RS-H"):
            continue
        cells = [cell.strip() for cell in line.strip("|").split("|")]
        if len(cells) < 3:
            continue
        match = re.match(r"(RS-H\d+)", cells[0])
        if not match:
            continue
        for token in re.findall(r"[A-Za-z0-9_.*/-]+\.cs", cells[2]):
            if "*" in token:
                continue
            mapping.setdefault(token.rsplit("/", 1)[-1], []).append(match.group(1))
    return mapping


def scope_owner_for(path: str, scope: dict[str, list[str]]) -> str:
    rows: list[str] = []
    for session in scope.get(path.rsplit("/", 1)[-1], []):
        if session not in rows:
            rows.append(session)
    return ";".join(rows)


# ---------------------------------------------------------------------------
# classification
# ---------------------------------------------------------------------------


def hunk_contains(hunks: list[Hunk], line: int) -> bool:
    for hunk in hunks:
        if hunk.old_count and hunk.old_start <= line < hunk.old_start + hunk.old_count:
            return True
        if hunk.new_count and hunk.new_start <= line < hunk.new_start + hunk.new_count:
            return True
    return False


def exact_sites(hunks: list[Hunk], sites: list[Site], whole_file: bool) -> list[Site]:
    return [site for site in sites if site.line and (whole_file or hunk_contains(hunks, site.line))]


def contract_row(commit: str, path: str, site: Site, scope_owner: str = "") -> dict[str, str]:
    symbol = f"{path}:{site.line}" if site.line else path
    if site.native.strip():
        citation = site.native.strip()
    else:
        citation = f"port-only: {site.kind} change with no native citation in the crosswalk"
    return {
        "commit": commit,
        "symbol_contract": symbol,
        "direction_or_parity_id": site.descriptor,
        "native_citation_or_port_only_reason": citation,
        "fixture": "to be named at classification",
        "impact": "unclassified",
        "task_owner": (site.owner if site.owner and site.owner != "unassigned"
                       else (scope_owner or "unassigned")),
        "due_cycle": "next review (<=2 working days)",
        "implemented_sha": "",
        "verifier": "",
        "status": "outstanding",
    }


def file_level_row(commit: str, path: str, sites: list[Site], scope_owner: str = "") -> dict[str, str]:
    """The changed lines touch no line-addressed crosswalk site but the file has
    file-level cites (path without :line). One review row naming the first few."""
    descriptor = sorted({site.descriptor for site in sites})
    shown = descriptor[:8]
    suffix = "" if len(descriptor) <= 8 else f" (+{len(descriptor) - 8} more in this file)"
    native = sorted({site.native for site in sites if site.native.strip()})
    owners: list[str] = []
    for site in sites:
        if site.owner and site.owner != "unassigned" and site.owner not in owners:
            owners.append(site.owner)
    return {
        "commit": commit,
        "symbol_contract": f"{path} (file-level)",
        "direction_or_parity_id": ";".join(shown) + suffix,
        "native_citation_or_port_only_reason": ("; ".join(native[:3]) if native
                                                else "port-only: file-level crosswalk cites, no native citation"),
        "fixture": "to be named at classification",
        "impact": "unclassified",
        "task_owner": ";".join(owners) if owners else (scope_owner or "unassigned"),
        "due_cycle": "next review (<=2 working days)",
        "implemented_sha": "",
        "verifier": "",
        "status": "outstanding",
    }


def path_row(commit: str, path: str, scope_owner: str = "") -> dict[str, str]:
    return {
        "commit": commit,
        "symbol_contract": path,
        "direction_or_parity_id": "none (no crosswalk site in this file)",
        "native_citation_or_port_only_reason": "port-only: no crosswalk row for this path",
        "fixture": "to be named at classification",
        "impact": "unclassified",
        "task_owner": scope_owner or "unassigned",
        "due_cycle": "next review (<=2 working days)",
        "implemented_sha": "",
        "verifier": "",
        "status": "outstanding",
    }


def clean_row(commit: str, outside: list[str], watched: set[str], audited: int) -> dict[str, str]:
    return {
        "commit": commit,
        "symbol_contract": f"no watched path changed ({len(outside)} file(s) outside the watched set)",
        "direction_or_parity_id": "none",
        "native_citation_or_port_only_reason": "n/a (the diff intersects no contract path)",
        "fixture": "n/a",
        "impact": "none",
        "task_owner": "RS-H01 catch-up",
        "due_cycle": "next review (<=2 working days)",
        "implemented_sha": "",
        "verifier": "",
        "status": "outstanding",
    }


def classify(repo: Path, manifest_path: Path, ledger: Path, start: str, end: str,
             audit_clean: bool = False) -> list[dict[str, str]]:
    manifest = json_load(manifest_path)
    watched = {entry["path"] for entry in manifest["watched"]["files"]}
    index = load_index(ledger)
    scope = scope_owners(SEQUENCE)
    rows: list[dict[str, str]] = []
    worktree = end == "WORKTREE"
    commits = ["PENDING"] if worktree else commits_between(repo, start, end)
    for commit in commits:
        changed = worktree_paths(repo, start) if worktree else changed_paths(repo, commit)
        touched = [(status, path) for status, path in changed if path in watched]
        outside = [path for _, path in changed if path not in watched]
        if audit_clean and not touched:
            rows.append(clean_row(commit, outside, watched, len(changed)))
            continue
        for status, path in sorted(touched, key=lambda item: item[1]):
            sites = index.get(path, [])
            whole_file = status.startswith(("A", "D"))
            hunks = [] if whole_file else hunks_for(repo, commit, path, start if worktree else None)
            owner_default = scope_owner_for(path, scope)
            precise = exact_sites(hunks, sites, whole_file) if sites else []
            if precise:
                seen: set[str] = set()
                for site in sorted(precise, key=lambda s: (s.line, s.descriptor)):
                    if site.descriptor in seen:
                        continue
                    seen.add(site.descriptor)
                    rows.append(contract_row(commit, path, site, owner_default))
                continue
            file_level = [site for site in sites if site.line == 0]
            if file_level:
                rows.append(file_level_row(commit, path, file_level, owner_default))
            else:
                rows.append(path_row(commit, path, owner_default))
    rows.sort(key=lambda row: (row["commit"], row["symbol_contract"], row["direction_or_parity_id"]))
    return rows


def json_load(path: Path) -> dict:
    import json
    return json.loads(path.read_text(encoding="utf-8"))


# ---------------------------------------------------------------------------
# output
# ---------------------------------------------------------------------------


def write_rows(path: Path, rows: list[dict[str, str]], append: bool) -> None:
    exists = path.is_file() and path.stat().st_size > 0
    if append and exists:
        with path.open(encoding="utf-8-sig", newline="") as source:
            reader = csv.reader(source)
            header = next(reader, [])
            existing = {tuple(row) for row in reader}
        if header != ROW_COLUMNS:
            raise SystemExit(f"{path}: header does not match the §7 ledger row format")
        mode = "a"
        seen = existing
    else:
        mode = "w"
        seen = set()
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open(mode, encoding="utf-8", newline="") as target:
        writer = csv.writer(target, lineterminator="\n")
        if mode == "w":
            writer.writerow(ROW_COLUMNS)
        for row in rows:
            key = tuple(row.get(column, "") for column in ROW_COLUMNS)
            if key in seen:
                continue
            seen.add(key)
            writer.writerow(key)


def print_rows(rows: list[dict[str, str]]) -> None:
    writer = csv.writer(sys.stdout, lineterminator="\n")
    writer.writerow(ROW_COLUMNS)
    for row in rows:
        writer.writerow([row.get(column, "") for column in ROW_COLUMNS])


# ---------------------------------------------------------------------------
# --check
# ---------------------------------------------------------------------------


def parse_time(text: str) -> datetime:
    value = text.strip().replace("Z", "+00:00")
    parsed = datetime.fromisoformat(value)
    if parsed.tzinfo is None:
        parsed = parsed.replace(tzinfo=timezone.utc)
    return parsed


def check(repo: Path, path: Path, max_cycles: float, cycle_days: float, now: datetime) -> int:
    if not path.is_file():
        print(f"ledger not found: {path}", file=sys.stderr)
        return 2
    rows = read_rows(path)
    threshold = max_cycles * cycle_days
    offenders: list[tuple[str, str, float]] = []
    for row in rows:
        if (row.get("status") or "").strip() != "outstanding":
            continue
        commit = (row.get("commit") or "").strip()
        stamp = git(repo, "show", "-s", "--format=%cI", commit, check=False).decode().strip()
        if not stamp:
            stamp = (row.get("commit") or "").strip()
            print(f"warning: cannot date commit {commit!r}; skipping", file=sys.stderr)
            continue
        age = (now - parse_time(stamp)).total_seconds() / 86400.0
        if age > threshold:
            offenders.append((commit, row.get("symbol_contract", ""), age))
    print(f"outstanding={sum(1 for r in rows if (r.get('status') or '').strip() == 'outstanding')} "
          f"older-than={len(offenders)} threshold_days={threshold:g}")
    for commit, symbol, age in offenders:
        print(f"  {commit} {age:.1f}d {symbol}")
    return 1 if offenders else 0


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--repo", type=Path, default=ROOT)
    parser.add_argument("--manifest", type=Path, default=MANIFEST)
    parser.add_argument("--ledger", type=Path, default=LEDGER)
    parser.add_argument("--from", dest="start", help="last acknowledged oracle SHA")
    parser.add_argument("--to", dest="end", help="target SHA, or WORKTREE for unstaged/staged/untracked WIP (commit=PENDING)")
    parser.add_argument("--audit-clean", action="store_true",
                        help="emit one impact=none row per commit that touches no watched path")
    parser.add_argument("--out", type=Path, default=None, help="write rows (default: stdout)")
    parser.add_argument("--append", action="store_true", help="append to --out if it exists")
    parser.add_argument("--check", action="store_true",
                        help="exit non-zero when outstanding rows exceed the age threshold")
    parser.add_argument("--max-cycles", type=float, default=2.0)
    parser.add_argument("--cycle-days", type=float, default=3.5)
    parser.add_argument("--now", default=None, help="ISO timestamp for --check (tests)")
    parser.add_argument("--changes", type=Path, default=None,
                        help="ledger file for --check (default <ledger>/changes.csv)")
    args = parser.parse_args(argv)

    if args.check:
        now = parse_time(args.now) if args.now else datetime.now(timezone.utc)
        target = args.changes or (args.ledger / "changes.csv")
        return check(args.repo.resolve(), target, args.max_cycles, args.cycle_days, now)

    if not args.start:
        parser.error("--from is required (or use --check)")
    manifest = json_load(args.manifest)
    start = args.start
    if len(start) < 7:
        parser.error("--from must be a commit SHA")
    end = str(args.end or manifest.get("oracle_sha") or "HEAD")
    rows = classify(args.repo.resolve(), args.manifest, args.ledger, start, end, args.audit_clean)
    if args.out:
        write_rows(args.out, rows, args.append)
        print(f"rows={len(rows)} -> {args.out}", file=sys.stderr)
    else:
        print_rows(rows)
    return 0


if __name__ == "__main__":
    sys.exit(main())
