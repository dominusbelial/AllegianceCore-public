using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Platform;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1149 — the client hangar/shop parity gaps: default cargo fill
/// (clintlib.h:2143-2296), same-hull RestoreLoadout (clintlib.h:1480-1636),
/// custom loadout slots on disk (clintlib.h:1903-1975), and the turret gunner
/// seat (load.cpp:176-205).
/// </summary>
public class P1149LoadoutClientParityTests
{
    private static readonly string ArtRoot = ExternalPaths.Resolve(ExternalResourceKind.Artwork);

    private static readonly Lazy<ShopCatalog> LazyRaw = new(() =>
        ShopCatalog.TryLoad(ArtRoot)
        ?? throw new InvalidOperationException($"PCore001.igc not loadable from {ArtRoot}"));

    private static ShopCatalog Raw => LazyRaw.Value;

    private static DataHullTypeIGC Hull(short id) => Raw.Hulls.First(h => h.HullId == id);

    private static DataPartTypeIGC Part(short id)
    {
        if (Raw.Core!.PartTypes.TryGetValue(id, out var p)) return p;
        if (Raw.Core.TryBuildExpendableLauncher(id, out p)) return p;
        throw new InvalidOperationException($"part {id} not in core");
    }

    private static ExpandedPartData P(short partId, int signedMount, short amount) =>
        new(partId, amount, unchecked((byte)(sbyte)signedMount), ExpandedPartData.FullyMounted);

    private static (short PartId, int Mount, short Amount)[] Shape(IEnumerable<ExpandedPartData> parts) =>
        parts.Select(p => (PartId: p.PartId, Mount: (int)unchecked((sbyte)p.MountId), Amount: p.Amount))
            .OrderBy(x => x.Mount).ThenBy(x => x.PartId).ThenBy(x => x.Amount).ToArray();

    private static (short PartId, int Mount, short Amount)[] Expect(params (short PartId, int Mount, short Amount)[] parts) =>
        parts.OrderBy(x => x.Mount).ThenBy(x => x.PartId).ThenBy(x => x.Amount).ToArray();

    private static ExpandedPartData[] CargoOf(ShopModel shop) =>
        shop.ChosenParts.Where(p => unchecked((sbyte)p.MountId) < 0).ToArray();

    private static ShopModel DefaultOn(short hullId, ShopCatalog? catalog = null)
    {
        var shop = new ShopModel(catalog ?? Raw, hullId, Array.Empty<ExpandedPartData>());
        shop.ApplyDefaultLoadout();
        return shop;
    }

    // ── item 1: native BuyDefaultLoadout cargo fill ──────────────────────────

    /// <summary>
    /// ⭐ Lxy Scout (92, non-combat scout): the cargo hold is filled in native
    /// order from mount -5 to -1: nanite successor, ammo pack (ammo weapon PW Gat
    /// Gun), prox mine successor (scout branch, hull mounts it), then spare
    /// missiles in the remaining slots. Amounts are the native SetAmount clamps:
    /// nanite 0x7fff, ammo pack hull.MaxAmmo 800, prox 6/2=3, missile 20/5=4.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Default_loadout_fills_the_cargo_hold_in_native_order_and_amounts()
    {
        Require.Artwork();
        var shop = DefaultOn(92);

        // Native order: -5 nanite, -4 ammo, -3 prox, -2/-1 spare missiles.
        Assert.Equal(Expect(
                (223, -5, 32767),      // ER Nanite 3 (GetSuccessor(91))
                (24, -4, 800),         // Ammo pack, hull.MaxAmmo
                (57, -3, 3),           // Prox Mine 3 (GetSuccessor(59)), dispenser 6 / size 2
                (98, -2, 4),           // MRM Seek 1 QL spare, magazine 20 / size 5
                (98, -1, 4)),
            Shape(CargoOf(shop)));

        // All cargo parts are priced 0 in PCore001, so the shown total still
        // matches the server's new-ship value.
        Assert.Equal(Hull(92).Price, shop.NewLoadoutValue);
    }

    /// <summary>
    /// ⭐ Combat Bomber with ammo weapons and no afterburner: two ammo packs
    /// (hull has > 2 weapon mounts), no fuel, and the remaining slots filled with
    /// spare missiles.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Combat_default_fills_ammo_then_spares_without_fuel()
    {
        Require.Artwork();
        var shop = DefaultOn(124);   // Bomber: 4 weapon mounts, max ammo 1200, magazine 60

        Assert.Equal(Expect(
                (24, -5, 1200),
                (24, -4, 1200),
                (157, -3, 4),
                (157, -2, 4),
                (157, -1, 4)),
            Shape(CargoOf(shop)));
        Assert.DoesNotContain(CargoOf(shop), p => p.PartId == 25);   // no afterburner mounted
    }

    /// <summary>
    /// ⭐ Adv Fighter whose default weapon is the energy-only EW Pulse Laser:
    /// fuel packs when an afterburner is mounted (two on a combat ship), no ammo
    /// pack because no mounted weapon consumes ammo.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Fuel_needs_an_afterburner_and_ammo_needs_an_ammo_weapon()
    {
        Require.Artwork();
        var shop = DefaultOn(123);   // Adv Fighter: Hvy Booster + EW Pulse Laser, dispenser, magazine

        Assert.DoesNotContain(CargoOf(shop), p => p.PartId == 24);   // no ammo weapon mounted
        Assert.Equal(Expect(
                (25, -5, 14),          // Fuel pack, hull.MaxFuel 14
                (25, -4, 14),
                (13, -3, 1),           // Mine Pack launcher, dispenser 1 / size 1
                (146, -2, 5),          // MRM Zeus spare, magazine 25 / size 5
                (146, -1, 5)),
            Shape(CargoOf(shop)));
    }

    /// <summary>
    /// ⭐ Parts the station cannot buy are skipped; the later cargo buckets still
    /// fill in native order (missing ammo pack leaves all slots to spare missiles).
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Cargo_parts_the_station_cannot_buy_are_skipped()
    {
        Require.Artwork();
        // Drop the ammo pack (24) from the station's offer list.
        var noAmmoPack = Raw with { Parts = Raw.Parts.Where(p => p.PartId != 24).ToList() };
        var shop = DefaultOn(124, noAmmoPack);

        Assert.DoesNotContain(CargoOf(shop), p => p.PartId == 24);
        Assert.Equal(Expect(
                (157, -5, 4),
                (157, -4, 4),
                (157, -3, 4),
                (157, -2, 4),
                (157, -1, 4)),
            Shape(CargoOf(shop)));

        // Same for the fuel pack on a hull with an afterburner.
        var noFuelPack = Raw with { Parts = Raw.Parts.Where(p => p.PartId != 25).ToList() };
        var advFighter = DefaultOn(123, noFuelPack);
        Assert.DoesNotContain(CargoOf(advFighter), p => p.PartId == 25);
        Assert.Equal(Expect(
                (13, -5, 1),
                (146, -4, 5),
                (146, -3, 5),
                (146, -2, 5),
                (146, -1, 5)),
            Shape(CargoOf(advFighter)));
    }

    // ── item 2: same-hull RestoreLoadout ─────────────────────────────────────

    /// <summary>
    /// ⭐ Docked Adv Fighter (288, no hull successor) with a cached loadout for
    /// 288: the docked mounted gun is re-bought as the station's successor (72),
    /// and the cached loadout fills an empty weapon slot and the cargo hold (pack
    /// clamped to hull.MaxAmmo 900, priced launcher within budget). Native
    /// clintlib.h:1499-1628.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Same_hull_restore_rebuys_mounted_parts_as_successors_and_refills_cargo_and_empty_slots()
    {
        Require.Artwork();
        var allTechDev = TechTreeBitMask.FromBytes(Enumerable.Repeat((byte)0xFF, TechTreeBitMask.ByteCount).ToArray());
        var offer = Raw.FilteredFor(Enumerable.Repeat((byte)0xFF, TechTreeBitMask.ByteCount).ToArray(), allTechDev);
        Assert.Contains(offer.Hulls, h => h.HullId == 288);
        Assert.DoesNotContain(offer.Parts, p => p.PartId == 33);   // obsolete PW Gat Gun 1 hidden
        Assert.Contains(offer.Parts, p => p.PartId == 72);         // PW Gat Gun 3 successor

        var dockedParts = new[] { P(33, 0, 20) };
        var shop = new ShopModel(offer, 288, dockedParts, money: 10000);

        // Cached loadout for the SAME hull (288): a duplicate entry for the mounted
        // gun at 0, an empty weapon slot at 1, and cargo (ammo pack, Sanctuary).
        var cached = new[]
        {
            P(33, 0, 20),
            P(129, 1, 20),
            P(24, -2, 1),
            P(2, -1, 1),
        };
        Assert.True(shop.RestoreSavedLoadout(288, cached));

        Assert.Equal(288, shop.EffectiveHullId);
        Assert.Null(shop.ChosenHullId);
        Assert.True(shop.RestoredAtOpen);

        // Mounted: successor gun at 0 (native BuyPartOnBudget non-launcher amount
        // 0x7fff on this core, price 0) and the cached empty slot 1 refilled.
        var mounted = shop.ChosenParts.Where(p => unchecked((sbyte)p.MountId) >= 0).ToArray();
        Assert.Equal(Expect(
                (72, 0, 32767),
                (129, 1, 32767)),
            Shape(mounted));

        // Cargo refilled from the cached list in native cargo order, clamped to
        // the hull (Adv Fighter 288 MaxAmmo 900; Sanctuary dispenser 1 / size 2 -> 1).
        Assert.Equal(Expect(
                (24, -5, 900),
                (2, -4, 1)),
            Shape(CargoOf(shop)));
    }

    /// <summary>
    /// ⭐ A same-hull restore upgrades the docked hull to its furthest buyable
    /// successor when the station can buy it (clintlib.h:1499-1506): Fighter 121
    /// → Enh Fighter 122 → Adv Fighter 123.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Same_hull_restore_upgrades_the_hull_to_its_buyable_successor()
    {
        Require.Artwork();
        var allTechDev = TechTreeBitMask.FromBytes(Enumerable.Repeat((byte)0xFF, TechTreeBitMask.ByteCount).ToArray());
        var offer = Raw.FilteredFor(Enumerable.Repeat((byte)0xFF, TechTreeBitMask.ByteCount).ToArray(), allTechDev);
        Assert.Contains(offer.Hulls, h => h.HullId == 123);
        Assert.DoesNotContain(offer.Hulls, h => h.HullId == 121);

        var shop = new ShopModel(offer, 121, new[] { P(33, 0, 20) }, money: 0);
        Assert.True(shop.RestoreSavedLoadout(121, new[] { P(33, 0, 20) }));

        Assert.Equal(123, shop.EffectiveHullId);
        Assert.Equal((short)123, shop.ChosenHullId!.Value);
        Assert.True(shop.WillSwapHull);
        Assert.True(shop.RestoredAtOpen);
        // The docked gun came back as its successor with the native restore
        // amount (BuyPartOnBudget 0x7fff, not the default-mount 20).
        Assert.Contains(shop.ChosenParts, p => p.PartId == 72 && p.MountId == 0 && p.Amount == 32767);
    }

    /// <summary>
    /// ⭐ Budget = money + docked ship value, minus the successor hull's price.
    /// A Lxy Scout ($500) with $100 buys exactly one Sanctuary ($100) from the
    /// cached cargo (6/2=3 would cost $300), then budget 0 drops the second copy.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Same_hull_restore_budget_stops_the_refill_as_native()
    {
        Require.Artwork();
        var shop = new ShopModel(Raw, 92, Array.Empty<ExpandedPartData>(), money: 100);
        var cached = new[]
        {
            P(2, -2, 1),    // Sanctuary ($100, dispenser capacity 6 / size 2 -> 3)
            P(2, -1, 1),
        };

        Assert.True(shop.RestoreSavedLoadout(92, cached));

        Assert.Equal(92, shop.EffectiveHullId);
        var cargo = CargoOf(shop);
        var sanctuary = Assert.Single(cargo);
        Assert.Equal((short)2, sanctuary.PartId);
        Assert.Equal((short)1, sanctuary.Amount);       // budget 100 / price 100
        Assert.Equal(-5, (int)unchecked((sbyte)sanctuary.MountId));   // cargo starts at -5
    }

    /// <summary>
    /// ⭐ A mounted part the station no longer sells is re-used from the docked
    /// ship with its old amount (clintlib.h:1528-1555), not dropped.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Same_hull_restore_reuses_an_unbuyable_mounted_part()
    {
        Require.Artwork();
        // Item the MRM Seek 1 QL launcher's whole successor chain from the station.
        var offered = Raw with
        {
            Launchers = Raw.Launchers!.Where(l => l.Part.PartId is not (98 or 99 or 102)).ToList(),
        };
        var docked = new[] { P(98, 0, 4) };
        var shop = new ShopModel(offered, 92, docked, money: 0);

        Assert.True(shop.RestoreSavedLoadout(92, docked));

        var gun = Assert.Single(shop.ChosenParts, p => p.PartId == 98);
        Assert.Equal((short)4, gun.Amount);
        Assert.Equal(0, (int)unchecked((sbyte)gun.MountId));
    }

    /// <summary>
    /// ⭐ A cached loadout for a DIFFERENT hull does not take the same-hull
    /// branch: the docked ship's mounted parts are not copied into it.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_different_hull_does_not_take_the_same_hull_branch()
    {
        Require.Artwork();
        var docked = new[] { P(33, 0, 20) };
        var shop = new ShopModel(Raw, 121, docked, money: 500);

        // Cached head loadout is for Lxy Scout (92), not the docked Fighter (121).
        Assert.True(shop.RestoreSavedLoadout(92, new[] { P(98, 0, 4) }));

        Assert.Equal(92, shop.EffectiveHullId);
        Assert.DoesNotContain(shop.ChosenParts, p => p.PartId == 33);
        Assert.Contains(shop.ChosenParts, p => p.PartId == 98);
    }

    // ── item 4: turret gunner seat (live seating resolver) ───────────────────

    /// <summary>
    /// ⭐ Native's turret paint maps the chosen hull's absolute turret mount back
    /// to the current ship's turret mount
    /// (<c>GetMount() + pht->GetMaxFixedWeapons() - partShipHull->GetMaxFixedWeapons()</c>,
    /// load.cpp:183-185) and draws the seated gunner or <c>&lt;open&gt;</c>
    /// (load.cpp:188-199). The live resolver is HudInventoryPaneBuilder's
    /// ParentId/BoardTurretId seating, wired exactly as Game1 does, in both HUD
    /// styles' shared presentation.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Turret_slot_rows_use_live_seating_and_native_mount_mapping_in_both_styles()
    {
        Require.Artwork();
        // Source ship Gunship 66 (1 fixed + 2 turrets at absolute mounts 1,2);
        // chosen hull Bomber 124 (2 fixed + 2 turrets at absolute mounts 2,3).
        // Native maps chosen mount 2 -> GetMount() + phtMaxFixed - chosenFixed
        // = 2 + 1 - 2 = 1 on the source ship, where the gunner is seated.
        const short SourceHull = 66, ChosenHull = 124;
        short sourceFixed = (short)Hull(SourceHull).MaxFixedWeapons;
        short chosenFixed = (short)Hull(ChosenHull).MaxFixedWeapons;
        Assert.Equal((byte)1, Hull(SourceHull).MaxFixedWeapons);
        Assert.Equal((byte)2, Hull(ChosenHull).MaxFixedWeapons);
        var world = new ClientWorld();
        world.Apply(new ExportShip { ShipId = 10, HullId = SourceHull, SideId = 1, CharacterName = "pilot" });
        world.Apply(new ExportShip { ShipId = 20, HullId = SourceHull, SideId = 1, CharacterName = "Ada" });
        world.Apply(new LoadoutChange
        {
            SidShip = 10, HullId = SourceHull, Parts = [],
            // BoardTurretId is the absolute mount on the source hull (relative
            // turret 0 sits at sourceFixed = 1).
            Passengers = [new PassengerData(20, (byte)sourceFixed)],
        });
        var (_, liveOccupant) = HudInventoryPaneBuilder.SourceShipOccupants(world.Ships, 10);
        Assert.Equal("Ada", liveOccupant(sourceFixed));
        var shop = new ShopModel(Raw, SourceHull, Array.Empty<ExpandedPartData>(), 10000);
        Assert.True(shop.SelectHull(ChosenHull));
        var model = new LoadoutV2Model(shop, Raw.Hulls,
            turretGunner: mount => liveOccupant(LoadoutV2Presentation.GunnerMount(mount, sourceFixed, chosenFixed)));
        var turrets = model.SlotRows.Where(r => r.IsTurret).ToList();
        Assert.Equal(2, turrets.Count);
        Assert.Equal("Ada", turrets[0].GunnerName);
        Assert.Null(turrets[1].GunnerName);

        foreach (var style in new[] { HudStyle.Classic, HudStyle.Modern })
        {
            var frame = LoadoutV2Presentation.Build(model, null, null);
            var turretRows = frame.Slots.Where(r => r.Main.Text.StartsWith("TURRET", StringComparison.Ordinal)).ToArray();
            Assert.Contains(turretRows[0].Detail, t => t.Text == "Gunner: Ada");
            Assert.Contains(turretRows[1].Detail, t => t.Text == "Gunner: <open>");
            // Both HUD styles share the presentation; the renderer's ink tables
            // stay distinct (Classic gold / Modern cyan).
            Assert.NotEqual(LoadoutV2Renderer.ColorFor(LoadoutV2Ink.Accent, style),
                LoadoutV2Renderer.ColorFor(LoadoutV2Ink.Muted, style));
        }
    }

    // ── item 3: custom loadout slots saved per core ─────────────────────────

    private static string NewTempDir(string tag)
    {
        string dir = Path.Combine(Path.GetTempPath(), "p1149-" + tag + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Cleanup(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { }
    }

    /// <summary>
    /// ⭐ Ctrl+digit slots are written to one file per core and read by a fresh
    /// store instance (write → new store → read), while other profile files and
    /// other cores stay untouched.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Custom_loadout_slots_survive_a_restart_per_core_without_touching_other_files()
    {
        Require.Artwork();
        string dir = NewTempDir("slots");
        try
        {
            var fs = new FileProfileStorage();
            string playerPath = Path.Combine(dir, "player.json");
            fs.WriteAllText(playerPath, "{\n  \"Pilot\": \"pilot\"\n}");
            string hudPath = Path.Combine(dir, "hud.json");
            fs.WriteAllText(hudPath, "{\"Style\":\"Classic\"}");
            string playerBefore = fs.ReadAllText(playerPath);
            string hudBefore = fs.ReadAllText(hudPath);

            var store = new ShopCustomLoadouts("PCore001", Raw, fs, dir);
            var savedParts = new[] { P(33, 0, 20), P(24, -1, 800) };
            var shop = new ShopModel(Raw, 288, savedParts, customLoadouts: store);
            shop.SaveCustomLoadoutToSlot(3);
            Assert.True(shop.SaveCustomLoadoutFile());

            string file = Path.Combine(dir, "loadouts_PCore001.json");
            Assert.True(fs.Exists(file));
            Assert.False(fs.Exists(file + ".tmp"));
            Assert.Equal(playerBefore, fs.ReadAllText(playerPath));
            Assert.Equal(hudBefore, fs.ReadAllText(hudPath));

            // Restart: a NEW store instance reads the same core file.
            var restarted = new ShopCustomLoadouts("PCore001", Raw, fs, dir);
            Assert.True(restarted.Has(288, 3));
            var shop2 = new ShopModel(Raw, 288, Array.Empty<ExpandedPartData>(), customLoadouts: restarted);
            shop2.RestoreCustomLoadout(3);
            Assert.Equal(
                Expect((33, 0, 20), (24, -1, 800)),
                Shape(shop2.ChosenParts));

            // One file per core: another core does not see PCore001's slots and
            // writes its own file.
            var other = new ShopCustomLoadouts("PCore002", Raw, fs, dir);
            Assert.False(other.Has(288, 3));
            var otherShop = new ShopModel(Raw, 288, Array.Empty<ExpandedPartData>(), customLoadouts: other);
            otherShop.SaveCustomLoadoutToSlot(1);
            Assert.True(otherShop.SaveCustomLoadoutFile());
            Assert.True(fs.Exists(Path.Combine(dir, "loadouts_PCore002.json")));
            Assert.Equal(playerBefore, fs.ReadAllText(playerPath));
            Assert.Equal(hudBefore, fs.ReadAllText(hudPath));

            // The first core's slots still reload unchanged.
            var again = new ShopCustomLoadouts("PCore001", Raw, fs, dir);
            Assert.True(again.Has(288, 3));
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// ⭐ The browser's ResidentProfileStorage accepts the per-core loadout file
    /// name and round-trips the slots beside player.json/hud.json.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Browser_resident_storage_keeps_custom_loadouts_per_core()
    {
        Require.Artwork();
        var resident = new ResidentProfileStorage();
        resident.WriteAllText("player.json", "{\n  \"Pilot\": \"pilot\"\n}");
        resident.WriteAllText("hud.json", "{\"Style\":\"Modern\"}");

        var store = new ShopCustomLoadouts("PCore001", Raw, resident);
        var shop = new ShopModel(Raw, 288, Array.Empty<ExpandedPartData>(), customLoadouts: store);
        shop.ApplyDefaultLoadout();
        shop.SaveCustomLoadoutToSlot(2);
        Assert.True(shop.SaveCustomLoadoutFile());

        var snapshot = resident.Snapshot();
        Assert.Contains("loadouts_pcore001.json", snapshot.Keys);
        Assert.Equal("{\n  \"Pilot\": \"pilot\"\n}", resident.ReadAllText("player.json"));
        Assert.Equal("{\"Style\":\"Modern\"}", resident.ReadAllText("hud.json"));

        var restarted = new ShopCustomLoadouts("PCore001", Raw, resident);
        Assert.True(restarted.Has(288, 2));
        var shop2 = new ShopModel(Raw, 288, Array.Empty<ExpandedPartData>(), customLoadouts: restarted);
        shop2.RestoreCustomLoadout(2);
        Assert.NotEmpty(shop2.ChosenParts);
    }

    /// <summary>
    /// ⭐ A corrupt, missing, other-core or stale slot file never throws, never
    /// wipes other profile files, and drops hulls/parts the core no longer has.
    /// </summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Corrupt_other_core_and_stale_slot_files_degrade_safely()
    {
        Require.Artwork();
        string dir = NewTempDir("corrupt");
        try
        {
            var fs = new FileProfileStorage();
            string playerPath = Path.Combine(dir, "player.json");
            fs.WriteAllText(playerPath, "{\"Pilot\":\"keep\"}");
            string playerBefore = fs.ReadAllText(playerPath);
            string slotsPath = Path.Combine(dir, "loadouts_PCore001.json");

            // Missing file: empty store, no crash.
            var missing = new ShopCustomLoadouts("PCore001", Raw, fs, dir);
            Assert.False(missing.Has(288, 0));

            // Corrupt JSON: empty store, no crash, other profile files untouched.
            fs.WriteAllText(slotsPath, "{not-json");
            var corrupt = new ShopCustomLoadouts("PCore001", Raw, fs, dir);
            Assert.False(corrupt.Has(288, 0));
            var corruptShop = new ShopModel(Raw, 288, Array.Empty<ExpandedPartData>(), customLoadouts: corrupt);
            corruptShop.RestoreCustomLoadout(0);   // untouched slot -> hull default, no throw
            Assert.NotEmpty(corruptShop.ChosenParts);
            Assert.Equal(playerBefore, fs.ReadAllText(playerPath));

            // Other core's payload (file-name core mismatch): empty store.
            fs.WriteAllText(slotsPath,
                "{\"version\":1,\"core\":\"PCore002\",\"entries\":[{\"slot\":1,\"hullId\":288," +
                "\"parts\":[{\"partId\":33,\"amount\":20,\"mount\":0}]}]}");
            var wrongCore = new ShopCustomLoadouts("PCore001", Raw, fs, dir);
            Assert.False(wrongCore.Has(288, 1));

            // Stale hull and stale part are dropped; the core-known ones remain.
            fs.WriteAllText(slotsPath,
                "{\"version\":1,\"core\":\"PCore001\",\"entries\":[" +
                "{\"slot\":2,\"hullId\":9999,\"parts\":[{\"partId\":33,\"amount\":20,\"mount\":0}]}," +
                "{\"slot\":2,\"hullId\":288,\"parts\":[" +
                "{\"partId\":9999,\"amount\":1,\"mount\":0,\"fractionMounted\":255}," +
                "{\"partId\":33,\"amount\":20,\"mount\":0,\"fractionMounted\":255}," +
                "{\"partId\":24,\"amount\":800,\"mount\":-1,\"fractionMounted\":255}]}]}");
            var stale = new ShopCustomLoadouts("PCore001", Raw, fs, dir);
            Assert.True(stale.Has(288, 2));
            Assert.False(stale.Has(9999, 2));
            var staleShop = new ShopModel(Raw, 288, Array.Empty<ExpandedPartData>(), customLoadouts: stale);
            staleShop.RestoreCustomLoadout(2);
            Assert.Equal(Expect((33, 0, 20), (24, -1, 800)), Shape(staleShop.ChosenParts));
            Assert.Equal(playerBefore, fs.ReadAllText(playerPath));
        }
        finally { Cleanup(dir); }
    }

}
