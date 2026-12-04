using Allegiance.ClientCore.State;
using Allegiance.Core;
using SimVec = Allegiance.Core.Collision.Vector3;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Flight;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    private IReadOnlyList<LastBaseHudView> _lastBaseHud = [];

    private readonly List<LastBaseHudView> _lastBaseViews = new();
    private readonly Dictionary<LastBaseObjective, string> _lastBaseText = new();
    private readonly Dictionary<string, string> _lastBaseRoutes = new();
    private IReadOnlyList<LastBaseObjective>? _lastBaseSource;

    private readonly Allegiance.Core.Sim.PodReturnNavigation.Workspace _lastBasePodNavigation = new();
    private readonly Dictionary<short, DataWarpIGC> _lastBaseWarps = new();
    private readonly Dictionary<(short Sector, short Target), (bool Reachable, SimVec Position)> _lastBaseWaypoints = new();

    private bool ResolveLastBaseWaypoint(ClientWorld world, ShipEntity own, short target, out SimVec position)
    {
        bool changed = _lastBaseWarps.Count != world.Warps.Count;
        foreach (var warp in new HudWorldValues<DataWarpIGC>(world.Warps))
            if (!_lastBaseWarps.TryGetValue(warp.WarpId, out var old) || old != warp) { changed = true; break; }
        if (changed)
        {
            _lastBaseWarps.Clear(); _lastBaseWaypoints.Clear();
            foreach (var warp in new HudWorldValues<DataWarpIGC>(world.Warps)) _lastBaseWarps[warp.WarpId] = warp;
        }
        // Pod routes depend on its live position and destination, not only the
        // topology. Always resolve those through the original navigation rule.
        bool pod = false;
        if (_shopCatalog is { } catalog)
            for (int i = 0; i < catalog.Hulls.Count; i++)
                if (catalog.Hulls[i].HullId == own.HullId) { pod = catalog.Hulls[i].HasCapability(DataHullTypeIGC.HabmLifepod); break; }
        var key = (own.SectorId, target);
        if (!pod && _lastBaseWaypoints.TryGetValue(key, out var cached))
        { position = cached.Position; return cached.Reachable; }
        bool reachable = TryResolveClusterWaypoint(world, target, out position, _lastBasePodNavigation);
        if (!pod) _lastBaseWaypoints[key] = (reachable, position);
        return reachable;
    }

    private void ComputeLastBaseHud(Matrix view, Matrix proj, Vector3 cameraEye)
    {
        lock (_session.Gate)
        {
            var world = _session.World;
            var objectives = world.LastBaseObjectives(LocalSpectating || SpectatorCameraActive);
            if (!ReferenceEquals(objectives, _lastBaseSource))
            { _lastBaseSource = objectives; _lastBaseText.Clear(); _lastBaseRoutes.Clear(); }
            var views = _lastBaseViews;
            int count = 0;
            for (int i = 0; i < objectives.Count; i++)
            {
                var objective = objectives[i];
                var target = objective.Target;
                var position = new Allegiance.Core.Collision.Vector3(target.X, target.Y, target.Z);
                string marker = target.Name;
                // Sector coordinates are local. Guide through a real next-hop aleph until arrival,
                // instead of pointing at an unrelated coordinate in the current sector.
                if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) continue;
                bool reachable = true;
                if (own.SectorId != target.ClusterId)
                {
                    reachable = ResolveLastBaseWaypoint(world, own, target.ClusterId, out position);
                    if (!_lastBaseRoutes.TryGetValue(target.Name, out marker!))
                        _lastBaseRoutes[target.Name] = marker = $"To {target.Name} (aleph)";
                }
                TargetSelectionView? bracket = null;
                Vector2? bearing = null;
                if (reachable)
                {
                    var point = PoseConverter.ToXna(position);
                    if (ProjectToScreen(point, view, proj, cameraEye, out var screen))
                        bracket = new TargetSelectionView(screen, false, marker, IsEnemy: !objective.Defending);
                    var rel = point - cameraEye;
                    var clip = Vector4.Transform(new Vector4(rel, 0), view * proj);
                    var dir = MathF.Abs(clip.W) > 1e-6f ? new Vector2(clip.X / clip.W, -clip.Y / clip.W) : Vector2.UnitY;
                    if (dir.LengthSquared() < 1e-6f) dir = Vector2.UnitY;
                    dir.Normalize();
                    bearing = dir;
                }
                if (!_lastBaseText.TryGetValue(objective, out var text)) _lastBaseText[objective] = text = objective.Text;
                string label = objective.Defending ? "DEFEND" : "ATTACK";
                if (count >= views.Count) views.Add(new(text, bracket, bearing, label));
                else if (views[count].Text != text || views[count].BearingLabel != label)
                    views[count] = new(text, bracket, bearing, label);
                else views[count].AdvanceProjection(bracket, bearing);
                count++;
            }
            if (views.Count > count) views.RemoveRange(count, views.Count - count);
            _lastBaseHud = views;
        }
    }
}
