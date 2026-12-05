#!/usr/bin/env python3
"""RS-H01 — build the rule/wire/config crosswalk for the Rust server port.

Reads the frozen RS2 inventories (docs/plans/rust-server/rs2/) and every
docs/parity/*.csv matrix, then writes four ledger tables:

  rules.csv      one row per parity row id (docs/parity/*.csv, expiring the
                 wire matrix which wire.csv covers), with the oracle C# cite,
                 the native cite or port-only reason, and the owning RS-H row
  wire.csv       the 157-id wire union with direction, codec status and owner
  config.csv     every config property, CLI override label and environment name
                 with its disposition and owning/behaviour RS-H row
  changes.csv    not written here (owned by classify_changes.py and the ledger)

Owning RS-H rows come from the task sequence: wire ids by the block-B ID ranges,
everything else by the session whose "Scope and files" cell names the cited C#
file. "unassigned" is explicit and listed in the RS-H01 report.

Stdlib only, deterministic output (sorted, LF endings, no clock values).
"""

from __future__ import annotations

import csv
import importlib.util
import io
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
LEDGER = ROOT / "docs/plans/rust-server/ledger"
RS2 = ROOT / "docs/plans/rust-server/rs2"
PARITY = ROOT / "docs/parity"
SEQUENCE = ROOT / "docs/plans/rust-server/hermes-task-sequence.md"

WIRE_OWNER_RANGES = [
    (26, 26, "RS-H11"),
    (1, 35, "RS-H10"),
    (36, 69, "RS-H12"),
    (70, 112, "RS-H13"),
    (113, 166, "RS-H14"),
    (167, 200, "RS-H15"),
]

CITE_RE = re.compile(r"(src|tools|tests|scripts|docker|data)/[A-Za-z0-9_./-]+\.(?:cs|py|json|yml|yaml|sh|cjs|js)(?::(\d+))?")


def read_csv(path: Path) -> list[dict[str, str]]:
    with path.open(encoding="utf-8-sig", newline="") as source:
        return list(csv.DictReader(source))


def write_csv(path: Path, header: list[str], rows: list[dict[str, str]]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="") as target:
        writer = csv.writer(target, lineterminator="\n")
        writer.writerow(header)
        for row in rows:
            writer.writerow([row.get(key, "") for key in header])


def session_file_map() -> dict[str, list[str]]:
    """basename -> ordered list of RS-H rows whose scope names that file."""
    mapping: dict[str, list[str]] = {}
    for line in SEQUENCE.read_text(encoding="utf-8").split("\n"):
        if not line.startswith("| RS-H"):
            continue
        cells = [cell.strip() for cell in line.strip("|").split("|")]
        if len(cells) < 3:
            continue
        match = re.match(r"(RS-H\d+)", cells[0])
        if not match:
            continue
        session = match.group(1)
        scope = cells[2]
        for token in re.findall(r"[A-Za-z0-9_.*/-]+\.cs", scope):
            if "*" in token:
                continue
            base = token.rsplit("/", 1)[-1]
            bucket = mapping.setdefault(base, [])
            if session not in bucket:
                bucket.append(session)
    return mapping


def owners_for(cite: str, sessions: dict[str, list[str]]) -> str:
    if not cite:
        return "unassigned"
    path = cite.split(":", 1)[0]
    base = path.rsplit("/", 1)[-1]
    rows = sessions.get(base)
    return ";".join(rows) if rows else "unassigned"


def first_cites(text: str, limit: int = 3) -> list[str]:
    seen: list[str] = []
    for match in CITE_RE.finditer(text or ""):
        cite = match.group(0)
        if cite not in seen:
            seen.append(cite)
        if len(seen) == limit:
            break
    return seen


# ---------------------------------------------------------------------------
# rules.csv
# ---------------------------------------------------------------------------


def build_rules(sessions: dict[str, list[str]]) -> list[dict[str, str]]:
    rows: list[dict[str, str]] = []
    for path in sorted(PARITY.glob("*.csv")):
        if path.name == "fedmsg-wiring.csv":
            continue  # the wire union is wire.csv
        data = read_csv(path)
        if not data:
            continue
        header = set(data[0].keys())
        for line_no, row in enumerate(data, start=2):
            row_id = (row.get("row_id") or "").strip()
            if not row_id:
                if header & {"row_id"}:
                    continue
                row_id = f"{path.stem}:{line_no}"
            native_item = (row.get("native_item") or row.get("native_case")
                           or row.get("rule") or row.get("input")
                           or row.get("message") or row.get("slot") or "")
            native_cite = (row.get("native_cite") or row.get("native_reader_under_src")
                           or row.get("native_handler") or "")
            port_text = " ".join(row.get(key, "") for key in (
                "port_cite_or_reason", "port_site_binding", "port_paths",
                "port_cite", "evidence", "server site", "sender_guard"))
            cites = first_cites(port_text)
            csharp_cite = "; ".join(cites)
            status = (row.get("port_status") or row.get("status")
                      or row.get("verdict") or row.get("classification") or "")
            port_only = "" if native_cite.strip() else (row.get("port_cite_or_reason")
                                                       or row.get("reason")
                                                       or "no native citation in the row")
            owner = "unassigned"
            for cite in cites:
                candidate = owners_for(cite, sessions)
                if candidate != "unassigned":
                    owner = candidate
                    break
            owner_note = ""
            if owner == "unassigned":
                joined = csharp_cite
                if "tools/allegiance-mcp/" in joined:
                    owner_note = "external MCP consumer (retained C# bot client)"
                elif joined.startswith("tools/") or "; tools/" in joined:
                    owner_note = "external proof tool (retained)"
                elif "Allegiance.ClientCore" in joined:
                    owner_note = "client rail (retained C# client)"
                elif joined.startswith("tests/") or "; tests/" in joined:
                    owner_note = "test fixture only"
                elif not joined:
                    owner_note = "no C# cite at the oracle (native-only or excluded row)"
                else:
                    owner_note = "server file not named in the task sequence"
            rows.append({
                "row_id": row_id,
                "source": f"{path.relative_to(ROOT).as_posix()}:{line_no}",
                "area": (row.get("area") or row.get("matrix") or path.stem),
                "native_item": native_item,
                "native_cite": native_cite,
                "csharp_cite": csharp_cite,
                "oracle_status": status,
                "port_only_reason": port_only,
                "owning_rs_h": owner,
                "owner_note": owner_note,
                "notes": (row.get("reachability") or row.get("native_class") or "").strip(),
            })
    rows.sort(key=lambda r: (r["source"].rsplit(":", 1)[0], int(r["source"].rsplit(":", 1)[1])))
    return rows


# ---------------------------------------------------------------------------
# wire.csv
# ---------------------------------------------------------------------------


def wire_status(row: dict[str, str]) -> str:
    direction = (row.get("server_directions_at_baseline") or "").strip()
    if direction == "C":
        return "input"
    if direction == "S":
        return "output"
    if direction == "CS":
        return "both"
    if (row.get("matrix_status") or "").strip() == "na":
        return "inactive"
    return "codec-only"


def wire_owner(wire_id: int, origin: str) -> str:
    if origin == "port-only":
        return "RS-H16"
    for low, high, session in WIRE_OWNER_RANGES:
        if low <= wire_id <= high:
            return session
    return "RS-H16"


def build_wire() -> list[dict[str, str]]:
    rows = read_csv(RS2 / "wire-inventory.csv")
    wiring = {row["id"]: row.get("native handler", "")
              for row in read_csv(PARITY / "fedmsg-wiring.csv") if row.get("id")}
    out: list[dict[str, str]] = []
    for row in rows:
        wire_id = int(row["id"])
        status = wire_status(row)
        server_sites = ";".join(
            value for value in (row.get("server_receive_branch", ""),
                                row.get("server_egress_examples", "")) if value.strip())
        note = row.get("note", "").strip()
        if status in ("codec-only", "inactive"):
            note = ("codec retained, no production producer/consumer at the baseline; "
                    "negative test required. " + note).strip()
        native = wiring.get(row["id"], "").strip()
        if not native:
            native = ("port-only: " + note) if note else "port-only: port extension (RS-H16)"
        out.append({
            "id": str(wire_id),
            "message": row["message"],
            "declared_direction": row["declared_direction"],
            "directions_at_baseline": row["server_directions_at_baseline"],
            "status": status,
            "origin": row["origin"],
            "codecs": row["codecs"],
            "codec_sources": row["codec_sources"],
            "server_sites": server_sites,
            "native_cite": native,
            "owning_rs_h": wire_owner(wire_id, row["origin"]),
            "note": note,
        })
    out.sort(key=lambda r: int(r["id"]))
    return out


# ---------------------------------------------------------------------------
# config.csv
# ---------------------------------------------------------------------------

BEHAVIOUR_OWNER_PREFIXES = [
    ("broadcast.parallelBuild", "RS-H76"),
    ("broadcast.encodeOnce", "RS-H62"),
    ("broadcast.immutableSnapshot", "RS-H60"),
    ("broadcast.gunfireBatch", "RS-H63"),
    ("broadcast.shipStatusChangeGate", "RS-H63"),
    ("broadcast.tiers", "RS-H62"),
    ("broadcast.pendingStreamIndex", "RS-H60"),
    ("transport.mode", "RS-H27"),
    ("transport.poolWorkers", "RS-H27"),
    ("transport.protocol", "RS-H30"),
    ("transport.udpPort", "RS-H28"),
    ("sim.nativeGotoPlan", "RS-H45"),
    ("sim.shipUpdateModel", "RS-H62"),
    ("sim.nativeBroadcastOrder", "RS-H63"),
    ("receive.decouple", "RS-H26"),
    ("showcase.", "RS-H58"),
    ("bots.civStrategy", "RS-H59"),
    ("updates.", "RS-H67"),
    ("playLog.", "RS-H64"),
]


def behaviour_owner(name: str, owner: str, kind: str) -> str:
    lowered = name.lower()
    for prefix, session in BEHAVIOUR_OWNER_PREFIXES:
        if lowered.startswith(prefix.lower()):
            return session
    return "RS-H17"


def build_config() -> list[dict[str, str]]:
    inventory = json.loads((RS2 / "surface-inventory.json").read_text(encoding="utf-8"))
    rows: list[dict[str, str]] = []

    # Group aliases by the property each override sets. The inventory lists the
    # recognized labels separately; this table only records their existence and
    # site, H17 owns the label -> setting manifest.
    labels: dict[str, list[str]] = {}
    for case in inventory["cli_cases"]:
        key = case["key"].strip()
        labels.setdefault(key, []).append(case["source"])
    for key, sites in sorted(labels.items()):
        rows.append({
            "kind": "override-label",
            "owner_class": "ServerConfig.ApplyCli" if key != "--config" else "Program",
            "name": key,
            "declaration": key,
            "source": ";".join(sorted(sites)),
            "cli_labels": key,
            "env_names": "",
            "disposition": "supported",
            "owning_rs_h": "RS-H17",
            "behaviour_owner": "RS-H17",
            "notes": "bootstrap config selector" if key == "--config" else "CLI override label",
        })

    env_names: dict[str, list[str]] = {}
    for name, sites in inventory["environment_sites"].items():
        env_names[name] = list(sites)
    for name, sites in sorted(env_names.items()):
        rows.append({
            "kind": "environment",
            "owner_class": "environment",
            "name": name,
            "declaration": name,
            "source": ";".join(sorted(sites)),
            "cli_labels": "",
            "env_names": name,
            "disposition": "supported",
            "owning_rs_h": "RS-H17",
            "behaviour_owner": behaviour_owner(name, "environment", "environment"),
            "notes": "read at boot/startup",
        })

    for prop in sorted(inventory["config_properties"], key=lambda p: (p["source"], p["name"])):
        rows.append({
            "kind": "property",
            "owner_class": prop["owner"],
            "name": prop["name"],
            "declaration": prop["declaration"],
            "source": prop["source"],
            "cli_labels": "",
            "env_names": "",
            "disposition": "supported",
            "owning_rs_h": "RS-H17",
            "behaviour_owner": behaviour_owner(f"{prop['owner']}.{prop['name']}",
                                               prop["owner"], "property"),
            "notes": "server.json property; H17 emits the per-setting manifest",
        })
    return rows


def main(argv=None) -> int:
    LEDGER.mkdir(parents=True, exist_ok=True)
    sessions = session_file_map()
    rules = build_rules(sessions)
    wire = build_wire()
    config = build_config()

    write_csv(LEDGER / "rules.csv",
              ["row_id", "source", "area", "native_item", "native_cite", "csharp_cite",
               "oracle_status", "port_only_reason", "owning_rs_h", "owner_note", "notes"], rules)
    write_csv(LEDGER / "wire.csv",
              ["id", "message", "declared_direction", "directions_at_baseline", "status",
               "origin", "codecs", "codec_sources", "server_sites", "native_cite",
               "owning_rs_h", "note"], wire)
    write_csv(LEDGER / "config.csv",
              ["kind", "owner_class", "name", "declaration", "source", "cli_labels",
               "env_names", "disposition", "owning_rs_h", "behaviour_owner", "notes"], config)

    unassigned = [r for r in rules if r["owning_rs_h"] == "unassigned"]
    print(f"rules={len(rules)} unassigned={len(unassigned)} wire={len(wire)} config={len(config)}")
    print(f"sessions mapped to {len(sessions)} C# basenames")
    return 0


if __name__ == "__main__":
    sys.exit(main())
