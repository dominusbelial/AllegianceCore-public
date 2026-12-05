#!/usr/bin/env python3
"""Build a scratch-only switch between the original C1-empty HUD and final HUD.
Both samples run on one live connection, with the same frame probe and scene.
"""
import argparse
from pathlib import Path
from xml.sax.saxutils import escape

parser = argparse.ArgumentParser()
parser.add_argument('output', type=Path)
parser.add_argument('--slice', choices=['C1','C2','Radar','C3','C4','Commands'], default='C1')
parser.add_argument('--scene-models', action='store_true', help='Commands: compare P1131B scene fixes only; keep command HUD/input enabled')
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
                hud.Draw(HudModelAdapter.Create(frame, _cameraMode, radarMode: _radarMode,
                    contacts: _drawRadarContacts, buffers: _flightHudBuffers,
                    cameraLabel: Watch.Active ? DirectorWatch.HudLabel : null), GraphicsDevice.Viewport);
            }
            else
            {
    ''' + source[start:end] + '        }\n' + source[end:]
elif args.slice == 'C2':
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
if args.slice == 'Radar':
    import subprocess
    baseline = subprocess.check_output(['git','show','fa7ea3cb6f24:src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs'],cwd=repo,text=True)
    start = baseline.index('            // Contact first:')
    end = baseline.index('            var matrix =',start)
    contacts = baseline[start:end].replace('_browserRadarMode','_radarMode').replace('_flightContacts','_drawRadarContacts')
    legacy = """using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Microsoft.Xna.Framework;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private void ReviewRadarLegacy(Matrix view, Matrix projection, Vector3 eye)
    {
        var world=_session.World; short id=world.MyShipId!.Value; var own=world.Ships[id];
        foreach(var ship in _battleScene!.Ships)
        {
            var pose=ship.Latest!; var p=_poses[ship.ShipId].Position; var hull=_battleScene.Hull(ship.HullId);
""" + contacts + """
        }
        if (ReviewLegacySelectedContact(view,projection,eye) is { } contact) _drawRadarContacts.Add(contact);
    }
"""
    original = subprocess.check_output(['git','show','HEAD:src/Allegiance.ClientCore.Game/Game1.TargetHudDrawing.cs'],cwd=repo,text=True)
    a=original.index('    private HudContact? ComputeSelectedNonShipContact(')
    b=original.index('    private readonly List<HudContact> _selectedTargetContacts',a)
    legacy += original[a:b].replace('ComputeSelectedNonShipContact','ReviewLegacySelectedContact')
    a=original.index('    private readonly List<HudContact> _selectedTargetContacts')
    b=original.index('    private string? _targetNoMatchTextNoun',a)
    legacy += original[a:b].replace('DrawSelectedTargetRadar(RadarBracketRenderer renderer, HudModel model, Viewport viewport)',
        'ReviewRadarLegacyDraw(HudModel model)').replace('renderer.Draw(_selectedTargetContacts, viewport,','_targetRadarRenderer.Draw(_selectedTargetContacts, GraphicsDevice.Viewport,') + '}\n'
    legacy=legacy.replace('using Microsoft.Xna.Framework;','using Microsoft.Xna.Framework;\nusing Microsoft.Xna.Framework.Graphics;')
    (out/'LegacyRadar.cs').write_text(legacy)
    old='        CaptureRadarFrame();\n        DrawRadar(view, projection, eye, _nowSeconds);'
    assert old in source
    source=source.replace(old,"""        long radarBytes=GC.GetAllocatedBytesForCurrentThread(), radarStart=System.Diagnostics.Stopwatch.GetTimestamp();
        if (ReviewRadarEnabled) { CaptureRadarFrame(); DrawRadar(view,projection,eye,_nowSeconds); }
        else ReviewRadarLegacy(view,projection,eye);
        ReviewRadarRecord(System.Diagnostics.Stopwatch.GetTimestamp()-radarStart,GC.GetAllocatedBytesForCurrentThread()-radarBytes);""")
    source=source.replace('        _rockFrustum.Matrix = view * projection;', '        ReviewRadarCamera(ref view,ref projection,ref eye);\n        _rockFrustum.Matrix = view * projection;',1)
    # The old Classic path drew just its selected-target native bracket.
    source=source.replace('        if (_hudSettings.Style == HudStyle.Classic) _targetRadarRenderer.Draw(model, GraphicsDevice.Viewport);',
        '        if (_hudSettings.Style == HudStyle.Classic) { if (ReviewRadarEnabled) _targetRadarRenderer.Draw(model, GraphicsDevice.Viewport); else ReviewRadarLegacyDraw(model); }')
(out/'Game1.Flight.cs').write_text(source)
extra = ''
if args.slice == 'Radar':
    desktop=(repo/'src/Allegiance.ClientCore.Game/Game1.RenderSnapshot.cs').read_text().replace('        _targetHudViewport = GraphicsDevice.Viewport;',
        '        ReviewRadarCamera(ref view,ref proj,ref cameraEye);\n        _targetHudViewport = GraphicsDevice.Viewport;')
    (out/'Game1.RenderSnapshot.cs').write_text(desktop)
    extra=f'''<PropertyGroup><DefineConstants>$(DefineConstants);P1126_PROOF</DefineConstants></PropertyGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game.Browser' Or '$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game'">
      <Compile Include="{escape(str(repo/'tools/p1124-hud-proof/RadarProof.cs'))}" />
    </ItemGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game.Browser'">
      <Compile Include="{escape(str(out/'LegacyRadar.cs'))}" />
    </ItemGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game'">
      <Compile Remove="Game1.RenderSnapshot.cs" />
      <Compile Include="{escape(str(out/'Game1.RenderSnapshot.cs'))}" />
    </ItemGroup>'''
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
if args.slice == 'C3':
    source = source.replace('        _rockFrustum.Matrix = view * projection;', '        ReviewRadarCamera(ref view,ref projection,ref eye);\n        _rockFrustum.Matrix = view * projection;', 1)
    source = source.replace('bool composing = UpdateFlightChat(rawKeys);', 'bool composing = ReviewChatEnabled && UpdateFlightChat(rawKeys);')
    source = source.replace('SignaturePercent: CaptureOwnSignaturePercent(', 'SignaturePercent: ReviewChatEnabled ? CaptureOwnSignaturePercent(')
    source = source.replace('own, up.StateM, _groupFire, _selectedMount));', 'own, up.StateM, _groupFire, _selectedMount) : null);')
    source = source.replace('        var chatInput = BuildChatModel();', '        long chatStart=System.Diagnostics.Stopwatch.GetTimestamp(),chatBytes=GC.GetAllocatedBytesForCurrentThread();\n        var chatInput = ReviewChatEnabled ? BuildChatModel() : null;')
    source = source.replace('        var chat = ProjectChatModel(chatInput);', '        var chat = chatInput is null ? null : ProjectChatModel(chatInput);\n        if(chat is not null) _flightHudBuffers.CaptureChat(chat);\n        ReviewChatRecord(System.Diagnostics.Stopwatch.GetTimestamp()-chatStart,GC.GetAllocatedBytesForCurrentThread()-chatBytes);')
    (out/'Game1.Flight.cs').write_text(source)
    desktop=(repo/'src/Allegiance.ClientCore.Game/Game1.RenderSnapshot.cs').read_text().replace('        _targetHudViewport = GraphicsDevice.Viewport;', '        ReviewRadarCamera(ref view,ref proj,ref cameraEye);\n        _targetHudViewport = GraphicsDevice.Viewport;')
    (out/'Game1.RenderSnapshot.cs').write_text(desktop)
    modern=(repo/'src/Allegiance.ClientCore.Game/Rendering/ModernHudRenderer.cs').read_text()
    modern=modern.replace('        if (model.Context.Chat is { } chat)', '        long reviewChatBytes=GC.GetAllocatedBytesForCurrentThread();\n        if (model.Context.Chat is { } chat)',1)
    modern=modern.replace('        if (model.FlightVisible)\n        {\n            string radar =',
        '        ReviewChatDrawing.Record(reviewChatBytes);\n        if (model.FlightVisible)\n        {\n            string radar =',1)
    (out/'ModernHudRenderer.cs').write_text(modern)
    classic=(repo/'src/Allegiance.ClientCore.Game/Rendering/ChatRenderer.cs').read_text()
    classic=classic.replace('        _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);', '        long reviewChatBytes=GC.GetAllocatedBytesForCurrentThread();\n        _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);',1)
    classic=classic.replace('            _sb.End();', '            _sb.End();\n            ReviewChatDrawing.Record(reviewChatBytes);',1)
    (out/'ChatRenderer.cs').write_text(classic)
    extra=f'''<PropertyGroup><DefineConstants>$(DefineConstants);P1126_PROOF;P1127_PROOF</DefineConstants></PropertyGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game.Browser' Or '$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game'">
      <Compile Include="{escape(str(repo/'tools/p1124-hud-proof/RadarProof.cs'))}" />
      <Compile Include="{escape(str(repo/'tools/p1124-hud-proof/ChatProof.cs'))}" />
      <Compile Remove="Rendering/ModernHudRenderer.cs;../Allegiance.ClientCore.Game/Rendering/ModernHudRenderer.cs;Rendering/ChatRenderer.cs;../Allegiance.ClientCore.Game/Rendering/ChatRenderer.cs" />
      <Compile Include="{escape(str(out/'ModernHudRenderer.cs'))}" />
      <Compile Include="{escape(str(out/'ChatRenderer.cs'))}" />
    </ItemGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game'">
      <Compile Remove="Game1.RenderSnapshot.cs" />
      <Compile Include="{escape(str(out/'Game1.RenderSnapshot.cs'))}" />
    </ItemGroup>'''
if args.slice == 'C4':
    # This copy is the exact pre-C4 browser frame, for paired cost windows.
    import subprocess
    old = subprocess.check_output(['git','show','fa7ea3cb6f24:src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs'],cwd=repo,text=True)
    start=old.index('        var frame = new HudFrame(')
    end=old.index('\n        var hud =',start)
    legacy=old[start:end].replace('var frame =','frame =')
    source=source.replace('        _rockFrustum.Matrix = view * projection;', '        ReviewRadarCamera(ref view,ref projection,ref eye);\n        _rockFrustum.Matrix = view * projection;',1)
    source=source.replace('        var frame = CaptureHudFrame(world, own, up, weaponRows, flashing, warpFlash);',
        '        long c4Start=System.Diagnostics.Stopwatch.GetTimestamp(),c4Bytes=GC.GetAllocatedBytesForCurrentThread();\n        HudFrame frame;\n        if (ReviewC4Enabled) frame = CaptureHudFrame(world, own, up, weaponRows, flashing, warpFlash);\n        else {\n'+legacy+'\n        }')
    source=source.replace('        ComputeLastBaseHud(view, projection, eye);', '        if (ReviewC4Enabled) ComputeLastBaseHud(view, projection, eye);\n        string c4Instruction=PodReturnInstruction();\n        ReviewC4Record(System.Diagnostics.Stopwatch.GetTimestamp()-c4Start,GC.GetAllocatedBytesForCurrentThread()-c4Bytes);')
    source=source.replace('lastBaseObjectives: _lastBaseHud, hitConfirmation: _nowSeconds < _hudHitUntil,', 'lastBaseObjectives: ReviewC4Enabled ? _lastBaseHud : null, hitConfirmation: ReviewC4Enabled && _nowSeconds < _hudHitUntil,')
    source=source.replace('            podReturnInstruction: PodReturnInstruction(),\n            chat:', '            podReturnInstruction: c4Instruction,\n            chat:')
    source=source.replace('        hud.Draw(model, GraphicsDevice.Viewport);', '        _reviewC4Model=model;\n        hud.Draw(model, GraphicsDevice.Viewport);')
    (out/'Game1.Flight.cs').write_text(source)
    desktop=(repo/'src/Allegiance.ClientCore.Game/Game1.RenderSnapshot.cs').read_text().replace('        _targetHudViewport = GraphicsDevice.Viewport;', '        ReviewRadarCamera(ref view,ref proj,ref cameraEye);\n        _targetHudViewport = GraphicsDevice.Viewport;')
    (out/'Game1.RenderSnapshot.cs').write_text(desktop)
    rendering=(repo/'src/Allegiance.ClientCore.Game/Game1.Rendering.cs').read_text().replace('        ActiveHud.Draw(model,', '        _reviewC4Model=model;\n        ActiveHud.Draw(model,')
    (out/'Game1.Rendering.cs').write_text(rendering)
    extra=f'''<PropertyGroup><DefineConstants>$(DefineConstants);P1126_PROOF;P1129_PROOF</DefineConstants></PropertyGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game.Browser' Or '$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game'">
      <Compile Include="{escape(str(repo/'tools/p1124-hud-proof/RadarProof.cs'))}" />
      <Compile Include="{escape(str(repo/'tools/p1124-hud-proof/LifeProof.cs'))}" />
    </ItemGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game'">
      <Compile Remove="Game1.RenderSnapshot.cs;Game1.Rendering.cs" />
      <Compile Include="{escape(str(out/'Game1.RenderSnapshot.cs'))}" />
      <Compile Include="{escape(str(out/'Game1.Rendering.cs'))}" />
    </ItemGroup>'''
if args.slice == 'Commands':
    source=source.replace('        HandleCommandActionKeys(rawKeys, helpOwnsKeys || composing);', '        if (ReviewCommandsEnabled) HandleCommandActionKeys(rawKeys, helpOwnsKeys || composing);')
    source=source.replace('        UpdateCommanderBuildOrders();', '        if (ReviewCommandsEnabled) UpdateCommanderBuildOrders();')
    source=source.replace('        if (!helpOwnsKeys && !composing)', '        if (ReviewCommandsEnabled && !helpOwnsKeys && !composing)')
    source=source.replace('        HandleBrowserCommandPointer(', '        if (ReviewCommandsEnabled) HandleBrowserCommandPointer(')
    source=source.replace('        _rockFrustum.Matrix = view * projection;', '        ReviewRadarCamera(ref view,ref projection,ref eye);\n        _rockFrustum.Matrix = view * projection;',1)
    source=source.replace('        DrawCommandGrid(view, projection, eye);', '        long commandViewStart=System.Diagnostics.Stopwatch.GetTimestamp(),commandViewBytes=GC.GetAllocatedBytesForCurrentThread();\n        if (ReviewCommandsEnabled) DrawCommandGrid(view, projection, eye);\n        var commandLines = ReviewCommandsEnabled ? BuildCommandHudLines() : Array.Empty<string>();\n        ReviewCommandViewRecord(System.Diagnostics.Stopwatch.GetTimestamp()-commandViewStart,GC.GetAllocatedBytesForCurrentThread()-commandViewBytes);')
    source=source.replace('commandLines: BuildCommandHudLines()', 'commandLines: commandLines')
    source=source.replace('        DrawCommandHud(model, _hudSettings.Style == HudStyle.Classic);', '        if (ReviewCommandsEnabled)\n        {\n            long chromeStart=System.Diagnostics.Stopwatch.GetTimestamp(),chromeBytes=GC.GetAllocatedBytesForCurrentThread();\n            DrawCommandHud(model, _hudSettings.Style == HudStyle.Classic);\n            ReviewCommandChromeRecord(System.Diagnostics.Stopwatch.GetTimestamp()-chromeStart,GC.GetAllocatedBytesForCurrentThread()-chromeBytes);\n        }')
    source=source.replace('        var commands = CaptureFlightCommands(view, projection, eye);',
        '        long commandStart=System.Diagnostics.Stopwatch.GetTimestamp(),commandBytes=GC.GetAllocatedBytesForCurrentThread();\n        var commands = ReviewCommandsEnabled ? CaptureFlightCommands(view, projection, eye) : default;\n        ReviewCommandsRecord(System.Diagnostics.Stopwatch.GetTimestamp()-commandStart,GC.GetAllocatedBytesForCurrentThread()-commandBytes);')
    source=source.replace('        hud.Draw(model, GraphicsDevice.Viewport);','        _reviewCommandsModel=model;\n        hud.Draw(model, GraphicsDevice.Viewport);')
    if args.scene_models:
        # Keep the P1131 camera/HUD work in both windows; switch only model preparation.
        source=source.replace('ReviewCommandsEnabled', 'true')
        source=source.replace('        UpdateSceneModels(world, own);',
            '        long modelBytes=GC.GetAllocatedBytesForCurrentThread();\n        if (ReviewCommandsEnabled || Flying) UpdateSceneModels(world, own);\n        ReviewModelsRecord(GC.GetAllocatedBytesForCurrentThread()-modelBytes);')
        source=source.replace('        CollectSceneModels(world, own, eye);',
            '        long collectBytes=GC.GetAllocatedBytesForCurrentThread();\n        CollectSceneModels(world, own, eye);\n        ReviewModelsRecord(GC.GetAllocatedBytesForCurrentThread()-collectBytes);')
        scene=(repo/'src/Allegiance.ClientCore.Game.Browser/Game1.Scene.cs').read_text()
        scene=scene.replace('CommandCameraActive ? float.PositiveInfinity', 'ReviewCommandsEnabled && CommandCameraActive ? float.PositiveInfinity')
        (out/'Game1.Scene.cs').write_text(scene)
    (out/'Game1.Flight.cs').write_text(source)
    desktop=(repo/'src/Allegiance.ClientCore.Game/Game1.RenderSnapshot.cs').read_text().replace('        _targetHudViewport = GraphicsDevice.Viewport;', '        ReviewRadarCamera(ref view,ref proj,ref cameraEye);\n        _targetHudViewport = GraphicsDevice.Viewport;')
    (out/'Game1.RenderSnapshot.cs').write_text(desktop)
    rendering=(repo/'src/Allegiance.ClientCore.Game/Game1.Rendering.cs').read_text().replace('        ActiveHud.Draw(model,','        _reviewCommandsModel=model;\n        ActiveHud.Draw(model,')
    (out/'Game1.Rendering.cs').write_text(rendering)
    extra=f'''<PropertyGroup><DefineConstants>$(DefineConstants);P1126_PROOF;P1130_PROOF</DefineConstants></PropertyGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game.Browser' Or '$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game'">
      <Compile Include="{escape(str(repo/'tools/p1124-hud-proof/RadarProof.cs'))}" />
      <Compile Include="{escape(str(repo/'tools/p1124-hud-proof/CommandsProof.cs'))}" />
    </ItemGroup>
    <ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game'">
      <Compile Remove="Game1.RenderSnapshot.cs;Game1.Rendering.cs" />
      <Compile Include="{escape(str(out/'Game1.RenderSnapshot.cs'))}" />
      <Compile Include="{escape(str(out/'Game1.Rendering.cs'))}" />
    </ItemGroup>'''
if args.scene_models:
    assert args.slice == 'Commands', '--scene-models requires --slice Commands'
    extra+=f'''<ItemGroup Condition="'$(MSBuildProjectName)' == 'Allegiance.ClientCore.Game.Browser'">
      <Compile Remove="Game1.Scene.cs" />
      <Compile Include="{escape(str(out/'Game1.Scene.cs'))}" />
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
