// DW1 — damage wear on remodelled hulls through the real Game1 frame loop, on a fixed replay clock.
//
//   dw1-wear-proof OUT_DIR ship|station HULLS [pbr|classic|off] [classic|modern] [wear|plain] [solid|cloak] [hdr|ldr] [DISTANCE]
//       Puts one fig05 fighter or one Garrison (ss24a) in front of the own ship, steps its hull through
//       HULLS (percent, comma separated, e.g. 100,60,30,10) and writes one PNG for each step, with
//       the SHA-256 of its pixels. "wear" turns both damageWear flags on.
//       A step "10>100" captures 100 % after 0.15 s of repair from 10 %.
//   dw1-wear-proof check NativePbr.ogl.mgfxo
//       The GL checks of GlCheck.cs. Needs no artwork, pack or window.
//
// ALLEGIANCE_ARTWORK_PATH and ALLEGIANCE_HD_PACK_PATH point at the output of make_pack.py. Run from the
// repository root on a 1280x720 display: xvfb-run -a -s "-screen 0 1280x720x24", ALSOFT_DRIVERS=null.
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
    private const short StationType = 10, StationId = 700, TargetShip = 9;
    private const string ShipModel = "fig05";
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static T Field<T>(Game1 game, string name) =>
        (T)(typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name)).GetValue(game)!;

    private static int Main(string[] args)
    {
        string work = Path.GetFullPath(Path.Combine(".scratch", "dw1-proof", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(work);
        try
        {
            if (args is ["check", var shader])
            {
                using var check = new GlCheck();
                check.Check(shader, work);
            }
            else Run(args, work);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(work, true); }
    }

    private static void Run(string[] args, string work)
    {
        if (args.Length < 3) throw new ArgumentException("usage: OUT_DIR ship|station HULLS [options]");
        string outDir = Path.GetFullPath(args[0]);
        bool station = args[1] == "station";
        var options = args[3..];
        bool Has(string option) => options.Contains(option);
        var mode = Has("off") ? HdDrawMode.Off : (options.Length > 0 && options[0] == "classic") ? HdDrawMode.Classic : HdDrawMode.Pbr;
        string hud = Has("modern") ? "modern" : "classic";
        float distance = options.Select(o => float.TryParse(o, out float d) ? d : 0f).Append(0f).Max() is var given and > 0f
            ? given : station ? 1050f : 0f;

        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        string artwork = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        WriteFonts(work);
        using var game = new Game1(new Game1.LaunchOptions
        {
            Intro = true, WindowWidth = 1280, WindowHeight = 720,
            EffectsRequested = EffectsQuality.Enhanced, EffectsDetail = EffectsDetail.Medium,
            Benchmark = BenchmarkCommand.Parse(["--benchmark", "replay:" + WriteReplay(work)]),
            AssetSource = new DirectoryAssetSource(artwork),
        });
        game.Content.RootDirectory = work;
        for (int i = 0; i < 12; i++) game.RunOneFrame();

        // The replay's profiler prints timings on the picture.
        foreach (string field in new[] { "_gpuTimer", "_frameTelemetry" })
            typeof(Game1).GetField(field, Hidden)!.SetValue(game, null);
        var visuals = Field<VisualOptions>(game, "_visuals");
        foreach (string flag in new[] { "ships.damageWear", "stations.damageWear" }) visuals.SetToggle(flag, Has("wear"));
        if (Has("ldr"))
        {
            visuals.SetToggle(VisualFlags.HdrPipelineKey, false);
            Field<VfxPostProcessor>(game, "_post").SetHdr(false);
            typeof(Game1).GetMethod("SyncHdrState", Hidden)!.Invoke(game, null);
            typeof(Game1).GetMethod("SyncHdrGrade", Hidden)!.Invoke(game, null);
        }
        var upscaling = Field<UpscalingSettings>(game, "_upscaling");
        upscaling.HdTextures = mode != HdDrawMode.Off;
        upscaling.HdPbr = mode == HdDrawMode.Pbr;
        Field<NativeShipRenderer>(game, "_nativeShipRenderer").HdPbrEnabled = upscaling.HdPbr;
        typeof(Game1).GetMethod("SyncHdMaterialMode", Hidden)!.Invoke(game, null);
        var skins = Field<HudSkinSwitcher>(game, "_hudSkins");
        if (!skins.Request(hud)) throw new InvalidOperationException("HUD skin unavailable: " + hud);
        skins.ApplyPending();

        var (view, _, eye) = Field<(Matrix, Matrix, Vector3)>(game, "_frameCamera");
        Vector3 forward = new(-view.M13, -view.M23, -view.M33), up = new(view.M12, view.M22, view.M32), left = new(-view.M11, -view.M21, -view.M31);
        var session = Field<ConnectionSession>(game, "_session");
        short hullId = 0;
        var place = Vector3.Zero;
        if (station)
        {
            place = eye + forward * distance + up * (0.10f * distance) + left * (0.22f * distance);
            session.World.Apply(new ExportStation
            {
                ObjectType = ExportStation.OtStation,
                Station = new DataStationIGC(Position: [place.X, place.Y, place.Z], Up: [0f, 1f, 0f], Forward: [0.5f, 0f, 0.866f],
                    Rotation: [0f, 0f, 0f, 1f], ClusterId: 1, SideId: 0, StationId: StationId, StationTypeId: StationType,
                    BpHull: 0, BpShield: 0, Name: "DW1"),
            });
        }
        else
        {
            var hull = Field<Dictionary<short, DataHullTypeIGC>>(game, "_hullById").Values
                .First(h => string.Equals(h.ModelName, ShipModel, StringComparison.OrdinalIgnoreCase));
            hullId = hull.HullId;
            place = eye + forward * (distance > 0f ? distance : hull.Length * 1.25f) + up * (hull.Length * 0.28f) + left * (hull.Length * 0.35f);
            session.World.Apply(new ExportShip { ShipId = TargetShip, SideId = 0, HullId = hullId, CharacterName = "Target" });
        }
        var launch = typeof(ClientWorld).GetMethod("ApplyLocalTrainingLaunch", Hidden)!;
        var facing = new Orientation();
        facing.Set(new SimVec(0.62f, 0.25f, 0.74f));
        void SetHull(float hull)
        {
            byte bp = (byte)Math.Clamp((int)MathF.Round(hull * 240f), 0, 240);
            if (station) session.World.Apply(new StationsUpdate { Entries = [new StationsUpdateEntry(StationId, bp, bp)] });
            else launch.Invoke(session.World, [(short)1, ServerShipUpdate.FromValues(TargetShip,
                Has("cloak") ? ShipControlState.CloakActive : 0, default, 0, new SimVec(place.X, place.Y, place.Z),
                facing, SimVec.Zero, [0, 0, 0], hull, 1, 1, 1, 1, 0, 0)]);
        }

        // The maps stream in; wait for real time, not frames, before the first picture.
        SetHull(1f);
        var replay = Field<BattleReplay>(game, "_benchReplay");
        var materials = Field<HdMaterialRenderer>(game, "_hdMaterials");
        // Off the replay's clock a picture would depend on load time, so the counted frames start on a fixed one.
        int begin = replay.Frame + 90;
        while (replay.Frame < begin) { game.RunOneFrame(); if (mode != HdDrawMode.Off) Thread.Sleep(15); }
        if (mode != HdDrawMode.Off && materials.ResidentMaterials == 0) throw new InvalidOperationException("no HD material is resident");
        float seconds = 1f / 60f;
        Directory.CreateDirectory(outDir);
        foreach (string step in args[2].Split(','))
        {
            var parts = step.Split('>');
            void Hold(string percent, int frames)
            {
                SetHull(float.Parse(percent, System.Globalization.CultureInfo.InvariantCulture) / 100f);
                for (int start = replay.Frame; replay.Frame - start < frames;) game.RunOneFrame();
            }
            Hold(parts[0], 45);
            if (parts.Length > 1) Hold(parts[1], (int)MathF.Round(0.15f / seconds));
            Save(game, Path.Combine(outDir, string.Join('-', new[] { args[1], step.Replace('>', '-') }.Concat(options)) + ".png"), materials);
        }
    }

    private static void Save(Game1 game, string file, HdMaterialRenderer materials)
    {
        var gd = game.GraphicsDevice;
        int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h];
        gd.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        using (var image = new Texture2D(gd, w, h))
        {
            image.SetData(pixels);
            using var output = File.Create(file);
            image.SaveAsPng(output, w, h);
        }
        int emitters = Field<System.Collections.IDictionary>(game, "_damageEmitters").Count
            + Field<Dictionary<short, StationDamageEmitter>>(game, "_stationDamageEmitters").Count;
        Console.WriteLine($"DW1_CAPTURE {Path.GetFileName(file)} mode={materials.Mode} hdr={materials.HdrOutput} resident={materials.ResidentMaterials} "
            + $"venting={emitters} sha256={Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))}");
    }

    private static string WriteReplay(string work)
    {
        string recording = Path.Combine(work, "wear.alr");
        using var writer = new BinaryWriter(new GZipStream(File.Create(recording), CompressionLevel.Fastest));
        writer.Write("P729RPL2");
        void Packet(long us, byte[] message)
        {
            var packet = FedPacket.Pack(message);
            writer.Write(us); writer.Write(packet.Length); writer.Write(packet);
        }
        var pose = ServerShipUpdate.FromValues(7, 0, default, 0, SimVec.Zero, Orientation.Identity, SimVec.Zero,
            [0, 0, 0], 1, 1, 1, 1, 1, 0, 1);
        Packet(0, new ExportShip { ShipId = 7, SideId = 0, HullId = 1, CharacterName = "Pilot" }.Encode());
        Packet(0, new SetCluster { Ship = pose, SectorId = 1 }.Encode());
        Packet(60_000_000, new Ping().Encode());
        return recording;
    }

    /// <summary>The shipped small glyph atlas stands in for every HUD font.</summary>
    private static void WriteFonts(string work)
    {
        string config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", config, "net10.0/Content"));
        foreach (string font in new[] { "HUD", "HUDLarge", "HUDModern" })
            File.Copy(Path.Combine(content, "HUD.xnb"), Path.Combine(work, font + ".xnb"));
        Directory.CreateDirectory(Path.Combine(work, "Fonts"));
        foreach (string font in Directory.EnumerateFiles(Path.Combine(content, "Fonts"), "*.xnb"))
            File.Copy(font, Path.Combine(work, "Fonts", Path.GetFileName(font)));
    }
}
