// LA1 — the start window in the real client, hidden and silent. Never touches a real profile.
//
//   la1-start-proof check
//       Walks every row by keys, pointer and pad; each change has to show in the game's own options and in the files; the question after a
//       new window; the saved window at the next start; safe settings. Run by LA1StartWindowTests.
//   la1-start-proof pictures OUT_DIR WIDTHxHEIGHT@PERCENT[,...]
//       The first page, the settings and both questions, light and dark, on a monitor of that size with that desktop scaling.
//   la1-start-proof controls OUT_DIR WIDTHxHEIGHT@PERCENT[,...]
//       The Controls tab (list, taking a key, a taken key, a search) and Normal with VR off and on.
//   la1-start-proof host-check
//       HO1: "Only host" and "Host and play" with real games and their bots. Run by LA1StartWindowTests in the Live tier.
//   la1-start-proof host OUT_DIR WIDTHxHEIGHT@PERCENT[,...]
//       HO1: the Host page, its question, and a running game with made-up numbers.
//   la1-start-proof menus OUT_DIR WIDTHxHEIGHT[,...]
//       Main menu, options, find server, skirmish setup and more, Modern and Classic.
//   la1-start-proof sides OUT_DIR WIDTHxHEIGHT[,...]
//       Side select and ready check, on a server in this process.
//   la1-start-proof cost WIDTHxHEIGHT
//       Time of the main menu with its sky off and on.
//
// What a preset costs: ma019-look-proof fleet ... cost. Run from the repository root with SDL_VIDEODRIVER=offscreen ALSOFT_DRIVERS=null.
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Capture;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.State;
using Allegiance.SinglePlayer.Benchmark;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string work = Directory.CreateTempSubdirectory("la1-").FullName;
foreach (string name in new[] { "PLAYER", "HUD", "GRAPHICS" }) Environment.SetEnvironmentVariable($"ALLEGIANCE_{name}_SETTINGS", Path.Combine(work, name.ToLowerInvariant() + ".json"));
Environment.SetEnvironmentVariable("ALLEGIANCE_KEYMAP", Path.Combine(work, "keymap.json"));
Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
Environment.SetEnvironmentVariable("ALLEGIANCE_BENCHMARK_CONFIG", Path.Combine(work, "benchmark.json"));
try
{
    switch (args)
    {
        case ["check"]: Check.Run(work); break;
        case ["host-check"]: Check.Hosting(); break;
        case ["pictures", var output, var sizes]:
            Directory.CreateDirectory(output);
            foreach (string size in sizes.Split(',')) Pictures(output, size);
            break;
        case ["controls", var output, var sizes]:
            Directory.CreateDirectory(output);
            foreach (string size in sizes.Split(',')) Pictures(output, size, controls: true);
            break;
        case ["host", var output, var sizes]:
            Directory.CreateDirectory(output);
            foreach (string size in sizes.Split(',')) Pictures(output, size, host: true);
            break;
        case ["version", var output, var sizes]:
            Directory.CreateDirectory(output);
            foreach (string size in sizes.Split(',')) Pictures(output, size, version: true);
            break;
        case ["nopod", var output, var sizes]:   // a player without the ship's files: run it with an artwork folder that lacks them
            Directory.CreateDirectory(output);
            foreach (string size in sizes.Split(',')) Pictures(output, size, noShip: true);
            break;
        case ["menus", var output, var sizes]: Directory.CreateDirectory(output); Menus.Pictures(output, sizes, true, false); break;
        case ["sides", var output, var sizes]: Directory.CreateDirectory(output); Menus.Pictures(output, sizes, false, true); break;
        case ["cost", var size]: int[] at = size.Split('x').Select(int.Parse).ToArray(); Menus.Cost(at[0], at[1]); break;
        default: throw new ArgumentException("see the header of Program.cs");
    }
    return 0;
}
catch (Exception e) { Console.Error.WriteLine(e); return 1; }
finally { Directory.Delete(work, true); }

static void Pictures(string output, string screen, bool controls = false, bool version = false, bool noShip = false, bool host = false)
{
    int[] at = screen.Split('x', '@').Select(int.Parse).ToArray();
    Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_DISPLAY_SCALE", (at[2] / 100f).ToString());
    Client.FreshProfile();
    using var client = new Client(new() { Intro = true, StartWindow = true, DefaultWindow = true, PlayerName = "Pilot", VrSoftware = Vr.Found });
    var monitor = new MonitorInfo("Main monitor", 0, 0, new(at[0], at[1]), [new(1920, 1080), new(at[0], at[1])]);
    client.Set("_monitors", new[] { monitor });
    var (scale, size) = LauncherWindow.For(at[2] / 100f, monitor);
    Console.WriteLine($"{screen}: launcher {size} at {scale * 100:F0} %");
    client.Set("_launcherScale", scale);
    client.Resize(size);
    void Shot(string name, bool dark)
    {
        client.Set("_systemLook", null);
        client.Set("_systemLookNow", new SystemLook(dark, false)); client.Set("_systemLookAskedAt", 1e9);
        client.Frames(3);
        File.WriteAllBytes(Path.Combine(output, $"{name}-{(dark ? "dark" : "light")}-{screen}.png"), (client.Get<bool>("_keyBindVisible") ? client.Frame(out int width, out int height) : client.Picture(out width, out height)) is var pixels ? CapturePngSaver.Encode(pixels, width, height) : []);
    }
    void Both(string name) { Shot(name, true); Shot(name, false); }
    if (noShip)
    {
        client.Frames(300);
        if (client.Get<LauncherShip?>("_launcherShip")?.Picture is not null) throw new InvalidOperationException("there is a ship; use a folder without its files");
        Both("no-ship");
        return;
    }
    client.PodReady();
    if (host) { Host.Pictures(client, Both); return; }
    if (controls) { Controls.Pictures(client, Both); return; }
    if (version)
    {
        // This tool is no installed release, so the texts of one are set.
        Both("version-development");
        client.Set("_startVersionAskedAt", 1e9);
        client.Set("_startVersion", ClientVersionText.Of("1.0.0", null, null));
        Both("version-release");
        client.Set("_startVersion", ClientVersionText.Of("1.0.0", null, "1.0.1"));
        Both("version-update");
        client.Click("Button:Settings");
        Both("version-settings");
        return;
    }
    Both("1-first");
    client.Click("Tab:Classic"); client.PodReady();
    Both("2-classic");
    client.Click("Tab:Modern"); client.PodReady();
    client.Click("Button:Settings");
    client.Hover("Stepper:Quality");
    Both("3-normal");
    client.Click("Tab:Advanced"); client.Hover("Switch:Planets");
    Both("4-advanced");
    client.Click("Section:" + LauncherSections.Names[LauncherSections.Graphics]);
    client.Press(Keys.Down); client.Press(Keys.Right);
    Both("5-graphics-keys");
    client.Click("Button:Back to default settings");
    Both("6-defaults");
    client.Press(Keys.Escape);
    client.Model.Ask(StartQuestion.KeepWindow, client.Get<double>("_nowSeconds"));
    Both("7-keep");
}

/// <summary>The real game, one frame at a time.</summary>
internal sealed class Client : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    public Game1 Game { get; }

    public static void FreshProfile()
    {
        if (KeyBindingStore.Instance.Map is { } map) { map.SetLayout(InputLayout.Port); File.Delete(Environment.GetEnvironmentVariable("ALLEGIANCE_KEYMAP")!); }
        foreach (string name in new[] { "PLAYER", "HUD", "GRAPHICS" }) File.Delete(Environment.GetEnvironmentVariable($"ALLEGIANCE_{name}_SETTINGS")!);
        new HudSettings().Save(Environment.GetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS")!);   // a player.json without it is an old profile, with the Classic HUD
        new IntroPreferences { ShowStartupTrainingSuggestion = false, Pilot = "Pilot", Remodelled = true }.Save();   // as after the first start with a downloaded pack
    }

    public Client(Game1.LaunchOptions options)
    {
        Game = new Game1(options);
        Game.Content.RootDirectory = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
        string local = Path.Combine(AppContext.BaseDirectory, "Content");
        if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, Game.Content.RootDirectory);
        for (int i = 0; i < 400 && Get<object>("_state").ToString() == "Splash"; i++) Game.RunOneFrame();
        Frames(3);
    }

    public T Get<T>(string field) => (T)(typeof(Game1).GetField(field, Hidden) ?? throw new MissingFieldException(field)).GetValue(Game)!;
    public void Set(string field, object? value) => (typeof(Game1).GetField(field, Hidden) ?? throw new MissingFieldException(field)).SetValue(Game, value);
    public object? Call(string method, params object?[] with) => typeof(Game1).GetMethods(Hidden).Single(m => m.Name == method && m.GetParameters().Length == with.Length).Invoke(Game, with);
    public string View => Get<object>("_introView").ToString()!;
    public StartWindowModel Model => Get<StartWindowModel>("_start");
    public LauncherContent Content => (LauncherContent)Call("StartContent")!;
    public LauncherLayout Layout => (LauncherLayout)Call("StartLayout", Content)!;
    public StartRow Row(string label) => Content.Groups.SelectMany(g => g.Rows).Single(r => r.Label == label);
    public LauncherItem Item(string id) => Layout.Items.SingleOrDefault(i => i.Id == id) ?? throw new InvalidOperationException($"no {id} on {Model.Page}: {string.Join(", ", Layout.Items.Select(i => i.Id))}");
    public (int, int) Size => (Game.GraphicsDevice.PresentationParameters.BackBufferWidth, Game.GraphicsDevice.PresentationParameters.BackBufferHeight);

    public void Frames(int count) { for (int i = 0; i < count; i++) Game.RunOneFrame(); }

    /// <summary>As many frames as the game needs to have read the keys: it updates at a fixed rate.</summary>
    private void Until(Func<bool> done)
    {
        for (int i = 0; i < 600; i++) { Game.RunOneFrame(); if (done()) return; }
        throw new TimeoutException("the client did not get there");
    }

    private void Updated() { double from = Get<double>("_nowSeconds"); Until(() => Get<double>("_nowSeconds") > from + 0.02); }

    public void Press(params Keys[] keys)
    {
        Set("_introProofKeys", keys); Updated();
        Set("_introProofKeys", Array.Empty<Keys>()); Updated();
    }

    /// <summary>The keys act on this one from here on.</summary>
    public void Choose(string id) { Item(id); Model.Selected = id; }

    private float Scale => Get<float>("_launcherScale");
    public void Hover(string id) { var r = Item(id).Place; Pointer(r.X * Scale + 12, r.CenterY * Scale, false); }
    public void Click(string id)
    {
        var item = Item(id);
        float x = (item.Kind == ItemKind.Stepper ? LauncherLayout.Control(item).Right - 8 : item.Place.CenterX) * Scale, y = item.Place.CenterY * Scale;
        Pointer(x, y, false); Pointer(x, y, true); Pointer(x, y, false);
    }

    /// <summary>The hidden screen driver's window follows no size it is given in pictures: the numbers are set, the picture has a target of its own.</summary>
    public void Resize(ScreenSize size)
    {
        var graphics = Get<GraphicsDeviceManager>("_graphics");
        (graphics.PreferredBackBufferWidth, graphics.PreferredBackBufferHeight) = (size.Width, size.Height);
        graphics.ApplyChanges();
        Frames(3);
    }

    /// <summary>Until the ship and its detailed textures are there.</summary>
    public void PodReady()
    {
        for (int i = 0; i < 1200; i++) { Game.RunOneFrame(); if (i > 90 && Get<LauncherShip?>("_launcherShip") is { Picture: not null, Opacity: >= 1f }) return; }
        throw new TimeoutException("the ship does not appear");
    }

    public Color[] Picture(out int width, out int height) { (width, height) = Size; return Shoot(() => Call("DrawIntro")); }

    public Color[] Frame(out int width, out int height) { (width, height) = Size; return Frame(); }

    /// <summary>The whole picture of a state without a flight.</summary>
    public Color[] Frame() => Shoot(() => { Call("DrawPreparedFrame", new GameTime(), false, false); Call("DrawGpuBudgetOverlay"); });

    private Color[] Shoot(Action draw)
    {
        var (width, height) = Size;
        var device = Game.GraphicsDevice;
        using var target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);
        device.SetRenderTarget(target);
        device.Clear(Color.Black);
        draw();
        device.SetRenderTarget(null);
        var pixels = new Color[width * height];
        target.GetData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return pixels;
    }

    public void UntilState(string name)
    {
        for (int i = 0; i < 6000; i++) { Game.RunOneFrame(); if (Get<object>("_state").ToString() == name) return; Thread.Sleep(5); }
        throw new TimeoutException($"no {name}, still {Get<object>("_state")}");
    }

    public void Pointer(float x, float y, bool down)
    {
        Set("_quickPlayMouse", new MouseState((int)x, (int)y, 0, down ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
        Updated();
    }

    public void Pad(Game1.PadNav pad) => Call("UpdateStartWindow", new KeyboardState(), pad.Up, pad.Down, pad.Accept, pad.Back, false, pad);

    public void Dispose() { Set("_quickPlayMouse", null); Game.Dispose(); }
}

/// <summary>What SDL itself says about the window.</summary>
internal static class Sdl
{
    [System.Runtime.InteropServices.DllImport("libSDL2-2.0.so.0")] private static extern uint SDL_GetWindowFlags(IntPtr window);
    [System.Runtime.InteropServices.DllImport("libSDL2-2.0.so.0")] private static extern IntPtr SDL_GetHint(string name);
    public static bool CoversDesktop(IntPtr window) => (SDL_GetWindowFlags(window) & 0x1001) == 0x1001;   // SDL_WINDOW_FULLSCREEN_DESKTOP
    public static bool FullScreen(IntPtr window) => (SDL_GetWindowFlags(window) & 1) != 0;
    public static string? Hint(string name) => System.Runtime.InteropServices.Marshal.PtrToStringUTF8(SDL_GetHint(name));
}

internal static class Check
{
    private static int _checks;
    public static void Is(bool good, string what) { _checks++; if (!good) throw new InvalidOperationException("LA1: " + what); }
    public static IntroPreferences Saved => IntroPreferences.Load();
    private static UpscalingSettings SavedGraphics => UpscalingSettings.Load(UpscalingSettings.DefaultPath);

    private static Game1.LaunchOptions Start(WindowChoice? window = null, bool safe = false)
        => new() { Intro = true, StartWindow = true, DefaultWindow = !safe, PlayerName = "Pilot", Window = window, SafeSettings = safe, VrSoftware = Vr.Found };

    public static void Hosting()
    {
        Client.FreshProfile();
        using (var client = new Client(Start())) Host.Run(client);
        using (var client = new Client(Start())) Host.Play(client);
        Console.WriteLine($"LA1_PASS {_checks} checks");
    }

    public static void Run(string work)
    {
        Client.FreshProfile();
        string before = File.ReadAllText(IntroPreferences.FilePath);
        var desktop = new ScreenSize();
        using (var client = new Client(Start()))
        {
            Is(client.View == "Start" && client.Model.Page == StartPage.First, "the start window comes first, not " + client.View);
            desktop = client.Get<IReadOnlyList<MonitorInfo>>("_monitors")[0].Desktop;
            var device = client.Get<GraphicsDeviceManager>("_graphics");
            Is(!device.IsFullScreen && !client.Game.Window.IsBorderless && client.Size.Item1 < desktop.Width && client.Size.Item2 < desktop.Height, $"the launcher is a plain window, {client.Size}");
            Is(client.Layout.Items.Select(i => i.Id).Order().SequenceEqual(new[] { "Button:Host a game", "Button:Settings", "Play:Play", "Tab:Classic", "Tab:Modern" }), "the first page has Play, Host a game, Settings, Modern and Classic");
            Is((string)client.Call("StartSummary")! == $"Modern, Best, borderless {desktop}", "a new player's line: " + client.Call("StartSummary"));
            client.PodReady();
            ShipTurn(client);
            client.Press(Keys.Enter);
            Is(client.View == "Main" && client.Model.Question == StartQuestion.None, "Enter plays at once, without a question");
            Is(client.Game.Window.IsBorderless && client.Size == (desktop.Width, desktop.Height), $"borderless at the monitor's size, {client.Size}");
            Is(device.IsFullScreen && !device.HardwareModeSwitch && Sdl.CoversDesktop(client.Game.Window.Handle), "SDL is asked for a full screen without a mode switch, so that no dock lies over the game");
            Is(Sdl.Hint("SDL_VIDEO_MINIMIZE_ON_FOCUS_LOSS") == "0", "it stays in sight when another program gets the keys");
            Is(client.Get<LauncherShip?>("_launcherShip") is null, "the ship's picture is freed");
            Is(File.ReadAllText(IntroPreferences.FilePath) == before && !File.Exists(UpscalingSettings.DefaultPath), "looking and Play change no settings");
        }
        using (var client = new Client(new() { Intro = true, PlayerName = "Pilot" })) Is(client.View == "Main" && client.Size == (1280, 720), $"a start that did not ask for it has the main menu in 1280x720, {client.View} {client.Size}");
        using (var client = new Client(new() { Intro = true, DefaultWindow = true, PlayerName = "Pilot" })) Is(client.View == "Main" && client.Game.Window.IsBorderless && client.Size == (desktop.Width, desktop.Height), "do not show again: straight to the menu, borderless");
        using (var client = new Client(new() { Intro = true, Borderless = true, WindowWidth = desktop.Width, WindowHeight = desktop.Height, PlayerName = "Pilot" }))
            Is(Sdl.CoversDesktop(client.Game.Window.Handle) && client.Size == (desktop.Width, desktop.Height), "--borderless as large as the monitor covers the desktop");
        using (var client = new Client(new() { Intro = true, Borderless = true, WindowWidth = 800, WindowHeight = desktop.Height, PlayerName = "Pilot" }))
            Is(!Sdl.FullScreen(client.Game.Window.Handle) && client.Game.Window.IsBorderless && client.Size == (800, desktop.Height), "--borderless for a recording is a frameless window as before");
        var both = new WindowChoice { Mode = WindowMode.Borderless, Width = desktop.Width, Height = desktop.Height };
        using (var client = new Client(Start(both))) Is(!client.Game.Window.IsBorderless && client.Size != (desktop.Width, desktop.Height), "the launcher is a plain window also after a borderless game");

        Client.FreshProfile();
        using (var client = new Client(Start()))
        {
            Walk(client);
            Host.Page(client);
            Normal(client);
            Windows(client, desktop);
        }
        var kept = Saved.Window;
        Is(kept is { Mode: WindowMode.Window, Width: 800, Height: 600 }, $"the chosen window is saved, not {kept}");
        using (var client = new Client(Start(kept)))
        {
            Is(((WindowChoice)client.Call("get_WantedWindow")!) == kept, "the next start offers the saved window");
            Controls.Launcher(client);
            Vr.Row(client);
            Advanced(client);
            Defaults(client, desktop);
            Controls.AfterDefaults(client);
            Vr.Off(client, "Back to default settings");
            Vr.Play(client);
            Controls.InTheMenu(client);
            Controls.InFlight(client);
        }
        kept = null;
        using (var client = new Client(Start(kept))) Vr.SafeSettings(client);
        using (var client = new Client(new() { Intro = true, StartWindow = true, DefaultWindow = true, PlayerName = "Pilot", VrAsked = true, VrSoftware = Vr.Found })) Vr.Asked(client);
        using (var client = new Client(Start(kept))) Vr.NotHere(client);
        // A benchmark result the player took over comes back at every start; a preset chosen after it stays.
        new BenchmarkPreferences { OfferHandled = true, Applied = new() { EffectsQuality = EffectsDetail.High, Bloom = true, HdTextures = true } }.Save();
        string Quality(Client client) { client.Model.Show(StartPage.Normal); return client.Row("Quality").Value!; }
        using (var client = new Client(Start(kept)))
        {
            client.Call("ApplyQuality", QualityPresets.Of(QualityPreset.Medium), Saved.OwnQuality);
            Is(Quality(client) == "Medium", "Medium after a benchmark");
        }
        using (var client = new Client(Start(kept)))
        {
            Is(Quality(client) == "Medium", "and still at the next start, not " + Quality(client));
            client.Call("ApplyQuality", new QualityState { HdLighting = true }, null);   // own again, for the safe settings
        }
        using (var client = new Client(Start(safe: true)))
        {
            Is(Saved.Window == WindowChoice.Safe && (WindowChoice)client.Call("get_WantedWindow")! is { Mode: WindowMode.Window }, "safe settings bring the plain window back");
            Is(Quality(client) == "Low" && QualityPresets.Which(QualityState.From(SavedGraphics, Saved.Visuals!.IsOn(VisualFlags.ShipFullDetailKey))) == QualityPreset.Low, "safe settings mean Low");
            Is(Saved.OwnQuality is not null, "the player's own mix is kept beside the safe settings");
        }
        MenuPages(desktop);
        Console.WriteLine($"LA1_PASS {_checks} checks");
    }

    /// <summary>The menus at the size of the window: nothing is cut off, and the pointer finds what is drawn under it.</summary>
    private static void MenuPages(ScreenSize desktop)
    {
        // Before the other client: two at once share the graphics library, and the first to close takes it away.
        Client.FreshProfile();
        using (var classic = Menus.At(1280, 720, classic: true))
        {
            int before = classic.Get<NativeSkyRenderer>("_nativeSky").LoadedTextureCount;
            classic.Call("LeaveMenuSky");
            Is(before > 0 && classic.Get<NativeSkyRenderer>("_nativeSky").LoadedTextureCount == 0, "the original's sky is given back too");
        }
        Client.FreshProfile();
        using var client = Menus.At(1280, 720, classic: false);
        Is(client.Game.Window.Title == "Allegiance", "the window is called Allegiance, not " + client.Game.Window.Title);
        client.Set("_quickPlayMouse", new MouseState());
        Menus.LookSwitch(client, Is);
        client.Get<VisualOptions>("_visuals").SetToggle(VisualFlags.MenuPictureKey, false);
        Menus.Sky(client);
        int Skies() => ((System.Collections.ICollection)typeof(Allegiance.ClientCore.MonoGame.Rendering.Sky.ProceduralSkyRenderer)
            .GetField("_skies", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client.Get<object>("_proceduralSky"))!).Count;
        Is(client.Get<ISkyRenderer?>("_menuSky") is not null && Skies() == 1, "there is a sky behind the menu");
        client.Get<VisualOptions>("_visuals").SetToggle(VisualFlags.MenuSkyKey, false);
        client.Frames(2);
        Is(client.Get<ISkyRenderer?>("_menuSky") is null, "and it is gone when switched off");
        Is(Skies() == 0, "nothing of it is kept");
        foreach (var (width, height, zoom) in new[] { (1024, 768, 1f), (1280, 720, 1f), (1920, 1080, 1f), (2560, 1440, 4 / 3f), (3840, 2160, 2f), (5120, 2160, 2f) })
        {
            client.Resize(new(width, height));
            Is(MathF.Abs((float)client.Call("get_PageZoom")! - zoom) < 0.001f, $"{width}x{height}: zoom {client.Call("get_PageZoom")}");
            foreach (string page in Menus.Pages)
            {
                Menus.Open(client, page);
                client.Frames(2);
                if (page.EndsWith("controls")) Controls.PageInside(client, width / zoom, height / zoom);
                var picture = client.Frame();
                bool cut = false;
                for (int x = 0; x < width; x++) cut |= Lit(picture[x]) || Lit(picture[(height - 1) * width + x]);
                for (int y = 0; y < height; y++) cut |= Lit(picture[y * width]) || Lit(picture[y * width + width - 1]);
                Is(!cut, $"{page} at {width}x{height}: nothing runs over the edge");
                Is(picture.Any(Lit), $"{page} at {width}x{height}: there is something");
                Menus.Close(client);
            }
            Hits(client, "main", width, height, zoom, IntroScreenModel.MainLayout(MathF.Ceiling(width / zoom), MathF.Ceiling(height / zoom), (IntroEntry[])client.Call("get_IntroEntries")!).Rows);
            // A click on a row opens what is written there.
            var rows = IntroScreenModel.MainLayout(MathF.Ceiling(width / zoom), MathF.Ceiling(height / zoom), (IntroEntry[])client.Call("get_IntroEntries")!).Rows;
            var credits = rows[Array.FindIndex((IntroEntry[])client.Call("get_IntroEntries")!, e => e.Command == IntroCommand.Credits)];
            client.Pointer(credits.CenterX * zoom, credits.CenterY * zoom, false); client.Pointer(credits.CenterX * zoom, credits.CenterY * zoom, true);
            Is(client.View == "Credits", $"{width}x{height}: a click on Credits opens it, not {client.View}");
            client.Pointer(0, 0, false);
            Menus.Close(client);
            // The options follow the pointer: over the place where the third line is lit when it is chosen, the third line is chosen.
            Menus.Open(client, "2-options");
            var menu = client.Get<OptionsMenuModel>("_optionsMenu");
            menu.Row0 = 0; var first = client.Frame();
            menu.Row0 = 2; var third = client.Frame();
            var lit = Enumerable.Range(0, height).Where(y => third[y * width + width / 2].G > first[y * width + width / 2].G + 20).ToList();
            menu.Row0 = 0;
            client.Pointer(width / 2f, lit[lit.Count / 2], false);
            Is(menu.Row0 == 2, $"{width}x{height}: the options choose the line under the pointer, not {menu.Row0}");
            client.Pointer(0, 0, false);
            Menus.Close(client);
        }

        static bool Lit(Color c) => c.R + c.G + c.B > 24;
    }

    /// <summary>With each of two rows chosen in turn: what changes in the picture lies in these rows and nowhere else.</summary>
    private static void Hits(Client client, string page, int width, int height, float zoom, IntroRect[] rows)
    {
        Color[] Over(int row) { client.Set("_introIndex", row); return client.Frame(); }
        foreach (var (a, b) in new[] { (3, 6), (8, rows.Length - 1) })
        {
            // The rows in the middle have nothing beside them that follows the selection.
            var one = Over(a); var two = Over(b);
            int inA = 0, inB = 0;
            for (int i = 0; i < one.Length; i++)
            {
                if (one[i] == two[i]) continue;
                float x = i % width / zoom, y = i / width / zoom;
                bool At(IntroRect r) => x >= r.X - 1 && x <= r.Right + 1 && y >= r.Y - 1 && y <= r.Bottom + r.Height * 0.4f;   // the letters hang a little lower than their bar
                if (At(rows[a])) inA++; else if (At(rows[b])) inB++;
                else Is(false, $"{page} at {width}x{height}: over rows {a} and {b} something changes at {x:F0},{y:F0}");
            }
            float area = rows[a].Width * rows[a].Height * zoom * zoom;
            Is(inA > area * 0.8f && inB > area * 0.8f, $"{page} at {width}x{height}: the bar is drawn where a click counts ({inA}, {inB} of {area:F0})");
        }
    }

    /// <summary>Everything on every page is reached by the arrow keys and by the pointer.</summary>
    private static void Walk(Client client)
    {
        void Page(string name)
        {
            var layout = client.Layout;
            foreach (var item in layout.Items) Is(layout.Items[layout.Hit(item.Place.CenterX, item.Place.CenterY)] == item, $"{name}: the pointer finds {item.Id}");
            var seen = new HashSet<string> { client.Model.Selected };
            var open = new Queue<string>(seen);
            while (open.TryDequeue(out string? from))
            {
                if (from.StartsWith("Section:")) continue;   // the arrows only move there; ENTER opens one
                foreach (var key in new[] { Keys.Down, Keys.Up, Keys.Left, Keys.Right })
                {
                    int at = layout.Items.ToList().FindIndex(i => i.Id == from);
                    if (layout.Items[at].Steps && key is Keys.Left or Keys.Right) continue;
                    int next = layout.Next(at, key == Keys.Left ? -1 : key == Keys.Right ? 1 : 0, key == Keys.Up ? -1 : key == Keys.Down ? 1 : 0);
                    if (seen.Add(layout.Items[next].Id)) open.Enqueue(layout.Items[next].Id);
                }
            }
            foreach (var item in client.Layout.Items.Where(i => i.Kind != ItemKind.Section)) Is(seen.Contains(item.Id), $"{name}: the keys reach {item.Id}, only {string.Join(", ", seen)}");
        }
        Page("first");
        client.Choose("Play:Play"); client.Press(Keys.Down); client.Press(Keys.Down); client.Press(Keys.Enter);
        Is(client.Model.Page == StartPage.Normal, "DOWN and ENTER open the settings, not " + client.Model.Page + " " + client.Model.Selected);
        Page("normal");
        client.Press(Keys.Tab);
        Is(client.Model.Page == StartPage.Controls, "TAB opens Controls");
        Page("controls");
        client.Press(Keys.Tab);
        Is(client.Model.Page == StartPage.Advanced, "TAB opens Advanced");
        client.Press(Keys.LeftShift, Keys.Tab);
        Is(client.Model.Page == StartPage.Controls, "Shift+TAB goes back");
        client.Press(Keys.Tab);
        for (int i = 0; i < LauncherSections.Names.Length; i++)
        {
            if (i == LauncherSections.More && client.Content.Sections.All(r => r.Label != "More")) continue;
            client.Click("Section:" + LauncherSections.Names[i]);
            Is(client.Model.Section == i, "a click opens " + LauncherSections.Names[i]);
            var rows = client.Content.Groups[0].Rows;
            Is(rows.Select(r => r.Label).Distinct().Count() == rows.Count, LauncherSections.Names[i] + " names nothing twice");
            client.Model.Selected = client.Layout.Items.First(item => ReferenceEquals(item.Row.Label, rows[0].Label) || item.Row.Label == rows[0].Label && item.Kind is not (ItemKind.Tab or ItemKind.Section)).Id;
            for (int line = 0; line < rows.Count; line++)   // the list follows the keys to its last line
            {
                Is(client.Item(client.Model.Selected).Row.Label == rows[line].Label, $"{LauncherSections.Names[i]}: DOWN reaches {rows[line].Label}, not {client.Model.Selected}");
                client.Press(Keys.Down);
            }
        }
        client.Press(Keys.Escape);
        Is(client.Model.Page == StartPage.First, "ESC goes back to the first page");
        Version(client);
        client.Pad(new() { Down = true }); client.Set("_iDown", false); client.Pad(new()); client.Pad(new() { Down = true }); client.Set("_iDown", false); client.Pad(new()); client.Pad(new() { Accept = true }); client.Set("_iEnter", false); client.Pad(new());
        Is(client.Model.Page == StartPage.Normal, "the pad opens the settings");
        client.Pad(new() { RightShoulder = true }); client.Pad(new());
        Is(client.Model.Page == StartPage.Controls, "the pad's shoulder buttons change the tab");
        client.Pad(new() { LeftShoulder = true }); client.Pad(new());
        Is(client.Model.Page == StartPage.Normal, "and back");
        client.Click("Button:Back");
        Is(client.Model.Page == StartPage.First, "Back goes back");
        client.Set("_quickPlayMouse", null);
    }

    /// <summary>What the options in the game say about a setting.</summary>
    private static string Options(Client client, OptionsMenuModel.Page page, string name)
        => OptionsMenuModel.At(page).Rows((OptionsMenuModel.OptionsState)client.Call("CurrentOptionsState")!).Single(r => r.Label.StartsWith(name)).Label;

    private static void Normal(Client client)
    {
        void Experience(string name) { client.Model.Show(StartPage.First); client.Choose("Tab:" + name); client.Press(Keys.Enter); client.Frames(2); }
        string Line() => (string)client.Call("StartSummary")!;
        Experience("Classic");
        Is(Line().StartsWith("Classic, Best, borderless"), "Classic: " + Line());
        Is(Options(client, OptionsMenuModel.Page.Root, "Look").StartsWith("Look: Original"), "the options say Original");
        Is(Saved.ClassicEffects && client.Get<HudSettings>("_hudSettings").Skin == "classic", "Classic brings its HUD and is saved");
        client.PodReady();
        ShipTurn(client);
        if ((bool)client.Call("get_HasShipLooks")!) client.Call("SwitchWholeLook");   // what Alt+L does; it needs a pack
        else Experience("Modern");
        client.Frames(2);
        Is(Line().StartsWith("Modern, Best, borderless") && Options(client, OptionsMenuModel.Page.Root, "Look").StartsWith("Look: New"), "Alt+L and the choice are the same switch: " + Line());

        // The old ships in the new look, from the panel: still one press to Classic and one back.
        client.Get<NativeShipRenderer>("_nativeShipRenderer").Look = ShipLook.Classic;
        Experience("Classic"); Is(Line().StartsWith("Classic"), "one press from a mixed look");
        Experience("Modern"); Is(Line().StartsWith("Modern, Best, borderless"), "and one back, not " + Line());

        client.Model.Show(StartPage.Normal);
        client.Choose("Stepper:Quality");
        foreach (var preset in new[] { QualityPreset.High, QualityPreset.Medium, QualityPreset.Low })
        {
            client.Press(Keys.Right);
            var now = QualityState.From(SavedGraphics, client.Get<VisualOptions>("_visuals").IsOn(VisualFlags.ShipFullDetailKey));
            Is(client.Row("Quality").Value == preset.ToString() && now == QualityPresets.Of(preset), $"{preset} is applied and saved");
            Is((Saved.Visuals ?? new()).IsOn(VisualFlags.ShipFullDetailKey) == now.FullShipDetail, $"{preset}: the ship detail is saved");
            Is(((List<string>)client.Call("GraphicsPanelRows")!).Contains($"Effects quality: {now.Effects}"), $"{preset}: the panel in the game shows the effects");
            Is(Line().StartsWith($"Modern, {preset}, borderless"), $"{preset} is the only thing the line says: {Line()}");
        }
        client.Press(Keys.Right);
        Is(client.Row("Quality").Value == "Best", "after Low comes Best");
        client.Call("ChangeGraphicsRow", 10, 1); client.Call("SaveGraphicsPanel");   // HD lighting, in the panel
        Is(client.Row("Quality").Value == "Your own" && Line().StartsWith("Modern, own settings, borderless"), "a changed setting makes the preset the player's own: " + Line());
        client.Press(Keys.Right);
        Is(client.Row("Quality").Value == "Best" && Saved.OwnQuality is { HdLighting: true }, "the own mix is kept");
        client.Press(Keys.Left);
        Is(client.Row("Quality").Value == "Your own" && SavedGraphics.HdPbr, "and comes back");
        client.Press(Keys.Right);

        foreach (int i in Enumerable.Range(0, 5))
        {
            string name = OptionsMenuModel.VolumeLabels[i];
            client.Choose("Slider:" + name); client.Press(Keys.Left); client.Press(Keys.Left);
            Is(Saved.Volumes[i] == 80 && Options(client, OptionsMenuModel.Page.Volumes, name) == name + ": 80 %", name + " is saved and shown by the options");
        }
        Is(Line().StartsWith("Modern, Best, own settings, borderless"), "other volumes are own settings: " + Line());
        var bar = LauncherLayout.Bar(client.Item("Slider:All sounds"));
        client.Pointer(bar.X + bar.Width / 2, bar.CenterY, false); client.Pointer(bar.X + bar.Width / 2, bar.CenterY, true);
        client.Pointer(bar.X + bar.Width / 4, bar.CenterY + 60, true); client.Pointer(bar.X, bar.CenterY, false);
        Is(Math.Abs(Saved.Volumes[0] - 25) <= 1, $"the bar follows the mouse, not {Saved.Volumes[0]}");
        client.Set("_quickPlayMouse", null);

        client.Choose("Slider:Mouse sensitivity"); client.Press(Keys.Right);
        Is(MathF.Abs(Saved.MouseSensitivity - MouseFlightController.DefaultMouseSensitivity - .05f) < .001f
            && client.Row("Mouse sensitivity").Value == MouseOptions.Percent(client.Get<MouseFlightController>("_mouseFlight").MouseSensitivity), "the mouse sensitivity is saved");
        client.Choose("Switch:Invert mouse up and down"); client.Press(Keys.Enter);
        Is(Saved.InvertMouseY && Options(client, OptionsMenuModel.Page.Game, "Flip Y") == "Flip Y: on", "the inverted mouse is saved and shown by the options");
        client.Choose("Stepper:Colours"); client.Press(Keys.Right);
        Is(Saved.LauncherTheme == "Light" && client.Row("Colours").Value == "Light", "the theme is saved");
        client.Press(Keys.Left);
        Is(Saved.LauncherTheme is null, "System leaves nothing in the file");
        client.Model.Show(StartPage.Advanced); client.Model.ShowSection(LauncherSections.Launcher);
        client.Choose("Switch:Show this window at every start"); client.Press(Keys.Right);
        Is(Saved.SkipStartWindow, "do not show again is saved");
    }

    /// <summary>The ship at every angle of its turn, as far as it is drawn.</summary>
    private static void ShipTurn(Client client)
    {
        var ship = client.Get<LauncherShip?>("_launcherShip")!;
        void Hold(string name, double value) => typeof(LauncherShip).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ship, value);
        float reach = 0, up = 0, down = 0;
        for (int angle = 0; angle < 360; angle += 4)
        {
            Hold("_turned", angle); Hold("_drawnAt", double.MinValue);
            client.Frames(1);
            var picture = ship.Picture!;
            var pixels = new Color[picture.Width * picture.Height];
            picture.GetData(pixels);
            float middle = (picture.Width - 1) / 2f;
            for (int i = 0; i < pixels.Length; i++)
                if (pixels[i].A > 8)
                {
                    reach = MathF.Max(reach, (MathF.Abs(i % picture.Width - middle) + .5f) / picture.Width);
                    float below = (i / picture.Width - middle) / picture.Width;
                    (up, down) = (MathF.Max(up, -below), MathF.Max(down, below));
                }
        }
        Console.WriteLine(FormattableString.Invariant($"ship: reach {reach:F3}, up {up:F3}, down {down:F3}"));
        Is(reach <= LauncherShip.Reach && up <= LauncherShip.ReachUp && down <= LauncherShip.ReachDown && reach > LauncherShip.Reach - .06f, FormattableString.Invariant($"the ship reaches {reach:F3} to the side, {up:F3} up, {down:F3} down; the layout counts with {LauncherShip.Reach}, {LauncherShip.ReachUp}, {LauncherShip.ReachDown}"));
    }

    /// <summary>The start window shows the version that a server is told, and nothing of it is cut off.</summary>
    private static void Version(Client client)
    {
        var paint = client.Get<LauncherPainter?>("_launcherPainter")!;
        string shown = client.Get<string?>("_startVersion")!;
        string told = (string)typeof(Game1).GetField("InstalledClientVersion", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        Is(shown.StartsWith(told == "0.0.0" ? "Development build" : "Version " + told), "the version a server is told: " + shown);
        foreach (string text in new[] { shown, ClientVersionText.Of("1.10.10", null, "1.10.11"), ClientVersionText.Of(null, "0123456789", null) })
            foreach (var (width, height) in new[] { (LauncherWindow.LeastWidth, LauncherWindow.LeastHeight), (1248, 640) })
                Is(LauncherLayout.Of(client.Content, width, height, 0).Version is var place && paint.Fit(paint.Text, text, place.Width) == text, $"{text} has room at {width}x{height}: {paint.Wide(paint.Text, text):F0} of {place.Width:F0}");
    }

    /// <summary>Borderless has the monitor's size only: plain text, and neither a click nor a key changes it.</summary>
    private static void SizeRow(Client client)
    {
        Version(client);
        var paint = client.Get<LauncherPainter?>("_launcherPainter")!;
        client.Set("_chosenWindow", null); client.Frames(1);
        var item = client.Item("Fixed:Resolution");
        Is(item.Row.Value!.EndsWith(" (your monitor)") && !item.Steps && item.Row.Detail!.Contains("Full screen or In a window"), "one size and what to do: " + item.Row.Value);
        Is(paint.Fit(paint.Text, item.Row.Value!, LauncherLayout.Control(item).Width) == item.Row.Value, "it is not cut off");
        Is(paint.Fit(paint.Text, item.Row.Detail!, client.Layout.Note.Width) == item.Row.Detail, "nor is the line below");
        client.Click(item.Id); client.Set("_quickPlayMouse", null); client.Press(Keys.Enter);
        Is(client.Get<WindowChoice?>("_chosenWindow") is null, "it stays");
        // The made-up monitor of the hidden screen has room for no second size; a real one has.
        var made = client.Get<IReadOnlyList<MonitorInfo>>("_monitors");
        client.Set("_monitors", new[] { new MonitorInfo("", 0, 0, new(5120, 2160), []) });
        client.Set("_chosenWindow", new WindowChoice { Mode = WindowMode.Window, Width = 1920, Height = 1080 });
        client.Choose("Stepper:Resolution"); client.Press(Keys.Right);
        Is(client.Get<WindowChoice?>("_chosenWindow") is { Width: 1920, Height: 1200 }, "a window has sizes to choose from");
        client.Set("_chosenWindow", null); client.Frames(1);
        Is(client.Item("Fixed:Resolution") is { Row.Value: "5120 x 2160 (your monitor)" } wide && paint.Fit(paint.Text, wide.Row.Value!, LauncherLayout.Control(wide).Width) == wide.Row.Value, "the owner's monitor is not cut off");
        client.Set("_monitors", made);
    }

    private static void Windows(Client client, ScreenSize desktop)
    {
        // A window is only kept once it was seen, and the page says so.
        client.Model.Show(StartPage.Normal);
        string Back() => client.Content.Back!.Detail!;
        Is(Back().EndsWith("everything is saved already"), "nothing is open: " + Back());
        SizeRow(client);
        client.Choose("Stepper:Show the game"); client.Press(Keys.Left);
        Is(client.Get<WindowChoice?>("_chosenWindow") is not null && Saved.Window is null && Back().Contains("saved when you press Play"), "a chosen window that is not saved yet is said: " + Back());
        client.Set("_chosenWindow", null);
        var device = client.Get<GraphicsDeviceManager>("_graphics");
        var launcher = client.Size;
        void Play(int width, int height, WindowMode mode)
        {
            client.Set("_chosenWindow", new WindowChoice { Mode = mode, Width = width, Height = height });
            client.Model.Show(StartPage.First); client.Press(Keys.Enter);
        }
        void Launcher(string why) => Is(!Sdl.FullScreen(client.Game.Window.Handle) && client.View == "Start" && client.Size == launcher && !device.IsFullScreen && !client.Game.Window.IsBorderless && client.Model.Question == StartQuestion.None && Saved.Window is null, $"{why}: the launcher is back, {client.Size}");
        foreach (var mode in new[] { WindowMode.Borderless, WindowMode.FullScreen })
        {
            Play(desktop.Width, desktop.Height, mode);
            Is(client.Model.Question == StartQuestion.KeepWindow && client.Size == (desktop.Width, desktop.Height) && device.IsFullScreen && Sdl.CoversDesktop(client.Game.Window.Handle)
                && client.Game.Window.IsBorderless == (mode == WindowMode.Borderless), $"{mode} fills the monitor and asks, {client.Size}");
            Is(Saved.Window is null, "nothing is saved before the answer");
            client.Press(Keys.Escape);
            Launcher("ESC after " + mode);
        }
        Play(desktop.Width, desktop.Height, WindowMode.FullScreen);
        client.Model.Ask(StartQuestion.KeepWindow, client.Get<double>("_nowSeconds") - StartWindowModel.KeepSeconds + 1);
        while (client.Model.Question != StartQuestion.None) client.Frames(1);
        Launcher("no answer");
        Play(desktop.Width, desktop.Height, WindowMode.FullScreen);
        client.Press(Keys.Left); client.Press(Keys.Enter);
        Is(client.View == "Main" && Saved.Window is { Mode: WindowMode.FullScreen }, "kept, saved and on to the menu");
        client.Call("OpenStartWindow", client.Get<object>("_introView")); client.Set("_launcherShown", true); client.Call("ShowLauncherWindow");
        client.Press(Keys.Enter);
        Is(client.View == "Main" && client.Model.Question == StartQuestion.None, "a kept window is not asked about again");
        client.Call("OpenStartWindow", client.Get<object>("_introView")); client.Call("ShowLauncherWindow");
        Play(800, 600, WindowMode.Window);
        Is(client.View == "Main" && client.Size == (800, 600), $"a plain window needs no question, {client.View} {client.Size}");
    }

    /// <summary>Every line of the advanced lists changes something its own text shows.</summary>
    private static void Advanced(Client client)
    {
        client.Model.Show(StartPage.Advanced);
        for (int part = 0; part < LauncherSections.Names.Length; part++)
        {
            if (part == LauncherSections.More && client.Content.Sections.All(r => r.Label != "More")) continue;
            client.Model.ShowSection(part);
            var labels = client.Content.Groups[0].Rows.Select(r => r.Label).ToArray();
            foreach (string label in labels)
            {
                string Text() => string.Join('|', client.Content.Groups[0].Rows.Select(r => r.Label + r.Value));
                string old = Text();
                var paint = client.Get<LauncherPainter?>("_launcherPainter")!;
                var values = new HashSet<string>();
                void Fits()
                {
                    var row = client.Content.Groups[0].Rows.FirstOrDefault(r => r.Label == label);
                    if (row?.Value is not { } value || row.On is not null || !values.Add(value)) return;
                    Is(paint.Fit(paint.Text, value, 162) == value, $"'{label}' says '{value}', which is cut off");
                    Is(value.Length > 1 || char.IsDigit(value[0]), $"'{label}' says '{value}'");
                    if (Environment.GetEnvironmentVariable("LA1_LIST") is not null) Console.WriteLine($"LIST {label}: {value} | {row.Detail}");
                }
                Fits();
                for (int i = 0; i < 6; i++) { client.Content.Groups[0].Rows.FirstOrDefault(r => r.Label == label)?.Change(1); Fits(); }
                old = Text();
                void Step(int direction) { client.Content.Groups[0].Rows.FirstOrDefault(r => r.Label == label)?.Change(direction); client.Frames(2); }   // the HUD style is shown a frame later
                Step(1);
                if (old == Text()) { Step(-1); Is(old != Text(), $"'{label}' changes"); }
            }
        }
        Is(client.View == "Start", "no line leaves the start window");
    }

    /// <summary>After every line was changed: all of it comes back, and what belongs to the player stays.</summary>
    private static void Defaults(Client client, ScreenSize desktop)
    {
        var mine = Saved;
        (mine.Pilot, mine.Server, mine.RecordingLimitMb, mine.LookPacks) = ("Somebody", "example.org", 250, ["pack"]);
        mine.Save();
        client.Set("_optionsPrefsLoaded", false); client.Call("EnsureOptionsPrefs", (string?)null);
        client.Model.Show(StartPage.Normal);
        client.Click("Button:Back to default settings");
        Is(client.Model.Question == StartQuestion.Defaults, "it asks first");
        string before = File.ReadAllText(IntroPreferences.FilePath);
        client.Set("_quickPlayMouse", null);
        client.Press(Keys.Enter);
        Is(client.Model.Question == StartQuestion.None && File.ReadAllText(IntroPreferences.FilePath) == before, "the careful answer is the first one");
        client.Choose("Button:Back to default settings"); client.Press(Keys.Enter); client.Press(Keys.Left); client.Press(Keys.Enter);
        client.Frames(3);
        Is((string)client.Call("StartSummary")! == $"Modern, Best, borderless {desktop}", "everything is as it came: " + client.Call("StartSummary"));
        Is(Saved is { Pilot: "Somebody", Server: "example.org", RecordingLimitMb: 250, LookPacks: ["pack"], Window: null, SkipStartWindow: false, LauncherTheme: null }, "what is the player's own stays");
        Is(Saved.RecordMatches == mine.RecordMatches, "recording stays as it was");
        // The live game and the files say the same as a new player's.
        var fresh = new IntroPreferences();
        Is(client.Get<MouseFlightController>("_mouseFlight").MouseSensitivity == fresh.MouseSensitivity && Saved.Volumes == fresh.Volumes, "mouse and volumes");
        foreach (var flag in VisualFlags.Definitions)
            Is(VisualOptions.DescribeValue(flag, client.Get<VisualOptions>("_visuals")) == VisualOptions.DescribeValue(flag, new()) || flag.Kind == VisualFlagKind.Range && client.Get<VisualOptions>("_visuals").Value(flag.Key) == flag.DefaultValue, flag.Key + " is the default");
        Is(client.Get<HudSettings>("_hudSettings").Skin == "modern" && !SettingsReset.HasOwn(Saved, HudSettings.Load(HudSettings.DefaultPath, true), SavedGraphics), "the files hold the defaults");
        var panel = (List<string>)client.Call("GraphicsPanelRows")!;
        Is(panel.Contains("Effects quality: Medium") && panel.Contains("HUD size: 100 %") | panel.Any(l => l.StartsWith("HUD size: 100")), "the panel in the game shows them: " + string.Join(" | ", panel));
    }
}
