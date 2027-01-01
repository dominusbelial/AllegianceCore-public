using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

// P1124: these are the desktop builders and Classic console passes, compiled
// by both heads, preserving their output. Local selection/visibility comes from InfoOptions;
// all names, counters, orders and equipment come from the connected ClientWorld.
public sealed partial class Game1
{
    /// <summary>
    /// P295 — whether the local pilot is currently boarded as a gunner on a
    /// carrier's turret. Reuses the port's existing turret-boarding state
    /// (<see cref="Allegiance.ClientCore.State.ShipEntity.ParentId"/> ≠ NA/-1),
    /// the same state P109/P273 use to identify a boarded gunner; it is not
    /// re-derived here. Drives which modes the <c>V</c> camera cycle offers.
    /// </summary>
    private bool IsTurretGunner()
    {
        var world = _session.World;
        lock (_session.Gate)
        {
            if (world.MyShipId is not { } me) return false;
            if (!world.Ships.TryGetValue(me, out var own)) return false;
            return own.ParentId != -1;   // NA when not docked/turreted
        }
    }

    private readonly record struct FlightInfoOptions(bool Flying, bool Suppress,
        bool Spectating, int CargoMount, bool Booster,
        ExpandedPartData? InventorySelection, bool TurretFiring);

    private readonly record struct FlightHudInfoInputs(
        HudNotice[] Notices, string? Cargo, string? Parts, HudConsoleText ConsoleText,
        int? Clock, bool Countdown, HudInventoryPane? Inventory, bool InventoryVisible, float InventorySlide);

    private FlightHudInfoInputs CaptureHudInfo(HudInventoryPane? inventory) => new(
        BuildTipNotices(), BuildCargoHudText(), BuildFlightPartsHudText(), BuildConsoleText(),
        MissionClockSeconds(), _session.World.Mission is { } mission
            && MissionClock.IsCountdownGame(mission.GameLengthSeconds), inventory,
        _consolePanes.Inventory, _paneSlides.Progress(SlidingPane.Inventory, _nowSeconds));

    private readonly HudGameStateInputs _gameStateInputs = new();
    private HudConsoleText? _infoConsole;
    private string[] _infoOrdinary = [];
    private HudNotice[] _infoCritical = [], _infoNotices = [];
    private readonly List<HudNotice> _infoNoticeScratch = [];
    private readonly List<Flight.WeaponSlotDescriptor> _infoWeaponSlots = [];
    private readonly Dictionary<short, string> _infoWeaponNames = [];
    private ShopCatalog? _infoWeaponCatalog;
    private readonly List<Flight.WeaponStatusRow> _infoWeaponRows = [];
    private ExpandedPartData[] _infoCargoParts = [], _infoLoadoutParts = [], _infoInventoryCargo = [];
    private string? _infoCargoText, _infoPartsText;
    private bool _infoCargoBuilt, _infoPartsBuilt;
    private int _infoCargoMount;
    private (bool Group, int Mount, bool Booster, ExpandedPartData? Selection, int Fixed, ShopCatalog? Catalog) _infoPartsKey;
    private readonly List<ExpandedPartData> _infoInventory = [];

    private static bool SameItems<T>(IReadOnlyList<T> a, IReadOnlyList<T> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!EqualityComparer<T>.Default.Equals(a[i], b[i])) return false;
        return true;
    }

    /// <summary>
    /// P1040 — the shared mission clock in seconds (native <c>dt = time - timeStart</c>;
    /// a countdown game reports the remainder, otherwise the elapsed time, WinTrek.cpp:8128-8143)
    /// or null when the world has no mission/elapsed reading. Presentation only: Classic and
    /// Modern draw their own game-state pane from the same <see cref="MissionClock"/> rule.
    /// </summary>
    private int? MissionClockSeconds()
        => _session.World.Mission is { } mission && _session.World.MissionElapsedSeconds() is { } elapsed
            ? Rendering.MissionClock.DisplaySeconds(mission.GameLengthSeconds, elapsed)
            : null;


    /// <summary>P578/HUD-9 — flat tip view for the shared snapshot: the three
    /// retained ordinary slots plus the up-to-four critical slots (opacity 1;
    /// native has no fade — expiry alone clears criticals, console.cpp:913-931).</summary>
    private HudNotice[] BuildTipNotices()
    {
        _infoNoticeScratch.Clear();
        foreach (var text in _ordinaryTips)
            if (!string.IsNullOrEmpty(text)) _infoNoticeScratch.Add(new(text, false, 1));
        foreach (var (text, expiresAt) in _criticalTips)
            if (_nowSeconds < expiresAt) _infoNoticeScratch.Add(new(text, true, 1));
        if (!SameItems(_infoNotices, _infoNoticeScratch)) _infoNotices = _infoNoticeScratch.ToArray();
        return _infoNotices;
    }

    /// <summary>HUD-9 — resolve the console text and banner frame from the live
    /// world under the gate lock. Sector follows the flight/docked context
    /// (console.cpp:870; dialog.mdl:1430-1456), carrier/board state follow the
    /// parent ship (console.cpp:797-804), orders use the verb+target wording
    /// (console.cpp:875-908), and the vote banner reads the active ballot
    /// (console.cpp:954-956). Unknown mission lives/kills remain absent.</summary>
    private HudConsoleText BuildConsoleText()
    {
        var world = _session.World;
        string? sector = null, carrier = null, accepted = null, queued = null, vote = null;
        string? viewedSector = null;
        int boardState = 0;
        int? lives = null, missionKills = null;
        bool deathmatch = false;
        lock (_session.Gate)
        {
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own))
            {
                short sectorId = own.SectorId;
                if (own.StationId >= 0 && world.Stations.TryGetValue(own.StationId, out var station))
                    sectorId = station.ClusterId;
                if (world.Clusters.TryGetValue(sectorId, out var cluster) && cluster.Name is { Length: > 0 })
                    sector = cluster.Name;
                // HUD-20 — docked command view shows the VIEWED sector: native
                // GetCluster() returns the view cluster when one is set, else the
                // ship's (clintlib.h:996); the port's docking rule is
                // ViewedClusterId ?? station cluster (ClientWorld.Commanding.cs:10).
                // "Currently viewing:" is drawn only in ofInStationCommand
                // (dialog.mdl:5421-5422), so resolve it only while docked.
                if (own.StationId >= 0)
                {
                    short viewedId = HudConsoleFormat.ViewedSectorId(world.ViewedClusterId, sectorId);
                    if (world.Clusters.TryGetValue(viewedId, out var viewedCluster)
                        && viewedCluster.Name is { Length: > 0 } viewedName)
                        viewedSector = viewedName;
                }

                if (own.ParentId != -1)
                {
                    // Native BoardState: parented non-turret = observer, parented
                    // turret = gunner (console.cpp:797-804).
                    boardState = own.State == ShipStatusMessage.StateTurret ? 2 : 1;
                    if (world.Ships.TryGetValue(own.ParentId, out var parent)
                        && parent.CharacterName is { Length: > 0 } name)
                        carrier = name;
                }
            }
            accepted = ResolveOrderText(world, world.MyAcceptedCommand);
            queued = ResolveOrderText(world, world.MyQueuedCommand);
            if (world.ActiveBallot is { } ballot && ballot.BallotText is { Length: > 0 } ballotText)
                vote = ballotText;
            // HUD-12 — native console lives/kills (console.cpp:812-821):
            // iLives − MissionDeaths() and MissionKills(), plus the deathmatch
            // gate for the kills badge. All three readings are real client state:
            // MISSIONDEF's iLives, and the own PlayerInfo counters seeded by
            // PLAYERINFO and maintained from KILL_SHIP (native appmsg.cpp).
            if (world.TryGetOwnMissionStats(out short kills, out short deaths))
            {
                lives = HudConsoleFormat.RemainingLives(world.MissionLives, deaths);
                missionKills = kills;
            }
            deathmatch = world.MissionBriefing?.Deathmatch == true;
        }
        HudColor? sideColor = null;
        lock (_session.Gate)
            if (world.MySideId is { } mySide && world.TryGetSideColor(mySide, out var sr, out var sg, out var sb))
                sideColor = new HudColor(sr, sg, sb);
        HudInk.ShowSide(sideColor);   // CH1
        // Retain immutable text snapshots until a real input changes. In particular,
        // an unchanged RAF must not allocate arrays for the native retained tips.
        int ordinaryCount = 0;
        foreach (var text in _ordinaryTips) if (!string.IsNullOrEmpty(text)) ordinaryCount++;
        bool ordinarySame = ordinaryCount == _infoOrdinary.Length;
        int oi = 0;
        foreach (var text in _ordinaryTips)
            if (!string.IsNullOrEmpty(text))
            {
                if (oi >= _infoOrdinary.Length || _infoOrdinary[oi] != text) ordinarySame = false;
                oi++;
            }
        if (!ordinarySame) _infoOrdinary = _ordinaryTips.Where(t => !string.IsNullOrEmpty(t)).ToArray();
        bool criticalSame = _criticalTips.Count == _infoCritical.Length;
        for (int i = 0; i < _criticalTips.Count && criticalSame; i++)
            criticalSame = _infoCritical[i] == new HudNotice(_criticalTips[i].Text, true, 1);
        if (!criticalSame) _infoCritical = _criticalTips.Select(t => new HudNotice(t.Text, true, 1)).ToArray();
        if (_infoConsole is { } previous && ordinarySame && criticalSame
            && previous.SectorName == sector && previous.ViewedSectorName == viewedSector
            && previous.CarrierName == carrier && previous.BoardState == boardState
            && previous.AcceptedOrder == accepted && previous.QueuedOrder == queued
            && previous.VoteText == vote && previous.Lives == lives && previous.MissionKills == missionKills
            && previous.Deathmatch == deathmatch && previous.SideColor == sideColor) return previous;
        return _infoConsole = new HudConsoleText
        {
            SectorName = sector,
            ViewedSectorName = viewedSector,
            CarrierName = carrier,
            BoardState = boardState,
            AcceptedOrder = accepted,
            QueuedOrder = queued,
            VoteText = vote,
            OrdinaryTips = _infoOrdinary,
            CriticalTips = _infoCritical,
            Lives = lives,
            MissionKills = missionKills,
            Deathmatch = deathmatch,
            SideColor = sideColor
        };
    }


    /// <summary>Resolve the native accepted/queued order target name and defer the
    /// verb + target formatting to the tested
    /// <see cref="HudConsoleFormat.OrderText"/> (console.cpp:875-908).</summary>
    private readonly Dictionary<(short Command, string? Name), string?> _infoOrderTexts = [];
    private string? ResolveOrderText(ClientWorld world, QueuedCommandState? command)
    {
        if (command is not { } c || c.CommandId == OrderChange.CidNone) return null;
        string? name = world.TryCommandTarget(c, out _, out var targetName) && targetName.Length > 0
            ? targetName : null;
        var key = (c.CommandId, name);
        if (!_infoOrderTexts.TryGetValue(key, out var text))
        {
            // Bound the cache over long sessions with many waypoint names.
            if (_infoOrderTexts.Count >= 64) _infoOrderTexts.Clear();
            _infoOrderTexts[key] = text = HudConsoleFormat.OrderText(c.CommandId, name);
        }
        return text;
    }


    /// <summary>P626 — the local player's cargo hold entries (negative mounts),
    /// read under the world gate. Empty when not assigned a ship / no cargo.</summary>
    private List<ExpandedPartData> OwnCargo()
    {
        var world = _session.World;
        lock (_session.Gate)
        {
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var e) && e.Cargo is { } c)
                return c.ToList();
        }
        return new List<ExpandedPartData>();
    }


    private static (short PartId, short Amount) CargoAt(IReadOnlyList<ExpandedPartData> cargo, int mount)
    {
        foreach (var c in cargo)
            if (CargoSelector.SignedMount(c.MountId) == mount)
                return (c.PartId, c.Amount);
        return (0, 0);
    }

    /// <summary>How many pieces an entry of the hold is. Only ammunition, fuel and things to launch are counted; a gun, a shield or
    /// a nanite is one piece, though its amount on the wire can be 32767 ("as many as fit").</summary>
    internal static int Pieces(DataPartTypeIGC? part, int amount)
        => part is not { } p || p.Type is DataPartTypeIGC.Pack or DataPartTypeIGC.ChaffLauncher
            || p.Type.EquipmentType is EquipmentType.Magazine or EquipmentType.Dispenser ? amount : 1;

    /// <summary>P626 — draw the in-flight cargo/inventory readout: the selected
    /// part (the one NextCargo/NextPart/PrevPart highlight and DropCargo drops)
    /// plus the hold occupancy, as a small ASCII line under the chat log. Best-
    /// effort: an item whose name the client does not know shows as "Part #id xN". Skipped when the hold is
    /// empty and nothing is selected.</summary>
    private object? _infoCargoNames;   // the parts list the text was made with
    private string? BuildCargoHudText()
    {
        if (InfoOptions.Suppress || !InfoOptions.Flying) return null;
        var world = _session.World;
        IReadOnlyList<ExpandedPartData> cargo = world.MyShipId is { } id && world.Ships.TryGetValue(id, out var own)
            ? own.Cargo ?? [] : [];
        if (cargo.Count == 0 && InfoOptions.CargoMount >= 0) return null;
        if (_infoCargoBuilt && ReferenceEquals(_infoCargoNames, _shopCatalog) && _infoCargoMount == InfoOptions.CargoMount && SameItems(_infoCargoParts, cargo))
            return _infoCargoText;
        _infoCargoParts = cargo.ToArray(); _infoCargoMount = InfoOptions.CargoMount; _infoCargoBuilt = true; _infoCargoNames = _shopCatalog;

        // What is in the hold, one entry for each kind of item.
        string Name(short part) => ResolveFlightPart(part)?.Name ?? $"Part #{part}";
        var sb = new System.Text.StringBuilder("CARGO:");
        var hold = cargo.Where(c => CargoSelector.IsCargoMount(c.MountId)).GroupBy(c => c.PartId)
            .Select(g => $" {Name(g.Key)} x{g.Sum(c => Pieces(ResolveFlightPart(g.Key), c.Amount))}");
        sb.Append(string.Join(",", hold));
        if (InfoOptions.CargoMount >= 0)
        {
            sb.Append("  (none selected - , to select)");
        }
        else
        {
            var (pid, amt) = CargoAt(cargo, InfoOptions.CargoMount);
            sb.Append($"  >> SELECTED {Name(pid)} x{Pieces(ResolveFlightPart(pid), amt)} (Ctrl+, drop)");
        }

        string line = sb.ToString();
        if (line.Any(ch => ch < 32 || ch > 126))
            line = new string(line.Select(ch => ch < 32 || ch > 126 ? '?' : ch).ToArray());

        return _infoCargoText = line;
    }

    private void DrawCargoHud(Rendering.HudModel model)
    {
        if (HudInk.NativePlaces) { DrawClassicFootLines(model); return; }   // CH1 — both lines
        if (!model.Visible || !model.Context.FootLinesVisible || model.Context.CargoLine is not { } line) return;
        float h = GraphicsDevice.Viewport.Height;
        float x = 20f, y = h - CargoLineFromFoot;
        // The ordinary (flat) path is one line; avoid an array per frame.
        IReadOnlyList<string>? lines = null;
        if (model.Context.FlightReferenceInWorld)
        {
            // VR: under the weapons line, both wrapped (DrawFlightPartsHud).
            y = Vr.VrHudGeometry.PortTextTop(h);
            if (model.Context.FlightPartsLine is { } parts) y += VrPortTextLines(parts).Count * _hudSmall.LineSpacing + 10f;
            lines = VrPortTextLines(line);
        }
        float width = lines is null ? _hudSmall.MeasureString(line).X : 0f;
        if (lines is not null) foreach (var l in lines) width = MathF.Max(width, _hudSmall.MeasureString(l).X);
        float height = lines is null || lines.Count == 1 ? _hudSmall.MeasureString(line).Y : lines.Count * _hudSmall.LineSpacing;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            _spriteBatch.Draw(_whitePixel, new Microsoft.Xna.Framework.Rectangle((int)x - 6, (int)y - 4, (int)(width + 12), (int)(height + 8)),
                HudInk.Of(new Microsoft.Xna.Framework.Color(0.008f, 0.025f, 0.028f, 0.6f)));
            if (lines is null)
                _spriteBatch.DrawString(_hudSmall, line, new Vector2(x, y), HudInk.Of(new Color(0.78f, 0.88f, 0.85f)));
            else foreach (var l in lines)
            {
                _spriteBatch.DrawString(_hudSmall, l, new Microsoft.Xna.Framework.Vector2(x, y),
                    HudInk.Of(new Microsoft.Xna.Framework.Color(0.78f, 0.88f, 0.85f)));
                y += _hudSmall.LineSpacing;
            }
        }
        finally
        {
            _spriteBatch.End();
        }
    }
    private List<ExpandedPartData> OwnInventory()
    {
        lock (_session.Gate)
            return _session.World.MyShipId is { } id && _session.World.Ships.TryGetValue(id, out var ship)
                ? (ship.Loadout ?? []).Concat(ship.Cargo ?? []).ToList() : [];
    }

    /// <summary>P786 — the own launcher arming clocks (native
    /// GetArmedFraction, consoledata.cpp:1189-1202), replayed each frame from
    /// the wire events the native client's own magazine/dispenser sim would
    /// act on — see <see cref="Rendering.OwnLauncherArming"/>.</summary>
    private readonly OwnLauncherArming _launcherArming = new();

    // Cached delegates — the frame path must not allocate (method groups and
    // closures over `this` would otherwise be rebuilt per frame).
    private Func<ExpandedPartData, (EquipmentType Type, double LoadTime)?>? _launcherResolve;
    private Func<EquipmentType, float, float>? _armedFractionQuery;

    /// <summary>The expendable load time of a mounted launcher part in seconds
    /// (magazine → its missile type's GetLoadTime, magazineigc.h:159-165;
    /// dispenser → its mine/probe type, dispenserigc.h:165-175 with the
    /// Ship.DispenserLoadTime subtype mapping). Null for non-launchers.
    /// Allocation-free.</summary>
    private (EquipmentType Type, double LoadTime)? LauncherLoadTime(DataPartTypeIGC part)
    {
        double? loadTime = part.Type switch
        {
            DataPartTypeIGC.MissileLauncher ml
                when _shopCatalog?.MissileTypes is { } mts && mts.TryGetValue(ml.ExpendableTypeId, out var mt) => mt.LoadTime,
            DataPartTypeIGC.ProbeLauncher pl
                when _shopCatalog?.ProbeTypes is { } pts && pts.TryGetValue(pl.ExpendableTypeId, out var pt) => pt.LoadTime,
            DataPartTypeIGC.MineLauncher ml2
                when _shopCatalog?.MineTypes is { } mts2 && mts2.TryGetValue(ml2.ExpendableTypeId, out var mt2) => mt2.LoadTime,
            _ => null,
        };
        return loadTime is { } lt ? (part.EquipmentType, lt) : null;
    }

    /// <summary>Replay the arming clocks for one frame from the live world
    /// (own missile-fire salvo count, own dispenser deploys, loadout mount
    /// transitions). Runs under the session gate; allocation-free.</summary>
    private void UpdateLauncherArming(ShipEntity entity)
    {
        var world = _session.World;
        if (entity.Loadout is not { Count: > 0 } loadout)
        {
            _launcherArming.Update(world.OwnMissilesFired, world.OwnDispenserDeployed,
                Array.Empty<ExpandedPartData>(), static _ => default((EquipmentType, double)?), 1.0,
                Environment.TickCount64 * 0.001);
            return;
        }
        // Native c_fcidMountRate = FloatConstants[10] (igc.h:69), default 1.0 —
        // the same constant and fallback Sim.Ship.MountRate uses.
        double mountRate = _shopCatalog?.Core?.Constants.FloatConstants is { Length: > 10 } fc && fc[10] > 0f
            ? fc[10] : 1.0;
        if (_launcherResolve is null)
            _launcherResolve = e => ResolveFlightPart(e.PartId) is { } part ? LauncherLoadTime(part) : null;
        _launcherArming.Update(world.OwnMissilesFired, world.OwnDispenserDeployed,
            loadout, _launcherResolve, mountRate, Environment.TickCount64 * 0.001);
    }

    /// <summary>HUD-7 — resolve the native flight equipment/inventory pane for
    /// the local source ship (WinTrek/inventoryimage.cpp:299-346), driven by the
    /// granted loadout + cargo, the core catalogue, the own hull, the side's
    /// global attributes and the live resource fractions. Null when the hull or
    /// catalogue is unavailable (the renderers then draw nothing).</summary>
    private readonly record struct InventoryInfoKey(ShopCatalog Catalog, short Source, short Hull,
        string? Name, short Turret, bool Gunner, bool Firing, bool Group, int Mount, int Cargo,
        float Fuel, float Energy, float Shield, float Ammo, float? Cloak, GlobalAttributeSet Attributes,
        float MagazineArmed, float DispenserArmed);
    private InventoryInfoKey? _infoPaneKey;
    private HudInventoryPane? _infoPane;
    private ExpandedPartData[] _infoPaneLoadout = [], _infoPaneCargo = [];
    private readonly List<(short Id, short Mount, string? Name)> _infoPaneOccupants = [], _infoPaneOccupantsScratch = [];

    private HudInventoryPane? BuildInventoryPane(ShipEntity entity, ServerShipUpdate up)
    {
        var world = _session.World;
        if (_shopCatalog is not { } catalog) return null;
        var source = entity.ParentId >= 0 && world.Ships.TryGetValue(entity.ParentId, out var parent) ? parent : entity;
        bool gunner = IsTurretGunner() && entity.BoardTurretId >= 0;
        var fractions = gunner ? source.Latest : up;
        if (fractions is null) return null;
        // The original builder takes the carrier's inventory for a boarded gunner,
        // otherwise the own inventory. Match that distinction in the cache key.
        var inventorySource = gunner ? source : world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own) ? own : null;
        IReadOnlyList<ExpandedPartData> loadout = inventorySource?.Loadout ?? [], cargo = inventorySource?.Cargo ?? [];
        var attributes = world.MySideId is { } side ? world.GlobalAttributesFor(side) : GlobalAttributeSet.Identity;
        var key = new InventoryInfoKey(catalog, source.ShipId, source.HullId, source.CharacterName,
            entity.BoardTurretId, gunner, InfoOptions.TurretFiring, _groupFire, _selectedMount, InfoOptions.CargoMount,
            fractions.FuelFraction, fractions.EnergyFraction, fractions.ShieldFraction, fractions.AmmoFraction,
            world.MyCloaking, attributes, _launcherArming.ArmedFraction(EquipmentType.Magazine, 1),
            _launcherArming.ArmedFraction(EquipmentType.Dispenser, 1));
        _infoPaneOccupantsScratch.Clear();
        foreach (var ship in new HudWorldValues<ShipEntity>(world.Ships))
            if (ship.ParentId == source.ShipId) _infoPaneOccupantsScratch.Add((ship.ShipId, ship.BoardTurretId, ship.CharacterName));
        if (_infoPaneKey == key && SameItems(_infoPaneLoadout, loadout) && SameItems(_infoPaneCargo, cargo)
            && SameItems(_infoPaneOccupants, _infoPaneOccupantsScratch)) return _infoPane;
        _infoPaneKey = key; _infoPaneLoadout = loadout.ToArray(); _infoPaneCargo = cargo.ToArray();
        _infoPaneOccupants.Clear(); _infoPaneOccupants.AddRange(_infoPaneOccupantsScratch);
        return _infoPane = BuildInventoryPaneCore(entity, up);
    }

    private HudInventoryPane? BuildInventoryPaneCore(ShipEntity entity, ServerShipUpdate up)
    {
        var catalog = _shopCatalog;
        if (catalog is null) return null;
        var world = _session.World;
        // P803 — native Rebuild runs the whole pane off the SOURCE ship
        // (inventoryimage.cpp:289-291: pship = GetSourceShip()): a turret gunner
        // reads the CARRIER's hull, mounted parts, cargo, resource fractions and
        // name, not the boarded child's. The port client has all of it —
        // LOADOUT_CHANGE(96) grants every same-side peer (incl. the gunner) the
        // carrier's loadout, and the PassengerData re-seat keeps
        // child.ParentId/BoardTurretId (appmsg.cpp:2035-2079).
        ShipEntity source = entity;
        if (entity.ParentId >= 0 && world.Ships.TryGetValue(entity.ParentId, out var carrier0))
            source = carrier0;
        bool gunner = IsTurretGunner() && entity.BoardTurretId >= 0;
        var hull = catalog.Hulls.FirstOrDefault(h => h.HullId == source.HullId);
        if (hull.HullId != source.HullId) return null;
        // Native Rebuild resolves the source ship (inventoryimage.cpp:289); the
        // stats hull is GetSourceShip()->GetHullType() (consoledata.cpp:855,976)
        // — the carrier when the local pilot is a turret gunner (WinTrek.cpp:10215).
        DataHullTypeIGC? sourceHull = hull;
        var inventory = gunner
            ? ((source.Loadout ?? []).Concat(source.Cargo ?? [])).ToList()
            : OwnInventory();
        var loadout = inventory.Where(e => !CargoSelector.IsCargoMount(e.MountId)).ToList();
        var cargo = inventory.Where(e => CargoSelector.IsCargoMount(e.MountId)).ToList();
        var attributes = _session.World.MySideId is { } sideId
            ? _session.World.GlobalAttributesFor(sideId) : GlobalAttributeSet.Identity;
        // P803 — a gunner has no own fire-mode selection (the turret is the
        // weapon) and no own launcher arming clocks (OwnLauncherArming replays
        // the OWN fire events only), so the launcher rows resolve ready, as the
        // pre-P786 convention does when no clock is available.
        bool groupFire = gunner ? false : _groupFire;
        int selectedMount = gunner ? 0 : _selectedMount;
        var fractions = gunner ? source.Latest : up;
        if (fractions is null) return null;
        // HUD-20 — native GetCloaking(Me) = 100·(1−GetCloaking()) for the own or
        // parent ship only (consoledata.cpp:480-490), from the owner-only
        // OwnShipCloakUpdate(220) the HUD-12 path already reads.
        float? cloakStrength = _session.World.MyCloaking is { } cloaking
            ? Allegiance.Core.Wire.OwnShipCloakUpdate.StrengthPercent(cloaking)
            : null;
        // HUD-20/P803 — native ProcessObservers counts the source ship's children
        // with GetTurretID() == NA (inventoryimage.cpp:141-169) and ProcessTurret
        // names each occupied mount's gunner (:263-289); the source ship is the
        // own ship, or the carrier when the local pilot is boarded
        // (GetSourceShip(), inventoryimage.cpp:290). Resolved by the pure
        // SourceShipOccupants helper from the LOADOUT_CHANGE passenger state.
        short sourceId = source.ShipId;
        var (observers, occupant) = Rendering.HudInventoryPaneBuilder.SourceShipOccupants(
            world.Ships, sourceId);
        // P786 — the native GetArmedFraction replay for the arming bars.
        if (_armedFractionQuery is null) _armedFractionQuery = _launcherArming.ArmedFraction;
        return HudInventoryPaneBuilder.Build(
            catalog, hull, loadout, cargo, attributes,
            fractions.FuelFraction, fractions.EnergyFraction, fractions.ShieldFraction, fractions.AmmoFraction,
            groupFire, selectedMount, InfoOptions.CargoMount,
            hull.Name, isPilot: !gunner, sourceHull: sourceHull,
            cloakStrengthPercent: cloakStrength, observerCount: observers,
            turretOccupant: occupant,
            boardedTurretId: entity.ParentId >= 0 ? entity.BoardTurretId : null,
            turretFiring: gunner && InfoOptions.TurretFiring,
            armedFraction: gunner ? null : _armedFractionQuery);
    }


    private string? BuildFlightPartsHudText()
    {
        if (InfoOptions.Spectating) return null;
        if (InfoOptions.Suppress || !InfoOptions.Flying) return null;
        var world = _session.World;
        ShipEntity? own = world.MyShipId is { } id ? world.Ships.GetValueOrDefault(id) : null;
        IReadOnlyList<ExpandedPartData> loadout = own?.Loadout ?? [], cargo = own?.Cargo ?? [];
        var key = (_groupFire, _selectedMount, InfoOptions.Booster, InfoOptions.InventorySelection, FixedMountCount(), _shopCatalog);
        if (_infoPartsBuilt && _infoPartsKey == key && SameItems(_infoLoadoutParts, loadout)
            && SameItems(_infoInventoryCargo, cargo)) return _infoPartsText;
        _infoPartsKey = key; _infoPartsBuilt = true;
        _infoLoadoutParts = loadout.ToArray(); _infoInventoryCargo = cargo.ToArray();
        var inventory = _infoInventory;
        inventory.Clear(); inventory.AddRange(loadout); inventory.AddRange(cargo);
        string text = $"WEAPONS: {(_groupFire ? "GROUP" : $"SINGLE {_selectedMount + 1}")}  BOOST: {(InfoOptions.Booster ? "ON" : "OFF")}";
        foreach (var p in inventory.Where(p => p.MountId < FixedMountCount()
            && ResolveFlightPart(p.PartId)?.EquipmentType == EquipmentType.Weapon))
            text += $"  [{p.MountId + 1}:{ResolveFlightPart(p.PartId)?.Name ?? $"#{p.PartId}"}]";
        if (InfoOptions.InventorySelection is { } selected && inventory.Contains(selected))
            text += $"  PART: {ResolveFlightPart(selected.PartId)?.Name ?? $"#{selected.PartId}"} @{unchecked((sbyte)selected.MountId)} x{Pieces(ResolveFlightPart(selected.PartId), selected.Amount)}";
        return _infoPartsText = text;
    }

    // The weapons line's and the cargo line's tops, in pixels above the image's foot.
    private const float FlightPartsLineFromFoot = 158f, CargoLineFromFoot = 132f;

    private void DrawFlightPartsHud(Rendering.HudModel model)
    {
        if (HudInk.NativePlaces || !model.Visible || !model.Context.FootLinesVisible || model.Context.FlightPartsLine is not { } text) return;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            if (model.Context.FlightReferenceInWorld)
            {
                float y = Vr.VrHudGeometry.PortTextTop(GraphicsDevice.Viewport.Height);
                foreach (var line in VrPortTextLines(text))
                {
                    _spriteBatch.DrawString(_hudSmall, line, new Vector2(20, y), HudInk.LightCyan);
                    y += _hudSmall.LineSpacing;
                }
            }
            else
                _spriteBatch.DrawString(_hudSmall, text, new Vector2(20, GraphicsDevice.Viewport.Height - FlightPartsLineFromFoot),
                    HudInk.LightCyan);
        }
        finally { _spriteBatch.End(); }
    }

    /// <summary>VR: a port text line wrapped to the panel
    /// (<see cref="Vr.VrHudGeometry.PortTextWrapPixels"/>).</summary>
    private IReadOnlyList<string> VrPortTextLines(string text) =>
        Vr.VrHudGeometry.WrapLine(text, Vr.VrHudGeometry.PortTextWrapPixels,
            s => _hudSmall.MeasureString(s).X);
    /// <summary>
    /// P362 — build the per-mounted-system status list for the local ship.
    /// Resolves each mounted weapon/missile system in the Loadout (identity +
    /// ammo semantics from the BUY_LOADOUT_ACK-granted entries) to its name and
    /// ammo semantics via the shop catalogue, then advances the reload tracker
    /// with the ship's live ammo fraction. Systems that consume the shared
    /// magazine (projectile weapons) can be Ready/Reloading/Depleted; systems
    /// that never consume it (energy weapons, missile racks) are always Ready.
    /// Returns empty when the loadout is unknown or the catalogue is unavailable.
    /// </summary>
    private IReadOnlyList<Flight.WeaponStatusRow> BuildWeaponStatusRows(ShipEntity entity, float ammoFrac)
    {
        // A successful P361 auto-reload is signalled to the client by the
        // sector RELOAD(129) relay the server broadcasts (the ammo fraction
        // never shows 0 — the server refills synchronously in the same tick),
        // so edge-detect the own ship's ReloadCount across frames.
        bool reloadArrived = entity.ReloadCount != _lastWeaponReloadCount;
        _lastWeaponReloadCount = entity.ReloadCount;

        var cat = _shopCatalog;
        if (cat is null || entity.Loadout is not { Count: > 0 } lo)
            return _weaponReloadTracker.Update((float)_nowSeconds, ammoFrac, reloadArrived, Array.Empty<Flight.WeaponSlotDescriptor>(), _infoWeaponRows);

        var slots = _infoWeaponSlots;
        slots.Clear();
        if (!ReferenceEquals(_infoWeaponCatalog, cat)) { _infoWeaponNames.Clear(); _infoWeaponCatalog = cat; }
        for (int i = 0; i < lo.Count; i++)
        {
            var p = lo[i];
            DataPartTypeIGC part = default;
            bool found = false;
            for (int j = 0; j < cat.Parts.Count; j++)
                if (cat.Parts[j].PartId == p.PartId) { part = cat.Parts[j]; found = true; break; }
            if (!found) continue;

            bool consumes;
            bool launcher = false;
            if (part.Type is DataPartTypeIGC.Weapon w) consumes = w.CAmmoPerShot != 0;
            else if (part.Type is DataPartTypeIGC.MissileLauncher) { consumes = false; launcher = true; }
            else continue;   // not a weapon system (shield/cloak/pack/afterburner)

            if (!_infoWeaponNames.TryGetValue(part.PartId, out var name))
                _infoWeaponNames[part.PartId] = name = Rendering.ShopLayout.AsciiSafe(part.Name);
            slots.Add(new Flight.WeaponSlotDescriptor(
                p.MountId, name, consumes, p.Amount,
                p.IsFullyMounted && (part.Type is not DataPartTypeIGC.MissileLauncher || _session.World.MissileLock.IsReady),
                // P1038 — the Jet stores block shows a launcher's count and arming state.
                IsLauncher: launcher));
        }
        return _weaponReloadTracker.Update((float)_nowSeconds, ammoFrac, reloadArrived, slots, _infoWeaponRows);
    }


}
