// MA-020 — the "live" mode: the switch that never waits, on a real GL context.
using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework.Graphics;

internal sealed partial class LookCheck
{
    public void CheckLive()
    {
        RunOneFrame();
        WritePacks();
        StreamedHd("classic-hd", "classic", (0, 255, 0), "hullbmp", "skinbmp", "ownbmp");
        StreamedHd("look-hd", "look", (255, 255, 0), "hullbmp");
        string output = Capture(Live);
        foreach (string stem in new[] { "plain", "broken", "notexture" })
            True(output.Split('\n').Count(l => l.StartsWith($"[look] no remodel for '{stem}'")) == 3, "one line for each of three renderers: " + stem + "\n" + output);
        Console.Write(output);
        Console.WriteLine("MA020_GL_PASS");
    }

    private NativeShipRenderer NewShips(out HdMaterialRenderer hd, bool streaming)
    {
        var classic = new DirectoryAssetSource(Path.Combine(_work, "classic"));
        var look = new LookAssetSource(new DirectoryAssetSource(Path.Combine(_work, "look")), classic);
        hd = new HdMaterialRenderer(GraphicsDevice, NativeMaterialParts.NativeReader(classic), new(Path.Combine(_work, "classic-hd"))) { Mode = HdDrawMode.Off, Streaming = streaming };
        return new NativeShipRenderer(GraphicsDevice, classic, hd: hd, remodel: look, remodelHdPack: new(Path.Combine(_work, "look-hd")));
    }

    private int LiveResources()
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        return ((IEnumerable)typeof(GraphicsDevice).GetField("_resources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(GraphicsDevice)!)
            .Cast<WeakReference>().Count(r => r.IsAlive);
    }

    private static T Hidden<T>(object owner, string field)
        => (T)owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private void Live()
    {
        foreach (var mode in new[] { HdDrawMode.Off, HdDrawMode.Classic, HdDrawMode.Pbr })
        {
            var ships = NewShips(out var hd, streaming: true); hd.Mode = mode;
            var whole = NewShips(out var wholeHd, streaming: false); wholeHd.Mode = mode;
            using (hd) using (wholeHd) using (ships) using (whole)
            {
                void Frame() { ships.PumpLooks(); hd.PumpUploads(0); Thread.Sleep(1); }   // the smallest step: one slice
                int Until(string stem, ShipLook look, Action<ShipLook>? each = null)
                {
                    for (int i = 1; i < 5000; i++)
                    {
                        Frame();
                        var shown = ships.ShownLook(stem);
                        each?.Invoke(shown);
                        if (shown == look) return i;
                    }
                    throw new InvalidOperationException($"{mode}: '{stem}' never became {look}");
                }
                string classic = Draw(whole, "hull", ShipLook.Classic).Hash, remodelled = Draw(whole, "hull", ShipLook.Remodelled).Hash;

                // Before the switch: classic, and nothing is loaded for the other look.
                True(ships.ShownLook("hull") == ShipLook.Classic, "classic first");
                for (int i = 0; i < 200 && Draw(ships, "hull", ShipLook.Classic).Hash != classic; i++) Frame();
                True(Draw(ships, "hull", ShipLook.Classic).Hash == classic, $"{mode}: classic picture");
                True(ships.LoadedFor(ShipLook.Remodelled).Models == 0, "nothing is loaded before it is asked for");

                // The switch: the old look stays, whole, until the new one is complete. Never a plain or mixed picture.
                int revision = ships.ShownRevision;
                ships.Look = ShipLook.Remodelled;
                True(ships.ShownLook("hull") == ShipLook.Classic, "the switch does not wait");
                int frames = Until("hull", ShipLook.Remodelled, shown =>
                {
                    var (hash, colour) = Draw(ships, "hull", shown);
                    if (shown == ShipLook.Classic) True(hash == classic, $"{mode}: the classic ship changed while the remodel loads");
                    else True(colour == (mode == HdDrawMode.Off ? Blue : Yellow), $"{mode}: first remodelled picture is {colour}");
                });
                True(frames > 3 && ships.ShownRevision == revision + 1, $"{mode}: {frames} frames, revision {ships.ShownRevision - revision}");
                for (int i = 0; i < 200 && Draw(ships, "hull", ShipLook.Remodelled).Hash != remodelled; i++) Frame();
                True(Draw(ships, "hull", ShipLook.Remodelled).Hash == remodelled, $"{mode}: sliced upload gives the same picture as a whole load");

                // The copy in main memory is gone, and can still be read again.
                var parts = ships.MeshFor("hull", ShipLook.Remodelled)!.Materials;
                True(Hidden<object?>(parts, "_vertices") is null && Hidden<object?>(parts, "_indices") is null, "prepared arrays released");
                True(Hidden<IDictionary>(ships, "_lookJobs").Count == 0, "no job is kept");
                var (vertices, indices) = Hidden<Func<(VertexPositionNormalTexture[], uint[])>>(parts, "_reread")();
                True(vertices.Length == 48 && indices.Length == 72, "the arrays can be read again");

                // Back: at once, the classic art is still there.
                ships.Look = ShipLook.Classic;
                True(ships.ShownLook("hull") == ShipLook.Classic && Draw(ships, "hull", ShipLook.Classic).Hash == classic, $"{mode}: back to classic");

                // Missing and damaged remodels stay classic and are asked for only once.
                ships.Look = ShipLook.Remodelled;
                foreach (string stem in new[] { "plain", "broken", "notexture" })
                {
                    for (int i = 0; i < 2000 && !ships.LookDecided(stem); i++) { ships.ShownLook(stem); Frame(); }
                    True(ships.LookDecided(stem) && !ships.HasUsableRemodel(stem) && ships.ShownLook(stem) == ShipLook.Classic, stem + " stays classic");
                }
                True(ships.ShownLook("newship") == ShipLook.Classic, "a look cannot add a ship");

                // A press that is taken back while the ship loads; then a ship first seen after the switch.
                ships.ShownLook("own"); Frame();
                ships.Look = ShipLook.Classic;
                for (int i = 0; i < 300; i++) { Frame(); True(ships.ShownLook("own") == ShipLook.Classic, "taken back"); }
                ships.Look = ShipLook.Remodelled;
                Until("own", ShipLook.Remodelled);
                ships.PreloadLooks(["skin"]);
                Until("skin", ShipLook.Remodelled);
                True(ReferenceEquals(ships.TextureFor("skinbmp"), ships.TextureFor("skinbmp", ShipLook.Remodelled)), "a shared texture is loaded once");

                // 50 switches there and back.
                void Swap() { ships.Look = 1 - ships.Look; var shown = ships.ShownLook("hull"); Until("hull", ships.Look); Draw(ships, "hull", ships.ShownLook("hull")); }
                for (int i = 0; i < 4; i++) Swap();
                var steady = (LiveResources(), ships.LoadedFor(ShipLook.Classic), ships.LoadedFor(ShipLook.Remodelled), hd.ResidentBytes, hd.ResidentMaterials);
                for (int i = 0; i < 100; i++) Swap();
                var after = (LiveResources(), ships.LoadedFor(ShipLook.Classic), ships.LoadedFor(ShipLook.Remodelled), hd.ResidentBytes, hd.ResidentMaterials);
                True(steady == after, $"{mode}: no leak: {steady} then {after}");
                Console.WriteLine($"MA020 {mode}: changed over after {frames} one-slice frames; 50 switches: {after}");
            }
        }
        // Closing the client in the middle of a load.
        int before = LiveResources();
        for (int steps = 0; steps < 8; steps++)
        {
            var ships = NewShips(out var hd, streaming: true);
            ships.Look = ShipLook.Remodelled;
            ships.ShownLook("hull"); ships.PumpLooks();
            Thread.Sleep(20);
            for (int i = 0; i < steps; i++) hd.PumpUploads(0);
            ships.LookFor("hull", ShipLook.Remodelled);        // the inspector asks while it loads
            True(ships.HasUsableRemodel("hull") && Hidden<IDictionary>(ships, "_lookJobs").Count == 0, "a waiting caller takes over");
            ships.PreloadLooks(["own"]); ships.PumpLooks(); hd.PumpUploads(0);
            ships.Dispose(); hd.Dispose();
        }
        int left = LiveResources();
        True(left <= before, $"disposed in the middle of a load: {before} then {left} resources");
    }

    private void StreamedHd(string folder, string native, (byte R, byte G, byte B) colour, params string[] stems)
    {
        foreach (string stem in stems)
        {
            string dir = Directory.CreateDirectory(Path.Combine(_work, folder, "textures", stem)).FullName;
            TestPack.Dds(Path.Combine(dir, "basecolor.dds"), 3, 64, Solid(64, colour.R, colour.G, colour.B));
            TestPack.Dds(Path.Combine(dir, "emission.dds"), 3, 64, Solid(64, 0, 0, 0));
            TestPack.Dds(Path.Combine(dir, "normal.dds"), 5, 64, null);
            TestPack.Dds(Path.Combine(dir, "metallic.dds"), 4, 64, null);
            TestPack.Dds(Path.Combine(dir, "roughness.dds"), 4, 64, null);
        }
        TestPack.Manifest(Path.Combine(_work, folder), stems.Select(s => (s, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(_work, native, s + ".mdl")))))));
    }
}
