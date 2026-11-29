"""Materialize the small benchmark projects and P1051 inputs in the ignored scratch tree."""
import gzip
import json
from pathlib import Path
from xml.etree import ElementTree as ET

repo = Path(__file__).resolve().parents[2]
out = repo / '.scratch/p1109'
out.mkdir(parents=True, exist_ok=True)


def write(name, content):
    dest = out / name
    dest.parent.mkdir(parents=True, exist_ok=True)
    dest.write_text(content, encoding='utf-8')


with gzip.open(repo / 'docs/reports/BROWSER_FLIGHT_P1051_assets/desktop-opens.json.gz') as bundle:
    for name, contents in json.load(bundle).items():
        write('traces/' + name, json.dumps(contents))

fontconfig = ET.Element('fontconfig')
ET.SubElement(fontconfig, 'dir').text = str(repo / 'src/Allegiance.ClientCore.MonoGame/Content/Fonts')
ET.SubElement(fontconfig, 'cachedir', prefix='xdg').text = 'fontconfig'
write('fontconfig/fonts.conf', ET.tostring(fontconfig, encoding='unicode'))

write('diag.targets', '''<Project>
  <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Browser'">
    <Compile Include="$(MSBuildThisFileDirectory)../../tools/p1109-browser-review/Diagnostics.cs" />
  </ItemGroup>
</Project>
''')
diagnostics = '../../../tools/p1109-browser-review/Diagnostics.cs'
write('corebench/corebench.csproj', f'''<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
    <ProjectReference Include="../../../src/Allegiance.Core/Allegiance.Core.csproj" />
    <Compile Include="{diagnostics}" />
  </ItemGroup>
</Project>
''')
write('corebench/Program.cs', '''using System.Text.Json;
Console.WriteLine(JsonSerializer.Serialize(ReviewDiagnostics.Micro(File.ReadAllBytes(args[0]), File.ReadAllBytes(args[1]))));
''')
write('workerproj/workerproj.csproj', f'''<Project Sdk="Microsoft.NET.Sdk.BlazorWebAssembly">
  <PropertyGroup><AllowUnsafeBlocks>true</AllowUnsafeBlocks><InvariantGlobalization>true</InvariantGlobalization><TrimMode>full</TrimMode></PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../../../src/Allegiance.Core.Browser/Allegiance.Core.Browser.csproj" />
    <PackageReference Include="Microsoft.AspNetCore.Components.WebAssembly" Version="10.0.10" />
    <Compile Include="{diagnostics}" />
  </ItemGroup>
</Project>
''')
write('workerproj/Program.cs', '''using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
public static partial class WorkerBench
{
    public static void Main() {}
    [SupportedOSPlatform("browser"), JSExport]
    public static double[] Run(byte[] core, byte[] map) =>
        ReviewDiagnostics.Micro(core, map).SelectMany(row => row).ToArray();
}
''')
for source in (repo / 'tools/p1051-browser-host').iterdir():
    if source.suffix not in ('.cs', '.csproj'):
        continue
    content = source.read_text()
    if source.suffix == '.csproj':
        content = content.replace('../../src/', '../../../src/')
    if source.name == 'BattleBots.cs':
        content = content.replace('/Debug/', '/Release/')
    if source.name == 'Program.cs':
        marker = '        server.TickSim();'
        assert content.count(marker) == 1
        content = content.replace(marker, '''        long sampleStart = Stopwatch.GetTimestamp();
        server.TickSim();
        double tickMs = Stopwatch.GetElapsedTime(sampleStart).TotalMilliseconds;
        if (battleBots.Ready) Console.WriteLine(FormattableString.Invariant($"[p1109] {tickMs:F5} {server.Missions[0].Sectors.Count} {server.Missions[0].GetShips().Count(s => s.StationId == null)}"));''')
    write('p1051-browser-host/' + source.name, content)

# P1047 already restricts the listener and served paths. These copies vary only
# isolation headers and the resolution of the SDK's worker-module filename.
static = (repo / 'tools/p1047-static-server.py').read_text()
headers = "        self.send_header('ETag', etag)"
assert static.count(headers) == 1
isolated = static.replace(headers, """        self.send_header('Cross-Origin-Opener-Policy', 'same-origin')
        self.send_header('Cross-Origin-Embedder-Policy', 'require-corp')
""" + headers)
write('isolated-static.py', isolated)
target = '        target = root / relative'
assert isolated.count(target) == 1
alias = """        import json
        relative = json.loads((root / 'app-manifest.json').read_text())['files'].get(relative, relative)
""" + target
write('aliased-isolated.py', isolated.replace(target, alias))
write('aliased-plain.py', static.replace(target, alias))
