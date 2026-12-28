using System.Globalization;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// AL1 — every look drawn by the real WarpRenderer into a 512x512 picture: colours, size, entrance, bomb star, distance, memory.
// Prints one line per measurement and AL1_CHECK_PASS at the end, or throws. Without artwork the colours are not compared.
sealed class Check : Game
{
    private const int Side = 512;
    private const float Radius = 100f, Rim = Radius * WarpRenderer.VisualScaleMultiplier;
    private static readonly AlephLook[] New = [AlephLook.Well, AlephLook.Spiral, AlephLook.Bent];
    private readonly Dictionary<short, WarpBombVisual.Countdown> _bombs = [];
    private readonly VisualOptions _visuals = new();
    private RenderTarget2D _target = null!;
    private WarpRenderer _warp = null!;
    private bool _done;

    private Check() => _ = new GraphicsDeviceManager(this) { GraphicsProfile = GraphicsProfile.HiDef, PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64 };

    public static int RunAll()
    {
        using var game = new Check();
        game.Run();
        return game._done ? 0 : 1;
    }

    protected override void Draw(GameTime gameTime)
    {
        if (_done) return;
        string? art = ExternalPaths.IsAvailable(ExternalResourceKind.Artwork) ? ExternalPaths.Resolve(ExternalResourceKind.Artwork) : null;
        var assets = new DirectoryAssetSource(art ?? AppContext.BaseDirectory);
        _target = new RenderTarget2D(GraphicsDevice, Side, Side, false, SurfaceFormat.Color, DepthFormat.Depth24);
        _warp = new WarpRenderer(GraphicsDevice, assets) { Visuals = _visuals, BombCountdowns = _bombs, LookShader = () => new Effect(GraphicsDevice,
            File.ReadAllBytes("src/Allegiance.ClientCore.MonoGame/" + AlephLookRenderer.ShaderPath)) };
        foreach (bool simple in new[] { false, true })
        {
            _warp.SimpleLooks = simple;
            foreach (var look in New)
            {
                string name = (simple ? "simple " : "") + look;
                _visuals.SetChoice(VisualFlags.AlephLookKey, (int)look);
                Size(name, simple);
                Far(look, name);
                Bomb(name);
                if (art is not null) Colours(look, name);
                if (art is not null && look == AlephLook.Well) Bright(look, name);
                Expect(_warp.LookWasSimple == simple, name + " used the wrong form");
                Memory(name);
            }
        }
        _done = true;
        Console.WriteLine("AL1_CHECK_PASS");
        Exit();
    }

    private static void Expect(bool ok, string what) { if (!ok) throw new InvalidOperationException("AL1: " + what); }
    private static void Say(FormattableString line) => Console.WriteLine("[al1] " + line.ToString(CultureInfo.InvariantCulture));

    /// <summary>One aleph seen from an angle to its front, from a distance in units. The look has 30 degrees to each side.</summary>
    private void One(float angle, float distance, string texture = "aleph", bool read = true, double seconds = 40, double step = 0, Matrix? lens = null)
    {
        var out_ = new Vector3(MathF.Sin(angle), 0.05f, -MathF.Cos(angle));   // +z is backward, so the front is seen from -z
        var eye = Vector3.Normalize(out_) * distance;
        var view = Matrix.CreateLookAt(Vector3.Zero, -eye, Vector3.Up);
        var projection = lens ?? Matrix.CreatePerspectiveFieldOfView(MathHelper.Pi / 3f, 1f, 1f, 50000f);
        GraphicsDevice.SetRenderTarget(_target);
        GraphicsDevice.Clear(Color.Black);
        _warp.LookSeconds = seconds;
        _warp.Draw(Matrix.CreateScale(Rim) * Matrix.CreateTranslation(-eye), view, projection, step, Rim, texture, 1);
        GraphicsDevice.SetRenderTarget(null);
        if (read) _target.GetData(_pixels);
    }
    private readonly Color[] _pixels = new Color[Side * Side];

    private static float Pixels(float distance) => Rim / distance * (Side / 2f) / MathF.Tan(MathHelper.Pi / 6f);

    /// <summary>The radius in rims that holds this share of the light, and the light in all.</summary>
    private (float Radius, double Light) Reach(float share, float distance)
    {
        var rings = new double[Side];
        double all = 0;
        for (int i = 0; i < _pixels.Length; i++)
        {
            float dx = i % Side + 0.5f - Side / 2f, dy = i / Side + 0.5f - Side / 2f;
            double light = (_pixels[i].R + _pixels[i].G + _pixels[i].B) / 3.0;
            rings[(int)MathF.Sqrt(dx * dx + dy * dy)] += light; all += light;
        }
        double sum = 0;
        int at = 0;
        while (at < Side - 1 && (sum += rings[at]) < all * share) at++;
        return ((at + 1) / Pixels(distance), all / (Pixels(distance) * Pixels(distance)));
    }

    /// <summary>The entrance has 0.4 of the rim. The look must be wider than it and end inside the rim; from the side it must
    /// have a height and a depth, so neither a line nor two halves.</summary>
    private void Size(string name, bool simple)
    {
        One(0.05f, 700); var front = Reach(0.95f, 700);
        One(MathHelper.PiOver2, 700); var side = Reach(0.95f, 700);
        int left = Side, right = 0, top = Side, bottom = 0;
        for (int i = 0; i < _pixels.Length; i++)
        {
            if (Math.Max(_pixels[i].R, Math.Max(_pixels[i].G, _pixels[i].B)) < 28) continue;
            left = Math.Min(left, i % Side); right = Math.Max(right, i % Side); top = Math.Min(top, i / Side); bottom = Math.Max(bottom, i / Side);
        }
        float unit = Pixels(700), wide = (right - left) / unit, high = (bottom - top) / unit;
        Say($"size {name}: front95={front.Radius:0.00} side95={side.Radius:0.00} side box={wide:0.00}x{high:0.00} light={front.Light:0.0}/{side.Light:0.0}");
        Expect(front.Radius is > AlephLookShape.Entrance and < 0.95f, name + " suggests another size");
        Expect(high > 0.8f && high < 2f && wide > (simple ? 0.2f : 0.35f), name + " collapses from the side");
    }

    private void Far(AlephLook look, string name)
    {
        One(0.05f, 700); double near = Reach(0.95f, 700).Light;
        One(0.05f, 9000); double far = Reach(0.95f, 9000).Light;
        Say($"far {name}: light {near:0.0} -> {far:0.0} at {Pixels(9000):0} px");
        Expect(far < 16, name + " shines too far");
    }

    private void Bomb(string name)
    {
        double last = -1;
        foreach (float share in new[] { 0f, 0.41f, 0.65f, 0.88f, 1f })
        {
            _bombs[1] = new WarpBombVisual.Countdown(10 * (1 - share), 10, 1);
            One(0.05f, 1500);
            double light = Reach(1f, 1500).Light;
            Expect(light > last, $"{name}: the bomb star does not grow at {share}");
            last = light;
        }
        _bombs[1] = new WarpBombVisual.Countdown(-0.2, 10, 1);
        One(0.05f, 1500);
        Expect(Reach(1f, 1500).Light < last * 0.7, name + ": the star does not collapse after the blast");
        _bombs.Clear();
    }

    private void Colours(AlephLook look, string name)
    {
        foreach (string type in new[] { "aleph", "homealeph", "neutralaleph" })
        {
            float New() { One(0.05f, 700, type); double r = 0, b = 0; foreach (var c in _pixels) { r += c.R; b += c.B; } return (float)(b / Math.Max(r, 1)); }
            float drawn = New();
            _visuals.SetChoice(VisualFlags.AlephLookKey, 0); float classic = New(); _visuals.SetChoice(VisualFlags.AlephLookKey, (int)look);
            Say($"colour {name} {type}: blue/red {drawn:0.00}, classic {classic:0.00}");
            Expect(drawn > 1.25f == classic > 1.25f, $"{name} {type} lost its colour");
        }
    }

    /// <summary>AL2 — the well against classic at the size a 1080p window with the 50 degree view gives them. Classic's light
    /// swings by a factor of nine over its ten-second cycle, so its average counts.</summary>
    private void Bright(AlephLook look, string name)
    {
        var lens = Matrix.CreatePerspectiveFieldOfView(2f * MathF.Atan(MathF.Tan(MathHelper.ToRadians(25f)) * Side / 1080f), 1f, 1f, 50000f);
        double Average(int choice, float distance)
        {
            _visuals.SetChoice(VisualFlags.AlephLookKey, choice);
            _visuals.SetToggle(VisualFlags.AlephGlimpseKey, choice == 0);   // against the double horn, the size the well replaced (WL1)
            double sum = 0;
            for (int second = 0; second < 10; second++)
            {
                One(0.10f, distance, seconds: 40 + second, step: 1, lens: lens);
                foreach (var c in _pixels) sum += c.R + c.G + c.B;
            }
            return sum;
        }
        foreach (float distance in new[] { 1500f, 3000f, 5000f })
        {
            double share = Average((int)look, distance) / Average(0, distance);
            Say($"bright {name}: {share:0.00} of classic at {distance:0}");
            Expect(share is > 0.8 and < 1.4, $"{name} has {share:0.00} of classic's light at {distance:0}");
        }
        _visuals.SetChoice(VisualFlags.AlephLookKey, (int)look);
        _visuals.SetToggle(VisualFlags.AlephGlimpseKey, false);
    }

    private void Memory(string name)
    {
        for (int i = 0; i < 50; i++) One(0.3f, 700, read: false);
        long before = GC.GetAllocatedBytesForCurrentThread();
        GraphicsDevice.SetRenderTarget(_target);
        for (int i = 0; i < 100; i++) _warp.Draw(_still, _stillView, _stillProjection, 0, Rim, "aleph", 1);
        long each = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;
        GraphicsDevice.SetRenderTarget(null);
        Say($"memory {name}: {each} bytes per aleph");
        Expect(each == 0, $"{name} allocates {each} bytes per draw");
    }
    private readonly Matrix _still = Matrix.CreateScale(Rim) * Matrix.CreateTranslation(0, 0, -700), _stillView = Matrix.Identity,
        _stillProjection = Matrix.CreatePerspectiveFieldOfView(MathHelper.Pi / 3f, 1f, 1f, 50000f);
}
