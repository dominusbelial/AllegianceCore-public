using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.QuickChat;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

// CH1 — the original's own panes and pop-ups in the Classic HUD: what they show, where they stand and what a click on them does. The panes are
// laid out in Rendering/Native*Pane.cs. The keys, the models and what goes over the wire are those of the port's panes. Modern, Jet, the
// player's own skins and VR never come here.
public sealed partial class Game1
{
    private NativePanePainter? _nativePanes;
    // Of the frame that is on the screen: where the panes are, and what a click does, in the HUD's pixels.
    private readonly List<Rectangle> _paneAreas = [];
    private readonly List<(Rectangle Box, Action Do)> _paneClicks = [];
    private readonly List<(Rectangle Box, NativeListWindow List)> _paneWheels = [];
    private readonly NativeListWindow _teleportList = new(), _investList = new(), _teamList = new(), _resultList = new(), _keyList = new(), _creditsList = new(), _pingList = new();
    private int _creditsKeys;
    private short? _teamShown;       // the team the pane shows, and the selected pilot it was last moved for
    private int _teamSelection = -1;
    private int _pingPageShown;
    private bool _paneMouseDown;
    private int _paneWheel;

    private NativePanePainter? NativePanes => HudInk.NativePlaces && _nativeFonts is { } fonts
        ? _nativePanes ??= new NativePanePainter(_spriteBatch, _whitePixel, fonts, _assets) : null;

    /// <summary>A pane of the original is on the screen: the port's touch bands of the same pane are off.</summary>
    private bool NativePaneShown { get; set; }

    /// <summary>loadout.cpp:270-272. A plain rock is named "asteroid" (asteroidigc.cpp:128), so the original says "no asteroid asteroid
    /// available"; the port says the word once.</summary>
    internal static string NoAsteroid(short ability) =>
        NativeAsteroidTypes.GetTypeDefaults(NativeAsteroidTypes.ResolveTypeIndex(ability)).Name is var rock and not "asteroid"
            ? $"no {rock} asteroid available" : "no asteroid available";

    private NativePane OpenNativePane(int width, int height, NativePlace place)
    {
        var mouse = ReadRawMouse();
        return new(width, height, IsMouseVisible ? place.In(mouse.X, mouse.Y - PageOrigin) : null, mouse.LeftButton == ButtonState.Pressed);
    }

    private void ShowNativePane(NativePanePainter painter, NativePane pane, NativePlace place)
    {
        painter.Draw(pane, place);
        NativePaneShown = true;
        Rectangle OnScreen(Rectangle box) { box = place.Out(box); box.Y += PageOrigin; return box; }
        _paneAreas.Add(OnScreen(new Rectangle(0, 0, pane.Width, pane.Height)));
        foreach (var hit in pane.Hits) _paneClicks.Add((OnScreen(hit.Box), hit.Do));
        foreach (var (box, list) in pane.Wheels) _paneWheels.Add((OnScreen(box), list));
    }

    /// <summary>Before anything is drawn.</summary>
    private void ForgetNativePanes()
    {
        NativePaneShown = false;
        _paneAreas.Clear();
        _paneClicks.Clear();
        _paneWheels.Clear();
    }

    /// <summary>One frame of the mouse and of taps on the panes that are on the screen.</summary>
    private void StepNativePanes(bool focused)
    {
        var mouse = ReadRawMouse();
        bool down = mouse.LeftButton == ButtonState.Pressed, press = down && !_paneMouseDown;
        int turned = Math.Sign(_paneWheel - mouse.ScrollWheelValue);
        (_paneMouseDown, _paneWheel) = (down, mouse.ScrollWheelValue);
        if (!focused || !NativePaneShown) return;
        if (IsMouseVisible)
        {
            if (turned != 0)
                foreach (var (box, list) in _paneWheels) if (box.Contains(mouse.Position)) list.Scroll(turned);
            if (press && ClickNativePane(mouse.Position)) return;
        }
        if (!TouchAvailable()) return;
        foreach (var (x, y) in TouchReleasedPointsNow()) if (ClickNativePane(new Point((int)x, (int)y))) return;
    }

    private bool ClickNativePane(Point at)
    {
        // The last one drawn is on top.
        for (int i = _paneClicks.Count - 1; i >= 0; i--)
            if (_paneClicks[i].Box.Contains(at))
            {
                var act = _paneClicks[i].Do;
                UiSounds?.PlayMapClick();
                act();
                return true;
            }
        return false;
    }

    /// <summary>What everybody else sees of the mouse: over a pane its buttons and its wheel belong to the pane.</summary>
    private MouseState WithoutPaneClick(MouseState mouse)
    {
        if (!NativePaneShown || !IsMouseVisible) return mouse;
        foreach (var area in _paneAreas)
            if (area.Contains(mouse.Position))
                return new MouseState(mouse.X, mouse.Y, mouse.ScrollWheelValue, ButtonState.Released, ButtonState.Released, ButtonState.Released,
                    ButtonState.Released, ButtonState.Released, mouse.HorizontalScrollWheelValue);
        return mouse;
    }

    // ── the Escape menu and the quick chat menu ─────────────────────────────

    /// <summary>The entries of the Escape menu in the original's order and groups (WinTrek.cpp:4119-4227). The numbers are the port's; what the
    /// original's menu did not have stands in the group it belongs to.</summary>
    private List<(string Text, string Key, int Item)> NativeMenuRows()
    {
        var items = CurrentMainMenuItems;
        var rows = new List<(string, string, int)>
        {
            ("Allegiance " + InstalledClientVersion, "", -1),
            ("Resume", KeyOf("MainMenu").Label, 0),
            ("", "", -1), ("HELP", "", -1), (NativeMenuPane.Line, "", -1),
            ("Manual & Quick Reference", "", 1), ("Credits & Licences", "", 3),
            ("", "", -1), ("OPTIONS", "", -1), (NativeMenuPane.Line, "", -1),
            ("Graphics, Game & Sound", "", 6), ("Controls", "", 2),
        };
        if (_state == ClientState.Flying)
            rows.AddRange([("", "", -1), ("INFORMATION", "", -1), (NativeMenuPane.Line, "", -1), ("Game Details", "", 4)]);
        if (items.Length > 7)
        {
            rows.AddRange([("", "", -1), (_skirmish?.Options.HostLan == true ? "LAN GAME" : "SKIRMISH", "", -1), (NativeMenuPane.Line, "", -1)]);
            for (int i = 7; i < items.Length; i++) rows.Add((items[i], "", i));
        }
        rows.AddRange([("", "", -1), ("QUIT", "", -1), (NativeMenuPane.Line, "", -1), ("Allegiance", "", 5)]);
        return rows;
    }

    /// <summary>One step up or down: in the order that is on the screen.</summary>
    private void MoveMainMenuCursor(int by)
    {
        if (NativePanes is null)
        {
            _mainMenuCursor = (_mainMenuCursor + CurrentMainMenuItems.Length + by) % CurrentMainMenuItems.Length;
            return;
        }
        var order = NativeMenuRows().Where(r => r.Item >= 0).Select(r => r.Item).ToList();
        _mainMenuCursor = order[(Math.Max(0, order.IndexOf(_mainMenuCursor)) + order.Count + by) % order.Count];
    }

    private bool DrawNativeMainMenu()
    {
        if (NativePanes is not { } painter) return false;
        var rows = NativeMenuRows().Select(r => new NativeMenuPane.Row(r.Text, r.Key, false, r.Item >= 0 && r.Item == _mainMenuCursor,
            r.Item < 0 ? null : () => { _mainMenuCursor = r.Item; OpenMainMenuItem(Keyboard.GetState()); })).ToList();
        ShowNativeMenu(painter, rows, fromBelow: false);
        return true;
    }

    private bool DrawNativeQuickChat(QuickChatMenu menu)
    {
        if (NativePanes is not { } painter) return false;
        var rows = menu.Choices.Select(c => new NativeMenuPane.Row(c.Label.Trim(), c.Key.ToString(), c.Submenu is not null, false, () =>
        {
            if (c.Submenu is { } sub) DescendQuickChat(sub);
            else if (c.Send is { } send) SendQuickChatLeaf(send);
        })).ToList();
        ShowNativeMenu(painter, rows, fromBelow: true);
        return true;
    }

    private void ShowNativeMenu(NativePanePainter painter, IReadOnlyList<NativeMenuPane.Row> rows, bool fromBelow)
    {
        var vp = HudViewport;
        var font = _nativeFonts!.Get(NativeFont.SmallFont, 1f);
        var (w, h) = NativeMenuPane.Size(rows, text => font.Font.MeasureString(text).X * font.Scale);
        float s = MathF.Min(InventoryPaneLayout.Scale(vp.Height), (vp.Height - 20f) / h);
        var place = new NativePlace(s, NativeMenuPane.Edge * s, fromBelow ? vp.Height - (NativeMenuPane.Edge + h) * s : NativeMenuPane.Edge * s);
        var pane = OpenNativePane(w, h, place);
        NativeMenuPane.Build(pane, rows);
        ShowNativePane(painter, pane, place);
    }

    // ── teleport ────────────────────────────────────────────────────────────

    private bool DrawNativeTeleport(TeleportPaneModel model)
    {
        if (NativePanes is not { } painter || !painter.Has(NativeTeleportPane.Back)) return false;
        var rows = new List<NativeTeleportPane.Row>();
        lock (_session.Gate)
        {
            var world = _session.World;
            var own = world.MyShipId is { } me && world.Ships.TryGetValue(me, out var mine) ? mine : null;
            string Sector(short id) => world.Clusters.TryGetValue(id, out var cluster) ? cluster.Name : TeamPaneLayout.UnknownSector;
            foreach (var ship in model.Ships)
            {
                world.Ships.TryGetValue(ship.Id, out var there);
                int manned = world.Ships.Values.Count(s => s.ParentId == ship.Id && s.BoardTurretId is >= 0 and not ShipEntity.BoardTurretObserver);
                rows.Add(new(there?.CharacterName ?? ship.Name, ship.Name,
                    there is null ? TeamPaneLayout.UnknownSector : TeamPaneLayout.SectorNameOf(world, there),
                    $"{manned}/{ship.TurretSlots}", own?.ParentId == ship.Id));
            }
            foreach (var station in model.Stations)
                rows.Add(new(station.Name, "", world.Stations.TryGetValue(station.Id, out var at) ? Sector(at.ClusterId) : "", "",
                    own?.StationId == station.Id));
        }
        var vp = HudViewport;
        var place = NativeTeleportPane.Place(vp.Width, vp.Height);
        var pane = OpenNativePane(NativeTeleportPane.Width, NativeTeleportPane.Height, place);
        NativeTeleportPane.Build(pane, rows, model.Cursor, _teleportList, i => model.MoveCursor(i - model.Cursor), () =>
        {
            if (!_launchSent && _session.World.MyShipId is { } me && _session.World.Ships.TryGetValue(me, out var ship)) ActivateTeleport(model, ship);
        }, () => _teleportActive = false);
        ShowNativePane(painter, pane, place);
        return true;
    }

    // ── investments ─────────────────────────────────────────────────────────

    private bool DrawNativeInvestments(InvestmentPaneModel model)
    {
        if (NativePanes is not { } painter || !painter.Has(NativeInvestmentPane.Back)) return false;
        var items = model.Items;
        int cursor = items.Count == 0 ? -1 : Math.Clamp(model.Cursor, 0, items.Count - 1);
        var vp = HudViewport;
        var place = NativeInvestmentPane.Place(vp.Width, vp.Height);
        var pane = OpenNativePane(NativeInvestmentPane.Width, NativeInvestmentPane.Height, place);
        // Several actions in one frame go by the same live model the keys use (HandleInvestmentScreen).
        var act = new NativeInvestmentPane.Actions(
            Tab: group => { model.SelectGroup(group); (_investGroup, _investCursor) = (group, 0); },
            Choose: row => _investCursor = row,
            Invest: () => InvestIn(BuildInvestmentModel()),
            ShowAll: () => _investShowAll = !_investShowAll,
            ShowComplete: () => _investHideCompleted = !_investHideCompleted,
            Close: () => _investActive = false);
        string line = !model.MissionInProgress || !model.HasSide ? "Investment is closed: the mission has not started" : _fundingStatus;
        NativeInvestmentPane.Build(pane, InvestmentItems(model, items), cursor, _investList, model.SelectedGroup ?? 0,
            group => model.Groups.Contains(group) && model.GroupEnabled(group),
            model.Current is { } b ? new(b.Name, b.Price, (uint)Math.Max(0, b.TimeToBuildSec), b.Description) : null,
            model.Current is { } wanted && model.CanInvest(wanted), model.ShowAll, !model.HideCompleted,
            _frameMoney is { } money ? "$ " + money : "", line, act);
        ShowNativePane(painter, pane, place);
        return true;
    }

    private List<NativeInvestmentPane.Item> InvestmentItems(InvestmentPaneModel model, IReadOnlyList<InvestmentBucket> items)
    {
        var result = new List<NativeInvestmentPane.Item>(items.Count);
        if (_shopCatalog?.Core is not { } core) return result;
        var world = _session.World;
        var stations = new List<DataStationTypeIGC>();
        var builders = new Dictionary<short, bool>();   // station type -> on its way to a rock
        var techs = TechTreeBitMask.Empty;
        lock (_session.Gate)
        {
            if (world.MySideId is { } side)
            {
                techs = world.DevelopmentTechsFor(side) ?? techs;
                foreach (var s in world.Stations.Values)
                    if (s.SideId == side && core.StationTypes.TryGetValue(s.StationTypeId, out var type)) stations.Add(type);
                foreach (var unit in world.ResearchProduction.Values)
                    if (unit.SideId == side && unit.StationTypeId >= 0 && world.IsResearchProductionAlive(unit.ShipId))
                        builders[unit.StationTypeId] = world.AcceptedCommandText(unit.ShipId).Length > 0;
            }
        }
        foreach (var type in stations) techs = techs.Or(TechTreeBitMask.FromBytes(type.TtbmEffects));
        var defs = _investDefs ?? [];
        var before = InvestmentTechGates.Predecessors(core.Developments, defs);
        var byId = defs.ToDictionary(d => d.Id);
        foreach (var b in items)
        {
            int paid = model.PercentBought(b);
            // loadout.cpp:281-287: what is still missing, once something is paid.
            string price = "$ " + (paid is > 0 and < 100 ? model.RemainingMoney(b) : b.Price), name = b.Name, status = "", art = "";
            switch (b.ItemType)
            {
                case BucketItemType.BitStationType when core.StationTypes.TryGetValue(b.StationTypeId, out var type):
                    art = type.ModelName;
                    name = $"Build {b.Name} ({stations.Count(s => s.ClassId == type.ClassId)})";
                    // GetBuildingStatusText, loadout.cpp:242-275.
                    status = paid >= 100 ? "Preparing builder ..."
                        : builders.TryGetValue(b.StationTypeId, out bool sent) ? sent ? "Constructor en route ..." : "Constructor waiting ..."
                        : model.HasBuildSpot(b) ? "" : NoAsteroid(type.AabmBuild);
                    break;
                case BucketItemType.BitDroneType when core.DroneTypes.TryGetValue(b.DroneTypeId, out var drone):
                    art = drone.ModelName;
                    int count = model.DronesOf(b);
                    if (count >= model.MaxDronesPerTeam) status = $"At maximum {b.Name}s";
                    name = $"Build {b.Name} ({count}/{model.MaxDronesPerTeam})";
                    break;
                case BucketItemType.BitDevelopment when core.Developments.TryGetValue(b.DevelopmentId, out var development):
                    art = development.ModelName;
                    break;
            }
            bool canBuy = model.CanBuy(b);
            long total = model.TimeToBuildMs(b), left = model.RemainingTimeMs(b) / 1000;
            int built = model.Completed(b) ? 100 : total > 0 ? (int)(100 * model.TimeMsOf(b) / total) : 0;
            result.Add(new(art, name, price, paid, built, canBuy, status, built is > 0 and < 100 ? $"{left / 60}m:{left % 60:00}s" : "",
                canBuy ? [] : NativeInvestmentPane.Missing(core, b, techs, defs, model.Completed,
                    other => !before.TryGetValue(other.Id, out short first) || !byId.TryGetValue(first, out var previous) || model.Completed(previous))
                    .Select(m => m.Name).ToList()));
        }
        return result;
    }

    // ── the team pane ───────────────────────────────────────────────────────

    private bool DrawNativeTeam()
    {
        bool small = _consolePanes.Team == TeamConsoleSize.Mini;
        if (NativePanes is not { } painter || !painter.Has(small ? NativeTeamPane.SmallBack : NativeTeamPane.LargeBack)) return false;
        var sides = new List<NativeTeamPane.Side>();
        var pilots = new List<NativeTeamPane.Pilot>();
        var rows = new List<int>();   // a line of the pane -> its place in the roster the keys walk
        int selection = _teamPaneControls.Selection, cursor = -1;
        string? ballot;
        bool leader, money, other;
        lock (_session.Gate)
        {
            var world = _session.World;
            var roster = _teamPaneControls.BuildRoster(world, HullNameForSort);
            var scores = TeamPaneLayout.Entries(world);
            // The keys walk through all teams: the pane turns to the team of the pilot they reach.
            if (selection != _teamSelection && selection >= 0 && selection < roster.Count) _teamShown = roster[selection].SideId;
            _teamSelection = selection;
            foreach (short id in roster.Select(r => r.SideId).Concat(world.SideRoster?.Sides.Select(s => s.SideId) ?? []).Distinct().Order())
            {
                var info = world.SideRoster?.Sides.FirstOrDefault(s => s.SideId == id);
                string name = world.SideNameOverride(id) is { Length: > 0 } own ? own : info?.Name is { Length: > 0 } given ? given : $"Side {id}";
                if (world.SideSquadName(id) is { Length: > 0 } squad) name += $" [{squad}]";
                if (!world.IsSideActive(id)) name += " (destroyed)";
                var members = scores.Where(e => e.SideId == id).ToList();
                var people = members.Where(e => world.Ships.Values.FirstOrDefault(s => s.SideId == id && s.CharacterName == e.CharacterName)?.Player
                    is not { IsHuman: false }).ToList();
                // Number of people and the sum of their ranks, teampane.cpp:295-310, :406-412.
                string civ = info is not null && _shopCatalog?.Core?.Civilizations.TryGetValue(info.Value.CivId, out var c) == true
                    ? $"icon{c.IconName.ToLowerInvariant()}bmp" : "";
                sides.Add(new(id, name, $"{people.Count}|{people.Sum(e => e.Rank)}", civ));
            }
            _teamShown ??= world.MySideId;
            for (int i = 0; i < roster.Count; i++)
            {
                var row = roster[i];
                if (row.SideId != _teamShown) continue;
                if (i == selection) cursor = pilots.Count;
                rows.Add(i);
                pilots.Add(NativePilot(world, row, scores.FirstOrDefault(e => e.SideId == row.SideId && e.CharacterName == row.Name)));
            }
            other = cursor >= 0 && roster[selection].ShipId != world.MyShipId;
            ballot = world.IsTeamLeader ? world.ActiveBallot?.BallotText : null;
            leader = world.IsTeamLeader;
            money = (world.MyMoney ?? 0) > 0;
        }
        int shown = Math.Max(0, sides.FindIndex(s => s.Id == _teamShown));
        var act = new NativeTeamPane.Actions(
            Tab: i => { if (i < sides.Count) _teamShown = sides[i].Id; },
            Choose: i => { _teamPaneControls.Select(rows[i]); _teamSelection = rows[i]; },
            Sort: _teamPaneControls.SortBy,
            Press: _teamPaneControls.Click,
            Wing: NextOwnWing,
            Resize: () => _consolePanes = _consolePanes with { Team = small ? TeamConsoleSize.Expanded : TeamConsoleSize.Mini },
            Close: () => { _teamPaneVisible = false; _consolePanes = _consolePanes with { Team = TeamConsoleSize.Hidden }; });
        other = other && !pilots[cursor].Asks;
        string foot = ballot is { Length: > 0 } ? "Vote: " + ballot
            : small ? $"{KeyOf("TeamPaneNextPilot").Label} next   {KeyOf("TeamPane").Label} close"
            : $"{KeyOf("TeamPaneNextPilot").Label} next pilot   {KeyOf("TeamPaneSort").Label} order   {KeyOf("InvestDonate").Label} $100   {KeyOf("InvestDonateLarge").Label} $500   "
                + $"{KeyOf("InvestAutoDonate").Label} all   {KeyOf("TeamPaneAct").Label} take me to   {KeyOf("TeamPane").Label} close   {_moderation.Notice}";
        var vp = HudViewport;
        var place = NativeTeamPane.Place(small, vp.Width, vp.Height);
        var pane = OpenNativePane(small ? NativeTeamPane.SmallWidth : NativeTeamPane.LargeWidth,
            (small ? NativeTeamPane.SmallHeight : NativeTeamPane.LargeHeight) + NativeTeamPane.Foot, place);
        if (small) NativeTeamPane.Small(pane, sides, shown, pilots, cursor, _teamList, _teamPaneControls.SortKey, foot, act);
        else NativeTeamPane.Large(pane, sides, shown, pilots, cursor, _teamList, _teamPaneControls.SortKey, other && money, leader, foot, act);
        ShowNativePane(painter, pane, place);
        return true;
    }

    private NativeTeamPane.Pilot NativePilot(ClientWorld world, Flight.TeamPaneControls.RosterRow row, ScoreRosterEntry score)
    {
        var ship = row.ShipId >= 0 && world.Ships.TryGetValue(row.ShipId, out var there) ? there : null;
        if (row.IsJoinRequest || ship is null)
            return new(row.Name, "", score.Kills, score.Deaths, row.IsJoinRequest ? "asks to join" : TeamPaneLayout.UnknownSector, "", "", null, null, false, false, row.IsJoinRequest);
        bool human = ship.Player is not { IsHuman: false }, own = ship.SideId == world.MySideId;
        bool docked = ship.StatusSectorKnown && ship.StationId != -1;
        string sector = ship.IsDead ? "DEAD" : TeamPaneLayout.SectorNameOf(world, ship);
        // teampane.cpp:1888-1899.
        if (ship.ParentId >= 0 && world.Ships.TryGetValue(ship.ParentId, out var carrier)) sector = "aboard " + carrier.CharacterName;
        if (world.Roster.ReadyByShipId.TryGetValue(ship.ShipId, out bool ready) && !ready) sector += " (AFK)";
        // teampane.cpp:1909-1943.
        string hull = ship.ParentId >= 0 ? ship.BoardTurretId == ShipEntity.BoardTurretObserver ? "iconobserverbmp" : "iconturretbmp"
            : _shopCatalog?.Core?.HullTypes.TryGetValue(ship.HullId, out var type) == true && type.IconName.Length > 0 ? type.IconName + "bmp" : "unknownshipbmp";
        short order = ship.ShipId == world.MyShipId ? world.MyAcceptedCommand?.CommandId ?? OrderChange.CidNone : ship.AcceptedCommandId;
        return new(row.Name, human ? $"{score.Rank,2}" : "", score.Kills, score.Deaths, sector, hull,
            own && ship.WingId >= 0 ? WingNames.For(ship.WingId) : "", human && own ? (ship.Player?.Money ?? 0).ToString() : null,
            RadarCommandIcons.ArtStem(order, accepted: true), docked, world.TeamLeaderShipIdFor(ship.SideId) == ship.ShipId, false);
    }

    /// <summary>The wing button: the original's list of wings (teampane.cpp, OnWingCombo) is one step at a time here.</summary>
    private void NextOwnWing()
    {
        lock (_session.Gate)
            if (_session.World.MyShipId is { } me && _session.World.Ships.TryGetValue(me, out var own))
                _session.SendWingId(me, (short)((Math.Max((short)-1, own.WingId) + 1) % SetWingId.WidMax));
    }

    // ── the end of a match ──────────────────────────────────────────────────

    private bool DrawNativeGameOver(GameOverPanelInfo info, GameOverScreenRenderer.Tables tables, bool ejects)
    {
        if (NativePanes is not { } painter || !painter.Has(NativeGameOverPane.Back)) return false;
        var chat = new List<NativeGameOverPane.Chat>();
        lock (_session.Gate)
        {
            var world = _session.World;
            for (int i = world.Events.Chats.Count - 1; i >= 0 && chat.Count < 6; i--)
            {
                var line = world.Events.Chats[i];
                if (string.IsNullOrWhiteSpace(line.Message) || !ChatLinePassesPaneFilter(world, line)) continue;
                var from = line.SidSender >= 0 ? world.Ships.GetValueOrDefault(line.SidSender) : null;
                var ink = from is not null && world.TryGetSideColor(from.SideId, out var r, out var g, out var b) ? new Color(r * 0.85f, g * 0.85f, b * 0.85f) : Color.White;
                chat.Insert(0, new(ScoreboardLayout.AsciiSafe(string.IsNullOrEmpty(from?.CharacterName) ? line.Message : $"{from.CharacterName}: {line.Message}"), ink));
            }
        }
        var vp = HudViewport;
        var place = NativePlace.Screen(vp.Width, vp.Height);
        var pane = OpenNativePane(NativeGameOverPane.Width, NativeGameOverPane.Height, place);
        _gameOverScreenRenderer.LastBackButtonRect = _gameOverScreenRenderer.LastNewMatchButtonRect = Rectangle.Empty;   // this pane has its own buttons
        // The wheel and the page keys move this list already (ScrollGameOverList).
        _resultList.Show(_gameOverScreenRenderer.PlayerListFirst);
        NativeGameOverPane.Build(pane, info, tables, ejects, _frame.Countdown, chat, _resultList,
            column => _gameOverPlayerSort = GameOverTablesLayout.ClickPlayerColumn(_gameOverPlayerSort, column),
            column => _gameOverSideSort = GameOverTablesLayout.ClickSideColumn(_gameOverSideSort, column),
            HandleGameOverBack, KeyOf("GameOverBack").Label, _gameOverScreenRenderer.OfferNewMatch ? AskForNewMatch : null);
        pane.Wheels.Clear();
        (_gameOverScreenRenderer.PlayerListFirst, _gameOverScreenRenderer.PlayerListVisible) = (_resultList.First, _resultList.Visible);
        _spriteBatch.Begin();
        _spriteBatch.Draw(_whitePixel, new Rectangle(0, 0, vp.Width, vp.Height), Color.Black);
        _spriteBatch.End();
        ShowNativePane(painter, pane, place);
        if (_perfPanelShown && _perfPanel is { } perf) _gameOverScreenRenderer.DrawPerfBeside(vp, place.Out(new Rectangle(0, 0, pane.Width, pane.Height)), perf);
        return true;
    }

    // ── the keys ────────────────────────────────────────────────────────────

    private bool DrawNativeInputMap()
    {
        if (NativePanes is not { } painter || !painter.Has(NativeInputMapPane.Back)) return false;
        var bind = _keyBindController;
        var rows = new List<NativeInputMapPane.Row>(bind.Actions.Count + 16);
        int cursor = -1;
        string group = "";
        for (int i = 0; i < bind.Actions.Count; i++)
        {
            string action = bind.Actions[i];
            var what = bind.DefinitionOf(action);
            if (what.Category != group) rows.Add(new(group = what.Category, "", -1));
            if (i == bind.SelectedIndex) cursor = rows.Count;
            int note = what.Description.IndexOf(" [TK_", StringComparison.Ordinal);
            rows.Add(new(note > 0 ? what.Description[..note] : what.Description, bind.Map.LabelOf(action), i));
        }
        var act = new NativeInputMapPane.Actions(
            Choose: i => { if (i == bind.SelectedIndex) bind.SelectCurrent(); else while (bind.SelectedIndex != i && bind.Phase == KeyBindPhase.Browse) if (bind.SelectedIndex < i) bind.MoveDown(); else bind.MoveUp(); },
            Ok: () => { if (bind.Phase != KeyBindPhase.Browse) return; bind.Commit(); _keyBindVisible = false; },
            Cancel: () => { bind.Cancel(); if (bind.Phase == KeyBindPhase.Closed) _keyBindVisible = false; },
            Restore: () => { if (bind.Phase == KeyBindPhase.ConfirmReset) bind.Answer(true); else bind.RequestReset(); });
        string message = bind.Phase switch
        {
            KeyBindPhase.Capture => $"Press the new key for {bind.CapturingAction}",
            KeyBindPhase.Browse when bind.Message.Length == 0 => "Choose a command and press Enter to change its key",
            _ => bind.Message,
        };
        var vp = HudViewport;
        var place = NativePlace.Middle(NativeInputMapPane.Width, NativeInputMapPane.Height, vp.Width, vp.Height);
        var pane = OpenNativePane(NativeInputMapPane.Width, NativeInputMapPane.Height, place);
        NativeInputMapPane.Build(pane, rows, cursor, _keyList, message, $"Keys: {bind.LayoutName}    {JoystickLine}",
            "Enter change   Space OK   Esc cancel   R restore all   P other layout", act);
        ShowNativePane(painter, pane, place);
        return true;
    }

    // ── credits ─────────────────────────────────────────────────────────────

    private bool DrawNativeCredits()
    {
        if (NativePanes is not { } painter || !painter.Has(NativeCreditsPane.Back)) return false;
        int keys = (int)(_creditsOverlayRenderer.Scrolled / 21f);
        var lines = _creditsOverlayRenderer.Text;
        var vp = HudViewport;
        var place = NativePlace.Middle(NativeCreditsPane.Width, NativeCreditsPane.Height, vp.Width, vp.Height);
        var pane = OpenNativePane(NativeCreditsPane.Width, NativeCreditsPane.Height, place);
        _creditsList.Scroll(keys - _creditsKeys);
        _creditsKeys = keys;
        NativeCreditsPane.Build(pane, lines, _creditsList, () => _creditsVisible = false);
        ShowNativePane(painter, pane, place);
        return true;
    }

    // ── the briefing ────────────────────────────────────────────────────────

    private bool DrawNativeBriefing(string title, string objective, string body, int? seconds)
    {
        if (NativePanes is not { } painter || !painter.Has(NativeBriefingPane.Back)) return false;
        const string tipMark = "\n\nTip: ";
        int at = body.LastIndexOf(tipMark, StringComparison.Ordinal);
        string tip = at >= 0 ? body[(at + tipMark.Length)..] : "";
        if (at >= 0) body = body[..at];
        var sectors = new List<NativeBriefingPane.Sector>();
        var ways = new List<(int, int)>();
        string team = "", civ = "";
        lock (_session.Gate)
        {
            var world = _session.World;
            var index = new Dictionary<short, int>();
            var homes = world.Stations.Values.Where(s => s.SideId == world.MySideId).Select(s => s.ClusterId).ToHashSet();
            foreach (var (id, sector) in world.Clusters)
            {
                index[id] = sectors.Count;
                sectors.Add(new(sector.ScreenX, sector.ScreenY, homes.Contains(id)));
            }
            foreach (var warp in world.Warps.Values)
                if (warp.WarpId < warp.DestinationId && world.Warps.TryGetValue(warp.DestinationId, out var other)
                    && index.TryGetValue(warp.ClusterId, out int a) && index.TryGetValue(other.ClusterId, out int b)) ways.Add((a, b));
            if (world.MySideId is { } side)
            {
                team = NativeTeamPane.Icon(side);
                if (world.SideRoster?.Sides.FirstOrDefault(s => s.SideId == side) is { } mine
                    && _shopCatalog?.Core?.Civilizations.TryGetValue(mine.CivId, out var c) == true) civ = $"icon{c.IconName.ToLowerInvariant()}bmp";
            }
        }
        var vp = HudViewport;
        var place = NativePlace.Middle(NativeBriefingPane.Width, NativeBriefingPane.Height, vp.Width, vp.Height);
        var pane = OpenNativePane(NativeBriefingPane.Width, NativeBriefingPane.Height, place);
        NativeBriefingPane.Build(pane, title, objective, body.Replace("\\n", "\n"), tip, seconds, team, civ, sectors, ways, "Enter or Esc: close", DismissBriefing);
        ShowNativePane(painter, pane, place);
        return true;
    }

    // ── the message box ─────────────────────────────────────────────────────

    private bool DrawNativeMessage(string text, string keys, Action? ok = null, Action? cancel = null)
    {
        if (NativePanes is not { } painter || !painter.Has(NativeMessagePane.Back)) return false;
        var vp = HudViewport;
        var place = NativePlace.Middle(NativeMessagePane.Width, NativeMessagePane.Height, vp.Width, vp.Height);
        var pane = OpenNativePane(NativeMessagePane.Width, NativeMessagePane.Height, place);
        NativeMessagePane.Build(pane, text, keys, ok, cancel);
        ShowNativePane(painter, pane, place);
        return true;
    }

    private bool DrawNativeQuit()
    {
        void Answer(bool yes) { if (_trainingQuitConfirm) ConfirmTrainingQuit(yes); else ConfirmHangarQuit(yes); }
        return DrawNativeMessage(_trainingQuitConfirm ? "Quit the current training mission?" : "Quit the current mission?",
            $"{KeyOf("MenuConfirm").Label} confirm    {KeyOf("MainMenu").Label} cancel", () => Answer(true), () => Answer(false));
    }

    // ── the game state and the players' connections ─────────────────────────

    private bool DrawNativeGameState()
    {
        if (NativePanes is not { } painter || !painter.Has(NativeGameStatePane.Head)) return false;
        IReadOnlyList<NativeGameStatePane.Tile> tiles;
        string clock;
        lock (_session.Gate)
        {
            var world = _session.World;
            var scores = TeamPaneLayout.Entries(world);
            Color Ink(short side) => world.TryGetSideColor(side, out float r, out float g, out float b) ? new Color(r, g, b) : Color.White;
            var sides = new List<NativeGameStatePane.Entry>();
            foreach (short id in (world.SideRoster?.Sides.Select(s => s.SideId) ?? scores.Select(e => e.SideId)).Distinct().Order())
            {
                if (id < 0) continue;
                string name = world.SideNameOverride(id) is { Length: > 0 } own ? own
                    : world.SideRoster?.Sides.Where(s => s.SideId == id).Select(s => s.Name).FirstOrDefault() is { Length: > 0 } given ? given : $"Side {id}";
                if (!world.IsSideActive(id)) name += " (destroyed)";
                world.SideGameStates.TryGetValue(id, out var state);
                var members = scores.Where(e => e.SideId == id).ToList();
                sides.Add(new(name, Ink(id), id == world.MySideId, state.Conquest, state.Territory, state.Artifacts, state.Flags,
                    members.Sum(e => e.Kills), members.Sum(e => e.Ejections), members.Sum(e => e.Deaths)));
            }
            string? me = world.MyShipId is { } ship && world.Ships.TryGetValue(ship, out var mine) ? mine.CharacterName : null;
            var pilots = scores.Select(e => new NativeGameStatePane.Entry(e.CharacterName, Ink(e.SideId), e.CharacterName == me && e.SideId == world.MySideId,
                0, 0, 0, 0, e.Kills, e.Ejections, e.Deaths)).ToList();
            tiles = NativeGameStatePane.Tiles(world.Mission?.Params, sides, pilots, world.Clusters.Count);
            clock = "Game Starting";
            if (world.Mission is { } mission && world.MissionElapsedSeconds() is { } elapsed)
            {
                int seconds = MissionClock.DisplaySeconds(mission.GameLengthSeconds, elapsed);
                clock = $"{(MissionClock.IsCountdownGame(mission.GameLengthSeconds) ? "Time Remaining" : "Time Elapsed")}: {seconds / 60}:{seconds % 60:D2}";
            }
        }
        var vp = HudViewport;
        int height = NativeGameStatePane.Height(tiles);
        var place = NativeGameStatePane.Place(height, vp.Width, vp.Height);
        var pane = OpenNativePane(NativeGameStatePane.Width, height, place);
        NativeGameStatePane.Build(pane, tiles, clock, t => painter.Width(t), () => _consolePanes = _consolePanes with { GameState = false });
        ShowNativePane(painter, pane, place);
        return true;
    }

    private bool DrawNativePings()
    {
        if (NativePanes is not { } painter || !painter.Has(NativeMessagePane.Back)) return false;
        string[] lines;
        lock (_session.Gate) lines = [.. _session.World.PlayerPingLines];
        var vp = HudViewport;
        var place = NativePlace.Middle(NativeMessagePane.Width, NativeMessagePane.Height, vp.Width, vp.Height);
        var pane = OpenNativePane(NativeMessagePane.Width, NativeMessagePane.Height, place);
        // The keys turn pages of the port's length.
        int first = _playerPingsPage * PlayerPingsPageSize;
        if (first != _pingPageShown) { _pingPageShown = first; _pingList.Show(first); }
        NativeMessagePane.Page(pane, "Connection Info of Players", lines, _pingList,
            $"{KeyOf("MenuUp").Label}/{KeyOf("MenuDown").Label} page" + (KeyOf("PlayerPings").Label is { Length: > 0 } key ? $"    {key} close" : ""), () => _playerPingsVisible = false);
        ShowNativePane(painter, pane, place);
        return true;
    }
}
