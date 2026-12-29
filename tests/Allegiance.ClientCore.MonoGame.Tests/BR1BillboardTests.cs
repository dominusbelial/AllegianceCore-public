using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BR1 — the quads are computed number by number for the page's interpreter; bit for bit what the vectors gave before.</summary>
public sealed class BR1BillboardTests
{
    [Fact]
    public void The_corners_are_bit_for_bit_those_of_the_vector_form()
    {
        var random = new Random(5);
        float next(float range) => ((float)random.NextDouble() * 2 - 1) * range;
        var view = Matrix.CreateFromYawPitchRoll(0.7f, -0.4f, 1.9f);
        var (right, up, _) = CameraAxes.From(view);
        var items = Enumerable.Range(0, 500).Select(i => new ParticleBillboard(new Vector3(next(900), next(900), next(900)), 0.1f + Math.Abs(next(60)),
            new Color(random.Next(256), random.Next(256), random.Next(256), random.Next(256)), i % 5 == 0 ? 0 : next(7))).ToArray();
        ParticleBillboardBatcher.BuildBillboardArrays(items, view, out var corners, out var indices);
        for (int i = 0; i < items.Length; i++)
        {
            var b = items[i];
            float c = MathF.Cos(b.Angle), s = MathF.Sin(b.Angle);
            Vector3 r = right * c + up * s, u = up * c - right * s;
            Vector3[] expected = [b.CentreEye - r * b.Half + u * b.Half, b.CentreEye + r * b.Half + u * b.Half, b.CentreEye + r * b.Half - u * b.Half, b.CentreEye - r * b.Half - u * b.Half];
            for (int k = 0; k < 4; k++)
            {
                var corner = corners[i * 4 + k];
                Assert.Equal((expected[k], b.Col, new Vector2(k is 1 or 2 ? 1 : 0, k >= 2 ? 1 : 0)), (corner.Position, corner.Color, corner.TextureCoordinate));
            }
            Assert.Equal(new[] { 0, 1, 2, 0, 2, 3 }.Select(k => (short)(i * 4 + k)), indices.Skip(i * 6).Take(6));
        }
    }
}
