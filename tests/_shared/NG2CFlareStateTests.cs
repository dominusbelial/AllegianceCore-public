using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>NG2C — the shield flare's depth and culling rules, compiled into the Desktop and the Browser
/// test project. The Desktop project also checks the pixels (NG2CFlarePixelTests).</summary>
public sealed class NG2CFlareStateTests
{
    /// <summary>engine/context.cpp:1026-1027 turns test and write on, engine/geometry.cpp:2018-2023 turns write
    /// off, engine/RasterD3D9.cpp:74 compares less-or-equal, engine/context.cpp:345 culls.</summary>
    [Fact]
    public void Depth_is_tested_but_not_written_and_one_winding_is_culled()
    {
        var depth = ShieldFlareRenderer.FlareDepth;
        Assert.True(depth.DepthBufferEnable);
        Assert.False(depth.DepthBufferWriteEnable);
        Assert.Equal(CompareFunction.LessEqual, depth.DepthBufferFunction);
        Assert.Equal(CullMode.CullCounterClockwiseFace, ShieldFlareRenderer.FlareCull.CullMode);
        Assert.Equal(0f, ShieldFlareRenderer.FlareCull.DepthBias);
        Assert.Equal(0f, ShieldFlareRenderer.FlareCull.SlopeScaleDepthBias);
    }

    /// <summary>From outside, inside or beside the dome, culling leaves each of the 54 triangles once.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(0f, 0f, -5f)]
    [InlineData(0f, 0f, 5f)]
    [InlineData(5f, 1f, -.5f)]
    [InlineData(.1f, .05f, -.3f)]
    public void Culling_leaves_every_triangle_exactly_once(float x, float y, float z)
    {
        Require.Artwork();
        var cap = DirectXMeshFile.Parse(File.ReadAllText(
            Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), "lens30.x")));
        var eye = new Vector3(x, y, z);
        Vector3 P(int v) => new(cap.Positions[3 * v], cap.Positions[3 * v + 1], cap.Positions[3 * v + 2]);
        var kept = cap.Indices.Chunk(3)
            .Where(t => Vector3.Dot(Vector3.Cross(P(t[1]) - P(t[0]), P(t[2]) - P(t[0])), P(t[0]) - eye) > 0f)
            .Select(t => string.Join(",", t.Order())).ToList();
        Assert.Equal(54, kept.Count);
        Assert.Equal(54, kept.Distinct().Count());
    }
}
