using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// BR1 — the SYSTEMS list among everything else a flight shows, over 24 frames in which
// the contacts move along the edges. Counts where the list was, and what it touched.
internal sealed partial class Proof
{
    internal bool SystemsOnly { get; init; }

    private void SystemsProof()
    {
        foreach (var (width, height) in Resolutions.Concat([(2500, 2050), (5120, 2050)]))   // and two browser windows on a large screen
        foreach (int mounts in new[] { 3, 5 })
        foreach (bool page in height < 1000 ? new[] { false } : [false, true])
        {
            using var target = new RenderTarget2D(GraphicsDevice, width, height, false, SurfaceFormat.Color, DepthFormat.None);
            var probe = Renderer(compact: true, size: 1f);
            probe.SystemsSlotAlways = page;
            var (mx, my, mw, mh) = MinimapGeometry.CornerPanel(width, height);
            var map = new Rectangle((int)mx, (int)my, (int)mw, (int)mh);
            var places = new HashSet<Point>();
            var touched = new SortedSet<string>();
            using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int step = 0; step < 24; step++)
            {
                probe.Reset();
                Render(probe, Crowded(width, height, mounts, step), target, width, height, new Color(24, 33, 46));
                var pixels = new Color[width * height];
                target.GetData(pixels);
                all.AppendData(MemoryMarshal.AsBytes(pixels.AsSpan()));
                int first = probe.Texts.FindIndex(t => t.Text == "SYSTEMS");
                var list = probe.Texts.GetRange(first, 1 + 2 * mounts);
                places.Add(new((int)list[0].Position.X, (int)list[0].Position.Y));
                foreach (var own in list)
                {
                    if (TextBox(own).Intersects(map)) touched.Add("sector map");
                    foreach (var other in probe.Texts)
                        if (!list.Contains(other) && TextBox(own).Intersects(TextBox(other))) touched.Add(Short(other.Text));
                }
                if (_png && step == 0)
                {
                    WritePng(Path.Combine(_outDir, $"systems-{width}x{height}-{mounts}{(page ? "-page" : "")}.png"), pixels, width, height);
                }
            }
            Console.WriteLine($"BR1 SYSTEMS {width}x{height} mounts={mounts}{(page ? " page" : "")} places={places.Count} [{string.Join(" ", places.Select(p => p.X + "," + p.Y))}] "
                + $"touches={touched.Count} [{string.Join("; ", touched)}] sha256={Convert.ToHexString(all.GetHashAndReset())[..16]}");
            if ((height < 1000 || page) && (places.Count != 1 || touched.Count > 0)) _failures++;
        }
    }

    private Rectangle TextBox(TextDraw text)
    {
        var size = _small.MeasureString(text.Text) * text.Scale;
        return new((int)text.Position.X, (int)text.Position.Y, (int)size.X, (int)size.Y);
    }

    private static HudModel Crowded(int width, int height, int mounts, int step)
    {
        var plain = Scene(width, height, TargetCase.Aleph);
        var frame = plain.Telemetry!.Value with
        {
            WeaponSystems = Enumerable.Range(0, mounts).Select(i => new WeaponStatusRow(i, "PW Gat Gun 3", true, 20, 20, WeaponStatus.Ready)).ToArray(),
        };
        var contacts = new List<HudContact>();
        for (int i = 0; i < 14; i++)
        {
            bool right = i % 2 == 0;
            float y = height * (.12f + .055f * i) + step * 9, x = right ? width - 14 : 14;
            contacts.Add(new HudContact(HudContactKind.Ship, new HudPoint(i % 3 == 0 ? x + (right ? -200 : 200) : x, y % height),
                i % 3 == 0, .9f, new HudColor(.7f, .7f, .7f), false, false, "Rock " + i, 800 + i * 60 + step, null, null, null, false, false, true));
        }
        return HudModel.Create(frame, plain.Context with { TargetPane = null, Target = null, Ripcord = null, Contacts = contacts });
    }
}
