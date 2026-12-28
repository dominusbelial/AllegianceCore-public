#!/usr/bin/env python3
"""Put the files that the game opens on its way to the menu into the web trial's Content folder (git ignores it).

The list comes from recorded desktop runs (tools/p1047-menu-opens). Shaders come from MonoGame's content builder for WebGL2: the
game reads the effect itself, so it is taken out of its .xnb file.
"""
import argparse
import json
from pathlib import Path
import shutil


def effect(xnb):
    """The bytes of the one effect in an uncompressed .xnb file."""
    start = xnb.index(b'MGFX')
    size = int.from_bytes(xnb[start - 4:start], 'little')
    if xnb[:3] != b'XNB' or start + size != len(xnb):
        raise ValueError('Expected an uncompressed effect')
    return xnb[start:]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--traces', nargs='+', type=Path, required=True)
    parser.add_argument('--artwork', type=Path, required=True)
    parser.add_argument('--content', type=Path, required=True, help='Content folder of the built desktop client')
    parser.add_argument('--shaders', type=Path, required=True, help='folder with the WebGL2 effects (*.xnb)')
    parser.add_argument('--output', type=Path, default=Path('src/Allegiance.ClientCore.Web/wwwroot/Content'))
    args = parser.parse_args()
    if args.output.exists():
        shutil.rmtree(args.output)
    total = 0

    def put(name, data):
        nonlocal total
        target = args.output / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
        total += len(data)

    opened = {(o['Origin'], o['Source']) for t in args.traces for o in json.loads(t.read_text())['Opens']}
    for origin, source in sorted(opened):
        if origin == 'artwork':
            put('Artwork/' + source, (args.artwork / source).read_bytes())
        elif not source.endswith('.mgfxo'):
            name = source.removeprefix('Content/')
            put(name, (args.content / name).read_bytes())
    for name in ('quickchat.mdl', 'sounddef.mdl', 'voice-captions.json'):
        put(name, (args.content / name).read_bytes())
    # The game loads every sound at the start and goes silent when one is missing.
    for folder in ('Fonts', 'Vfx/atlas', 'Sounds'):
        for file in sorted((args.content / folder).iterdir()):
            put(f'{folder}/{file.name}', file.read_bytes())
    for file in sorted(args.shaders.glob('*.xnb')):
        put(f'Shaders/{file.stem}.ogl.mgfxo', effect(file.read_bytes()))
    print(f'{len(list(args.output.rglob("*.*")))} files, {total:,} bytes')


if __name__ == '__main__':
    main()
