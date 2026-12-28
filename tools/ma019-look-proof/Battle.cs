// MA-020 — the switch in the real client: a recorded battle for "nothing about the game changes", and a fleet for time.
using System.Collections;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Capture;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer.Benchmark;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;

internal sealed class Battle(string work)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private Game1 _game = null!;

    private T Field<T>(string name) => (T)(typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name)).GetValue(_game)!;
    private void Set(string name, object? value) => (typeof(Game1).GetField(name, Hidden) ?? throw new MissingFieldException(name)).SetValue(_game, value);
    private object? Call(string name, params object?[] args)
        => (typeof(Game1).GetMethods(Hidden).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == args.Length) ?? throw new MissingMethodException(name)).Invoke(_game, args);

    private void Open(string recording, int width, int height, string mode)
    {
        Environment.SetEnvironmentVariable("ALLEGIANCE_PROOF_STREAM_IN_REPLAY", "1");
        foreach (string name in new[] { "GRAPHICS", "HUD" }) Environment.SetEnvironmentVariable($"ALLEGIANCE_{name}_SETTINGS", Path.Combine(work, name + ".json"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_KEYMAP", Path.Combine(work, "keymap.json"));
        string content = Path.Combine(work, "Content");
        Program.CopyContent(content);
        _game = new Game1(new Game1.LaunchOptions
        {
            Intro = true, WindowWidth = width, WindowHeight = height,
            EffectsRequested = EffectsQuality.Enhanced, EffectsDetail = EffectsDetail.Medium,
            Benchmark = BenchmarkCommand.Parse(["--benchmark", "replay:" + recording]),
        });
        _game.Content.RootDirectory = content;
        for (int i = 0; i < 6; i++) _game.RunOneFrame();
        // The replay's profiler prints timings on the picture.
        Set("_gpuTimer", null); Set("_frameTelemetry", null);
        var upscaling = Field<UpscalingSettings>("_upscaling");
        upscaling.HdTextures = mode != "off"; upscaling.HdPbr = mode == "pbr";
        var ships = Field<NativeShipRenderer>("_nativeShipRenderer");
        ships.HdTexturesEnabled = upscaling.HdTextures; ships.HdPbrEnabled = upscaling.HdPbr;
        Call("SyncHdMaterialMode");
    }

    private void Press(params Keys[] keys)
    {
        Call("UpdateShipLookInput", new KeyboardState(keys), true);
        Call("UpdateShipLookInput", new KeyboardState(), true);
    }

    /// <summary>Everything a player acts on, once per frame, as text.</summary>
    public void Parity(string recording, string output, int every, string? packs = null)
    {
        if (packs is not null)
            foreach (string file in Directory.GetFiles(packs, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(work, "look-packs", Path.GetRelativePath(packs, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
        Open(recording, 640, 360, "pbr");
        using var game = _game;
        var replay = Field<BattleReplay>("_benchReplay");
        var session = Field<ConnectionSession>("_session");
        var ships = Field<NativeShipRenderer>("_nativeShipRenderer");
        var poses = Field<IDictionary>("_poses");
        var radii = typeof(Game1).GetProperty("_shipRadiusById", Hidden)!;
        var frames = typeof(Game1).GetMethod("NativeShipFramesFor", Hidden)!;
        var target = typeof(Game1).GetField("_autoTarget", Hidden)!;
        int last = (int)(replay.DurationMicroseconds * 60 / 1_000_000) - 10, switches = 0, mostShips = 0, gone = 0, arrived = 0, hits = 0, targets = 0, sectors = 0, remodelledFrames = 0, packFrames = 0;
        var known = new HashSet<short>();
        short? sector = null;
        var shapes = new SortedDictionary<short, string>();
        using var text = new StreamWriter(output);
        while (replay.Frame < last)
        {
            if (every > 0 && replay.Frame % every == 0) { if (packs is null) Press(Keys.LeftAlt, Keys.L); else Call("ToggleLookPack", 0); switches++; }
            // Bots seldom fire in a short recording, so every tenth frame brings the server's own hit messages.
            if (replay.Frame % 10 == 0 && poses.Count > 0)
            {
                short struck = poses.Keys.Cast<short>().Order().ElementAt(replay.Frame / 10 % poses.Count);
                var at = ((Allegiance.ClientCore.MonoGame.Flight.PredictedPose)poses[struck]!).Position;
                lock (session.Gate)
                {
                    short cluster = session.World.Ships[struck].SectorId;
                    session.World.Apply(new ProjectileHullHit { TargetId = struck, ClusterId = cluster, Radius = 1, Position = at, Normal = new(0, 1, 0), SourceId = struck });
                    session.World.Apply(new ShieldFlare { ShipId = struck, ClusterId = cluster, Offset = new(0, 1, 0) });
                }
            }
            game.RunOneFrame();
            if (replay.Frame % 30 == 0)
            {
                var (view, _, eye) = Field<(Matrix, Matrix, Vector3)>("_frameCamera");
                var facing = new Orientation();
                facing.Set(new SimVec(-view.M13, -view.M23, -view.M33), new SimVec(view.M12, view.M22, view.M32));
                object? pick = Call("CycleTarget", new SimVec(eye.X, eye.Y, eye.Z), facing);
                target.SetValue(game, pick);
                if (pick is not null) targets++;
            }
            var line = new StringBuilder($"{replay.Frame} {replay.FrameStateHash(session)} target={target.GetValue(game)}");
            var ids = poses.Keys.Cast<short>().Order().ToArray();
            foreach (short id in ids)
            {
                var pose = (Allegiance.ClientCore.MonoGame.Flight.PredictedPose)poses[id]!;
                var (points, scale) = ((IReadOnlyList<MdlFrame>?, float))frames.Invoke(game, [id])!;
                line.Append($" | {id} {pose.Position.X:R},{pose.Position.Y:R},{pose.Position.Z:R} r={((IDictionary)radii.GetValue(game)!)[id]:R} s={scale:R} f=");
                foreach (var point in points ?? []) line.Append(point.Name).Append('@').AppendJoin(',', point.Position.Select(v => v.ToString("R"))).Append(';');
            }
            foreach (DictionaryEntry shape in Field<IDictionary>("_shieldEllipseById")) shapes[(short)shape.Key] = shape.Value!.ToString()!;
            line.Append(" shields ").AppendJoin(';', shapes);
            foreach (string list in new[] { "_pendingHullHits", "_pendingShieldFlares" })
                foreach (object hit in Field<IList>(list)) { line.Append(" hit ").Append(hit); hits++; }
            text.WriteLine(line);
            mostShips = Math.Max(mostShips, ids.Length);
            gone += known.Except(ids).Count(); arrived += ids.Except(known).Count();
            known = [.. ids];
            if (replay.ViewedSector != sector) { sector = replay.ViewedSector; sectors++; }
            if (packs is not null && Field<LookPackArt?>("_lookPackArt") is { Ready: > 0 }) packFrames++;
            if (Field<IDictionary>("_nativeShipRefById").Values.Cast<object?>().Any(r => r?.ToString()?.Contains("Remodelled") == true)) remodelledFrames++;
        }
        Console.WriteLine($"MA020_BATTLE frames={replay.Frame} switches={switches} framesWithRemodels={remodelledFrames} framesWithPackArt={packFrames} mostShips={mostShips} arrived={arrived} gone={gone} views={sectors} targets={targets} hits={hits} shieldShapes={shapes.Count} remodels={ships.LoadedFor(ShipLook.Remodelled)}");
    }

    /// <summary>LA1 - SDL's hidden driver never resizes its surface, and MonoGame first makes it 800x480: every later pixel outside that is
    /// not drawn. This makes the first one large enough.</summary>
    private static void FirstSurface(int width, int height)
    {
        foreach (var (name, value) in new[] { ("DefaultBackBufferWidth", width), ("DefaultBackBufferHeight", height) })
        {
            var field = typeof(GraphicsDeviceManager).GetField(name, BindingFlags.Static | BindingFlags.Public)!;
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(GraphicsDeviceManager).TypeHandle);
            var write = new System.Reflection.Emit.DynamicMethod("Write" + name, null, [typeof(int)], typeof(GraphicsDeviceManager), true);
            var il = write.GetILGenerator();
            il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0); il.Emit(System.Reflection.Emit.OpCodes.Stsfld, field); il.Emit(System.Reflection.Emit.OpCodes.Ret);
            write.Invoke(null, [value]);
        }
    }

    /// <summary>LA1 - what each graphics setting costs in this scene, with the drawing finished before the clock stops.</summary>
    private void Cost(string size, bool single, bool upscale, Action settle, Func<Action?, double> frame, Action<string> save)
    {
        var finish = Finish();
        var u = Field<UpscalingSettings>("_upscaling");
        var ships = Field<NativeShipRenderer>("_nativeShipRenderer");
        if (ships.Look != ShipLook.Remodelled) Press(Keys.LeftAlt, Keys.L);
        settle();
        var materials = Field<HdMaterialRenderer>("_hdMaterials");
        // Best runs before each of them: a busy machine drifts. A recording lasts ten minutes at most, so the single settings are a run of their own.
        (string Name, QualityState Quality)[] cases = single
            ? [("effects low", new() { Effects = EffectsDetail.Low }), ("no detailed textures", new() { HdTextures = false }),
                ("simple distant ships", new() { FullShipDetail = false }), ("HD lighting", new() { HdLighting = true })]
            : [.. new[] { QualityPreset.High, QualityPreset.Medium, QualityPreset.Low }.Select(p => (p.ToString(), QualityPresets.Of(p)))];
        var than = new QualityState();
        if (upscale)   // the same preset drawn at its own size and at a lower one
        {
            than = QualityPresets.Of(QualityPreset.Medium);
            cases = [("Medium at 67 %", than with { Upscaling = UpscalingMode.FSR1 }), ("Medium at 50 %", than with { Upscaling = UpscalingMode.FSR1 })];
        }
        double Measure(QualityState quality, FsrPreset preset = FsrPreset.Quality)
        {
            Field<UpscalingSettings>("_upscaling").Preset = preset;
            Call("ApplyQuality", quality, null);
            settle();
            var ms = new List<double>();
            for (int i = 0; i < 90; i++)
            {
                finish();
                long start = Stopwatch.GetTimestamp();
                frame(null);
                finish();
                ms.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            return ms.Order().ElementAt(45);
        }
        Measure(new());   // everything for the first time
        foreach (var (name, quality) in cases)
        {
            var (best, other) = (new List<double>(), new List<double>());
            long memory = 0, bestMemory = 0;
            for (int round = 0; round < 3; round++)
            {
                best.Add(Measure(than));
                bestMemory = materials.ResidentBytes;
                other.Add(Measure(quality, name.Contains("50 %") ? FsrPreset.Performance : FsrPreset.Quality));
                memory = materials.ResidentBytes;
            }
            save("cost-" + name.Replace(' ', '-').Replace("%", ""));
            if (Field<IDictionary>("_poses").Count < 30) throw new InvalidOperationException("the recording ended before " + name + " was measured");
            Console.WriteLine($"LA1_COST {size} {name}: {(upscale ? "at its own size" : "Best")} {string.Join(' ', best.Select(m => m.ToString("F2")))} ms, this {string.Join(' ', other.Select(m => m.ToString("F2")))} ms, "
                + $"median difference {other.Order().ElementAt(1) - best.Order().ElementAt(1):+0.00;-0.00} ms, detailed textures {bestMemory >> 20} -> {memory >> 20} MiB");
        }
    }

    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)] private delegate IntPtr GetProc(string name);
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)] private delegate void Nothing();
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)] private delegate IntPtr Text(uint name);
    private static Action Finish()
    {
        var sdl = System.Runtime.InteropServices.NativeLibrary.Load("libSDL2-2.0.so.0");
        var proc = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<GetProc>(System.Runtime.InteropServices.NativeLibrary.GetExport(sdl, "SDL_GL_GetProcAddress"));
        var text = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<Text>(proc("glGetString"));
        Console.WriteLine("LA1_COST renderer: " + System.Runtime.InteropServices.Marshal.PtrToStringAnsi(text(0x1F01)));
        var call = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<Nothing>(proc("glFinish"));
        return () => call();
    }

    public void Fleet(string output, string size, string[] options)
    {
        Directory.CreateDirectory(output);
        int[] window = size.Split('x').Select(int.Parse).ToArray();
        string mode = options.FirstOrDefault(o => o is "pbr" or "classic" or "off") ?? "pbr";
        string hud = options.Contains("modern-hud") ? "modern" : "classic";
        int count = options.Select(o => int.TryParse(o, out int n) ? n : 0).Append(0).Max() is var n and > 0 ? n : 36;
        bool far = options.Contains("far");   // distant sprites instead of models
        if (options.Contains("cost")) FirstSurface(window[0], window[1]);
        Open(WriteReplay(), window[0], window[1], mode);
        if (far) Field<VisualOptions>("_visuals").SetToggle(VisualFlags.ShipFullDetailKey, false);
        using var game = _game;
        var skins = Field<HudSkinSwitcher>("_hudSkins");
        skins.Request(hud); skins.ApplyPending();
        var ships = Field<NativeShipRenderer>("_nativeShipRenderer");
        var materials = Field<HdMaterialRenderer>("_hdMaterials");
        var session = Field<ConnectionSession>("_session");
        var core = StaticCore.Load(IgcReader.Parse(AssetSources.ReadAllBytes(AssetSources.Artwork, "PCore001.igc")));
        lock (session.Gate) typeof(ClientWorld).GetProperty("MissionCore")!.SetValue(session.World, core);
        var civs = (IDictionary)typeof(ClientWorld).GetField("_sideCivilizations", Hidden)!.GetValue(session.World)!;
        foreach (short side in new short[] { 0, 1 }) civs[side] = new ClientWorld.SideCivilization((short)(side * 17 + 1), false);

        // One ship of each type the two sides can own, on a grid in front of the camera; the rest repeat.
        var hulls = HdPrewarm.ModelsFor(core, [1, 18]).Where(m => m.Ship).Select(m => core.HullTypes.Values.First(h => string.Equals(h.ModelName?.Trim(), m.Stem, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(h => h.ModelName).OrderBy(h => h.Length).ToArray();
        var (view, _, eye) = Field<(Matrix, Matrix, Vector3)>("_frameCamera");
        Vector3 forward = new(-view.M13, -view.M23, -view.M33), up = new(view.M12, view.M22, view.M32), right = new(view.M11, view.M21, view.M31);
        var launch = typeof(ClientWorld).GetMethod("ApplyLocalTrainingLaunch", Hidden)!;
        int columns = 9, rows = (count + columns - 1) / columns;
        for (int i = 0; i < count; i++)
        {
            var hull = hulls[i % hulls.Length];
            short id = (short)(100 + i);
            float away = far ? 5200 : 330, spread = away / 330;
            var place = eye + forward * away + right * ((i % columns - (columns - 1) / 2f) * 52 * spread) + up * ((i / columns - (rows - 1) / 2f) * 46 + 12) * spread;
            session.World.Apply(new ExportShip { ShipId = id, SideId = (short)(i % 2), HullId = hull.HullId, CharacterName = "Ship" + i });
            var facing = new Orientation(); facing.Set(new SimVec(0.62f, -0.2f, 0.74f));
            launch.Invoke(session.World, [(short)1, ServerShipUpdate.FromValues(id, 0, default, 0, new SimVec(place.X, place.Y, place.Z), facing, SimVec.Zero, [0, 0, 0], 1, 1, 1, 1, 1, 0, 0)]);
        }
        // The target pane shows its own picture of a ship.
        var pick = hulls.First(h => string.Equals(h.ModelName?.Trim(), "fig05", StringComparison.OrdinalIgnoreCase));
var kinds = typeof(Game1).GetNestedType("TargetKind", BindingFlags.NonPublic | BindingFlags.Public)!;
        var targetType = typeof(Game1).GetNestedType("AutopilotTarget", BindingFlags.NonPublic | BindingFlags.Public)!;
        var make = targetType.GetConstructors().Single(c => c.GetParameters().Length > 1);
        object?[] values = make.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
        values[0] = Enum.Parse(kinds, "Ship"); values[1] = (short)(100 + Array.IndexOf(hulls, pick) % count); values[2] = "Target";
        Set("_autoTarget", make.Invoke(values));
        double Frame(Action? before = null)
        {
            long start = Stopwatch.GetTimestamp();
            before?.Invoke();
            game.RunOneFrame();
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        var refs = Field<IDictionary>("_nativeShipRefById");
        int Shown(string look) => refs.Values.Cast<object?>().Count(r => r?.ToString()?.Contains("Look = " + look) == true);
        int InView()
        {
            var (v, p, e) = Field<(Matrix, Matrix, Vector3)>("_frameCamera");
            return Field<IDictionary>("_poses").Values.Cast<Allegiance.ClientCore.MonoGame.Flight.PredictedPose>().Count(pose =>
            {
                var clip = Vector4.Transform(new Vector4(pose.Position.X - e.X, pose.Position.Y - e.Y, pose.Position.Z - e.Z, 1), v * p);
                return clip.W > 0 && Math.Abs(clip.X) < clip.W && Math.Abs(clip.Y) < clip.W;
            });
        }
        void Save(string name)
        {
            var gd = game.GraphicsDevice;
            var pixels = new Color[window[0] * window[1]];
            gd.GetBackBufferData(pixels);
            for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
            Write(pixels, window, Path.Combine(output, $"{name}-{size}-{mode}-{hud}{(far ? "-far" : "")}"));
        }
        bool Busy() => Field<IDictionary, NativeShipRenderer>(ships, "_lookJobs").Count > 0 || Field<IDictionary, NativeShipRenderer>(ships, "_lookQueue").Count > 0
            || Field<IDictionary, HdMaterialRenderer>(materials, "_jobs").Count > 0;
        void Settle() { long start = Stopwatch.GetTimestamp(); int quiet = 0; while ((quiet < 20 || Stopwatch.GetElapsedTime(start).TotalSeconds < 3.5) && Stopwatch.GetElapsedTime(start).TotalSeconds < 40) { Frame(); Thread.Sleep(2); quiet = Busy() ? 0 : quiet + 1; } }
        void Print(string what, List<double> ms) => Console.WriteLine($"MA020_TIME {size} {mode} {what}: median {ms.Order().ElementAt(ms.Count / 2):F1} ms, worst {ms.Max():F1} ms (frame {ms.IndexOf(ms.Max()) + 1} of {ms.Count})");
        List<double> Frames(int number) => Enumerable.Range(0, number).Select(_ => Frame()).ToList();

        if (options.Contains("cost"))   // LA1
        {
            Cost(size, options.Contains("single"), options.Contains("upscale"), Settle, Frame, Save);
            return;
        }
        Settle();
        Print("classic, no switch", Frames(60));
        Console.WriteLine($"MA020_FLEET {InView()} ships in view, {hulls.Length} types, remodels loaded {ships.LoadedFor(ShipLook.Remodelled)}, hd {materials.ResidentBytes / 1048576.0:F0} MiB");
        Save("1-classic");
        void Switch(string what, string look)
        {
            double press = 0;
            var ms = new List<double> { Frame(() => { long at = Stopwatch.GetTimestamp(); Press(Keys.LeftAlt, Keys.L); press = Stopwatch.GetElapsedTime(at).TotalMilliseconds; }) };
            Console.WriteLine($"MA020_TIME the key press itself, with the saved profile: {press:F1} ms");
            int first = 0, all = 0;
            for (int i = 2; i < 400 && (all == 0 || i < all + 60); i++)
            {
                ms.Add(Frame());
                int other = refs.Count - Shown(look);
                if (first == 0 && Shown(look) > 0) first = i;
                if (all == 0 && other == 0) all = i;
            }
            Console.WriteLine($"MA020_TIME {what}: first ten frames {string.Join(' ', ms.Take(10).Select(m => m.ToString("F0")))}");
            Print($"{what}, first ship after {first} and all after {all} frames", ms);
        }
        Switch("first switch to remodelled", "Remodelled");
        Save("2-switched");
        Settle();
        Print("remodelled, no switch", Frames(60));
        Console.WriteLine($"MA020_FLEET shown remodelled {Shown("Remodelled")}, classic {Shown("Classic")}, hd {materials.ResidentBytes / 1048576.0:F0} MiB, look graphics memory {ships.LoadedFor(ShipLook.Remodelled).Bytes / 1048576.0:F0} MiB");
        Save("3-remodelled");
        var (toClassic, toRemodelled) = (new List<double>(), new List<double>());
        for (int i = 0; i < 10; i++)
        {
            var into = i % 2 == 0 ? toClassic : toRemodelled;
            into.Add(Frame(() => Press(Keys.LeftAlt, Keys.L)));
            into.AddRange(Frames(20));
        }
        Print("5 later switches to classic", toClassic);
        Print("5 later switches to remodelled", toRemodelled);
        Settle();
        // SK5 — the sky goes with the ships. How long until it is whole again, and what the frames cost meanwhile.
        void SkySwitch(string what, string picture)
        {
            var ms = new List<double>(); long start = Stopwatch.GetTimestamp(); double whole = 0;
            ms.Add(Frame(() => Press(Keys.LeftAlt, Keys.L)));
            Save(picture + "-at-once");
            string tier = Field<string>("_skyTier");
            while (Stopwatch.GetElapsedTime(start).TotalSeconds < 3)
            {
                ms.Add(Frame());
                if (whole == 0 && (tier != "procedural" || Field<Allegiance.ClientCore.MonoGame.Rendering.Sky.ProceduralSkyRenderer>("_proceduralSky").Settled)) whole = Stopwatch.GetElapsedTime(start).TotalSeconds;
            }
            Print($"sky {what}: now {tier}, whole after {whole:F2} s; first ten {string.Join(' ', ms.Take(10).Select(m => m.ToString("F0")))}; over 16.7 ms: {ms.Count(m => m > 16.7)}", ms);
            Save(picture);
        }
        for (int round = 1; round <= 2; round++) { SkySwitch("to classic", $"5-sky-classic-{round}"); SkySwitch("to remodelled", $"6-sky-remodelled-{round}"); }
        Settle();
        Set("_graphicsSettingsVisible", true); Set("_graphicsRow", 24);
        Frame(); Frame(); Save("4-menu");
        Set("_graphicsSettingsVisible", false);
        long before = GC.GetTotalMemory(true); long hd = materials.ResidentBytes; var look = ships.LoadedFor(ShipLook.Remodelled);
        for (int i = 0; i < 100; i++) { Press(Keys.LeftAlt, Keys.L); Frame(); }
        Settle();
        Console.WriteLine($"MA020_LEAK 50 switches there and back: heap {(GC.GetTotalMemory(true) - before) / 1048576.0:+0.0;-0.0} MiB, HD maps {(materials.ResidentBytes - hd) / 1048576.0:+0.0;-0.0;0} MiB, look {(look == ships.LoadedFor(ShipLook.Remodelled) ? "same" : "CHANGED")}");
        Console.WriteLine($"MA020_SAVED {IntroPreferences.Load().ShipLook ?? "classic"}");
    }

    private void Write(Color[] pixels, int[] window, string file)
    {
        File.WriteAllBytes(file + ".png", CapturePngSaver.Encode(pixels, window[0], window[1]));
        using var picture = new Microsoft.Xna.Framework.Graphics.Texture2D(_game.GraphicsDevice, window[0], window[1]);
        picture.SetData(pixels);
        using var jpeg = File.Create(file + ".jpg");
        picture.SaveAsJpeg(jpeg, window[0], window[1]);
    }

    public void Hangar(string output, string size, string hud)
    {
        Directory.CreateDirectory(output);
        int[] window = size.Split('x').Select(int.Parse).ToArray();
        using var client = new HangarClient(work, window, hud);
        _game = client.Game;
        var game = _game;
        void Until(Func<bool> done, double seconds) => client.Until(done, seconds);
        client.OpenLoadout();
        void Save(string name)
        {
            Set("_hullPreviewSpin", 0.8f);
            game.RunOneFrame();
            var pixels = new Color[window[0] * window[1]];
            game.GraphicsDevice.GetBackBufferData(pixels);
            for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
            Write(pixels, window, Path.Combine(output, $"hangar-{name}-{size}-{hud}"));
        }
        Save("classic");
        var ships = Field<NativeShipRenderer>("_nativeShipRenderer");
        int revision = ships.ShownRevision;
        Press(Keys.LeftAlt, Keys.L);
        Until(() => ships.ShownRevision > revision, 10);
        Save("remodelled");
        Press(Keys.LeftAlt, Keys.L);
        revision = ships.ShownRevision;
        Until(() => ships.ShownRevision > revision, 10);
        Console.WriteLine($"MA020_HANGAR docked={Field<bool>("_dockedActive")} look={ships.Look}");
    }

    private static T Field<T, TOwner>(TOwner owner, string name) => (T)typeof(TOwner).GetField(name, Hidden)!.GetValue(owner)!;

    /// <summary>The own ship alone in a sector, for ten minutes.</summary>
    private string WriteReplay()
    {
        string recording = Path.Combine(work, "fleet.alr");
        using var writer = new BinaryWriter(new GZipStream(File.Create(recording), CompressionLevel.Fastest));
        writer.Write("P729RPL2");
        void Packet(long us, byte[] message)
        {
            var packet = FedPacket.Pack(message);
            writer.Write(us); writer.Write(packet.Length); writer.Write(packet);
        }
        var pose = ServerShipUpdate.FromValues(7, 0, default, 0, SimVec.Zero, Orientation.Identity, SimVec.Zero, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1);
        Packet(0, new ExportShip { ShipId = 7, SideId = 0, HullId = 1, CharacterName = "Pilot" }.Encode());
        Packet(0, new SetCluster { Ship = pose, SectorId = 1 }.Encode());
        Packet(590_000_000, new Ping().Encode());
        return recording;
    }
}
