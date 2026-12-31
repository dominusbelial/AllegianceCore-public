using System;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>FA1 — the desktop side of <c>visuals.factionArt.look</c>. <c>off</c> runs none of it. Which picture a team has is native's
/// rule (<see cref="FactionArt"/>); the loadout and the lobby stay as they are, in front of it.</summary>
public sealed partial class Game1
{
    private FactionArtRenderer? _factionArt;
    private double _factionArtNextLook;
    private short _factionArtSide = ClientWorld.SideTeamLobby;
    private string _factionLobbyIcon = FactionArt.NoFaction, _factionLoadoutIcon = FactionArt.NoFaction;
    private Vector3 _factionLobbyTeam, _factionLoadoutTeam;

    /// <summary>The choice; Android, where nobody has measured it, keeps today's screens.</summary>
    private FactionArtLook ActiveFactionArtLook() => OperatingSystem.IsAndroid() ? FactionArtLook.Off : FactionArt.Of(_visuals);

    /// <summary>The team whose picture the lobby shows: the marked row while a team is being chosen, afterwards the player's own.</summary>
    private short FactionLobbySide(ClientWorld world)
        => _state == ClientState.SideSelect ? FactionArt.MarkedSide(world, _sideSelectIndex) : world.MySideId ?? ClientWorld.SideTeamLobby;

    /// <summary>Once a frame: reads the pictures of every team of the match before a screen needs them.</summary>
    private void UpdateFactionArt()
    {
        var look = ActiveFactionArtLook();
        if (look == FactionArtLook.Off || _state is not (ClientState.SideSelect or ClientState.ReadyCheck or ClientState.Flying))
        {
            if (_factionArt is null) return;
            _factionArt.Dispose(); _factionArt = null; _factionArtNextLook = 0;
            return;
        }
        _factionArt ??= new FactionArtRenderer(_spriteBatch, _whitePixel, _assets);
        var world = _session.World;
        lock (_session.Gate)
        {
            short side = FactionLobbySide(world);
            // Ten times a second is soon enough for a team that gets its first ship or another faction; the marked row counts at once.
            if (side != _factionArtSide || _nowSeconds >= _factionArtNextLook || _nowSeconds < _factionArtNextLook - 1)
            {
                _factionArtSide = side;
                _factionArtNextLook = _nowSeconds + 0.1;
                _factionLobbyIcon = FactionArt.LobbyIcon(world, side);
                _factionLobbyTeam = side >= 0 && world.TryGetSideColor(side, out float r, out float g, out float b) ? new(r, g, b) : Vector3.Zero;
                short own = world.MySideId ?? ClientWorld.SideTeamLobby;
                _factionLoadoutIcon = FactionArt.IconOf(world, own);
                _factionLoadoutTeam = own >= 0 && world.TryGetSideColor(own, out r, out g, out b) ? new(r, g, b) : Vector3.Zero;
                _factionArt.Prepare(look, _factionLobbyIcon);
                _factionArt.Prepare(look, _factionLoadoutIcon);
                if (_state != ClientState.Flying && world.SideRoster is { } roster)
                    foreach (var record in roster.Sides) _factionArt.Prepare(look, FactionArt.IconOf(world, record.SideId));
            }
        }
        _factionArt.Pump();
    }

    /// <summary>Behind the lobby's panel. False: the panel brings its own dark backdrop, as without this option.</summary>
    private bool DrawFactionLobby()
        => _factionArt is { } art && art.DrawLobby(ActiveFactionArtLook(), GraphicsDevice.Viewport, _factionLobbyIcon, _factionLobbyTeam, _nowSeconds);

    /// <summary>The lobby's panel over the picture. The Jet skin draws bare text on the dark backdrop, so there it gets the panel's own
    /// dark plate first.</summary>
    private void DrawLobbyPanel(in Rendering.Screens.ScreenPanelFrame frame)
    {
        if (ActiveScreen.Id == Rendering.Skins.HudSkinIds.Jet && !(frame.Fills.Count > 0 && frame.Fills[0].Id == "backdrop"))
        {
            var panel = frame.Panel;
            _spriteBatch.BeginPage(SpriteSortMode.Deferred, BlendState.AlphaBlend);
            _spriteBatch.Draw(_whitePixel, new Rectangle((int)panel.X - 3, (int)panel.Y - 3, (int)panel.Width + 6, (int)panel.Height + 6), HudInk.Of(new Color(5, 8, 13, 243)));
            _spriteBatch.End();
        }
        ActiveScreen.DrawPanel(frame);
    }

    /// <summary>Behind the ship and the panels of the loadout, right after the preview was cleared. The caller sets the states of the
    /// 3-D drawing after it.</summary>
    private void DrawFactionLoadout(Viewport window, TouchRect ship)
    {
        if (_factionArt is not { } art) return;
        var pane = GraphicsDevice.Viewport;
        GraphicsDevice.Viewport = window;
        try { art.DrawLoadout(ActiveFactionArtLook(), window, new Rectangle((int)ship.X, (int)ship.Y, (int)ship.Width, (int)ship.Height), _factionLoadoutIcon, _factionLoadoutTeam, _nowSeconds); }
        finally { GraphicsDevice.Viewport = pane; }
    }
}
