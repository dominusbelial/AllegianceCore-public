using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace PF1PreLockProof;

/// <summary>PF1 — the states of the target flower, drawn by the real HUD renderers at 4K before a dark sky, a bright planet and an
/// explosion. Prints a hash of each whole frame, so that two trees can be compared.</summary>
/// <remarks>The pre-lock is written as a number: this file also builds against a tree that does not know it.</remarks>
internal sealed class Pictures : Game
{
    private const int W = 3840, H = 2160, CropW = 900, CropH = 640;
    private const MissileLockFeedback.LockState PreLock = (MissileLockFeedback.LockState)3;
    private static readonly string[] Skies = ["dark", "planet", "explosion"];
    private readonly string _out, _art;
    private readonly bool _withPreLock;
    private SpriteBatch _batch = null!;
    private Texture2D _white = null!;

    public Pictures(string outDir, string art, bool withPreLock)
    {
        (_out, _art, _withPreLock) = (Directory.CreateDirectory(outDir).FullName, art, withPreLock);
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 640, PreferredBackBufferHeight = 360, GraphicsProfile = GraphicsProfile.HiDef };
        Content.RootDirectory = Path.Combine(AppContext.BaseDirectory, "Content");
        IsFixedTimeStep = false;
    }

    protected override void LoadContent()
    {
        _batch = new(GraphicsDevice);
        _white = new(GraphicsDevice, 1, 1);
        _white.SetData(new[] { Color.White });
        var small = Content.Load<SpriteFont>("HUD");
        var big = Content.Load<SpriteFont>("HUDLarge");
        var fonts = new NativeFonts(Enum.GetValues<NativeFont>().ToDictionary(id => id, id =>
            (Content.Load<SpriteFont>(NativeFontCatalog.Spec(id).Asset1x), Content.Load<SpriteFont>(NativeFontCatalog.Spec(id).Asset2x))));
        var classic = new HudRenderer(_batch, _white, small, big, lockTextures: LockTextures.Load(GraphicsDevice, _art),
            indicators: IndicatorTextures.Load(GraphicsDevice, _art), targetPaneTextures: TargetPaneTextures.Load(GraphicsDevice, _art),
            nativeFonts: fonts, selectionBracket: true);
        var bare = new HudRenderer(_batch, _white, small, big, nativeFonts: fonts, selectionBracket: true);   // no artwork
        var modern = new ModernHudRenderer(_batch, _white, small, big, new HudSettings { Skin = HudSkinIds.Modern },
            Content.Load<SpriteFont>("HUDModern"), displayScale: 1.5f, lockTextures: LockTextures.Polished(GraphicsDevice));
        var jet = new JetHudRenderer(_batch, _white, small, big, new HudSettings { Skin = HudSkinIds.Jet },
            new HudSkinResources(_ => { }, (_, _) => { }, _ => { }, (_, _) => { }, _ => { }, _ => { }, _ => { }), HudSkinResolver.Catalog.TryGet(HudSkinIds.Jet)!);
        Sheet("classic", m => classic.Draw(m, GraphicsDevice.Viewport));
        Sheet("classic-no-artwork", m => bare.Draw(m, GraphicsDevice.Viewport));
        Sheet("modern", m => modern.Draw(m, GraphicsDevice.Viewport));
        Sheet("jet", m => jet.Draw(m, new HudDrawFrame(GraphicsDevice.Viewport, null, false)));
        Exit();
    }

    private static HudModel Model(MissileLockFeedback.LockState state)
    {
        var at = new HudPoint(W / 2f + 330, H / 2f - 150);
        var side = new HudColor(1f, .25f, .1f);
        return HudModel.Create(null, new HudContext
        {
            Camera = CameraMode.Cockpit,
            SelectionBracket = true,
            TargetHudVisible = true,
            Target = new HudTarget(at, false, "Garrison", .8f, .6f, true, null, 2650f, 60f, side, 70f),
            TargetPane = new HudTargetPane(true, "Garrison", "Garrison", "Bravo", side, .8f, .6f, 2650f, 60f, null, null, InRange: false, IsShip: false),
            Lock = new HudLock(at, state, 2.0, state == MissileLockFeedback.LockState.None ? 0f : state == MissileLockFeedback.LockState.Partial ? .5f : 1f, 70f),
        });
    }

    private void Sheet(string style, Action<HudModel> draw)
    {
        var states = _withPreLock
            ? new[] { MissileLockFeedback.LockState.None, PreLock, MissileLockFeedback.LockState.Partial, MissileLockFeedback.LockState.Full }
            : [MissileLockFeedback.LockState.None, MissileLockFeedback.LockState.Partial, MissileLockFeedback.LockState.Full];
        using var target = new RenderTarget2D(GraphicsDevice, W, H, false, SurfaceFormat.Color, DepthFormat.None);
        var frame = new Color[W * H];
        var sheet = new Color[CropW * states.Length * CropH * Skies.Length];
        for (int row = 0; row < Skies.Length; row++)
        {
            using var sky = Sky(Skies[row]);
            for (int column = 0; column < states.Length; column++)
            {
                GraphicsDevice.SetRenderTarget(target);
                GraphicsDevice.Clear(Color.Black);
                _batch.Begin();
                _batch.Draw(sky, new Rectangle(0, 0, W, H), Color.White);
                _batch.End();
                draw(Model(states[column]));
                GraphicsDevice.SetRenderTarget(null);
                target.GetData(frame);
                string name = (int)states[column] == 3 ? "PreLock" : states[column].ToString();
                Console.WriteLine($"FRAME {style} {Skies[row]} {name} {Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(frame.AsSpan())))[..24]}");
                int left = W / 2 + 330 - CropW / 2, top = H / 2 - 150 - CropH / 2;
                for (int y = 0; y < CropH; y++)
                    Array.Copy(frame, (top + y) * W + left, sheet, (row * CropH + y) * CropW * states.Length + column * CropW, CropW);
                if (_withPreLock && row == 0 && states[column] == PreLock) Png($"{style}-4k-prelock.png", frame, W, H);
            }
        }
        if (!_withPreLock) return;
        Png($"{style}-states.png", sheet, CropW * states.Length, CropH * Skies.Length);
        Png($"{style}-states-red-green-blind.png", Array.ConvertAll(sheet, Deuteranope), CropW * states.Length, CropH * Skies.Length);
        Png($"{style}-states-grey.png", Array.ConvertAll(sheet, c => { int g = (c.R * 54 + c.G * 183 + c.B * 19) >> 8; return new Color(g, g, g); }),
            CropW * states.Length, CropH * Skies.Length);
    }

    // Viénot, Brettel, Mollon 1999: what an eye without the green cones sees, in linear light.
    private static Color Deuteranope(Color c)
    {
        static float In(byte v) => MathF.Pow(v / 255f, 2.2f);
        static int Out(float v) => (int)(MathF.Pow(Math.Clamp(v, 0, 1), 1 / 2.2f) * 255);
        float r = In(c.R), g = In(c.G), b = In(c.B), rg = .29275f * r + .70725f * g;
        return new Color(Out(rg), Out(rg), Out(-.02234f * r + .02234f * g + b));
    }

    /// <summary>A made-up backdrop with a grey station in the middle; none of the original's pictures.</summary>
    private Texture2D Sky(string kind)
    {
        var pixels = new Color[W * H];
        var random = new Random(7);
        float cx = W / 2f + 330, cy = H / 2f - 150;
        Parallel.For(0, H, y =>
        {
            for (int x = 0; x < W; x++)
            {
                float dx = x - cx, dy = y - cy, far = MathF.Sqrt(dx * dx + dy * dy);
                var c = new Color(6, 8, 16);
                if (kind == "planet" && far < 900)
                {
                    float light = Math.Clamp(1.05f - (dx + dy) / 3000f, 0, 1);
                    float cloud = .5f + .5f * MathF.Sin(x * .013f + 3 * MathF.Sin(y * .021f));
                    c = Color.Lerp(new Color(120, 175, 235), new Color(250, 252, 255), cloud) * light;
                }
                else if (kind == "explosion" && far < 620)
                {
                    float heat = Math.Clamp(1.35f - far / 620f + .12f * MathF.Sin(MathF.Atan2(dy, dx) * 9 + far * .02f), 0, 1);
                    c = new Color(heat, heat * heat, heat * heat * heat * heat);
                }
                if (MathF.Abs(dx) < 58 && MathF.Abs(dy) < 34 || MathF.Abs(dx) < 20 && MathF.Abs(dy) < 60) c = new Color(96, 100, 108);
                c.A = 255;
                pixels[y * W + x] = c;
            }
        });
        for (int i = 0; i < 2500; i++) { int at = random.Next(pixels.Length); if (pixels[at].R < 10) pixels[at] = new Color(200, 205, 220); }
        var texture = new Texture2D(GraphicsDevice, W, H);
        texture.SetData(pixels);
        return texture;
    }

    private void Png(string name, Color[] pixels, int width, int height)
    {
        var raw = new byte[(width * 3 + 1) * height];
        for (int y = 0, i = 0; y < height; y++)
        {
            i++;
            for (int x = 0; x < width; x++) { var c = pixels[y * width + x]; raw[i++] = c.R; raw[i++] = c.G; raw[i++] = c.B; }
        }
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, true)) z.Write(raw);
        using var file = File.Create(Path.Combine(_out, name));
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9]) = (8, 2);
        Chunk("IHDR", head); Chunk("IDAT", packed.ToArray()); Chunk("IEND", []);

        void Chunk(string tag, byte[] data)
        {
            var body = new byte[4 + data.Length];
            System.Text.Encoding.ASCII.GetBytes(tag, body);
            data.CopyTo(body, 4);
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length); file.Write(number);
            file.Write(body);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in body) { crc ^= b; for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(crc & 1)); }
            BinaryPrimitives.WriteUInt32BigEndian(number, ~crc); file.Write(number);
        }
    }
}
