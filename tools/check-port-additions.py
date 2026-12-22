#!/usr/bin/env python3
import re
import sys
from pathlib import Path

root = Path(__file__).resolve().parent.parent
flags_source = (root / "src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs").read_text()
register = (root / "docs/PORT_ADDITIONS.md").read_text()

constants = dict(re.findall(r'public const string (\w+Key)\s*=\s*"([^"]+)";', flags_source))
definitions = flags_source.split("Definitions { get; }", 1)[1]
keys = []
for constant in re.findall(r'new VisualFlag\(\s*(\w+Key)', definitions):
    key = constants[constant]
    if key not in keys:
        keys.append(key)

rows = []
for line in register.splitlines():
    if not line.startswith("|"):
        continue
    cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
    if len(cells) != 6 or cells[0] in ("Name", "---"):
        continue
    if all(set(cell) <= {"-", ":"} for cell in cells):
        continue
    rows.append(cells)

missing = [
    key for key in keys
    if not any(f"`visuals.{key}`" in row[2] for row in rows)
]

print(f"VisualFlags definitions: {len(keys)}")
print(f"Table rows: {len(rows)}")
print(f"VisualFlags keys present: {len(keys) - len(missing)}/{len(keys)}")
for key in keys:
    status = "MISSING" if key in missing else "ok"
    print(f"  {status:7} visuals.{key}")

if missing:
    print("Missing: " + ", ".join(missing))
    sys.exit(1)
