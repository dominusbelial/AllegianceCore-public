#!/usr/bin/env python3
"""RS-H65 strict admin/process differential.

Both arms (the unchanged C# production server via the reflection driver and
the Rust `service::admin` plane via the proof-driver example) replay the SAME
scripted admin action script — stdin console lines, unauthorized and
authorized cheat chat commands, spectator free-camera requests, the skills
pass and the SIGTERM-triggered shutdown drain — and the scripted fake lobby
records every request. The console text (timestamps and the console uptime
normalized, both named), the ordered outgoing packets as raw hex per message,
the requests sent to the fake directory and the plane state must be identical.

`--write` refreshes the OWNED goldens under `goldens/` (committed files);
strict mode reads them there, never from scratch. No shared module, Cargo
manifest/lock, ledger or glossary is pinned. Negative controls (item 4) must
be caught and named by the strict run.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import signal
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
SCRATCH = ROOT / ".scratch" / "rs-h65"
CRATE = ROOT / "src" / "Allegiance.Server.Rust"
CS_DLL = HERE / "bin" / "Release" / "net10.0" / "rs-admin-oracle.dll"
RS_EXAMPLE = CRATE / "target" / "release" / "examples" / "admin_oracle"
GOLDENS = HERE / "goldens"
DATA = json.loads((HERE / "scenarios.json").read_text())

# The files this lane owns — pinned (hashed) so strict mode detects drift of
# the proof itself. No shared file (Cargo.toml, service.rs, ledgers, glossary)
# is pinned, per the lane rule.
OWNED = [
    "src/Allegiance.Server.Rust/src/service/admin.rs",
    "src/Allegiance.Server.Rust/src/service/admin/console.rs",
    "src/Allegiance.Server.Rust/src/service/admin/cheats.rs",
    "src/Allegiance.Server.Rust/src/service/admin/spectate.rs",
    "src/Allegiance.Server.Rust/src/service/admin/skills.rs",
    "src/Allegiance.Server.Rust/src/service/admin/drain.rs",
    "src/Allegiance.Server.Rust/examples/admin_oracle.rs",
    "src/Allegiance.Server.Rust/examples/admin_serve.rs",
    "tools/rs-admin-oracle/Program.cs",
    "tools/rs-admin-oracle/fake_lobby.py",
    "tools/rs-admin-oracle/scenarios.json",
]


def owned_hashes():
    return {
        name: hashlib.sha256((ROOT / name).read_bytes()).hexdigest()
        for name in OWNED
    }


def env():
    e = os.environ.copy()
    e["TMPDIR"] = "/tmp"
    e["PATH"] = str(Path.home() / ".cargo" / "bin") + os.pathsep + e["PATH"]
    e.setdefault("CARGO_HOME", "/tmp/rs-h65-cargo")
    return e


def build():
    subprocess.run(
        [
            "dotnet", "build", str(HERE / "rs-admin-oracle.csproj"), "-c", "Release",
            "-p:NuGetAudit=false", "--disable-build-servers", "-nodeReuse:false",
            "-p:UseSharedCompilation=false",
        ],
        cwd=ROOT, env=env(), check=True, capture_output=True,
    )
    subprocess.run(
        [
            "cargo", "build", "--manifest-path", str(CRATE / "Cargo.toml"),
            "--locked", "--release", "--example", "admin_oracle",
        ],
        cwd=ROOT, env=env(), check=True, capture_output=True,
    )


# Timestamps (the chat-ring entries) and the console uptime are per-run by
# design: C# stamps the real UTC clock / stopwatch, the Rust arm injects the
# scenario clock. Both are normalized here and named in the report.
TS = re.compile(r"\d{4}-\d{2}-\d{2}T[\d:.]+[+-]\d{2}:\d{2}")
UPTIME = re.compile(r"uptime=[\d.]+s")

# The seating steps belong to the RS-H53/54 session planes: only their
# resulting seats are compared here (their console/banner noise and join
# burst are those oracles' business). The chat step's ordinary-relay lines
# and fan-out packets belong to RS-H55: the console comparison drops the
# "[chat] " relay lines and the packets are compared through the recorded
# `chatOutcome` (relayed + the admin replies' raw hex).
SETUP_OPS = {"join", "logon", "position", "advance"}

# The console prefixes the ADMIN plane owns (`Server.Console.cs`, the cheat
# gate, the spectator gate, the skills pass and the drain receipt). A console
# step may also print the SESSION planes' lines (a `boot` runs the RS-H53/54
# departure path; a chat relay runs RS-H55) — those belong to their own
# oracles and are dropped here, by prefix, in both arms.
ADMIN_PREFIXES = (
    "[console] ", "[player] ", "[skills] ", "[timescale] ",
    "[egress-by-type-table] ", "[shutdown] ",
)


def keep_admin(line: str) -> bool:
    return line.startswith(ADMIN_PREFIXES)


def normalize(line):
    return UPTIME.sub("uptime=<t>s", TS.sub("<ts>", line))


def run_arm(scenario, arm, mutant=None):
    """Run one arm on one scenario; return its observations."""
    work = SCRATCH / f"{arm}-{scenario}"
    shutil.rmtree(work, ignore_errors=True)
    work.mkdir(parents=True, exist_ok=True)
    script = work / "scenario.json"
    script.write_text(json.dumps({"config": DATA["scenarios"][scenario]["config"],
                                  "world": DATA["scenarios"][scenario]["world"],
                                  "lobby": DATA["scenarios"][scenario]["lobby"],
                                  "steps": DATA["scenarios"][scenario]["steps"]}))
    requests = work / "requests.jsonl"
    requests.write_text("")
    out = work / "out"
    out.mkdir(parents=True, exist_ok=True)
    server = subprocess.Popen(
        [sys.executable, str(HERE / "fake_lobby.py"), "--out", str(requests)],
        stdout=subprocess.PIPE, text=True, env=env(),
    )
    try:
        port = json.loads(server.stdout.readline())["port"]
        lobby = f"http://127.0.0.1:{port}/"
        arm_env = env()
        if arm == "csharp":
            command = ["dotnet", str(CS_DLL), "diff", str(script), lobby]
            arm_env.setdefault("ALLEGIANCE_ARTWORK_PATH", "/srv/corpus/Artwork")
        else:
            command = [str(RS_EXAMPLE), "--scenario", str(script),
                       "--lobby", lobby, "--out", str(out)]
            if mutant:
                command += ["--mutant", mutant]
        result = subprocess.run(command, capture_output=True, text=True,
                                env=arm_env, timeout=180)
        if result.returncode:
            raise RuntimeError(f"{arm}/{scenario} exit {result.returncode}:\n"
                               f"{result.stderr[-3000:]}")
        if arm == "csharp":
            (out / "driver.json").write_text(result.stdout)
    finally:
        server.send_signal(signal.SIGTERM)
        try:
            server.wait(timeout=5)
        except subprocess.TimeoutExpired:
            server.kill()
    records = [json.loads(line) for line in requests.read_text().splitlines() if line]
    requests_out = [
        {
            "method": record["method"],
            "path": record["path"],
            "content_type": record["content_type"],
            "body": record["body"],
        }
        for record in records
    ]
    rows = json.loads((out / "driver.json").read_text())
    rows = [
        {
            "op": row["op"],
            "step": row["step"],
            "console": ([] if row["op"] in SETUP_OPS else
                        [normalize(line) for line in row["console"]
                         if keep_admin(line)
                         and not (row["op"] == "chat"
                                  and line.startswith("[chat] "))]),
            "packets": ([] if row["op"] in SETUP_OPS | {"chat", "view"} else
                        # A `boot` console step also runs the RS-H53/54
                        # departure path (its own QUIT_MISSION notice and
                        # SHIP_DELETE): only the admin plane's single
                        # QUIT_MISSION is compared.
                        ([p for p in row["packets"]
                          if all(m["fmid"] == 124 for m in p["messages"])][:1]
                         if row["op"] == "console"
                         and any("[console] boot " in l for l in row["console"])
                         else row["packets"])),
            "state": {key: row["state"].get(key) for key in
                      ("seats", "spectate", "authenticated", "timescale",
                       "chatOutcome")},
        }
        for row in rows
    ]
    return {"requests": requests_out, "rows": rows}


def diff_rows(expected, actual):
    """Name the first difference as (step, field); None when equal."""
    if len(expected) != len(actual):
        return min(len(expected), len(actual)), (
            f"row count {len(actual)} != {len(expected)}")
    for want, got in zip(expected, actual):
        step = want["step"]
        if want["op"] != got["op"]:
            return step, f"op '{got['op']}' != '{want['op']}'"
        if want["console"] != got["console"]:
            for index, (w, g) in enumerate(zip(want["console"], got["console"])):
                if w != g:
                    return step, f"console line {index + 1} ('{g}' != '{w}')"
            return step, f"console line count {len(got['console'])} != {len(want['console'])}"
        if want["packets"] != got["packets"]:
            for index, (w, g) in enumerate(zip(want["packets"], got["packets"])):
                if w != g:
                    if w.get("recipient") != g.get("recipient"):
                        return step, (f"packet {index + 1} recipient "
                                      f"{g.get('recipient')} != {w.get('recipient')}")
                    for m_index, (wm, gm) in enumerate(
                            zip(w.get("messages", []), g.get("messages", []))):
                        if wm != gm:
                            return step, (f"packet {index + 1} message {m_index + 1} "
                                          f"hex '{gm.get('hex')}' != '{wm.get('hex')}'")
                    return step, f"packet {index + 1} message count"
            return step, f"packet count {len(got['packets'])} != {len(want['packets'])}"
        for key in ("seats", "spectate", "authenticated", "timescale",
                    "chatOutcome"):
            if want["state"][key] != got["state"][key]:
                return step, f"state field '{key}'"
    return None


def diff_requests(expected, actual):
    if len(expected) != len(actual):
        step = min(len(expected), len(actual))
        extra = "extra " if len(actual) > len(expected) else "missing "
        record = (actual if len(actual) > len(expected) else expected)[step]
        return step, (f"{extra}{record['method']} {record['path']} "
                      f"(request count {len(actual)} != {len(expected)})")
    for step, (want, got) in enumerate(zip(expected, actual)):
        # The register body is the RS-H32/H64 directory payload contract
        # (byte-compared by those oracles); here the method + path + the
        # DELETE's identity are what this lane owns.
        fields = ("method", "path", "content_type")
        if want["path"] != "/api/servers/register":
            fields += ("body",)
        for field in fields:
            if want[field] != got[field]:
                return step, f"request {step + 1} {want['method']} {want['path']} field '{field}'"
    return None


def compare(name, expected, actual):
    problems = []
    for label, difference in (
        ("requests", diff_requests(expected["requests"], actual["requests"])),
        ("rows", diff_rows(expected["rows"], actual["rows"])),
    ):
        if difference:
            problems.append(f"{name}: {label}: step {difference[0]}: {difference[1]}")
    return problems


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--write", action="store_true",
                        help="refresh the owned goldens from the C# arm")
    args = parser.parse_args()
    SCRATCH.mkdir(parents=True, exist_ok=True)
    GOLDENS.mkdir(exist_ok=True)
    build()

    failures = []
    results = {}
    for scenario in DATA["scenarios"]:
        csharp = run_arm(scenario, "csharp")
        rust = run_arm(scenario, "rust")
        results[scenario] = {"csharp": csharp, "rust": rust}
        failures += compare(f"{scenario} rust-vs-csharp", csharp, rust)
        golden_path = GOLDENS / f"{scenario}.json"
        if args.write:
            payload = dict(csharp)
            payload["owned"] = owned_hashes()
            golden_path.write_text(json.dumps(payload, indent=1) + "\n")
        elif golden_path.exists():
            golden = json.loads(golden_path.read_text())
            expected_owned = golden.pop("owned", None)
            if expected_owned != owned_hashes():
                failures.append(f"{scenario}: owned-source hashes drifted from the golden")
            failures += compare(f"{scenario} csharp-vs-golden", golden, csharp)
            failures += compare(f"{scenario} rust-vs-golden", golden, rust)
        else:
            failures.append(f"{scenario}: golden missing (run --write)")
        print(f"scenario {scenario}: {len(csharp['requests'])} requests, "
              f"{len(csharp['rows'])} rows")

    # Item 4 — negative controls: each mutant MUST be caught and named.
    for mutant in DATA["mutants"]:
        scenario = mutant["scenario"]
        mutant_run = run_arm(scenario, "rust", mutant=mutant["name"])
        golden = results[scenario]["csharp"]
        problems = compare(f"mutant {mutant['name']}", golden, mutant_run)
        if not problems:
            failures.append(f"control '{mutant['name']}' ({mutant['description']}) "
                            f"was NOT caught in scenario {scenario}")
            continue
        print(f"control {mutant['name']}: caught — {problems[0]}")

    if failures:
        print("FAIL")
        for failure in failures:
            print(" -", failure)
        return 1
    print(f"PASS — {len(DATA['scenarios'])} scenarios, console text + packet hex "
          "+ lobby requests + state equal across arms; both negative controls "
          "caught and named.")
    return 0


if __name__ == "__main__":
    sys.exit(main())