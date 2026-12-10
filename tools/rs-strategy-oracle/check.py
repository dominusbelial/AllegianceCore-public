#!/usr/bin/env python3
"""RS-H59 strict independent strategy/telemetry proof. Owns the .NET lock; pins
only files this task owns (never a shared Cargo/module/ledger/glossary file)."""
import argparse
import fcntl
import gzip
import hashlib
import json
import os
import re
import subprocess
import sys
from pathlib import Path

import corpus

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
SCRATCH = ROOT / ".scratch/rs-h59"
CRATE = ROOT / "src/Allegiance.Server.Rust"
CS = HERE / "bin/Release/net10.0/rs-strategy-oracle.dll"
RS = CRATE / "target/debug/examples/strategy_oracle"
GOLDENS = HERE / "goldens"


def env():
    e = os.environ.copy()
    e["TMPDIR"] = "/tmp"
    e["PATH"] = str(Path.home() / ".cargo/bin") + os.pathsep + e["PATH"]
    e.setdefault("NUGET_PACKAGES", str(SCRATCH / "nuget"))
    e.setdefault("NUGET_HTTP_CACHE_PATH", str(SCRATCH / "nuget-http"))
    e.setdefault("NUGET_FALLBACK_PACKAGES", str(Path.home() / ".nuget/packages"))
    e.setdefault("ALLEGIANCE_ARTWORK_PATH", "/srv/corpus/Artwork")
    return e


def run(*args, e=None, **kw):
    p = subprocess.run(list(map(str, args)), cwd=ROOT, env=e or env(), capture_output=True, **kw)
    if p.returncode:
        sys.stderr.write(p.stderr.decode()[-5000:] + p.stdout.decode()[-2500:])
        raise RuntimeError(f"{Path(str(args[0])).name}: exit {p.returncode}")
    return p.stdout


def clock():
    return run("date", "-u", "+%FT%TZ").decode().strip()


def sha(b):
    return hashlib.sha256(b).hexdigest()


def build():
    run("dotnet", "build", HERE / "rs-strategy-oracle.csproj", "-c", "Release",
        "-p:NuGetAudit=false", "--disable-build-servers", "-nodeReuse:false",
        "-p:UseSharedCompilation=false")
    run("cargo", "build", "--manifest-path", CRATE / "Cargo.toml", "--locked",
        "--example", "strategy_oracle")


def save(path, value):
    path.write_text(json.dumps(value, separators=(",", ":")) + "\n")


def load_payload(text):
    """The drivers print one JSON document; a shutdown line may follow."""
    for line in text.decode().splitlines():
        if line.startswith("{"):
            return json.loads(line)
    raise RuntimeError("driver emitted no JSON payload")


def difference(a, b, path=""):
    numeric = lambda x: isinstance(x, (int, float)) and not isinstance(x, bool)
    if type(a) is not type(b) and not (numeric(a) and numeric(b)):
        return path, a, b
    if isinstance(a, dict):
        if a.keys() != b.keys():
            return path + ".keys", sorted(a), sorted(b)
        for k in a:
            d = difference(a[k], b[k], path + "." + k)
            if d:
                return d
    elif isinstance(a, list):
        if len(a) != len(b):
            return path + ".length", len(a), len(b)
        for i, (x, y) in enumerate(zip(a, b)):
            d = difference(x, y, f"{path}[{i}]")
            if d:
                return d
    elif a != b:
        return path, a, b
    return None


def sources():
    paths = [p for p in HERE.iterdir() if p.is_file() and p.suffix in (".py", ".rs", ".cs", ".csproj", ".md")]
    paths += list((CRATE / "src/rules/strategy").glob("*.rs")) + [CRATE / "src/rules/strategy.rs"]
    paths += [ROOT / "tests/Allegiance.Server.Rust.Tests" / n
              for n in ("strategy.rs", "strategy_alloc.rs")]
    return {str(p.relative_to(ROOT)): sha(p.read_bytes()) for p in sorted(paths)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true")
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--negative-controls", action="store_true")
    args = parser.parse_args()
    SCRATCH.mkdir(parents=True, exist_ok=True)
    GOLDENS.mkdir(exist_ok=True)
    receipt = {"start": clock(), "runs": []}
    with open("/tmp/allegiance-test-tiers.lock", "a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if not args.no_build:
            build()
        bare = corpus.tape()
        bare_path = SCRATCH / "tape-bare.json"
        save(bare_path, bare)
        facts = load_payload(run("dotnet", CS, "facts", bare_path))
        tape = dict(bare)
        tape["facts"] = facts
        tape_path = GOLDENS / "tape.json"
        if args.write:
            save(tape_path, tape)
        assert tape_path.exists() and json.loads(tape_path.read_text()) == tape, "tape golden absent/drift"
        started = clock()
        expected = load_payload(run("dotnet", CS, "run", tape_path))
        actual = load_payload(run(RS, tape_path))
        d = difference(expected, actual)
        if d:
            save(SCRATCH / "expected.json", expected)
            save(SCRATCH / "actual.json", actual)
            raise AssertionError(f"first difference {d[0]}: expected {d[1]!r}, actual {d[2]!r}")
        assert load_payload(run("dotnet", CS, "run", tape_path)) == expected, "fresh pristine C# repeat drift"
        data = (json.dumps(expected, sort_keys=True, separators=(",", ":")) + "\n").encode()
        gp = GOLDENS / "trace.json.gz"
        if args.write:
            gp.write_bytes(gzip.compress(data, mtime=0))
        assert gp.exists() and gzip.decompress(gp.read_bytes()) == data, "golden absent/drift"
        rows = expected["receipt"]
        item = dict(name="strategy", start=started, end=clock(), scenarios=len(expected["scenarios"]),
                    plans=sum(1 for s in expected["scenarios"] if "plan" in s),
                    routes=sum(len(s["profile"]["routes"]) for s in expected["scenarios"] if "profile" in s),
                    receiptRows=len(rows["rows"]), researchRows=len(rows["research"]),
                    draws=[s["choice"]["draws"] for s in expected["scenarios"] if "choice" in s],
                    sha256=sha(data))
        receipt["runs"].append(item)
        print(json.dumps(item), flush=True)
        if args.negative_controls:
            import mutants
            receipt["negativeControls"] = mutants.check(tape)
        manifest = {"schema": "rs-h59-strategy/1", "ownedSources": sources(),
                    "goldens": {p.name: sha(p.read_bytes()) for p in sorted(GOLDENS.iterdir())
                                if p.name != "manifest.json"}}
        mp = GOLDENS / "manifest.json"
        if args.write:
            save(mp, manifest)
        assert mp.exists() and json.loads(mp.read_text()) == manifest, "owned sources/goldens manifest drift"
    receipt["end"] = clock()
    save(SCRATCH / "last-check.json", receipt)
    print("strategy oracle: production C# == Rust; profiles/choices/plans, receipt lines, research "
          "lines and the two explicit draw indices; pristine repeat equal", flush=True)


if __name__ == "__main__":
    main()
