using System;
using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>DH1 — the small HUD of the director (F2), made for recordings: the own ship in the lower left corner, its target in the lower
/// right one, the way in the upper right one, marks on the target and the last message as a subtitle. Port addition, no native counterpart;
/// drawing only.</summary>
public sealed partial class Game1
{
    private sealed class DirectorHudState : DirectorHudScene
    {
        public readonly DirectorNotice Bar = new(), Lines = new();
        public readonly Dictionary<short, short> Owners = [];
        public long Chats = -1;
        public double Seen = double.NegativeInfinity;
        public (short From, short To, short Next) Way = (-1, -1, -1);
    }

    /// <summary>What the camera of this picture sees of the target.</summary>
    private readonly record struct DirectorAim(int Key, string Name, float? Hull, float Shield, float Distance, Vector2? Screen, float Radius, float Lock);

    private DirectorHudState? _directorHud;
    private DirectorHudView? _directorHudRenderer;
    private DirectorAim? _directorAim;

    private bool DirectorHudWanted => _directorActive && _state == ClientState.Flying && !_hideHud && !_hudHidden && !LocalSpectating && !_dockedActive
        && !_nativeHangarScreen && !SpectatorCameraActive && !CommandCameraActive && !_minimapExpanded && !PageFillsWindow && !VrRequested
        && _finalShot is null && _frame.Result is null && _captureSpec is null && _benchmark is null && !Rewatching;

    /// <summary>The key that changes how much the HUD shows does the same for the director's own.</summary>
    private void CycleDirectorHud()
    {
        _hudSettings.Director = DirectorHud.Next(_hudSettings.Director);
        SaveHudSettingsQuietly();
        Console.WriteLine($"[monogame] director HUD: {_hudSettings.Director}");
    }

    /// <summary>The lines at the top of the director's picture: there for a moment after they change.</summary>
    private float DirectorBarAlpha(string text, bool must)
    {
        if (!_directorActive) { _directorHud?.Bar.Step(_nowSeconds, false, 0); return 1f; }
        float alpha = (_directorHud ??= new()).Bar.Step(_nowSeconds, true, DirectorNotice.KeyOf(text), must);
        return must || _hudSettings.Director == DirectorHudLevel.Full ? alpha : 0f;
    }

    private float DirectorLinesAlpha()
    {
        if (!_directorActive) { _directorHud?.Lines.Step(_nowSeconds, false, 0); return 1f; }
        string? film = FilmLine();
        int key = HashCode.Combine(AiPilotFlies ? _aiPilot!.Moment.Doing : null, _skirmish?.PlayerCommands, film is FilmHint or FilmHintDrag ? null : film);
        float alpha = (_directorHud ??= new()).Lines.Step(_nowSeconds, true, key);
        return _hudSettings.Director == DirectorHudLevel.Full ? alpha : 0f;
    }

    /// <summary>While the camera of this picture is known: where the target is on the screen.</summary>
    private void AimDirectorHud(Matrix view, Matrix proj, Vector3 cameraEye)
    {
        _directorAim = null;
        if (!DirectorHudWanted || _hudSettings.Director == DirectorHudLevel.Off) return;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (DirectorTarget(world) is not { } target || world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) return;
            bool isShip = target.Kind == TargetKind.Ship;
            float radius = 0f;
            if (isShip)
            {
                if (!world.Ships.TryGetValue(target.Id, out var ship) || !ship.Visible || ship.SectorId != own.SectorId) return;
                radius = HullLength(ship.HullId) * 0.5f;
            }
            else
            {
                if (!world.Stations.TryGetValue(target.Id, out var station) || station.ClusterId != own.SectorId) return;
                if (_shopCatalog?.StationTypes is { } types && types.TryGetValue(station.StationTypeId, out var type)) radius = type.Radius;
            }
            if (SelectionPaneModel.Build(world, isShip ? IgcObjectType.Ship : IgcObjectType.Station, target.Id) is not { } info
                || !ResolveTargetPosition(target, out var at)) return;
            var place = PoseConverter.ToXna(at);
            float seen = (place - cameraEye).Length();
            float size = seen > 1f && radius > 0f ? radius / seen * MathF.Abs(proj.M22) * _targetHudViewport.Height * 0.5f : 0f;
            Vector2? screen = ProjectToScreen(place, view, proj, cameraEye, out var point) ? point : null;
            var missile = world.MissileLock;
            bool locks = missile.HasTarget && missile.TargetId == target.Id && missile.TargetType == (isShip ? IgcObjectType.Ship : IgcObjectType.Station);
            _directorAim = new(isShip ? target.Id : 1 << 20 | (ushort)target.Id, info.Name ?? "", info.Hull, info.Shield ?? 0f,
                TryOwnPose(out var mine, out _, out _) ? (at - mine).Length() : 0f, screen, size, locks ? missile.LockFraction : 0f);
        }
    }

    /// <summary>What the bot attacks; while the player flies, the player's own target. Never a friend.</summary>
    private AutopilotTarget? DirectorTarget(ClientWorld world)
    {
        if (world.MySideId is not { } mine) return null;
        AutopilotTarget? target = _autoTarget;
        if (AiPilotFlies)
        {
            if (_aiPilot!.Target is { } id) target = new(TargetKind.Ship, id, "");
            else if (_aiPilot.Moment.Station is >= 0 and var base_) target = new(TargetKind.Station, base_, "");
            else return null;
        }
        if (target is not { } t) return null;
        short side = t.Kind == TargetKind.Ship && world.Ships.TryGetValue(t.Id, out var ship) ? ship.SideId
            : t.Kind == TargetKind.Station && world.Stations.TryGetValue(t.Id, out var station) ? station.SideId : mine;
        return side < 0 || side == mine || world.AreAllied(mine, side) ? null : t;
    }

    private void DrawDirectorHud()
    {
        var aim = _directorAim;
        _directorAim = null;
        var level = _hudSettings.Director;
        if (_modernHudRenderer is null || _state != ClientState.Flying || VrRequested) return;
        (_directorHudRenderer ??= new(GraphicsDevice, _spriteBatch, _modernHudRenderer)).Prepare();
        if (!DirectorHudWanted || level == DirectorHudLevel.Off) return;
        var hud = _directorHud ??= new();
        double now = _nowSeconds;
        bool full = level == DirectorHudLevel.Full;
        // After a time without the director nothing old is left over.
        if (now - hud.Seen > 1 || now < hud.Seen) { hud.Chats = -1; hud.Subtitle.Clear(); }
        hud.Seen = now;

        var telemetry = LaunchViewRunning ? null : _frameHud.Dead ? null : _frameHud.Telemetry;
        hud.Own.Step(now, full && telemetry is not null ? 0 : null, telemetry?.HullFraction ?? 0f, telemetry?.ShieldFraction ?? 0f, telemetry?.FuelFraction ?? 0f);
        hud.Target.Step(now, full && aim is { Hull: not null } ? aim.Value.Key : null, aim?.Hull ?? 0f, aim?.Shield ?? 0f);
        if (aim is { } known)
        {
            hud.TargetName = HudFormat.Printable(known.Name);
            hud.TargetDistance = DirectorHud.Distance(known.Distance);
        }
        hud.Marks.Step(now, aim?.Key, aim?.Lock ?? 0f);
        if (full) lock (_session.Gate) { ReadDirectorRoute(_session.World, hud, now); ReadDirectorChat(_session.World, hud, now); }

        _directorHudRenderer.Draw(hud, aim is { Screen: { } screen } mark ? (screen, mark.Radius) : null, full, now);
    }

    // ---- the way ----

    private void ReadDirectorRoute(ClientWorld world, DirectorHudState hud, double now)
    {
        if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.SectorId < 0) { hud.Route.Step(now, null, null); return; }
        short here = own.SectorId, next = DirectorNextSector(world, hud, here);
        hud.Owners.Clear();
        foreach (var station in world.Stations.Values)
            if (station.ClusterId == here || station.ClusterId == next)
                hud.Owners[station.ClusterId] = hud.Owners.TryGetValue(station.ClusterId, out short side) && side != station.SideId ? (short)-1 : station.SideId;
        hud.Route.Step(now, Sector(here), next >= 0 ? Sector(next) : null);

        RouteSector? Sector(short id) => world.Clusters.TryGetValue(id, out var sector)
            ? new(id, HudFormat.Printable(sector.Name), new(sector.ScreenX, sector.ScreenY),
                hud.Owners.TryGetValue(id, out short side) && side >= 0 && world.TryGetSideColor(side, out float r, out float g, out float b)
                    ? Color.Lerp(new Color(r, g, b), Color.White, 0.25f) : new Color(225, 232, 240))
            : null;
    }

    /// <summary>The next sector as the bot says it, else on the way to what it is busy with; for the player, to the autopilot's target. -1: none.</summary>
    private short DirectorNextSector(ClientWorld world, DirectorHudState hud, short here)
    {
        if (world.Graph is not { } graph) return -1;
        short goal = -1;
        if (AiPilotFlies)
        {
            short said = _aiPilot!.NextSector;
            foreach (var edge in graph.Warps)
                if (said >= 0 && said != here && (edge.SourceClusterId == here && edge.DestClusterId == said || edge.DestClusterId == here && edge.SourceClusterId == said)) return said;
            var moment = _aiPilot.Moment;
            if (moment.Station >= 0 && world.Stations.TryGetValue(moment.Station, out var station)) goal = station.ClusterId;
            else if (moment.Ship >= 0 && world.Ships.TryGetValue(moment.Ship, out var ship) && ship.Visible) goal = ship.SectorId;
        }
        else if (_autoPilotEngaged && _autoTarget is { } target)
            goal = target.Kind == TargetKind.Station && world.Stations.TryGetValue(target.Id, out var station) ? station.ClusterId
                : target.Kind == TargetKind.Ship && world.Ships.TryGetValue(target.Id, out var ship) && ship.Visible ? ship.SectorId
                : target.Kind == TargetKind.Cluster ? target.Id : (short)-1;
        if (goal < 0 || goal == here) return -1;
        if (hud.Way.From != here || hud.Way.To != goal)
            hud.Way = (here, goal, graph.FindShortestPath(here, goal) is { Count: >= 2 } path ? path[1] : (short)-1);
        return hud.Way.Next;
    }

    // ---- the last message ----

    private void ReadDirectorChat(ClientWorld world, DirectorHudState hud, double now)
    {
        long last = world.Events.ChatSequence;
        if (hud.Chats < 0 || hud.Chats > last) hud.Chats = last;   // what was said before the director came on is over
        if (hud.Chats == last) return;
        foreach (var message in world.Events.ChatsAfter(hud.Chats))
        {
            if (string.IsNullOrWhiteSpace(message.Message) || !ChatLinePassesPaneFilter(world, message)) continue;
            var ship = message.SidSender >= 0 ? world.Ships.GetValueOrDefault(message.SidSender) : null;
            string sender = ship?.CharacterName ?? "";
            if (sender.Length == 0 && message.SidSender >= 0) continue;
            var ink = ship is not null && world.TryGetSideColor(ship.SideId, out float r, out float g, out float b) ? Color.Lerp(new Color(r, g, b), Color.White, 0.2f) : Color.White;
            hud.Subtitle.Offer(new(HudFormat.Printable(sender), HudFormat.Printable(message.Message.Replace('\n', ' ')), ink,
                DirectorChatRank((ChatTarget)message.ChatTarget, message.OidRecipient, world.MyShipId, ship is null || ship.SideId == world.MySideId)), now);
        }
        hud.Chats = last;
    }

    internal static int DirectorChatRank(ChatTarget target, short recipient, short? me, bool ownSide) => target switch
    {
        ChatTarget.Individual or ChatTarget.IndividualNoFilter or ChatTarget.Ship when recipient == me => DirectorSubtitle.ForThePlayer,
        ChatTarget.Wing or ChatTarget.Group or ChatTarget.GroupNoEcho => DirectorSubtitle.ForOwnGroup,
        _ => ownSide ? DirectorSubtitle.FromOwnSide : DirectorSubtitle.ForAll,
    };
}
