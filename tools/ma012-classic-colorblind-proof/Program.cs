// MA012 — deterministic before/after proof for the Classic HUD's
// colour-blind-safe option (see the csproj comment).
//
// One fixed fixture frame (contacts with real per-side hues, a selected enemy
// target, a target pane), rendered by the REAL production renderers:
//
//   classic-off.png / classic-on.png   — HudRenderer (Classic skin),
//                                        SelectionBracket on (the player's
//                                        choice; the option only recolors),
//                                        ColorBlindSafe off / on.
//   modern-off.png  / modern-on.png    — ModernHudRenderer, off / on.
//   classic-tags-off/on.png            — the in-world ship side-tag pass
//                                        (ShipSideTagRenderer), mapped exactly
//                                        the way Game1.DrawHudShipTags maps it.
//
// No wall clock, no world tick, no random seed: the off pair is byte-identical
// between the pre-MA012 tree and this tree, and the on pair shows the safe
// palette (HudPalette) the Modern HUD has always honoured.
//
// Usage: DISPLAY=<display> dotnet ma012-classic-colorblind-proof.dll <outDir>
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

string outDir = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? ".scratch/ma012/fixture";
Directory.CreateDirectory(outDir);
using var proof = new Proof(Path.GetFullPath(outDir));
proof.Run();
return 0;

internal sealed class Proof : Game
{
    private const int W = 1280, H = 720;

    // The two native side hues the fixture uses (HudPalette.NativeSides[0..1]):
    // side 0 blue, side 1 red — the same floats the side roster resolves to.
    private static readonly HudColor Side0 = new(0f, 120f / 255f, 1f);
    private static readonly HudColor Side1 = new(1f, 0f, 0f);

    private readonly GraphicsDeviceManager _graphics;
    private readonly string _outDir;
    private SpriteBatch _batch = null!;
    private Texture2D _white = null!;
    private SpriteFont _small = null!, _big = null!;

    public Proof(string outDir)
    {
        _outDir = outDir;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = W,
            PreferredBackBufferHeight = H,
        };
        Content.RootDirectory = Path.Combine(AppContext.BaseDirectory, "Content");
        IsFixedTimeStep = false;
    }

    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);
        _white = new Texture2D(GraphicsDevice, 1, 1);
        _white.SetData(new[] { Color.White });
        _small = Content.Load<SpriteFont>("HUD");
        _big = Content.Load<SpriteFont>("HUDLarge");
        Capture();
        Exit();
    }

    // ─────────────────────────────────────────────────────────── the fixture
    private static HudModel Scene()
    {
        var contacts = new List<HudContact>
        {
            // Friendly same-side ship (side 0 blue).
            new(HudContactKind.Ship, new HudPoint(W / 2f - 210f, H / 2f - 90f), true, 1f, Side0,
                Selected: false, BuildSpot: false, Name: "Ally 1", Range: 420, IsSameSide: true,
                ScreenRadius: 14f, DistanceToEdge: 260f),
            // Enemy ship (side 1 red) — also the selected target.
            new(HudContactKind.Ship, new HudPoint(W / 2f + 160f, H / 2f + 70f), true, 1f, Side1,
                Selected: true, BuildSpot: false, Name: "Foe 1", Range: 380, IsEnemy: true,
                ScreenRadius: 18f, DistanceToEdge: 300f),
            // A second enemy, further out.
            new(HudContactKind.Ship, new HudPoint(W / 2f + 330f, H / 2f - 160f), true, 1f, Side1,
                Selected: false, BuildSpot: false, Name: "Foe 2", Range: 760, IsEnemy: true,
                ScreenRadius: 10f, DistanceToEdge: 180f),
            // Side-less neutral contacts keep their type hues in both states.
            new(HudContactKind.Station, new HudPoint(W / 2f - 340f, H / 2f + 150f), true, 1f, null,
                Selected: false, BuildSpot: false, Name: "Garrison", Range: 900,
                ScreenRadius: 22f, DistanceToEdge: 120f),
            new(HudContactKind.Asteroid, new HudPoint(W / 2f + 40f, H / 2f - 240f), true, 1f, null,
                Selected: false, BuildSpot: false, Range: 500, ScreenRadius: 8f, DistanceToEdge: 200f),
        };
        var context = new HudContext
        {
            Camera = CameraMode.Cockpit,
            Contacts = contacts,
            RadarMode = RadarMode.Default,
            RadarPulse = 0.5f,
            Target = new HudTarget(new(W / 2f + 160f, H / 2f + 70f), Engaged: false, "Foe 1",
                HullFraction: 0.8f, ShieldFraction: 0.6f, IsEnemy: true, OreFraction: null,
                Distance: 380f, ClosingSpeed: 12f, SideColor: Side1, ScreenRadius: 18f),
            TargetPane = new HudTargetPane(true, "Foe 1", "Adv Fighter", "Bravo", Side1,
                0.8f, 0.6f, 380f, 12f, null, null, InRange: false, IsShip: true),
        };
        return HudModel.Create(null, context);
    }

    // ─────────────────────────────────────────────────────────── capture
    private void Capture()
    {
        var model = Scene();
        foreach (bool modern in new[] { false, true })
        foreach (bool colorBlind in new[] { false, true })
        {
            string stem = (modern ? "modern" : "classic") + (colorBlind ? "-on" : "-off");
            RenderAndWrite(stem, model, modern, colorBlind);
        }
        // The in-world ship side-tag pass, mapped exactly the way
        // Game1.DrawHudShipTags maps it (raw side colour, or HudPalette.Side
        // under the option) — drawn over the same frame for both styles.
        foreach (bool colorBlind in new[] { false, true })
            RenderTags(colorBlind ? "classic-tags-on" : "classic-tags-off", model, colorBlind);
    }

    private void RenderAndWrite(string stem, HudModel model, bool modern, bool colorBlind)
    {
        using var target = new RenderTarget2D(GraphicsDevice, W, H, false, SurfaceFormat.Color, DepthFormat.None);
        GraphicsDevice.SetRenderTarget(target);
        GraphicsDevice.Clear(new Color(24, 33, 46));
        if (modern)
        {
            using var renderer = new ModernHudRenderer(_batch, _white, _small, _big,
                new HudSettings { Skin = HudSkinIds.Modern, ColorBlindSafe = colorBlind });
            renderer.Draw(model, GraphicsDevice.Viewport);
        }
        else
        {
            // The radar CONTACT pass: Classic gets it from Game1's prebound
            // delegate (HudSkinResources.Radar, Game1.GpuBudget) BEFORE the
            // skin draw; Modern draws it inside its own Draw. Run it here so
            // the fixture shows contact brackets in side colours for both.
            new RadarBracketRenderer(_batch, _white, null).Draw(model, GraphicsDevice.Viewport, colorBlind);
            var renderer = new HudRenderer(_batch, _white, _small, _big)
            {
                // The Classic selection bracket is the player's choice
                // (HudSettings.SelectionBracketOn); the colour-blind option only
                // recolors it, so the fixture turns the box on in both states.
                SelectionBracket = true,
                ColorBlindSafe = colorBlind,
            };
            renderer.Draw(model, GraphicsDevice.Viewport);
        }
        GraphicsDevice.SetRenderTarget(null);
        Write(stem, target);
    }

    private void RenderTags(string stem, HudModel model, bool colorBlind)
    {
        using var target = new RenderTarget2D(GraphicsDevice, W, H, false, SurfaceFormat.Color, DepthFormat.None);
        GraphicsDevice.SetRenderTarget(target);
        GraphicsDevice.Clear(new Color(24, 33, 46));
        var tags = new List<ShipSideTagRenderer.ShipTag>();
        foreach (var c in model.Context.Contacts)
        {
            if (c.SideColor is not { } side) continue;
            var raw = new Color(side.R, side.G, side.B, side.A);
            tags.Add(new ShipSideTagRenderer.ShipTag(
                new(c.Position.X, c.Position.Y), colorBlind ? HudPalette.Side(raw) : raw));
        }
        new ShipSideTagRenderer(_batch, _white).Draw(tags);
        GraphicsDevice.SetRenderTarget(null);
        Write(stem, target);
    }

    private void Write(string stem, RenderTarget2D target)
    {
        var pixels = new Color[W * H];
        target.GetData(pixels);
        string path = Path.Combine(_outDir, stem + ".png");
        WritePng(path, pixels);
        Console.WriteLine($"MA012 PNG {stem}.png {new FileInfo(path).Length / 1024} KiB " +
            $"sha256={Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))[..16]}");
    }

    /// <summary>Lossless RGBA PNG, every row filter 0 (None). Pixels are exact.</summary>
    private static void WritePng(string path, Color[] pixels)
    {
        const int bpp = 4;
        int stride = W * bpp;
        var raw = new byte[(stride + 1) * H];
        for (int y = 0; y < H; y++)
        {
            raw[y * (stride + 1)] = 0;
            for (int x = 0; x < W; x++)
            {
                var c = pixels[y * W + x];
                int i = y * (stride + 1) + 1 + x * bpp;
                raw[i] = c.R; raw[i + 1] = c.G; raw[i + 2] = c.B; raw[i + 3] = c.A;
            }
        }
        byte[] zipped;
        using (var ms = new MemoryStream())
        {
            using (var dz = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                dz.Write(raw, 0, raw.Length);
            zipped = ms.ToArray();
        }
        using var fs = File.Create(path);
        fs.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), W);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), H);
        ihdr[8] = 8; ihdr[9] = 6; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
        Chunk(fs, "IHDR", ihdr);
        Chunk(fs, "IDAT", zipped);
        Chunk(fs, "IEND", Array.Empty<byte>());

        static void Chunk(Stream fs, string tag, byte[] data)
        {
            var len = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
            fs.Write(len);
            var t = System.Text.Encoding.ASCII.GetBytes(tag);
            fs.Write(t);
            fs.Write(data);
            uint crc = 0xFFFFFFFF;
            foreach (var part in new[] { t, data })
                foreach (byte b in part)
                {
                    crc ^= b;
                    for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)(-(crc & 1u)));
                }
            var crcBytes = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crcBytes, (uint)(crc ^ 0xFFFFFFFFu));
            fs.Write(crcBytes);
        }
    }
}
