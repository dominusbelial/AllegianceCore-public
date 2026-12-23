using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    // Capture identity, pose and the lazy asset key together with the flight scene.
    private PreviewSubject? CapturePreviewSubject(short me)
    {
        var world = _session.World;
        TargetPreviewKind kind;
        int targetId;
        int targetSourceId;
        int ownSourceId;
        int hullId = -1;
        int treasurePayload = 0;
        double treasureAge = 0.0;   // P805b — the live tumble phase (native previews the live orientation)
        string? modelStem = null;
        string? textureHint = null;
        bool sameCluster;
        bool visible;
        var targetPos = Vector3.Zero;
        var worldMat = Matrix.Identity;

        lock (_session.Gate)
        {
            if (_autoTarget is not { } t) return null;
            if (!world.Ships.TryGetValue(me, out var ownEnt) || ownEnt.Latest is not { } ownUpd) return null;
            if (ownEnt.SectorId < 0) return null;
            short ownSector = ownEnt.SectorId;
            // Native compares SOURCE ships (WinTrek.cpp:8796-8797): climb the
            // port's ParentId link (turret/drone/gunner → carrier) on BOTH sides.
            ownSourceId = SourceShipId(world, ownEnt);

            targetId = t.Id;
            switch (t.Kind)
            {
                case TargetKind.Ship:
                {
                    if (!world.Ships.TryGetValue(t.Id, out var ship)) return null;
                    var src = ship;
                    int guard = 0;
                    while (src.ParentId >= 0 && world.Ships.TryGetValue(src.ParentId, out var parent)
                        && parent.ShipId != src.ShipId && guard++ < 8)
                        src = parent;
                    if (src.Latest is not { } srcUp) return null;
                    targetSourceId = src.ShipId;
                    sameCluster = src.SectorId == ownSector;   // other cluster
                    visible = !src.IsNotVisible;                // cannot see
                    kind = TargetPreviewKind.Ship;
                    hullId = src.HullId;
                    targetPos = PoseConverter.ToXna(srcUp.Position);
                    worldMat = PoseConverter.ToXnaRotation(HudWireValues.ReadAttitude(srcUp));
                    break;
                }
                case TargetKind.Station:
                {
                    if (!world.Stations.TryGetValue(t.Id, out var st)) return null;
                    var (mStem, mTex) = ResolveStationModel(st);
                    if (string.IsNullOrEmpty(mStem)) return null;
                    targetSourceId = -1;                       // a station is no ship
                    sameCluster = st.ClusterId == ownSector;    // other cluster
                    visible = true;
                    kind = TargetPreviewKind.Station;
                    modelStem = mStem;
                    textureHint = mTex;
                    targetPos = PoseConverter.ToXna(Vec(st.Position));
                    // One reusable Orientation (HUD-21 allocated one per frame).
                    _previewOri.Set(Vec(st.Forward), Vec(st.Up));
                    worldMat = PoseConverter.ToXnaRotation(_previewOri);
                    break;
                }
                case TargetKind.Asteroid:
                {
                    if (!world.Asteroids.TryGetValue(t.Id, out var ast)) return null;
                    targetSourceId = -1;                        // an asteroid is no ship
                    sameCluster = ast.ClusterId == ownSector;    // other cluster
                    visible = true;
                    kind = TargetPreviewKind.Asteroid;
                    modelStem = ast.ModelName;
                    textureHint = ast.TextureName;
                    targetPos = PoseConverter.ToXna(Vec(ast.Position));
                    _previewOri.Set(Vec(ast.Forward), Vec(ast.Up));
                    var rot = PoseConverter.ToXnaRotation(_previewOri);
                    // The preview shows the target's CURRENT orientation, so the
                    // client-side spin (P252) is part of it.
                    worldMat = rot;
                    break;
                }
                case TargetKind.Warp:
                {
                    // P805 (row 409) — native's preview shows an aleph: its
                    // ThingGeo is LoadAleph's additive vortex mesh
                    // (warpIGC.cpp:33-34, modelIGC.cpp:127-132,
                    // effect/alephgeo.cpp:80-102). P805b keeps the raw texture
                    // name (the WarpRenderer resolves textureName+"bmp" exactly
                    // as native LoadAleph does) and draws the funnel — the flat
                    // camera-facing quad P805 drew was the wrong art.
                    if (!world.Warps.TryGetValue(t.Id, out var wp)) return null;
                    targetSourceId = -1;                       // a warp is no ship
                    sameCluster = wp.ClusterId == ownSector;
                    visible = true;                            // a warp is always seen
                    kind = TargetPreviewKind.Warp;
                    modelStem = wp.TextureName;                // native LoadAleph: textureName + "bmp"
                    targetPos = PoseConverter.ToXna(Vec(wp.Position));
                    _previewOri.Set(Vec(wp.Forward));
                    worldMat = PoseConverter.ToXnaRotation(_previewOri);
                    break;
                }
                case TargetKind.Probe:
                {
                    // P805 (row 409) — a probe's ThingGeo is its per-type REAL
                    // mesh (HitTest::Load(m_data.modelName), probetypeigc.cpp:28-33).
                    if (!world.Probes.TryGetValue(t.Id, out var pb)) return null;
                    var pModel = world.MissionCore?.ProbeTypes.TryGetValue(pb.ProbetypeId, out var pt) == true
                        ? pt.ModelName : null;
                    if (string.IsNullOrEmpty(pModel)) return null;
                    targetSourceId = -1;
                    sameCluster = pb.ClusterId == ownSector;
                    visible = true;
                    kind = TargetPreviewKind.Probe;
                    modelStem = pModel;
                    targetPos = PoseConverter.ToXna(pb.Position);
                    worldMat = Matrix.Identity;
                    break;
                }
                case TargetKind.Treasure:
                {
                    // P805 (row 409) — a treasure's ThingGeo is its LoadDecal
                    // billboard (flag) or the buyable's model (part/development/
                    // cash/powerup/artifact; treasureIGC.cpp:118-171).
                    if (!world.Treasures.TryGetValue(t.Id, out var te)) return null;
                    targetSourceId = -1;
                    sameCluster = te.ClusterId == ownSector;
                    visible = true;
                    kind = TargetPreviewKind.Treasure;
                    hullId = (int)te.Code;                     // the art resolve re-resolves the visual from it
                    treasurePayload = te.PayloadId;            // native's DataTreasureIGC.TreasureId (treasureIGC.cpp:118-171)
                    treasureAge = PreviewTreasureAge(t.Id);
                    modelStem = te.Code.ToString();            // cache key only
                    targetPos = PoseConverter.ToXna(te.Position);
                    worldMat = Matrix.Identity;
                    break;
                }
                default:
                    return null;   // missiles → empty fallback (native has no missile ThingGeo)
            }
        }

        // Key → cache → gate (HUD-21b; Claude review moved it into the
        // headless-testable TargetPreviewCache). The art resolve allocates
        // (NativeShipRef, the TextureStemFor closure + string concat), so it runs
        // only when the selected target OR its hull/model identity changes; a
        // target with NO native mesh is cached as a null resolution (resolved
        // once, not every frame) and the gate sees the real mesh-present state.
        return new(kind, targetId, targetSourceId, ownSourceId, hullId, treasurePayload,
            treasureAge, modelStem, textureHint, sameCluster, visible, targetPos, worldMat);
    }

    private readonly record struct PreviewSubject(TargetPreviewKind Kind, int TargetId, int TargetSourceId,
        int OwnSourceId, int HullId, int TreasurePayload, double TreasureAge, string? ModelStem,
        string? TextureHint, bool SameCluster, bool Visible, Vector3 Position, Matrix Rotation);

    // Resolve the captured key and render the preview after releasing the receive gate.
    // The preview uses the active camera basis (WinTrek.cpp:384,436-437,8783-8818).
    private bool RenderTargetModelPreview(Vector3 cameraEye, in Matrix view, RenderTarget2D? restoreTo)
    {
        if (_framePreview is not { } subject) return false;
        var (kind, targetId, targetSourceId, ownSourceId, hullId, treasurePayload, treasureAge,
            modelStem, textureHint, sameCluster, visible, targetPos, worldMat) = subject;
        if (kind == TargetPreviewKind.Asteroid) worldMat *= PreviewAsteroidRotation((short)targetId);
        var key = new TargetPreviewKey(kind, targetId, hullId, modelStem, textureHint, treasurePayload);
        _previewCache ??= new TargetPreviewCache<PreviewArt>(ResolvePreviewArtWithLog);
        if (kind == TargetPreviewKind.Ship) RefreshPreviewLook(hullId);
        if (_previewCache.Step(key, targetSourceId, ownSourceId, sameCluster: sameCluster, visible: visible)
            is not { } art)
            return false;

        // The native camera pose (WinTrek.cpp:384,436-437): the CAMERA
        // orientation's up (m_orientation) and m_position for dp. Every flight
        // view is Matrix.CreateLookAt, whose basis is stored in the COLUMNS —
        // TargetModelPreview.CameraBasis reads them (HUD-21b read the rows, the
        // transposed basis). Deviation: native's TurnTo uses m_orientation
        // WITHOUT the head-look (viewOrientation = m_orientationHead ·
        // m_orientation, WinTrek.cpp:426 vs :438); the port's view includes the P624
        // head yaw. The yaw is about the ship's own up, so camUp is unaffected
        // and only the near-vertical ±forward fallback can differ.
        TargetModelPreview.CameraBasis(view, out var camUp, out var camFwd);
        var dp = targetPos - cameraEye;

        // GPU draw outside the gate.
        var previewView = TargetModelPreview.View(dp, camUp, camFwd);
        var proj = TargetModelPreview.Projection();
        var lighting = TargetModelPreview.Lighting(dp);
        // P805b — the path is chosen from the kind AND the art that actually
        // resolved, so a resolve gap is native's empty viewport rather than a
        // null dereference (the P805 probe path had no treasure visual yet drew
        // through RenderTreasureModel).
        switch (TargetModelPreview.DrawPathFor(kind,
                    kind == TargetPreviewKind.Station ? art.StationGeo is not null : art.ShipGeo is not null,
                    art.Treasure is not null, art.Treasure is { IsDecal: true }, art.WarpTextureName is not null))
        {
            case TargetModelPreview.PreviewDrawPath.None:
                return false;
            case TargetModelPreview.PreviewDrawPath.Station:
                _targetModelPreviewRenderer.RenderStation(art.StationGeo!, art.Texture,
                    worldMat, previewView, proj, art.NativeScale, lighting, restoreTo,
                    art.ModelStem, art.TextureStem);
                break;
            case TargetModelPreview.PreviewDrawPath.Asteroid:
                _targetModelPreviewRenderer.RenderAsteroid(art.ShipGeo!, art.Texture,
                    worldMat, previewView, proj, art.NativeScale, lighting, restoreTo,
                    art.ModelStem, art.TextureStem);
                break;
            case TargetModelPreview.PreviewDrawPath.WarpFunnel:
                // P805b — native's LoadAleph vortex at the radius-1 framing
                // (TargetGeo::Render's Scale3(1/GetRadius), effect/thinggeo.cpp:367-381;
                // AlephGeo::GetRadius returns 1, effect/alephgeo.cpp:151-154).
                _targetModelPreviewRenderer.RenderWarp(
                    worldMat, previewView, proj, art.WarpTextureName!, (short)targetId, restoreTo);
                break;
            case TargetModelPreview.PreviewDrawPath.Decal:
                // P805 (row 409) — a flag treasure's biosflag decal as a
                // camera-facing quad at the preview origin (native's preview draws
                // the same ThingGeo the world does, thinggeo.cpp:1482-1573).
                _targetModelPreviewRenderer.RenderTreasureDecal(art.Treasure!.Value,
                    (short)targetId, previewView, proj, lighting, restoreTo);
                break;
            case TargetModelPreview.PreviewDrawPath.TreasureModel:
                // P805 (row 409) — probe/treasure models go through the native
                // treasure renderer with the radius-1 scale folded into the world.
                _targetModelPreviewRenderer.RenderTreasureModel(art.Treasure!.Value,
                    (short)targetId, Matrix.CreateScale(art.NativeScale) * worldMat,
                    previewView, proj, treasureAge, lighting, restoreTo,
                    spin: kind != TargetPreviewKind.Probe);
                break;
            default:
                _targetModelPreviewRenderer.RenderShip(art.ShipGeo!, art.Texture,
                    worldMat, previewView, proj, art.NativeScale, lighting, restoreTo,
                    art.ModelStem, art.TextureStem, art.Look);
                break;
        }
        return true;
    }

    /// <summary>MA-020 — the cached art is per look: forget it when a ship type changes over. Asks for the shown
    /// look itself, because the target may be the only ship of its type.</summary>
    private void RefreshPreviewLook(int hullId)
    {
        if (!_nativeShipRenderer.HasRemodel) return;
        if (_hullById.TryGetValue((short)hullId, out var hull)) _nativeShipRenderer.ShownLook(hull.ModelName?.Trim() ?? "");
        if (_previewLookRevision == _nativeShipRenderer.ShownRevision) return;
        _previewLookRevision = _nativeShipRenderer.ShownRevision;
        _previewCache!.Invalidate();
    }
    private int _previewLookRevision;

    /// <summary>HUD-21b — one target's resolved preview art (geometry, texture,
    /// radius-1 scale), cached by <see cref="TargetPreviewCache{TArt}"/>.</summary>
    private sealed class PreviewArt
    {
        public NativeShipRenderer.NativeShipGeometry? ShipGeo;
        public NativeStationRenderer.NativeStationGeometry? StationGeo;
        public Texture2D? Texture;
        // Material identity is cached with the art; the shared HD mode is read at draw time.
        public string? ModelStem;
        public string? TextureStem;
        public float NativeScale = 1f;
        public ShipLook Look;
        /// <summary>P805 (row 409) — the resolved treasure/aleph-surface visual
        /// (drawn through the native treasure renderer).</summary>
        public Rendering.TreasureVisual? Treasure;
        /// <summary>P805b — an aleph target's funnel texture name (without the
        /// "bmp" suffix native LoadAleph appends); non-null selects the native
        /// vortex draw path.</summary>
        public string? WarpTextureName;
    }

    private PreviewArt? ResolvePreviewArt(TargetPreviewKey key)
    {
        switch (key.Kind)
        {
            case TargetPreviewKind.Ship:
            {
                var nref = ResolveNativeShip((short)key.HullId);
                var geo = nref?.ModelStem is null ? null : _nativeShipRenderer.MeshFor(nref.ModelStem, nref.Look);
                if (geo is null) return null;
                return new PreviewArt
                {
                    ShipGeo = geo,
                    ModelStem = nref!.ModelStem,
                    TextureStem = nref.TextureStem,
                    Texture = nref!.TextureStem is null ? null : _nativeShipRenderer.TextureFor(nref.TextureStem, nref.Look),
                    // The classic size in both looks (MA-020), like every other position.
                    NativeScale = TargetModelPreview.ScaleForMaxVertexRadius(_nativeShipRenderer.MeshFor(nref.ModelStem!)!.MaxVertexRadius),
                    Look = nref.Look,
                };
            }
            case TargetPreviewKind.Station:
            {
                if (key.ModelStem is null) return null;
                var geo = _nativeStationRenderer.MeshFor(key.ModelStem);
                if (geo is null) return null;
                var tStem = _nativeStationRenderer.TextureStemFor(key.ModelStem, key.TextureHint);
                return new PreviewArt
                {
                    StationGeo = geo,
                    ModelStem = key.ModelStem,
                    TextureStem = tStem,
                    Texture = tStem is null ? null : _nativeStationRenderer.TextureFor(tStem),
                    NativeScale = TargetModelPreview.ScaleForMaxVertexRadius(geo.MaxVertexRadius),
                };
            }
            case TargetPreviewKind.Asteroid:
            {
                if (key.ModelStem is null) return null;
                var geo = _nativeAsteroidRenderer.GeometryFor(key.ModelStem);
                if (geo is null) return null;
                var tStem = _nativeAsteroidRenderer.TextureStemFor(key.ModelStem, key.TextureHint);
                return new PreviewArt
                {
                    ShipGeo = geo,
                    ModelStem = key.ModelStem,
                    TextureStem = tStem,
                    Texture = tStem is null ? null : _nativeAsteroidRenderer.TextureFor(tStem),
                    NativeScale = TargetModelPreview.ScaleForMaxVertexRadius(geo.MaxVertexRadius),
                };
            }
            case TargetPreviewKind.Warp:
            {
                // P805b — native LoadAleph builds the additive textured vortex
                // (effect/alephgeo.cpp:239-251; WinTrek/trekigc.cpp:1900-1924) and
                // loads textureName+"bmp". The vortex is drawn by the shared warp
                // renderer (the same art the world shows); this resolve only checks
                // that the aleph's texture exists, which is the native "has a
                // ThingGeo" condition for this kind.
                if (key.ModelStem is null) return null;
                if (_nativeTreasureRenderer.TextureFor(key.ModelStem + "bmp") is null) return null;
                return new PreviewArt { WarpTextureName = key.ModelStem };
            }
            case TargetPreviewKind.Probe:
            {
                // P805 (row 409) — a probe's per-type real mesh
                // (probetypeigc.cpp:28-33), loaded like any native model.
                // P805b — the resolve must also carry the TreasureVisual the draw
                // step consumes (RenderTreasureModel); P805 left it null and the
                // preview threw for every probe target.
                if (key.ModelStem is null) return null;
                var geo = _nativeTreasureRenderer.MeshFor(key.ModelStem);
                if (geo is null) return null;
                var pTexStem = _nativeTreasureRenderer.TextureStemFor(key.ModelStem);
                return new PreviewArt
                {
                    ShipGeo = geo,
                    Texture = pTexStem is null ? null : _nativeTreasureRenderer.TextureFor(pTexStem),
                    NativeScale = TargetModelPreview.ScaleForMaxVertexRadius(geo.MaxVertexRadius),
                    Treasure = new Rendering.TreasureVisual(Rendering.TreasureVisualKind.Part,
                        ModelStem: key.ModelStem, TextureStem: pTexStem, IconName: "",
                        DisplayName: "", IsDecal: false),
                };
            }
            case TargetPreviewKind.Treasure:
            {
                // P805 (row 409) — the treasure's own visual (treasureIGC.cpp:118-171):
                // the buyable's/acs14/artifact model or the flag's biosflag decal.
                // The key carries the TreasureCode in HullId and the treasure's
                // DataTreasureIGC.TreasureId payload in PayloadId — native resolves
                // the art from the PAYLOAD (treasureIGC.cpp:118-171); P805 passed
                // the object id, so a part treasure resolved to a missing part.
                var visual = Rendering.TreasureVisualResolver.Resolve(
                    (TreasureCode)key.HullId, (short)key.PayloadId, _shopCatalog);
                if (visual.IsDecal)
                {
                    if (visual.TextureStem is null
                        || _nativeTreasureRenderer.TextureFor(visual.TextureStem) is null) return null;
                    return new PreviewArt { Treasure = visual };
                }
                if (visual.ModelStem is null
                    || _nativeTreasureRenderer.MeshFor(visual.ModelStem) is not { } tgeo) return null;
                return new PreviewArt
                {
                    Treasure = visual,
                    NativeScale = TargetModelPreview.ScaleForMaxVertexRadius(tgeo.MaxVertexRadius),
                };
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// HUD-21b — native <c>GetSourceShip()</c>: climb the port's <c>ParentId</c>
    /// link (a turret/drone/gunner's carrier) to the root source ship
    /// (<c>WinTrek.cpp:8796-8797</c>). Cycles are guarded (8 hops) so a bad wire
    /// parent can never hang the frame.
    /// </summary>
    internal static short SourceShipId(ClientWorld world, ShipEntity ship)
    {
        int guard = 0;
        while (ship.ParentId >= 0 && world.Ships.TryGetValue(ship.ParentId, out var parent)
            && parent.ShipId != ship.ShipId && guard++ < 8)
            ship = parent;
        return ship.ShipId;
    }

    /// <summary>
    /// P566 — resolve a ship's NATIVE art (original <c>.mdl</c> mesh + native
    /// texture) from its real hull record: <c>ModelName</c> → the native mesh stem,
    /// <c>TextureName</c>/model-import → the native texture stem
    /// (<see cref="NativeShipRenderer.TextureStemFor"/>), and the native uniform
    /// scale <c>m_scale = (0.5·Length)/m_radiusMesh</c>. Returns null when the hull is
    /// unknown or its native mesh fails to decode — the caller then falls back to
    /// the Meshy content path (then the placeholder), exactly the required chain.
    /// </summary>
    /// <remarks>The scale is always the classic mesh's, so a remodel (MA-019) stays aligned with the
    /// hardpoints and the collision hull whatever its own extent is.</remarks>
    /// <param name="wanted">MA-020 — null: the look this ship is shown in now.</param>
    private NativeShipRef? ResolveNativeShip(short hullId, ShipLook? wanted = null)
    {
        if (_hullById is null || !_hullById.TryGetValue(hullId, out var hull)) return null;
        var modelStem = hull.ModelName?.Trim();
        if (string.IsNullOrEmpty(modelStem)) return null;
        var geo = _nativeShipRenderer.MeshFor(modelStem);
        if (geo is null) return null;                       // native art failed → Meshy fallback
        var look = wanted ?? _nativeShipRenderer.ShownLook(modelStem);
        var texStem = _nativeShipRenderer.TextureStemFor(modelStem, hull.TextureName, look);
        return new NativeShipRef(modelStem, texStem, geo.ScaleForLength(hull.Length), look);
    }
    private sealed record NativeShipRef(string? ModelStem, string? TextureStem, float NativeScale, ShipLook Look);
    /// <summary>
    /// P564 — resolve a station's NATIVE art from its real type record: the
    /// <c>(ModelStem, TextureName)</c> pair from <c>DataStationTypeIGC</c>
    /// (<c>ModelName</c> at igc.h:2649, decoded at offset 8), looked up by
    /// <c>StationTypeId</c> via the shop catalogue's station-type table (loaded
    /// once at boot from the same PCore001.igc the server boots). Returns a null
    /// stem when the static core is absent, the type id is unknown, or the type
    /// has no model — the caller then falls back to the procedural placeholder
    /// (never breaks station rendering).
    /// </summary>
    private (string?, string?) ResolveStationModel(Allegiance.Core.DataStationIGC st)
    {
        if (_shopCatalog is { StationTypes: not null } cat
            && cat.StationTypes.TryGetValue(st.StationTypeId, out var type))
        {
            var m = type.ModelName?.Trim();
            return (string.IsNullOrEmpty(m) ? null : m, type.TextureName);
        }
        return (null, null);
    }
}
