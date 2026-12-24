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
    public static byte[] Cube(int dxgi, Func<int, (byte A, byte B)> face) => Picture(dxgi, face, cube: true);

    /// <summary>SK3D — or one flat picture of one value.</summary>
    public static byte[] Picture(int dxgi, Func<int, (byte A, byte B)> face, bool cube)
    {
        using var file = new MemoryStream();
        var w = new BinaryWriter(file);
        int levels = int.Log2(Size) + 1;
        w.Write(0x20534444);
        foreach (int v in new[] { 124, 0xA1007, Size, Size, 0, 0, levels }) w.Write(v);
        for (int i = 0; i < 11; i++) w.Write(0);
        foreach (int v in new[] { 32, 4, 0x30315844, 0, 0, 0, 0, 0, 0x401008, 0xFE00, 0, 0, 0, dxgi, 3, cube ? 4 : 0, 1, 0 }) w.Write(v);
        Span<byte> block = stackalloc byte[16];
        for (int f = 0; f < (cube ? 6 : 1); f++)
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
                if (dxgi == 56) for (int i = side * side; i > 0; i--) w.Write((ushort)(a * 257));
                else for (int i = Math.Max(1, side / 4) * Math.Max(1, side / 4); i > 0; i--) w.Write(block[..(dxgi == 80 ? 8 : 16)]);
        }
        return file.ToArray();
    }

    /// <summary>Colour per face from <paramref name="colour"/>, level ground, no clouds, no glow.</summary>
    /// <param name="ring">SK3D — how much Shatter's ring covers.</param>
    public static string Write(string root, Func<int, byte> colour, byte ring = 255)
    {
        foreach (var world in Enum.GetValues<PlanetWorld>())
        {
            string folder = Path.Combine(root, "planets", PlanetNumbers.Of(world).Folder);
            Directory.CreateDirectory(folder);
            void Save(string name, int dxgi, Func<int, (byte, byte)> face) => File.WriteAllBytes(Path.Combine(folder, name + ".dds"), Cube(dxgi, face));
            Save("color", 99, f => (colour(f), 0));
            Save("height", world == PlanetWorld.Shatter ? 56 : 80, _ => (128, 0));
            if (world is PlanetWorld.Rust or PlanetWorld.Shatter) Save("rough", 80, _ => (255, 0));
            if (world == PlanetWorld.Shatter)
            {
                File.WriteAllBytes(Path.Combine(folder, "ring.dds"), Picture(83, _ => (ring, 255), cube: false));
                continue;
            }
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

    internal static void Load(PlanetRenderer planets, PlanetWorld world)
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
        // One effect per file, as the client's cache has it.
        var effects = new Dictionary<string, Effect>();
        Effect Shader(string path) => effects.TryGetValue(path, out var known) ? known : effects[path] = new Effect(GraphicsDevice, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, path)));
        _target = new(GraphicsDevice, Size, Size, false, SurfaceFormat.Vector4, DepthFormat.Depth24);
        var gl = HdCompressedUpload.TryCreate();
        Must(gl is { Bptc: true }, "the card can read the pack");
        if (_bad > 0) return 1;
        PlanetRenderer Pack(string name, Func<int, byte> colour, byte ring) => new(GraphicsDevice, Shader, gl!, PlainPack.Write(Path.Combine(work, name), colour, ring)) { Turned = 0, Dim = 1f };
        var home = shipped.First(s => s.Cluster.PlanetRadius > 0).Cluster;
        (SectorLook Look, Vec Forward) Pose(string picture, float phase, byte radius = 125, float elevation = 0)
        {
            var (cluster, forward) = PlanetProof.Posed(home, picture, phase, radius, elevation);
            return (SectorLook.From(cluster), forward);
        }
        void Settle(PlanetRenderer p, SectorLook look, Vec forward) { Load(p, look.Planet!.Value.World); do { Draw(p, look, forward); Thread.Sleep(20); } while (p.Loaded is not null && !p.Settled); Draw(p, look, forward); }

        // sRGB: the light from half-bright ground is half that from white ground, once the light of the air is taken off.
        var (day, ahead) = Pose("nebplnt45bmp", 0);
        var light = new float[3];
        byte[] greys = [0, 188, 255];
        for (int i = 0; i < 3; i++)
        {
            using var plain = Pack("grey" + i, _ => greys[i], 0);
            Settle(plain, day, ahead);
            Read();
            light[i] = Light(At(Size / 2, Size / 2));
        }
        float half = (light[1] - light[0]) / (light[2] - light[0]);
        Must(half is > 0.46f and < 0.54f, $"colour is read as sRGB: ground stored as 188 gives {half:0.00} of the light of 255 (0.50 if decoded, 0.74 if not)");

        // Cube edges: between a white and a black face the card must blend over a texel, which is several pixels wide here.
        using (var faces = Pack("faces", f => f is 4 or 5 ? (byte)255 : (byte)0, 0))
        {
            var (large, toward) = Pose("nebplnt45bmp", 0, 255);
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

        // Without its ring, which is brighter on one side for reasons of its own (Shatter below).
        using var planets = Pack("white", _ => 200, 0);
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
        foreach (string picture in new[] { "nebplnt45bmp", "nebplnt33bmp", "nebplnt09bmp", "nebplnt36bmp", "nebplnt55bmp" })
        {
            var (night, to) = Pose(picture, 180);
            Settle(planets, night, to);
            Draw(planets, night, to, 1.2f, behind: 8f); Read();
            Must(At(Size / 2, Size / 2).X < 0.05f && Math.Abs(At(2, 2).X - 8f) < 0.01f, $"{night.Planet!.Value.World}: a sun of 8 behind the night side shows as {At(Size / 2, Size / 2).X:0.000}, beside it as {At(2, 2).X:0.0}");
        }

        Shatter(work, Pack, Pose, Settle);

        // Drawing allocates nothing. The first frames build shaders and states.
        foreach (string picture in new[] { "nebplnt36bmp", "nebplnt55bmp", "nebplnt09bmp" })
        {
            var (steady, at) = Pose(picture, 88);
            Settle(planets, steady, at);
            var world = steady.Planet!.Value.World;
            GraphicsDevice.SetRenderTarget(_target);
            var frame = new SkyDraw(Matrix.CreateLookAt(Vector3.Zero, new(at.X, at.Y, at.Z), Vector3.UnitZ), _projection, steady, null);
            void Frame() { planets.Want(world, PlanetWorld.Haven); planets.Seconds += 0.02; planets.Draw(frame); }
            for (int i = 0; i < 40; i++) Frame();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) Frame();
            long each = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;
            GraphicsDevice.SetRenderTarget(null);
            Must(each == 0, $"{world}: {each} bytes allocated per frame");
        }

        // One world at a time, and none where there is none.
        long one = planets.TextureBytes;
        // Ask the old textures themselves: these small files can be read before the call returns, and then the new ones are there already.
        var field = typeof(PlanetRenderer).GetField("_ready", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var old = ((Texture?[])field.GetValue(planets)!).OfType<Texture>().ToArray();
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
            using var spoiled = Pack("spoiled", _ => 200, 0);
            spoil(Path.Combine(work, "spoiled/planets/haven/cloud.dds"));
            Load(spoiled, PlanetWorld.Haven);
            bool refused = spoiled.Failed(PlanetWorld.Haven) && spoiled.TextureBytes == 0;
            Load(spoiled, PlanetWorld.Ember);
            Must(refused && spoiled.Loaded == PlanetWorld.Ember, $"{what}: that world is refused, another one still loads");
        }
        // SK3D: a pack of SK3B, and one whose new worlds are damaged, show the world that was there before.
        foreach (var (what, spoil) in new (string, Action<string>)[]
        {
            ("a pack with three worlds", f => { Directory.Delete(Path.Combine(f, "rust"), true); Directory.Delete(Path.Combine(f, "shatter"), true); }),
            ("a cube map where the ring belongs, a short map of Rust", f =>
            {
                File.Copy(Path.Combine(f, "haven/cloud.dds"), Path.Combine(f, "shatter/ring.dds"), true);
                using var s = File.OpenWrite(Path.Combine(f, "rust/rough.dds")); s.SetLength(s.Length - 8);
            }),
        })
        {
            using var earlier = Pack("old", _ => 200, 0);
            spoil(Path.Combine(work, "old/planets"));
            foreach (string picture in new[] { "nebplnt36bmp", "nebplnt55bmp" })
            {
                var (look, to) = Pose(picture, 20);
                var planet = look.Planet!.Value;
                var limit = System.Diagnostics.Stopwatch.StartNew();
                while (!earlier.Settled && limit.Elapsed.TotalSeconds < 20) { earlier.Want(planet.World, planet.Older); Draw(earlier, look, to); Thread.Sleep(5); }
                Draw(earlier, look, to);   // the last picture of the loop can still be fading in
                Read();
                Must(earlier.Loaded == planet.Older && planet.Older <= PlanetWorld.Haven && !earlier.Failed(planet) && At(Size / 2, Size / 2).W > 0.9f, $"{what}: {planet.World}'s sector shows {earlier.Loaded}");
                earlier.Want(null);
            }
        }
        Must(gl!.CleanErrors(), "no OpenGL error is left");
        Console.WriteLine(_bad == 0 ? "SK3B_GL_PASS" : "SK3B_GL_FAIL");
        return _bad == 0 ? 0 : 1;
    }

    /// <summary>SK3D — the shadows of Shatter and its ring on each other, against plain geometry worked out here, and what stays of its depth.</summary>
    private void Shatter(string work, Func<string, Func<int, byte>, byte, PlanetRenderer> pack, Func<string, float, byte, float, (SectorLook, Vec)> pose, Action<PlanetRenderer, SectorLook, Vec> settle)
    {
        const float height = 1.35f, ground = 1f + 0.06f * 128 / 255f;
        foreach (var (phase, up) in new[] { (30f, -60f), (100f, -35f), (40f, 10f) })
        {
            var (look, to) = pose("nebplnt55bmp", phase, 125, up);
            var planet = look.Planet!.Value;
            Vector4[] Shot(byte ring)
            {
                using var planets = pack("ring" + ring, _ => 200, ring);
                settle(planets, look, to);
                Draw(planets, look, to, height);
                return (Vector4[])Read().Clone();
            }
            Vector4[] with = Shot(255), without = Shot(0);
            var n = PlanetNumbers.Of(PlanetWorld.Shatter);
            var (x, y, z) = PlanetRenderer.Axes(planet.Direction, n.Latitude, n.Facing, n.Roll);
            Vec Local(Vec v) => new(Vec.Dot(v, x), Vec.Dot(v, y), Vec.Dot(v, z));
            Vec eye = Local(-planet.Direction) * (ShatterRing.Ground / MathF.Sin(planet.HalfAngle)), sun = Local(look.SunDirection);
            Vec right = Vec.Normalize(Vec.Cross(to, Vec.UnitZ)), top = Vec.Cross(right, to);
            float half = MathF.Tan(height / 2);
            int litRing = 0, darkRing = 0, shaded = 0, plain = 0, wrong = 0;
            for (int i = 0; i < with.Length; i++)
            {
                Vec d = Vec.Normalize(Local(to + right * ((i % Size + 0.5f) / Size * 2 - 1) * half + top * (1 - (i / Size + 0.5f) / Size * 2) * half));
                float b = Vec.Dot(eye, d), q = b * b - eye.LengthSquared() + ground * ground, t = -eye.Y / d.Y;
                Vec onRing = eye + d * t;
                float across = onRing.Length();
                bool ringThere = t > 0 && across > ShatterRing.Inner + 0.03f && across < ShatterRing.Outer - 0.03f, nearRing = t > 0 && across > ShatterRing.Inner - 0.03f && across < ShatterRing.Outer + 0.03f;
                if (q < 0)
                {
                    if (!ringThere || b * b - eye.LengthSquared() + 1.07f * 1.07f > 0) continue;
                    // Is the planet between this rock and the sun?
                    float m = Vec.Dot(onRing, sun), beside = MathF.Sqrt(Math.Max(onRing.LengthSquared() - m * m, 0));
                    if (Math.Abs(beside - 1.03f) < 0.03f && m < 0) continue;
                    bool dark = m < 0 && beside < 1.03f;
                    if (dark) darkRing++; else litRing++;
                    if (with[i].Y > 0.05f == dark) wrong++;
                    continue;
                }
                Vec p = eye + d * (-b - MathF.Sqrt(q));
                if (nearRing && t < -b - MathF.Sqrt(q) || Vec.Dot(Vec.Normalize(p), sun) < 0.15f || q < 0.05f) continue;
                float s = -p.Y / sun.Y, far = (p + sun * s).Length();
                if (s > 0 && (Math.Abs(far - ShatterRing.Inner) < 0.05f || Math.Abs(far - ShatterRing.Outer) < 0.05f)) continue;
                bool inShadow = s > 0 && far > ShatterRing.Inner && far < ShatterRing.Outer;
                if (inShadow) shaded++; else plain++;
                if (with[i].Y < without[i].Y * 0.8f != inShadow) wrong++;
            }
            int all = litRing + darkRing + shaded + plain;
            Must(all > 600 && wrong <= all / 200, $"Shatter, sun at {phase:0} degrees: ring {litRing} lit and {darkRing} in the planet's shadow, ground {plain} plain and {shaded} in the ring's shadow, {wrong} pixels not as the sun has it");
            _shaded += shaded; _dark += darkRing;
        }
        Must(_shaded > 100 && _dark > 100, $"together {_shaded} pixels in the ring's shadow and {_dark} in the planet's");

        // The globe uses the depth of the picture and has to leave it empty: anything drawn later at any distance must show.
        using var white = pack("depth", _ => 0, 255);
        var (view, ahead) = pose("nebplnt55bmp", 88, 125, 0);
        settle(white, view, ahead);
        using var batch = new SpriteBatch(GraphicsDevice);
        using var dot = new Texture2D(GraphicsDevice, 1, 1);
        dot.SetData([Color.White]);
        GraphicsDevice.SetRenderTarget(_target);
        GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
        white.Draw(new SkyDraw(Matrix.CreateLookAt(Vector3.Zero, new(ahead.X, ahead.Y, ahead.Z), Vector3.UnitZ), _projection, view, null));
        batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, null, DepthStencilState.Default, RasterizerState.CullNone);
        batch.Draw(dot, new Rectangle(0, 0, Size, Size), null, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0.99999f);
        batch.End();
        GraphicsDevice.SetRenderTarget(null);
        Must(Read().All(p => p.X > 0.99f), "Shatter hides nothing that is drawn after it");
    }
    private int _shaded, _dark;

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
