// SS1 — station damage smoke through the real Game1 frame loop, on a fixed replay clock.
//
//   ss1-station-smoke-proof capture HULL_PERCENT OUT_DIR [TIER] [HUD] [DISTANCE]
//       Places one native Shipyard station (station type 3, ss18.mdl, radius 540 from
//       PCore001) in front of the own ship, drives its hull through STATIONS_UPDATE to
//       HULL_PERCENT, lets the damage-smoke stream run, then writes one PNG of the real
//       window and prints the emitter/pool counts it saw.
//       TIER = Native|Enhanced|Volumetric (default Enhanced), HUD = Classic|Modern
//       (default Classic), DISTANCE = camera distance in world units (default 950).
//
// Run from the repository root with SDL_VIDEODRIVER=offscreen ALSOFT_DRIVERS=null and
// ALLEGIANCE_ARTWORK_PATH pointing at the artwork corpus (local.env resolves it).
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer.Benchmark;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

internal static class Program
{
    // PCore001 types: 3 = Shipyard (radius 540, model ss18), 10 = Garrison (423.5, ss24a),
    // 2 = Outpost (302.5, ss92). The shipyard is the largest shipped hull, the hardest
    // case for "does the smoke read on a large hull".
    private const short StationType = 3;
    private const short StationId = 700;
    private const short Side = 0;

    private static FieldInfo Info(string name) =>
        typeof(Game1).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(name);
    private static T Field<T>(Game1 game, string name) => (T)Info(name).GetValue(game)!;

    private static int Main(string[] args)
    {
        string work = Path.GetFullPath(Path.Combine(".scratch", "ss1", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(work);
        try { Run(args, work); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(work, true); }
    }

    private static void Run(string[] args, string work)
    {
        if (args.Length < 3 || args[0] != "capture")
            throw new ArgumentException("usage: capture HULL_PERCENT OUT_DIR [Native|Enhanced|Volumetric] [Classic|Modern] [DISTANCE]");
        float hull = float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) / 100f;
        string outDir = Path.GetFullPath(args[2]);
        var tier = args.Length > 3 ? Enum.Parse<EffectsQuality>(args[3], ignoreCase: true) : EffectsQuality.Enhanced;
        string hudId = args.Length > 4 ? args[4].ToLowerInvariant() : "classic";
        float distance = args.Length > 5
            ? float.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture) : 950f;

        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        string artwork = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        if (string.IsNullOrEmpty(artwork) || !Directory.Exists(artwork))
            throw new InvalidOperationException("the artwork corpus is required (ALLEGIANCE_ARTWORK_PATH / local.env)");
        WriteFonts(work);

        using var game = new Game1(new Game1.LaunchOptions
        {
            Intro = true, WindowWidth = 1280, WindowHeight = 720,
            EffectsRequested = tier,
            EffectsDetail = EffectsDetail.Medium,
            Benchmark = BenchmarkCommand.Parse(["--benchmark", "replay:" + WriteReplay(work)]),
            AssetSource = new DirectoryAssetSource(artwork)
        });
        game.Content.RootDirectory = work;
        void Frame() => game.RunOneFrame();

        for (int i = 0; i < 12; i++) Frame();
        var camera = Camera(game);
        float distanceFromEye = distance;

        var session = Field<ConnectionSession>(game, "_session");
        var replay = Field<BattleReplay>(game, "_benchReplay");

        // The station sits ahead of (and a little above) the own ship, in the viewed
        // sector, exactly where the chase camera is looking.
        var position = camera.Eye + camera.Forward * distanceFromEye + camera.Up * (0.06f * distanceFromEye);
        session.World.Apply(new ExportStation
        {
            ObjectType = ExportStation.OtStation,
            Station = new DataStationIGC(
                Position: [position.X, position.Y, position.Z],
                Up: [0f, 1f, 0f],
                Forward: [0f, 0f, 1f],
                Rotation: [0f, 0f, 0f, 1f],
                ClusterId: 1,
                SideId: Side,
                StationId: StationId,
                StationTypeId: StationType,
                BpHull: 0,
                BpShield: 0,
                Name: "SS1"),
        });
        ApplyHull(session, hull);
        RequestHud(game, hudId);

        // Let the smoke stream run on the real effect clock (0.35 s puffs), then capture.
        int start = replay.Frame;
        while (replay.Frame - start < 45) Frame();

        var gd = game.GraphicsDevice;
        int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h];
        gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        Directory.CreateDirectory(outDir);
        string file = Path.Combine(outDir, $"station-{StationType}-hull{(int)MathF.Round(hull * 100)}-{tier}-{hudId}.png");
        using (var image = new Texture2D(gd, w, h))
        {
            image.SetData(pixels);
            using var output = File.Create(file);
            image.SaveAsPng(output, w, h);
        }

        var emitters = Field<Dictionary<short, StationDamageEmitter>>(game, "_stationDamageEmitters");
        var pools = Field<FlightEffectPools>(game, "_flightEffects");
        var debrisViews = Field<List<DamageDebrisView>>(game, "_drawDebrisViews");
        int drawn = Field<List<(SimVec Pos, Orientation Ori, short SideId, float Radius, string? ModelStem,
            string? TextureName, short TypeId, short StationId)>>(game, "_drawStations").Count;
        bool hasEmitter = emitters.TryGetValue(StationId, out var emitter);
        float maxPuffCam = 0f;
        foreach (var v in pools.Damage.Enumerate())
            maxPuffCam = MathF.Max(maxPuffCam,
                Vector3.Distance(new Vector3(v.Position.X, v.Position.Y, v.Position.Z), camera.Eye));
        session.World.StationLive.TryGetValue(StationId, out var live);
        Console.WriteLine($"SS1_CAPTURE file={file} tier={tier} hud={hudId} hull={hull:0.00} liveHull={live.HullFraction:0.000} " +
            $"drawnStations={drawn} emitter={(hasEmitter ? 1 : 0)} " +
            $"vents={(hasEmitter ? emitter.VentCount : 0)} radius={(hasEmitter ? emitter.Radius : 0f):0.0} " +
            $"activePuffs={pools.Damage.ActiveCount} debrisViews={debrisViews.Count} maxPuffCam={maxPuffCam:0} " +
            $"eye=({camera.Eye.X:0},{camera.Eye.Y:0},{camera.Eye.Z:0}) " +
            $"station=({position.X:0},{position.Y:0},{position.Z:0}) " +
            $"sha256={Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))}");
    }

    private static void ApplyHull(ConnectionSession session, float hull)
    {
        byte bp = (byte)Math.Clamp((int)MathF.Round(hull * 240f), 0, 240);
        session.World.Apply(new StationsUpdate { Entries = [new StationsUpdateEntry(StationId, bp, bp)] });
    }

    private static void RequestHud(Game1 game, string hudId)
    {
        var skins = Field<HudSkinSwitcher>(game, "_hudSkins");
        if (!skins.Request(hudId)) throw new InvalidOperationException($"HUD skin '{hudId}' is unavailable");
        skins.ApplyPending();
        Console.WriteLine($"SS1_HUD active={skins.Active.Definition.Id}");
    }

    private static (Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up) Camera(Game1 game)
    {
        var (view, _, eye) = Field<(Matrix, Matrix, Vector3)>(game, "_frameCamera");
        return (eye, new(-view.M13, -view.M23, -view.M33), new(view.M11, view.M21, view.M31), new(view.M12, view.M22, view.M32));
    }

    private static string WriteReplay(string work)
    {
        string recording = Path.Combine(work, "station.alr");
        using var writer = new BinaryWriter(new GZipStream(File.Create(recording), CompressionLevel.Fastest));
        writer.Write("P729RPL2");
        void Packet(long us, byte[] message)
        {
            var packet = FedPacket.Pack(message);
            writer.Write(us); writer.Write(packet.Length); writer.Write(packet);
        }
        float shipHull = 1f;   // the own hull stays healthy: only the station vents
        var pose = ServerShipUpdate.FromValues(7, 0, default, 0, SimVec.Zero,
            Orientation.Identity, SimVec.Zero, [0, 0, 0], shipHull, 1, 1, 1, 1, 0, 1);
        Packet(0, new ExportShip { ShipId = 7, SideId = 0, HullId = 1, CharacterName = "Pilot" }.Encode());
        Packet(0, new SetCluster { Ship = pose, SectorId = 1 }.Encode());
        Packet(12_000_000, new Ping().Encode());
        return recording;
    }

    /// <summary>The shipped HUD glyph atlases the built client content carries.</summary>
    private static void WriteFonts(string work)
    {
        string config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", config, "net10.0/Content"));
        // The shipped small glyph atlas stands in for every HUD font: the Modern
        // distance-field build dominates a Fast test and is unrelated to this rule.
        foreach (string font in new[] { "HUD", "HUDLarge", "HUDModern" })
            File.Copy(Path.Combine(content, "HUD.xnb"), Path.Combine(work, font + ".xnb"));
        Directory.CreateDirectory(Path.Combine(work, "Fonts"));
        foreach (string font in Directory.EnumerateFiles(Path.Combine(content, "Fonts"), "*.xnb"))
            File.Copy(font, Path.Combine(work, "Fonts", Path.GetFileName(font)));
    }
}
