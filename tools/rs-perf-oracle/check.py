#!/usr/bin/env python3
"""RS-H71 perf oracle.

One parser (`parse.py`) reads the C# V0 profiler logs/CSV and Rust's synthetic
`perf` windows. This checker:

1. builds the Rust synthetic driver and compares its three artifacts byte-exactly
   with committed goldens;
2. validates the windows semantically against the plan (known exclusive costs,
   means/p95/max, nested scopes counted once);
3. compares the parser field-by-field with `scripts/allegiance-index.py` on the
   committed V0 excerpt (always) and on the full b123/b124 V0 baseline when it is
   mounted (AIX 503 / 435, median p95 24.21 / 30.28 ms);
4. runs one negative control: a Rust window that double-counts a nested scope is
   caught and named;
5. verifies the owned-source manifest pins only this lane's files.

Strict mode never regenerates a golden and never reads an expected artifact from
scratch. `--write` creates `goldens/` and `manifest.json` in place.
"""
from __future__ import annotations

import argparse
import hashlib
import re
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
CRATE = ROOT / "src/Allegiance.Server.Rust"
WORK = ROOT / ".scratch/rs-h71/perf-oracle"
PLAN = ROOT / "tests/Allegiance.Server.Rust.Tests/fixtures/perf/synthetic-plan.json"
FIXTURES = ROOT / "tests/Allegiance.Server.Rust.Tests/fixtures/perf"
RIG = ROOT / "docs/benchmarks/rig-um690-msa2.json"
INDEX = ROOT / "scripts/allegiance-index.py"
DRIVER = CRATE / "target/debug/examples/perf_synthetic"
GOLDENS = HERE / "goldens"
V0_FIELDS = (
    "aix",
    "players",
    "players_source",
    "quality",
    "headroom",
    "median_p95_ms",
    "windows",
    "busy_windows",
    "good_windows",
    "dilation_windows",
)

sys.path.insert(0, str(HERE))
import parse  # noqa: E402
import validate  # noqa: E402


def env() -> dict:
    environment = os.environ.copy()
    environment["PATH"] = str(Path.home() / ".cargo/bin") + os.pathsep + environment["PATH"]
    environment["CARGO_TERM_COLOR"] = "never"
    return environment


def run(*command: str, extra_env: dict | None = None) -> subprocess.CompletedProcess:
    environment = env()
    environment.update(extra_env or {})
    result = subprocess.run(list(map(str, command)), cwd=ROOT, env=environment,
                            capture_output=True, text=True)
    if result.returncode:
        raise RuntimeError(
            f"{' '.join(map(str, command))}: {result.returncode}\n"
            f"{result.stdout[-3000:]}{result.stderr[-3000:]}"
        )
    return result


def files(root: Path) -> dict[str, bytes]:
    return {
        str(path.relative_to(root)): path.read_bytes()
        for path in sorted(root.rglob("*"))
        if path.is_file()
    }


def compare(expected: dict[str, bytes], actual: dict[str, bytes], label: str) -> None:
    for name in sorted(set(expected) | set(actual)):
        if name not in expected or name not in actual:
            raise AssertionError(
                f"{label}: artifact {name} present expected={name in expected} actual={name in actual}"
            )
        if expected[name] != actual[name]:
            expected_lines = expected[name].decode(errors="replace").splitlines()
            actual_lines = actual[name].decode(errors="replace").splitlines()
            for line, (want, got) in enumerate(
                zip(expected_lines, actual_lines + [""] * (len(expected_lines) - len(actual_lines))), 1
            ):
                if want != got:
                    raise AssertionError(
                        f"{label}: {name}:{line}\n  golden: {want[:200]}\n  actual: {got[:200]}"
                    )
            raise AssertionError(f"{label}: {name}: line count {len(expected_lines)}")


def drive(destination: Path, mutant: str | None = None) -> None:
    if destination.exists():
        shutil.rmtree(destination)
    destination.mkdir(parents=True)
    command = [DRIVER, PLAN, destination]
    if mutant:
        command += ["--mutant", mutant]
    result = run(*command)
    print(f"  driver: {result.stdout.strip()}")


def index_fields(log: Path, samples: Path) -> dict:
    """Field-by-field agreement with scripts/allegiance-index.py."""
    target = WORK / f"index-{log.stem}.json"
    run(sys.executable, INDEX, "--server", log, "--samples", samples, "--rig", RIG,
        "--label", log.stem, "--json", target)
    reference = json.loads(target.read_text())
    text = log.read_text()
    ours = parse.compute(
        parse.parse_log(text).windows,
        parse.read_samples(samples),
        parse.final_peers(text),
        factor=reference["battle"]["factor"],
    )
    assert reference["battle"]["factor"] == 1.0, "V0 battle factor must be 1.0"
    for field in V0_FIELDS:
        if ours[field] != reference[field]:
            raise AssertionError(
                f"{log.stem} {field}: parser {ours[field]} != allegiance-index {reference[field]}"
            )
    return {field: reference[field] for field in V0_FIELDS}


def synthetic_index(directory: Path) -> dict:
    """`scripts/allegiance-index.py` reads the Rust windows unchanged."""
    target = WORK / "index-synthetic.json"
    run(sys.executable, INDEX, "--server", directory / "stdout.log",
        "--samples", directory / "samples.csv", "--rig", RIG, "--label", "synthetic",
        "--json", target)
    reference = json.loads(target.read_text())
    text = (directory / "stdout.log").read_text()
    ours = parse.compute(
        parse.parse_log(text).windows,
        parse.read_samples(directory / "samples.csv"),
        [],
        factor=reference["battle"]["factor"],
    )
    for field in V0_FIELDS:
        if ours[field] != reference[field]:
            raise AssertionError(
                f"synthetic {field}: parser {ours[field]} != allegiance-index {reference[field]}"
            )
    assert reference["busy_windows"] == 12 and reference["quality"] == 1.0
    print(
        f"  synthetic read by allegiance-index.py: windows {reference['windows']}/"
        f"{reference['busy_windows']}, quality {reference['quality']}, median p95 "
        f"{reference['median_p95_ms']}ms, AIX {reference['aix']:.1f}"
    )
    return reference


def alloc_arm(default_dir: Path) -> None:
    """Feature `perf-count-alloc`: the counting allocator reaches the windows.

    Byte totals legitimately depend on argument-path allocation, so this arm is
    checked for structure and invariants, not byte-compared with a golden; every
    other line must be identical to the default-feature run.
    """
    run("cargo", "build", "--manifest-path", CRATE / "Cargo.toml", "--locked",
        "--features", "perf-count-alloc", "--example", "perf_synthetic")
    destination = WORK / "rust-alloc"
    drive(destination)
    stdout = (destination / "stdout.log").read_text()
    lines = stdout.splitlines()
    prof = [line for line in lines if "[allocprof]" in line]
    assert len(prof) == 12, f"allocprof lines {len(prof)} != 12"
    assert all("mode=counting" in line for line in prof)
    assert all(re.search(r" allocs=(\d+)", line)[1] != "0" for line in prof)
    assert all(re.search(r"sim\[allocs=(\d+),", line)[1] != "0" for line in prof)
    gc = [line for line in lines if "[gcprof]" in line]
    assert gc and all("alloc=absent" not in line for line in gc)
    # Only the allocator fields differ from the default run.
    strip = lambda text: [
        re.sub(r" alloc=.*$", "", line) for line in text.splitlines() if "[allocprof]" not in line
    ]
    assert strip((default_dir / "stdout.log").read_text()) == strip(stdout)
    print(
        f"  perf-count-alloc arm: {len(prof)} [allocprof] windows (mode=counting), "
        f"[gcprof] alloc present, other lines identical to the default run"
    )


def v0_excerpt() -> dict:
    fields = index_fields(FIXTURES / "v0-excerpt.log", FIXTURES / "v0-excerpt.csv")
    print(
        f"  V0 excerpt: {fields['windows']} windows, AIX {fields['aix']:.3f}, "
        f"median p95 {fields['median_p95_ms']}ms, players {fields['players']}"
    )
    return fields


def v0_full(directory: Path) -> None:
    if not directory.is_dir():
        print(f"  V0 full baseline absent at {directory}: skipped (report says why)")
        return
    expected = {
        "b123": (503.28404805490663, 24.21, 1275, 1256, 1197),
        "b124": (434.9747597129408, 30.28, 1106, 1086, 1000),
    }
    for label, (aix, median, windows, busy, good) in expected.items():
        log = directory / label / f"{label}-prof-2026-12-10.log"
        samples = directory / label / "2026-12-10.tz.csv"
        if not log.is_file():
            print(f"  V0 {label} absent: skipped")
            continue
        fields = index_fields(log, samples)
        for field, value in (
            ("aix", aix),
            ("median_p95_ms", median),
            ("windows", windows),
            ("busy_windows", busy),
            ("good_windows", good),
        ):
            if fields[field] != value:
                raise AssertionError(f"V0 {label} {field}: {fields[field]} != {value}")
        print(
            f"  V0 {label}: AIX {fields['aix']:.3f} ({fields['aix']:.0f}), "
            f"median p95 {fields['median_p95_ms']}ms, windows {fields['windows']}/"
            f"{fields['busy_windows']}/{fields['good_windows']}: field-by-field equal"
        )


def negative_control() -> None:
    destination = WORK / "mutant"
    drive(destination, mutant="step:update/sector")
    failures = validate.validate_run(destination, PLAN)
    named = [f for f in failures if "step:update/sector" in f and "double-counted" in f]
    assert named, f"double-counted nested scope was not caught: {failures[:3]}"
    print(f"  negative control caught: {named[0]}")


def owned() -> dict[str, str]:
    paths = [
        path
        for path in HERE.rglob("*")
        if path.is_file() and path.name != "manifest.json" and "__pycache__" not in path.parts
    ]
    paths += [CRATE / "src/perf.rs", *(CRATE / "src/perf").rglob("*.rs")]
    paths += [
        ROOT / "tests/Allegiance.Server.Rust.Tests/perf.rs",
        ROOT / "tests/Allegiance.Server.Rust.Tests/perf_alloc.rs",
        *FIXTURES.rglob("*"),
    ]
    return {
        str(path.relative_to(ROOT)): hashlib.sha256(path.read_bytes()).hexdigest()
        for path in sorted(paths)
        if path.is_file()
    }


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--write", action="store_true")
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--no-v0", action="store_true", help="skip the mounted full baseline")
    parser.add_argument("--v0", type=Path, default=Path.home() / "rs-inputs/v0")
    parser.add_argument("--negative-controls", action="store_true")
    parser.add_argument("--validate", type=Path, help="validate one run directory only")
    args = parser.parse_args()

    if args.validate:
        failures = validate.validate_run(args.validate, PLAN)
        for failure in failures:
            print(f"FAIL {failure}")
        sys.exit(1 if failures else 0)

    WORK.mkdir(parents=True, exist_ok=True)
    if not args.no_build:
        run("cargo", "build", "--manifest-path", CRATE / "Cargo.toml", "--locked",
            "--example", "perf_synthetic")
    if not DRIVER.is_file():
        raise SystemExit(f"driver missing: {DRIVER}")

    print("synthetic 20 Hz run")
    actual_dir = WORK / "rust"
    drive(actual_dir)
    failures = validate.validate_run(actual_dir, PLAN)
    if failures:
        raise AssertionError(f"plan not reproduced: {failures[0]}")
    parse.read_profile_csv(actual_dir / "profile.csv")
    parse.read_samples(actual_dir / "samples.csv")
    print(f"  plan reproduced exactly; {len(failures)} failures; P600 CSV and samples CSV parse")
    synthetic_index(actual_dir)

    if args.write:
        if GOLDENS.exists():
            shutil.rmtree(GOLDENS)
        golden = GOLDENS / "synthetic"
        golden.mkdir(parents=True)
        for name in ("stdout.log", "profile.csv", "samples.csv"):
            (golden / name).write_bytes((actual_dir / name).read_bytes())
        fields = v0_excerpt()
        (GOLDENS / "v0-excerpt.json").write_text(json.dumps(fields, indent=2) + "\n")
        (HERE / "manifest.json").write_text(json.dumps(owned(), indent=2) + "\n")
        print(f"  wrote {len(files(golden))} golden artifacts, v0-excerpt.json and manifest.json")
        return

    golden = GOLDENS / "synthetic"
    if not golden.is_dir():
        raise AssertionError("missing persistent golden: run --write once")
    # Copy the run out of scratch first so the comparison never reads it there.
    compare(files(golden), {name: (actual_dir / name).read_bytes() for name in ("stdout.log", "profile.csv", "samples.csv")}, "synthetic")
    print(f"  synthetic: {len(files(golden))} artifacts byte-identical to committed goldens")

    excerpt = v0_excerpt()
    committed = json.loads((GOLDENS / "v0-excerpt.json").read_text())
    for field in V0_FIELDS:
        if excerpt[field] != committed[field]:
            raise AssertionError(f"V0 excerpt {field}: {excerpt[field]} != golden {committed[field]}")
    print("  V0 excerpt: parser == allegiance-index == committed golden")

    if not args.no_v0:
        v0_full(args.v0)
    alloc_arm(actual_dir)
    if args.negative_controls:
        negative_control()
    manifest = HERE / "manifest.json"
    if json.loads(manifest.read_text()) != owned():
        raise AssertionError("owned-source manifest stale")
    print(
        f"PASS synthetic plan + {len(files(golden))} golden artifacts + V0 excerpt"
        " field-by-field + owned manifest; no shared-file pins"
    )


if __name__ == "__main__":
    main()
