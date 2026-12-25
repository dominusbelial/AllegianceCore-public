using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// SV1 — a ship's damage vents spread over the hull (native records one hit
/// position per damage frame, effect/thinggeo.cpp:1358-1382) instead of all
/// streaming from <c>(0,0,−1)</c>. The spread is observed through the real
/// <see cref="DamageDebrisParticles.Emit"/> ship call, not the hash alone.
/// </summary>
public class SV1ShipVentSpreadTests
{
    private const float Radius = 50f;
    private const int Vents = DamageDebrisTracker.MaxDamageFrames;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(100)]
    [InlineData(short.MaxValue)]
    public void Ten_vents_of_one_ship_spread_over_the_sphere(short ship)
    {
        var directions = ShipVentDirections(ship);

        Assert.Equal(Vents, directions.Length);
        Assert.All(directions, d => Assert.Equal(1f, d.Length(), 4));

        // At least 8 directions that are pairwise 10 degrees or more apart.
        float cosLimit = MathF.Cos(10f * MathF.PI / 180f);
        var distinct = new List<SimVec>();
        foreach (var d in directions)
            if (distinct.TrueForAll(o => Dot(o, d) < cosLimit)) distinct.Add(d);
        Assert.True(distinct.Count >= 8, $"ship {ship}: only {distinct.Count} separate vent directions");

        // Both hemispheres of every axis carry a vent.
        foreach (Func<SimVec, float> axis in new Func<SimVec, float>[] { d => d.X, d => d.Y, d => d.Z })
        {
            Assert.Contains(directions, d => axis(d) > 0f);
            Assert.Contains(directions, d => axis(d) < 0f);
        }
    }

    [Fact]
    public void Vents_are_uniform_over_many_ships()
    {
        // A uniform sphere has mean 0 and mean square 1/3 on every axis. 1000 ships
        // x 10 vents puts the standard error near 0.006, so 0.03 is a wide margin.
        var all = Enumerable.Range(1, 1000).SelectMany(id => ShipVentDirections((short)id)).ToArray();
        foreach (Func<SimVec, float> axis in new Func<SimVec, float>[] { d => d.X, d => d.Y, d => d.Z })
        {
            Assert.InRange(all.Average(axis), -0.03f, 0.03f);
            Assert.InRange(all.Average(d => axis(d) * axis(d)), 1f / 3f - 0.03f, 1f / 3f + 0.03f);
        }
    }

    [Fact]
    public void A_vent_keeps_its_direction_across_frames_and_as_more_vents_open()
    {
        var first = ShipVentDirections(7);
        Assert.Equal(first, ShipVentDirections(7));
        Assert.Equal(first.Take(3), ShipVentDirections(7, vents: 3));
        Assert.NotEqual(first, ShipVentDirections(8));
    }

    [Fact]
    public void Ship_vents_keep_the_native_position_scale()
    {
        // vecDamagePosition * 0.33 (thinggeo.cpp:1369).
        foreach (var p in ShipVentPositions(7, Vents))
            Assert.Equal(Radius * 0.33f, p.Length(), 3);
    }

    /// <summary>Station directions recorded from SS1 before ships shared the hash.</summary>
    [Theory]
    [InlineData(7, 0, -0.761718f, -0.64390516f, -0.07191527f)]
    [InlineData(7, 1, 0.6365524f, -0.38794452f, -0.6665584f)]
    [InlineData(7, 2, 0.95264816f, -0.12279041f, -0.27817976f)]
    [InlineData(7, 3, -0.22103663f, -0.8199043f, -0.52810955f)]
    [InlineData(7, 4, 0.5319036f, -0.12098353f, 0.83811784f)]
    [InlineData(7, 5, -0.9982377f, -0.043712843f, 0.040131927f)]
    [InlineData(7, 6, 0.32433307f, -0.84490496f, 0.42537475f)]
    [InlineData(7, 7, -0.9250411f, -0.31517634f, -0.21204448f)]
    [InlineData(7, 8, 0.4337803f, 0.28467295f, 0.854866f)]
    [InlineData(7, 9, 0.008598122f, 0.99389315f, -0.11001122f)]
    [InlineData(700, 0, 0.9719308f, -0.14883703f, -0.18220353f)]
    [InlineData(700, 1, 0.12266109f, 0.46404192f, -0.8772795f)]
    [InlineData(700, 2, 0.69134915f, -0.57772696f, 0.43389857f)]
    [InlineData(700, 3, 0.4967871f, -0.8672289f, -0.033414006f)]
    [InlineData(700, 4, -0.2974583f, 0.6128833f, 0.73204684f)]
    [InlineData(700, 5, -0.07307523f, -0.14911373f, -0.9861162f)]
    [InlineData(700, 6, 0.11279127f, -0.94255465f, 0.31443417f)]
    [InlineData(700, 7, 0.8326817f, -0.1019294f, -0.54429007f)]
    [InlineData(700, 8, -0.53044623f, -0.7063159f, 0.4687693f)]
    [InlineData(700, 9, 0.32702374f, 0.7756169f, 0.53988326f)]
    public void Station_directions_are_unchanged(short station, int vent, float x, float y, float z)
    {
        var d = StationDamageSmoke.VentDirection(station, vent);
        // 6 decimals: MathF.Sin/Cos may differ in the last bit between platforms.
        Assert.Equal(x, d.X, 6);
        Assert.Equal(y, d.Y, 6);
        Assert.Equal(z, d.Z, 6);
        Assert.Equal(d, DamageDebrisParticles.VentDirection(station, vent));
    }

    private static SimVec[] ShipVentDirections(short ship, int vents = Vents) =>
        ShipVentPositions(ship, vents).Select(p => p * (1f / p.Length())).ToArray();

    /// <summary>Birth positions of one ship frame at the origin, with no jitter, so
    /// each puff sits exactly on its vent.</summary>
    private static SimVec[] ShipVentPositions(short ship, int vents)
    {
        var pool = new DamageDebrisParticles();
        pool.Emit(SimVec.Zero, SimVec.Zero, Orientation.Identity, Radius, ship, vents, 1f / 60f, new NoJitter());
        // Each puff is up to one frame old; back to its birth along its own motion.
        return pool.Enumerate().Select(v =>
        {
            float age = (1f - v.RemainingFrac) * DamageDebrisParticles.DurationSeconds;
            return v.Position - v.Velocity * age - v.Acceleration * (age * age * 0.5f);
        }).ToArray();
    }

    private static float Dot(SimVec a, SimVec b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    private sealed class NoJitter : ITrailRandom
    {
        public float Range(float min, float max) => min;
        public SimVec Direction() => SimVec.Zero;
    }
}
