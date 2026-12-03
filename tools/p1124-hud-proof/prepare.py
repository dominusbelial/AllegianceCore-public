#!/usr/bin/env python3
"""Build a scratch-only switch between the original C1-empty HUD and final HUD.
Both samples run on one live connection, with the same frame probe and scene.
"""
import argparse
from pathlib import Path
from xml.sax.saxutils import escape

parser = argparse.ArgumentParser()
parser.add_argument('output', type=Path)
args = parser.parse_args()
repo = Path(__file__).resolve().parents[2]
out = args.output.resolve()
out.mkdir(parents=True, exist_ok=True)
source = (repo/'src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs').read_text()
source = source.replace('        UpdateBrowserHudFeedback();', '        if (ReviewC1Enabled) UpdateBrowserHudFeedback();')
source = source.replace('var weaponRows = BuildWeaponStatusRows(own, up.AmmoFraction);', 'var weaponRows = ReviewC1Enabled ? BuildWeaponStatusRows(own, up.AmmoFraction) : Array.Empty<WeaponStatusRow>();')
source = source.replace('        UpdateLauncherArming(own);', '        if (ReviewC1Enabled) UpdateLauncherArming(own);')
source = source.replace('var inventoryPane = HudInventoryPaneBuilder.ShouldBuild(', 'var inventoryPane = ReviewC1Enabled && HudInventoryPaneBuilder.ShouldBuild(')
start = source.index('        var info = CaptureHudInfo(inventoryPane);')
end = source.index('        FlightFrames++;', start)
source = source[:start] + '''        if (!ReviewC1Enabled)
        {
            hud.Draw(HudModelAdapter.Create(frame, _cameraMode, radarMode: _browserRadarMode,
                contacts: _flightContacts, buffers: _flightHudBuffers,
                cameraLabel: Watch.Active ? DirectorWatch.HudLabel : null), GraphicsDevice.Viewport);
        }
        else
        {
''' + source[start:end] + '        }\n' + source[end:]
(out/'Game1.Flight.cs').write_text(source)
(out/'proof.targets').write_text(f'''<Project>
  <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game.Browser'">
    <Compile Remove="Game1.Flight.cs" />
    <Compile Include="{escape(str(out/'Game1.Flight.cs'))}" />
    <Compile Include="{escape(str(repo/'tools/p1124-hud-proof/GameProof.cs'))}" />
  </ItemGroup>
  <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Browser'">
    <Compile Include="{escape(str(repo/'tools/p1124-hud-proof/MenuProof.cs'))}" />
  </ItemGroup>
</Project>
''')
