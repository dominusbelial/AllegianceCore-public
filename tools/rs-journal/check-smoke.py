#!/usr/bin/env python3
"""Compare release CLI counts with the unchanged C# dump on the synthetic tape."""
import hashlib
import json
import os
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[2]
FIXTURES = ROOT / "tests/Allegiance.Server.Rust.Tests/fixtures"


def output(*args):
    return subprocess.check_output(args, cwd=ROOT, text=True)


def main():
    tape = FIXTURES / "synthetic.alj"
    expected_hash = (FIXTURES / "SHA256SUMS").read_text().split()[0]
    assert hashlib.sha256(tape.read_bytes()).hexdigest() == expected_hash
    oracle = json.loads(output("dotnet", "tools/rs-oracle/bin/Debug/net10.0/journal-replay.dll", "dump", str(tape), "--json"))
    target = Path(os.environ.get("CARGO_TARGET_DIR", ROOT / "src/Allegiance.Server.Rust/target"))
    lines = output(str(target / "release/rs-journal"), "journal-dump", str(tape)).splitlines()
    header = dict(field.split("=") for field in lines[0].split())
    actual = {}
    for line in lines[1:]:
        fields = dict(field.split("=") for field in line.split())
        actual[int(fields["kind"], 16)] = int(fields["count"])
    # The frozen C# generator records three joins and three leaves, and no
    # session loss/refusal/extensions/Stop. C# dump supplies arrivals + segments;
    # subtract the six lifecycle arrivals to recover the independent packet count.
    expected = {1: 3, 2: 3, 4: oracle["arrivals"] - 6}
    expected.update({kind: len(oracle["segments"]) for kind in (0x30, 0x31, 0x32)})
    assert not oracle["refused"] and not oracle["extensions"] and not oracle["truncated"]
    assert actual == expected, (actual, expected)
    frozen = {int(k, 16): int(v) for k, v in (line.split() for line in (FIXTURES / "counts.txt").read_text().splitlines())}
    assert actual == frozen
    assert sum(actual.values()) == oracle["records"] == int(header["records"])
    assert int(header["format"]) == oracle["format"]
    assert bool(int(header["flags"]) & 1) == oracle["decouple"]
    saved = json.loads((FIXTURES / "oracle-dump.json").read_text())
    assert oracle == saved
    print(f"CLI smoke OK: {oracle['records']} records; per-kind counts match C# dump and frozen fixture")


if __name__ == "__main__":
    main()
