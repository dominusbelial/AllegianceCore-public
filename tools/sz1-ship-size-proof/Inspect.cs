using System.Diagnostics;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

/// <summary>The hull inspector as a player opens it, with the grey box of the hull's length that its overlay draws. The box
/// always used the right camera, so a ship at the right distance and size reaches the box and no further.</summary>
static class Inspect
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    public static int Run(string output, (int W, int H) size, string models)
    {
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(output);
        string content = Path.GetFullPath("src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content");
        string local = Path.Combine(AppContext.BaseDirectory, "Content");
        if (!Directory.Exists(local)) Directory.CreateSymbolicLink(local, content);
        using var game = new Game1(new Game1.LaunchOptions { Inspect = true, WindowWidth = size.W, WindowHeight = size.H });
        game.Content.RootDirectory = content;
        game.RunOneFrame();
        void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
        T Get<T>(string name) => (T)typeof(Game1).GetField(name, Hidden)!.GetValue(game)!;
        foreach (string model in models.Split(','))
        {
            var all = Get<List<InspectorHullCatalog.InspectorHull>>("_inspectHulls").Where(h => !h.IsDrone).ToList();
            Set("_inspectIndex", all.FindIndex(h => string.Equals(h.ModelName, model, StringComparison.OrdinalIgnoreCase)));
            typeof(Game1).GetMethod("SelectInspectHull", Hidden)!.Invoke(game, [true]);
            var orbit = Get<InspectorOrbitCamera>("_inspectOrbit");
            orbit.Yaw = .75f; orbit.Pitch = .3f;
            Set("_inspectWireframe", true);
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < 1.5) game.RunOneFrame();
            Shot.Save(game, Path.Combine(output, $"inspect-{model}.png"));
            Console.WriteLine($"[sz1] inspector {model}: eye {orbit.Distance:0.0} from the ship");
        }
        Console.WriteLine("SZ1_INSPECT_DONE");
        return 0;
    }
}
