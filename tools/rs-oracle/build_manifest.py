#!/usr/bin/env python3
"""RS-H01 — deterministic oracle-manifest builder for the Rust server port.

Pins one oracle SHA of AllegianceCore and records, for every watched source
area (plan RUST_SERVER_PLAN.md §1, §7):

  * the git blob id and SHA-256 of every tracked file in the area,
  * a stable digest per area and for the whole watched set,
  * SHA-256 of every shipped config/compose/data asset the server reads at boot,
  * the RS2 inventory counts recomputed from the tree (mismatches are reported,
    never "fixed"),
  * private artwork referenced by locator + expected SHA-256 only (no bytes).

Output is deterministic: sorted paths, no wall-clock values, LF endings, and
all hashes derived from the git objects of the pinned commit. Two runs over
the same tree produce byte-identical JSON (see tools/rs-oracle/tests).

Usage:
    build_manifest.py --sha 85ec8623 [--repo .] [--out tools/rs-oracle/manifest/manifest.json]
    build_manifest.py --sha 85ec8623 --scan-private   # refresh private-inputs.json from the corpus

Stdlib only, no network.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SCHEMA = "rs-oracle-manifest/1"
PRIVATE_SCHEMA = "rs-oracle-private-inputs/1"

# ---------------------------------------------------------------------------
# Watched path set (plan §1 replacement contract, §7 drift watch).
# Order matters: a path belongs to the first area whose spec matches it.
# ---------------------------------------------------------------------------
CLIENT_PROTOCOL_READERS = [
    "src/Allegiance.ClientCore/Flight/OwnShipSimulator.cs",
    "src/Allegiance.ClientCore/Flight/ShipDeadReckoner.cs",
    "src/Allegiance.ClientCore/Replay/WireRecording.cs",
    "src/Allegiance.ClientCore/Session/ConnectionSession.cs",
    "src/Allegiance.ClientCore/State/ClientMissionCoreCache.cs",
    "src/Allegiance.ClientCore/State/ClientWorld.cs",
    "src/Allegiance.ClientCore/State/ClientWorld.Lobby.cs",
]

WATCHED_AREAS = [
    ("config_examples", [
        "src/Allegiance.Server/server.example.json",
        "src/Allegiance.Server/server.example.linux.json",
        "src/Allegiance.Server/server.example.windows.json",
        "src/Allegiance.Server/server.lobby-example.json",
    ]),
    ("server", ["src/Allegiance.Server"]),
    ("core", ["src/Allegiance.Core"]),
    ("update", ["src/Allegiance.Update"]),
    ("lobby", ["src/Allegiance.Lobby"]),
    ("client_protocol_readers", CLIENT_PROTOCOL_READERS),
    ("mcp", ["tools/allegiance-mcp"]),
    ("parsers", [
        "tools/p819-side-bias-proof/matchups.py",
        "tools/p819-side-bias-proof/test_matchups.py",
        "tools/p819-side-bias-proof/summarize.py",
        "tools/ws-load-report.py",
        "scripts/p605-ab.sh",
        "scripts/p619c-ab.sh",
    ]),
    ("deployment", [
        "docker-compose.yml",
        "docker/",
        "src/Allegiance.Server/Dockerfile",
        "src/Allegiance.Lobby/Dockerfile",
    ]),
    ("data_assets", ["data/"]),
    ("parity", ["docs/parity/"]),
]

# Shipped files the server reads at boot (plan §1 "Config and assets").
ASSET_SPECS = [
    "data/",
    "docker/",
    "docker-compose.yml",
    "src/Allegiance.Server/server.example.json",
    "src/Allegiance.Server/server.example.linux.json",
    "src/Allegiance.Server/server.example.windows.json",
    "src/Allegiance.Server/server.lobby-example.json",
]

INVENTORY_PATH = "docs/plans/rust-server/rs2/surface-inventory.json"
WIRE_INVENTORY_PATH = "docs/plans/rust-server/rs2/wire-inventory.csv"
WIRE_GAPS_PATH = "docs/plans/rust-server/rs2/wire-matrix-gaps.csv"
FEDMSG_WIRING_PATH = "docs/parity/fedmsg-wiring.csv"

# Files that own the 266 writable config properties (RS2 inventory owners).
CONFIG_OWNER_FILES = [
    "src/Allegiance.Server/ServerConfig.cs",
    "src/Allegiance.Server/Transport/WebSocketConfig.cs",
    "src/Allegiance.Server/CredentialGuessGuard.cs",
    "src/Allegiance.Core/Model/MissionGoals.cs",
    "src/Allegiance.Core/Model/TreasureParameters.cs",
    "src/Allegiance.Server/MapRotationConfig.cs",
    "src/Allegiance.Server/PlayLog.cs",
    "src/Allegiance.Server/SimConfig.cs",
    "src/Allegiance.Server/GoalRotationConfig.cs",
    "src/Allegiance.Server/Server.Identity.cs",
    "src/Allegiance.Server/BotsConfig.cs",
]

LOG_SCAN_SPECS = [
    "src/Allegiance.Server/",
    "src/Allegiance.Core/Sim/",
    "src/Allegiance.Core/Model/",
    "src/Allegiance.Core/Transport/",
    "src/Allegiance.Core/Profiling/",
    "src/Allegiance.Core/ConsoleLog.cs",
]

# ---------------------------------------------------------------------------
# git access
# ---------------------------------------------------------------------------


def git_ok(repo: Path, *args: str) -> bool:
    proc = subprocess.run(["git", "-C", str(repo), *args], stdout=subprocess.DEVNULL,
                          stderr=subprocess.DEVNULL, check=False)
    return proc.returncode == 0


def git(repo: Path, *args: str, check: bool = True) -> bytes:
    proc = subprocess.run(["git", "-C", str(repo), *args], stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, check=False)
    if check and proc.returncode != 0:
        raise RuntimeError(f"git {' '.join(args)} failed: {proc.stderr.decode(errors='replace').strip()}")
    return proc.stdout


def ls_tree(repo: Path, sha: str, specs: list[str]) -> dict[str, tuple[str, str]]:
    """Return {path: (mode, blob)} for tracked entries matching the specs.

    git ls-tree does not accept glob pathspec magic, so the full tree is listed
    once and filtered here: a spec ending in '/' is a prefix, one containing '*'
    is an fnmatch pattern, anything else is an exact path.
    """
    out = git(repo, "ls-tree", "-r", "-z", "--full-tree", sha)
    entries: dict[str, tuple[str, str]] = {}
    for record in out.split(b"\0"):
        if not record:
            continue
        meta, _, path = record.partition(b"\t")
        fields = meta.split(b" ")
        if len(fields) != 3:
            continue
        mode, kind, blob = (f.decode("ascii") for f in fields)
        if kind != "blob":
            continue
        decoded = path.decode("utf-8")
        if not specs or any(matches_spec(decoded, spec) for spec in specs):
            entries[decoded] = (mode, blob)
    return entries


def matches_spec(path: str, spec: str) -> bool:
    import fnmatch
    if "*" in spec or "?" in spec:
        return fnmatch.fnmatchcase(path, spec)
    if spec.endswith("/"):
        return path.startswith(spec)
    return path == spec or path.startswith(spec + "/")


def cat_file(repo: Path, blobs: list[str]) -> dict[str, bytes]:
    """Read blobs in one `git cat-file --batch` stream."""
    unique = sorted(set(blobs))
    if not unique:
        return {}
    proc = subprocess.Popen(["git", "-C", str(repo), "cat-file", "--batch"],
                            stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                            stderr=subprocess.PIPE)
    assert proc.stdin is not None and proc.stdout is not None
    proc.stdin.write(("\n".join(unique) + "\n").encode("ascii"))
    proc.stdin.close()
    contents: dict[str, bytes] = {}
    for _ in unique:
        header = proc.stdout.readline()
        parts = header.strip().split(b" ")
        if len(parts) != 3 or parts[1] != b"blob":
            raise RuntimeError(f"unexpected cat-file header: {header!r}")
        blob = parts[0].decode("ascii")
        size = int(parts[2])
        contents[blob] = proc.stdout.read(size)
        if proc.stdout.read(1) != b"\n":
            raise RuntimeError("cat-file framing error")
    proc.stdout.close()
    if proc.wait() != 0:
        raise RuntimeError(proc.stderr.read().decode(errors="replace"))
    return contents


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def count_lines(data: bytes) -> int:
    if not data:
        return 0
    return data.count(b"\n") + (0 if data.endswith(b"\n") else 1)


def digest_records(records: list[str]) -> str:
    return sha256_bytes("\n".join(records).encode("utf-8"))


def norm_text(data: bytes) -> str:
    return data.decode("utf-8", errors="replace").replace("\r\n", "\n")


# ---------------------------------------------------------------------------
# watched set + assets
# ---------------------------------------------------------------------------


def watched_files(repo: Path, sha: str) -> dict[str, list[str]]:
    """Return {area: [paths]} with first-area-wins assignment."""
    chosen: dict[str, str] = {}
    for area, specs in WATCHED_AREAS:
        for path in ls_tree(repo, sha, specs):
            chosen.setdefault(path, area)
    by_area: dict[str, list[str]] = {area: [] for area, _ in WATCHED_AREAS}
    for path, area in chosen.items():
        by_area[area].append(path)
    for paths in by_area.values():
        paths.sort()
    return by_area


def asset_files(repo: Path, sha: str) -> list[str]:
    return sorted(ls_tree(repo, sha, ASSET_SPECS))


# ---------------------------------------------------------------------------
# inventory-derived and recomputed counts
# ---------------------------------------------------------------------------


def csv_rows(data: bytes) -> list[dict[str, str]]:
    import csv
    import io
    text = norm_text(data)
    reader = csv.DictReader(io.StringIO(text))
    return list(reader)


def recompute_counts(repo: Path, sha: str, contents: dict[str, bytes],
                     by_area: dict[str, list[str]], inventory: dict,
                     input_data: dict[str, bytes] | None = None) -> list[dict]:
    input_data = input_data or {}

    def data_of(path: str) -> bytes:
        if path in input_data:
            return input_data[path]
        return contents[blob_for(repo, sha, path)]

    def has(path: str) -> bool:
        """Fixture repositories carry only a subset of the watched tree."""
        return git_ok(repo, "cat-file", "-e", f"{sha}:{path}")

    counts: list[dict] = []

    def entry(name, inventory_value, recomputed, method, delta=""):
        status = "match" if inventory_value == recomputed else "mismatch"
        counts.append({
            "name": name,
            "inventory": inventory_value,
            "recomputed": recomputed,
            "status": status,
            "method": method,
            "delta": delta,
        })

    server_cs = [p for p in by_area["server"] if p.endswith(".cs")]
    core_cs = [p for p in by_area["core"] if p.endswith(".cs")]
    server_lines = sum(count_lines(contents[blob_for(repo, sha, p)]) for p in server_cs)
    core_lines = sum(count_lines(contents[blob_for(repo, sha, p)]) for p in core_cs)
    src_counts = inventory["source_counts"]
    entry("server_cs_files", src_counts["src/Allegiance.Server/"]["files"], len(server_cs),
          "tracked .cs files under src/Allegiance.Server")
    entry("server_physical_lines", src_counts["src/Allegiance.Server/"]["physical_lines"],
          server_lines, "newline count of every tracked .cs file under src/Allegiance.Server")
    entry("core_cs_files", src_counts["src/Allegiance.Core/"]["files"], len(core_cs),
          "tracked .cs files under src/Allegiance.Core")
    entry("core_physical_lines", src_counts["src/Allegiance.Core/"]["physical_lines"],
          core_lines, "newline count of every tracked .cs file under src/Allegiance.Core")

    native_ids = {r["id"] for r in csv_rows(data_of(FEDMSG_WIRING_PATH))
                  if r.get("id", "").strip()}
    gap_ids = {r["id"] for r in csv_rows(data_of(WIRE_GAPS_PATH))
               if r.get("id", "").strip()}
    entry("wire_ids_union", 157, len(native_ids | gap_ids),
          "union of docs/parity/fedmsg-wiring.csv ids and rs2/wire-matrix-gaps.csv ids")

    wire_rows = csv_rows(data_of(WIRE_INVENTORY_PATH))
    codec_ids = sum(1 for r in wire_rows if r.get("codecs", "").strip())
    entry("wire_codec_ids", 149, codec_ids, "wire-inventory rows with a non-empty codecs cell")

    decl = 0
    for path in by_area["core"]:
        if path.startswith("src/Allegiance.Core/Wire/") and path.endswith(".cs"):
            decl += len(re.findall(r"public const ushort Fmid\s*=",
                                   norm_text(contents[blob_for(repo, sha, path)])))
    entry("codec_constant_declarations", 156, decl,
          "public const ushort Fmid declarations under src/Allegiance.Core/Wire")

    prop_re = re.compile(
        r"^\s*public\s+(?!static\b|const\b|class\b|sealed\b|record\b|enum\b|interface\b)"
        r"[\w<>?\[\],\s.]+\s+(\w+)\s*(?=\{|$)")
    props = 0
    for path in CONFIG_OWNER_FILES:
        if not has(path):
            continue
        lines = norm_text(data_of(path)).split("\n")
        for i, line in enumerate(lines):
            if not prop_re.match(line):
                continue
            window = "\n".join(lines[i:i + 8])
            if re.search(r"\bset\b", window):
                props += 1
    entry("config_properties", len(inventory["config_properties"]), props,
          "public properties with a set accessor (including custom setters) in the 11 "
          "RS2 config-owner files")

    cli_sites = len(inventory["cli_cases"])
    labels = set()
    serverconfig = norm_text(data_of("src/Allegiance.Server/ServerConfig.cs")) if has("src/Allegiance.Server/ServerConfig.cs") else ""
    start = serverconfig.find("public static int ApplyCli")
    end = serverconfig.find("return recognized;", start)
    if start >= 0 and end > start:
        labels |= set(re.findall(r'case "([a-z0-9-]+)"', serverconfig[start:end]))
    program = norm_text(data_of("src/Allegiance.Server/Program.cs")) if has("src/Allegiance.Server/Program.cs") else ""
    labels |= set(re.findall(r'"(--[a-z0-9-]+)"', program))
    entry("cli_override_labels", 35, len(labels),
          "distinct ApplyCli case labels plus Program.cs --config")
    entry("cli_override_sites", cli_sites, len(labels) + 1,
          "distinct labels + the bootstrap --config selector (two --config sites in Program.cs)")

    env = set()
    for area in ("server", "core", "lobby"):
        for path in by_area[area]:
            if not path.endswith(".cs"):
                continue
            text = norm_text(contents[blob_for(repo, sha, path)])
            env |= set(re.findall(r'GetEnvironmentVariable\(\s*"([A-Z0-9_]+)"', text))
            env |= set(re.findall(r"const string \w*EnvVar\s*=\s*\"(ALLEGIANCE_[A-Z0-9_]+)\"", text))
            env |= set(re.findall(r'environment\(\s*"(ALLEGIANCE_[A-Z0-9_]+)"', text))
    env_inv = len(inventory["environment_sites"])
    extra = sorted(env - set(inventory["environment_sites"]))
    entry("environment_names", env_inv, len(env),
          "distinct ALLEGIANCE_* literals read via GetEnvironmentVariable, *EnvVar constants "
          "or the PoolSizing environment() helper in Server/Core/Lobby",
          "; ".join(f"{n} is read by the tree but outside the inventory scan scope" for n in extra))

    call_re = re.compile(r"\bConsole(?:\.(?:Out|Error))?\.Write(?:Line)?\s*\(|\bConsoleLog\.Write\s*\(")
    site_count = 0
    tags = set()
    for spec in LOG_SCAN_SPECS:
        for path in ls_tree(repo, sha, [spec]):
            if not path.endswith(".cs"):
                continue
            lines = norm_text(contents[blob_for(repo, sha, path)]).split("\n")
            for i, line in enumerate(lines):
                match = call_re.search(line)
                if not match:
                    continue
                comment = line.find("//")
                if comment != -1 and comment < match.start():
                    continue
                site_count += 1
                for window_line in lines[i:i + 30]:
                    tags |= set(re.findall(r'"\[([A-Za-z0-9][A-Za-z0-9_.:-]*)\]', window_line))
    entry("log_text_sites", inventory["log_text_index"]["sites"], site_count,
          "Console[.Out/.Error].Write/WriteLine and ConsoleLog.Write call starts (comment lines "
          "excluded) in Server, Core Sim/Model/Transport/Profiling and ConsoleLog")
    entry("log_tag_literals", len(inventory["log_tag_sites"]), len(tags),
          "distinct bracketed literals in the 30-line window after each log call start",
          "inventory counts every tag literal in the indexed sites, including prefix assembly "
          "and helper sites outside the call window; reported, not adjusted")

    csproj_paths = [p for p in ls_tree(repo, sha, ["*.csproj"])]
    ref_files = 0
    for path in csproj_paths:
        text = norm_text(contents[blob_for(repo, sha, path)])
        if "Allegiance.Server.csproj" in text and "<ProjectReference" in text:
            ref_files += 1
    entry("server_project_reference_sites", len(inventory["server_project_consumers"]), ref_files,
          "csproj files with a ProjectReference to Allegiance.Server.csproj",
          "delta: src/Allegiance.Bot/Allegiance.Bot.csproj and tools/allegiance-mcp/allegiance-mcp.csproj "
          "reference the server project but are outside the inventory scan scope")

    compose_paths = [p for p in ls_tree(repo, sha, ["docker-compose*.yml", "docker/"])
                     if p.endswith((".yml", ".yaml"))]
    compose_names = set()
    for path in compose_paths:
        text = norm_text(contents[blob_for(repo, sha, path)])
        compose_names |= set(re.findall(r"\$\{([A-Za-z0-9_]+)", text))
    entry("compose_interpolation_names", len(inventory["compose_interpolation_sites"]),
          len(compose_names), "distinct ${NAME} interpolations in tracked compose YAML")

    inventory_hashes = inventory["deployment_file_sha256"]
    matched = 0
    for path, expected in inventory_hashes.items():
        if not has(path):
            continue
        recomputed = sha256_bytes(data_of(path))
        if recomputed == expected:
            matched += 1
    entry("deployment_file_hashes", len(inventory_hashes), matched,
          "SHA-256 of the 16 inventory deployment/config files recomputed from the tree")

    return counts


_BLOB_CACHE: dict[tuple[str, str, str], str] = {}


def blob_for(repo: Path, ref: str, path: str) -> str:
    key = (str(repo), ref, path)
    if key not in _BLOB_CACHE:
        out = git(repo, "rev-parse", f"{ref}:{path}")
        _BLOB_CACHE[key] = out.decode("ascii").strip()
    return _BLOB_CACHE[key]


# ---------------------------------------------------------------------------
# private corpus (locator + hash only)
# ---------------------------------------------------------------------------


def scan_private(root: Path) -> dict:
    if not root.is_dir():
        raise SystemExit(f"private corpus not found at locator root: {root}")
    files = []
    maps_catalog = root / "maps.txt"
    maps = []
    if maps_catalog.is_file():
        text = maps_catalog.read_text(encoding="utf-8", errors="replace")
        names = []
        for line in text.split("\n"):
            parts = [p.strip() for p in line.split(",")]
            if len(parts) >= 3 and parts[2]:
                names.append(parts[2])
        for name in names:
            candidate = root / (name if name.endswith(".igc") else name + ".igc")
            maps.append({"name": name, "exists": candidate.is_file(),
                         "sha256": sha256_bytes(candidate.read_bytes()) if candidate.is_file() else ""})
    fixed = ["PCore001.igc", "maps.txt", "ranks.txt"]
    for name in fixed:
        path = root / name
        if path.is_file():
            data = path.read_bytes()
            files.append({"locator": f"ALLEGIANCE_ARTWORK_PATH/{name}",
                          "sha256": sha256_bytes(data), "bytes": len(data)})
    cvh = sorted(p for p in root.glob("*.cvh") if p.is_file())
    cvh_records = [f"{p.name}\t{sha256_bytes(p.read_bytes())}" for p in cvh]
    return {
        "schema": PRIVATE_SCHEMA,
        "corpus_locator": {
            "env": "ALLEGIANCE_ARTWORK_PATH",
            "note": "Private artwork corpus. Referenced by locator and expected hash only; "
                    "no artwork bytes are copied into the repository.",
        },
        "files": sorted(files, key=lambda f: f["locator"]),
        "maps": {
            "catalog": "ALLEGIANCE_ARTWORK_PATH/maps.txt",
            "entries": len(maps),
            "missing": [m["name"] for m in maps if not m["exists"]],
            "files": sorted(maps, key=lambda m: m["name"]),
        },
        "cvh_corpus": {
            "locator": "ALLEGIANCE_ARTWORK_PATH/*.cvh",
            "count": len(cvh),
            "sha256": digest_records(cvh_records),
        },
    }


def read_local_env(repo: Path) -> dict[str, str]:
    env: dict[str, str] = {}
    for name in ("local.env",):
        path = repo / name
        if not path.is_file():
            continue
        for line in path.read_text(encoding="utf-8", errors="replace").split("\n"):
            line = line.strip()
            if not line or line.startswith("#") or "=" not in line:
                continue
            key, _, value = line.partition("=")
            env[key.strip()] = value.strip()
    return env


# ---------------------------------------------------------------------------
# main build
# ---------------------------------------------------------------------------


def build(repo: Path, sha: str, private: dict | None, inventory_ref: str = "HEAD") -> dict:
    commit_line = git(repo, "log", "-1", "--format=%H%n%cI%n%ci", sha).decode().split("\n")
    commit_sha, committer_iso, committer_iso_short = commit_line[0], commit_line[1], commit_line[2]

    by_area = watched_files(repo, sha)
    all_paths = sorted(p for paths in by_area.values() for p in paths)
    assets = asset_files(repo, sha)
    # The RS2 inventories were authored on the plan commit (one docs-only commit
    # after the oracle), so they are read at --inventory-ref, not at --sha.
    inputs = sorted(ls_tree(repo, inventory_ref, [INVENTORY_PATH, WIRE_INVENTORY_PATH,
                                                  WIRE_GAPS_PATH, FEDMSG_WIRING_PATH]).keys())
    input_blobs = {p: blob_for(repo, inventory_ref, p) for p in inputs}

    # Collect blob ids for everything we hash.
    wanted = {p: blob_for(repo, sha, p) for p in all_paths}
    wanted.update({p: blob_for(repo, sha, p) for p in assets if p not in wanted})
    wanted.update({p: blob_for(repo, sha, p) for p in ls_tree(repo, sha, ["*.csproj"])})
    wanted.update({p: blob_for(repo, sha, p) for p in ls_tree(repo, sha, ["docker-compose*.yml", "docker/"])})
    wanted.update(input_blobs)
    contents = cat_file(repo, list(wanted.values()))
    input_data = {p: contents[input_blobs[p]] for p in inputs}

    inventory = json.loads(norm_text(input_data[INVENTORY_PATH]))

    files = []
    for path in all_paths:
        blob = wanted[path]
        data = contents[blob]
        files.append({
            "path": path,
            "area": next(a for a, paths in by_area.items() if path in paths),
            "git_blob": blob,
            "sha256": sha256_bytes(data),
            "bytes": len(data),
            "lines": count_lines(data),
        })

    areas = {}
    for area, paths in by_area.items():
        records = [f"{p}\t{wanted[p]}" for p in paths]
        areas[area] = {
            "paths": [s.replace("/", "") if s.endswith("/") else s for s in dict(WATCHED_AREAS)[area]],
            "files": len(paths),
            "bytes": sum(len(contents[wanted[p]]) for p in paths),
            "tree_digest": digest_records(records),
        }
    watched_digest = digest_records([f"{f['path']}\t{f['git_blob']}" for f in files])

    shipped = []
    inventory_hashes = inventory["deployment_file_sha256"]
    for path in assets:
        data = contents[wanted[path]]
        record = {
            "path": path,
            "sha256": sha256_bytes(data),
            "bytes": len(data),
        }
        if path in inventory_hashes:
            record["inventory_sha256"] = inventory_hashes[path]
            record["inventory_match"] = record["sha256"] == inventory_hashes[path]
        shipped.append(record)

    counts = recompute_counts(repo, sha, contents, by_area, inventory, input_data)

    manifest = {
        "schema": SCHEMA,
        "oracle_sha": commit_sha,
        "oracle_commit_date": committer_iso,
        "oracle_commit_date_short": committer_iso_short,
        "repo": "AllegianceCore",
        "base_plan_commit": "f88420d6",
        "watched": {
            "areas": areas,
            "files": files,
            "digest": watched_digest,
        },
        "shipped_assets": shipped,
        "counts": counts,
        "inputs": [
            {"path": p, "sha256": sha256_bytes(input_data[p]), "bytes": len(input_data[p]),
             "ref": inventory_ref}
            for p in inputs
        ],
        "private_inputs": private or {"schema": PRIVATE_SCHEMA, "corpus_locator": {
            "env": "ALLEGIANCE_ARTWORK_PATH",
            "note": "Not scanned on this run; run build_manifest.py --scan-private to refresh.",
        }, "files": [], "maps": {"entries": 0, "files": [], "missing": []},
            "cvh_corpus": {"count": 0, "sha256": ""}},
        "schema_doc": "tools/rs-oracle/manifest/README.md",
        "classifier": "tools/rs-oracle/classify_changes.py",
    }
    if private is not None:
        manifest["private_inputs_sha256"] = sha256_bytes(PRIVATE_FILE.read_bytes())
    return manifest


PRIVATE_FILE = ROOT / "tools/rs-oracle/manifest/private-inputs.json"


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", type=Path, default=ROOT)
    parser.add_argument("--sha", required=True, help="oracle commit to pin")
    parser.add_argument("--out", type=Path,
                        default=ROOT / "tools/rs-oracle/manifest/manifest.json")
    parser.add_argument("--scan-private", action="store_true",
                        help="rescan the artwork corpus and rewrite private-inputs.json")
    parser.add_argument("--inventory-ref", default="HEAD",
                        help="ref holding the RS2 inventories (default HEAD; they postdate the oracle)")
    parser.add_argument("--private-root", type=Path, default=None,
                        help="artwork corpus root (default: ALLEGIANCE_ARTWORK_PATH or local.env)")
    args = parser.parse_args(argv)

    private = None
    if args.scan_private:
        root = args.private_root
        if root is None:
            env = os.environ.get("ALLEGIANCE_ARTWORK_PATH")
            if not env:
                env = read_local_env(args.repo).get("ALLEGIANCE_ARTWORK_PATH")
            if not env:
                raise SystemExit("no artwork root: pass --private-root or set ALLEGIANCE_ARTWORK_PATH")
            root = Path(env)
        private = scan_private(root)
        PRIVATE_FILE.parent.mkdir(parents=True, exist_ok=True)
        payload = json.dumps(private, indent=2, sort_keys=True, ensure_ascii=True) + "\n"
        PRIVATE_FILE.write_bytes(payload.encode("utf-8"))
    elif PRIVATE_FILE.is_file():
        private = json.loads(PRIVATE_FILE.read_text(encoding="utf-8"))

    manifest = build(args.repo.resolve(), args.sha, private, args.inventory_ref)
    text = json.dumps(manifest, indent=2, sort_keys=True, ensure_ascii=True) + "\n"
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_bytes(text.encode("utf-8"))
    mismatches = [c["name"] for c in manifest["counts"] if c["status"] != "match"]
    print(f"manifest: {args.out} oracle={manifest['oracle_sha']} "
          f"files={len(manifest['watched']['files'])} assets={len(manifest['shipped_assets'])} "
          f"counts_mismatch={len(mismatches)}")
    for name in mismatches:
        print(f"  count mismatch: {name}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
