// MA-020, MA-022 — the real client, docked at a real server in the same process.
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Capture;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

internal sealed class HangarClient : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    public readonly Allegiance.Server.Server Server;
    public readonly Game1 Game;
    private readonly int[] _window;
    private readonly string _hud;

    public HangarClient(string work, int[] window, string hud, int civ = 1, bool ready = true, string? visuals = null)
    {
        (_window, _hud) = (window, hud);
        foreach (string name in new[] { "GRAPHICS", "HUD" }) Environment.SetEnvironmentVariable($"ALLEGIANCE_{name}_SETTINGS", Path.Combine(work, name + ".json"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_KEYMAP", Path.Combine(work, "keymap.json"));
        Server = new Allegiance.Server.Server { SpawnInitialMinersAtBoot = false };
        Server.Boot(new Allegiance.Server.ServerConfig
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, SideSelectAutoSeatSeconds = 30,
            Games = [new() { Name = "Hangar", Map = "XXV_simple.igc", Teams = 2, CivIds = [civ, 3], SideNames = ["Alpha", "Bravo"], MaxTeamImbalance = 0x7fff }],
        });
        Server.Missions[0].Stage = MissionStage.Started;
        string content = Path.Combine(work, "Content");
        if (!Directory.Exists(content)) Program.CopyContent(content);
        Game = new Game1(new Game1.LaunchOptions
        {
            PlayerName = "Pilot", DirectHost = "127.0.0.1", DirectPort = Server.BoundPort, WindowWidth = window[0], WindowHeight = window[1], VisualsOverride = visuals,
            AutoProof = new Allegiance.ClientCore.MonoGame.LiveProof.AutoProofPlan { AutoSide = 0, AutoReady = ready },
        });
        Game.Content.RootDirectory = content;
    }

    public T Field<T>(string name) => (T)(typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name)).GetValue(Game)!;
    public void Set(string name, object? value) => (typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name)).SetValue(Game, value);
    public object? Call(string name, params object?[] args) => (typeof(Game1).GetMethod(name, Hidden) ?? throw new MissingMethodException(name)).Invoke(Game, args);

    public void Until(Func<bool> done, double seconds)
    {
        for (var clock = Stopwatch.StartNew(); !done();)
        {
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException("hangar");
            Server.TickSim(); Game.RunOneFrame(); Thread.Sleep(5);
        }
    }

    /// <summary>Dock, choose the HUD, open the loadout screen as F4 does, and let everything load.</summary>
    public void OpenLoadout()
    {
        Until(() => Field<bool>("_dockedActive"), 40);
        var skins = Field<HudSkinSwitcher>("_hudSkins");
        skins.Request(_hud); skins.ApplyPending();
        Set("_hangarOnly", false);
        var clock = Stopwatch.StartNew();
        Until(() => clock.Elapsed.TotalSeconds > 3, 20);
        Game.IsFixedTimeStep = false;
    }

    /// <summary>The loadout screen alone, drawn again with the ship at a fixed angle: the same picture on every run.</summary>
    public Color[] Still(float spin)
    {
        Set("_hullPreviewSpin", spin);
        Game.GraphicsDevice.Clear(Color.Black);
        Call("DrawLoadoutV2", new GameTime(), Field<ShopModel>("_shopModel"));
        var pixels = new Color[_window[0] * _window[1]];
        Game.GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return pixels;
    }

    public void Save(Color[] pixels, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file + ".png", CapturePngSaver.Encode(pixels, _window[0], _window[1]));
        using var picture = new Microsoft.Xna.Framework.Graphics.Texture2D(Game.GraphicsDevice, _window[0], _window[1]);
        picture.SetData(pixels);
        using var jpeg = File.Create(file + ".jpg");
        picture.SaveAsJpeg(jpeg, _window[0], _window[1]);
    }

    public static string Hash(Color[] pixels) => Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))[..16];

    /// <summary>One client frame and its time. The server runs before it, outside the time.</summary>
    public double Frame()
    {
        Server.TickSim();
        long start = Stopwatch.GetTimestamp();
        Game.RunOneFrame();
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    public static string Times(IEnumerable<double> frames)
    {
        double[] ms = [.. frames.Order()];
        return $"median {ms[ms.Length / 2]:F2} ms, fastest tenth {ms[ms.Length / 10]:F2} ms, worst {ms[^1]:F1} ms ({ms.Length} frames)";
    }

    public void Dispose() => Game.Dispose();   // the server ends with the process
}

/// <summary>Uses nothing that MA-022 added, so it can be built against the code before it.</summary>
internal static class Still
{
    public static void Run(string work, string output, string size, string hud)
    {
        using var client = new HangarClient(work, [.. size.Split('x').Select(int.Parse)], hud);
        client.OpenLoadout();
        var pixels = client.Still(.8f);
        client.Save(pixels, Path.Combine(output, $"still-{size}-{hud}"));
        for (int i = 0; i < 30; i++) client.Frame();
        Console.WriteLine($"MA022_STILL {size} {hud} picture {HangarClient.Hash(pixels)} closed: {HangarClient.Times(Enumerable.Range(0, 400).Select(_ => client.Frame()).ToArray())}");
    }
}
