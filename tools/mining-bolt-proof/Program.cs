// MB1 — the native mining lightning bolt, rendered through the real Game1 frame loop.
//
//   mining-bolt-proof capture classic|modern OUT_DIR [Native|Enhanced|Volumetric]
//       Places the local ship and a teammate miner on a rock in the live client,
//       renders frames with the mining state on, then off, then with the other miner
//       removed, prints the renderer's own drawn-bolt count plus a pixel diff between
//       the mining and idle frames, and writes PNGs.
//   mining-bolt-proof looks OUT_DIR ...
//       FX3 — films the looks of visuals.miningBeam.look; ng2-shield-flares-proof/LookStage.cs has the options.
//
// Run from the repository root with SDL_VIDEODRIVER=offscreen ALSOFT_DRIVERS=null, so the
// software GL driver renders the real window/backbuffer.
using System.Collections.Generic;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Diagnostics;
using Allegiance.ClientCore.MonoGame.Rendering;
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
    private const short OwnId = 7;
    private const short MinerId = 8;
    private const short RockId = 7100;
    private static readonly SimVec RockPos = new(0f, 0f, -150f);
    private static readonly SimVec MinerPos = new(110f, 20f, -170f);

    private static FieldInfo Info(string name) =>
        typeof(Game1).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(name);

    private static T Field<T>(Game1 game, string name) => (T)Info(name).GetValue(game)!;

    private static int Main(string[] args)
    {
        if (args.Length > 1 && args[0] == "looks") return LookStage.Run("beam", args[1..]);
        string work = Path.GetFullPath(Path.Combine(".scratch", "mb1", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(work);
        try { Run(args, work); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(work, true); }
    }

    private static void Run(string[] args, string work)
    {
        string hud = args[1];
        string outDir = Path.GetFullPath(args[2]);
        Directory.CreateDirectory(outDir);
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        // P612 camera easing never fully stops (it is asymptotic): a sub-pixel drift per
        // frame turns any frame diff into edge noise. Instant camera = one stable framing.
        Environment.SetEnvironmentVariable("ALLEGIANCE_INSTANT_CAMERA", "1");

        // Resolve the corpus through the shared resolver (it also reads local.env).
        string artwork;
        if (ExternalPaths.IsAvailable(ExternalResourceKind.Artwork))
        {
            artwork = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        }
        else
        {
            DesktopProofContent.WriteArtwork(work);
            artwork = work;
        }
        Environment.SetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH", artwork);
        DesktopProofContent.WriteFonts(work);

        // HUD style — the bolt is a world effect, but both skins must show it.
        var settings = new HudSettings();
        settings.Style = hud.Equals("classic", StringComparison.OrdinalIgnoreCase) ? HudStyle.Classic : HudStyle.Modern;
        string hudPath = Path.Combine(work, "hud-" + hud + ".json");
        settings.Save(hudPath);
        Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", hudPath);

        using var game = new Game1(new Game1.LaunchOptions
        {
            Intro = true, WindowWidth = 960, WindowHeight = 540,
            EffectsRequested = args.Length > 3 ? Enum.Parse<EffectsQuality>(args[3], ignoreCase: true) : EffectsQuality.Native,
            EffectsDetail = EffectsDetail.Medium,
            Benchmark = BenchmarkCommand.Parse(["--benchmark", "replay:" + WriteReplay(work)]),
            AssetSource = new DirectoryAssetSource(artwork)
        });
        game.Content.RootDirectory = work;
        var hudHidden = Info("_hudHidden");
        var overlay = typeof(ClientFrameTelemetry).GetProperty(nameof(ClientFrameTelemetry.Overlay))!;
        void Frame()
        {
            hudHidden.SetValue(game, false);       // the HUD is drawn under/over the bolt in both skins
            if (Info("_frameTelemetry").GetValue(game) is { } telemetry) overlay.SetValue(telemetry, "");
            game.RunOneFrame();
        }
        for (int i = 0; i < 20; i++) Frame();

        var session = Field<ConnectionSession>(game, "_session");
        var hulls = Field<Dictionary<short, DataHullTypeIGC>>(game, "_hullById");
        if (hulls.Count == 0) throw new InvalidOperationException("no hull catalogue — artwork core missing");
        var hull = hulls.Values.OrderBy(h => h.HullId).First(h => h.Length > 0f && h.HullId > 0);
        Console.WriteLine($"MB1_SCENE hull={hull.HullId} length={hull.Length:0.0} hud={hud} tier={Field<EffectsQuality>(game, "_effectsQuality")}");

        var gd = game.GraphicsDevice;
        int w = gd.PresentationParameters.BackBufferWidth, h = gd.PresentationParameters.BackBufferHeight;
        Color[] Grab() { var px = new Color[w * h]; gd.GetBackBufferData(px); return px; }
        string Hash(Color[] px) => Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(px.AsSpan())));
        int Bright(Color[] px) => px.Count(c => c.R + c.G + c.B > 560);
        void Save(Color[] px, string name)
        {
            for (int i = 0; i < px.Length; i++) px[i].A = 255;
            using var image = new Texture2D(gd, w, h);
            image.SetData(px);
            using var file = File.Create(Path.Combine(outDir, name));
            image.SaveAsPng(file, w, h);
        }
        int Drawn() => Field<MiningBoltRenderer>(game, "_miningBoltRenderer").LastDrawn;
        string DrawnIds() => string.Join(',', Field<List<MiningBoltView>>(game, "_drawMiningBolts").Select(b => b.ShipId));

        // ── scene: a rock, the local ship, and a teammate miner beside it ─────
        session.World.Apply(new ExportAsteroid
        {
            Asteroid = new DataAsteroidIGC(
                Signature: 1f, Position: [RockPos.X, RockPos.Y, RockPos.Z],
                Up: [0f, 1f, 0f], Forward: [0f, 0f, -1f], Rotation: [0f, 1f, 0f, 0f],   // rate 0: a still rock
                Ore: 5000f, OreMax: 5000f, AabmCapabilities: Asteroid.CapMineHe3,
                AsteroidId: RockId, HitPoints: 0f, Radius: 60,
                ModelName: "roid.mdl", TextureName: "", IconName: "",
                ClusterId: 1, Name: "ROID_7100", Fraction: 0)
        });

        void Place(short id, SimVec position, SimVec facing, bool mining)
        {
            var orientation = new Orientation();
            orientation.Set(facing.Normalize());
            session.World.Apply(new ExportShip
            {
                ShipId = id, SideId = 0, HullId = hull.HullId,
                CharacterName = id == OwnId ? "Pilot" : "Miner"
            });
            session.World.Apply(new SetCluster
            {
                SectorId = 1,
                Ship = ServerShipUpdate.FromValues(id, mining ? ShipControlState.MiningMask : 0, default, 1u,
                    position, orientation, SimVec.Zero, [0.4f, 0.4f, 0.4f], .9f, 1f, 1f, 1f, 1f, 0f, 1f)
            });
        }
        void PlaceMiner(bool mining) => Place(MinerId, MinerPos, RockPos - MinerPos, mining);
        void PlaceOwn(bool mining)
        {
            Place(OwnId, SimVec.Zero, RockPos, mining);
            session.World.Apply(new OwnShipMiningUpdate
            {
                ClusterId = (short)(mining ? 1 : -1),
                AsteroidId = (short)(mining ? RockId : -1)
            });
        }
        void Settle(int frames) { for (int i = 0; i < frames; i++) Frame(); }

        static int Changed(Color[] a, Color[] b)
        {
            int n = 0;
            for (int i = 0; i < a.Length; i++)
            {
                int d = Math.Abs(a[i].R - b[i].R) + Math.Abs(a[i].G - b[i].G) + Math.Abs(a[i].B - b[i].B);
                if (d > 24) n++;
            }
            return n;
        }

        // ── scene 1: only the OTHER miner mines; the local hull is idle ──────
        // The own ship is left out of the mining state so the two frames differ by
        // exactly the teammate's bolt (native's own-hull mining roll would rotate
        // the local silhouette and mask the diff).
        PlaceOwn(false);
        PlaceMiner(true);
        Settle(120);
        var miningFrame = Grab();
        int minerDrawn = Drawn();
        Save(miningFrame, $"miner-mining-{hud}.png");
        Console.WriteLine($"MB1_FRAME hud={hud} miner-mining drawn={minerDrawn} ids=[{DrawnIds()}] "
            + $"bright={Bright(miningFrame)} sha256={Hash(miningFrame)}");

        // Mining stops: the state word loses the bit, so the bolt must vanish.
        PlaceMiner(false);
        Settle(120);
        var idleFrame = Grab();
        int idleDrawn = Drawn();
        Frame();
        var idleFrame2 = Grab();
        int noise = Changed(idleFrame, idleFrame2);       // scene noise floor: two identical idle frames
        var noiseMap = new Color[idleFrame.Length];
        for (int i = 0; i < noiseMap.Length; i++)
        {
            var a = idleFrame[i]; var b = idleFrame2[i];
            noiseMap[i] = Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 24
                ? new Color(0, 255, 0, 255) : new Color(0, 0, 0, 255);
        }
        Save(noiseMap, $"noise-{hud}.png");
        int minX = w, maxX = -1, minY = h, maxY = -1, n2 = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = noiseMap[y * w + x];
                if (c.G == 0) continue;
                n2++;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        // Same measurement with the HUD removed, to say whether the noise is HUD chrome.
        hudHidden.SetValue(game, true);
        Settle(4);
        var quiet1 = Grab();
        Frame();
        var quiet2 = Grab();
        int noiseNoHud = Changed(quiet1, quiet2);
        hudHidden.SetValue(game, false);
        Settle(2);
        Console.WriteLine($"MB1_NOISE changed={n2} bbox=({minX},{minY})-({maxX},{maxY}) noHud={noiseNoHud}");
        void Pose(string tag)
        {
            var poses = Field<Dictionary<short, Allegiance.ClientCore.MonoGame.Flight.PredictedPose>>(game, "_poses");
            var cam = Field<(Matrix, Matrix, Vector3)>(game, "_frameCamera");
            if (poses.TryGetValue(OwnId, out var p))
                Console.WriteLine($"MB1_POSE {tag} pos=({p.Position.X:0.00},{p.Position.Y:0.00},{p.Position.Z:0.00}) "
                    + $"fwd=({p.Orientation.GetForward().X:0.000},{p.Orientation.GetForward().Y:0.000},{p.Orientation.GetForward().Z:0.000}) "
                    + $"eye=({cam.Item3.X:0.00},{cam.Item3.Y:0.00},{cam.Item3.Z:0.00})");
        }
        Pose("t0");
        Settle(10);
        Pose("t1");
        var stable = new bool[idleFrame.Length];
        for (int i = 0; i < stable.Length; i++)
        {
            var a = idleFrame[i]; var b = idleFrame2[i];
            stable[i] = Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= 6;
        }
        int stableChanged = 0, stableCount = 0;
        for (int i = 0; i < stable.Length; i++)
        {
            if (!stable[i]) continue;
            stableCount++;
            var m = miningFrame[i]; var x = idleFrame[i];
            if (Math.Abs(m.R - x.R) + Math.Abs(m.G - x.G) + Math.Abs(m.B - x.B) > 24) stableChanged++;
        }
        // Where the bolt is: the pixels the mining frame lights up on an otherwise
        // static scene (red = changed only while mining).
        var diff = new Color[idleFrame.Length];
        for (int i = 0; i < diff.Length; i++)
        {
            bool hit = stable[i] && Math.Abs(miningFrame[i].R - idleFrame[i].R)
                + Math.Abs(miningFrame[i].G - idleFrame[i].G)
                + Math.Abs(miningFrame[i].B - idleFrame[i].B) > 24;
            diff[i] = hit ? new Color(255, 40, 40, 255) : new Color(0, 0, 0, 255);
        }
        Save(diff, $"bolt-diff-{hud}.png");
        Save(idleFrame, $"miner-idle-{hud}.png");
        Console.WriteLine($"MB1_FRAME hud={hud} miner-idle drawn={idleDrawn} ids=[{DrawnIds()}] bright={Bright(idleFrame)} "
            + $"changedVsMining={Changed(miningFrame, idleFrame)} noiseFloor={noise} "
            + $"stableChangedVsMining={stableChanged}/{stableCount} sha256={Hash(idleFrame)}");

        // The other miner keeps the bit but leaves the view: gone means no bolt.
        PlaceMiner(true);
        Settle(10);
        session.World.Apply(new ShipDelete { ShipId = MinerId, Sdr = ShipDelete.SdrLeftSector });
        Settle(10);
        var goneFrame = Grab();
        int goneDrawn = Drawn();
        Save(goneFrame, $"miner-gone-{hud}.png");
        Console.WriteLine($"MB1_FRAME hud={hud} miner-gone drawn={goneDrawn} ids=[{DrawnIds()}] "
            + $"bright={Bright(goneFrame)} sha256={Hash(goneFrame)}");

        // ── scene 2: the LOCAL ship mines (chase view, no teammate) ──────────
        PlaceOwn(true);
        Settle(120);
        var ownFrame = Grab();
        int ownDrawn = Drawn();
        Save(ownFrame, $"own-mining-{hud}.png");
        Console.WriteLine($"MB1_FRAME hud={hud} own-mining drawn={ownDrawn} ids=[{DrawnIds()}] "
            + $"bright={Bright(ownFrame)} sha256={Hash(ownFrame)}");

        PlaceOwn(false);
        Settle(120);
        var ownIdle = Grab();
        int ownIdleDrawn = Drawn();
        Save(ownIdle, $"own-idle-{hud}.png");
        Console.WriteLine($"MB1_FRAME hud={hud} own-idle drawn={ownIdleDrawn} ids=[{DrawnIds()}] "
            + $"bright={Bright(ownIdle)} sha256={Hash(ownIdle)}");
        // The own hull's bolt points away from the chase camera (native's camera sits on
        // the ship's axis), so its footprint is short; the mining roll also turns the
        // hull. Both show up here.
        var ownDiff = new Color[ownFrame.Length];
        for (int i = 0; i < ownDiff.Length; i++)
        {
            var m = ownFrame[i]; var x = ownIdle[i];
            ownDiff[i] = Math.Abs(m.R - x.R) + Math.Abs(m.G - x.G) + Math.Abs(m.B - x.B) > 24
                ? new Color(255, 200, 40, 255) : new Color(0, 0, 0, 255);
        }
        Save(ownDiff, $"own-diff-{hud}.png");
        Console.WriteLine($"MB1_FRAME hud={hud} own-diff changed={Changed(ownFrame, ownIdle)}");

        if (minerDrawn != 1) throw new InvalidOperationException($"expected the teammate's bolt while it mines, drew {minerDrawn}");
        if (idleDrawn != 0) throw new InvalidOperationException($"a bolt survived after mining stopped ({idleDrawn})");
        if (ownDrawn != 1) throw new InvalidOperationException($"expected the own hull's bolt while mining, drew {ownDrawn}");
        if (ownIdleDrawn != 0) throw new InvalidOperationException($"the own bolt survived after mining stopped ({ownIdleDrawn})");
        if (goneDrawn != 0) throw new InvalidOperationException($"a bolt survived after the miner left view ({goneDrawn})");
        if (stableChanged < 200) throw new InvalidOperationException($"the bolt changed only {stableChanged} stable pixels");
        Console.WriteLine($"MB1_PASS hud={hud} miner-mining={minerDrawn} miner-idle={idleDrawn} miner-gone={goneDrawn} "
            + $"own-mining={ownDrawn} own-idle={ownIdleDrawn} boltPixels={stableChanged}");
    }

    private static string WriteReplay(string work)
    {
        string recording = Path.Combine(work, "mining-bolt.alr");
        using var writer = new BinaryWriter(new GZipStream(File.Create(recording), CompressionLevel.Fastest));
        writer.Write("P729RPL2");
        void Packet(long us, byte[] message)
        {
            var packet = FedPacket.Pack(message);
            writer.Write(us); writer.Write(packet.Length); writer.Write(packet);
        }
        var pose = ServerShipUpdate.FromValues(OwnId, 0, default, 0, SimVec.Zero,
            Orientation.Identity, SimVec.Zero, [0, 0, 0], .9f, 1, 1, 1, 1, 0, 1);
        Packet(0, new ExportShip { ShipId = OwnId, SideId = 0, HullId = 1, CharacterName = "Pilot" }.Encode());
        Packet(0, new SetCluster { Ship = pose, SectorId = 1 }.Encode());
        Packet(12_000_000, new Ping().Encode());
        return recording;
    }
}
