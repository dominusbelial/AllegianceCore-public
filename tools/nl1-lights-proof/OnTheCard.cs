using System.Collections;
using System.Reflection;
using Microsoft.Xna.Framework.Graphics;

/// <summary>resources=on: what the game holds on the graphics card, by kind and size (MonoGame keeps a list of everything it made).</summary>
internal static class OnTheCard
{
    internal static void Print(GraphicsDevice gd)
    {
        var list = (IEnumerable)typeof(GraphicsDevice).GetField("_resources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(gd)!;
        var sums = new Dictionary<string, (int Count, long Bytes)>();
        foreach (object entry in list.Cast<object>().ToArray())
        {
            if ((entry is WeakReference w ? w.Target : entry) is not GraphicsResource { IsDisposed: false } r) continue;
            var (kind, bytes) = r switch
            {
                RenderTarget2D t => ($"target {t.Width}x{t.Height} {t.Format} x{Math.Max(1, t.MultiSampleCount)}",
                    (long)((double)t.Width * t.Height * (Pixel(t.Format) + (t.DepthStencilFormat == DepthFormat.None ? 0 : 4)) * Math.Max(1, t.MultiSampleCount))),
                Texture2D t => ($"texture {t.Width}x{t.Height} {t.Format} {t.LevelCount} levels", Levels(t.Width, t.Height, t.LevelCount, t.Format)),
                TextureCube t => ($"cube {t.Size} {t.Format}", 6 * Levels(t.Size, t.Size, t.LevelCount, t.Format)),
                VertexBuffer v => ($"vertices, {v.VertexDeclaration.VertexStride} bytes each", (long)v.VertexCount * v.VertexDeclaration.VertexStride),
                IndexBuffer x => ("indices", (long)x.IndexCount * (x.IndexElementSize == IndexElementSize.SixteenBits ? 2 : 4)),
                _ => (r.GetType().Name, 0L),
            };
            var sum = sums.GetValueOrDefault(kind);
            sums[kind] = (sum.Count + 1, sum.Bytes + bytes);
        }
        Console.WriteLine($"[card] {sums.Values.Sum(s => s.Bytes) / 1048576.0:F0} MiB in {sums.Values.Sum(s => s.Count)} things");
        foreach (var (kind, sum) in sums.OrderByDescending(s => s.Value.Bytes).Take(16)) Console.WriteLine($"[card] {sum.Bytes / 1048576.0,7:F0} MiB  {sum.Count,5} x {kind}");
    }

    private static double Pixel(SurfaceFormat f) => f switch
    {
        SurfaceFormat.HalfVector4 => 8, SurfaceFormat.Vector4 => 16, SurfaceFormat.Dxt1 or SurfaceFormat.Dxt1SRgb => .5,
        SurfaceFormat.Alpha8 => 1, _ when f.ToString().StartsWith("Dxt") || f.ToString().StartsWith("Bc") => 1, _ => 4,
    };
    private static long Levels(int w, int h, int levels, SurfaceFormat f)
    {
        double sum = 0;
        for (int i = 0; i < levels; i++) sum += Math.Max(1, w >> i) * (double)Math.Max(1, h >> i) * Pixel(f);
        return (long)sum;
    }
}
