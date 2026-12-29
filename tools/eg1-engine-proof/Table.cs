using System.Globalization;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;

/// <summary><c>table</c> — the opening of every engine on every hull of the core, classic and remodelled: how far it is from native's
/// "thrust" frame, and its radius by the old measure (<see cref="EngineNozzles"/>) and the new one (<see cref="EngineSockets"/>).</summary>
static class Table
{
    public static int Run(string[] args)
    {
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        string? pack = args.Length > 1 ? args[1] : Environment.GetEnvironmentVariable(ExternalPaths.RemodelPackEnvVar);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        Console.WriteLine("model          look      engine  glow behind  beside   old radius  new radius  oval  slant  kind");
        int files = 0; double worst = 0;
        foreach (string model in core.HullTypes.Values.Select(h => h.ModelName.Trim().ToLowerInvariant()).Distinct().Order())
        {
            string file = Path.Combine(art, model + ".mdl"), remodel = pack is null ? "" : Path.Combine(pack, model + ".mdl");
            if (!File.Exists(file)) continue;
            var native = MdlFile.Parse(File.ReadAllBytes(file));
            if (!native.Frames.Any(NativeFrameAnchors.IsThrust)) continue;
            var classic = Show(model, "classic", native, native, null);
            if (File.Exists(remodel)) Show(model, "remodel", MdlFile.Parse(File.ReadAllBytes(remodel)), native, classic);
        }
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[eg1] {files} models, slowest {worst:0} ms"));
        return 0;

        IReadOnlyList<EngineSocket> Show(string model, string look, MdlFile drawn, MdlFile native, IReadOnlyList<EngineSocket>? classic)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var sockets = EngineSockets.Measure(drawn.Meshes, native.Frames, classic);
            files++; worst = Math.Max(worst, watch.Elapsed.TotalMilliseconds);
            var old = EngineNozzles.Measure(drawn.Meshes, native.Frames);
            var frames = native.Frames.Where(NativeFrameAnchors.IsThrust).ToList();
            foreach (var s in sockets)
            {
                int i = frames.FindIndex(f => f.Position[0] == s.Frame.X && f.Position[1] == s.Frame.Y && f.Position[2] == s.Frame.Z);
                float x = s.Centre.X - s.Frame.X, y = s.Centre.Y - s.Frame.Y;
                float slant = MathF.Sqrt(s.AxisA.Z * s.AxisA.Z + s.AxisB.Z * s.AxisB.Z) / s.Radius;
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{model,-14} {look,-8} {i,6} {s.Centre.Z - s.Frame.Z,12:0.00} {MathF.Sqrt(x * x + y * y),7:0.00} {old[i].Radius,12:0.00} {s.Radius,11:0.00} {EngineSocket.Across(s.AxisA) / EngineSocket.Across(s.AxisB),5:0.0} {slant,6:0.00}  {s.Kind}"));
            }
            return sockets;
        }
    }
}
