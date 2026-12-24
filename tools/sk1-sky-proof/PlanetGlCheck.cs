using System.Buffers.Binary;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vec = System.Numerics.Vector3;

/// <summary>SK3B — a planet pack of plain colours, so that nothing here needs the private art.</summary>
internal static class PlainPack
{
    private const int Size = 64;

    /// <summary>One cube map; every face has one value (red, green) or one grey colour, 0..255.</summary>
    public static byte[] Cube(int dxgi, Func<int, (byte A, byte B)> face)
    {
        using var file = new MemoryStream();
        var w = new BinaryWriter(file);
        int levels = int.Log2(Size) + 1;
        w.Write(0x20534444);
        foreach (int v in new[] { 124, 0xA1007, Size, Size, 0, 0, levels }) w.Write(v);
        for (int i = 0; i < 11; i++) w.Write(0);
        foreach (int v in new[] { 32, 4, 0x30315844, 0, 0, 0, 0, 0, 0x401008, 0xFE00, 0, 0, 0, dxgi, 3, 4, 1, 0 }) w.Write(v);
        Span<byte> block = stackalloc byte[16];
        for (int f = 0; f < 6; f++)
        {
            var (a, b) = face(f);
            block.Clear();
            if (dxgi == 99)
            {
                // BC7 mode 6, both ends the same grey: 7 bits per channel and the shared last bit.
                UInt128 bits = 1u << 6;
                int at = 7;
                void Put(int v, int n) { bits |= (UInt128)(uint)v << at; at += n; }
                for (int i = 0; i < 6; i++) Put(a >> 1, 7);
                Put(127, 7); Put(127, 7); Put(a & 1, 1); Put(a & 1, 1);
                BinaryPrimitives.WriteUInt128LittleEndian(block, bits);
            }
            else (block[0], block[1], block[8], block[9]) = (a, a, b, b);
            for (int side = Size; side > 0; side /= 2)
                for (int i = Math.Max(1, side / 4) * Math.Max(1, side / 4); i > 0; i--) w.Write(block[..(dxgi == 80 ? 8 : 16)]);
        }
        return file.ToArray();
    }

    /// <summary>Colour per face from <paramref name="colour"/>, level ground, no clouds, no glow.</summary>
    public static string Write(string root, Func<int, byte> colour)
    {
        foreach (var world in Enum.GetValues<PlanetWorld>())
        {
            string folder = Path.Combine(root, "planets", PlanetNumbers.Of(world).Folder);
            Directory.CreateDirectory(folder);
            void Save(string name, int dxgi, Func<int, (byte, byte)> face) => File.WriteAllBytes(Path.Combine(folder, name + ".dds"), Cube(dxgi, face));
            Save("color", 99, f => (colour(f), 0));
            Save("height", 80, _ => (128, 0));
            Save("mask", 83, _ => (0, 0));
            Save("cloud", 83, _ => (0, 0));
            if (world != PlanetWorld.Ember) Save("thin", 80, _ => (0, 0));
            if (world == PlanetWorld.Tempest) Save("flow", 83, _ => (128, 128));
        }
        return Path.Combine(root, "planets");
    }
}

/// <summary>SK3B — what only a graphics card can show: colour read as sRGB, no line along the edges of the cube map, the lit side toward
/// the sun of every shipped sector, the sun covered, damaged files refused, nothing allocated per frame and everything freed.</summary>
internal sealed class PlanetGlCheck : Game
{
    private const int Size = 192;
    private int _bad;
    private RenderTarget2D _target = null!;
    private Matrix _projection;
    private readonly Vector4[] _pixels = new Vector4[Size * Size];
    public PlanetGlCheck() => _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64, GraphicsProfile = GraphicsProfile.HiDef };

    private void Must(bool good, string what) { Console.WriteLine($"[check] {(good ? "ok  " : "FAIL")} {what}"); if (!good) _bad++; }

    private static void Load(PlanetRenderer planets, PlanetWorld world)
    {
        var limit = System.Diagnostics.Stopwatch.StartNew();
        while (planets.Loaded != world && !planets.Failed(world) && limit.Elapsed.TotalSeconds < 20) { planets.Want(world); Thread.Sleep(1); }
    }

    private void Draw(PlanetRenderer planets, SectorLook look, Vec forward, float height = 1.2f, float behind = 0f)
    {
        var f = new Vector3(forward.X, forward.Y, forward.Z);
        _projection = Matrix.CreatePerspectiveFieldOfView(height, 1f, 1f, 80000f);
        GraphicsDevice.SetRenderTarget(_target);
        GraphicsDevice.Clear(new Color(0, 0, 0, 0));
        if (behind > 0) GraphicsDevice.Clear(ClearOptions.Target, new Vector4(behind), 1f, 0);
        GraphicsDevice.DepthStencilState = DepthStencilState.None;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        planets.Draw(new SkyDraw(Matrix.CreateLookAt(Vector3.Zero, f, Vector3.UnitZ), _projection, look, null));
        GraphicsDevice.SetRenderTarget(null);
    }

    private Vector4[] Read() { _target.GetData(_pixels); return _pixels; }
    private Vector4 At(int x, int y) => _pixels[y * Size + x];

    public int Check(string work, IEnumerable<(string Map, DataClusterIGC Cluster)> shipped)
    {
        RunOneFrame();
        var effect = new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Content/Shaders/Planet.ogl.mgfxo")));
        _target = new(GraphicsDevice, Size, Size, false, SurfaceFormat.Vector4, DepthFormat.None);
        var gl = HdCompressedUpload.TryCreate();
        Must(gl is { Bptc: true }, "the card can read the pack");
        if (_bad > 0) return 1;
        PlanetRenderer Pack(string name, Func<int, byte> colour) => new(GraphicsDevice, effect, gl!, PlainPack.Write(Path.Combine(work, name), colour)) { Turned = 0, Dim = 1f };
        var home = shipped.First(s => s.Cluster.PlanetRadius > 0).Cluster;
        (SectorLook Look, Vec Forward) Pose(string picture, float phase, byte radius = 125, float elevation = 0)
        {
            var (cluster, forward) = PlanetProof.Posed(home, picture, phase, radius, elevation);
            return (SectorLook.From(cluster), forward);
        }
        void Settle(PlanetRenderer p, SectorLook look, Vec forward) { Load(p, look.Planet!.Value.World); do { Draw(p, look, forward); Thread.Sleep(20); } while (p.Loaded is not null && !p.Settled); }

        // sRGB: the light from half-bright ground is half that from white ground, once the light of the air is taken off.
        var (day, ahead) = Pose("nebplnt40bmp", 0);
        var light = new float[3];
        byte[] greys = [0, 188, 255];
        for (int i = 0; i < 3; i++)
        {
            using var plain = Pack("grey" + i, _ => greys[i]);
            Settle(plain, day, ahead);
            Read();
            light[i] = Light(At(Size / 2, Size / 2));
        }
        float half = (light[1] - light[0]) / (light[2] - light[0]);
        Must(half is > 0.46f and < 0.54f, $"colour is read as sRGB: ground stored as 188 gives {half:0.00} of the light of 255 (0.50 if decoded, 0.74 if not)");

        // Cube edges: between a white and a black face the card must blend over a texel, which is several pixels wide here.
        using (var faces = Pack("faces", f => f is 4 or 5 ? (byte)255 : (byte)0))
        {
            var (large, toward) = Pose("nebplnt40bmp", 0, 255);
            // The edge between +X and +Z is 45 degrees from the meridian that faces the viewer.
            faces.Turned = PlanetNumbers.Of(PlanetWorld.Ember).Facing - 45;
            Settle(faces, large, toward);
            int Between(float height)
            {
                Draw(faces, large, toward, height); Read();
                float low = float.MaxValue, high = 0; int n = 0;
                for (int x = 0; x < Size; x++) { float v = At(x, Size / 2).Y; low = Math.Min(low, v); high = Math.Max(high, v); }
                for (int x = 0; x < Size; x++) if (At(x, Size / 2).Y is var v && v > low + (high - low) * 0.1f && v < high - (high - low) * 0.1f) n++;
                return high - low > 0.2f ? n : -1;
            }
            int blended = Between(0.12f);
            Must(blended >= 8, $"the edge between two faces is blended over {blended} pixels");
        }

        using var planets = Pack("white", _ => 200);
        // The sun's side, for every sector we ship, from the picture alone.
        float worst = 1; int seen = 0; string where = "";
        foreach (var (map, cluster) in shipped)
        {
            var look = SectorLook.From(cluster);
            if (look.Planet is not { } planet) continue;
            Settle(planets, look, planet.Direction);
            Draw(planets, look, planet.Direction, planet.HalfAngle * 2.4f); Read();
            Vector2 sum = default; float all = 0;
            for (int i = 0; i < _pixels.Length; i++)
            {
                float l = _pixels[i].X * 0.2126f + _pixels[i].Y * 0.7152f + _pixels[i].Z * 0.0722f;
                sum += new Vector2(i % Size + 0.5f - Size / 2f, Size / 2f - i / Size - 0.5f) * l; all += l;
            }
            // Where native's light on the hulls comes from, in the picture's plane.
            var key = NativeScene.Light(cluster).KeyDirection;
            Vec sun = new(-key.X, -key.Y, -key.Z), right = Vec.Normalize(Vec.Cross(planet.Direction, Vec.UnitZ)), up = Vec.Cross(right, planet.Direction);
            var side = new Vector2(Vec.Dot(sun, right), Vec.Dot(sun, up));
            if (all < 1f) { worst = -1; where = map + " " + cluster.ClusterId + " (nothing drawn)"; continue; }
            if (side.Length() < 0.1f) continue;   // the sun is straight behind the viewer
            float agree = Vector2.Dot(Vector2.Normalize(sum), Vector2.Normalize(side)); seen++;
            if (agree < worst) (worst, where) = (agree, $"{map} {cluster.ClusterId}");
        }
        Must(seen >= 10 && worst > 0.94f, $"{seen} shipped sectors: the lit side faces the light of the hulls, worst cosine {worst:0.000} at {where}");

        // What is behind the globe is gone, on the night side too; beside it nothing changes.
        foreach (string picture in new[] { "nebplnt40bmp", "nebplnt33bmp", "nebplnt09bmp" })
        {
            var (night, to) = Pose(picture, 180);
            Settle(planets, night, to);
            Draw(planets, night, to, 1.2f, behind: 8f); Read();
            Must(At(Size / 2, Size / 2).X < 0.05f && Math.Abs(At(2, 2).X - 8f) < 0.01f, $"{night.Planet!.Value.World}: a sun of 8 behind the night side shows as {At(Size / 2, Size / 2).X:0.000}, beside it as {At(2, 2).X:0.0}");
        }

        // Drawing allocates nothing. The first frames build shaders and states.
        var (steady, at) = Pose("nebplnt09bmp", 88);
        Settle(planets, steady, at);
        var frame = new SkyDraw(Matrix.CreateLookAt(Vector3.Zero, new(at.X, at.Y, at.Z), Vector3.UnitZ), _projection, steady, null);
        void Frame() { planets.Want(PlanetWorld.Haven); planets.Seconds += 0.02; planets.Draw(frame); }
        for (int i = 0; i < 40; i++) Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Frame();
        long each = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;
        Must(each == 0, $"{each} bytes allocated per frame");

        // One world at a time, and none where there is none.
        long one = planets.TextureBytes;
        // Ask the old textures themselves: these small files can be read before the call returns, and then the new ones are there already.
        var field = typeof(PlanetRenderer).GetField("_ready", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var old = ((TextureCube?[])field.GetValue(planets)!).OfType<TextureCube>().ToArray();
        planets.Want(PlanetWorld.Ember);
        Must(planets.Loaded is null && old.Length > 0 && old.All(t => t.IsDisposed), "another sector's world: the old maps are freed at once");
        Load(planets, PlanetWorld.Ember);
        Must(planets.Loaded == PlanetWorld.Ember && planets.TextureBytes > 0 && planets.TextureBytes < one, "and the new ones are there");
        planets.Want(null);
        Must(planets.TextureBytes == 0, "a sector without a planet keeps nothing");

        // Damaged packs.
        foreach (var (what, spoil) in new (string, Action<string>)[]
        {
            ("a missing file", File.Delete),
            ("a file cut short", f => { using var s = File.OpenWrite(f); s.SetLength(s.Length - 40); }),
            ("another kind of file", f => File.WriteAllText(f, "not a picture")),
            ("an empty file", f => File.WriteAllBytes(f, [])),
        })
        {
            using var spoiled = Pack("spoiled", _ => 200);
            spoil(Path.Combine(work, "spoiled/planets/haven/cloud.dds"));
            Load(spoiled, PlanetWorld.Haven);
            bool refused = spoiled.Failed(PlanetWorld.Haven) && spoiled.TextureBytes == 0;
            Load(spoiled, PlanetWorld.Ember);
            Must(refused && spoiled.Loaded == PlanetWorld.Ember, $"{what}: that world is refused, another one still loads");
        }
        Must(gl!.CleanErrors(), "no OpenGL error is left");
        Console.WriteLine(_bad == 0 ? "SK3B_GL_PASS" : "SK3B_GL_FAIL");
        return _bad == 0 ? 0 : 1;
    }

    /// <summary>Back from what is shown to light, for grey ground (the inverse of Shown in Planet.fx): the green channel after the inverse
    /// colour matrices.</summary>
    private static float Light(Vector4 shown)
    {
        static double[] Times(double[][] m, double[] v) => [.. m.Select(r => r[0] * v[0] + r[1] * v[1] + r[2] * v[2])];
        static double[][] Inverse(double[][] m)
        {
            double a = m[0][0], b = m[0][1], c = m[0][2], d = m[1][0], e = m[1][1], f = m[1][2], g = m[2][0], h = m[2][1], i = m[2][2];
            double n = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
            return [[(e * i - f * h) / n, (c * h - b * i) / n, (b * f - c * e) / n], [(f * g - d * i) / n, (a * i - c * g) / n, (c * d - a * f) / n], [(d * h - e * g) / n, (b * g - a * h) / n, (a * e - b * d) / n]];
        }
        double[] v = [Math.Pow(shown.X, 2.2), Math.Pow(shown.Y, 2.2), Math.Pow(shown.Z, 2.2)];
        v = Times(Inverse([[1.6396, -0.5071, -0.1367], [-0.1759, 1.2124, -0.0396], [-0.1523, -0.2556, 1.4035]]), v);
        v = [.. v.Select(x => { double k = Math.Pow(Math.Max(x, 0) / 1.0947, 1 / 3.43785); return Math.Pow(0.16955 * k / (1 - k), 1 / 0.8117); })];
        return (float)Times(Inverse([[0.6042, 0.2940, 0.0942], [0.1094, 0.7606, 0.1222], [0.0882, 0.1799, 0.7302]]), v)[1];
    }
}
