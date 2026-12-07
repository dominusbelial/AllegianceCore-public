#!/usr/bin/env python3
"""RS-H16 — the wire coverage join: one row per crosswalk id across all 157
`wire.csv` ids (the 21 RS-H16 port-only extensions are the `owning_rs_h =
RS-H16` rows inside the same crosswalk) in
`docs/plans/rust-server/ledger/wire-coverage.csv`.

The CSV is GENERATED here — never hand-edited — and pinned by
`tests/Allegiance.Server.Rust.Tests/wire_coverage.rs`, which fails on drift
(`--check` compares the committed file with this regeneration):

    python3 tools/rs-oracle/schema/coverage.py           # regenerate
    python3 tools/rs-oracle/schema/coverage.py --check   # verify (exit 1 on drift)

Columns (see the RS-H16 report for the plan):

* `id`, `message`, `direction`, `inactive` — `wire.csv` (+ the accounting
  sheet's `baseline_status = inactive` rows).
* `rust_declaration` — the Rust module file whose `CATALOG` declares the id
  (scanned from `src/Allegiance.Server.Rust/src/wire/*.rs`; 176 resolves to
  the RS-H09 `compact.rs` declaration its catalog row names).
* `corpus_section`, `corpus_rows` — the oracle corpus section carrying the
  id and the row count attributable to it (decode rows per section, the
  EXPORT(26) subtype rows for 26, the compact message rows for 78/176 and
  the RS-H08 proof rows for 9/35/76).
* `frames_s2c`, `frames_c2s` — distinct captured frames per direction from
  every `tests/Allegiance.Server.Rust.Tests/fixtures/wire-*-frames*.json`.
* `negative_control` — `flipped-byte+truncated` / `truncated` / `sheet-only`
  / `none`: the flipped-field controls are scanned from the per-sheet
  negative-control tests (`tests/.../wire_ids_*.rs`, `wire_extensions.rs`),
  the truncated tails from the sheets' `-truncated` rows.
* `producers` — the C# server send sites (`wire.csv` `server_sites`) plus any
  Rust encoder caller outside tests (scanned; currently none — the Rust
  server has no handlers yet).

`--remove-declaration N` is the coverage-join negative control (RS-H16 brief
item 6): it pretends the id's catalog declaration is deleted from a scratch
view and the output must then NAME id N (the test shells this flag).
"""

from __future__ import annotations

import argparse
import csv
import json
import re
import sys
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
WIRE_CSV = ROOT / "docs/plans/rust-server/ledger/wire.csv"
ACCOUNTING_CSV = ROOT / "docs/plans/rust-server/ledger/wire-accounting.csv"
CORPUS = ROOT / "tools/rs-oracle/schema/corpus/schema-corpus.json"
OUT = ROOT / "docs/plans/rust-server/ledger/wire-coverage.csv"
WIRE_DIR = ROOT / "src/Allegiance.Server.Rust/src/wire"
TESTS_DIR = ROOT / "tests/Allegiance.Server.Rust.Tests"
FIXTURES = TESTS_DIR / "fixtures"

# 176's catalog row names the RS-H09 declaration it reuses (RS-H15: "reused,
# not re-declared"), so its declaration path is compact.rs, not the sheet.
# 26 (EXPORT) is the RS-H11 envelope module, declared outside any CATALOG.
DECLARATION_OVERRIDES = {
    176: "src/Allegiance.Server.Rust/src/wire/compact.rs",
    26: "src/Allegiance.Server.Rust/src/wire/export.rs",
}

# The RS-H08 top-level proof rows carry message names, not ids.
TOP_LEVEL_IDS = {"PING": 35, "SIDE_ATTRIBUTE_CHANGE": 76, "SET_BRIEFING_TEXT": 9}

SECTIONS = ["ids1_35", "ids36_69", "ids70_112", "ids113_166", "ids167_200", "extensions"]

CATALOG_ROW = re.compile(
    r"CatalogEntry\s*\{\s*id:\s*(\d+),\s*name:\s*\"([^\"]+)\"", re.S)


def declarations() -> dict[int, str]:
    """id → the Rust module file whose CATALOG declares it."""
    found: dict[int, str] = {}
    for path in sorted(WIRE_DIR.glob("messages_*.rs")) + [WIRE_DIR / "extensions.rs"]:
        module = f"src/Allegiance.Server.Rust/src/wire/{path.name}"
        for match in CATALOG_ROW.finditer(path.read_text()):
            found.setdefault(int(match.group(1)), module)
    found.update(DECLARATION_OVERRIDES)
    return found


def corpus_counts(corpus: dict) -> tuple[dict[int, str], dict[int, int]]:
    """id → (section, row count)."""
    rows: dict[int, int] = Counter()
    sections: dict[int, str] = {}
    for section in SECTIONS:
        for row in corpus[section]["decode"]:
            if "id" in row:
                rows[int(row["id"])] += 1
                sections.setdefault(int(row["id"]), section)
    # EXPORT (26): the subtype rows all belong to id 26.
    rows[26] += len(corpus["export26"]["decode"])
    sections.setdefault(26, "export26")
    # The compact composite (78/176): the RS-H09 message rows.
    for message in corpus["compact"]["messages"]:
        fmid = int(message["fmid"])
        rows[fmid] += 1
        sections.setdefault(fmid, "compact")
    # The RS-H08 top-level proofs (9/35/76).
    for row in corpus["decode"]:
        fmid = TOP_LEVEL_IDS.get(row["message"])
        if fmid is not None:
            rows[fmid] += 1
            sections.setdefault(fmid, "schema")
    return sections, rows


def flipped_ids() -> set[int]:
    """The ids with a flipped-field negative control, scanned from the
    per-sheet negative-control tests (the `flips` tables)."""
    found: set[int] = set()
    pattern = re.compile(r"\(\s*(\d+)\s*,\s*\"[^\"]+\"\s*,\s*\d+\s*,\s*0x[0-9A-Fa-f]+\s*\)")
    for test in sorted(TESTS_DIR.glob("wire_ids_*.rs")) + [TESTS_DIR / "wire_extensions.rs"]:
        text = test.read_text()
        block = re.search(r"let flips[^=]*=\s*&\[(.*?)\];", text, re.S)
        if block:
            found.update(int(m) for m in pattern.findall(block.group(1)))
    return found


def truncated_ids(corpus: dict) -> set[int]:
    """The ids whose sheet carries a `-truncated` row."""
    found: set[int] = set()
    for section in SECTIONS:
        for row in corpus[section]["decode"]:
            if str(row.get("case", "")).endswith("-truncated") and "id" in row:
                found.add(int(row["id"]))
    return found


def frame_counts() -> dict[tuple[str, int], int]:
    """(direction, fmid) → distinct captured frames, from every recording
    fixture in the repo. The older fixtures predate the `direction` field:
    `wire-1-35-client-frames.json` is the inbound journal (client→server) and
    `wire-26-export-frames.json` the EXPORT(26) outbound capture."""
    counts: Counter = Counter()
    for path in sorted(FIXTURES.glob("wire-*-frames*.json")):
        fixture = json.loads(path.read_text())
        for frame in fixture["frames"]:
            direction = frame.get("direction")
            if direction is None:
                direction = "c2s" if "client-frames" in path.name else "s2c"
            fmid = frame.get("fmid", 26 if "export" in path.name else None)
            if fmid is None:
                continue
            counts[(direction, int(fmid))] += 1
    return counts


def rust_encoder_callers() -> set[int]:
    """Rust encoder callers outside tests: none at the baseline (the Rust
    server has no handlers yet); scanned so a future producer shows up."""
    found: set[int] = set()
    for path in sorted((ROOT / "src/Allegiance.Server.Rust/src").rglob("*.rs")):
        if "/wire/" in str(path):
            continue
        text = path.read_text()
        for match in re.finditer(r"encode_extension_frame\((\d+)\)", text):
            found.add(int(match.group(1)))
    return found


def build(remove_declaration: int | None = None) -> str:
    wire_rows = list(csv.DictReader(WIRE_CSV.open()))
    accounting = {r["id"]: r for r in csv.DictReader(ACCOUNTING_CSV.open())}
    corpus = json.loads(CORPUS.read_text())
    decls = declarations()
    if remove_declaration is not None:
        decls.pop(remove_declaration, None)
    sections, rows = corpus_counts(corpus)
    flipped = flipped_ids()
    truncated = truncated_ids(corpus)
    frames = frame_counts()
    rust_producers = rust_encoder_callers()

    out: list[str] = []
    out.append("id,message,direction,inactive,rust_declaration,corpus_section,corpus_rows,"
               "frames_s2c,frames_c2s,negative_control,producers")
    problems: list[str] = []
    for row in wire_rows:
        id_ = int(row["id"])
        inactive = accounting[str(id_)]["baseline_status"] == "inactive"
        declaration = decls.get(id_, "none")
        section = sections.get(id_, "none")
        row_count = rows.get(id_, 0)
        s2c = frames.get(("s2c", id_), 0)
        c2s = frames.get(("c2s", id_), 0)
        controls = []
        if id_ in flipped:
            controls.append("flipped-byte")
        if id_ in truncated:
            controls.append("truncated")
        control = "+".join(controls) if controls else (
            "sheet-only" if row_count else "none")
        sites = row["server_sites"]
        producers = []
        if sites:
            producers.append("C# " + sites)
        if id_ in rust_producers:
            producers.append("Rust")
        producer_text = ";".join(producers) if producers else "none"

        # Invariants (the test re-asserts them from the CSV).
        if not inactive:
            if declaration == "none":
                problems.append(f"id {id_}: active without a Rust declaration")
            if row_count == 0:
                problems.append(f"id {id_}: active without corpus rows")
        if inactive and producer_text != "none":
            problems.append(f"id {id_}: INACTIVE with a producer ({producer_text})")
        if remove_declaration is not None and id_ == remove_declaration:
            # The coverage-join control: the id must be NAMED.
            problems.append(f"id {id_}: declaration removed (control)")

        out.append(",".join([
            row["id"],
            # Quote any field containing a comma (CSV fields with commas must
            # be quoted — the brief's rule for every row we add).
            quote(row["message"]),
            row["declared_direction"],
            "true" if inactive else "false",
            declaration,
            section,
            str(row_count),
            str(s2c),
            str(c2s),
            control,
            quote(producer_text),
        ]))
    if problems:
        raise SystemExit("coverage problems:\n  " + "\n  ".join(problems))
    return "\n".join(out) + "\n"


def quote(field: str) -> str:
    if "," in field or '"' in field:
        return '"' + field.replace('"', '""') + '"'
    return field


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true",
                        help="compare the committed CSV with the regeneration (exit 1 on drift)")
    parser.add_argument("--remove-declaration", type=int, default=None,
                        help="coverage-join negative control: pretend id N's declaration "
                             "is deleted; the output must then name id N")
    args = parser.parse_args(argv)
    text = build(args.remove_declaration)
    if args.check:
        committed = OUT.read_text()
        if committed != text:
            print("wire-coverage.csv drifts from the sources; regenerate with "
                  "python3 tools/rs-oracle/schema/coverage.py", file=sys.stderr)
            return 1
        print("wire-coverage.csv clean ({} rows)".format(text.count("\n") - 1))
        return 0
    OUT.write_text(text)
    print(f"wrote {OUT.relative_to(ROOT)} ({text.count(chr(10)) - 1} rows)")
    return 0


if __name__ == "__main__":
    sys.exit(main())