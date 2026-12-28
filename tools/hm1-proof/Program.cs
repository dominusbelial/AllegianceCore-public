using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// HM1 — critical-tip capture harness. Renders the real production
// HudRenderer / ModernHudRenderer with N critical tip lines (the discovery
// messages of the 2026-12-24 report) over the real chat pane, and saves the
// frame as a JPG. Run headless with SDL_VIDEODRIVER=offscreen.
//
// Usage: dotnet run --project tools/hm1-proof -c Debug -- --out <dir> --tag <name>
//        [--style Modern|Classic] [--width W] [--height H] [--tips N]
//        [--normal-tips N] [--vote TEXT] [--density D] [--size S]
//
// HM2 — --normal-tips N adds N ordinary (bottom, side-coloured) tip lines and
// --vote TEXT adds the vote banner, so the ordinary-tip stack and the vote
// line vs. the critical block can be captured too.
// HM3 — --target 1 shows a target pane, which the ordinary tip lines must stay clear of.

string outDir = Path.GetFullPath(Arg(args, "--out", ".scratch/hm1"));
Directory.CreateDirectory(outDir);
string style = Arg(args, "--style", "Modern");
int width = int.Parse(Arg(args, "--width", "1920"));
int height = int.Parse(Arg(args, "--height", "1080"));
int tips = int.Parse(Arg(args, "--tips", "4"));
int normalTips = int.Parse(Arg(args, "--normal-tips", "0"));
string vote = Arg(args, "--vote", "");
float density = float.Parse(Arg(args, "--density", "1"));
float size = float.Parse(Arg(args, "--size", "1"));
string tag = Arg(args, "--tag", "capture");
Harness.Target = Arg(args, "--target", "0") == "1";

using var game = new Harness(outDir, style, width, height, tips, normalTips, vote, density, size, tag);
game.Run();
return game.Failures == 0 ? 0 : 1;

static string Arg(string[] argv, string name, string fallback)
{
    for (int i = 0; i < argv.Length - 1; i++)
        if (argv[i] == name) return argv[i + 1];
    return fallback;
}

sealed class Harness : Game
{
    private readonly string _outDir, _style, _tag, _vote;
    private readonly int _width, _height, _tips, _normalTips;
    private readonly float _density, _size;
    private readonly GraphicsDeviceManager _graphics;
    private SpriteBatch _batch = null!;

    public Harness(string outDir, string style, int width, int height, int tips, int normalTips, string vote, float density, float size, string tag)
    {
        _graphics = new GraphicsDeviceManager(this);
        _outDir = outDir; _style = style; _tag = tag; _vote = vote;
        _width = width; _height = height; _tips = tips; _normalTips = normalTips;
        _density = density; _size = size;
        _graphics.PreferredBackBufferWidth = width;
        _graphics.PreferredBackBufferHeight = height;
        Content.RootDirectory = "Content";
    }

    public static bool Target;
    public int Failures { get; private set; }

    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);
        var white = new Texture2D(GraphicsDevice, 1, 1);
        white.SetData(new[] { Color.White });
        var small = Content.Load<SpriteFont>("HUD");
        var big = Content.Load<SpriteFont>("HUDLarge");
        var modernFont = Content.Load<SpriteFont>("HUDModern");
        Console.WriteLine($"FONT HUD LineSpacing={small.LineSpacing} HUDLarge LineSpacing={big.LineSpacing} HUDModern LineSpacing={modernFont.LineSpacing}");

        var notices = new List<HudNotice>();
        string[] spotters = ["Commander Whitfield", "Pilot Raven Longmother", "Wingman Castor",
            "Commander Ione Blackwell", "Pilot Jun Saldana", "Wingman Aditi Rook",
            "Commander Marek Vol", "Pilot Sixteen-Tarek"];
        for (int i = 0; i < _tips; i++)
            notices.Add(new HudNotice($"{spotters[i % spotters.Length]} has discovered a Helium 3 asteroid in sector Tellus", true, 1f));

        // HM2 — ordinary (bottom) tip lines: the joiner/leaver/money tips the
        // native slots carry (dialog.mdl:5347-5349), newest first.
        string[] joiners = ["Pilot Nova Reyes has joined the sector", "Wingman Kestrel has joined the sector",
            "Pilot Orin Vale has joined the sector", "Commander Sel Taren has joined the sector"];
        var ordinary = new List<string>();
        for (int i = 0; i < _normalTips; i++)
            ordinary.Add(joiners[i % joiners.Length]);

        var console = new HudConsoleText
        {
            CriticalTips = notices,
            OrdinaryTips = ordinary,
            VoteText = _vote.Length > 0 ? _vote : null,
            SideColor = new HudColor(0.2f, 0.8f, 1f),
        };
        var chat = new HudChat(
            ["Whitfield: heading for Tellus", "Raven: he3 rock spotted, mark it",
             "Castor: on my way", "Ione: who has wing?", "Jun: copy that",
             "Aditi: scanning the belt", "Marek: stay sharp"],
            Offset: 0, Input: "", Composing: false, NowSeconds: 0, Recipient: "",
            PaneLines: 7);
        var context = new HudContext
        {
            Console = console, Chat = chat, TargetPaneSlide = 1f,
            TargetPane = Target ? new HudTargetPane(true, "Hammer_bot", "Scout", "Red", new HudColor(0f, .47f, 1f), .8f, .6f, 1481f, 137f, null, 10f, false, true, TimeToIntercept: "2:57") : null,
        };
        var model = HudModel.Create(new HudFrame
        {
            WeaponSystems = [], HullFraction = .83f, ShieldFraction = .61f, FuelFraction = .72f,
            EnergyFraction = .86f, AmmoFraction = .5f, Speed = 260, KillBonusPercent = Target ? 10f : 0f, SignaturePercent = Target ? 175f : null,
        }, context);

        HudRenderer renderer = _style == "Modern"
            ? new ModernHudRenderer(_batch, white, small, big, new HudSettings { Size = _size }, modernFont, displayScale: _density)
            : new HudRenderer(_batch, white, small, big);
        var chatRenderer = new ChatRenderer(_batch, white, small);

        using var frame = new RenderTarget2D(GraphicsDevice, _width, _height);
        GraphicsDevice.SetRenderTarget(frame);
        GraphicsDevice.Clear(new Color(10, 14, 20));
        var viewport = new Viewport(0, 0, _width, _height);
        if (_style != "Modern")   // the Modern HUD draws its own chat pane
            chatRenderer.Draw(chat.Lines, chat.Offset, chat.Input, chat.Composing, chat.NowSeconds,
            viewport, chat.Recipient, paneLines: chat.PaneLines);
        renderer.Draw(model, viewport);
        GraphicsDevice.SetRenderTarget(null);

        string path = Path.Combine(_outDir, $"hm1-{_tag}-{_style.ToLowerInvariant()}-{_width}x{_height}-{_tips}tips"
            + (ordinary.Count > 0 ? $"-{ordinary.Count}normal" : "") + (_vote.Length > 0 ? "-vote" : "") + ".jpg");
        using (var stream = File.Create(path))
            frame.SaveAsJpeg(stream, _width, _height);
        Console.WriteLine($"SAVED {path} ({new FileInfo(path).Length} bytes)");
        Exit();
    }
}
