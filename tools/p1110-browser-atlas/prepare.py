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
    if label in ('galaxy', 'distant'):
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
(out / 'DistantObjectRenderer.cs').write_text(instrument((rendering / 'DistantObjectRenderer.cs').read_text(), 'private void EnsureListed()', 'distant'))
items = {'Allegiance.ClientCore.Browser': [repo / 'tools/p1109-browser-review/Diagnostics.cs', repo / 'tools/p1110-browser-atlas/MenuProof.cs'],
         'Allegiance.ClientCore.Game.Browser': [repo / 'tools/p1110-browser-atlas/GameProof.cs', out / 'GalaxyFieldRenderer.cs', out / 'DistantObjectRenderer.cs']}
lines = ['<Project>']
for project, paths in items.items():
    lines.append(f'''  <ItemGroup Condition="'$(MSBuildProjectName)' == '{project}'">''')
    if project.endswith('Game.Browser'):
        for name in ['GalaxyFieldRenderer.cs', 'DistantObjectRenderer.cs']:
            lines.append(f'    <Compile Remove="../Allegiance.ClientCore.Game/Rendering/{name}" />')
    for path in paths:
        lines.append(f'    <Compile Include="{escape(str(path))}" />')
    lines.append('  </ItemGroup>')
lines.append('</Project>')
(out / 'proof.targets').write_text('\n'.join(lines) + '\n')
print('Wrote scratch proof sources and targets')
