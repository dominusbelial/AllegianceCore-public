#!/usr/bin/env python3
"""RS-H64 strict lobby side-effects differential.

Both arms (the unchanged C# production components via the reflection driver
and the Rust `service::results` plane via the owned client) run the SAME
scripted scenario against one scripted fake lobby that records every answered
request. The ordered request records (bytes), the JSONL output and the retry
outcomes must be identical.

`--write` refreshes the OWNED goldens under `goldens/` (committed files);
strict mode reads them there, never from scratch. No shared module, Cargo
manifest/lock, ledger or glossary is pinned. Negative controls (item 4) must
be caught and named by the strict run.
"""
import argparse
import json
import os
from pathlib import Path
import signal
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
SCRATCH = ROOT / ".scratch" / "rs-h64"
CRATE = ROOT / "src" / "Allegiance.Server.Rust"
CS_DLL = HERE / "bin" / "Release" / "net10.0" / "rs-results-oracle.dll"
RS_EXAMPLE = CRATE / "target" / "release" / "examples" / "results_oracle"
GOLDENS = HERE / "goldens"
SCENARIOS = json.loads((HERE / "scenarios.json").read_text())["scenarios"]

# The files this lane owns — pinned (hashed) so strict mode detects drift of
# the proof itself. No shared file (Cargo.toml, service.rs, ledgers, glossary)
# is pinned, per the lane rule.
import hashlib

OWNED = [
    "src/Allegiance.Server.Rust/src/service/http_client.rs",
    "src/Allegiance.Server.Rust/src/service/results.rs",
    "src/Allegiance.Server.Rust/src/service/results/effects.rs",
    "src/Allegiance.Server.Rust/src/service/results/playlog.rs",
    "src/Allegiance.Server.Rust/src/service/results/report.rs",
    "tools/rs-results-oracle/main.rs",
    "tools/rs-results-oracle/Program.cs",
    "tools/rs-results-oracle/fake_lobby.py",
    "tools/rs-results-oracle/scenarios.json",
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
    e.setdefault("CARGO_HOME", "/tmp/rs-h64-cargo")
    return e


def build():
    subprocess.run(
        [
            "dotnet", "build", str(HERE / "rs-results-oracle.csproj"), "-c", "Release",
            "-p:NuGetAudit=false", "--disable-build-servers", "-nodeReuse:false",
            "-p:UseSharedCompilation=false",
        ],
        cwd=ROOT, env=env(), check=True, capture_output=True,
    )
    subprocess.run(
        [
            "cargo", "build", "--manifest-path", str(CRATE / "Cargo.toml"),
            "--locked", "--release", "--example", "results_oracle",
        ],
        cwd=ROOT, env=env(), check=True, capture_output=True,
    )


def run_arm(scenario, arm, mutant=None):
    """Run one arm against one scripted fake lobby; return its observations."""
    work = SCRATCH / f"{arm}-{scenario}"
    work.mkdir(parents=True, exist_ok=True)
    script = work / "script.json"
    script.write_text(json.dumps({"rules": SCENARIOS[scenario]}))
    requests = work / "requests.jsonl"
    requests.write_text("")
    out = work / "out"
    import shutil

    shutil.rmtree(out, ignore_errors=True)
    out.mkdir(parents=True, exist_ok=True)
    server = subprocess.Popen(
        [sys.executable, str(HERE / "fake_lobby.py"), "--script", str(script),
         "--out", str(requests)],
        stdout=subprocess.PIPE, text=True, env=env(),
    )
    try:
        port = json.loads(server.stdout.readline())["port"]
        lobby = f"http://127.0.0.1:{port}/"
        if arm == "csharp":
            command = ["dotnet", str(CS_DLL), "--scenario", scenario,
                       "--lobby", lobby, "--out", str(out)]
        else:
            command = [str(RS_EXAMPLE), "--scenario", scenario,
                       "--lobby", lobby, "--out", str(out)]
            if mutant:
                command += ["--mutant", mutant]
        result = subprocess.run(command, capture_output=True, text=True,
                                env=env(), timeout=120)
        if result.returncode:
            raise RuntimeError(f"{arm}/{scenario} exit {result.returncode}:\n"
                               f"{result.stderr[-2000:]}")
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
    driver = json.loads((out / "driver.json").read_text())
    plays = {}
    for path in sorted(out.glob("plays-*.jsonl")):
        plays[path.name] = path.read_bytes().hex()
    return {"requests": requests_out, "driver": driver, "plays": plays}


def diff_requests(expected, actual):
    """Name the first difference as (step, field); None when equal."""
    if len(expected) != len(actual):
        step = min(len(expected), len(actual))
        extra = "extra " if len(actual) > len(expected) else "missing "
        record = (actual if len(actual) > len(expected) else expected)[step]
        return step, (f"{extra}{record['method']} {record['path']} "
                      f"(request count {len(actual)} != {len(expected)})")
    for step, (want, got) in enumerate(zip(expected, actual)):
        for field in ("method", "path", "content_type", "body"):
            if want[field] != got[field]:
                return step, f"request {step + 1} {want['method']} {want['path']} field '{field}'"
    return None


def diff_driver(expected, actual):
    if expected == actual:
        return None
    for key in ("snapshots", "claimed", "reports", "callsigns", "disposed"):
        if expected.get(key) != actual.get(key):
            return f"driver field '{key}'"
    return "driver mismatch"


def diff_plays(expected, actual):
    if sorted(expected) != sorted(actual):
        return "play-log file set"
    for name in expected:
        if expected[name] != actual[name]:
            left = bytes.fromhex(expected[name]).decode().splitlines()
            right = bytes.fromhex(actual[name]).decode().splitlines()
            for line, (want, got) in enumerate(zip(left, right)):
                if want != got:
                    return f"plays {name} line {line + 1}"
            return f"plays {name} line count"
    return None


def compare(name, expected, actual):
    problems = []
    for label, difference in (
        ("requests", diff_requests(expected["requests"], actual["requests"])),
        ("driver", diff_driver(expected["driver"], actual["driver"])),
        ("plays", diff_plays(expected["plays"], actual["plays"])),
    ):
        if difference:
            problems.append(f"{name}: {label}: {difference}")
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
    for scenario in SCENARIOS:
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
        print(f"scenario {scenario}: "
              f"{len(csharp['requests'])} requests, "
              f"{len(csharp['plays'])} plays file(s)")

    # Item 4 — negative controls: each mutant MUST be caught and named.
    controls = [
        ("no-backoff", "duplicate_claim",
         "a retry that skips the five-second claim backoff"),
        ("leak-private", "completed_match",
         "a results body that leaks a private pilot field"),
    ]
    for mutant, scenario, description in controls:
        mutant_run = run_arm(scenario, "rust", mutant=mutant)
        golden = results[scenario]["csharp"]
        problems = compare(f"mutant {mutant}", golden, mutant_run)
        if not problems:
            failures.append(f"control '{mutant}' ({description}) was NOT caught "
                            f"in scenario {scenario}")
            continue
        detail = problems[0]
        if mutant == "leak-private":
            # Name the leaked field.
            for want, got in zip(golden["requests"], mutant_run["requests"]):
                if want["body"] != got["body"]:
                    want_keys = set(json.loads(bytes.fromhex(want["body"])))
                    got_keys = set(json.loads(bytes.fromhex(got["body"])))
                    leaked = sorted(got_keys - want_keys)
                    if leaked:
                        detail += f" — leaked field(s): {', '.join(leaked)}"
        print(f"control {mutant}: caught — {detail}")

    if failures:
        print("FAIL")
        for failure in failures:
            print(" -", failure)
        return 1
    print(f"PASS — {len(SCENARIOS)} scenarios, request bytes + JSONL + retry "
          "outcomes equal across arms; both negative controls caught and named.")
    return 0


if __name__ == "__main__":
    sys.exit(main())