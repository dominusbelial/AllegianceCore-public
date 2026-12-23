#!/usr/bin/env python3
"""MA-016: build the shipped caption file from docs/VOICE_LINES.md.

    scripts/generate-voice-captions.py            write the file
    scripts/generate-voice-captions.py --check    fail if the file is out of date
    scripts/generate-voice-captions.py --silent   list the lines that get no caption

A line gets a caption only when the list has exactly one wording for it and marks
that wording "text from data". A line that needs listening, or that several
different captions share (the recording says one of them, and the list does not
say which), is left out: nothing is guessed here.
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LIST = ROOT / "docs/VOICE_LINES.md"
OUT = ROOT / "src/Allegiance.ClientCore.MonoGame/Content/voice-captions.json"


def read_list(text):
    """stem -> (distinct wordings, status), in the list's order."""
    lines = {}
    for row in text.splitlines():
        if not row.startswith("| `vo_"):
            continue
        cells = [c.strip() for c in row.strip().strip("|").split("|")]
        if len(cells) != 5:
            sys.exit(f"unexpected row: {row}")
        stem = re.fullmatch(r"`(vo_\w+)\.ogg`", cells[0]).group(1)
        if stem in lines:
            sys.exit(f"{stem} is listed twice")
        wordings = []
        for part in cells[2].split("<br>"):
            quoted = re.fullmatch(r'"(.*)"', part.strip())
            if quoted and quoted.group(1) not in wordings:
                wordings.append(quoted.group(1))
        lines[stem] = (wordings, cells[4])
    return lines


def main():
    lines = read_list(LIST.read_text(encoding="utf-8"))
    captions, no_text, several = {}, [], []
    for stem, (wordings, status) in lines.items():
        if status != "text from data" or not wordings:
            no_text.append(stem)
        elif len(wordings) > 1:
            several.append((stem, wordings))
        else:
            captions[stem] = wordings[0]
    if "--silent" in sys.argv:
        print(f"No text yet ({len(no_text)}):")
        print("\n".join(f"  {s}" for s in no_text))
        print(f"More than one wording ({len(several)}):")
        print("\n".join(f"  {s}: " + " / ".join(w) for s, w in several))
        return 0
    data = json.dumps({"source": "docs/VOICE_LINES.md", "captions": dict(sorted(captions.items()))},
                      indent=1, ensure_ascii=True) + "\n"
    summary = f"{len(captions)} captions, {len(no_text)} lines without text, {len(several)} with several wordings"
    if "--check" in sys.argv:
        if not OUT.exists() or OUT.read_text(encoding="utf-8") != data:
            print(f"{OUT.relative_to(ROOT)} does not match {LIST.relative_to(ROOT)}; run scripts/generate-voice-captions.py")
            return 1
        print(f"voice captions match the list: {summary}")
        return 0
    OUT.write_text(data, encoding="utf-8")
    print(f"wrote {OUT.relative_to(ROOT)}: {summary}")
    return 0


sys.exit(main())
