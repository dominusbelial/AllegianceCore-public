"""Compiled source controls in disposable crates. Production tree is untouched."""
import importlib
import json
import re
import shutil


def _name_first_difference(expected, diff):
    """Quote the scenario, step and field the first difference lands in."""
    path, actual, wanted = diff
    scenario_match = re.match(r"\.scenarios\[(\d+)\]\.(.*)", path)
    if scenario_match:
        index = int(scenario_match.group(1))
        row = expected["scenarios"][index]
        return dict(scenario=row["name"], step="choice/plan", field=scenario_match.group(2),
                    expected=wanted, actual=actual, path=path)
    receipt_match = re.match(r"\.receipt\.(rows|research)\[(\d+)\](?:\.(\w+))?", path)
    if receipt_match:
        table = expected["receipt"][receipt_match.group(1)]
        index = int(receipt_match.group(2))
        row = table[index]
        field = receipt_match.group(3) or "line"
        return dict(scenario="receipt", step=row["name"], field=field,
                    expected=wanted, actual=actual, path=path)
    return dict(scenario="world", step="facts", field=path, expected=wanted, actual=actual, path=path)


def check(tape):
    oracle = importlib.import_module("check")
    path = oracle.SCRATCH / "mutant-input.json"
    oracle.save(path, tape)
    started = oracle.clock()
    expected = oracle.load_payload(oracle.run("dotnet", oracle.CS, "run", path))
    changes = [
        ("primary-drawn-from-the-wrong-digest-bytes",
         r"let primary_index = \(u32::from_le_bytes\(\[hash\[0\], hash\[1\], hash\[2\], hash\[3\]\]\)",
         "let primary_index = (u32::from_le_bytes([hash[4], hash[5], hash[6], hash[7]])"),
        ("coverage-receipt-drops-one-event",
         r"^    for g in grants \{$",
         "    for g in grants.iter().skip(1) {"),
    ]
    results = []
    for name, pattern, replacement in changes:
        directory = oracle.SCRATCH / "mutants" / name
        (directory / "rules").mkdir(parents=True, exist_ok=True)
        shutil.copy2(oracle.CRATE / "src/rules/strategy.rs", directory / "rules/strategy.rs")
        shutil.copytree(oracle.CRATE / "src/rules/strategy", directory / "rules/strategy",
                        dirs_exist_ok=True)
        target = directory / "rules/strategy" / ("portfolio.rs" if "hash" in pattern else "coverage.rs")
        source = target.read_text()
        source, count = re.subn(pattern, replacement, source, flags=re.MULTILINE)
        assert count == 1, f"{name}: mutation anchor absent/ambiguous"
        target.write_text(source)
        (directory / "lib.rs").write_text(
            "#![forbid(unsafe_code)]\n"
            "pub use allegiance_server::data;\n"
            "pub mod rules {pub use allegiance_server::rules::rotation;pub mod strategy;}\n")
        for file in ["main.rs", "driver.rs"]:
            text = (oracle.HERE / file).read_text().replace("allegiance_server::", "strategy_mutant::")
            (directory / file).write_text(text)
        (directory / "Cargo.toml").write_text(
            '[workspace]\n[package]\nname="strategy-mutant"\nversion="0.0.0"\nedition="2024"\n'
            '[lib]\npath="lib.rs"\n[[bin]]\nname="strategy-mutant"\npath="main.rs"\n'
            "[dependencies]\n"
            'allegiance-server={path="../../../../src/Allegiance.Server.Rust"}\n'
            'serde_json={version="=1.0.157",default-features=false,features=["std","raw_value"]}\n'
            'base64={version="=0.23.1",default-features=false,features=["alloc"]}\n'
            'sha2={version="=0.11.3",default-features=false}\n')
        e = oracle.env()
        e["CARGO_TARGET_DIR"] = str(oracle.SCRATCH / "mutant-target")
        oracle.run("cargo", "build", "--manifest-path", directory / "Cargo.toml", e=e)
        actual = oracle.load_payload(oracle.run(oracle.SCRATCH / "mutant-target/debug/strategy-mutant", path))
        diff = oracle.difference(expected, actual)
        assert diff, f"{name}: survived"
        named = _name_first_difference(expected, diff)
        result = dict(start=started, end=oracle.clock(), mutant=name, **named)
        results.append(result)
        print("negative control: " + json.dumps(result), flush=True)
    return results
