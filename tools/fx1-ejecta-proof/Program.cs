// FX1 — scripted explosions through the real Game1 frame loop, on a fixed replay clock.
//
//   fx1-ejecta-proof capture raymarch|displaced TYPE DIST on|off [OUT_DIR] [Low|Medium|High]
//       One blast; prints a SHA-256 per frame at 0.1/0.3/0.8/2/4 s, and writes PNGs and a strip to OUT_DIR ("-" = none).
//       FX2 — "near" as DIST puts the blast close enough to cover about half the frame height.
//   fx1-ejecta-proof perf raymarch|displaced COUNT on|off CSV [near]
//       COUNT fighter-class blasts; the client's own frame telemetry goes to CSV. "near" (FX2) puts them all right in
//       front of the camera, each filling the screen.
//   fx1-ejecta-proof occlude raymarch|displaced|native|enhanced rock|station inside|behind TYPE auto|full OUT_DIR [on|off] [DETAIL]
//       VX1 — one blast against a hull. "inside" puts its centre 0.3 radii behind the surface facing the camera, "behind"
//       puts all of it past the far side. Prints how many pixels the blast changed on and off the hull at 0.3/0.8/1.5 s.
//       "full" forces full-resolution volumes; "auto" lets coverage pick (half or quarter for these framings).
//
// Run from the repository root with SDL_VIDEODRIVER=offscreen ALSOFT_DRIVERS=null. It uses only
// types that predate FX1, so the same source also builds against an older tree for comparison.
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Diagnostics;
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
    private static readonly float[] Ages = [0.1f, 0.3f, 0.8f, 2f, 4f];

    private static FieldInfo Info(string name) =>
        typeof(Game1).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(name);
    private static T Field<T>(Game1 game, string name) => (T)Info(name).GetValue(game)!;

    /// <summary>The raymarcher in use: FX2's near-quality one once the ejecta flag has loaded it.</summary>
    private static Allegiance.ClientCore.MonoGame.Rendering.VolumetricRenderer? Volumes(Game1 game) =>
        (typeof(Game1).GetField("_volumetricNearRenderer", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(game)
            ?? Info("_volumetricRenderer").GetValue(game)) as Allegiance.ClientCore.MonoGame.Rendering.VolumetricRenderer;

    private static int Main(string[] args)
    {
        string work = Path.GetFullPath(Path.Combine(".scratch", "fx1", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(work);
        try { Run(args, work); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(work, true); }
    }

    private static void Run(string[] args, string work)
    {
        bool capture = args[0] == "capture", occlude = args[0] == "occlude";
        var tier = args[1] switch
        {
            "native" => EffectsQuality.Native, "enhanced" => EffectsQuality.Enhanced, _ => EffectsQuality.Volumetric
        };
        var technique = args[1] == "displaced" ? VolumetricTechnique.DisplacedSphereB : VolumetricTechnique.RaymarchA;
        string flag = occlude ? args.ElementAtOrDefault(7) ?? "off" : args[capture ? 4 : 3];
        string? detail = args.ElementAtOrDefault(occlude ? 8 : capture ? 6 : int.MaxValue);
        if (occlude && args[5] == "full") Environment.SetEnvironmentVariable("ALLEGIANCE_VOL_HALFRESPX", "1000000");
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        if (!capture && !occlude) Environment.SetEnvironmentVariable("ALLEGIANCE_CLIENT_PERF_CSV", Path.GetFullPath(args[4]));
        string? artwork = Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH");
        if (occlude || string.IsNullOrEmpty(artwork) || !Directory.Exists(artwork))
        {
            DesktopProofContent.WriteArtwork(work);
            Environment.SetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH", artwork = work);
        }
        if (occlude) WriteRock(Path.Combine(work, "vx1rock.mdl"));
        DesktopProofContent.WriteFonts(work);
        using var game = new Game1(new Game1.LaunchOptions
        {
            Intro = true, WindowWidth = 960, WindowHeight = 540,
            EffectsRequested = tier, VolumetricTech = technique,
            EffectsDetail = detail is null ? EffectsDetail.Medium : Enum.Parse<EffectsDetail>(detail),
            VisualsOverride = "explosions.ejecta=" + flag,
            Benchmark = BenchmarkCommand.Parse(["--benchmark", "replay:" + WriteReplay(work)]),
            AssetSource = new DirectoryAssetSource(artwork)
        });
        game.Content.RootDirectory = work;
        var hud = Info("_hudHidden");
        // The telemetry overlay prints wall-clock timings; blank it so frames can be compared.
        var overlay = typeof(ClientFrameTelemetry).GetProperty(nameof(ClientFrameTelemetry.Overlay))!;
        void Frame()
        {
            hud.SetValue(game, true);
            if (Info("_frameTelemetry").GetValue(game) is { } telemetry) overlay.SetValue(telemetry, "");
            // Stills show what a machine holding its frame rate draws: undo the adaptive budget's reaction to this
            // one, which would also make them depend on its load. Timings keep it.
            if (capture || occlude)
                Volumes(game)?.Budget.Reset();
            game.RunOneFrame();
        }
        for (int i = 0; i < 12; i++) Frame();
        var replay = Field<BattleReplay>(game, "_benchReplay");
        var session = Field<ConnectionSession>(game, "_session");

        if (occlude) Occlude(game, replay, session, args, Frame);
        else if (capture) Capture(game, replay, session, args, Frame);
        else Perf(game, replay, session, int.Parse(args[2]), Frame, args.ElementAtOrDefault(5) == "near");
        if (Field<EffectsQuality>(game, "_effectsQuality") != tier)
            throw new InvalidOperationException($"the {tier} tier fell back");
        Console.WriteLine($"FX1_PASS {string.Join(' ', args.Take(5).Where(a => !a.Contains('/')))}");
    }

    private static (Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up) Camera(Game1 game)
    {
        var (view, _, eye) = Field<(Matrix, Matrix, Vector3)>(game, "_frameCamera");
        return (eye, new(-view.M13, -view.M23, -view.M33), new(view.M11, view.M21, view.M31), new(view.M12, view.M22, view.M32));
    }

    private static void Blast(ConnectionSession session, BattleReplay replay, int type, Vector3 p, Vector3 v)
    {
        session.World.Apply(new ExplosionEvent
        {
            Type = type, ClusterId = 1, Position = new(p.X, p.Y, p.Z), Velocity = new(v.X, v.Y, v.Z), Scale = 40
        });
        session.World.Explosions[^1].ReceivedLocalMs = replay.Frame * 1000L / 60;
    }

    private static void Capture(Game1 game, BattleReplay replay, ConnectionSession session, string[] args, Action frame)
    {
        int type = int.Parse(args[2]);
        // The grown fireball is about 1.4 radii out from its centre on each side.
        float distance = args[3] == "near" ? NearDistance(game, type, 0.5f)
            : float.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture);
        var cam = Camera(game);
        // Up and clear of the player's own ship, drifting slowly to the right.
        Blast(session, replay, type, cam.Eye + cam.Forward * distance + (cam.Up * 0.10f - cam.Right * 0.30f) * distance, cam.Right * distance * 0.01f);
        int start = replay.Frame;
        Color[]? strip = null;
        int column = 0;
        string tag = args[3] == "near" ? "-near" : "";
        foreach (float age in Ages)
        {
            while (replay.Frame - start < (int)MathF.Round(age * 60f)) frame();
            var gd = game.GraphicsDevice;
            int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
            var pixels = new Color[w * h];
            gd.GetBackBufferData(pixels);
            string hash = Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())));
            string volumes = Volumes(game) is { } v
                ? $" full/half/quarter={v.LastFullResVolumes}/{v.LastHalfResVolumes}/{v.LastQuarterResVolumes} Msteps={v.LastPixelSteps / 1e6f:0.0}" : "";
            Console.WriteLine($"FX1_FRAME age={age:0.0} lit={pixels.Count(c => c.R + c.G + c.B > 60)}{volumes} sha256={hash}");
            if (args.Length <= 5 || args[5] == "-") continue;
            Directory.CreateDirectory(args[5]);
            for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
            using var image = new Texture2D(gd, w, h);
            image.SetData(pixels);
            using (var file = File.Create(Path.Combine(args[5], $"{args[1]}-type{type}{tag}-{args[4]}-{age:0.0}s.png")))
                image.SaveAsPng(file, w, h);
            // Half-size copies side by side: the whole sequence in one small image.
            int sw = w / 2, sh = h / 2, total = sw * Ages.Length;
            strip ??= new Color[total * sh];
            for (int y = 0; y < sh; y++)
                for (int x = 0; x < sw; x++)
                {
                    int at = y * 2 * w + x * 2;
                    Color a = pixels[at], b = pixels[at + 1], c = pixels[at + w], d = pixels[at + w + 1];
                    strip[y * total + column * sw + x] = new Color(
                        (a.R + b.R + c.R + d.R) / 4, (a.G + b.G + c.G + d.G) / 4, (a.B + b.B + c.B + d.B) / 4, 255);
                }
            if (++column < Ages.Length) continue;
            using var sheet = new Texture2D(gd, total, sh);
            sheet.SetData(strip);
            using var jpeg = File.Create(Path.Combine(args[5], $"{args[1]}-type{type}{tag}-{args[4]}-strip.jpg"));
            sheet.SaveAsJpeg(jpeg, total, sh);
        }
    }

    private static float[] _rockPositions = [];
    private static int[] _rockIndices = [];

    /// <summary>A lumpy unit sphere with the native clockwise-front winding, so no artwork is needed.</summary>
    private static void WriteRock(string path)
    {
        const int rings = 24, sides = 48;
        var pos = new List<float>(); var uv = new List<float>(); var nrm = new List<float>(); var idx = new List<ushort>();
        for (int i = 0; i <= rings; i++)
            for (int j = 0; j <= sides; j++)
            {
                float a = MathF.PI * i / rings, b = MathF.Tau * j / sides;
                var n = new Vector3(MathF.Sin(a) * MathF.Cos(b), MathF.Cos(a), MathF.Sin(a) * MathF.Sin(b));
                var p = n * (0.95f + 0.05f * MathF.Sin(n.X * 7f) * MathF.Sin(n.Y * 6f + 1f) * MathF.Sin(n.Z * 8f));
                pos.AddRange([p.X, p.Y, p.Z]); nrm.AddRange([n.X, n.Y, n.Z]); uv.AddRange([(float)j / sides, (float)i / rings]);
                if (i == rings || j == sides) continue;
                int q = i * (sides + 1) + j, d = q + sides + 1;
                idx.AddRange([(ushort)q, (ushort)d, (ushort)(q + 1), (ushort)(q + 1), (ushort)d, (ushort)(d + 1)]);
            }
        (_rockPositions, _rockIndices) = ([.. pos], [.. idx.Select(i => (int)i)]);
        File.WriteAllBytes(path, Allegiance.Tools.MdlToGlb.MdlWriter.Write(new Allegiance.Tools.MdlToGlb.GlbExportModel
        {
            Name = "vx1rock", Meshes = [new("rock", "vx1rockbmp", [.. pos], [.. uv], [.. nrm], [.. idx])],
            TextureStems = ["vx1rockbmp"], LodPixelRadii = [], Mounts = [], Lights = [], Collision = null
        }));
        var brown = new byte[32 * 32 * 4];
        for (int i = 0; i < brown.Length; i += 4) (brown[i], brown[i + 1], brown[i + 2], brown[i + 3]) = (92, 74, 58, 255);
        File.WriteAllBytes(path.Replace(".mdl", "bmp.mdl"), MdlTextureWriter.Write("vx1rockbmp", 32, 32, brown));
    }

    /// <summary>The drawn hull's triangles, relative to the camera eye.</summary>
    private static Vector3[] HullTriangles(Game1 game, bool station)
    {
        float[] pos; int[] idx; Matrix world;
        if (station)
        {
            var mesh = Allegiance.ClientCore.MonoGame.Rendering.StationMeshFactory.Generate();
            (pos, idx) = (mesh.Positions, mesh.Indices);
            world = Field<List<(Matrix, Matrix, float, string?)>>(game, "_drawStationDepth").Single().Item1;
        }
        else
        {
            (pos, idx) = (_rockPositions, _rockIndices);
            var rock = Field<List<(Matrix, int, Matrix, float, string, Allegiance.ClientCore.MonoGame.Rendering.RockDetail)>>(game, "_drawRookDepth").Single();
            world = Matrix.CreateRotationY(MathF.PI) * Matrix.CreateScale(rock.Item4) * rock.Item3;
        }
        return [.. idx.Select(i => Vector3.Transform(new Vector3(pos[3 * i], pos[3 * i + 1], pos[3 * i + 2]), world))];
    }

    /// <summary>Distance from the eye to the nearest triangle along a ray, or infinity.</summary>
    private static float Hit(Vector3[] tris, Vector3 dir)
    {
        float best = float.PositiveInfinity;
        for (int i = 0; i < tris.Length; i += 3)
        {
            Vector3 e1 = tris[i + 1] - tris[i], e2 = tris[i + 2] - tris[i], p = Vector3.Cross(dir, e2);
            float det = Vector3.Dot(e1, p);
            if (MathF.Abs(det) < 1e-9f) continue;
            float u = Vector3.Dot(-tris[i], p) / det;
            if (u < 0f || u > 1f) continue;
            var q = Vector3.Cross(-tris[i], e1);
            float v = Vector3.Dot(dir, q) / det, t = Vector3.Dot(e2, q) / det;
            if (v >= 0f && u + v <= 1f && t > 0f && t < best) best = t;
        }
        return best;
    }

    /// <summary>VX1 — a blast against a rock or station placed down and left of the player's ship.</summary>
    private static void Occlude(Game1 game, BattleReplay replay, ConnectionSession session, string[] args, Action frame)
    {
        int type = int.Parse(args[4]);
        float r = ExplosionPresets.For(type).RadiusExplosion;
        bool station = args[2] == "station", behind = args[3] == "behind";
        // Big enough that a blast wholly behind the hull cannot show round its edge.
        float hull = station ? Allegiance.ClientCore.MonoGame.Rendering.StationRenderer.DefaultFallbackRadius : r * 4f;
        float distance = hull + r * 9f;
        var cam = Camera(game);
        var toHull = Vector3.Normalize(cam.Forward - cam.Up * 0.12f - cam.Right * 0.40f);
        var centre = cam.Eye + toHull * distance;
        float[] at = [centre.X, centre.Y, centre.Z];
        session.World.Apply(station
            ? new ExportStation
            {
                Station = new DataStationIGC(at, [0f, 1f, 0f], [0f, 0f, 1f], [0f, 0f, 0f, 1f],
                    ClusterId: 1, SideId: 0, StationId: 4, StationTypeId: 1, BpHull: 240, BpShield: 240, Name: "Garrison")
            }
            : new ExportAsteroid
            {
                Asteroid = new DataAsteroidIGC(10f, at, [0f, 1f, 0f], [0f, 0f, -1f], [0f, 0f, 0f], 0f, 0f, 0, 40, 100f,
                    (short)hull, "vx1rock", "", "", 1, "a5000", 255)
            });
        for (int i = 0; i < 4; i++) frame();

        var gd = game.GraphicsDevice;
        int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
        Color[] Grab() { var px = new Color[w * h]; gd.GetBackBufferData(px); return px; }
        // Where the hull really is, ray-cast on the CPU from the mesh and matrix the game drew it with. The game's own
        // depth target is under test, so it is not used here. One ray per 4 x 4 pixels.
        var tris = HullTriangles(game, station);
        var (view, proj, _) = Field<(Matrix, Matrix, Vector3)>(game, "_frameCamera");
        float surface = Hit(tris, toHull);
        var onHull = new bool[w * h];
        Parallel.For(0, h / 4, y4 =>
        {
            for (int x4 = 0; x4 < w / 4; x4++)
            {
                float nx = (x4 * 4 + 2f) / w * 2f - 1f, ny = 1f - (y4 * 4 + 2f) / h * 2f;
                bool hit = Hit(tris, Vector3.Normalize(cam.Forward + cam.Right * (nx / proj.M11) + cam.Up * (ny / proj.M22))) < 1e9f;
                for (int k = 0; hit && k < 16; k++) onHull[(y4 * 4 + k / 4) * w + x4 * 4 + k % 4] = true;
            }
        });
        float blastAt = behind ? distance + hull * 1.1f + r * 1.6f : surface + r * 0.3f;
        Console.WriteLine($"VX1_SCENE r={r:0} hull={hull:0} surface={surface:0.0} blast={blastAt:0.0} hullPixels={onHull.Count(p => p)}");
        var clean = Grab();
        Blast(session, replay, type, cam.Eye + toHull * blastAt, Vector3.Zero);
        int start = replay.Frame;
        Directory.CreateDirectory(args[6]);
        foreach (float age in new[] { 0.3f, 0.8f, 1.5f })
        {
            while (replay.Frame - start < (int)MathF.Round(age * 60f)) frame();
            var pixels = Grab();
            int hullChanged = 0, offChanged = 0;
            for (int i = 0; i < pixels.Length; i++)
                if (pixels[i].R + pixels[i].G + pixels[i].B - clean[i].R - clean[i].G - clean[i].B > 45)
                    if (onHull[i]) hullChanged++; else offChanged++;
            string res = Volumes(game) is { } v
                ? $"{v.LastFullResVolumes}/{v.LastHalfResVolumes}/{v.LastQuarterResVolumes}" : "-";
            Console.WriteLine($"VX1_FRAME age={age:0.0} onHull={hullChanged} offHull={offChanged} full/half/quarter={res} "
                + $"sha256={Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())))}");
            for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
            using var image = new Texture2D(gd, w, h);
            image.SetData(pixels);
            using var file = File.Create(Path.Combine(args[6], $"{string.Join('-', args.Skip(1).Take(5))}-{age:0.0}s.png"));
            image.SaveAsPng(file, w, h);
        }
    }

    /// <summary>FX2 — where a grown blast covers this share of the frame height.</summary>
    private static float NearDistance(Game1 game, int type, float share)
    {
        var (_, projection, _) = Field<(Matrix, Matrix, Vector3)>(game, "_frameCamera");
        return ExplosionPresets.For(type).RadiusExplosion * 1.4f * projection.M22 / share;
    }

    private static void Perf(Game1 game, BattleReplay replay, ConnectionSession session, int count, Action frame, bool near)
    {
        var cam = Camera(game);
        var rng = new Random(1);
        for (int i = 0; i < count; i++)
        {
            if (near)
            {
                Blast(session, replay, ExplosionType.SmallShip,
                    cam.Eye + cam.Forward * NearDistance(game, ExplosionType.SmallShip, 1f), Vector3.Zero);
                continue;
            }
            float d = 500f + 1500f * rng.NextSingle();
            Blast(session, replay, i % 10 == 9 ? ExplosionType.BigShip : ExplosionType.SmallShip,
                cam.Eye + cam.Forward * d + cam.Right * d * 0.8f * (rng.NextSingle() - 0.5f)
                    + cam.Up * d * 0.45f * (rng.NextSingle() - 0.5f), Vector3.Zero);
        }
        // Walk the first five seconds of the blasts in 100 rendered frames, 1/20 s apart.
        Console.WriteLine($"FX1_PERF first_csv_frame={Field<ClientFrameTelemetry>(game, "_frameTelemetry").FrameId + 1}");
        for (int i = 0; i < 100; i++)
        {
            replay.Advance(session); replay.Advance(session);
            frame();
        }
        Console.WriteLine("FX1_PERF gpu=" + (Field<GlFrameTimer?>(game, "_gpuTimer")?.Renderer ?? "no timer"));
    }

    private static string WriteReplay(string work)
    {
        string recording = Path.Combine(work, "flight.alr");
        using var writer = new BinaryWriter(new GZipStream(File.Create(recording), CompressionLevel.Fastest));
        writer.Write("P729RPL2");
        void Packet(long us, byte[] message)
        {
            var packet = FedPacket.Pack(message);
            writer.Write(us); writer.Write(packet.Length); writer.Write(packet);
        }
        var pose = ServerShipUpdate.FromValues(7, 0, default, 0, SimVec.Zero,
            Orientation.Identity, SimVec.Zero, [0, 0, 0], .65f, 1, 1, 1, 1, 0, 1);
        Packet(0, new ExportShip { ShipId = 7, SideId = 0, HullId = 1, CharacterName = "Pilot" }.Encode());
        Packet(0, new SetCluster { Ship = pose, SectorId = 1 }.Encode());
        Packet(12_000_000, new Ping().Encode());
        return recording;
    }
}
