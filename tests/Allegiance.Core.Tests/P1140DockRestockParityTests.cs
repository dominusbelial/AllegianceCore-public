using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Srv = global::Allegiance.Server.Server;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;
using FltBot = global::Allegiance.Bot.Bot;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1140 — dock-restock parity slices driven through the real seated ship +
/// the private <c>Server.RestockOnDock</c> core (the P847MissionRulesCertifyTests
/// harness):
///   C-04 — the restock refills CARGO parts (native's RefillPart walk covers
///          them — GetParts includes negative-mount parts), re-buys desired
///          launchers into EMPTY CARGO slots (FedSrv.CPP:12902-12931) and
///          mounts native's fuel/ammo pack fallback (:12932-12942);
///   C-06 — a re-used expendable launcher conserves the ship's owned rounds
///          (shipIGC.h:1057-1087) without native's negative-leftover bug;
///   C-07 — RefillPart leaves a part whose base techs are unmet COMPLETELY
///          untouched, amount reset included (FedSrv.CPP:12592);
///   C-08 — the restock successor walk stops at the first locked successor
///          (FedSrv.CPP:12596-12602), unlike the buy gate's pass-through walk.
/// Every test fails on the pre-fix code.
/// </summary>
[Collection("LiveNetwork")]
public sealed class P1140DockRestockParityTests
{
    private static readonly string ArtRoot = TestArtRoot.Value;

    private static Cfg Config() => new()
    {
        ArtPath = ArtRoot,
        StaticCore = "PCore001.igc",
        Port = 0,
        UpdatesPerSecond = 20,
        Games =
        [
            new Gm { Name = "P1140 Restock", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] },
        ],
    };

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [0x01, 0x02, 0x03, 0x04],
        CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 941u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16],
        SteamAuthTicketLength = 0, SteamID = 9410000000000000000ul, DrmHash = "p1140restock",
    };

    private static int PumpUntil(Srv server, Func<bool> done, int max)
    {
        int n = 0;
        while (!done() && n < max) { server.TickSim(); n++; Thread.Sleep(1); }
        return n;
    }

    /// <summary>P441-style: push every mission's next-payday time to the far
    /// future so no periodic payday perturbs wallet assertions.</summary>
    private static void StopPayday(Srv server)
    {
        var prop = typeof(Mission).GetProperty("NextPaydayTime", BindingFlags.Instance | BindingFlags.NonPublic)
                   ?? throw new InvalidOperationException("Mission.NextPaydayTime property not found");
        foreach (var m in server.Missions)
            prop.SetValue(m, double.MaxValue);
    }

    /// <summary>Boot + seat one bot DOCKED at a friendly station, on a hull the
    /// test can pick from the mission context. Returns the live seat.</summary>
    private static (Srv server, FltBot bot, short shipId) BootDocked(Func<StaticCore, Mission, DataHullTypeIGC>? hullPick = null)
    {
        var server = new Srv();
        server.ShipSpawner = (core, mission, id) =>
        {
            var station = mission.Sectors.SelectMany(s => s.Stations).First(st => st.SideId >= 0);
            var sector = mission.Sectors.First(s => s.Stations.Contains(station));
            var hull = hullPick?.Invoke(core, mission)
                ?? core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter) && !h.HasCapability(DataHullTypeIGC.HabmLifepod));
            var ship = new Ship(id, hull, new Vector3(600f, 600f, 600f), Vector3.Zero, Orientation.Identity)
            { SideId = station.SideId, StationId = station.StationId };
            mission.PlaceShip(ship, sector);
            return (ship, sector);
        };
        server.Boot(Config());
        foreach (var m in server.Missions) m.Stage = MissionStage.Started;
        StopPayday(server);
        var bot = new FltBot();
        bot.Connect(server.BoundPort, "p1140r");
        bot.SendLogonRequest(Request("p1140r"));
        int seat = PumpUntil(server, () => bot.ShipAssignment is not null, 4000);
        if (seat >= 4000) { bot.Dispose(); server.Dispose(); throw new InvalidOperationException("bot did not seat"); }
        short shipId = bot.ShipAssignment!.Ship.ShipId;
        int dock = PumpUntil(server, () => server.Ships.First(s => s.Ship.Id == shipId).Ship.StationId is not null, 2000);
        if (dock >= 2000) { bot.Dispose(); server.Dispose(); throw new InvalidOperationException("bot never latched docked"); }
        return (server, bot, shipId);
    }

    private static Srv.LiveShip Live(Srv server, short shipId) =>
        server.Ships.First(s => s.Ship.Id == shipId);

    private static readonly MethodInfo RestockOnDockMethod = typeof(Srv)
        .GetMethod("RestockOnDock", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingMethodException("Server.RestockOnDock");

    private static void Restock(Srv server, Srv.LiveShip live) =>
        RestockOnDockMethod.Invoke(server, [live]);

    private static byte[] FullTechs() => Enumerable.Repeat((byte)0xFF, TechTreeBitMask.ByteCount).ToArray();

    // ── C-04a — RefillPart covers cargo parts ──────────────────────────────

    /// <summary>⭐ P1140 C-04 — native's RefillPart walk runs over
    /// <c>GetParts()</c>, which INCLUDES cargo-mounted parts (a cargo part is an
    /// ordinary m_parts member at a negative mount — CmagazineIGC::SetShip →
    /// AddPart, magazineigc.cpp:65-88), so a carried part is successor-upgraded
    /// like an equipped one. The port's restock walked only the equipped list.
    /// Red on old code (the cargo part stays at its base type).</summary>
    [SkippableFact]
    public void Dock_restock_successor_upgrades_a_CARGO_part()
    {
        Require.Artwork();
        var (server, bot, shipId) = BootDocked();
        using (bot) using (server)
        {
            var live = Live(server, shipId);
            var ship = live.Ship;
            var core = ship.Mission!.Core;
            var side = ship.Mission.Sides.First(s => s.Id == ship.SideId);
            side.DevelopmentTechs = new TechTreeBitMask(FullTechs());

            // A real same-kind successor pair, both free (no wallet effects).
            var pair = core.PartTypes.Values
                .Where(p => p.SuccessorPartId >= 0 && p.Price == 0 && core.PartTypes.TryGetValue(p.SuccessorPartId, out var up) && up.Price == 0
                         && p.Type.GetType() == up.Type.GetType())
                .Select(p => (Base: p, Upgraded: core.PartTypes[p.SuccessorPartId]))
                .First();
            // The expected target: the FURTHEST buyable successor under full techs.
            var expected = pair.Base;
            while (expected.SuccessorPartId >= 0 && core.PartTypes.ContainsKey(expected.SuccessorPartId))
                expected = core.PartTypes[expected.SuccessorPartId];

            Assert.True(ship.MountPart(pair.Base, 1, unchecked((byte)-1), ExpandedPartData.FullyMounted) is not null,
                "precondition: mount the base part in cargo slot 0");
            Assert.Equal(pair.Base.PartId, ship.CargoHold[0]!.PartId);

            Restock(server, live);

            Assert.Equal(expected.PartId, ship.CargoHold[0]!.PartId);   // old code: still pair.Base.PartId
            Console.WriteLine($"P1140-C04a: cargo part {pair.Base.PartId} -> {ship.CargoHold[0]!.PartId} upgraded by the dock restock (RefillPart covers cargo)");
        }
    }

    // ── C-04b — desired loadout re-buys into empty cargo slots ─────────────

    /// <summary>⭐ P1140 C-04 — native records the cargo hold's free launchers in
    /// the desired loadout (fsship.h:490-498) and the restock's cargo walk
    /// (FedSrv.CPP:12902-12931) stuffs a missing desired launcher into the first
    /// EMPTY cargo slot when its home mount is occupied. The port's re-buy only
    /// knew mount slots, so the launcher vanished. Red on old code (the cargo
    /// slot stays empty).</summary>
    [SkippableFact]
    public void Dock_restock_re_buys_a_missing_desired_launcher_into_an_empty_CARGO_slot()
    {
        Require.Artwork();
        var (server, bot, shipId) = BootDocked();
        using (bot) using (server)
        {
            var live = Live(server, shipId);
            var ship = live.Ship;
            var core = ship.Mission!.Core;
            var side = ship.Mission.Sides.First(s => s.Id == ship.SideId);
            side.DevelopmentTechs = new TechTreeBitMask(FullTechs());

            // Two UNRELATED free magazine launchers: A occupies mount 0 (so the
            // re-buy's home slot is occupied), B is the desired entry the ship
            // no longer carries.
            var mags = core.Launchers.Keys
                .Select(id => core.TryBuildExpendableLauncher(id, out var pt) ? pt : (DataPartTypeIGC?)null)
                .Where(pt => pt is { Price: 0, EquipmentType: EquipmentType.Magazine })
                .Select(pt => pt!.Value)
                .ToList();
            Skip.If(mags.Count < 2, "corpus needs two free magazine launchers");
            // (a, b) must be UNRELATED: b's successor chain must not contain a,
            // or DesiredPartPresent/ErasePart consumes the desired entry and no
            // re-buy happens at all (the first two launchers in dictionary order
            // are often chain neighbours — 108/107 are).
            (DataPartTypeIGC A, DataPartTypeIGC B)? pick = null;
            foreach (var cand in mags)
                foreach (var want in mags)
                {
                    if (cand.PartId == want.PartId) continue;
                    var cursor = want;
                    bool related = false;
                    int guard = 0;
                    while (cursor.SuccessorPartId >= 0 && guard++ < 64)
                    {
                        if (!core.PartTypes.TryGetValue(cursor.SuccessorPartId, out cursor)
                            && !core.TryBuildExpendableLauncher(cursor.SuccessorPartId, out cursor)) break;
                        if (cursor.PartId == cand.PartId) { related = true; break; }
                    }
                    if (!related) { pick = (cand, want); break; }
                }
            Skip.If(pick is null, "corpus needs two unrelated free magazine launchers");
            var a = pick.Value.A;
            var b = pick.Value.B;

            Assert.True(ship.MountPart(a, short.MaxValue, 0, ExpandedPartData.FullyMounted) is not null,
                "precondition: mount launcher A at mount 0");
            live.Wallet.DesiredLoadout = [b];    // the player's saved wish: launcher B

            Restock(server, live);

            // The re-buy upgrades B to its furthest buyable successor and, with
            // mount 0 occupied by an unrelated magazine, lands it in cargo.
            var expected = b;
            while (expected.SuccessorPartId >= 0)
            {
                if (!core.PartTypes.TryGetValue(expected.SuccessorPartId, out expected)
                    && !core.TryBuildExpendableLauncher(expected.SuccessorPartId, out expected)) break;
            }
            Assert.NotNull(ship.CargoHold[0]);
            Assert.Equal(expected.PartId, ship.CargoHold[0]!.PartId);   // old code: null — re-buy skipped
            Console.WriteLine($"P1140-C04b: desired launcher {b.PartId} (-> {expected.PartId}) re-bought into cargo slot 0 while mount 0 stays occupied");
        }
    }

    // ── C-04c — the fuel/ammo pack fallback ────────────────────────────────

    /// <summary>⭐ P1140 C-04 — native's restock fills an EMPTY cargo slot that
    /// has no desired part left with a fuel pack (when the ship carries an
    /// afterburner) or an ammo pack (when some weapon consumes ammo), alternating
    /// via bBuyFuel (FedSrv.CPP:12864-12879, 12932-12942). The port had no pack
    /// fallback at all. Red on old code (the hold stays empty).</summary>
    [SkippableFact]
    public void Dock_restock_fills_empty_cargo_slots_with_fuel_and_ammo_packs()
    {
        Require.Artwork();
        var (server, bot, shipId) = BootDocked();
        using (bot) using (server)
        {
            var live = Live(server, shipId);
            var ship = live.Ship;
            var core = ship.Mission!.Core;

            var ab = core.PartTypes.Values.Where(p => p.EquipmentType == EquipmentType.Afterburner).ToList();
            var aw = core.PartTypes.Values.Where(p => p.Type is DataPartTypeIGC.Weapon w && w.CAmmoPerShot != 0).ToList();
            Skip.If(ab.Count == 0 || aw.Count == 0, "corpus needs an afterburner part and an ammo-consuming weapon");
            var fuel = core.PartTypes.Values.First(p => p.Type is DataPartTypeIGC.Pack fp && fp.PackType == 1);   // c_packFuel (igc.h:550)
            var ammo = core.PartTypes.Values.First(p => p.Type is DataPartTypeIGC.Pack ap && ap.PackType == 0);   // c_packAmmo (igc.h:549)

            Assert.True(ship.MountPart(ab[0], 1, 0, ExpandedPartData.FullyMounted) is not null);
            Assert.True(ship.MountPart(aw[0], 1, 1, ExpandedPartData.FullyMounted) is not null);

            Restock(server, live);

            // Native alternates: fuel first (bBuyFuel), then ammo, then fuel…
            Assert.NotNull(ship.CargoHold[0]);
            Assert.Equal(fuel.PartId, ship.CargoHold[0]!.PartId);      // old code: null
            Assert.NotNull(ship.CargoHold[1]);
            Assert.Equal(ammo.PartId, ship.CargoHold[1]!.PartId);      // old code: null
            Console.WriteLine($"P1140-C04c: empty hold filled [fuel {ship.CargoHold[0]!.PartId}, ammo {ship.CargoHold[1]!.PartId}, …] by the restock pack fallback");
        }
    }

    // ── C-06 — launcher swap ammo conservation ─────────────────────────────

    /// <summary>⭐ P1140 C-06 — when the docked station cannot sell a launcher the
    /// ship already owns, native re-uses the owned part and CONSERVES its rounds:
    /// the re-used launcher keeps its own amount, topped up from the ship's other
    /// same-type parts, capped at the requested max (shipIGC.h:1057-1087). The
    /// port mounted the REQUESTED amount fresh, discarding the owned rounds (and
    /// over-granting). Red on old code (mounted amount = requested 9, not the
    /// conserved 8). Native's negative-leftover leg (shipIGC.h:1075) is
    /// deliberately NOT copied — no part ever ends up with a negative amount.</summary>
    [SkippableFact]
    public void Re_used_launcher_conserves_the_ships_owned_rounds()
    {
        Require.Artwork();
        // Spawn on a hull that mounts a free magazine the home garrison does NOT
        // sell (→ the salvage/re-use branch fires) with enough magazine capacity
        // for the conserve scenario (the default scout hull caps at 4).
        var (server, bot, shipId) = BootDocked((core, mission) =>
        {
            var station = mission.Sectors.SelectMany(s => s.Stations).First(st => st.SideId >= 0);
            var side = mission.Sides.First(s => s.Id == station.SideId);
            core.StationTypes.TryGetValue(station.StationTypeId, out var stType);
            foreach (var h in core.HullTypes.Values)
            {
                if (h.GroupId < 0) continue;
                foreach (var id in core.Launchers.Keys)
                {
                    if (!core.TryBuildExpendableLauncher(id, out var pt)) continue;
                    if (pt.Price != 0 || pt.EquipmentType != EquipmentType.Magazine) continue;
                    if (stType is { } st && TechTreeBitMask.RequiredTechsBuyable(pt.TtbmRequired, st.TtbmLocal, side.Techs)) continue;
                    if (!h.CanMountPart(pt, 0)) continue;
                    if (Ship.ClampPartAmount(h, core, pt, short.MaxValue) < 9) continue;
                    return h;
                }
            }
            return core.HullTypes.Values.First(hh => hh.HasCapability(DataHullTypeIGC.HabmFighter) && !hh.HasCapability(DataHullTypeIGC.HabmLifepod));
        });
        using (bot) using (server)
        {
            var live = Live(server, shipId);
            var ship = live.Ship;
            var core = ship.Mission!.Core;
            var side = ship.Mission.Sides.First(s => s.Id == ship.SideId);
            var station = ship.Mission.Sectors.SelectMany(s => s.StationRuntimes)
                .First(st => st.StationId == ship.StationId);

            // A free magazine the docked station does NOT sell (→ the salvage/
            // re-use branch fires) and the hull can mount at mount 0.
            var mag = core.Launchers.Keys
                .Select(id => core.TryBuildExpendableLauncher(id, out var pt) ? pt : (DataPartTypeIGC?)null)
                .Where(pt => pt is { Price: 0, EquipmentType: EquipmentType.Magazine })
                .FirstOrDefault(pt => pt is { } q && !TechTreeBitMask.RequiredTechsBuyable(q.TtbmRequired, station.Type.TtbmLocal, side.Techs)
                                   && ship.HullType.CanMountPart(q, 0)
                                   && Ship.ClampPartAmount(ship.HullType, core, q, short.MaxValue) >= 9);
            Skip.If(mag is null, "corpus needs a free magazine the docked station does not sell, mountable with capacity >= 9");
            var magType = mag!.Value;

            ship.ClearLoadout();
            Assert.True(ship.MountPart(magType, 4, 0, ExpandedPartData.FullyMounted) is not null);
            Assert.True(ship.MountPart(magType, 4, unchecked((byte)-1), ExpandedPartData.FullyMounted) is not null);   // a spare in the hold
            live.Wallet.Money = 1_000_000;

            // Request the same launcher fresh at amount 9 — one above the owned
            // total of 8, so conservation caps at 8 and a fresh mount would be 9.
            bot.SendBuyLoadout(ship.HullType.HullId, fLaunch: false,
                parts: [new ExpandedPartData(magType.PartId, 9, 0, ExpandedPartData.FullyMounted)]);

            int seen = PumpUntil(server, () => ship.Parts.Any(p => p.PartId == magType.PartId && p.Amount != 4), 4000);
            Assert.True(seen < 4000, "the buy must remount the launcher");
            var mounted = ship.Parts.Single(p => p.PartId == magType.PartId && p.MountId == 0);
            Assert.Equal(8, mounted.Amount);          // old code: 9 — the requested amount, owned rounds discarded
            Assert.All(ship.Parts, p => Assert.True(p.Amount >= 0, $"part {p.PartId} has a negative amount — native's leftover bug copied"));
            Assert.All(ship.CargoHold, p => Assert.True(p is null || p.Amount >= 0));
            Console.WriteLine($"P1140-C06: re-used launcher {magType.PartId} conserved 8 of the requested 9 rounds (owned 4+4); no negative leftovers");
        }
    }

    // ── C-07 — amount reset stays inside the base-tech check ───────────────

    /// <summary>⭐ P1140 C-07 — native RefillPart's ENTIRE body — the successor
    /// walk AND the amount reset — sits inside
    /// <c>if (pptBase-&gt;GetRequiredTechs() &lt;= ttbm)</c> (FedSrv.CPP:12592): a
    /// part whose base techs the side lacks is left completely untouched. The
    /// port reset free parts' amounts to max even when the base was unbuyable.
    /// Red on old code (amount jumps to the clamp max).</summary>
    [SkippableFact]
    public void Dock_restock_leaves_an_unbuyable_base_part_completely_untouched()
    {
        Require.Artwork();
        var (server, bot, shipId) = BootDocked();
        using (bot) using (server)
        {
            var live = Live(server, shipId);
            var ship = live.Ship;
            var core = ship.Mission!.Core;
            var side = ship.Mission.Sides.First(s => s.Id == ship.SideId);

            // A free part with non-zero required techs the side does NOT have.
            var candidates = core.PartTypes.Values
                .Where(p => p.Price == 0 && p.TtbmRequired.Any(b => b != 0))
                .Where(p => !TechTreeBitMask.RequiredTechsBuyable(p.TtbmRequired, null, side.Techs))
                .ToList();
            Skip.If(candidates.Count == 0, "corpus needs a free part with techs the starting side lacks");
            var part = candidates[0];

            Assert.True(ship.MountPart(part, 1, 0, ExpandedPartData.FullyMounted) is not null);
            Assert.Equal(1, ship.Parts.Single(p => p.PartId == part.PartId).Amount);

            Restock(server, live);

            var after = ship.Parts.Single(p => p.PartId == part.PartId);
            Assert.Equal(1, after.Amount);   // old code: short.MaxValue (amount reset ran outside the tech check)
            Console.WriteLine($"P1140-C07: unbuyable base part {part.PartId} kept its amount ({after.Amount}) through the restock");
        }
    }

    // ── C-08 (restock behaviour) — stop at the first locked successor ─────

    /// <summary>⭐ P1140 C-08 — the restock's successor walk must STOP at the
    /// first locked successor (RefillPart, FedSrv.CPP:12596-12602), not pass
    /// through it like the buy gate's Station::GetSuccessor walk
    /// (stationIGC.h:398-433). With a side mask that unlocks A and C but locks
    /// the intermediate B, the mounted A must stay A. Red on old code (the
    /// pass-through walk jumped A straight to C).</summary>
    [SkippableFact]
    public void Dock_restock_does_not_jump_over_a_locked_intermediate_successor()
    {
        Require.Artwork();
        // Find a chain + mask (A and C buyable, locked middle B) AND a hull that
        // mounts both A and C at mount 0 — so the OLD code's jump to C really
        // would mount, making this a genuine fail-first.
        var probeCore = StaticCore.Load(IgcReader.ParseFile(Path.Combine(ArtRoot, "PCore001.igc")));
        var chains = FindLockedMiddleChains(probeCore);
        Skip.If(chains.Count == 0, "corpus has no A→B→C part chain with a lockable middle");

        (DataPartTypeIGC A, DataPartTypeIGC B, DataPartTypeIGC C, TechTreeBitMask Mask)? chosen = null;
        short hullId = -1;
        foreach (var (a, b, c, mask) in chains)
        {
            var hulls = probeCore.HullTypes.Values
                .Where(h => h.GroupId >= 0 && h.CanMountPart(a, 0) && h.CanMountPart(c, 0))
                .OrderBy(h => h.HullId).ToList();
            if (hulls.Count == 0) continue;
            chosen = (a, b, c, mask);
            hullId = hulls[0].HullId;
            break;
        }
        Skip.If(chosen is null, "no chain whose base and far successor one hull mounts at mount 0");
        var (av, bv, cv, maskV) = chosen!.Value;

        var (server, bot, shipId) = BootDocked((core, _) => core.HullTypes[hullId]);
        using (bot) using (server)
        {
            var live = Live(server, shipId);
            var ship = live.Ship;
            var side = ship.Mission!.Sides.First(s => s.Id == ship.SideId);
            side.DevelopmentTechs = maskV;   // A buyable, B locked, C buyable
            Skip.If(TechTreeBitMask.RequiredTechsBuyable(bv.TtbmRequired, null, side.Techs),
                "the docked station's building techs unlock the middle — no discriminating scenario");

            Assert.True(ship.MountPart(av, 1, 0, ExpandedPartData.FullyMounted) is not null);
            Restock(server, live);

            var mounted = ship.Parts.Single(p => p.MountId == 0 && (p.PartId == av.PartId || p.PartId == cv.PartId));
            Assert.Equal(av.PartId, mounted.PartId);   // old code: cv.PartId — jumped the locked B
            Console.WriteLine($"P1140-C08: restock kept {av.PartId} (locked middle {bv.PartId} stopped the walk; buy-gate walk would have reached {cv.PartId})");
        }
    }

    /// <summary>Qualifying A→B→C chains: mask = A's reqs | C's reqs makes A and C
    /// buyable by construction; B stays locked exactly when it requires a bit
    /// neither A nor C requires.</summary>
    internal static List<(DataPartTypeIGC A, DataPartTypeIGC B, DataPartTypeIGC C, TechTreeBitMask Mask)> FindLockedMiddleChains(StaticCore core, int max = 32)
    {
        var results = new List<(DataPartTypeIGC, DataPartTypeIGC, DataPartTypeIGC, TechTreeBitMask)>();
        foreach (var a in core.PartTypes.Values)
        {
            if (a.SuccessorPartId < 0 || !core.PartTypes.TryGetValue(a.SuccessorPartId, out var b)) continue;
            if (b.SuccessorPartId < 0 || !core.PartTypes.TryGetValue(b.SuccessorPartId, out var c)) continue;
            var maskBytes = new byte[TechTreeBitMask.ByteCount];
            for (int i = 0; i < TechTreeBitMask.ByteCount; i++)
            {
                byte ab = i < a.TtbmRequired.Length ? a.TtbmRequired[i] : (byte)0;
                byte cb = i < c.TtbmRequired.Length ? c.TtbmRequired[i] : (byte)0;
                maskBytes[i] = (byte)(ab | cb);
            }
            var mask = new TechTreeBitMask(maskBytes);
            if (!TechTreeBitMask.RequiredTechsBuyable(a.TtbmRequired, null, mask)) continue;
            if (TechTreeBitMask.RequiredTechsBuyable(b.TtbmRequired, null, mask)) continue;   // B must stay locked
            if (!TechTreeBitMask.RequiredTechsBuyable(c.TtbmRequired, null, mask)) continue;
            results.Add((a, b, c, mask));
            if (results.Count >= max) break;
        }
        return results;
    }
}
