using System.Diagnostics;
using System.Text.Json.Nodes;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-031 — the VR vignette and snap turn, both off until chosen, and the way
/// back from a headset that failed. The last test runs the real game through all of it.</summary>
public sealed class MA031VrComfortTests
{
    private static readonly VrStereoFrame Headset = new(
        new VrEyeView(Quaternion.CreateFromYawPitchRoll(0.1f, -0.2f, 0.05f), new Vector3(0.068f, 0.02f, -0.1f), -0.86f, 0.8f, 0.82f, -0.86f),
        new VrEyeView(Quaternion.CreateFromYawPitchRoll(0.1f, -0.2f, 0.05f), new Vector3(0.132f, 0.02f, -0.1f), -0.8f, 0.86f, 0.82f, -0.86f), 480, 534);

    private static void Near(Vector3 expected, Vector3 actual, float within = 1e-5f) =>
        Assert.True(Vector3.Distance(expected, actual) < within, $"expected {expected}, got {actual}");

    // ── the options ──────────────────────────────────────────────────────────

    [Fact]
    public void Both_options_are_off_until_a_player_chooses_and_are_saved_for_that_player()
    {
        var folder = Directory.CreateTempSubdirectory("ma031-");
        try
        {
            string file = Path.Combine(folder.FullName, "player.json");
            var prefs = IntroPreferences.Load(file);
            Assert.Equal((VrVignetteLevel.Off, false), (prefs.VrVignette, prefs.VrSnapTurn));
            prefs.VrVignette = VrVignetteLevel.Medium;
            prefs.VrSnapTurn = true;
            prefs.Save(file);
            prefs = IntroPreferences.Load(file);
            Assert.Equal((VrVignetteLevel.Medium, true), (prefs.VrVignette, prefs.VrSnapTurn));

            // A strength this version does not know is off, not a crash.
            var json = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            string key = json.Single(p => p.Key.Equals("VrVignette", StringComparison.OrdinalIgnoreCase)).Key;
            json[key] = 9;
            File.WriteAllText(file, json.ToJsonString());
            prefs = IntroPreferences.Load(file);
            Assert.Equal((VrVignetteLevel.Off, true), (prefs.VrVignette, prefs.VrSnapTurn));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void The_strength_steps_through_all_four_both_ways()
    {
        VrVignetteLevel[] up = [VrVignetteLevel.Low, VrVignetteLevel.Medium, VrVignetteLevel.High, VrVignetteLevel.Off];
        var level = VrVignetteLevel.Off;
        foreach (var next in up) Assert.Equal(next, level = VrVignette.Step(level, 1));
        foreach (var next in up.Reverse().Skip(1).Append(VrVignetteLevel.Off)) Assert.Equal(next, level = VrVignette.Step(level, -1));
    }

    // ── the vignette ─────────────────────────────────────────────────────────

    [Fact]
    public void Each_strength_is_darker_and_narrower_than_the_one_below_and_clear_at_the_centre()
    {
        VrVignette.Look[] looks = [VrVignette.For(VrVignetteLevel.Low), VrVignette.For(VrVignetteLevel.Medium), VrVignette.For(VrVignetteLevel.High)];
        foreach (var look in looks)
        {
            Assert.Equal(0f, VrVignette.DarknessAt(look, look.ClearDegrees));
            Assert.Equal(look.Darkness, VrVignette.DarknessAt(look, look.DarkDegrees), 5);
            Assert.Equal(look.Darkness, VrVignette.DarknessAt(look, 120f), 5);
            for (float d = 0; d < 60; d++) Assert.True(VrVignette.DarknessAt(look, d + 1) >= VrVignette.DarknessAt(look, d));
        }
        for (float d = 0; d < 90; d++)
            Assert.True(VrVignette.DarknessAt(looks[0], d) <= VrVignette.DarknessAt(looks[1], d)
                && VrVignette.DarknessAt(looks[1], d) <= VrVignette.DarknessAt(looks[2], d));
    }

    [Fact]
    public void The_rings_have_no_gap_and_every_point_is_as_dark_as_its_angle()
    {
        var look = VrVignette.For(VrVignetteLevel.High);
        var (vertices, indices) = VrVignette.Mesh(look);
        Assert.Equal(VrVignette.VertexCount, vertices.Length);
        Assert.Equal(VrVignette.TriangleCount * 3, indices.Length);
        foreach (var vertex in vertices)
        {
            float degrees = MathHelper.ToDegrees(MathF.Acos(Vector3.Dot(Vector3.Normalize(vertex.Position), Vector3.Forward)));
            Assert.InRange(vertex.Color.A / 255f, VrVignette.DarknessAt(look, degrees) - 0.005f, VrVignette.DarknessAt(look, degrees) + 0.005f);
            Assert.Equal((0, 0, 0), (vertex.Color.R, vertex.Color.G, vertex.Color.B));
        }
        // Every edge is shared by two triangles, but for the innermost and the outermost ring's.
        var edges = new Dictionary<(short, short), int>();
        for (int i = 0; i < indices.Length; i += 3)
            foreach (var (a, b) in new[] { (indices[i], indices[i + 1]), (indices[i + 1], indices[i + 2]), (indices[i + 2], indices[i]) })
            {
                var edge = a < b ? (a, b) : (b, a);
                edges[edge] = edges.GetValueOrDefault(edge) + 1;
            }
        float inner = vertices.Min(v => v.Position.Z), outer = vertices.Max(v => v.Position.Z);
        foreach (var (edge, count) in edges)
        {
            float a = vertices[edge.Item1].Position.Z, b = vertices[edge.Item2].Position.Z;
            bool border = Math.Abs(a - b) < 1e-4f && (Math.Abs(a - inner) < 1e-4f || Math.Abs(a - outer) < 1e-4f);
            Assert.Equal(border ? 1 : 2, count);
        }
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(15, 12, 0)]
    [InlineData(30, 0, 0.5)]
    [InlineData(45, 0, 1)]
    [InlineData(0, 21, 0.5)]
    [InlineData(0, 30, 1)]
    [InlineData(30, 30, 1)]
    [InlineData(200, 200, 1)]
    public void Hard_turns_and_hard_acceleration_ask_for_it(float turn, float acceleration, float wanted) =>
        Assert.Equal(wanted, VrVignetteMotion.Wanted(turn, acceleration), 4);

    [Theory]
    [InlineData(30)]
    [InlineData(90)]
    [InlineData(144)]
    public void It_comes_and_goes_at_the_same_pace_at_every_frame_rate(int rate)
    {
        var motion = new VrVignetteMotion();
        float yaw = 0f, dt = 1f / rate;
        void Fly(float degreesPerSecond, float seconds)
        {
            for (int i = 0; i < (int)MathF.Round(seconds * rate); i++)
            {
                yaw += MathHelper.ToRadians(degreesPerSecond) * dt;
                motion.Step(1, Matrix.CreateRotationY(yaw), Vector3.Zero, dt);
            }
        }
        Fly(0f, 0.5f);
        Assert.Equal(0f, motion.Amount);
        Fly(60f, 0.2f);
        Assert.InRange(motion.Amount, 0.7f, 0.9f);
        Fly(60f, 0.6f);
        Assert.InRange(motion.Amount, 0.98f, 1f);
        Fly(0f, 0.4f);
        Assert.InRange(motion.Amount, 0.3f, 0.45f);
        Fly(0f, 3f);
        Assert.Equal(0f, motion.Amount);
    }

    [Fact]
    public void Straight_acceleration_brings_it_and_steady_speed_does_not()
    {
        var motion = new VrVignetteMotion();
        for (int i = 0; i <= 60; i++) motion.Step(1, Matrix.Identity, new Vector3(0, 0, -36f * i / 60f), 1f / 60f);
        Assert.True(motion.Amount > 0.95f);
        for (int i = 0; i < 240; i++) motion.Step(1, Matrix.Identity, new Vector3(0, 0, -36f), 1f / 60f);
        Assert.Equal(0f, motion.Amount);
    }

    [Fact]
    public void A_jump_or_a_new_ship_is_not_motion()
    {
        var motion = new VrVignetteMotion();
        motion.Step(1, Matrix.Identity, Vector3.Zero, 1f / 60f);
        motion.Step(1, Matrix.CreateRotationY(MathHelper.Pi), Vector3.Zero, 1f / 60f);
        Assert.Equal(0f, motion.Amount);
        motion.Step(1, Matrix.CreateRotationY(MathHelper.Pi), new Vector3(100, 0, 0), 1f / 60f);
        Assert.Equal(0f, motion.Amount);
        motion.Step(2, Matrix.CreateRotationY(MathHelper.Pi + 0.02f), new Vector3(100.5f, 0, 0), 1f / 60f);
        Assert.Equal(0f, motion.Amount);
        motion.Step(2, Matrix.CreateRotationY(MathHelper.Pi), new Vector3(float.NaN, 0, 0), 1f / 60f);
        Assert.True(float.IsFinite(motion.Amount));
    }

    // ── snap turn ────────────────────────────────────────────────────────────

    [Fact]
    public void A_step_turns_both_eyes_about_the_head_and_keeps_them_one_head()
    {
        var snap = new VrSnapTurn();
        Assert.Equal(Headset, snap.Apply(Headset));
        snap.Turn(1, Headset);
        var turned = snap.Apply(Headset);
        var right = Matrix.CreateRotationY(MathHelper.ToRadians(-VrSnapTurn.StepDegrees));
        foreach (var (before, after) in new[] { (Headset.Left, turned.Left), (Headset.Right, turned.Right) })
        {
            Near(Vector3.Transform(Vector3.Transform(Vector3.Forward, before.Orientation), right), Vector3.Transform(Vector3.Forward, after.Orientation));
            Assert.Equal((before.AngleLeft, before.AngleRight, before.AngleUp, before.AngleDown), (after.AngleLeft, after.AngleRight, after.AngleUp, after.AngleDown));
        }
        Assert.True(Vector3.Transform(Vector3.Forward, turned.Left.Orientation).X > Vector3.Transform(Vector3.Forward, Headset.Left.Orientation).X);
        // The head has not moved in the cockpit, and the eyes are as far apart as before.
        Near((Headset.Left.Position + Headset.Right.Position) / 2f, (turned.Left.Position + turned.Right.Position) / 2f);
        Assert.Equal(Vector3.Distance(Headset.Left.Position, Headset.Right.Position), Vector3.Distance(turned.Left.Position, turned.Right.Position), 5);
        Assert.Equal((Headset.EyeWidth, Headset.EyeHeight), (turned.EyeWidth, turned.EyeHeight));
    }

    [Fact]
    public void Twelve_steps_or_a_step_back_give_exactly_the_headsets_view_again()
    {
        var snap = new VrSnapTurn();
        for (int i = 0; i < 12; i++) snap.Turn(1, Headset);
        Assert.Equal(Headset, snap.Apply(Headset));
        snap.Turn(-1, Headset);
        Assert.Equal(-1, snap.Steps);
        snap.Turn(1, Headset);
        Assert.False(snap.Active);
        Assert.Equal(Headset, snap.Apply(Headset));
        snap.Turn(1, Headset);
        snap.Reset();
        Assert.Equal(Headset, snap.Apply(Headset));
    }

    [Fact]
    public void After_a_quarter_turn_leaning_forward_moves_the_view_the_way_the_player_looks()
    {
        var snap = new VrSnapTurn();
        for (int i = 0; i < 3; i++) snap.Turn(1, Headset);
        Near(Vector3.Right, snap.Point(Vector3.Forward));
        Near(snap.Place(Vector3.Zero) + Vector3.Right * 0.1f, snap.Place(Vector3.Forward * 0.1f));
    }

    [Fact]
    public void The_menu_pointer_hits_what_the_player_sees_it_point_at()
    {
        var snap = new VrSnapTurn();
        snap.Turn(1, Headset);
        var turned = snap.Apply(Headset);
        // A hand 30 cm ahead of the left eye points the way that eye looks: so it does after the turn.
        var look = Vector3.Transform(Vector3.Forward, Headset.Left.Orientation);
        var hand = Headset.Left.Position + look * 0.3f;
        var turnedLook = Vector3.Transform(Vector3.Forward, turned.Left.Orientation);
        Near(turnedLook, snap.Point(look));
        Near(turned.Left.Position + turnedLook * 0.3f, snap.Place(hand));
    }

    [Fact]
    public void The_keys_joystick_buttons_and_stick_clicks_exist_and_the_view_is_turned_by_nothing_else()
    {
        var actions = InputActionCatalog.Definitions.Where(a => a.Name is "VrSnapLeft" or "VrSnapRight").ToArray();
        Assert.Equal(2, actions.Length);
        Assert.Equal("Turn VR view left", JoystickBindingPage.CommandLabel(JoystickCommand.VrSnapLeft));
        Assert.Equal("Turn VR view right", JoystickBindingPage.CommandLabel(JoystickCommand.VrSnapRight));
        foreach (var profile in VrActionCatalog.Bindings.Select(b => b.Profile).Distinct())
        {
            var bindings = VrActionCatalog.Bindings.Where(b => b.Profile == profile).ToArray();
            var recentre = bindings.Where(b => b.Action == VrActionCatalog.Recenter).Select(b => b.Path).ToArray();
            if (recentre.Length == 0) continue;
            Assert.Contains(bindings.Single(b => b.Action == VrActionCatalog.SnapLeft).Path, recentre);
            Assert.Contains(bindings.Single(b => b.Action == VrActionCatalog.SnapRight).Path, recentre);
        }
    }

    // ── the fallback ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData((int)VrStop.Headset)]
    [InlineData((int)VrStop.ImagesNotCreated)]
    [InlineData((int)VrStop.ImagesLost)]
    public void The_message_says_what_happened_that_the_game_goes_on_and_how_to_try_again(int why)
    {
        string text = VrFallbackNotice.Text((VrStop)why, "Ctrl + Home");
        Assert.StartsWith("VR is off: ", text);
        Assert.Contains("The game goes on", text);
        Assert.EndsWith("Press Ctrl + Home to try VR again.", text);
        Assert.DoesNotContain("Press", VrFallbackNotice.Text((VrStop)why, null));
        Assert.True(text.Length <= 125, text);
    }

    [Fact]
    public void A_dropped_headset_is_told_once_and_another_can_be_attached()
    {
        var told = new List<VrStop>();
        var pacing = new Pacing();
        var host = new VrFrameSinkHost(pacing, _ => { }) { Stopped = told.Add };
        var first = new Sink { Frame = Headset };
        host.Attach(first);
        host.UseStickClicksForSnapTurn(true);
        Assert.True(first.StickClicks);
        host.Abandon("test", VrStop.ImagesLost);
        host.Abandon("again", VrStop.ImagesNotCreated);
        host.Submit(1, 1, default);
        host.UseStickClicksForSnapTurn(false);
        Assert.Null(host.BeginFrame());
        Assert.Equal([VrStop.ImagesLost], told);
        Assert.True(first.Disposed && first.StickClicks && pacing.FixedTimeStep);

        var second = new Sink { Frame = Headset };
        host.Attach(second);
        Assert.False(pacing.FixedTimeStep);
        Assert.Equal(Headset, host.BeginFrame());
        second.Throw = true;
        Assert.Null(host.BeginFrame());
        Assert.Equal([VrStop.ImagesLost, VrStop.Headset], told);

        var third = new Sink { Throw = true };
        host.Attach(third);
        host.UseStickClicksForSnapTurn(true);
        Assert.False(host.Attached);
        Assert.Equal(3, told.Count);

        // Closing the game is not a failure.
        host.Attach(new Sink());
        host.Dispose();
        Assert.Equal(3, told.Count);
    }

    /// <summary>The real game and a loopback server with a fake headset, Classic and Modern:
    /// the HUD's light is untouched by the vignette in both eyes; snap turn leaves the ship,
    /// aim and command alone; images that cannot be created, or are lost before, during or
    /// after the scene, leave the match running flat, with one message and a working retry;
    /// neither option allocates. The proof prints each miss.</summary>
    [SkippableFact, Trait("Requires", "Gpu"), Trait("Requires", "Artwork"), Trait("Tier", "Live")]
    public async Task The_game_keeps_the_hud_the_ship_and_the_match_through_both_options_and_every_failure()
    {
        Require.Artwork();
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo != null && !File.Exists(Path.Combine(repo.FullName, "AllegianceCore.slnx"))) repo = repo.Parent;
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var output = Directory.CreateTempSubdirectory("ma031-");
        try
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                WorkingDirectory = repo!.FullName, RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { Path.Combine(repo.FullName, "tools", "ma031-vr-comfort-proof", "bin", configuration, "net10.0",
                    "ma031-vr-comfort-proof.dll"), output.FullName }
            };
            start.Environment["SDL_VIDEODRIVER"] = "offscreen";
            start.Environment["ALSOFT_DRIVERS"] = "null";
            start.Environment["LIBGL_ALWAYS_SOFTWARE"] = "1";
            using var child = Process.Start(start)!;
            var stdout = child.StandardOutput.ReadToEndAsync();
            var stderr = child.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            try { await child.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { child.Kill(true); Assert.Fail("VR comfort proof timed out"); }
            string log = await stdout + await stderr;
            Require.GraphicsDevice(log);
            Assert.True(child.ExitCode == 0, log);
            Assert.Contains("MA031_PASS", log);
            Assert.Contains("after all of it: and it stays", log);
        }
        finally { output.Delete(true); }
    }

    private sealed class Pacing : IVrPacingTarget
    {
        public bool FixedTimeStep { get; set; } = true;
        public TimeSpan InactiveSleep { get; set; } = TimeSpan.FromMilliseconds(20);
        public void DisableVsync() { }
    }

    private sealed class Sink : IVrFrameSink
    {
        public VrStereoFrame? Frame { get; init; }
        public bool Throw { get; set; }
        public bool StickClicks { get; private set; }
        public bool Disposed { get; private set; }
        public bool Failed => false;
        public VrStereoFrame? BeginFrame() => Throw ? throw new InvalidOperationException("boom") : Frame;
        public void SubmitFrame(int backBufferWidth, int backBufferHeight, VrEyeImages eyes) { }
        public void UseStickClicksForSnapTurn(bool on) { if (Throw) throw new InvalidOperationException("boom"); StickClicks = on; }
        public void Dispose() => Disposed = true;
    }
}
