using System;
using System.IO;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Xunit;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// VX1 — a hull in front of a blast's CENTRE must not cut the blast out, and a blast wholly
/// behind a hull must stay hidden. The rendered proof is <c>tools/fx1-ejecta-proof occlude</c>;
/// these pin the arithmetic it depends on.
/// </summary>
public class VolumetricDepthTests
{
    private const float Near = 10f, Far = 10000f;
    private const float InvRange = 1f / (Far - 1f);
    private const float FadeLength = 1f / (VolumetricGeometry.SoftnessInv * InvRange);

    private static float Norm(float depth) => LinearDepth.Normalize(depth, 1f, Far);

    [Theory]
    [InlineData(400f, 35f)]
    [InlineData(1800f, 165f)]
    [InlineData(5000f, 350f)]
    public void A_hull_anywhere_behind_the_near_surface_leaves_the_quad_unfaded(float centre, float r)
    {
        float quad = centre * VolumetricGeometry.QuadDepthScale(centre, r, FadeLength, Near);
        Assert.True(quad < centre - r);
        foreach (float hull in new[] { centre - r * 0.99f, centre - r * 0.3f, centre, centre + r })
        {
            Assert.True(quad < hull);   // passes the hardware test
            Assert.Equal(1f, VolumetricGeometry.DepthFade(Norm(hull), Norm(quad)), 2);
        }
        // The quad through the centre, as it was: nothing survives a hull 0.3 r in front of it.
        Assert.Equal(0f, VolumetricGeometry.DepthFade(Norm(centre - r * 0.3f), Norm(centre)));
    }

    [Fact]
    public void The_march_clamp_alone_decides_what_the_hull_hides()
    {
        var forward = new SimVec(0f, 0f, -1f);
        // Sphere of radius 35 centred at 400, seen along its axis.
        var front = VolumetricGeometry.ClampVisibleRange(365f, 435f, 1f, Norm(389.5f), InvRange, forward, forward);
        Assert.True(front.Visible);
        Assert.Equal(24.5f, front.Span, 1);
        Assert.False(VolumetricGeometry.ClampVisibleRange(365f, 435f, 1f, Norm(360f), InvRange, forward, forward).Visible);
    }

    [Theory]
    [InlineData(100f, 165f)]   // camera inside the volume
    [InlineData(30f, 35f)]
    public void With_the_camera_inside_the_quad_stays_beyond_the_near_plane(float centre, float r)
    {
        float quad = centre * VolumetricGeometry.QuadDepthScale(centre, r, FadeLength, Near);
        Assert.InRange(quad, Near * 1.001f, centre);
    }

    [Theory]
    [InlineData(5f)]
    [InlineData(0f)]
    [InlineData(-50f)]
    public void A_centre_behind_the_near_plane_is_left_alone(float centre) =>
        Assert.Equal(1f, VolumetricGeometry.QuadDepthScale(centre, 35f, FadeLength, Near));

    [Fact]
    public void Depth_upload_gives_the_shader_view_z_under_either_register_packing()
    {
        var view = Matrix.CreateLookAt(Vector3.Zero, new Vector3(0.4f, -0.2f, 0.7f), Vector3.Up);
        var p = new Vector3(120f, -35f, 260f);
        float z = Vector3.Transform(p, view).Z;
        var fixedUp = Vector3.Transform(p, LinearDepth.DepthWorldView(view, trueDepth: true));
        Assert.Equal(z, fixedUp.X, 3);   // MojoShader's packing: the shader reads the first column
        Assert.Equal(z, fixedUp.Z, 3);   // a build that keeps the whole matrix reads the third
        Assert.NotEqual(z, Vector3.Transform(p, view).X, 0);
        Assert.Equal(view, LinearDepth.DepthWorldView(view, trueDepth: false));   // Native / Enhanced
    }

    [Fact]
    public void Mirrored_depth_fetch_reads_the_row_counted_from_the_top()
    {
        var plain = DepthTextureBinding.InvViewport(960, 540, mirrored: false);
        var mirrored = DepthTextureBinding.InvViewport(960, 540, mirrored: true);
        Assert.Equal(new Vector2(1f / 960f, 1f / 540f), plain);
        Assert.Equal(plain.X, mirrored.X);
        foreach (int row in new[] { 0, 100, 539 })
        {
            float v = (row + 0.5f) * mirrored.Y;            // gl_FragCoord.y, from the bottom
            float wrapped = v - MathF.Floor(v);             // what the wrapping sampler does
            Assert.Equal(539 - row, (int)(wrapped * 540f));
        }
    }

    /// <summary>MonoGame uploads parameters in Apply, not SetValue. One Apply before the loop
    /// drew every volume at the last blast of the previous frame.</summary>
    [Fact]
    public void Displaced_volumes_apply_their_own_parameters()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        string source = File.ReadAllText(Path.Combine(dir!.FullName,
            "src/Allegiance.ClientCore.Game/Rendering/DisplacedSphereRenderer.cs"));
        int draw = source.IndexOf("gd.DrawUserIndexedPrimitives(", StringComparison.Ordinal);
        int lastSet = source.LastIndexOf(".SetValue(", draw, StringComparison.Ordinal);
        int apply = source.LastIndexOf("pass.Apply();", draw, StringComparison.Ordinal);
        Assert.True(lastSet > 0 && apply > lastSet, "Apply must follow the last SetValue before the draw");
    }
}
