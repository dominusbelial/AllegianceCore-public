// LA1 — the start window in the real client, hidden and silent. Never touches a real profile.
//
//   la1-start-proof check
//       Walks every row by keys, pointer and pad; each change has to show in the game's own options and in the files; the question after a
//       new window; the saved window at the next start; safe settings. Run by LA1StartWindowTests.
//   la1-start-proof pictures OUT_DIR WIDTHxHEIGHT[,WIDTHxHEIGHT]
//       Both tabs, the question and the Classic side.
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
        case ["pictures", var output, var sizes]:
            Directory.CreateDirectory(output);
            foreach (string size in sizes.Split(',')) Pictures(output, size);
            break;
        default: throw new ArgumentException("see the header of Program.cs");
    }
    return 0;
}
catch (Exception e) { Console.Error.WriteLine(e); return 1; }
finally { Directory.Delete(work, true); }

static void Pictures(string output, string size)
{
    int[] at = size.Split('x').Select(int.Parse).ToArray();
    Client.FreshProfile();
    using var client = new Client(new() { Intro = true, StartWindow = true, WindowWidth = at[0], WindowHeight = at[1], PlayerName = "Pilot" });
    // More than one monitor, so that its row is there.
    client.Set("_monitors", new MonitorInfo[] { new("Main monitor", 0, 0, new(5120, 2160), [new(1920, 1080), new(5120, 2160)]), new("Second monitor", 5120, 0, new(1920, 1080), [new(1920, 1080)]) });
    void Shot(string name)
    {
        client.Frames(3);
        var pixels = new Color[at[0] * at[1]];
        // The hidden screen driver keeps its first, small surface: draw the same frame into a texture of the full size.
        var device = client.Game.GraphicsDevice;
        using var target = new RenderTarget2D(device, at[0], at[1], false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);
        device.SetRenderTarget(target);
        device.Clear(Color.Black);
        client.Call("DrawMenuPicture"); client.Call("DrawIntro");
        device.SetRenderTarget(null);
        target.GetData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        File.WriteAllBytes(Path.Combine(output, $"{name}-{size}.png"), CapturePngSaver.Encode(pixels, at[0], at[1]));
    }
    Shot("1-normal");
    client.Choose("Quality"); client.Press(Keys.Right); client.Choose("Window"); client.Press(Keys.Right);
    Shot("2-changed");
    client.Press(Keys.Tab);
    Shot("3-advanced");
    client.Press(Keys.Right);
    Shot("4-graphics");
    client.Press(Keys.Up);
    Shot("7-graphics-end");
    client.Press(Keys.Escape); client.Choose("Experience"); client.Press(Keys.Right);
    Shot("5-classic");
    client.Model.Ask(WindowChoice.Default, true, client.Get<double>("_nowSeconds"));
    Shot("6-question");
}

/// <summary>The real game, one frame at a time.</summary>
internal sealed class Client : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    public Game1 Game { get; }

    public static void FreshProfile()
    {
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
    public List<StartRow> Rows => (List<StartRow>)Call("StartRows")!;
    public StartRow Row(string label) => Rows.Single(r => r.Label == label);
    public (int, int) Size => (Game.GraphicsDevice.PresentationParameters.BackBufferWidth, Game.GraphicsDevice.PresentationParameters.BackBufferHeight);

    public void Frames(int count) { for (int i = 0; i < count; i++) Game.RunOneFrame(); }

    /// <summary>As many frames as the game needs to have read the keys: it updates at a fixed rate.</summary>
    private void Until(Func<bool> done)
    {
        for (int i = 0; i < 600; i++) { Game.RunOneFrame(); if (done()) return; }
        throw new TimeoutException("the client did not get there");
    }

    private void Updated() { double from = Get<double>("_nowSeconds"); Until(() => Get<double>("_nowSeconds") > from + 0.02); }

    public void Press(Keys key)
    {
        Set("_introProofKeys", new[] { key }); Updated();
        Set("_introProofKeys", Array.Empty<Keys>()); Updated();
    }

    /// <summary>With the DOWN key, as a player.</summary>
    public void Choose(string label)
    {
        for (int i = 0; i < 100; i++)
        {
            var rows = Rows;
            if (rows[Math.Min(Model.Selected, rows.Count - 1)].Label == label) return;
            Press(Keys.Down);
        }
        throw new InvalidOperationException("no row " + label);
    }

    public void Pointer(float x, float y, bool down)
    {
        Set("_quickPlayMouse", new MouseState((int)x, (int)y, 0, down ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));
        Updated();
    }

    public void Pad(Game1.PadNav pad) => Call("UpdateStartWindow", new KeyboardState(), pad.Up, pad.Down, pad.Accept, pad.Back, false, pad);

    public void Dispose() { Set("_quickPlayMouse", null); Game.Dispose(); }
}

internal static class Check
{
    private static int _checks;
    private static void Is(bool good, string what) { _checks++; if (!good) throw new InvalidOperationException("LA1: " + what); }
    private static IntroPreferences Saved => IntroPreferences.Load();
    private static UpscalingSettings SavedGraphics => UpscalingSettings.Load(UpscalingSettings.DefaultPath);

    private static Game1.LaunchOptions Start(WindowChoice? window = null, bool safe = false) => new() { Intro = true, StartWindow = true, PlayerName = "Pilot", Window = window, SafeSettings = safe };

    public static void Run(string work)
    {
        Client.FreshProfile();
        string before = File.ReadAllText(IntroPreferences.FilePath);
        using (var client = new Client(Start()))
        {
            Is(client.View == "Start", "the start window comes first, not " + client.View);
            Is(client.Row("Experience").Value!.StartsWith("Modern") && client.Row("Quality").Value == "Best", "a new player has Modern and Best");
            Is(client.Get<HudSettings>("_hudSettings").Skin == "modern", "and the Modern HUD");
            client.Press(Keys.Enter);
            Is(client.View == "Main", "Play leads to the main menu");
            Is(File.ReadAllText(IntroPreferences.FilePath) == before && !File.Exists(UpscalingSettings.DefaultPath), "looking and Play change no settings");
        }
        using (var client = new Client(new() { Intro = true, PlayerName = "Pilot" })) Is(client.View == "Main", "a start that did not ask for it goes to the main menu");

        Client.FreshProfile();
        using (var client = new Client(Start()))
        {
            Walk(client);
            Normal(client);
            Windows(client);
        }
        var kept = Saved.Window;
        Is(kept is { Mode: WindowMode.Window, Width: 1024, Height: 768 }, $"the kept window is saved, not {kept}");
        using (var client = new Client(Start(kept)))
        {
            Is(client.Size == (1024, 768), $"the next start has the kept window, not {client.Size}");
            Advanced(client);
        }
        // A benchmark result the player took over comes back at every start; a preset chosen after it stays.
        new BenchmarkPreferences { OfferHandled = true, Applied = new() { EffectsQuality = EffectsDetail.High, Bloom = true, HdTextures = true } }.Save();
        using (var client = new Client(Start(kept)))
        {
            client.Call("ApplyQuality", QualityPresets.Of(QualityPreset.Medium), Saved.OwnQuality);
            Is(client.Row("Quality").Value == "Medium", "Medium after a benchmark");
        }
        using (var client = new Client(Start(kept)))
        {
            Is(client.Row("Quality").Value == "Medium", "and still at the next start, not " + client.Row("Quality").Value);
            client.Call("ApplyQuality", new QualityState { HdLighting = true }, null);   // own again, for the safe settings
        }
        using (var client = new Client(Start(safe: true)))
        {
            Is(client.Size == (1280, 720) && Saved.Window is null, "safe settings bring the plain window back");
            Is(client.Row("Quality").Value == "Low" && QualityPresets.Which(QualityState.From(SavedGraphics, Saved.Visuals!.IsOn(VisualFlags.ShipFullDetailKey))) == QualityPreset.Low, "safe settings mean Low");
            Is(Saved.OwnQuality is not null, "the player's own mix is kept beside the safe settings");
        }
        Console.WriteLine($"LA1_PASS {_checks} checks");
    }

    /// <summary>Every row of every list is reached by the keys, the pointer and the pad.</summary>
    private static void Walk(Client client)
    {
        var lists = new[] { StartWindowModel.Section.Pictures, StartWindowModel.Section.Graphics, StartWindowModel.Section.Sound, StartWindowModel.Section.Game };
        void List(string name)
        {
            int count = client.Rows.Count;
            for (int i = 0; i < count; i++)
            {
                Is(client.Model.Selected == i, $"{name}: DOWN reaches row {i}");
                var (w, h) = client.Size;
                float scale = StartWindowModel.Scale(w, h);
                var (first, shown) = client.Model.Window(count, h / scale);
                Is(i >= first && i < first + shown, $"{name}: row {i} is in the picture");
                var place = StartWindowModel.RowPlace(i - first, w / scale);
                Is(StartWindowModel.RowPlace(shown - 1, w / scale).Bottom <= h / scale - 88, $"{name}: the rows end above the text below them");
                Is(client.Model.Hit(place.X + 40, place.CenterY, count, w / scale, h / scale) == i, $"{name}: the pointer finds row {i}");
                client.Press(Keys.Down);
            }
            Is(client.Model.Selected == 0, $"{name}: DOWN goes round");
            for (int i = 0; i < count; i++)
            {
                Is(client.Model.Selected == i, $"{name}: the pad reaches row {i}");
                client.Pad(new() { Down = true }); client.Set("_iDown", false); client.Pad(new());
            }
        }
        List("Normal");
        client.Press(Keys.Tab);
        foreach (var part in lists)
        {
            Is(client.Model.Tab == StartWindowModel.Page.Advanced && client.Model.Part == part, "the advanced list is " + part);
            List(part.ToString());
            client.Press(Keys.Right);
        }
        client.Press(Keys.Escape);
        Is(client.Model.Tab == StartWindowModel.Page.Normal, "ESC goes back to the normal tab");
        client.Pad(new() { RightShoulder = true }); client.Pad(new());
        Is(client.Model.Tab == StartWindowModel.Page.Advanced, "the pad's shoulder buttons change the tab");
        var tab = StartWindowModel.TabPlace(0, 1280);
        client.Pointer(tab.CenterX, tab.CenterY, false); client.Pointer(tab.CenterX, tab.CenterY, true); client.Pointer(tab.CenterX, tab.CenterY, false);
        Is(client.Model.Tab == StartWindowModel.Page.Normal, "a click opens a tab");
        client.Set("_quickPlayMouse", null);
    }

    /// <summary>What the options in the game say about a setting.</summary>
    private static string Options(Client client, OptionsMenuModel.Page page, string name)
        => OptionsMenuModel.At(page).Rows((OptionsMenuModel.OptionsState)client.Call("CurrentOptionsState")!).Single(r => r.Label.StartsWith(name)).Label;

    private static void Normal(Client client)
    {
        client.Choose("Experience"); client.Press(Keys.Right);
        Is(client.Row("Experience").Value == "Classic", "Experience changes to Classic, not " + client.Row("Experience").Value);
        Is(Options(client, OptionsMenuModel.Page.Root, "Look").StartsWith("Look: Original"), "the options say Original");
        Is(Saved.ClassicEffects && client.Get<HudSettings>("_hudSettings").Skin == "classic", "Classic brings its HUD and is saved");
        if ((bool)client.Call("get_HasShipLooks")!) client.Call("SwitchWholeLook");   // what Alt+L does; it needs a pack
        else client.Press(Keys.Right);
        client.Frames(2);
        Is(client.Row("Experience").Value == "Modern" && Options(client, OptionsMenuModel.Page.Root, "Look").StartsWith("Look: New"), "Alt+L and the row are the same switch");

        // The old ships in the new look, from the panel: still one press to Classic and one back.
        client.Get<NativeShipRenderer>("_nativeShipRenderer").Look = ShipLook.Classic;
        client.Press(Keys.Right); Is(client.Row("Experience").Value!.StartsWith("Classic"), "one press from a mixed look");
        client.Press(Keys.Right); Is(client.Row("Experience").Value == "Modern", "and one back, not " + client.Row("Experience").Value);

        client.Choose("Quality");
        foreach (var preset in new[] { QualityPreset.High, QualityPreset.Medium, QualityPreset.Low })
        {
            client.Press(Keys.Right);
            var now = QualityState.From(SavedGraphics, client.Get<VisualOptions>("_visuals").IsOn(VisualFlags.ShipFullDetailKey));
            Is(client.Row("Quality").Value == preset.ToString() && now == QualityPresets.Of(preset), $"{preset} is applied and saved");
            Is((Saved.Visuals ?? new()).IsOn(VisualFlags.ShipFullDetailKey) == now.FullShipDetail, $"{preset}: the ship detail is saved");
            Is(((List<string>)client.Call("GraphicsPanelRows")!).Contains($"Effects quality: {now.Effects}"), $"{preset}: the panel in the game shows the effects");
            Is(client.Row("Experience").Value == "Modern", $"{preset} does not touch the experience");
        }
        client.Press(Keys.Right);
        Is(client.Row("Quality").Value == "Best", "after Low comes Best");
        client.Call("ChangeGraphicsRow", 10, 1); client.Call("SaveGraphicsPanel");   // HD lighting, in the panel
        Is(client.Row("Quality").Value == "Your own", "a changed setting makes the preset the player's own");
        client.Press(Keys.Right);
        Is(client.Row("Quality").Value == "Best" && Saved.OwnQuality is { HdLighting: true }, "the own mix is kept");
        client.Press(Keys.Left);
        Is(client.Row("Quality").Value == "Your own" && SavedGraphics.HdPbr, "and comes back");

        foreach (int i in Enumerable.Range(0, 5))
        {
            string name = OptionsMenuModel.VolumeLabels[i];
            client.Choose(name); client.Press(Keys.Left); client.Press(Keys.Left);
            Is(Saved.Volumes[i] == 80 && Options(client, OptionsMenuModel.Page.Volumes, name) == name + ": 80 %", name + " is saved and shown by the options");
        }
        var rows = client.Rows;
        int all = rows.FindIndex(r => r.Label == "All sounds");
        var bar = StartWindowModel.Bar(all - client.Model.First, 1280);
        client.Pointer(bar.X + bar.Width / 2, bar.CenterY, false); client.Pointer(bar.X + bar.Width / 2, bar.CenterY, true);
        client.Pointer(bar.X + bar.Width / 4, bar.CenterY + 60, true); client.Pointer(bar.X, bar.CenterY, false);
        Is(Saved.Volumes[0] == 25, $"the bar follows the mouse, not {Saved.Volumes[0]}");
        client.Set("_quickPlayMouse", null);

        client.Choose("Mouse sensitivity"); client.Press(Keys.Right);
        Is(MathF.Abs(Saved.MouseSensitivity - MouseFlightController.DefaultMouseSensitivity - .05f) < .001f
            && client.Row("Mouse sensitivity").Value == MouseOptions.Percent(client.Get<MouseFlightController>("_mouseFlight").MouseSensitivity), "the mouse sensitivity is saved");
        client.Choose("Invert mouse up and down"); client.Press(Keys.Enter);
        Is(Saved.InvertMouseY && Options(client, OptionsMenuModel.Page.Game, "Flip Y") == "Flip Y: on", "the inverted mouse is saved and shown by the options");
        client.Choose("Do not show this window again"); client.Press(Keys.Right);
        Is(Saved.SkipStartWindow, "do not show again is saved");
    }

    private static void Windows(Client client)
    {
        void Want(int width, int height, WindowMode mode = WindowMode.Window) => client.Set("_wantedWindow", new WindowChoice { Mode = mode, Width = width, Height = height });
        Want(1000, 700);
        client.Choose("Try this window"); client.Press(Keys.Enter);
        Is(client.Model.Asking && client.Size == (1000, 700), $"the new window is there and the question is asked, {client.Size}");
        Is(Saved.Window is null, "nothing is saved before the answer");
        client.Model.Ask(client.Model.Before!, false, client.Get<double>("_nowSeconds") - StartWindowModel.KeepSeconds + 1);
        while (client.Model.Asking) client.Frames(1);
        Is(client.Size == (1280, 720) && client.View == "Start" && Saved.Window is null, $"without an answer the old window comes back, {client.Size}");
        Want(1000, 700);
        client.Choose("Try this window"); client.Press(Keys.Enter); client.Press(Keys.Escape);
        Is(client.Size == (1280, 720) && !client.Model.Asking, "ESC goes back, too");
        foreach (var mode in new[] { WindowMode.Borderless, WindowMode.FullScreen })
        {
            var desktop = Monitors.Read()[0].Desktop;
            Want(desktop.Width, desktop.Height, mode);
            client.Choose("Try this window"); client.Press(Keys.Enter);
            var device = client.Get<GraphicsDeviceManager>("_graphics");
            Is(client.Size == (desktop.Width, desktop.Height) && device.IsFullScreen == (mode == WindowMode.FullScreen) && client.Game.Window.IsBorderless == (mode == WindowMode.Borderless), $"{mode} fills the monitor, {client.Size}");
            client.Press(Keys.Escape);
            Is(client.Size == (1280, 720) && !device.IsFullScreen && !client.Game.Window.IsBorderless, $"back from {mode}, {client.Size}");
        }
        Want(1024, 768);
        client.Choose("Play"); client.Press(Keys.Enter);
        Is(client.Model.Asking && client.View == "Start", "Play asks about a new window first");
        client.Choose("Keep this window"); client.Press(Keys.Enter);
        Is(client.View == "Main", "and goes on when it is kept");
    }

    /// <summary>Every line of the advanced lists changes something its own text shows.</summary>
    private static void Advanced(Client client)
    {
        client.Press(Keys.Tab);
        string[] silent = ["Mute (no directory chat yet)", "Music Volume Up", "Music Volume Down"];   // their text never says a value
        for (int part = 0; part < 4; part++)
        {
            int count = client.Rows.Count;
            for (int i = 1; i < count && i < client.Rows.Count; i++)
            {
                var row = client.Rows[i];
                string Text() => string.Join('|', client.Rows.Select(r => r.Label + r.Value));
                string old = Text();
                void Step(int direction) { row.Change(direction); client.Frames(2); }   // the HUD style is shown a frame later
                Step(1);
                if (old == Text() && !silent.Contains(row.Label)) { Step(-1); Is(old != Text(), $"'{row.Label}: {row.Value}' changes"); }
            }
            client.Choose("Show"); client.Press(Keys.Right);
        }
        Is(client.View == "Start", "no line leaves the start window");
    }
}
