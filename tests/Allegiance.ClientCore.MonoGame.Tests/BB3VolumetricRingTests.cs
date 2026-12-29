using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BB3 — the Volumetric tier's shock ring: native's categories, size, timing and colour
/// (<c>WinTrek/trekigc.cpp:114-162</c>, <c>effect/explosion.cpp:143-176</c>), also when it is drawn in two shares.</summary>
public sealed class BB3VolumetricRingTests
{
    private const short Here = 7;
    private static readonly Matrix View = Matrix.CreateLookAt(Vector3.Zero, new(0, -1, -1), Vector3.Up);
    private static readonly Vector3 Forward = Vector3.Normalize(new(0, -1, -1));

    private static ExplosionEntity Blast(int type, SimVec at, SimVec velocity = default, short sector = Here) => new()
    { Type = type, ClusterId = sector, Position = at, Velocity = velocity, ReceivedLocalMs = 1000 };

    private static List<ParticleBillboardBatcher.AxisQuad> Rings(int ageMs, Vector3 eye, params ExplosionEntity[] blasts)
    {
        var (rings, fireballs) = (new List<ParticleBillboardBatcher.AxisQuad>(), new List<float>());
        ShockRingRenderer.Collect(blasts, Here, 1000 + ageMs, eye, View, rings, fireballs);
        Assert.Equal(rings.Count, fireballs.Count);
        return rings;
    }

    [Theory]
    [InlineData(ExplosionType.Mine, 50, 154, 130, 190)]
    [InlineData(ExplosionType.SmallShip, 70, 200, 130, 50)]
    [InlineData(ExplosionType.BigShip, 250, 200, 130, 50)]
    [InlineData(ExplosionType.SmallStation, 800, 220, 130, 50)]
    [InlineData(ExplosionType.LargeStation, 1000, 200, 130, 50)]
    public void Native_size_timing_and_colour(int type, float radius, int r, int g, int b)
    {
        foreach (int ms in new[] { 0, 100, 500, 990 })
        {
            float t = ms / 1000f, bright = 1 - t * t;
            var ring = Assert.Single(Rings(ms, new(5, 6, 7), Blast(type, new(100, 0, -2000), new(10, 0, 0))));
            Assert.Equal(radius * t, ring.AxisA.Length(), 2);
            Assert.Equal(radius * t, ring.AxisB.Length(), 2);
            Assert.True(Vector3.Distance(new Vector3(95 + 10 * t, -6, -2007), ring.CentreEye) < 0.01f);
            Assert.InRange(ring.Col.R, r * bright - 1.01f, r * bright + 0.01f);
            Assert.InRange(ring.Col.G, g * bright - 1.01f, g * bright + 0.01f);
            Assert.InRange(ring.Col.B, b * bright - 1.01f, b * bright + 0.01f);
        }
        Assert.Empty(Rings(1000, default, Blast(type, new(0, 0, -2000))));   // gone after its second
    }

    [Theory]
    [InlineData(ExplosionType.Missile)]
    [InlineData(ExplosionType.Asteroid)]
    [InlineData(0)]
    [InlineData(99)]
    public void Categories_without_a_ring_have_none(int type)
    {
        for (int ms = 0; ms <= 1000; ms += 100) Assert.Empty(Rings(ms, default, Blast(type, new(0, 0, -500))));
    }

    [Fact]
    public void Only_this_sector_and_only_in_front_of_the_eye() => Assert.Single(Rings(500, default,
        Blast(ExplosionType.SmallShip, new(0, 0, -500)), Blast(ExplosionType.SmallShip, new(0, 0, -500), sector: 8),
        Blast(ExplosionType.SmallShip, new(0, 0, 500))));

    [Fact]
    public void The_share_behind_grows_evenly_across_the_fireball()
    {
        Assert.Equal(0f, ShockRingRenderer.FarShare(-35, 35));
        Assert.Equal(0f, ShockRingRenderer.FarShare(-500, 35));
        Assert.Equal(0.5f, ShockRingRenderer.FarShare(0, 35));
        Assert.Equal(1f, ShockRingRenderer.FarShare(35, 35));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(45, 20)]
    [InlineData(90, 0)]
    [InlineData(200, 70)]
    public void The_two_shares_are_exactly_one_ring(float yaw, float pitch)
    {
        var turn = Matrix.CreateFromYawPitchRoll(MathHelper.ToRadians(yaw), MathHelper.ToRadians(pitch), 0.3f);
        var ring = new ParticleBillboardBatcher.AxisQuad(new(3, -200, -200), turn.Right * 49, turn.Up * 49, new Color(200, 131, 51, 255));
        const int cells = ShockRingRenderer.Cells, corners = (cells + 1) * (cells + 1);
        var (far, near) = (new VertexPositionColorTexture[corners], new VertexPositionColorTexture[corners]);
        var indices = new short[cells * cells * 6];
        ShockRingRenderer.FillShare(ring, 35, Forward, true, cells, far, indices, 0);
        ShockRingRenderer.FillShare(ring, 35, Forward, false, cells, near, indices, 0);
        for (int i = 0; i < far.Length; i++)
        {
            Assert.Equal(far[i].Position, near[i].Position);
            Assert.Equal((200, 131, 51), (far[i].Color.R + near[i].Color.R, far[i].Color.G + near[i].Color.G, far[i].Color.B + near[i].Color.B));
            Assert.Equal((255, 255), (far[i].Color.A, near[i].Color.A));   // additive: alpha is the strength
            // Same place on the picture as in the whole quad.
            var uv = far[i].TextureCoordinate;
            var whole = ring.CentreEye + ring.AxisA * (2 * uv.X - 1) + ring.AxisB * (2 * uv.Y - 1);
            Assert.True(Vector3.Distance(whole, far[i].Position) < 0.001f);
            float depth = Vector3.Dot(far[i].Position - ring.CentreEye, Forward);
            if (depth >= 35) Assert.Equal(0, near[i].Color.R);
            if (depth <= -35) Assert.Equal(0, far[i].Color.R);
        }
        Assert.All(indices, i => Assert.InRange(i, 0, far.Length - 1));
        // The grid covers the quad once.
        float area = 0;
        for (int i = 0; i < indices.Length; i += 3)
            area += Vector3.Cross(far[indices[i + 1]].Position - far[indices[i]].Position, far[indices[i + 2]].Position - far[indices[i]].Position).Length() / 2;
        Assert.Equal(98f * 98f, area, 0.5f);
    }

    /// <summary>The cockpit's protected area (Game1.CockpitInterior.cs) reckons with a ring 0.05 s older.</summary>
    [Theory]
    [InlineData(ExplosionType.Mine)]
    [InlineData(ExplosionType.SmallShip)]
    [InlineData(ExplosionType.LargeStation)]
    public void The_cockpits_protected_ring_is_never_smaller(int type)
    {
        var preset = ExplosionPresets.For(type);
        for (int ms = 0; ms < 1000; ms += 50)
            Assert.True(Assert.Single(Rings(ms, default, Blast(type, new(0, 0, -500)))).AxisA.Length()
                <= preset.RadiusShockWave * MathF.Min(1f, ms / 1000f + 0.05f) + 0.01f);
    }

    /// <summary>The real game window with the ring switched off and on: it shows with both techniques, with and without
    /// the ejecta look, and an asteroid blast stays as it was.</summary>
    [SkippableTheory, Trait("Tier", "Live"), Trait("Requires", "Artwork"), Trait("Requires", "Gpu")]
    [InlineData("raymarch", false)]
    [InlineData("raymarch", true)]
    [InlineData("displaced", false)]
    [InlineData("displaced", true)]
    public async Task The_game_draws_it(string technique, bool ejecta)
    {
        Require.Artwork();
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var repo = output;
        while (!File.Exists(Path.Combine(repo.FullName, "AllegianceCore.slnx")))
            repo = repo.Parent ?? throw new DirectoryNotFoundException("Solution root");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        { WorkingDirectory = repo.FullName, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(repo.FullName, "tools/bb3-volumetric-ring-proof/bin", output.Parent!.Name,
            output.Name, "bb3-volumetric-ring-proof.dll"));
        foreach (string arg in new[] { "check", technique, "480x270" }) start.ArgumentList.Add(arg);
        if (ejecta) start.ArgumentList.Add("ejecta");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen";
        start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); throw; }
        string log = await stdout + await stderr;
        Require.GraphicsDevice(log);
        Assert.True(process.ExitCode == 0, log);
        Assert.Contains("BB3_CHECK_PASS", log);
    }
}
