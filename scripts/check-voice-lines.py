#!/usr/bin/env python3
"""Verify docs/VOICE_LINES.md lists exactly the shipped vo_*.ogg files."""
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
DOC = ROOT / 'docs/VOICE_LINES.md'
SOUNDS = ROOT / 'src/Allegiance.ClientCore.MonoGame/Content/Sounds'
MANIFEST = ROOT / 'src/Allegiance.ClientCore.MonoGame/Content/voice-over-manifest.txt'
ROW = re.compile(r'^\|\s*`(vo_[^`]+\.ogg)`\s*\|', re.MULTILINE)


def main() -> int:
    rows = ROW.findall(DOC.read_text(encoding='utf-8'))
    seen = set(rows)
    duplicates = sorted({name for name in rows if rows.count(name) > 1})
    shipped = {path.name for path in SOUNDS.glob('vo_*.ogg')}
    missing = sorted(seen - shipped)
    unlisted = sorted(shipped - seen)
    manifest = {
        Path(line.strip()).name
        for line in MANIFEST.read_text(encoding='utf-8').splitlines()
        if line.strip().startswith('Sounds/vo_') and line.strip().endswith('.ogg')
    }
    manifest_missing = sorted(shipped - manifest)
    manifest_extra = sorted(manifest - shipped)

    print(f'VOICE_LINES.md table rows: {len(rows)} ({len(seen)} unique)')
    print(f'Shipped vo_*.ogg in Content/Sounds: {len(shipped)}')
    print(f'Table files missing from shipped sound list: {len(missing)}')
    for name in missing:
        print(f'  missing: {name}')
    print(f'Shipped files missing from table: {len(unlisted)}')
    for name in unlisted:
        print(f'  unlisted: {name}')
    print(f'Duplicate table rows: {len(duplicates)}')
    for name in duplicates:
        print(f'  duplicate: {name}')
    print(f'voice-over-manifest.txt vo entries: {len(manifest)}')
    print(f'Shipped files absent from manifest: {len(manifest_missing)} ({", ".join(manifest_missing) or "none"})')
    print(f'Manifest entries absent from shipped files: {len(manifest_extra)} ({", ".join(manifest_extra) or "none"})')

    ok = not (missing or unlisted or duplicates) and len(rows) == len(shipped)
    print('PASS: every table row exists in the shipped sound list and every shipped vo_*.ogg is listed.'
          if ok else 'FAIL: table and shipped sound list differ.')
    return 0 if ok else 1


if __name__ == '__main__':
    sys.exit(main())
