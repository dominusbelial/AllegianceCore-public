using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>PF1 — the neutral flower is the full lock's own picture in one colour, for both HUD styles.</summary>
public sealed class PF1PreLockArtTests
{
    [Fact]
    public void Modern_the_same_shape_in_one_colour() => SameShapeOneColour(LockArt.Draw(true, 128), 128, edge: false);

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Classic_the_same_shape_in_one_colour_with_a_dark_rim()
    {
        Require.Artwork();
        var picture = MdlTextureDecoder.Decode(File.ReadAllBytes(LockTextureSource.PathFor(MissileLockFeedback.LockState.Full)!));
        byte[] rgba = MdlTextureDecoder.ToPremultipliedRgba(picture);   // as LockTextures loads it
        var pixels = rgba.Chunk(4).Select(p => new Color(p[0], p[1], p[2], p[3])).ToArray();
        SameShapeOneColour(pixels, picture.Width, edge: true);
    }

    private static void SameShapeOneColour(Color[] full, int size, bool edge)
    {
        var before = (Color[])full.Clone();
        var neutral = LockArt.Neutral(full, size, edge);
        Assert.Equal(before, full);   // the full lock's own picture stays as it is
        int bright = 0;
        for (int i = 0; i < full.Length; i++)
        {
            var (f, n) = (full[i], neutral[i]);
            if (f.A == 0) { Assert.Equal(0, n.R + n.G + n.B); Assert.True(edge || n.A == 0); continue; }
            Assert.True(n.A >= f.A);
            // Every pixel is the one colour, darker or lighter.
            float lit = n.B / 255f;
            Assert.InRange(n.R, LockArt.PreLockColour.R * lit - 2, LockArt.PreLockColour.R * lit + 2);
            Assert.InRange(n.G, LockArt.PreLockColour.G * lit - 2, LockArt.PreLockColour.G * lit + 2);
            if (lit > .9f) bright++;
        }
        Assert.True(bright > full.Length / 50, $"{bright} bright pixels");
    }
}
