#!/usr/bin/env python3
"""Build a scratch-only switch between the original C1-empty HUD and final HUD.
Both samples run on one live connection, with the same frame probe and scene.
"""
import argparse
from pathlib import Path
from xml.sax.saxutils import escape

parser = argparse.ArgumentParser()
parser.add_argument('output', type=Path)
parser.add_argument('--slice', choices=['C1','C2'], default='C1')
args = parser.parse_args()
repo = Path(__file__).resolve().parents[2]
out = args.output.resolve()
out.mkdir(parents=True, exist_ok=True)
source = (repo/'src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs').read_text()
if args.slice == 'C1':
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
else:
    source = source.replace('        StepOwnShipSimulation(_flightElapsedSeconds, command.Controls, command.StateM);', '        command = command with { Controls = ReviewC2Controls(command.Controls) };\n        StepOwnShipSimulation(_flightElapsedSeconds, command.Controls, command.StateM);')
    source = source.replace('        UpdateHostileTracking();', '        if (ReviewC1Enabled) UpdateHostileTracking();')
    source = source.replace('            _poses[ship.ShipId] = new(p, o);', '            if (ReviewC1Enabled) _poses[ship.ShipId] = new(p, o);')
    source = source.replace('            if (hull is { } knownHull) _hullById[knownHull.HullId] = knownHull;', '            if (ReviewC1Enabled && hull is { } knownHull) _hullById[knownHull.HullId] = knownHull;')
    source = source.replace('                CollectShipSideTag(', '                if (ReviewC1Enabled) CollectShipSideTag(')

    source = source.replace('        UpdateTargetKilled();', '        if (ReviewC1Enabled) UpdateTargetKilled();')
    source = source.replace('        if (ComputeSelectedNonShipContact(', '        if (ReviewC1Enabled && ComputeSelectedNonShipContact(')
    source = source.replace('        DrawBrowserTargetPreview(id, view, eye);', '        if (ReviewC1Enabled && ReviewPreviewEnabled) { long bytesBefore = GC.GetAllocatedBytesForCurrentThread(); long began = System.Diagnostics.Stopwatch.GetTimestamp(); DrawBrowserTargetPreview(id, view, eye); ReviewC2RecordPreview(System.Diagnostics.Stopwatch.GetTimestamp()-began, GC.GetAllocatedBytesForCurrentThread()-bytesBefore); }\n        else { _classicFlightHud!.TargetModelPreview = null; _modernFlightHud!.TargetModelPreview = null; }')
    source = source.replace('        _rockFrustum.Matrix = view * projection;', '        ReviewC2Camera(ref view, ref projection, ref eye);\n        _rockFrustum.Matrix = view * projection;', 1)
    source = source.replace('        ComputeLeadIndicators(view, projection, eye, out var leadIndicator, out var chaseAim);', '        LeadIndicatorView? leadIndicator = null; Microsoft.Xna.Framework.Vector2? chaseAim = null;\n        if (ReviewC1Enabled) ComputeLeadIndicators(view, projection, eye, out leadIndicator, out chaseAim);')
    for method in ['ComputeLockBracket(view, projection, eye)', 'ComputeTargetSelectionBracket(view, projection, eye)', 'ComputeTargetBearing(view, projection, eye)', 'ComputeVelocityMarker(view, projection)', 'ComputeFlightReference()', 'ComputeTargetPane()']:
        source = source.replace(': '+method, ': ReviewC1Enabled ? '+method+' : null')
    source = source.replace('        if (_hudSettings.Style == HudStyle.Classic) DrawSelectedTargetRadar(', '        if (ReviewC1Enabled && _hudSettings.Style == HudStyle.Classic) DrawSelectedTargetRadar(')
    source = source.replace('        DrawHudShipTags(model,', '        if (ReviewC1Enabled) DrawHudShipTags(model,').replace('        DrawTargetNoMatchFeedback();','        if (ReviewC1Enabled) DrawTargetNoMatchFeedback();')
(out/'Game1.Flight.cs').write_text(source)
extra = ''
if args.slice == 'C2':
    desktop = (repo/'src/Allegiance.ClientCore.Game/Game1.RenderSnapshot.cs').read_text().replace('        _targetHudViewport = GraphicsDevice.Viewport;', '        ReviewC2Camera(ref view, ref proj, ref cameraEye);\n        _targetHudViewport = GraphicsDevice.Viewport;')
    (out/'Game1.RenderSnapshot.cs').write_text(desktop)
    controls = (repo/'src/Allegiance.ClientCore.Game/Game1.FlightInput.cs').read_text().replace('        // P612 — while a spectator camera is active,', '        sentControls = ReviewC2Controls(sentControls);\n        // P612 — while a spectator camera is active,')
    (out/'Game1.FlightInput.cs').write_text(controls)
    preview = (repo/'src/Allegiance.ClientCore.Game.Browser/Game1.TargetPreviewState.cs').read_text()
    preview = preview.replace('        _framePreview = CapturePreviewSubject(ownId);', '        long began = GC.GetAllocatedBytesForCurrentThread();\n        _framePreview = CapturePreviewSubject(ownId);\n        ReviewC2GpuProfile.Capture += GC.GetAllocatedBytesForCurrentThread() - began;')
    (out/'Game1.TargetPreviewState.cs').write_text(preview)
    renderer = (repo/'src/Allegiance.ClientCore.Game/Rendering/TargetModelPreviewRenderer.cs').read_text()
    for method, stage in [('Begin()', 'Begin'), ('End(RenderTarget2D? restoreTo)', 'End')]:
        start = renderer.index('    private void '+method)
        body = renderer.index('    {', start)
        end = renderer.index('\n    }', body)
        renderer = renderer[:end] + '\n        ReviewC2GpuProfile.'+stage+' += GC.GetAllocatedBytesForCurrentThread() - began;' + renderer[end:]
        renderer = renderer[:body+6] + '\n        long began = GC.GetAllocatedBytesForCurrentThread();' + renderer[body+6:]
    renderer = renderer.replace('        Begin();', '        Begin();\n        long began = GC.GetAllocatedBytesForCurrentThread();').replace('        End(restoreTo);', '        ReviewC2GpuProfile.Draw += GC.GetAllocatedBytesForCurrentThread() - began;\n        End(restoreTo);')
    (out/'TargetModelPreviewRenderer.cs').write_text(renderer)
    extra = f'''<PropertyGroup><DefineConstants>$(DefineConstants);P1125_PROOF</DefineConstants></PropertyGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game.Browser' Or '$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game'">
      <Compile Include="{escape(str(repo/'tools/p1124-hud-proof/TargetProof.cs'))}" />
    </ItemGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game.Browser'">
      <Compile Remove="Game1.TargetPreviewState.cs" />
      <Compile Include="{escape(str(out/'Game1.TargetPreviewState.cs'))}" />
    </ItemGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game' Or '$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game.Browser'">
      <Compile Remove="Rendering/TargetModelPreviewRenderer.cs;../Allegiance.ClientCore.Game/Rendering/TargetModelPreviewRenderer.cs" />
      <Compile Include="{escape(str(out/'TargetModelPreviewRenderer.cs'))}" />
    </ItemGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game'">
      <Compile Remove="Game1.RenderSnapshot.cs;Game1.FlightInput.cs" />
      <Compile Include="{escape(str(out/'Game1.FlightInput.cs'))}" />
      <Compile Include="{escape(str(out/'Game1.RenderSnapshot.cs'))}" />
    </ItemGroup>'''
(out/'proof.targets').write_text(f'''<Project>
  {extra}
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
