using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Xunit;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>NG4B — ship glows at native size (<c>effect/thinggeo.cpp:459,1187,1435</c>) and the optional
/// glow from the thrust-forward key (<c>visuals.engine.glowFromThrust</c>).</summary>
public sealed class NG4BEngineGlowSizeTests
{
    [SkippableTheory]
    [InlineData("fig30", 1.94f)]     // small: Adv Fighter
    [InlineData("bom05b", 2.25f)]    // medium: Hvy Bomber
    [InlineData("cap503", 33.68f)]   // capital: Attack Carrier
    public void Glow_size_per_throttle_step_is_natives_formula(string model, float fullThrust)
    {
        Require.Artwork();
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        var hull = core.HullTypes.Values.First(h => h.ModelName.Trim() == model);
        var mdl = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, model + ".mdl")));
        float radius = .5f * hull.Length;                       // Igc/shipIGC.cpp:1419
        float drawnScale = NativeShipResolver.NativeScaleForLength(hull.Length, NativeShipResolver.MergedRadius(mdl.Meshes));

        float last = 0;
        foreach (float throttle in new[] { -.9f, -.5f, 0f, .2f, .6f, 1f })
        {
            float value = NativeScene.NozzleGlow(true, 0, throttle);
            var glows = new List<EngineGlowView>();
            NativeScene.AppendShipGlows(glows, [], SimVec.Zero, Orientation.Identity, radius, value, mdl.Frames, drawnScale);
            float thrust = .5f * (throttle + 1f);               // WinTrek.cpp:8008
            float expected = (1f - MathF.Pow(1f - thrust, 2f)) * drawnScale;
            Assert.NotEmpty(glows);
            Assert.All(glows, glow => Assert.Equal(expected, glow.HalfExtent, 4));
            Assert.True(expected > last);
            last = expected;
        }
        Assert.Equal(fullThrust, last, .01f);
        // The port draws hulls at a bounding-box radius, native at the farthest vertex (engine/geometry.cpp:408-418).
        float nativeScale = radius / NativeShipResolver.MaxVertexRadius(mdl.Meshes, mdl.LodLevels);
        Assert.InRange(last / nativeScale, .93f, 1f);
    }

    [Fact]
    public void Afterburner_is_full_size_whatever_the_throttle_or_option()
    {
        foreach (float throttle in new[] { -1f, 0f, 1f })
            foreach (bool fromThrust in new[] { false, true })
                Assert.Equal(1f, NativeScene.NozzleGlow(true, ShipControlState.AfterburnerButton, throttle, fromThrust));
    }

    [Theory]
    [InlineData(ShipControlState.ForwardButton, 1f)]
    [InlineData(ShipControlState.ForwardButton | ShipControlState.LeftButton | ShipControlState.UpButton, 1f)]
    [InlineData(ShipControlState.ForwardButton | ShipControlState.BackwardButton, 0f)]   // cancel, shipIGC.cpp:2973
    [InlineData(ShipControlState.BackwardButton, 0f)]
    [InlineData(ShipControlState.LeftButton, 0f)]
    [InlineData(ShipControlState.RightButton, 0f)]
    [InlineData(ShipControlState.UpButton, 0f)]
    [InlineData(ShipControlState.DownButton, 0f)]
    [InlineData(ShipControlState.CoastButton, 0f)]
    [InlineData(0, 0f)]
    public void Only_net_forward_thrust_lights_the_engines_at_zero_throttle(int buttons, float expected)
    {
        Assert.Equal(expected, NativeScene.NozzleGlow(true, buttons, -1f, fromThrust: true));
        Assert.Equal(0f, NativeScene.NozzleGlow(true, buttons, -1f));                 // native: throttle only
        // Never below native's own value.
        Assert.Equal(MathF.Max(expected, .5f), NativeScene.NozzleGlow(true, buttons, 0f, fromThrust: true));
    }

    [Fact]
    public void Glow_from_thrust_is_off_by_default() => Assert.False(new VisualOptions().IsOn(VisualFlags.EngineGlowFromThrustKey));
}
