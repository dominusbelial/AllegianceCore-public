using Allegiance.ClientCore.MonoGame.Rendering;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>HX1 — the baked noise of the near-quality fireball has the spread of the computed one it replaces.</summary>
public class ExplosionNoiseTests
{
    [Fact]
    public void It_is_centred_and_as_rough_as_the_computed_noise()
    {
        double sum = 0, squares = 0;
        int n = ExplosionNoise.Size * ExplosionNoise.Size * ExplosionNoise.Size;
        for (int z = 0; z < ExplosionNoise.Size; z++)
            for (int y = 0; y < ExplosionNoise.Size; y++)
                for (int x = 0; x < ExplosionNoise.Size; x++)
                {
                    double v = ExplosionNoise.At(x, y, z);
                    Assert.InRange(v, 0, 1);
                    sum += v;
                    squares += v * v;
                }
        double mean = sum / n;
        Assert.InRange(mean, 0.48, 0.52);
        Assert.InRange(Math.Sqrt(squares / n - mean * mean), 0.125, 0.155);
    }

    [Fact]
    public void It_repeats_without_a_seam()
    {
        // A step over the edge of the volume is no larger than the largest step inside it.
        float inside = 0f, across = 0f;
        for (int z = 0; z < ExplosionNoise.Size; z++)
            for (int y = 0; y < ExplosionNoise.Size; y++)
            {
                for (int x = 1; x < ExplosionNoise.Size; x++)
                    inside = MathF.Max(inside, MathF.Abs(ExplosionNoise.At(x, y, z) - ExplosionNoise.At(x - 1, y, z)));
                across = MathF.Max(across, MathF.Abs(ExplosionNoise.At(0, y, z) - ExplosionNoise.At(ExplosionNoise.Size - 1, y, z)));
            }
        Assert.InRange(across, 0f, inside);
    }
}
