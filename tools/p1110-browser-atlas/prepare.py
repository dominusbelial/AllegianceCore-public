"""Write scratch-only diagnostics and a target importing the P1110 capture hooks.

Optionally time the real galaxy/distant-object methods during the flight route.
Production sources and published release settings are never changed by this tool.
"""
import argparse
from pathlib import Path
from xml.sax.saxutils import escape

repo = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('output', type=Path)
parser.add_argument('--legacy-galaxy', type=Path, help='Saved pre-change GalaxyFieldRenderer.cs')
parser.add_argument('--legacy-distant', type=Path, help='Saved pre-P1110b DistantObjectRenderer.cs')
parser.add_argument('--distant-capture', action='store_true', help='Face the first distant painting in the fixed sector')
parser.add_argument('--glimpse-trace', action='store_true', help='Time planet/moon/destination/restore work in scratch sources')
parser.add_argument('--glimpse-capture', action='store_true', help='Fixed resident planet + aleph capture and moon-cache GPU proof')
parser.add_argument('--source-root', type=Path, help='Saved renderer/browser sources for an otherwise identical baseline')
args = parser.parse_args()
out = args.output.resolve()
out.mkdir(parents=True, exist_ok=True)


def instrument(source, method, label):
    start = source.index(method)
    opening = source.index('{', start)
    depth, end = 1, opening + 1
    while depth:
        depth += (source[end] == '{') - (source[end] == '}')
        end += 1
    body = source[opening+1:end-1]
    # Time only the actual first load, not the cheap subsequent ready checks.
    if label == 'distant-upload':
        marker = '        if (!_pendingPaintings.TryDequeue(out var next)) return;'
        split = body.index(marker) + len(marker)
        prefix, body = body[:split], body[split:]
    elif label in ('galaxy', 'distant'):
        marker = '        _libraryReady = true;' if label == 'galaxy' else '        _listed = true;'
        split = body.index(marker) + len(marker)
        prefix, body = body[:split], body[split:]
    else:
        prefix = ''
    wrapped = prefix + '''
        long p1110Start = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
''' + body + '''
        }
        finally
        {
            Console.WriteLine("[p1110-layer] ''' + label + ''' " + System.Diagnostics.Stopwatch.GetElapsedTime(p1110Start).TotalMilliseconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
        }
'''
    return source[:opening+1] + wrapped + source[end-1:]

rendering = repo / 'src/Allegiance.ClientCore.Game/Rendering'
galaxy = args.legacy_galaxy or rendering / 'GalaxyFieldRenderer.cs'
(out / 'GalaxyFieldRenderer.cs').write_text(instrument(galaxy.read_text(), 'private void EnsureLibrary()', 'galaxy'))
distant = (args.legacy_distant or rendering / 'DistantObjectRenderer.cs').read_text()
if args.legacy_distant and 'public bool LibraryReady' not in distant:
    # Compatibility with the current browser promoter: the synchronous legacy
    # loader is ready immediately after EnsureListed, with no scheduling change.
    distant = distant.replace('    public int LibraryCount => _library.Count;',
                              '    public int LibraryCount => _library.Count;\n    public bool LibraryReady => _listed;')
distant = instrument(distant, 'private void EnsureListed()', 'distant')
if 'private void LoadNextPainting()' in distant:
    distant = instrument(distant, 'private void LoadNextPainting()', 'distant-upload')
(out / 'DistantObjectRenderer.cs').write_text(distant)
game_proof = repo / 'tools/p1110-browser-atlas/GameProof.cs'
if args.distant_capture:
    (out / 'GameProof.cs').write_text(game_proof.read_text().replace('#if P1110B_PROOF', '#if true'))
    game_proof = out / 'GameProof.cs'
items = {'Allegiance.ClientCore.Browser': [repo / 'tools/p1109-browser-review/Diagnostics.cs', repo / 'tools/p1110-browser-atlas/MenuProof.cs'],
         'Allegiance.ClientCore.Game.Browser': [game_proof, out / 'GalaxyFieldRenderer.cs', out / 'DistantObjectRenderer.cs']}
removes = ['../Allegiance.ClientCore.Game/Rendering/' + name for name in ['GalaxyFieldRenderer.cs', 'DistantObjectRenderer.cs']]
if args.glimpse_trace:
    import glimpse
    extra, old = glimpse.prepare(repo, (args.source_root or repo).resolve(), out)
    items['Allegiance.ClientCore.Game.Browser'].extend(extra)
    removes.extend(old)
if args.glimpse_capture:
    text = game_proof.read_text()
    start = text.index('    public byte[] ReviewSkyCapture()')
    opening = text.index('{', start)
    depth, end = 1, opening + 1
    while depth:
        depth += (text[end] == '{') - (text[end] == '}')
        end += 1
    (out / 'GameProof.cs').write_text(text[:opening+1] + '\n        return ReviewGlimpseSkyCapture();\n    ' + text[end-1:])
    items['Allegiance.ClientCore.Game.Browser'][0] = out / 'GameProof.cs'
    items['Allegiance.ClientCore.Game.Browser'].append(repo / 'tools/p1110-browser-atlas/GlimpseProof.cs')
    menu = (repo / 'tools/p1110-browser-atlas/MenuProof.cs').read_text().replace('    [JSInvokable]', '    [JSInvokable] public object ReviewMoonSwitch(string phase) => _game!.ReviewMoonSwitch(phase);\n    [JSInvokable]', 1)
    (out / 'MenuProof.cs').write_text(menu)
    items['Allegiance.ClientCore.Browser'][1] = out / 'MenuProof.cs'
lines = ['<Project>']
for project, paths in items.items():
    lines.append(f'''  <ItemGroup Condition="'$(MSBuildProjectName)' == '{project}'">''')
    if project.endswith('Game.Browser'):
        for name in removes:
            lines.append(f'    <Compile Remove="{name}" />')
    for path in paths:
        lines.append(f'    <Compile Include="{escape(str(path))}" />')
    lines.append('  </ItemGroup>')
lines.append('</Project>')
(out / 'proof.targets').write_text('\n'.join(lines) + '\n')
print('Wrote scratch proof sources and targets')
