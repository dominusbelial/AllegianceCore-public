using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>SI1 — a ship scans a quarter as far astern (<c>Igc/shipIGC.h:341-378</c>), checked against a word-for-word
/// copy of native's formula, and through the server's sweep.</summary>
public class SI1ShipScannerRuleTests
{
    private const float Range = 1200, ScannerRadius = 10, TargetRadius = 10;

    // CshipIGC::InScannerRange, shipIGC.h:353-369, line for line, with native's own local frame.
    private static bool NativeShip(Vector3 scanner, float scannerRadius, float range, Orientation facing,
        Vector3 target, float targetRadius, float signature, float sideSignature, IReadOnlyList<VisibilityMath.SightBody> rocks)
    {
        float m = range * signature;
        m /= sideSignature;
        float r = scannerRadius + targetRadius + m;
        Vector3 deltaP = facing.TimesInverse(scanner - target);
        if (deltaP.Z < 0f) deltaP = deltaP with { Z = deltaP.Z * 4f };
        return deltaP.LengthSquared() <= r * r && NativeLineOfSight(scanner, target, targetRadius, rocks);
    }

    // LineOfSightExist, common.cpp:2324-2398, without the port's P835 pre-filter.
    private static bool NativeLineOfSight(Vector3 p1, Vector3 p2, float radius2, IReadOnlyList<VisibilityMath.SightBody> rocks)
    {
        Vector3 v12 = p2 - p1;
        float squared12 = v12.LengthSquared(), over12 = 1f / MathF.Sqrt(squared12);
        v12 = v12 * over12;
        float visible = MathF.Asin(radius2 * over12);
        foreach (var rock in rocks)
        {
            Vector3 v13 = rock.Position - p1;
            float squared13 = v13.LengthSquared();
            if (!(squared13 < squared12)) continue;
            float dot = v12 * v13;
            if (!(dot > 0f)) continue;
            float over13 = 1f / MathF.Sqrt(squared13);
            float covered = MathF.Asin(rock.Radius * 0.5f * over13);
            if (MathF.Acos(dot * over13) + visible < covered) return false;
        }
        return true;
    }

    private static bool Port(Vector3 target, Orientation facing, float signature = 1, bool flag = false,
        IReadOnlyList<VisibilityMath.SightBody>? rocks = null) =>
        VisibilityMath.InScannerRange(new(Vector3.Zero, ScannerRadius), Range, 1, new(target, TargetRadius), signature, 1,
            rocks ?? [], flag, facing.GetBackward());

    [Fact]
    public void Ahead_and_abeam_reach_the_full_range_and_astern_a_quarter()
    {
        var facing = Orientation.Identity;                                   // forward is -z
        float reach = Range + ScannerRadius + TargetRadius;
        foreach (var (direction, limit) in new[] {
            (new Vector3(0, 0, -1), reach), (new Vector3(1, 0, 0), reach), (new Vector3(0, -1, 0), reach),
            (new Vector3(0, 0, 1), reach / 4) })
        {
            Assert.True(Port(direction * (limit - 0.5f), facing), $"{direction} inside");
            Assert.False(Port(direction * (limit + 0.5f), facing), $"{direction} outside");
        }
    }

    [Fact]
    public void The_old_round_rule_fails_astern()
    {
        // What every ship scanner did before SI1: no backward axis, so a target 1000 m astern was seen.
        var astern = new Vector3(0, 0, 1000);
        Assert.True(VisibilityMath.InScannerRange(new(Vector3.Zero, ScannerRadius), Range, 1, new(astern, TargetRadius), 1, 1, []));
        Assert.False(Port(astern, Orientation.Identity));
        Assert.False(NativeShip(Vector3.Zero, ScannerRadius, Range, Orientation.Identity, astern, TargetRadius, 1, 1, []));
    }

    [Fact]
    public void Random_scenes_match_the_native_formula()
    {
        var random = new Random(20261223);
        float Next(float span) => (random.NextSingle() * 2 - 1) * span;
        int seen = 0, differs = 0, hidden = 0;
        for (int i = 0; i < 40_000; i++)
        {
            var facing = new Orientation();
            facing.Yaw(Next(3)); facing.Pitch(Next(1.5f)); facing.Roll(Next(3));
            var scanner = new Vector3(Next(2000), Next(2000), Next(2000));
            var target = scanner + new Vector3(Next(1800), Next(1800), Next(1800));
            float signature = 0.2f + random.NextSingle() * 2, side = 0.6f + random.NextSingle();
            float scan = Range * (0.8f + random.NextSingle() * 0.6f);
            var rocks = new VisibilityMath.SightBody[random.Next(6)];
            for (int k = 0; k < rocks.Length; k++)
                rocks[k] = new(scanner + (target - scanner) * random.NextSingle() + new Vector3(Next(150), Next(150), Next(150)),
                    20 + random.NextSingle() * 400);

            bool native = NativeShip(scanner, 9, scan, facing, target, 14, signature, side, rocks);
            bool port = VisibilityMath.InScannerRange(new(scanner, 9), scan, 4, new(target, 14), signature / side, 4, rocks,
                shipBackward: facing.GetBackward());
            bool round = VisibilityMath.InScannerRange(new(scanner, 9), scan, 4, new(target, 14), signature / side, 4, rocks);
            if (native != port)
            {
                // Two orders of the same float arithmetic may only part on the very edge.
                Vector3 local = facing.TimesInverse(scanner - target);
                if (local.Z < 0) local = local with { Z = local.Z * 4 };
                float r = 9 + 14 + scan * signature / side;
                Assert.True(MathF.Abs(local.Length() - r) < 0.01f, $"scene {i}: native {native}, port {port}");
            }
            if (native) seen++; else hidden++;
            if (native != round) differs++;
        }
        Assert.InRange(seen, 2000, 38_000);
        Assert.True(hidden > 2000 && differs > 1000, $"seen {seen}, hidden {hidden}, round rule wrong {differs}");
    }

    [Fact]
    public void Signature_scales_the_reach_and_a_cloaked_ship_is_seen_only_up_close()
    {
        var ahead = new Vector3(0, 0, -600);
        Assert.True(Port(ahead, Orientation.Identity, signature: 0.5f));     // 620 m
        Assert.False(Port(ahead, Orientation.Identity, signature: 0.45f));   // 560 m
        Assert.False(Port(new(0, 0, 200), Orientation.Identity, signature: 0.5f));   // 155 m astern
        Assert.False(Port(new(0, 0, -30), Orientation.Identity, signature: 0f));     // fully cloaked: radii only, 20 m
        Assert.True(Port(new(0, 0, -19), Orientation.Identity, signature: 0f));
    }

    [Fact]
    public void A_flag_carrier_is_seen_astern_out_of_range_and_behind_a_rock()
    {
        VisibilityMath.SightBody[] rock = [new(new(0, 0, 2000), 1500)];
        Assert.True(Port(new(0, 0, 9000), Orientation.Identity, flag: true, rocks: rock));   // shipIGC.h:351,370-371
        Assert.False(Port(new(0, 0, 9000), Orientation.Identity, rocks: rock));
    }

    [Fact]
    public void Stations_and_probes_stay_round()
    {
        // stationIGC.h:322 and probeigc.h:181 have no local frame.
        foreach (float z in new[] { -1000f, 1000f })
            Assert.True(VisibilityMath.InScannerRange(new(Vector3.Zero, 100), Range, 1, new(new(0, 0, z), 10), 1, 1, []));
    }

    [Fact]
    public void A_mined_out_rock_hides_as_much_as_a_full_one()
    {
        // The radius is set once when the rock is made (asteroidigc.cpp:39); ore and drawn size never change it.
        var data = new DataAsteroidIGC(1, [0, 0, -500], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 300, 300, 1, 20, 1000, 300,
            "rock", "", "ico", 1, "He3", 255);
        var rock = new Asteroid(data);
        var target = new Vector3(0, 0, -1000);
        bool Hidden() => !Port(target, Orientation.Identity, rocks: [new(new(0, 0, -500), rock.Radius)]);
        Assert.True(Hidden());
        rock.MineOre(290);
        rock.SetOreWithFraction(0.02f, true);
        Assert.Equal(300, rock.Radius);
        Assert.True(Hidden());
        Assert.False(NativeLineOfSight(Vector3.Zero, target, TargetRadius, [new(new(0, 0, -500), 300)]));
    }

    // ── the server's sweep ───────────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(-900f, true)]    // ahead
    [InlineData(900f, false)]    // astern, inside the old round reach
    [InlineData(150f, true)]     // astern, inside a quarter of it
    public void The_side_sweep_uses_the_ships_heading(float z, bool expected)
    {
        Require.Artwork();
        var (mission, sector) = EmptySector();
        var hull = PayloadDecodeTests.Hulls().First().V with { ScannerRange = Range, Signature = 1, Length = 20 };
        var home = new Vector3(60_000, 0, 0);
        var scanner = new Ship(9001, hull, home, Vector3.Zero, Orientation.Identity) { SideId = 0 };
        var target = new Ship(9002, hull with { ScannerRange = 0 }, home + new Vector3(0, 0, z), Vector3.Zero, Orientation.Identity) { SideId = 1 };
        mission.PlaceShip(scanner, sector);
        mission.PlaceShip(target, sector);
        sector.ResolveCrossSideVisibility();
        Assert.Equal(expected, target.SeenBySide(0));
    }

    private static (Mission, Sector) EmptySector()
    {
        StaticCore? core = null; MissionMap? map = null;
        foreach (var path in Corpus.Files)
        {
            if (core is not null && map is not null) break;
            IgcFile file;
            try { file = IgcReader.ParseFile(path); } catch { continue; }
            if (file.Wrapper == IgcWrapper.VersionAndDataSize) core ??= StaticCore.Load(file);
            else if (map is null && file.Wrapper == IgcWrapper.DataSize && MissionMap.Load(file) is { Clusters.Count: > 0 } found) map = found;
        }
        var civs = core!.Civilizations.Values.OrderBy(c => c.CivilizationId).Take(2).ToArray();
        var mission = Mission.Assemble(core, map!, [new(0, "One", civs[0].CivilizationId), new(1, "Two", civs[1].CivilizationId)], new NullIgcSite());
        mission.Stage = MissionStage.Started;
        return (mission, mission.Sectors[0]);
    }
}
