// MA-022 — the look comparison in the real client, docked at a real server.
using System.Collections;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Kind = Allegiance.ClientCore.MonoGame.Rendering.LoadoutV2Layout.Kind;

internal sealed class Compare(string work)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private HangarClient _client = null!;

    private ShopModel Shop => _client.Field<ShopModel>("_shopModel");
    private NativeShipRenderer Ships => _client.Field<NativeShipRenderer>("_nativeShipRenderer");
    private HdMaterialRenderer Hd => _client.Field<HdMaterialRenderer>("_hdMaterials");
    private LoadoutV2Layout Layout => _client.Field<LoadoutV2Layout>("_loadoutV2Layout");
    private LookComparison View => _client.Field<LookComparison>("_lookComparison");
    private Dictionary<short, DataHullTypeIGC> Hulls => _client.Field<Dictionary<short, DataHullTypeIGC>>("_hullById");

    private void Open(int[] window, string hud, string mode, string? visuals = null)
    {
        _client = new HangarClient(work, window, hud, visuals: visuals);
        _client.OpenLoadout();
        var upscaling = _client.Field<UpscalingSettings>("_upscaling");
        upscaling.HdTextures = mode != "off"; upscaling.HdPbr = mode == "pbr";
        Ships.HdTexturesEnabled = upscaling.HdTextures; Ships.HdPbrEnabled = upscaling.HdPbr;
        _client.Call("SyncHdMaterialMode");
    }

    /// <summary>Show a hull. Most are locked at this station, so the shop's own rule is bypassed: for pictures only.</summary>
    private void Show(string model)
    {
        var offered = Shop.Catalog.Hulls.Where(h => Model(h) == model).ToArray();
        var hull = offered.Length > 0 ? offered[0] : Hulls.Values.First(h => Model(h) == model);
        typeof(ShopModel).GetMethod("BuyHull", Hidden)!.Invoke(Shop, [hull.HullId, (short?)hull.HullId]);
        Run(3);
    }

    private static string? Model(DataHullTypeIGC h) => h.ModelName?.Trim().ToLowerInvariant();
    private double[] Run(int frames) => [.. Enumerable.Range(0, frames).Select(_ => _client.Frame())];

    private void Point(Kind kind, bool pressed, int index = -1)
    {
        var at = Layout.Elements.First(e => e.Kind == kind && (index < 0 || e.Index == index)).Bounds;
        _client.Set("_hangarScriptMouse", new MouseState((int)at.CenterX, (int)at.CenterY, 0,
            pressed ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
    }

    /// <summary>A real click: over the drawn button, down, up. Returns the frame times.</summary>
    private double[] Click(Kind kind, int index = -1)
    {
        Point(kind, false, index); var times = new List<double> { _client.Frame() };
        Point(kind, true, index); times.Add(_client.Frame());
        _client.Set("_hangarScriptMouse", new MouseState(1, 1, 0, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
        times.Add(_client.Frame());
        return [.. times];
    }

    private double[] OpenView(int then = 20)
    {
        var times = Click(Kind.Compare).ToList();
        for (int i = 0; i < 3000 && View.State == LookComparisonState.Loading; i++) { times.Add(_client.Frame()); Thread.Sleep(1); }
        True(View.State == LookComparisonState.Open, $"the view opens, not {View.State}");
        times.AddRange(Run(then));
        return [.. times];
    }

    // ── pictures ────────────────────────────────────────────────────────

    public void Pictures(string output, string size, string hud, string[] models, string mode)
    {
        Open([.. size.Split('x').Select(int.Parse)], hud, mode);
        using var client = _client;
        string Name(string what) => Path.Combine(output, $"{what}-{size}-{hud}-{mode}");
        foreach (string model in models)
        {
            Show(model);
            client.Until(() => View.State != LookComparisonState.NotOffered, 5);
            Run(30);
            client.Save(client.Still(.8f), Name(model + "-closed"));
            if (View.State == LookComparisonState.NoRemodel) { Console.WriteLine($"MA022 {model}: no remodel"); continue; }
            var closed = Run(200);
            var opening = OpenView();
            var open = Run(200);
            var still = client.Still(.8f);
            client.Save(still, Name(model + "-compare"));
            Click(Kind.Compare);
            var again = OpenView();
            Click(Kind.Compare);
            Console.WriteLine($"MA022_TIME {model} {size} {hud} {mode}\n  closed   {HangarClient.Times(closed)}\n  opening  {HangarClient.Times(opening)}\n  open     {HangarClient.Times(open)}\n  reopened {HangarClient.Times(again)}");
        }
        // Choosing a part while the view is open.
        if (View.State == LookComparisonState.NoRemodel) return;
        OpenView();
        Click(Kind.Slot, 0);
        Point(Kind.Slot, false, 0); Run(2);
        client.Save(client.Still(.8f), Name("part-list"));
    }

    // ── the check ───────────────────────────────────────────────────────

    /// <summary>With a made-up pack: exact copies of two classic ships (the miner is one), box shapes for two others, and
    /// nothing for the rest.</summary>
    public void Check()
    {
        var art = new DirectoryAssetSource(ExternalPaths.Require(ExternalResourceKind.Artwork));
        string pack = Path.Combine(work, "twins");
        Directory.CreateDirectory(pack);
        Environment.SetEnvironmentVariable("ALLEGIANCE_REMODEL_PACK_PATH", pack);
        ShapePack.Build(pack);
        string[] keep = ["quizintv2", "cap401"];
        const string twin = "quizscoutv2", miner = NativeShipResolver.MinerWithOversizedLevel;
        foreach (string file in Directory.GetFiles(pack, "*.mdl"))
            if (!keep.Contains(Path.GetFileNameWithoutExtension(file)) && !file.EndsWith("ma022skin.mdl")) File.Delete(file);
        foreach (string stem in new[] { twin, miner }) File.WriteAllBytes(Path.Combine(pack, stem + ".mdl"), AssetSources.ReadAllBytes(art, stem + ".mdl"));
        string profile = Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS")!;

        // Black behind the ships: the faction's picture (FA1) is not the same on the left and on the right.
        Open([1280, 720], "modern", "off", "factionArt.look=off");
        using var client = _client;
        Console.WriteLine("MA022 models: " + string.Join(' ', Shop.Catalog.Hulls.Select(h => $"{h.HullId}:{Model(h)}")));
        string before = File.Exists(profile) ? File.ReadAllText(profile) : "";

        // The same model in both halves gives the same picture: same scale, angle, camera and light.
        foreach (string stem in new[] { twin, miner })
            foreach (float spin in new[] { 0f, .8f, 2.5f })
            {
                Show(stem);
                _client.Until(() => View.State != LookComparisonState.Loading, 10);   // a click now would close it
                if (View.State != LookComparisonState.Open) OpenView();
                var (left, right) = Halves(client.Still(spin));
                int drawn = left.Count(p => p != Color.Black), different = Differ(left, right);
                // The driver rounds an edge on a pixel border differently at another window position. How often, the
                // classic ship itself tells, drawn in both places.
                var (here, there) = Halves(ClassicTwice(stem, spin));
                int rounding = Differ(here, there);
                Console.WriteLine($"MA022 {stem} at {spin}: {drawn} pixels, {different} differ ({rounding} for classic beside classic), {Box(left)} and {Box(right)}");
                True(drawn > 500 && different == rounding && here.SequenceEqual(left) && Box(left) == Box(right), $"{stem} at {spin}: both halves are equal");
            }
        // The miner is as large as its hit shape in both halves (RZ1).
        var hull = Hulls.Values.First(h => Model(h) == miner);
        True(Math.Abs(Ships.MeshFor(miner)!.ScaleForLength(hull.Length) * Ships.MeshFor(miner, ShipLook.Remodelled)!.MaxVertexRadius - hull.Length / 2) < .01f, "the miner's size");

        // A real remodel looks different, and turning turns both.
        Show(keep[0]); if (View.State != LookComparisonState.Open) client.Until(() => View.State == LookComparisonState.Open, 10);
        var (classic, remodel) = Halves(client.Still(.8f));
        True(!classic.SequenceEqual(remodel), "two different models");
        var turned = Halves(client.Still(2f));
        True(!classic.SequenceEqual(turned.Left) && !remodel.SequenceEqual(turned.Right), "both turn");

        // A ship that the pack lacks: the normal preview, and the control says why. The next ship is compared again.
        const string lacks = ShapePack.LeftOut;
        Show(lacks);
        True(View.State == LookComparisonState.NoRemodel && View.Label!.Value.Text.StartsWith("No remodel"), $"{lacks}: {View.State}");
        True(Layout.CompareBar.Width > 0 && !client.Field<LoadoutV2Presentation>("_loadoutV2Frame").Comparing, "one ship, and the reason");
        Click(Kind.Compare); True(View.State == LookComparisonState.NoRemodel, "nothing to open");
        Show(keep[0]); True(View.State == LookComparisonState.Open, "back to a ship with a remodel");

        // 50 times open and closed.
        Click(Kind.Compare); True(View.State == LookComparisonState.Closed, "closed");
        void Once() { OpenView(1); client.Still(.8f); Click(Kind.Compare); True(View.State == LookComparisonState.Closed, "closed"); }
        for (int i = 0; i < 3; i++) Once();
        (int, object, object, long, int) Now() => (Resources(), Ships.LoadedFor(ShipLook.Classic), Ships.LoadedFor(ShipLook.Remodelled), Hd.ResidentBytes, Hd.ResidentMaterials);
        var steady = Now();
        for (int i = 0; i < 50; i++) Once();
        var after = Now();
        True(steady.Equals(after), $"no leak: {steady} then {after}");
        Console.WriteLine($"MA022 50 times: {after}");

        // Parts, buying and launching with the view open. This time with the shop's own rules.
        var buyable = Shop.BuyableHulls;
        Console.WriteLine("MA022 buyable: " + string.Join(' ', buyable.Select(h => $"{h.HullId}:{Model(h)}")));
        var order = buyable.First(h => Model(h) == keep[0]);
        Shop.SelectHull(order.HullId); Run(3);
        if (View.State != LookComparisonState.Open) OpenView();
        int parts = Shop.ChosenParts.Count;
        int slot = client.Field<LoadoutV2Model>("_loadoutV2Model").SlotRows.ToList().FindIndex(s => s.Filled);
        Click(Kind.Slot, slot); True(client.Field<LoadoutV2Model>("_loadoutV2Model").OpenSlot is not null, "the part list opens");
        Click(Kind.Offer, 0);   // row 0 empties the slot
        True(Shop.ChosenParts.Count == parts - 1 && View.State == LookComparisonState.Open, "a part is taken out, the view stays");
        var session = client.Field<ConnectionSession>("_session");
        var own = session.World.Ships[session.World.MyShipId!.Value];
        Click(Kind.Buy);
        client.Until(() => own.HullId == order.HullId, 10);
        True(own.StationId >= 0 && View.State == LookComparisonState.Open, "bought, still docked, the view stays");
        True(Ships.Look == ShipLook.Classic && (File.Exists(profile) ? File.ReadAllText(profile) : "") == before, "the player's look and profile are untouched");
        Click(Kind.Launch);
        True(!View.Wanted && View.State != LookComparisonState.Open, "closed by the launch");
        client.Until(() => session.World.Ships[session.World.MyShipId!.Value].StationId < 0 && !client.Field<bool>("_dockedActive"), 20);
        Run(10);
        True(View is { Wanted: false, State: LookComparisonState.NotOffered, Stem: null }, "never in flight");
        Console.WriteLine("MA022_CHECK_PASS");
    }

    /// <summary>The two halves below their labels, without the line between them.</summary>
    private (Color[] Left, Color[] Right) Halves(Color[] pixels)
    {
        var (left, right) = LookComparison.Halves(Layout.CompareArea);
        int width = (int)Layout.Viewport.Width, top = (int)(24 * Layout.Scale) + 1;
        Color[] Cut(Allegiance.ClientCore.MonoGame.Flight.TouchRect r) => [.. from y in Enumerable.Range((int)r.Y + top, (int)r.Height - top - 2)
            from x in Enumerable.Range((int)r.X + 2, (int)r.Width - 4) select pixels[y * width + x]];
        return (Cut(left), Cut(right));
    }

    private static int Differ(Color[] a, Color[] b) => a.Zip(b).Count(p => p.First != p.Second);

    private Color[] ClassicTwice(string stem, float spin)
    {
        var gd = _client.Game.GraphicsDevice;
        var whole = gd.Viewport;
        var hull = Hulls[Shop.EffectiveHullId];
        var mesh = Ships.MeshFor(stem)!;
        var (left, right) = LookComparison.Halves(Layout.CompareArea);
        var camera = LookComparison.Camera(hull.HullId, spin, hull.Length / 2, left.Width / left.Height);
        gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Black, 1f, 0);
        foreach (var at in new[] { left, right })
        {
            gd.Viewport = new Viewport((int)at.X, (int)at.Y, (int)at.Width, (int)at.Height);
            string? texture = Ships.TextureStemFor(stem, hull.TextureName);
            Ships.Draw(mesh, texture is null ? null : Ships.TextureFor(texture), camera.World, camera.View, camera.Projection, 1, mesh.ScaleForLength(hull.Length), null, stem, texture);
        }
        gd.Viewport = whole;
        var pixels = new Color[whole.Width * whole.Height];
        gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return pixels;
    }

    private Rectangle Box(Color[] half)
    {
        int width = (int)LookComparison.Halves(Layout.CompareArea).Classic.Width - 4;
        var at = Enumerable.Range(0, half.Length).Where(i => half[i] != Color.Black).ToArray();
        int left = at.Min(i => i % width), top = at[0] / width;
        return new(left, top, at.Max(i => i % width) - left, at[^1] / width - top);
    }

    private int Resources()
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        return ((IEnumerable)typeof(GraphicsDevice).GetField("_resources", Hidden)!.GetValue(_client.Game.GraphicsDevice)!).Cast<WeakReference>().Count(r => r.IsAlive);
    }

    private static void True(bool ok, string what) { if (!ok) throw new InvalidOperationException("MA022 check failed: " + what); }
}
