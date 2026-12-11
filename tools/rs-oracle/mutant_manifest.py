#!/usr/bin/env python3
"""Shared `Cargo.toml` filtering for the oracle mutant crates (RS-F02).

Every oracle's `mutant_crate()` copies `src/Allegiance.Server.Rust` into a
disposable directory and needs a manifest that

  * drops the crate's `[[test]]`/`[[example]]` targets - their `path` values
    point at `../../tests/...` or `../../tools/...`, which the copy does not
    contain - and
  * drops `[dev-dependencies]` (`rs-journal` is not copied either).

The copies used to drop a test/example block as "header plus exactly two
lines".  A block carrying a third key (`required-features = [...]`) left that
line behind; two such leftovers collide as a duplicate key and the mutant
crate does not build (gate 4, 2026-12-10).  This module drops the block's
header *and every key line up to the next table header* instead, so the
number of keys never matters.

Blank and comment lines inside a block are kept: they are inert in TOML,
today's copier keeps them, and keeping them is what makes the output
byte-identical for the current manifest (the only line that moves is the
orphan a three-key block used to leave behind).  See
`docs/reports/RS_F02_MUTANT_COPIERS.md` for the old-vs-new diff.

`filter_cargo_manifest` is pure string work: no filesystem, no cargo, so
`tools/rs-oracle/tests/test_mutant_manifest.py` exercises it directly.
"""

from __future__ import annotations

BLOCK_HEADERS = ('[[test]]', '[[example]]')


def _is_table_header(line):
    """True for a TOML table header (`[table]` / `[[array.of.tables]]`).

    A block body ends at the next such line.  Value lines that happen to start
    with `[` (array literals, e.g. `["a", "b"]`) are rejected by shape.
    """
    stripped = line.strip()
    if not stripped.startswith('[') or '=' in stripped:
        return False
    head = stripped.split('#', 1)[0].rstrip()
    if not head.endswith(']'):
        return False
    body = head[2:-2] if head.startswith('[[') else head[1:-1]
    if not body:
        return False
    if body[0] in '"\'' or ',' in body:
        return False
    return True


def _is_inert(line):
    """A blank line or a comment: safe to keep once the block's keys are gone."""
    stripped = line.strip()
    return not stripped or stripped.startswith('#')


def filter_cargo_manifest(text, *, drop_blocks=BLOCK_HEADERS, keep_examples=(),
                          example_path='main.rs', drop_dev_dependencies=True,
                          replacements=()):
    """Filter a crate manifest for a mutant copy and return the new text.

    drop_blocks: headers whose block (header plus every key line) is dropped.
    keep_examples: `[[example]]` names to keep, re-emitted with a single
        `path = example_path` key (the copiers put their own driver next to the
        manifest); every other key of that block is dropped.
    drop_dev_dependencies: drop the `[dev-dependencies]` table entirely.
    replacements: (old, new) pairs applied to every kept line, in order.
    """
    lines = text.splitlines()
    kept = []

    def emit(line):
        for old, new in replacements:
            line = line.replace(old, new)
        kept.append(line)

    i = 0
    while i < len(lines):
        line = lines[i]
        header = line.strip()
        if header in drop_blocks:
            j = i + 1
            while j < len(lines) and not _is_table_header(lines[j]):
                j += 1
            name, name_at = None, None
            if header == '[[example]]' and keep_examples:
                for at in range(i + 1, j):
                    stripped = lines[at].strip()
                    if '=' in stripped and stripped.split('=', 1)[0].strip() == 'name':
                        name = stripped.split('=', 1)[1].strip().strip('"\'')
                        name_at = at
                        break
            if name in keep_examples:
                emit(line)
                emit(lines[name_at])
                emit(f'path = "{example_path}"')
                for at in range(i + 1, j):
                    if at != name_at and _is_inert(lines[at]):
                        emit(lines[at])
            else:
                for body_line in lines[i + 1:j]:
                    if _is_inert(body_line):
                        emit(body_line)
            i = j
            continue
        if header == '[dev-dependencies]' and drop_dev_dependencies:
            # The old copier kept its `in_dev` flag set across a following
            # [[test]]/[[example]] header (the block branch returned first), so
            # that block was swallowed with the table.  The region therefore
            # ends at the next table header that is *kept* - same output, and
            # no leftover key if the swallowed block carried a third key.
            j = i + 1
            while j < len(lines):
                stripped = lines[j].strip()
                if stripped.startswith('[') and stripped not in drop_blocks:
                    break
                j += 1
            i = j
            continue
        emit(line)
        i += 1
    return '\n'.join(kept) + '\n'
