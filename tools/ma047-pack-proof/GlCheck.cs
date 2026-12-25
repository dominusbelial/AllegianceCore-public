// MA-047 — the "check" mode.
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.LookPacks;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;

internal sealed class GlCheck : Game
{
    private const int Size = 64;
    private const string Red = "FF0000", Green = "00FF00", Blue = "0000FF", Yellow = "FFFF00", White = "FFFFFF";
    private readonly string _packs, _art, _look;

    public GlCheck(string work)
    {
        (_packs, _art, _look) = (Path.Combine(work, "look-packs"), Path.Combine(work, "art"), Path.Combine(work, "remodel"));
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = Size, PreferredBackBufferHeight = Size, GraphicsProfile = GraphicsProfile.HiDef };
    }

    public new void Run()
    {
        RunOneFrame();
        PackMaker.WriteArt(_art);
        Directory.CreateDirectory(_look);
        File.WriteAllBytes(Path.Combine(_look, "hull.mdl"), PackMaker.Model("hull", [PackMaker.Ball("hullbmp", 10, 8)]));
        File.WriteAllBytes(Path.Combine(_look, "hullbmp.mdl"), PackMaker.Texture("hullbmp", (255, 255, 0)));
        Pack("blue", ("hull.mdl", PackMaker.Model("hull", [PackMaker.Ball("bluebmp", 10, 32, spikes: true)], new Allegiance.Tools.MdlToGlb.GlbLodLevel(8, [PackMaker.Ball("whitebmp", 10, 8)]))),
            ("bluebmp.png", PackMaker.Png((0, 0, 255), size: 512)), ("whitebmp.png", PackMaker.Png((255, 255, 255))), ("station.png", PackMaker.Png((0, 0, 255))));
        Pack("green", ("hullbmp.mdl", PackMaker.Texture("hullbmp", (0, 255, 0))), ("station.png", PackMaker.Png((0, 255, 0))));
        foreach (var mode in new[] { HdDrawMode.Off, HdDrawMode.Classic, HdDrawMode.Pbr }) Pictures(mode);
        Remodel();
        Limits();
        Sounds();
        Console.WriteLine("MA047_GL_PASS");
    }

    private void Pack(string id, params (string Name, byte[] Data)[] files)
    {
        string dir = PackMaker.Folder(_packs, id);
        foreach (var (name, data) in files) File.WriteAllBytes(Path.Combine(dir, name), data);
    }

    private LookPackList List(params string[] on) => new(_packs, on, () => new LookArtIndex(new DirectoryAssetSource(_art), _ => true));

    private void Pictures(HdDrawMode mode)
    {
        var art = new DirectoryAssetSource(_art);
        using var hd = new HdMaterialRenderer(GraphicsDevice, NativeMaterialParts.NativeReader(art)) { Mode = mode, Streaming = true };
        using var ships = new NativeShipRenderer(GraphicsDevice, art, hd: hd);
        using var stations = new NativeStationRenderer(GraphicsDevice, art, hd);
        using var packs = new LookPackArt(GraphicsDevice, hd);
        using var depth = new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine(ClientContent.Path, "Shaders/LinearDepth.ogl.mgfxo")));
        (string Hash, string Colour) Ship(float away = 30) => Draw((v, p) => ships.Draw(ships.MeshFor("hull")!, ships.TextureFor("hullbmp"), Matrix.Identity, v, p, 1, 1, null, "hull", "hullbmp"), away);
        (string Hash, string Colour) Station() => Draw((v, p) => stations.Draw(stations.MeshFor("station")!, stations.TextureFor("stationbmp"), Matrix.Identity, v, p, .2f, null, "station", "stationbmp"), 30);
        string Depth() => Draw((v, p) => ships.DrawDepth(ships.MeshFor("hull")!, Matrix.Identity, v, p, 1, depth, 1, 100, modelStem: "hull"), 30).Hash;
        string Shape() => $"{ships.MeshFor("hull")!.MaxVertexRadius} {ships.MeshRadius("hull")} {ships.ShieldEllipse("hull")} {string.Join(';', ships.FramesFor("hull")!.Select(f => f.Name + string.Join(',', f.Position)))} "
            + $"{stations.MeshFor("station")!.MaxVertexRadius}";

        var (ship, station, silhouette, shape) = (Ship(), Station(), Depth(), Shape());
        True(ship.Colour == Red && station.Colour == Red, $"{mode}: the originals are red: {ship.Colour} {station.Colour}");
        var list = List();
        void Use() { hd.LookPacks = list.Active is null ? null : packs; packs.Use(list.Active); }
        int Load(string what)
        {
            for (int i = 1; i < 5000; i++)
            {
                hd.PumpUploads(0);   // the smallest step: one slice
                Ship(); Station();
                if (packs.Loading == 0) return i;
                Thread.Sleep(1);
            }
            throw new InvalidOperationException($"{mode}: {what} never loaded");
        }
        void Toggle(string id) { list.Toggle(Array.IndexOf(["blue", "green"], id)); list.Finish(); Use(); }

        Toggle("blue");
        True(Ship() == ship && Station() == station, $"{mode}: the old picture stays while the pack loads");
        hd.PumpUploads(0);
        True(Ship() == ship, $"{mode}: and after the first slice");
        int frames = Load("blue");
        var blue = Ship();
        True(blue.Colour == Blue && Station().Colour == Blue && frames > 3, $"{mode}: blue pack: {blue.Colour} {Station().Colour} after {frames} frames");
        True(Depth() != silhouette, $"{mode}: the depth pass shows the pack's shape");
        True(Shape() == shape, $"{mode}: scale, shield and mounts are the original's: {Shape()}");
        True(Ship(400).Colour == White, $"{mode}: the pack's simpler model in the distance: {Ship(400).Colour}");
        packs.FullDetail = true;
        True(Ship(400).Colour == Blue, $"{mode}: full detail");
        packs.FullDetail = false;

        // Green on top: it has the hull's texture, which Blue's model does not wear, and the station's picture.
        Toggle("green");
        True(Ship() == blue && Station().Colour == Blue, $"{mode}: Blue stays until Green is loaded");
        Load("green");
        True(Ship() == blue && Station().Colour == Green, $"{mode}: Green wins for the station only");
        Toggle("blue");
        Load("green alone");
        True(Ship().Colour == Green && Station().Colour == Green, $"{mode}: a texture alone on the original model: {Ship().Colour}");
        Toggle("green");
        True(Ship() == ship && Station() == station && Depth() == silhouette, $"{mode}: off again is the previous picture, in the same frame");
        True(packs.GraphicsBytes == 0 && packs.Ready == 0, $"{mode}: and the memory is free: {packs.GraphicsBytes}");

        int before = 0;
        for (int i = 0; i < 24; i++)
        {
            Toggle("blue"); Load("again"); True(Ship() == blue, "the same picture each time"); Toggle("blue");
            Toggle("green"); for (int s = 0; s < i % 5; s++) hd.PumpUploads(0); Toggle("green");   // taken back while it loads
            if (i == 3) before = LiveResources();
        }
        True(packs.GraphicsBytes == 0 && LiveResources() <= before, $"{mode}: no leak in 48 switches: {before} then {LiveResources()}");

        // The files are gone after the check: the original, and no crash.
        Toggle("blue");
        string hull = Path.Combine(_packs, "blue", "hull.mdl"), away = hull + ".away";
        File.Move(hull, away);
        try { Load("gone"); True(Ship() == ship && Station().Colour == Blue, $"{mode}: a file that went away"); }
        finally { File.Move(away, hull); }

        // Recorded runs: no frame shows the original.
        hd.Streaming = false;
        Toggle("blue"); Toggle("blue");
        True(Ship().Colour == Blue, $"{mode}: without streaming the first draw is complete");
        Console.WriteLine($"MA047 {mode}: blue pack on screen after {frames} one-slice frames");
    }

    private void Remodel()
    {
        var art = new DirectoryAssetSource(_art);
        using var hd = new HdMaterialRenderer(GraphicsDevice, NativeMaterialParts.NativeReader(art)) { Mode = HdDrawMode.Off };
        using var ships = new NativeShipRenderer(GraphicsDevice, art, hd: hd, remodel: new LookAssetSource(new DirectoryAssetSource(_look), art));
        using var packs = new LookPackArt(GraphicsDevice, hd);
        string Colour(ShipLook look) => Draw((v, p) => ships.Draw(ships.MeshFor("hull", look)!, ships.TextureFor("hullbmp", look), Matrix.Identity, v, p, 1, 1, null, "hull", "hullbmp", wanted: look), 30).Colour;
        True(Colour(ShipLook.Classic) == Red && Colour(ShipLook.Remodelled) == Yellow, "both looks");
        var list = List("green");
        list.Finish(); hd.LookPacks = packs; packs.Use(list.Active);
        True(Colour(ShipLook.Classic) == Green && Colour(ShipLook.Remodelled) == Yellow, "a pack's texture does not go on a remodel");
        list.Toggle(0); list.Finish(); packs.Use(list.Active);
        True(Colour(ShipLook.Classic) == Blue && Colour(ShipLook.Remodelled) == Blue, "a pack's model wins over both looks");
        list.Toggle(0); list.Toggle(1); list.Finish(); packs.Use(list.Active);
        True(Colour(ShipLook.Classic) == Red && Colour(ShipLook.Remodelled) == Yellow, "both looks again");
    }

    private void Limits()
    {
        var art = new DirectoryAssetSource(_art);
        using var hd = new HdMaterialRenderer(GraphicsDevice, NativeMaterialParts.NativeReader(art)) { Mode = HdDrawMode.Off };
        using var ships = new NativeShipRenderer(GraphicsDevice, art, hd: hd);
        var log = new List<string>();
        using var packs = new LookPackArt(GraphicsDevice, hd, log.Add) { MaxGraphicsBytes = 100_000 };
        var list = List("blue");
        list.Finish(); hd.LookPacks = packs; packs.Use(list.Active);
        string colour = Draw((v, p) => ships.Draw(ships.MeshFor("hull")!, ships.TextureFor("hullbmp"), Matrix.Identity, v, p, 1, 1, null, "hull", "hullbmp"), 30).Colour;
        True(colour == Red && packs.GraphicsBytes <= 100_000 && log.Any(l => l.Contains("no graphics memory left for 'hull'")), "a pack that does not fit shows the original: " + colour);
    }

    private void Sounds()
    {
        Content.RootDirectory = ClientContent.Path;
        using var sound = new SoundManager(Content, new AudioDevice(diagnostic: Console.WriteLine));
        sound.Load();
        if (!sound.IsLoaded) { Console.WriteLine("MA047 no sound device: sounds not checked"); return; }
        sound.NewEffects = false;   // the original station loop, not the port's own hangar
        T Hidden<T>(string field) => (T)typeof(SoundManager).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sound)!;
        Pack("tones", ("mmissile.wav", PackMaker.Wave(.5, 440)), ("shipint.wav", PackMaker.Wave(.5, 220, channels: 2)), ("pulselaser.wav", PackMaker.Wave(.05, 880)));
        sound.StartMissileAmbient(7, .5f);
        sound.SetStationInteriorAmbient(1);
        sound.StartWeaponBurst(0, 0);
        var loops = Hidden<Dictionary<short, AudioVoice>>("_missileAmbients").Values.Concat(Hidden<Dictionary<int, AudioVoice>>("_weaponBursts").Values)
            .Append(Hidden<AudioVoice>("_stationInteriorAmbient")).ToArray();
        True(loops.Length == 3 && loops.All(l => l.State == SoundState.Playing), "three kinds of loops play");
        var settings = loops.Select(l => (l.Volume, l.Pitch, l.Pan)).ToArray();
        var list = List("tones");
        list.Finish();
        for (int i = 0; i < 20; i++)
        {
            sound.UsePackSounds(list.Active!.Sounds);
            True(sound.PackSoundStems.Count == 3, "three pack sounds");
            sound.UpdateAudioFrame(.02f);
            True(loops.All(l => l.State == SoundState.Playing) && loops.Select(l => (l.Volume, l.Pitch, l.Pan)).SequenceEqual(settings), "running loops change over and keep their volume and pitch");
            sound.StartWeaponBurst(1, 0); sound.StopWeaponBurst(1);
            sound.UsePackSounds(null);
            sound.UpdateAudioFrame(.02f);
            True(sound.PackSoundStems.Count == 0 && loops.All(l => l.State == SoundState.Playing), "off again: the originals go on");
        }
        sound.UsePackSounds(list.Active!.Sounds);   // closing the client with a pack on
        Console.WriteLine("MA047 sounds: 3 loops changed over 40 times without stopping");
    }

    private int LiveResources()
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        return ((IEnumerable)typeof(GraphicsDevice).GetField("_resources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(GraphicsDevice)!)
            .Cast<WeakReference>().Count(r => r.IsAlive);
    }

    private (string Hash, string Colour) Draw(Action<Matrix, Matrix> draw, float away)
    {
        using var target = new RenderTarget2D(GraphicsDevice, Size, Size, false, SurfaceFormat.Color, DepthFormat.Depth24);
        GraphicsDevice.SetRenderTarget(target);
        GraphicsDevice.Clear(Color.Black);
        draw(Matrix.CreateLookAt(new(0, 0, away), Vector3.Zero, Vector3.Up), Matrix.CreatePerspectiveFieldOfView(.8f, 1, .5f, 1000));
        GraphicsDevice.SetRenderTarget(null);
        var pixels = new Color[Size * Size];
        target.GetData(pixels);
        var middle = pixels[Size * Size / 2 + Size / 2].ToVector3();
        float top = Math.Max(middle.X, Math.Max(middle.Y, middle.Z));
        string Channel(float v) => top > 0 && v > .5f * top ? "FF" : "00";
        return (Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan()))), Channel(middle.X) + Channel(middle.Y) + Channel(middle.Z));
    }

    private static void True(bool ok, string what) { if (!ok) throw new InvalidOperationException("MA047 check failed: " + what); }
}
