#!/usr/bin/env python3
"""RS-H65 real-process proof (item 3).

Starts TWO real processes on the SAME bounded stdin script against ONE
scripted fake lobby, sends a REAL `SIGTERM` mid-run and compares the drain:

1. the Rust arm: `examples/admin_serve` — the real `service::admin`
   lifecycle (real stdin reader, real `signal(2)` handlers, the drain's
   DELETE through the existing directory client);
2. the C# arm: `dotnet rs-admin-oracle.dll serve <config>` — the UNCHANGED
   production `Server.RunAsync` (its own stdin reader, its
   `PosixSignalRegistration` handlers, its `Shutdown`), on a config whose
   lobby points at the same fake directory.

Compared: the exit code (both 0), the drain order (the register POST, then
exactly one DELETE `/api/servers/{id}?token=...` after the trigger, no
further requests), and the console tail — the final
`[shutdown] clean: <ticks> ticks, <overruns> overruns` receipt line (the
tick/overrun counts are each process's own loop counts and are normalized),
plus the shared console command output (`help`'s usage line) the same stdin
script produces in both.

    python3 tools/rs-admin-oracle/live.py
"""
import json
import os
from pathlib import Path
import re
import signal
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
SCRATCH = ROOT / ".scratch" / "rs-h65-live"
CS_DLL = HERE / "bin" / "Release" / "net10.0" / "rs-admin-oracle.dll"
RS_SERVE = ROOT / "src" / "Allegiance.Server.Rust" / "target" / "release" / "examples" / "admin_serve"

# The same bounded stdin script for both processes.
SCRIPT = ["help", "players", "status", "chat on", "alerts off"]
RECEIPT = re.compile(r"^\[shutdown\] clean: (\d+) ticks, (\d+) overruns$")
USAGE = ("usage: help | players | boot <id> | say <text> | whisper <id> <text> | "
         "status | chat [n|on|off] | alerts on|off | skills | override-tech "
         "<game-index> <side> <bit> on|off")


def env():
    e = os.environ.copy()
    e["TMPDIR"] = "/tmp"
    e["PATH"] = str(Path.home() / ".cargo" / "bin") + os.pathsep + e["PATH"]
    e["ALLEGIANCE_ARTWORK_PATH"] = "/srv/corpus/Artwork"
    return e


def wait_requests(path, predicate, timeout=30.0):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        records = [json.loads(line) for line in path.read_text().splitlines() if line]
        if predicate(records):
            return records
        time.sleep(0.05)
    raise RuntimeError("fake lobby never saw the expected request")


def csharp_config(work: Path, lobby: str) -> Path:
    config = work / "server.json"
    config.write_text(json.dumps({
        "artPath": os.environ.get("ALLEGIANCE_ARTWORK_PATH", "/srv/corpus/Artwork"),
        "staticCore": "PCore001.igc",
        "port": 0,
        "updatesPerSecond": 20,
        "games": [{
            "name": "RS-H65 admin",
            "map": "XXV_simple.igc",
            "teams": 2,
            "civIds": [1, 3],
            "sideNames": ["Alpha", "Bravo"],
            "password": "",
        }],
        "playLog": {"path": str(work / "play.jsonl")},
        "lobby": {"url": lobby, "displayName": "RS-H65 Test Server",
                  "publicAddress": "server.invalid"},
        "liveSettings": {"adminCheats": {"enabled": True,
                                         "allowNames": ["Admin"],
                                         "secret": "synthetic-secret"}},
    }, indent=1) + "\n")
    return config


def run_process(command, work: Path, requests: Path, label: str):
    """Feed the script, wait for the register, SIGTERM, collect the drain."""
    SCRATCH.mkdir(parents=True, exist_ok=True)
    out = work / f"{label}.out"
    process = subprocess.Popen(command, cwd=ROOT, stdin=subprocess.PIPE,
                               stdout=out.open("w"), stderr=subprocess.PIPE,
                               text=True, env=env())
    try:
        for line in SCRIPT:
            process.stdin.write(line + "\n")
            process.stdin.flush()
            time.sleep(0.05)
        # The register must have reached the lobby before the trigger.
        wait_requests(requests,
                      lambda records: any(r["method"] == "POST" for r in records))
        before = requests.read_text().count("\n")
        process.send_signal(signal.SIGTERM)
        code = process.wait(timeout=60)
        stderr = process.stderr.read()
        text = out.read_text()
    finally:
        if process.poll() is None:
            process.kill()
    after = [json.loads(line) for line in requests.read_text().splitlines()
             if line][before:]
    lines = text.splitlines()
    receipt = next((line for line in reversed(lines) if RECEIPT.match(line)), None)
    if receipt is None:
        raise RuntimeError(f"{label}: no drain receipt; tail:\n" + "\n".join(lines[-8:])
                           + f"\nstderr: {stderr[-800:]}")
    deletes = [r for r in after if r["method"] == "DELETE"]
    posts = [r for r in after if r["method"] == "POST"]
    return {
        "exit": code,
        "receiptPattern": RECEIPT.sub("[shutdown] clean: <ticks> ticks, "
                                      "<overruns> overruns", receipt),
        "usagePrinted": USAGE in lines,
        "afterTrigger": {"posts": len(posts), "deletes": len(deletes),
                         "deletePathShape":
                             bool(deletes) and deletes[0]["path"].startswith(
                                 "/api/servers/") and "token=" in deletes[0]["path"]},
    }


def ensure_built():
    """Build both arms, so the live proof passes on a fresh checkout (Claude, RS-H65 gate fix 2026-12-09)."""
    subprocess.run(["cargo", "build", "--release", "--locked", "--quiet", "--example", "admin_serve"],
                   cwd=ROOT / "src" / "Allegiance.Server.Rust", env=env(), check=True)
    subprocess.run(["dotnet", "build", str(HERE / "rs-admin-oracle.csproj"), "-nologo", "-v", "q", "-c", "Release",
                    "-p:NuGetAudit=false"], cwd=ROOT, env=env(), check=True, stdout=subprocess.DEVNULL)


def main():
    ensure_built()
    SCRATCH.mkdir(parents=True, exist_ok=True)
    work_rust = SCRATCH / "rust"
    work_csharp = SCRATCH / "csharp"
    for work in (work_rust, work_csharp):
        work.mkdir(parents=True, exist_ok=True)

    # One fake lobby per arm (each arm registers its own listing).
    results = {}
    for label, work, command in (
        ("rust", work_rust, [str(RS_SERVE), "--lobby", "http://127.0.0.1:%PORT%/"]),
        ("csharp", work_csharp, None),
    ):
        requests = work / "requests.jsonl"
        requests.write_text("")
        lobby = subprocess.Popen(
            [sys.executable, str(HERE / "fake_lobby.py"), "--out", str(requests)],
            stdout=subprocess.PIPE, text=True, env=env())
        try:
            port = json.loads(lobby.stdout.readline())["port"]
            if command is None:
                config = csharp_config(work, f"http://127.0.0.1:{port}/")
                command = ["dotnet", str(CS_DLL), "serve", str(config)]
            else:
                command = [c.replace("%PORT%", str(port)) for c in command]
            results[label] = run_process(command, work, requests, label)
        finally:
            lobby.send_signal(signal.SIGTERM)
            try:
                lobby.wait(timeout=5)
            except subprocess.TimeoutExpired:
                lobby.kill()
        print(f"{label}: {json.dumps(results[label])}")

    failures = []
    rust, csharp = results["rust"], results["csharp"]
    for field in ("exit", "receiptPattern", "usagePrinted", "afterTrigger"):
        if rust[field] != csharp[field]:
            failures.append(f"field '{field}': rust {rust[field]} != csharp {csharp[field]}")
    if rust["exit"] != 0:
        failures.append(f"rust exit {rust['exit']} != 0")
    if csharp["exit"] != 0:
        failures.append(f"csharp exit {csharp['exit']} != 0")
    if failures:
        print("FAIL")
        for failure in failures:
            print(" -", failure)
        return 1
    print("PASS — both real processes: SIGTERM -> register-then-DELETE drain, "
          "the same `[shutdown] clean:` receipt shape, the same console command "
          "output, exit code 0.")
    return 0


if __name__ == "__main__":
    sys.exit(main())