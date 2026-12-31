using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>FX1 — sparks, smoke and debris thrown out by Volumetric-tier explosions.</summary>
public sealed class ExplosionEjectaTests
{
    private const short Sector = 3;
    private static readonly Matrix LookAhead = Matrix.CreateLookAt(Vector3.Zero, Vector3.Forward, Vector3.Up);

    private static ExplosionEntity Blast(int type, float x = 0f, float z = -1000f, float vx = 0f, long at = 0) => new()
    {
        Type = type, ClusterId = Sector, Position = new(x, 20f, z), Velocity = new(vx, 0f, 0f), ReceivedLocalMs = at
    };

    private static ExplosionEjecta At(long nowMs, EffectsDetail detail, params ExplosionEntity[] blasts)
    {
        var ejecta = new ExplosionEjecta();
        Step(ejecta, nowMs, detail, blasts);
        return ejecta;
    }

    private static void Step(ExplosionEjecta ejecta, long nowMs, EffectsDetail detail, params ExplosionEntity[] blasts)
    {
        ejecta.Observe(blasts, nowMs);
        ejecta.Gather(Sector, Vector3.Zero, LookAhead, detail);
    }

    private static ExplosionEjecta Solid(long nowMs, params ExplosionEntity[] blasts)
    {
        var ejecta = new ExplosionEjecta { Solid = true };
        Step(ejecta, nowMs, EffectsDetail.High, blasts);
        return ejecta;
    }

    [Theory]
    [InlineData(ExplosionType.SmallShip)] [InlineData(ExplosionType.LargeStation)]
    public void Solid_pieces_replace_the_flat_plates_and_end_with_the_blast(int type)
    {
        var early = Solid(200, Blast(type));
        Assert.Empty(early.Debris);
        Assert.Equal(EjectaPlan.For(type).Debris, early.PiecesBehind.Count + early.PiecesInFront.Count);
        Assert.All(early.PiecesBehind, p => Assert.True(-p.CentreEye.Z >= 1000f));
        Assert.All(early.PiecesInFront, p => Assert.True(-p.CentreEye.Z <= 1000f));
        float end = ExplosionPresets.For(type).TotalDurationSeconds;
        var late = Solid((long)(1000 * end) + 1, Blast(type));
        Assert.Empty(late.PiecesBehind.Concat(late.PiecesInFront));
        var flat = At(200, EffectsDetail.High, Blast(type));
        Assert.NotEmpty(flat.Debris);
        Assert.Empty(flat.PiecesBehind.Concat(flat.PiecesInFront));
    }

    [Fact]
    public void Torn_edges_cool_down()
    {
        static float Hottest(ExplosionEjecta e) => e.PiecesBehind.Concat(e.PiecesInFront).Max(p => p.Heat);
        Assert.True(Hottest(Solid(100, Blast(ExplosionType.LargeStation))) > Hottest(Solid(3000, Blast(ExplosionType.LargeStation))));
        Assert.Equal(Vector3.Zero, WreckPieces.Glow(0f));
        var (hot, cool) = (WreckPieces.Glow(1f), WreckPieces.Glow(0.3f));
        Assert.True(hot.Y / hot.X > 3 * (cool.Y / cool.X) && hot.X > cool.X);   // from white to dark red
    }

    [Fact]
    public void Every_piece_has_a_whole_body()
    {
        Assert.Equal(WreckPieces.Corners, WreckPieces.Order.Length);
        Assert.InRange((ExplosionEjecta.MaxDebris) * WreckPieces.Points, 1, short.MaxValue);
        Assert.All(WreckPieces.Order, n => Assert.InRange(n, 0, WreckPieces.Points - 1));
        foreach (var body in WreckPieces.Bodies)
        {
            Assert.All(body.At, p => Assert.InRange(p.Length(), 0f, 1.6f));
            Assert.All(body.Normal, n => Assert.InRange(n.Length(), 0.99f, 1.01f));
            Assert.All(body.Edge, e => Assert.InRange(e, 0f, 1f));
        }
        // Closed: every side of a triangle belongs to exactly two.
        var sides = new Dictionary<(short, short), int>();
        for (int i = 0; i < WreckPieces.Order.Length; i++)
        {
            short a = WreckPieces.Order[i], b = WreckPieces.Order[i % 3 == 2 ? i - 2 : i + 1];
            var side = a < b ? (a, b) : (b, a);
            sides[side] = sides.GetValueOrDefault(side) + 1;
        }
        Assert.All(sides.Values, n => Assert.Equal(2, n));
    }

    private static int Smoke(ExplosionEjecta e) => e.SmokeBehind.Count + e.SmokeInFront.Count;

    [Fact]
    public void Counts_grow_from_missile_to_station()
    {
        int[] order = [ExplosionType.Missile, ExplosionType.SmallShip, ExplosionType.BigShip,
                       ExplosionType.SmallStation, ExplosionType.LargeStation];
        var plans = order.Select(EjectaPlan.For).ToArray();
        for (int i = 1; i < plans.Length; i++)
        {
            Assert.True(plans[i].Radius > plans[i - 1].Radius);   // speeds are proportional to it
            Assert.True(plans[i].Sparks > plans[i - 1].Sparks);
            Assert.True(plans[i].Embers > plans[i - 1].Embers);
            Assert.True(plans[i].Smoke > plans[i - 1].Smoke);
            Assert.True(plans[i].Debris > plans[i - 1].Debris);
        }
        Assert.Equal(default, EjectaPlan.For(99));
    }

    [Theory]
    [InlineData(ExplosionType.Missile)]
    [InlineData(ExplosionType.Mine)]
    public void Missiles_and_mines_throw_sparks_only(int type)
    {
        var ejecta = At(100, EffectsDetail.High, Blast(type));
        Assert.NotEmpty(ejecta.Sparks);
        Assert.Empty(ejecta.Debris);
        Assert.Equal(0, Smoke(ejecta));
    }

    [Theory]
    [InlineData(ExplosionType.SmallShip)]
    [InlineData(ExplosionType.BigShip)]
    [InlineData(ExplosionType.SmallStation)]
    [InlineData(ExplosionType.LargeStation)]
    public void Ships_and_stations_throw_all_three_within_the_plan(int type)
    {
        var plan = EjectaPlan.For(type);
        var ejecta = At(400, EffectsDetail.High, Blast(type));
        Assert.Equal(plan.Debris, ejecta.Debris.Count);                       // none has burnt out yet
        Assert.InRange(ejecta.Sparks.Count, 1, plan.Sparks + plan.Embers + plan.Burning * 7);
        Assert.InRange(Smoke(ejecta), plan.Smoke, plan.Smoke + plan.Burning * 4);
        Assert.NotEmpty(ejecta.SmokeBehind);
        Assert.NotEmpty(ejecta.SmokeInFront);
    }

    [Theory]
    [InlineData(EffectsDetail.Low)]
    [InlineData(EffectsDetail.Medium)]
    [InlineData(EffectsDetail.High)]
    public void Many_blasts_stay_under_the_cap_and_every_blast_keeps_a_share(EffectsDetail detail)
    {
        float scale = ExplosionEjecta.DetailScale(detail);
        // Spread sideways so each chunk can be traced to its blast.
        var blasts = Enumerable.Range(0, 100).Select(i => Blast(ExplosionType.SmallShip, x: i * 10_000f)).ToArray();
        foreach (int now in new[] { 50, 100, 300, 800, 1500, 3000, 5000 })
        {
            var ejecta = At(now, detail, blasts);
            Assert.InRange(ejecta.Sparks.Count, 0, (int)(ExplosionEjecta.MaxSparks * scale));
            Assert.InRange(Smoke(ejecta), 0, (int)(ExplosionEjecta.MaxSmoke * scale));
            Assert.InRange(ejecta.Debris.Count, 0, (int)(ExplosionEjecta.MaxDebris * scale));
            if (now != 300) continue;
            Assert.Equal((int)(ExplosionEjecta.MaxDebris * scale), ejecta.Debris.Count);
            Assert.Equal(100, ejecta.Debris.Select(d => (int)MathF.Round(d.CentreEye.X / 10_000f)).Distinct().Count());
        }
        Assert.True(ExplosionEjecta.MaxSmoke <= EnhancedSmokeField.MaxSmokeOnScreen);
    }

    [Fact]
    public void Far_more_blasts_than_the_cap_still_fill_it_exactly()
    {
        var blasts = Enumerable.Range(0, 3000).Select(i => Blast(ExplosionType.LargeStation, x: i)).ToArray();
        var ejecta = At(300, EffectsDetail.High, blasts);
        Assert.Equal(ExplosionEjecta.MaxDebris, ejecta.Debris.Count);
        Assert.InRange(ejecta.Sparks.Count, 1, ExplosionEjecta.MaxSparks);
        Assert.InRange(Smoke(ejecta), 1, ExplosionEjecta.MaxSmoke);
    }

    /// <summary>FX2 — a fighter at rest dead ahead, far enough that no width clamp hides the sizes.</summary>
    private static ParticleBillboardBatcher.AxisQuad[] FighterSparks(long now) =>
        [.. At(now, EffectsDetail.High, Blast(ExplosionType.SmallShip, z: -300f)).Sparks];

    private static float FromBlast(ParticleBillboardBatcher.AxisQuad q) => Vector3.Distance(q.CentreEye, new Vector3(0f, 20f, -300f));

    [Fact]
    public void Streaks_reach_many_radii_and_are_longest_while_fast()
    {
        float r = EjectaPlan.For(ExplosionType.SmallShip).Radius;
        var flash = FighterSparks(100);
        // Dozens of streaks at least a hull radius long, thin, and pointing away from the blast.
        var streaks = flash.Where(q => q.AxisA.Length() * 2f > r).ToArray();
        Assert.InRange(streaks.Length, 24, 110);
        Assert.All(streaks, q => Assert.True(q.AxisA.Length() > 8f * q.AxisB.Length()));
        Assert.All(streaks, q => Assert.True(Vector3.Dot(q.AxisA, q.CentreEye - new Vector3(0f, 20f, -300f)) > 0f));
        // None starts behind the blast it came from.
        Assert.All(streaks, q => Assert.True(FromBlast(q) >= q.AxisA.Length()));

        Assert.True(FighterSparks(500).Max(FromBlast) > 7f * r);
        Assert.True(FighterSparks(700).Max(q => q.AxisA.Length()) < 0.5f * flash.Max(q => q.AxisA.Length()));   // drag
        Assert.InRange(ExplosionEjecta.Travel(34f * r, ExplosionEjecta.SparkDrag, 100f), 12f * r, 16f * r);      // the cull radius
    }

    [Fact]
    public void Embers_outnumber_streaks_stay_in_the_smoke_and_linger()
    {
        var plan = EjectaPlan.For(ExplosionType.SmallShip);
        Assert.True(plan.Embers > 2 * plan.Sparks);
        // Every streak and chunk trail is out by 2.9 s (burning chunks trail for 70 % of at most 4 s).
        Assert.InRange(FighterSparks(1800).Length, plan.Embers / 3, plan.Embers + plan.Burning * 7);
        var late = FighterSparks(2900);
        Assert.NotEmpty(late);
        Assert.All(late, q => Assert.True(q.AxisA.Length() * 2f < 0.35f * plan.Radius));
        Assert.All(late, q => Assert.True(FromBlast(q) < 6f * plan.Radius));
        Assert.Empty(FighterSparks(3400));
    }

    [Fact]
    public void Smoke_is_dense_at_the_flash_then_grows_and_thins()
    {
        List<ExplosionEjecta.SmokePuff> Puffs(long now)
        {
            var e = At(now, EffectsDetail.High, Blast(ExplosionType.SmallShip));
            return [.. e.SmokeBehind, .. e.SmokeInFront];
        }
        var plan = EjectaPlan.For(ExplosionType.SmallShip);
        var burst = Puffs(150); var mid = Puffs(1000); var late = Puffs(4000);
        Assert.InRange(burst.Count, plan.Smoke * 3 / 5, plan.Smoke + plan.Burning * 4);
        Assert.True(burst.Average(p => p.Alpha) > 0.45f);
        Assert.True(mid.Average(p => p.Half) > 1.4f * burst.Average(p => p.Half));
        Assert.NotEmpty(late);
        Assert.True(late.Average(p => p.Alpha) < 0.4f * burst.Average(p => p.Alpha));
        Assert.True(burst.Average(p => p.Heat) > 1.8f * mid.Average(p => p.Heat));
        Assert.True(burst.Max(p => p.Half) > 1.7f * burst.Where(p => p.Alpha > 0.5f).Min(p => p.Half));   // several sizes
        Assert.Equal(4, burst.Select(p => p.Shape).Distinct().Count());
        // Drawn far to near on each side of the fireball.
        foreach (var list in new[] { At(500, EffectsDetail.High, Blast(ExplosionType.BigShip)).SmokeInFront,
                                     At(500, EffectsDetail.High, Blast(ExplosionType.BigShip)).SmokeBehind })
            for (int i = 1; i < list.Count; i++) Assert.True(list[i].CentreEye.Z >= list[i - 1].CentreEye.Z);
    }

    [Fact]
    public void Smoke_is_warm_towards_the_blast_and_sector_coloured_away_from_it()
    {
        var cool = new Vector3(0.30f, 0.32f, 0.36f);
        var near = ExplosionEjectaRenderer.SmokeLight(Vector3.Left, Vector3.Left, 1f, cool, Vector3.Up);
        var away = ExplosionEjectaRenderer.SmokeLight(Vector3.Right, Vector3.Left, 1f, cool, Vector3.Up);
        var cold = ExplosionEjectaRenderer.SmokeLight(Vector3.Left, Vector3.Left, 0f, cool, Vector3.Up);
        Assert.True(near.X > 4f * near.Z);                         // orange
        Assert.True(near.X > 3f * away.X);
        Assert.Equal(cool.X / cool.Z, cold.X / cold.Z, 3);         // the sector's own tint once the fire is out
    }

    [Fact]
    public void Puff_masks_fade_out_before_the_quad_edge_and_have_no_disc_outline()
    {
        for (int shape = 0; shape < 4; shape++)
        {
            var rim = new List<float>();
            for (int d = 0; d < 360; d += 3)
            {
                float x = MathF.Cos(d * MathF.PI / 180f), y = MathF.Sin(d * MathF.PI / 180f), last = 0f, outline = 0f;
                Assert.Equal(0f, ExplosionEjectaRenderer.PuffTexel(shape, x * 1.0001f, y * 1.0001f).Alpha);
                for (float r = 0.995f; r > 0f; r -= 0.01f)
                {
                    float a = ExplosionEjectaRenderer.PuffTexel(shape, x * r, y * r).Alpha;
                    Assert.True(MathF.Abs(a - last) < 0.16f, $"shape {shape} at {d} deg, r {r:0.00}: {last:0.00} -> {a:0.00}");
                    if (outline == 0f && a > 0.25f) outline = r;
                    last = a;
                }
                rim.Add(outline);
            }
            Assert.True(rim.Max() - rim.Min() > 0.15f, $"shape {shape} is round");
        }
    }

    [Fact]
    public void Same_blast_gives_the_same_frame_whatever_the_frame_rate_or_start_time()
    {
        var direct = At(900, EffectsDetail.High, Blast(ExplosionType.BigShip));

        var stepped = new ExplosionEjecta();
        var later = Blast(ExplosionType.BigShip, at: 50_000);
        for (long t = 0; t <= 900; t += 45) Step(stepped, 50_000 + t, EffectsDetail.High, later);

        Assert.Equal(direct.Sparks, stepped.Sparks);
        Assert.Equal(direct.Debris, stepped.Debris);
        Assert.Equal(direct.SmokeBehind, stepped.SmokeBehind);
        Assert.Equal(direct.SmokeInFront, stepped.SmokeInFront);

        var elsewhere = At(900, EffectsDetail.High, Blast(ExplosionType.BigShip, x: 1f));
        Assert.NotEqual(direct.Debris[0].AxisA, elsewhere.Debris[0].AxisA);
    }

    [Fact]
    public void Ejecta_fly_outward_and_keep_the_dying_ships_velocity()
    {
        var blast = Blast(ExplosionType.SmallShip, vx: 200f);
        float Spread(ExplosionEjecta e, long now)
        {
            var centre = new Vector3(200f * now / 1000f, 20f, -1000f);
            return e.Debris.Average(d => Vector3.Distance(d.CentreEye, centre));
        }
        var early = At(200, EffectsDetail.High, blast);
        var late = At(1500, EffectsDetail.High, blast);
        Assert.True(Spread(late, 1500) > Spread(early, 200) + 30f);
        // Were the velocity lost, the cloud would sit 300 u behind this point.
        Assert.InRange(late.Debris.Average(d => d.CentreEye.X), 240f, 360f);
    }

    [Fact]
    public void Smoke_ends_with_the_fireball_entity_and_the_burst_retires()
    {
        var blast = Blast(ExplosionType.SmallShip);
        long fireball = (long)(ExplosionPresets.For(blast.Type).TotalDurationSeconds * 1000f) + 1;
        var ejecta = At(100, EffectsDetail.High, blast);
        Step(ejecta, fireball - 700, EffectsDetail.High, blast);
        Assert.True(Smoke(ejecta) > 0);
        Step(ejecta, fireball, EffectsDetail.High);                          // the world has pruned the entity
        Assert.Equal(0, Smoke(ejecta));
        Step(ejecta, 8_000, EffectsDetail.High);
        Assert.Equal(0, ejecta.BurstCount);
        Assert.Equal(0, Smoke(ejecta));
    }

    [Fact]
    public void A_blast_withdrawn_mid_fireball_takes_its_ejecta_with_it()
    {
        // The server's explosion replaces a locally cued eject blast: one burst, not two.
        var cue = Blast(ExplosionType.SmallShip);
        var real = Blast(ExplosionType.SmallShip, x: 5f, at: 80);
        var ejecta = At(50, EffectsDetail.High, cue);
        Step(ejecta, 100, EffectsDetail.High, real);
        Assert.Equal(1, ejecta.BurstCount);
    }

    [Fact]
    public void Other_sectors_out_of_range_and_behind_the_camera_draw_nothing()
    {
        var ejecta = new ExplosionEjecta();
        ejecta.Observe([Blast(ExplosionType.SmallShip)], 300);
        ejecta.Gather((short)(Sector + 1), Vector3.Zero, LookAhead, EffectsDetail.High);
        Assert.Empty(ejecta.Debris);
        ejecta.Gather(Sector, Vector3.Zero, LookAhead, EffectsDetail.High, viewRange: 500f);
        Assert.Empty(ejecta.Debris);
        Assert.Empty(At(300, EffectsDetail.High, Blast(ExplosionType.SmallShip, z: 1000f)).Debris);
    }

    [Fact]
    public void Flag_off_creates_no_ejecta_and_only_the_volumetric_tier_uses_it()
    {
        Assert.True(VisualFlags.Find(VisualFlags.ExplosionEjectaKey)!.DefaultOn);
        var visuals = new VisualOptions();
        visuals.SetToggle(VisualFlags.ExplosionEjectaKey, false);
        var pools = new FlightEffectPools();
        Assert.False(VisualFlags.ExplosionEjectaActive(visuals, EffectsQuality.Volumetric, EffectsDetail.Medium));
        Assert.Null(pools.SyncEjecta(false));
        Assert.Null(pools.Ejecta);

        visuals.SetToggle(VisualFlags.ExplosionEjectaKey, true);
        Assert.True(VisualFlags.ExplosionEjectaActive(visuals, EffectsQuality.Volumetric, EffectsDetail.Medium));
        Assert.False(VisualFlags.ExplosionEjectaActive(visuals, EffectsQuality.Enhanced, EffectsDetail.High));
        Assert.False(VisualFlags.ExplosionEjectaActive(visuals, EffectsQuality.Native, EffectsDetail.High));
        // HX1 — Low has the fire alone; the Original look (no Volumetric tier, or the flag off) has neither.
        Assert.False(VisualFlags.ExplosionEjectaActive(visuals, EffectsQuality.Volumetric, EffectsDetail.Low));
        Assert.True(VisualFlags.ExplosionFireActive(visuals, EffectsQuality.Volumetric));
        Assert.False(VisualFlags.ExplosionFireActive(visuals, EffectsQuality.Native));
        visuals.SetToggle(VisualFlags.ExplosionEjectaKey, false);
        Assert.False(VisualFlags.ExplosionFireActive(visuals, EffectsQuality.Volumetric));
        visuals.SetToggle(VisualFlags.ExplosionEjectaKey, true);

        var live = pools.SyncEjecta(true);
        Assert.Same(live, pools.SyncEjecta(true));
        live!.Observe([Blast(ExplosionType.SmallShip)], 100);
        pools.BeginView(1, Sector);                                          // a warp clears it
        Assert.Equal(0, live.BurstCount);
        Assert.Null(pools.SyncEjecta(false));
    }
}
