using System.Diagnostics;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>SM1 — the marks on the sector map: who is counted, which sectors a ripcord, a teleport or a builder can reach, orders, and
/// the two looks. The world is made of the messages of a server, on a real map. No test touches a player profile.</summary>
public sealed class SM1SectorMapTests
{
    private const string Map = "m2xspiderw.igc";
    private const byte Flying = ShipStatusMessage.StateFlying;

    private static SectorMapScene Scene(int teams = 2) { Require.Artwork(); return new(Map, teams); }
    private static SectorMapMarks Marks(SectorMapScene scene, long ms = 10_000, SectorMapContext context = default)
    {
        scene.Update(ms, context);
        return scene.Inputs.Marks;
    }

    // ── who counts ──────────────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(1)] [InlineData(2)] [InlineData(7)] [InlineData(40)]
    public void Every_ship_of_a_team_counts_and_the_teams_do_not_mix(int ships)
    {
        var scene = Scene(6);
        for (short side = 0; side < 6; side++) for (int i = 0; i < ships; i++) scene.Ship(side, scene.Sectors[3]);
        var marks = Marks(scene);
        for (int side = 0; side < 6; side++) Assert.Equal(ships, marks.Count(scene.Sectors[3], side));
        Assert.Equal(1, marks.Count(scene.Sectors[0], 0));   // the own ship
        Assert.Equal(6, marks.Sides);
        Assert.Equal(0, marks.OwnSide);
        Assert.Equal(0, marks.Count(scene.Sectors[3], 6));   // no such team
        Assert.Equal(0, marks.Count(-1, 0));                 // no such sector
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Pods_observers_turrets_and_unknown_hulls_do_not_count_but_docked_ships_do()
    {
        var scene = Scene();
        short at = scene.Sectors[2];
        scene.Ship(1, at, scene.Pod);
        scene.Ship(1, at, state: ShipStatusMessage.StateObserver);
        scene.Ship(1, at, state: ShipStatusMessage.StateTurret);
        scene.Ship(1, at, hull: -1);
        Assert.Equal(0, Marks(scene).Count(at, 1));
        scene.Ship(1, at, state: ShipStatusMessage.StateDocked);
        Assert.Equal(1, Marks(scene, 10_200).Count(at, 1));
        // The own ship too leaves the count while it rides in another one.
        Assert.Equal(1, scene.Inputs.Marks.Count(scene.Sectors[0], 0));
        scene.Status(SectorMapScene.Me, -1, scene.Sectors[0], ShipStatusMessage.StateTurret);
        Assert.Equal(0, Marks(scene, 10_400).Count(scene.Sectors[0], 0));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void An_enemy_counts_only_while_its_sighting_is_current_and_never_where_it_went_unseen()
    {
        var scene = Scene();
        short seen = scene.Sectors[2], hidden = scene.Sectors[5];
        // Known by name only: nobody has said where it is.
        scene.World.Apply(new ExportShip { ShipId = 50, HullId = scene.Fighter, SideId = 1, CharacterName = "Unseen" });
        short enemy = scene.Ship(1, seen);
        var marks = Marks(scene);
        Assert.Equal(1, Total(scene, 1));
        Assert.Equal(1, marks.Count(seen, 1));
        // Lost from sight. This port's server names the sector the ship is in now; the client must not use it.
        scene.Status(enemy, scene.Fighter, hidden, unknown: true);
        Marks(scene, 10_200);
        Assert.Equal(0, Total(scene, 1));
        Assert.Equal((false, seen), (scene.World.Ships[enemy].StatusIsCurrent, scene.World.Ships[enemy].LastSeenSectorId));
        // A second message about the hidden ship does not move it either.
        scene.Status(enemy, scene.Fighter, scene.Sectors[6], unknown: true);
        Assert.Equal(seen, scene.World.Ships[enemy].LastSeenSectorId);
        scene.Status(enemy, scene.Fighter, hidden);
        Assert.Equal(1, Marks(scene, 10_400).Count(hidden, 1));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_dead_ship_leaves_the_count_until_the_next_sighting()
    {
        var scene = Scene();
        short enemy = scene.Ship(1, scene.Sectors[2]);
        scene.World.Apply(new KillShip { ShipId = enemy, BDeathCredit = true, IdCredit = -1, SideIdKiller = 0 });
        Assert.Equal(0, Marks(scene).Count(scene.Sectors[2], 1));
        // Its name being told again is no sighting.
        scene.World.Apply(new ExportShip { ShipId = enemy, HullId = scene.Fighter, SideId = 1, CharacterName = "S" });
        Assert.Equal(0, Marks(scene, 10_200).Count(scene.Sectors[2], 1));
        scene.Status(enemy, scene.Fighter, scene.Sectors[4]);
        Assert.Equal(1, Marks(scene, 10_400).Count(scene.Sectors[4], 1));
    }

    private static int Total(SectorMapScene scene, int side) => scene.Sectors.Sum(s => scene.Inputs.Marks.Count(s, side));

    // ── ripcord, teleport, build sites, orders ──────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Nothing_is_marked_before_a_ripcord()
    {
        var scene = Scene();
        scene.Battle(2, 60);
        Assert.All(scene.Sectors, s => Assert.Equal(SectorReachMark.None, Marks(scene).Reach(s)));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_ripcord_marks_own_stations_and_ships_and_the_chosen_one()
    {
        var scene = Scene();
        short[] at = scene.Sectors;
        short home = scene.Station(0, at[1], DataStationTypeIGC.SabmRipcord);
        scene.Station(1, at[2], DataStationTypeIGC.SabmRipcord);                    // an enemy's
        short carrier = scene.Ship(0, at[3], scene.RipcordHull);
        scene.Ship(1, at[4], scene.RipcordHull);                                     // an enemy's
        scene.Ship(0, at[5], scene.RipcordHull, ShipStatusMessage.StateDocked);      // not in space
        scene.Ship(0, at[6]);                                                        // nothing to ripcord to
        scene.Ship(0, at[1], scene.RipcordHull);                                     // beside the station: the station's mark wins
        scene.Rip(IgcObjectType.Ship, carrier, at[3]);
        var marks = Marks(scene);
        Assert.Equal([SectorReachMark.None, SectorReachMark.Station, SectorReachMark.None, SectorReachMark.ChosenShip, SectorReachMark.None,
            SectorReachMark.None, SectorReachMark.None], at[..7].Select(marks.Reach));
        // The same moment, another target: no waiting for the next count.
        scene.Rip(IgcObjectType.Station, home, at[1]);
        marks = Marks(scene, 10_001);
        Assert.Equal((SectorReachMark.ChosenStation, SectorReachMark.Ship), (marks.Reach(at[1]), marks.Reach(at[3])));
        // The mark is where the target is, whatever sector was asked for.
        scene.Status(carrier, scene.RipcordHull, at[7]);
        scene.Rip(IgcObjectType.Ship, carrier, at[3]);
        marks = Marks(scene, 10_300);
        Assert.Equal((SectorReachMark.None, SectorReachMark.ChosenShip), (marks.Reach(at[3]), marks.Reach(at[7])));
        scene.World.ClearRipcord();
        Assert.All(at, s => Assert.Equal(SectorReachMark.None, Marks(scene, 10_301).Reach(s)));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void An_allys_station_and_ship_are_marked_only_where_the_game_allows_it()
    {
        var scene = Scene(3);
        short[] at = scene.Sectors;
        short home = scene.Station(0, at[1], DataStationTypeIGC.SabmRipcord);
        scene.Station(1, at[2], DataStationTypeIGC.SabmRipcord);
        scene.Ship(1, at[3], scene.RipcordHull);
        scene.Station(2, at[4], DataStationTypeIGC.SabmRipcord);
        scene.World.Apply(new ChangeAlliances { Allies = [0, 0, -1, -1, -1, -1] });
        Assert.True(scene.World.AreAllied(0, 1));
        scene.Rip(IgcObjectType.Station, home, at[1]);
        var marks = Marks(scene);
        Assert.Equal((SectorReachMark.None, SectorReachMark.None), (marks.Reach(at[2]), marks.Reach(at[3])));
        scene.World.Mission!.Params![MissionParamsMsg.BitAllowAlliedRip] = true;
        marks = Marks(scene, 10_200);
        Assert.Equal((SectorReachMark.Station, SectorReachMark.Ship, SectorReachMark.None), (marks.Reach(at[2]), marks.Reach(at[3]), marks.Reach(at[4])));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_probe_that_takes_ripcords_is_marked_once_it_is_open_and_while_it_lasts()
    {
        var scene = Scene();
        double now = 1000;
        scene.World.NowSeconds = () => now;
        var (open, type) = scene.Core.ProbeTypes.First(p => p.Value.DtRipcord >= 0f && p.Value.Lifespan > p.Value.DtRipcord + 20f);
        short plain = scene.Core.ProbeTypes.First(p => p.Value.DtRipcord < 0f).Key;
        void Seed() => scene.World.Apply(new Ping { TimeServer = (uint)(now * 1000) });
        Seed();
        void Probe(short id, short side, short kind, short sector) => scene.World.Apply(new ExportProbe
            { Probe = new(default, (uint)(now * 1000), id, true, kind, side, sector, -1, -1, -1, true) });
        short[] at = scene.Sectors;
        short home = scene.Station(0, at[1], DataStationTypeIGC.SabmRipcord);
        Probe(1, 0, open, at[2]); Probe(2, 0, plain, at[3]); Probe(3, 1, open, at[4]);
        scene.Rip(IgcObjectType.Station, home, at[1]);
        var context = new SectorMapContext(RipcordSeconds: 10f);
        SectorReachMark At(double seconds, int sector, long ms) { now = 1000 + seconds; Seed(); return Marks(scene, ms, context).Reach(at[sector]); }
        if (type.DtRipcord > 1f) Assert.Equal(SectorReachMark.None, At(type.DtRipcord - 1f, 2, 10_000));
        Assert.Equal(SectorReachMark.Station, At(type.DtRipcord + 1f, 2, 10_200));
        Assert.Equal((SectorReachMark.None, SectorReachMark.None), (scene.Inputs.Marks.Reach(at[3]), scene.Inputs.Marks.Reach(at[4])));
        Assert.Equal(SectorReachMark.None, At(type.Lifespan - 5f, 2, 10_400));   // gone before I would arrive
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_teleport_pane_marks_own_stations_in_other_sectors()
    {
        var scene = Scene();
        short[] at = scene.Sectors;
        short dock = scene.Station(0, at[0], DataStationTypeIGC.SabmRestart);
        scene.Station(0, at[1], DataStationTypeIGC.SabmRestart); scene.Station(1, at[2], DataStationTypeIGC.SabmRestart);
        var open = new SectorMapContext(TeleportOpen: true);
        Assert.Equal(SectorReachMark.None, Marks(scene, 10_000, open).Reach(at[1]));   // in space there is nothing to teleport from
        scene.Status(SectorMapScene.Me, scene.Fighter, at[0], ShipStatusMessage.StateDocked, station: dock);
        Assert.Equal(SectorReachMark.None, Marks(scene, 10_200).Reach(at[1]));          // the pane is closed
        var marks = Marks(scene, 10_201, open);
        Assert.Equal([SectorReachMark.None, SectorReachMark.Pickable, SectorReachMark.None], at[..3].Select(marks.Reach));
    }

    private static void Rock(SectorMapScene scene, short id, short sector, short aabm)
    {
        var any = scene.Map.Asteroids[0];
        scene.World.Apply(new ExportAsteroid { Asteroid = any with { AsteroidId = id, ClusterId = sector, AabmCapabilities = aabm } });
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Build_sites_are_the_rocks_the_station_needs_and_a_rock_in_use_is_none()
    {
        var scene = Scene();
        short[] at = scene.Sectors;
        const short plain = DataAsteroidIGC.AabmBuildable, special = DataAsteroidIGC.AabmSpecial;
        Rock(scene, 900, at[1], plain); Rock(scene, 901, at[2], special | plain); Rock(scene, 902, at[3], 0);
        Assert.Equal([SectorReachMark.None, SectorReachMark.None, SectorReachMark.None], at[1..4].Select(Marks(scene).Reach));
        var marks = Marks(scene, 10_001, new(InvestAabm: plain));
        Assert.Equal([SectorReachMark.Pickable, SectorReachMark.Pickable, SectorReachMark.None], at[1..4].Select(marks.Reach));
        // A special rock is asked for by its speciality; the order being given goes before the station being bought.
        marks = Marks(scene, 10_002, new(CommandAabm: special | plain, InvestAabm: plain));
        Assert.Equal([SectorReachMark.None, SectorReachMark.Pickable, SectorReachMark.None], at[1..4].Select(marks.Reach));
        scene.World.Apply(new ExportBuildingEffect { Effect = new(0, 10, 10, default, default, at[2], 901, 1, 1, 1, 1) });
        Assert.Equal(SectorReachMark.None, Marks(scene, 10_300, new(InvestAabm: special)).Reach(at[2]));
        // While ripcording the map is about the ripcord.
        scene.Rip(IgcObjectType.Station, scene.Station(0, at[5], DataStationTypeIGC.SabmRipcord), at[5]);
        Assert.Equal(SectorReachMark.None, Marks(scene, 10_600, new(InvestAabm: plain)).Reach(at[1]));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void An_accepted_order_goes_before_a_queued_one_in_the_same_sector_only()
    {
        var scene = Scene();
        short[] at = scene.Sectors;
        short first = scene.Station(0, at[1], DataStationTypeIGC.SabmRestart), second = scene.Station(0, at[2], DataStationTypeIGC.SabmRestart);
        scene.World.Apply(new QueuedCommandUpdate { CommandId = OrderChange.CidGoto, TargetType = IgcObjectType.Station, TargetId = first });
        Assert.Equal(SectorOrderMark.Queued, Marks(scene).Order(at[1]));
        scene.World.Apply(new OrderChange { ShipID = SectorMapScene.Me, Command = 1, CommandId = OrderChange.CidGoto, ObjectType = IgcObjectType.Station, ObjectID = second });
        var marks = Marks(scene, 10_001);
        if (scene.World.MyQueuedCommand is not null) Assert.Equal(SectorOrderMark.Queued, marks.Order(at[1]));
        Assert.Equal(SectorOrderMark.Accepted, marks.Order(at[2]));
        scene.World.Apply(new QueuedCommandUpdate { CommandId = OrderChange.CidDefend, TargetType = IgcObjectType.Station, TargetId = second });
        Assert.Equal(SectorOrderMark.Accepted, Marks(scene, 10_002).Order(at[2]));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void An_order_to_a_ship_leads_to_where_it_was_last_seen()
    {
        var scene = Scene();
        short enemy = scene.Ship(1, scene.Sectors[4]);
        scene.World.Apply(new OrderChange { ShipID = SectorMapScene.Me, Command = 1, CommandId = OrderChange.CidAttack, ObjectType = IgcObjectType.Ship, ObjectID = enemy });
        Assert.Equal(SectorOrderMark.Accepted, Marks(scene).Order(scene.Sectors[4]));
        scene.Status(enemy, scene.Fighter, scene.Sectors[6], unknown: true);
        var marks = Marks(scene, 10_200);
        Assert.Equal(SectorOrderMark.None, marks.Order(scene.Sectors[6]));   // it would give the ship away
        if (scene.World.MyAcceptedCommand is not null) Assert.Equal(SectorOrderMark.Accepted, marks.Order(scene.Sectors[4]));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Ordering_a_builder_asks_for_its_rock()
    {
        var scene = Scene();
        using var chat = new P1127ChatFixture();
        chat.Head.Set("_shopCatalog", scene.Catalog);
        var station = scene.Core.StationTypes.Values.First(t => (t.AabmBuild & ~DataAsteroidIGC.AabmBuildable) != 0
            && scene.Core.DroneTypes.ContainsKey(t.ConstructionDroneTypeId));
        short hull = scene.Core.DroneTypes[station.ConstructionDroneTypeId].HullTypeId;
        chat.World.Apply(new ExportShip { ShipId = 40, HullId = hull, SideId = 0, CharacterName = "Builder" });
        chat.World.Apply(new PlayerInfo { ShipId = 40, ISide = 0, CharacterName = "Builder", PilotType = Ship.PilotTypeBuilder });
        short Asked() => ((SectorMapContext)chat.Head.Call("SectorMapContextNow", chat.World)!).CommandAabm;
        short builds = (short)chat.Head.Call("BuilderOrdersAbm", hull)!;
        Assert.NotEqual(0, builds);
        Assert.Equal(0, Asked());
        chat.Head.Set("_commandGroup", new List<Game1.AutopilotTarget>());
        chat.Head.Set("_commandee", new Game1.AutopilotTarget(Game1.TargetKind.Ship, 40, "Builder"));
        chat.Head.Set("_composeState", NativeComposeState.Command);
        Assert.Equal(builds, Asked());
        chat.Head.Set("_composeState", NativeComposeState.NotComposing);
        Assert.Equal(0, Asked());
    }

    // ── counting costs little, and says when something changed ──────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_world_is_counted_five_times_a_second_and_a_change_starts_a_pulse()
    {
        var scene = Scene();
        short at = scene.Sectors[3];
        var marks = Marks(scene);
        for (int ms = 10_010; ms < 11_000; ms += 10) Marks(scene, ms);
        Assert.Equal(5, marks.Refreshes);
        Assert.True(marks.SinceChange(at, 1) > 1_000_000);   // the first count is no change
        scene.Ship(1, at);
        Marks(scene, 11_200);
        Assert.Equal(0, marks.SinceChange(at, 1));
        scene.Ship(1, at);
        Marks(scene, 11_600);
        Assert.Equal((2, 400L), (marks.Count(at, 1), marks.SinceChange(at, 1)));   // the number at once, the next pulse later
        scene.Ship(1, at);
        Marks(scene, 13_000);
        Assert.Equal(0, marks.SinceChange(at, 1));
    }

    // ── the looks ───────────────────────────────────────────────────────

    [Fact]
    public void A_is_the_default_and_every_unknown_value_falls_back_to_it()
    {
        Assert.Equal(SectorMapLook.Plates, SectorMapMarkFrame.LookOf(null));
        var options = new VisualOptions();
        Assert.Equal(SectorMapLook.Plates, SectorMapMarkFrame.LookOf(options));
        foreach (int index in new[] { -1, 2, 99 })
        {
            options.SetChoice(VisualFlags.SectorMapLookKey, 0);
            Assert.Equal(SectorMapLook.Classic, SectorMapMarkFrame.LookOf(options));
            options.SetChoice(VisualFlags.SectorMapLookKey, index);
            Assert.Equal(SectorMapLook.Plates, SectorMapMarkFrame.LookOf(options));
        }
        foreach (string bad in new[] { "\"b\"", "7", "true", "null" })
            Assert.Equal(SectorMapLook.Plates, SectorMapMarkFrame.LookOf(JsonSerializer.Deserialize<VisualOptions>($$"""{"sectorMap.look":{{bad}}}""")));
        Assert.Equal(Enum.GetValues<SectorMapLook>().Length, VisualFlags.Find(VisualFlags.SectorMapLookKey)!.Choices!.Length);
    }

    [Theory]
    [InlineData("classic", SectorMapLook.Classic)]
    [InlineData("A", SectorMapLook.Plates)]
    public void A_look_is_chosen_by_name_and_survives_the_profile(string name, SectorMapLook look)
    {
        Assert.Equal(look, SectorMapMarkFrame.LookOf(VisualOptions.Resolve(null, "sectorMap.look=" + name, out var warnings)));
        Assert.Empty(warnings);
        var profile = JsonSerializer.Deserialize<VisualOptions>($$"""{"sectorMap.look":"{{name}}"}""")!;
        Assert.Equal(look, SectorMapMarkFrame.LookOf(JsonSerializer.Deserialize<VisualOptions>(JsonSerializer.Serialize(profile))));
        Assert.DoesNotContain("sectorMap.look", JsonSerializer.Serialize(new VisualOptions()));
    }

    [Fact]
    public void Native_pictures_blink_only_for_the_chosen_sector()
    {
        Assert.Equal(("sectortargetbmp", "sectorqueuedbmp", null), (SectorMapMarkPainter.OrderPicture(SectorOrderMark.Accepted),
            SectorMapMarkPainter.OrderPicture(SectorOrderMark.Queued), SectorMapMarkPainter.OrderPicture(SectorOrderMark.None)));
        foreach (bool on in new[] { true, false })
        {
            Assert.Null(SectorMapMarkPainter.ReachPicture(SectorReachMark.None, on));
            Assert.Equal("sectorripcordbmp", SectorMapMarkPainter.ReachPicture(SectorReachMark.Ship, on));
            Assert.Equal("sectorripcordbmp", SectorMapMarkPainter.ReachPicture(SectorReachMark.Pickable, on));
            Assert.Equal("sectorripcordstationbmp", SectorMapMarkPainter.ReachPicture(SectorReachMark.Station, on));
            Assert.Equal(on ? "sectorripcordtargetbmp" : "sectorripcordbmp", SectorMapMarkPainter.ReachPicture(SectorReachMark.ChosenShip, on));
            Assert.Equal(on ? "sectorripcordstationtargetbmp" : "sectorripcordstationbmp", SectorMapMarkPainter.ReachPicture(SectorReachMark.ChosenStation, on));
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Natives_pictures_exist_and_are_shipped()
    {
        Require.Artwork();
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AllegianceCore.slnx"))) root = Path.GetDirectoryName(root)!;
        var shipped = File.ReadLines(Path.Combine(root, "packaging/artwork-manifest.txt")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string name in new[] { "sectortargetbmp", "sectorqueuedbmp", "sectorripcordbmp", "sectorripcordtargetbmp", "sectorripcordstationbmp", "sectorripcordstationtargetbmp" })
        {
            Assert.True(File.Exists(Path.Combine(SectorMapScene.Art, name + ".mdl")), name);
            Assert.Contains(name + ".mdl", shipped);
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(false)] [InlineData(true)]
    public void Six_teams_keep_six_colours_that_stand_out_from_the_map(bool colorBlind)
    {
        var scene = Scene(6);
        var colors = new Color[6];
        SectorMapColors.Resolve(Marks(scene), colorBlind, adjust: true, colors);
        for (int i = 0; i < 6; i++)
        {
            Assert.True(SectorMapColors.Luminance(colors[i]) >= SectorMapColors.Bright, $"team {i}: {colors[i]}");
            for (int j = 0; j < i; j++) Assert.True(SectorMapColors.Distance(colors[i], colors[j]) >= SectorMapColors.Apart, $"{i} and {j}: {colors[i]} {colors[j]}");
            // The number reads on its plate.
            float plate = SectorMapColors.Luminance(colors[i]), ink = SectorMapColors.Luminance(SectorMapColors.Ink(colors[i]));
            Assert.True((Math.Max(plate, ink) + .05f) / (Math.Min(plate, ink) + .05f) >= 4f, $"team {i}: {colors[i]}");
        }
    }

    [Fact]
    public void Plates_and_bars_grow_with_the_ships_and_fit_the_map()
    {
        int last = 0;
        foreach (int ships in new[] { 1, 2, 7, 10, 40 }) { int width = SectorMapMarkPainter.PlateWidth(ships, 15); Assert.True(width >= last); last = width; }
        Assert.True(SectorMapMarkPainter.PlateWidth(100, 15) > SectorMapMarkPainter.PlateWidth(40, 15));   // room for a third figure
        Assert.True(SectorMapMarkPainter.BarWidth(8, 2) > SectorMapMarkPainter.BarWidth(1, 2));             // native stops at seven
        Assert.Equal(SectorMapMarkPainter.BarWidth(40, 2), SectorMapMarkPainter.BarWidth(400, 2));
        Assert.InRange(SectorMapMarkPainter.PlateHeight(false, 2160, 1000), SectorMapMarkPainter.PlateHeight(false, 1080, 1000) + 1, 40);
        Assert.False(SectorMapMarkPainter.Crowded(2, 12, 26f));
        Assert.True(SectorMapMarkPainter.Crowded(6, 12, 26f));
    }

    /// <summary>On a graphics device, with 400 ships and two and six teams: the count and both looks of both maps allocate nothing and stay
    /// within their time.</summary>
    [Trait("Requires", "Gpu")]
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public async Task Counting_and_drawing_400_ships_allocates_nothing()
    {
        Require.Artwork();
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AllegianceCore.slnx"))) root = Path.GetDirectoryName(root)!;
        string tool = Path.Combine(root, "tools/sm1-sector-map-proof/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/sm1-sector-map-proof.dll");
        Skip.IfNot(File.Exists(tool), "tools/build-tools.sh has not built sm1-sector-map-proof");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(tool); start.ArgumentList.Add("check");
        // Offscreen is fine here: the check draws into its own render targets, not into the window.
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        start.Environment[ExternalPaths.EnvVar(ExternalResourceKind.Artwork)] = SectorMapScene.Art;
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("SM1 check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("SM1_CHECK_PASS", output);
    }
}
