using System.Globalization;
using System.Reflection;
using System.Text;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

// NG2C — the real ShieldFlareRenderer on a real GL device, without a server or a scene.
//   pixels  asserts the native drawing rules (run by NG2CFlareDepthTests)
//   survey  measures how much of each flare the hull it belongs to leaves visible, for every hull
sealed class FlarePixels : Game
{
    private readonly string _mode, _output;
    private readonly DirectoryAssetSource _art = new(ExternalPaths.Require(ExternalResourceKind.Artwork));
    private ShieldFlareRenderer _flares = null!;
    private NativeEffectTextures _textures = null!;
    private bool _ok = true;
    public bool Passed { get; private set; }

    public FlarePixels(string mode, string output)
    {
        (_mode, _output) = (mode, output);
        _ = new GraphicsDeviceManager(this) { GraphicsProfile = GraphicsProfile.HiDef };
    }

    protected override void Initialize()
    {
        base.Initialize();
        _textures = NativeEffectTextures.Load(GraphicsDevice, _art);
        _flares = new ShieldFlareRenderer(GraphicsDevice, _textures, _art);
        if (_mode == "pixels") Pixels(); else Survey();
        Passed = _ok;
        Console.WriteLine($"NG2C_{_mode.ToUpperInvariant()}_{(_ok ? "PASS" : "FAIL")}");
        _flares.Dispose(); _textures.Dispose();
        Exit();
    }

    private void Check(string rule, bool ok, string measured)
    {
        _ok &= ok;
        Console.WriteLine($"NG2C {(ok ? "ok  " : "FAIL")} {rule}: {measured}");
    }

    private static Vector3 X(SimVec v) => new(v.X, v.Y, v.Z);
    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>A flare on a ship at the world origin, just born, hit from <paramref name="from"/>.</summary>
    private static ShieldFlareView Flare(Vector3 from, SimVec ellipse, float radius, float remaining = 1f) =>
        new(SimVec.Zero, S(from), remaining, new Orientation(), S(from * radius), ellipse, radius, radius);

    // ── pixels ───────────────────────────────────────────────────────────

    private const int Size = 256;
    private const byte Light = 100;      // two layers (200) still fit in a byte

    private void Pixels()
    {
        var gd = GraphicsDevice;
        using var target = new RenderTarget2D(gd, Size, Size, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
        using var plain = new Texture2D(gd, 1, 1);
        plain.SetData([new Color(Light, Light, Light)]);
        // An even texture, so that a pixel's brightness counts the layers drawn over it.
        ((Dictionary<string, Texture2D[]?>)typeof(NativeEffectTextures).GetField("_films", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(_textures)!)[NativeEffectTextures.ShieldFlareStem] = [plain];
        using var noCap = new ShieldFlareRenderer(gd, _textures, new WithoutCap(_art));
        using var solid = new BasicEffect(gd) { VertexColorEnabled = true };

        var eye = new Vector3(0f, 0f, 40f);
        var view = Matrix.CreateLookAt(Vector3.Zero, -eye, Vector3.Up);
        var proj = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50f), 1f, 1f, 1000f);
        var sphere = new SimVec(10f, 10f, 10f);
        var toCamera = new[] { Flare(Vector3.UnitZ, sphere, 10f) };        // its middle is 30 from the camera

        void Wall(float worldZ, Color colour)
        {
            const float half = 200f;
            float z = worldZ - eye.Z;
            VertexPositionColor V(float x, float y) => new(new Vector3(x, y, z), colour);
            VertexPositionColor[] quad = [V(-half, half), V(half, half), V(half, -half), V(-half, half), V(half, -half), V(-half, -half)];
            solid.View = view; solid.Projection = proj;
            gd.BlendState = BlendState.Opaque; gd.DepthStencilState = DepthStencilState.Default; gd.RasterizerState = RasterizerState.CullNone;
            solid.CurrentTechnique.Passes[0].Apply();
            gd.DrawUserPrimitives(PrimitiveType.TriangleList, quad, 0, 2);
        }
        Color[] Shot(Action draw)
        {
            gd.SetRenderTarget(target);
            gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Black, 1f, 0);
            draw();
            gd.SetRenderTarget(null);
            var pixels = new Color[Size * Size]; target.GetData(pixels);
            return pixels;
        }
        static int Lit(Color[] p) => p.Count(c => c.R > 0);

        foreach (var (name, renderer) in new[] { ("cap", _flares), ("flat fallback", noCap) })
        {
            void Draw() => renderer.Draw(toCamera, eye, view, proj);
            var open = Shot(Draw);
            int lit = Lit(open);
            Check($"{name}: visible in the open", lit > 500, $"{lit} pixels");
            // Depth test: a black wall 20 units nearer than the ship hides the flare; one behind it does not.
            int behind = Lit(Shot(() => { Wall(20f, Color.Black); Draw(); }));
            Check($"{name}: nothing behind an opaque surface", behind == 0, $"{behind} pixels");
            int before = Lit(Shot(() => { Wall(-20f, Color.Black); Draw(); }));
            Check($"{name}: all of it in front of one", before == lit, $"{before} of {lit} pixels");
            // No depth write: a wall drawn afterwards, further away, must cover the flare everywhere.
            var covered = Shot(() => { Draw(); Wall(-20f, Color.Blue); });
            int holes = covered.Count(c => c != Color.Blue);
            Check($"{name}: depth is not written", holes == 0, $"{holes} pixels kept the flare's depth");
            Check($"{name}: one layer adds the texture once", open.Max(c => c.R) == Light, $"brightest pixel {open.Max(c => c.R)}, texture {Light}");

            // P568 / P339 B2: the caller's own state objects come back.
            using var blend = new BlendState { ColorSourceBlend = Blend.One, AlphaSourceBlend = Blend.One, ColorDestinationBlend = Blend.Zero, AlphaDestinationBlend = Blend.Zero };
            using var depth = new DepthStencilState { DepthBufferFunction = CompareFunction.Less };
            using var raster = new RasterizerState { CullMode = CullMode.CullClockwiseFace };
            gd.BlendState = blend; gd.DepthStencilState = depth; gd.RasterizerState = raster; gd.SamplerStates[0] = SamplerState.PointWrap;
            Draw();
            bool restored = ReferenceEquals(gd.BlendState, blend) && ReferenceEquals(gd.DepthStencilState, depth)
                && ReferenceEquals(gd.RasterizerState, raster) && ReferenceEquals(gd.SamplerStates[0], SamplerState.PointWrap);
            Check($"{name}: device state is restored", restored, restored ? "same objects" : "changed");
            gd.BlendState = BlendState.Opaque; gd.DepthStencilState = DepthStencilState.Default;
            gd.RasterizerState = RasterizerState.CullCounterClockwise; gd.SamplerStates[0] = SamplerState.LinearClamp;
        }

        // From inside the shell and from behind it the camera sees the other side of each triangle: still one layer.
        foreach (var (name, from) in new[] { ("from behind", -Vector3.UnitZ), ("from the side", Vector3.UnitX) })
        {
            var shot = Shot(() => _flares.Draw([Flare(from, sphere, 10f)], eye, view, proj));
            int once = shot.Count(c => c.R == Light), twice = shot.Count(c => c.R == 2 * Light), other = Lit(shot) - once - twice;
            // Side on, a sight line can cross two different parts of the dome; native adds both.
            Check($"cap {name}: each side drawn once", once > 100 && other == 0 && (name == "from the side" || twice == 0),
                $"{once} pixels with one layer, {twice} with two, {other} other");
        }
    }

    /// <summary>The artwork without the cap, so that the renderer uses its flat fallback.</summary>
    private sealed class WithoutCap(IAssetSource art) : IAssetSource
    {
        public bool Exists(string path) => !path.StartsWith("lens30", StringComparison.OrdinalIgnoreCase) && art.Exists(path);
        public Stream OpenRead(string path) => art.OpenRead(path);
        public IEnumerable<string> Enumerate(string directory) => art.Enumerate(directory);
    }

    // ── survey ───────────────────────────────────────────────────────────

    private static readonly (string Name, Vector3 Dir)[] Sides =
        [("left", -Vector3.UnitX), ("right", Vector3.UnitX), ("top", Vector3.UnitY), ("bottom", -Vector3.UnitY), ("front", -Vector3.UnitZ), ("back", Vector3.UnitZ)];

    private void Survey()
    {
        var gd = GraphicsDevice;
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), "PCore001.igc")));
        using var ships = new NativeShipRenderer(gd, _art);
        using var target = new RenderTarget2D(gd, Size, Size, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
        using var large = new RenderTarget2D(gd, 1280, 800, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);

        // Light the flare adds with the hull's depth in the buffer (or an empty one). The hull's colour is
        // wiped first, so that a bright hull cannot clip the sum.
        Color[] Shot(RenderTarget2D rt, DataHullTypeIGC hull, NativeShipRenderer.NativeShipGeometry? mesh, Vector3 from, Vector3 cameraDir, float distance)
        {
            float radius = 0.5f * hull.Length;
            var eye = cameraDir * distance;
            var up = MathF.Abs(cameraDir.Y) > .9f ? Vector3.UnitZ : Vector3.Up;
            var view = Matrix.CreateLookAt(Vector3.Zero, -eye, up);
            var proj = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50f), (float)rt.Width / rt.Height, .05f * radius, 20f * radius);
            var ext = ships.ShieldEllipse(hull.ModelName.Trim())!.Value;
            var (ellipse, meshRadius) = ShieldFlareCapMath.WorldShape(S(ext), ships.MeshRadius(hull.ModelName.Trim()), radius);
            gd.SetRenderTarget(rt);
            gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.Black, 1f, 0);
            if (mesh is not null)
            {
                ships.Draw(mesh, null, PoseConverter.ToXnaWorldRelative(Vector3.Zero, new Orientation(), eye), view, proj, 1f,
                    NativeShipResolver.NativeScaleForLength(hull.Length, mesh.MeshRadius), null, hdOverride: false);
                gd.Clear(ClearOptions.Target, Color.Black, 1f, 0);
            }
            _flares.Draw([Flare(from, ellipse, meshRadius, .9f)], eye, view, proj);
            gd.SetRenderTarget(null);
            var pixels = new Color[rt.Width * rt.Height]; rt.GetData(pixels);
            return pixels;
        }
        static double Sum(Color[] p) { long s = 0; foreach (var c in p) s += c.R + c.G + c.B; return s / 3d; }
        static int Peak(Color[] p) => p.Max(c => (c.R + c.G + c.B) / 3);

        // The two hulls of the captures, with their camera (Proof.Aim) and window size.
        var capture = Vector3.Normalize(new Vector3(.35f, .3f, 1f));
        var csv = new StringBuilder("hull,hit,camera,flare_peak,flare_mean,flare_light,open_light,visible,box_offset\n");
        foreach (var hull in core.HullTypes.Values.Where(h => h.Name.Trim() is "Adv Fighter" or "Destroyer").OrderBy(h => h.HullId).DistinctBy(h => h.ModelName.Trim().ToLowerInvariant()))
        {
            string name = $"{hull.Name.Trim()} ({hull.ModelName.Trim()})";
            var mesh = ships.MeshFor(hull.ModelName.Trim())!;
            foreach (var (side, dir) in new[] { ("left", -Vector3.UnitX), ("right", Vector3.UnitX), ("near", capture), ("far", -capture) })
            {
                var open = Shot(large, hull, null, dir, capture, 1.6f * hull.Length);
                var real = Shot(large, hull, mesh, dir, capture, 1.6f * hull.Length);
                int area = open.Count(c => c.R + c.G + c.B > 0);      // the whole flare, hidden or not
                csv.AppendLine(CultureInfo.InvariantCulture, $"{name},{side},capture,{Peak(real)},{Sum(real) / area:F1},{Sum(real):F0},{Sum(open):F0},{Sum(real) / Sum(open):F3},");
            }
        }
        Console.WriteLine(csv);

        // Every hull, each side hit, seen straight on and from 45 degrees.
        var models = core.HullTypes.Values.Where(h => h.Length > 0f && ships.MeshFor(h.ModelName.Trim()) is not null)
            .GroupBy(h => h.ModelName.Trim().ToLowerInvariant()).Select(g => g.OrderBy(h => h.HullId).First()).ToArray();
        var rows = new List<(string Hull, string Side, string Camera, double Visible, double Offset)>();
        foreach (var hull in models)
        {
            var (centre, half) = Box(MdlFile.Parse(Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), hull.ModelName.Trim() + ".mdl")).Meshes);
            foreach (var (side, dir) in Sides)
            {
                // How far the model's box reaches past the ellipsoid on this side, in half-extents: the ellipsoid
                // sits on the ship's origin, the box may not. The renderer turns the model half round (NoseFlip).
                double offset = Vector3.Dot(new Vector3(-centre.X, centre.Y, -centre.Z), dir) / Vector3.Dot(half, new Vector3(MathF.Abs(dir.X), MathF.Abs(dir.Y), MathF.Abs(dir.Z)));
                foreach (var (camera, cameraDir) in new[] { ("straight", dir), ("oblique", Vector3.Normalize(dir + new Vector3(dir.Y, dir.Z, dir.X))) })
                {
                    double open = Sum(Shot(target, hull, null, dir, cameraDir, 1.3f * hull.Length));
                    double visible = open > 0 ? Sum(Shot(target, hull, ships.MeshFor(hull.ModelName.Trim()), dir, cameraDir, 1.3f * hull.Length)) / open : double.NaN;
                    rows.Add(($"{hull.Name.Trim()} ({hull.ModelName.Trim()})", side, camera, visible, offset));
                    csv.AppendLine(CultureInfo.InvariantCulture, $"\"{rows[^1].Hull}\",{side},{camera},,,,{open:F0},{visible:F3},{offset:F3}");
                }
            }
        }
        File.WriteAllText(Path.Combine(_output, "survey.csv"), csv.ToString());
        Console.WriteLine($"{models.Length} models, {rows.Count} flares, {rows.Count(r => double.IsNaN(r.Visible))} without light");
        foreach (var group in rows.Where(r => !double.IsNaN(r.Visible)).GroupBy(r => (r.Side, r.Camera)))
        {
            var sorted = group.Select(r => r.Visible).Order().ToArray();
            Console.WriteLine(FormattableString.Invariant($"{group.Key.Side,-7}{group.Key.Camera,-9} median {sorted[sorted.Length / 2]:P0}  lowest {sorted[0]:P0}  under half {sorted.Count(v => v < .5)}/{sorted.Length}"));
        }
        var straight = rows.Where(r => r.Camera == "straight" && !double.IsNaN(r.Visible)).ToArray();
        foreach (var (label, set) in new[] { ("mostly hidden (under half)", straight.Where(r => r.Visible < .5).ToArray()), ("the rest", straight.Where(r => r.Visible >= .5).ToArray()) })
            if (set.Length > 0)
                Console.WriteLine(FormattableString.Invariant($"{label}: {set.Length} hits on {set.Select(r => r.Hull).Distinct().Count()} models; model reaches past the ellipsoid by a median {set.Select(r => r.Offset).Order().ElementAt(set.Length / 2):P0} of its half-size"));
        foreach (var group in straight.Where(r => r.Visible < .5).GroupBy(r => r.Hull).OrderBy(g => g.Key))
            Console.WriteLine($"mostly hidden: {group.Key}: " + string.Join(", ", group.Select(r => FormattableString.Invariant($"{r.Side} {r.Visible:P0} (offset {r.Offset:P0})"))));
    }

    private static (Vector3 Centre, Vector3 Half) Box(IReadOnlyList<MdlMesh> meshes)
    {
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var m in meshes)
            for (int v = 0; v < m.VertexCount; v++)
            {
                var p = new Vector3(m.Positions[3 * v], m.Positions[3 * v + 1], m.Positions[3 * v + 2]);
                (min, max) = (Vector3.Min(min, p), Vector3.Max(max, p));
            }
        return ((min + max) / 2f, (max - min) / 2f);
    }
}
