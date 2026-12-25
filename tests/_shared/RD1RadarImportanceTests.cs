using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.TestInfra;

/// <summary>RD1 — the radar keeps what native keeps, and the order arrow points everywhere. Runs against the desktop and
/// the browser client, on the real roster and the real arrow. The expected values are written here from native's code; no
/// rule of the port is asked for them.</summary>
[Collection("P1125")]
public sealed class RD1RadarImportanceTests
{
    // One contact per kind that matters to nobody, and the modes (All, Default, Target, None) in which native draws it.
    // Native: ship radarimage.cpp:736-780, station :782-817, missile :819-832, probe and mine :834-873, treasure :877-900,
    // rock :903-945, warp :947-963; None draws none of them (:724-731).
    private static readonly (HudContactKind Kind, short Id, SimVec At, string Shown)[] Ordinary =
    [
        (HudContactKind.Ship, 700, new(-60, 30, -500), "AD"),            // own side
        (HudContactKind.Station, 701, new(3000, 0, -200), "AD"),         // own side, outside the view
        (HudContactKind.Warp, 702, new(80, 40, -500), "ADT"),
        (HudContactKind.Missile, 703, new(-90, 50, -500), "A"),          // aimed at the other side
        (HudContactKind.Probe, 704, new(110, 60, -500), "AD"),           // own side
        (HudContactKind.Mine, 705, new(-130, 70, -500), "AD"),           // own side
        (HudContactKind.Treasure, 706, new(150, 80, -500), "A"),         // of no use to the pilot
        (HudContactKind.Asteroid, 707, new(-1500, 90, -4000), "AD"),     // a named rock beyond 1000 m
    ];

    public static TheoryData<string, string, string, string> EveryKindModeAndReason()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (string style in new[] { "Classic", "Modern" })
            foreach (var (kind, _, _, _) in Ordinary)
                foreach (string mode in Enum.GetNames<RadarMode>())
                    foreach (string reason in new[] { "none", "target", "accepted", "queued", "threat", "flag", "artifact", "highlight" })
                        if (Possible(kind, reason)) data.Add(style, kind.ToString(), mode, reason);
        return data;
    }

    // Only a ship can be named as attacker on the wire or carry a flag here; only a treasure is a flag lying in space
    // (:638-641); the client has no way to pick a missile or a mine field as target.
    private static bool Possible(HudContactKind kind, string reason) => reason switch
    {
        "threat" or "flag" or "artifact" => kind == HudContactKind.Ship,
        "highlight" => kind == HudContactKind.Treasure,
        "target" => kind is not (HudContactKind.Missile or HudContactKind.Mine),
        _ => true,
    };

    [Theory]
    [MemberData(nameof(EveryKindModeAndReason))]
    public void A_contact_that_matters_shows_in_every_mode_and_any_other_as_native(string style, string kindName, string modeName, string reason)
    {
        var (kind, id, at, shown) = Ordinary.Single(o => o.Kind.ToString() == kindName);
        using var f = new P1125TargetFixture(1920, 1080, "Chase", style);
        P1126RadarFixture.Seed(f);
        Clear(f);
        Add(f, kind, id, at, flag: reason == "highlight");
        Give(f, kind, id, reason);
        f.Head.Set("_radarMode", Enum.Parse<RadarMode>(modeName));

        var contact = Find(f, new P1126RadarFixture(f), kind, at);

        // radarimage.cpp:704-711: any of the reasons gives the icon before the mode is read.
        char letter = modeName == "Minimal" ? 'M' : modeName[0];
        Assert.Equal(reason != "none" || shown.Contains(letter), contact is not null);
        if (contact is not { } c) return;
        Assert.Equal(reason == "target", c.Selected);
        Assert.Equal(reason == "accepted", c.AcceptedOrder);
        Assert.Equal(reason == "queued", c.QueuedOrder);
        Assert.Equal(reason == "threat", c.Threat);
        Assert.Equal(reason == "flag", c.CarriedFlag);
        Assert.Equal(reason == "artifact", c.CarriedArtifact);
        Assert.Equal(reason == "highlight", c.Highlight);
    }

    [Theory]
    [InlineData("Cockpit", false)]
    [InlineData("Chase", true)]
    [InlineData("Command", false)]
    public void The_rule_holds_in_every_view_and_on_the_round_radar(string camera, bool round)
    {
        foreach (string style in new[] { "Classic", "Modern" })
            foreach (var mode in Enum.GetValues<RadarMode>())
            {
                using var f = new P1125TargetFixture(1920, 1080, camera, style);
                P1126RadarFixture.Seed(f);
                Clear(f);
                ((HudSettings)f.Head.Get("_hudSettings")!).RoundRadar = round;
                foreach (var o in Ordinary) Add(f, o.Kind, o.Id, o.At);
                Give(f, HudContactKind.Ship, 700, "flag");
                Give(f, HudContactKind.Station, 701, "accepted");
                Give(f, HudContactKind.Probe, 704, "queued");
                f.Head.Set("_radarMode", mode);
                var roster = new P1126RadarFixture(f);
                Assert.True(Find(f, roster, HudContactKind.Ship, Ordinary[0].At)?.CarriedFlag);
                Assert.True(Find(f, roster, HudContactKind.Station, Ordinary[1].At)?.AcceptedOrder);
                Assert.True(Find(f, roster, HudContactKind.Probe, Ordinary[4].At)?.QueuedOrder);
                if (mode == RadarMode.Minimal)   // these three and the own ship, nothing else
                    Assert.Equal(3, roster.Contacts.Count(c => !c.IsSelf && !c.Highlight));
            }
    }

    [Theory]
    [InlineData(RadarReasons.None, false, false)]
    [InlineData(RadarReasons.Target, true, true)]
    [InlineData(RadarReasons.Accepted, true, true)]
    [InlineData(RadarReasons.Queued, true, false)]   // the one difference between :704-711 and :1094
    [InlineData(RadarReasons.Threat, true, true)]
    [InlineData(RadarReasons.Flag, true, true)]
    [InlineData(RadarReasons.Artifact, true, true)]
    [InlineData(RadarReasons.Highlight, true, true)]
    public void The_two_lists_are_natives(RadarReasons reason, bool important, bool bright)
    {
        Assert.Equal(important, RadarImportance.IsImportant(reason));
        Assert.Equal(bright, RadarImportance.IsFullBright(reason));
    }

    [Fact]
    public void An_attacker_nobody_sees_stays_off_the_radar_until_it_is_seen()
    {
        foreach (var mode in Enum.GetValues<RadarMode>())
        {
            using var f = new P1125TargetFixture();
            P1126RadarFixture.Seed(f);
            var at = new SimVec(-60, 30, -500);
            f.AddShip(700, 1, 1, at, default);
            Hit(f, 700);
            Status(f, 700, unknown: true);
            f.Head.Set("_radarMode", mode);
            Assert.Null(Find(f, new P1126RadarFixture(f), HudContactKind.Ship, at));      // CanSee, radarimage.cpp:588
            f.AddShip(700, 1, 1, at, default);
            Assert.True(Find(f, new P1126RadarFixture(f), HudContactKind.Ship, at)?.Threat);
        }
    }

    [Fact]
    public void An_attacker_is_never_faded_in()
    {
        using var f = new P1125TargetFixture();
        var at = new SimVec(0, 0, -200);
        f.AddShip(910, 1, 1, at, default);
        double now = 500;
        f.World.NowSeconds = () => now;
        f.World.UpdateOwnSight(new Dictionary<short, DataHullTypeIGC>
            { [1] = default(DataHullTypeIGC) with { HullId = 1, Length = 20, ScannerRange = 1000, Signature = 1 } }, default, new(0, 0, 1));
        ((VisualOptions)f.Head.Get("_visuals")!).SetToggle(VisualFlags.ContactMarkerFadeKey, true);
        f.Head.Set("_radarMode", RadarMode.All);
        Assert.Equal(0.25f, Find(f, new P1126RadarFixture(f), HudContactKind.Ship, at)!.Value.Fade);
        Hit(f, 910);
        Assert.Equal(1f, Find(f, new P1126RadarFixture(f), HudContactKind.Ship, at)!.Value.Fade);
    }

    [Fact]
    public void Docking_and_a_new_hull_forget_the_attackers()
    {
        using var f = new P1125TargetFixture();
        void Attack() => Hit(f, 102);

        Attack();
        Assert.True(Seen(f));
        f.World.Apply(new ShipStatusMessage { ShipId = 10, HullId = 1, SectorId = -1, StationId = 20, ParentId = -1, State = ShipStatusMessage.StateDocked });
        f.Head.Call("UpdateHostileTracking");
        Assert.False(Seen(f));                                                            // shipIGC.h:453
        Status(f, 10);
        Attack();
        Assert.True(Seen(f));
        f.World.Apply(new ExportShip { ShipId = 10, HullId = 5, SideId = 0, CharacterName = "Ship 10" });
        f.Head.Call("UpdateHostileTracking");
        Assert.False(Seen(f));                                                            // shipIGC.cpp:1357

        static bool Seen(P1125TargetFixture fixture)
        {
            fixture.Head.Set("_radarMode", RadarMode.All);
            return Built(fixture).Contacts.Any(c => c.Threat);
        }
    }

    [Fact]
    public void An_order_into_another_sector_marks_the_aleph_on_the_way()
    {
        using var f = new P1125TargetFixture();
        P1126RadarFixture.Seed(f);
        f.World.Apply(new ExportStation { Station = new([0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 2, 1, 777, 1, 255, 255, "Far base") });
        f.Head.Set("_radarMode", RadarMode.Minimal);
        Assert.DoesNotContain(Built(f).Contacts, c => c.Kind == HudContactKind.Warp);
        Order(f, IgcObjectType.Station, 777, OrderChange.CmdAccepted);                     // radarimage.cpp:535-568
        Assert.True(Assert.Single(Built(f).Contacts, c => c.Kind == HudContactKind.Warp).AcceptedOrder);
    }

    [Fact]
    public void An_order_at_a_gunner_marks_the_ship_he_sits_in()
    {
        using var f = new P1125TargetFixture();
        P1126RadarFixture.Seed(f);
        Clear(f);
        f.World.Apply(new ShipStatusMessage { ShipId = 101, HullId = 1, SectorId = 1, StationId = -1, ParentId = 110, State = ShipStatusMessage.StateTurret });
        Order(f, IgcObjectType.Ship, 101, OrderChange.CmdAccepted);
        f.Head.Set("_radarMode", RadarMode.Minimal);
        Assert.Equal("Ship 110", Assert.Single(Built(f).Contacts, c => c.AcceptedOrder).Name);
    }

    [Theory]
    [InlineData("Minimal")]
    [InlineData("Target")]
    [InlineData("All")]
    public void Two_hundred_a_side_build_without_garbage(string mode)
    {
        using var f = new P1125TargetFixture();
        P1126RadarFixture.Seed(f, true);
        for (short i = 0; i < 400; i++)
            f.AddShip((short)(1000 + i), 1, (short)(i % 2), new(i * 7 - 1400, i % 9 * 30, -300 - i * 5), default);
        f.World.Apply(new ExportStation { Station = new([0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 2, 1, 777, 1, 255, 255, "Far base") });
        Order(f, IgcObjectType.Station, 777, OrderChange.CmdAccepted);
        for (short i = 0; i < 40; i++) Hit(f, (short)(1001 + i * 2));
        f.Head.Set("_radarMode", Enum.Parse<RadarMode>(mode));
        var roster = new P1126RadarFixture(f);
        var track = f.Head.Bind<Action>("UpdateHostileTracking");
        void Step() { track(); roster.Capture(); roster.Build(); }
        for (int i = 0; i < 100; i++) Step();
        Assert.True(roster.Contacts.Count(c => c.Threat) >= 40);
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 300; i++) Step();
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, allocated);
    }

    // --- the order arrow, indicator.cpp:411-457 ---

    [Theory]
    [InlineData("Classic", false)]
    [InlineData("Modern", false)]
    [InlineData("Modern", true)]
    public void The_arrow_points_at_the_target_in_every_direction(string style, bool round)
    {
        using var f = new P1130CommandsFixture(style);
        ((HudSettings)f.Head.Get("_hudSettings")!).RoundRadar = round;
        Order(f.Target, IgcObjectType.Ship, 102, OrderChange.CmdCurrent);
        // The camera looks down -Z from the eye, so native's eye-space x and y are the world's (WinTrek.cpp:7882), before it and behind it.
        foreach (float depth in new[] { -4000f, -300f, -1f, 0f, 1f, 300f, 4000f })
            for (int degrees = 0; degrees < 360; degrees += 15)
            {
                float a = MathHelper.ToRadians(degrees), x = MathF.Cos(a) * 2500, y = MathF.Sin(a) * 2500;
                f.Target.AddShip(102, 1, 1, new(f.Target.Eye.X + x, f.Target.Eye.Y + y, f.Target.Eye.Z + depth), default);
                var arrow = f.Arrows(f.Target.View, f.Target.Projection, f.Target.Eye)?.CurrentDirection;
                Assert.True(arrow is not null, $"no arrow at {degrees} degrees, depth {depth}");
                Assert.Equal(MathF.Cos(a), arrow.Value.X, 2);
                Assert.Equal(-MathF.Sin(a), arrow.Value.Y, 2);
            }
    }

    [Fact]
    public void The_arrow_does_not_jump_while_the_target_goes_from_ahead_to_behind()
    {
        using var f = new P1130CommandsFixture();
        Order(f.Target, IgcObjectType.Ship, 102, OrderChange.CmdAccepted);
        HudPoint? last = null;
        for (float degrees = 25; degrees <= 179; degrees += 0.5f)
        {
            float a = MathHelper.ToRadians(degrees);
            f.Target.AddShip(102, 1, 1, new(f.Target.Eye.X + MathF.Sin(a) * 2000, f.Target.Eye.Y + 150, f.Target.Eye.Z - MathF.Cos(a) * 2000), default);
            var arrow = f.Arrows(f.Target.View, f.Target.Projection, f.Target.Eye)?.AcceptedDirection;
            Assert.NotNull(arrow);
            if (last is { } l)
                Assert.True(MathF.Abs(l.X - arrow.Value.X) + MathF.Abs(l.Y - arrow.Value.Y) < 0.2f, $"jump at {degrees}");
            last = arrow;
        }
    }

    [Fact]
    public void No_arrow_near_the_middle_and_one_just_outside_the_ring()
    {
        using var f = new P1130CommandsFixture();
        Order(f.Target, IgcObjectType.Ship, 102, OrderChange.CmdCurrent);
        HudPoint? At(float pixels)
        {
            // 50 degrees over 1080 pixels, 1000 m ahead.
            float x = pixels / 540f * MathF.Tan(MathHelper.ToRadians(25)) * 1000;
            f.Target.AddShip(102, 1, 1, new(f.Target.Eye.X + x, f.Target.Eye.Y, f.Target.Eye.Z - 1000), default);
            return f.Arrows(f.Target.View, f.Target.Projection, f.Target.Eye)?.CurrentDirection;
        }
        Assert.Null(At(107));       // 108 px, indicator.cpp:424-425
        Assert.NotNull(At(109));
    }

    [Fact]
    public void A_waypoint_behind_the_camera_has_an_arrow_and_an_unseen_ship_has_none()
    {
        using var f = new P1130CommandsFixture();
        f.World.RegisterCommandBuoy(new([-500, 20, 2000], 1, 0, 55, true));
        Order(f.Target, IgcObjectType.Buoy, 55, OrderChange.CmdCurrent);
        Assert.Equal(-1f, f.Arrows(f.Target.View, f.Target.Projection, f.Target.Eye)!.Value.CurrentDirection!.Value.X, 3);
        Order(f.Target, IgcObjectType.Ship, 102, OrderChange.CmdCurrent);
        f.Target.AddShip(102, 1, 1, new(900, 0, 2000), default);
        Assert.NotNull(f.Arrows(f.Target.View, f.Target.Projection, f.Target.Eye));
        Status(f.Target, 102, unknown: true);
        Assert.Null(f.Arrows(f.Target.View, f.Target.Projection, f.Target.Eye));
    }

    // --- helpers ---

    private static P1126RadarFixture Built(P1125TargetFixture f) { var r = new P1126RadarFixture(f); r.Build(); return r; }

    private static HudContact? Find(P1125TargetFixture f, P1126RadarFixture roster, HudContactKind kind, SimVec at)
    {
        roster.Capture(); roster.Build();
        var site = RadarProjection.Project(new(at.X, at.Y, at.Z), f.Eye, f.View, f.Projection, 1920, 1080,
            RadarBracketLayout.NativeBorderSide, ((HudSettings)f.Head.Get("_hudSettings")!).RoundRadar);
        foreach (var c in roster.Contacts)
            if (c.Kind == kind && MathF.Abs(c.Position.X - site.Point.X) + MathF.Abs(c.Position.Y - site.Point.Y) < 0.5f) return c;
        return null;
    }

    private static void Hit(P1125TargetFixture f, short attacker)
    {
        f.World.Apply(new VictimDamaged { AttackerId = attacker, Damage = 20 });
        f.Head.Call("UpdateHostileTracking");
    }

    private static void Status(P1125TargetFixture f, short ship, bool unknown = false) => f.World.Apply(new ShipStatusMessage
        { ShipId = ship, HullId = 1, SectorId = 1, StationId = -1, ParentId = -1, Unknown = unknown, State = ShipStatusMessage.StateFlying });

    private static void Order(P1125TargetFixture f, IgcObjectType type, short id, short slot) => f.World.Apply(new OrderChange
        { ShipID = 10, Command = slot, CommandId = OrderChange.CidGoto, ObjectType = type, ObjectID = id });

    /// <summary>Takes away every reason the seeded world gives its contacts.</summary>
    private static void Clear(P1125TargetFixture f)
    {
        f.Head.Set("_autoTarget", null);
        f.Head.Set("_hostileTracker", new Allegiance.ClientCore.MonoGame.Game1.HostileDamageTracker());
        f.World.ClearAcceptedCommand();
        f.World.RejectQueuedCommand();
        foreach (short id in new short[] { 100, 102 }) f.World.Apply(new GainFlag { ShipidRecipient = id, SideidFlag = -1 });
    }

    private static void Give(P1125TargetFixture f, HudContactKind kind, short id, string reason)
    {
        switch (reason)
        {
            case "target": f.Select(kind.ToString(), id, "Subject"); break;
            case "accepted": Order(f, Type(kind), id, OrderChange.CmdAccepted); break;
            case "queued": f.World.Apply(new QueuedCommandUpdate { CommandId = OrderChange.CidGoto, TargetType = Type(kind), TargetId = id }); break;
            case "threat": Hit(f, id); break;
            case "flag": f.World.Apply(new GainFlag { ShipidRecipient = id, SideidFlag = 1 }); break;
            case "artifact": f.World.Apply(new GainFlag { ShipidRecipient = id, SideidFlag = Allegiance.Core.Model.Side.ArtifactSentinelFlag }); break;
        }
    }

    private static IgcObjectType Type(HudContactKind kind) => kind switch   // Igc/igc.h, ObjectType
    {
        HudContactKind.Ship => (IgcObjectType)0, HudContactKind.Station => (IgcObjectType)1, HudContactKind.Missile => (IgcObjectType)2,
        HudContactKind.Mine => (IgcObjectType)3, HudContactKind.Probe => (IgcObjectType)4, HudContactKind.Asteroid => (IgcObjectType)5,
        HudContactKind.Warp => (IgcObjectType)7, _ => (IgcObjectType)8,
    };

    private static void Add(P1125TargetFixture f, HudContactKind kind, short id, SimVec at, bool flag = false)
    {
        switch (kind)
        {
            case HudContactKind.Ship: f.AddShip(id, 1, 0, at, default); break;
            case HudContactKind.Station:
                f.World.Apply(new ExportStation { Station = new([at.X, at.Y, at.Z], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 1, 0, id, 1, 255, 255, "Subject") }); break;
            case HudContactKind.Warp:
                f.World.Apply(new ExportWarp { Warp = new(id, 32, 50, "", "", "Subject", [at.X, at.Y, at.Z], [0, 0, 1], [0, 0, 0], 1, 1) }); break;
            case HudContactKind.Missile:
                f.World.Apply(new FireMissile { LauncherId = 100, MissileTypeId = 1, ClusterId = 1, TargetType = (int)IgcObjectType.Ship, TargetId = 102,
                    Entries = [new(at, default, new(0, 0, -1), id)] }); break;
            case HudContactKind.Probe: f.World.Apply(new ExportProbe { Probe = new() { ProbeId = id, ProbetypeId = 1, SideId = 0, ClusterId = 1, P0 = at } }); break;
            case HudContactKind.Mine: f.World.Apply(new ExportMine { Mine = new() { MineId = id, MinetypeId = 1, SideId = 0, ClusterId = 1, P0 = at, Fraction = 200 } }); break;
            case HudContactKind.Treasure:
                f.World.Apply(new TreasureSpawn { Data = new([at.X, at.Y, at.Z], [0, 0, 0], 600, 0, id, flag ? (short)1 : (short)100, 1, 1,
                    flag ? TreasureCode.Flag : TreasureCode.Part, false) }); break;
            case HudContactKind.Asteroid:
                f.World.Apply(new ExportAsteroid { Asteroid = new(1, [at.X, at.Y, at.Z], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 90, 300, 1, id, 1000, 30, "rock", "", "rock", 1, "Uranium", 240) }); break;
        }
    }
}
