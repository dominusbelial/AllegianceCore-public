using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>FX3 — the looks of shield hits (<c>visuals.shieldHits.look</c>) and of the mining beam (<c>visuals.miningBeam.look</c>): the
/// settings, their keys and rows, the pool's rules, the beam's width, the place on the rock, the committed shader, and (on a
/// graphics device) the drawn result. Profiles are temporary files.</summary>
public sealed class FX3EffectLookTests
{
    private static readonly string Repo = FindRepo();

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo");
    }

    public static TheoryData<string> Keys_ => new() { VisualFlags.ShieldHitsLookKey, VisualFlags.MiningBeamLookKey };
    private static int Look(string key, VisualOptions? options)
        => key == VisualFlags.ShieldHitsLookKey ? (int)EffectLooks.ShieldHits(options) : (int)EffectLooks.MiningBeam(options);

    // ── the settings ────────────────────────────────────────────────────

    [Theory, MemberData(nameof(Keys_))]
    public void A_is_the_default_and_every_unknown_value_falls_back_to_it(string key)
    {
        // The owner chose look A of both on 2026-12-24.
        Assert.Equal(1, Look(key, null));
        Assert.Equal(1, Look(key, new VisualOptions()));
        Assert.Equal("New", VisualOptions.DescribeValue(VisualFlags.Find(key)!, null));
        Assert.Equal(["classic", "a", "b"], VisualFlags.Find(key)!.Choices!);
        var options = new VisualOptions();
        foreach (int index in new[] { -1, 3, 99 })
        {
            options.SetChoice(key, 0);
            Assert.Equal(0, Look(key, options));
            options.SetChoice(key, index);
            Assert.Equal(1, Look(key, options));
        }
        foreach (string bad in new[] { "\"c\"", "7", "true", "null" })
        {
            var read = JsonSerializer.Deserialize<VisualOptions>($$"""{"{{key}}":{{bad}},"viewRange":12000}""")!;
            Assert.Equal(1, Look(key, read));
            Assert.Equal(12000f, read.ViewRange);
        }
        // An unknown name at the start is refused with a warning and leaves the stored choice.
        var stored = JsonSerializer.Deserialize<VisualOptions>($$"""{"{{key}}":"b"}""");
        Assert.Equal(2, Look(key, VisualOptions.Resolve(stored, key + "=c", out var warnings)));
        Assert.Single(warnings);
        Assert.Equal(1, Look(key, VisualOptions.Resolve(stored, key + "=a", out _)));
    }

    [Theory, MemberData(nameof(Keys_))]
    public void A_profile_keeps_a_choice_and_never_writes_one_nobody_made(string key)
    {
        string path = Path.Combine(Path.GetTempPath(), "fx3-" + Guid.NewGuid().ToString("N"), "player.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """{"visuals":{"viewRange":12000}}""");
            var profile = IntroPreferences.Load(path);
            profile.Visuals!.SetToggle(VisualFlags.AlephGlimpseKey, false);
            profile.Save(path);
            Assert.DoesNotContain(key, File.ReadAllText(path));
            foreach (int look in new[] { 2, 1, 0 })
            {
                profile = IntroPreferences.Load(path);
                profile.Visuals!.SetChoice(key, look);
                profile.Save(path);
                Assert.Equal(look, Look(key, IntroPreferences.Load(path).Visuals));
                Assert.Contains($"\"{key}\": \"{VisualFlags.Find(key)!.Choices![look]}\"", File.ReadAllText(path));
            }
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Theory]
    [InlineData(HudStyle.Classic)]
    [InlineData(HudStyle.Modern)]
    public void The_options_page_shows_both_rows_in_both_hud_styles(HudStyle style)
    {
        Assert.Equal(style, new HudSettings { Style = style }.Style);
        var options = new VisualOptions();
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, true, .1f, Visuals: options);
        var menu = new OptionsMenuModel();
        menu.Row0 = menu.Rows(state).ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
        menu.Activate(state);
        foreach (var (key, label) in new[] { (VisualFlags.ShieldHitsLookKey, "Shield hits: "), (VisualFlags.MiningBeamLookKey, "Mining beam: ") })
            for (int look = 0; look < 3; look++)
            {
                options.SetChoice(key, look);
                Assert.Contains(menu.Rows(state), r => r.Label.StartsWith(label + VisualFlags.Find(key)!.ChoiceNames![look]));
            }
    }

    [Theory]
    [InlineData(InputLayout.Port)]
    [InlineData(InputLayout.Native)]
    public void Alt_H_and_Alt_D_were_free_in_both_layouts(InputLayout layout)
    {
        var map = new ActionMap(InputActionCatalog.For(true), layout);
        var native = DefaultInputMap.ParseKeyMap(DefaultInputMap.EmbeddedText);
        foreach (var (action, key) in new[] { (InputActionCatalog.CycleShieldHitsLook, Keys.H), (InputActionCatalog.CycleMiningBeamLook, Keys.D) })
        {
            var chord = new KeyBinding(key, InputModifiers.Alt);
            Assert.Equal(chord, map.BindingOf(action));
            Assert.Single(map.Definitions, d => map.BindingOf(d.Name) == chord || map.AlternatesOf(d.Name).Contains(chord));
            Assert.DoesNotContain(native, b => b.Vk == (int)key && b.Modifiers == InputModifiers.Alt);
            Assert.True(map.IsDownMostSpecific(new KeyboardState(Keys.LeftAlt, key), action));
        }
    }

    // ── shield hits ─────────────────────────────────────────────────────

    private static bool Emit(ShieldFlareParticles pool, short ship) => pool.Emit(ship, SimVec.Zero, new Orientation(), new SimVec(0f, 0f, 10f), new SimVec(10f, 6f, 12f), 10f, 12f);

    [Fact]
    public void Four_hits_a_ship_and_native_s_time_hold_for_every_look()
    {
        // WinTrek/trekigc.cpp:1626 and effect/thinggeo.cpp:1290-1304. The looks draw this list and nothing else.
        var pool = new ShieldFlareParticles();
        for (int i = 0; i < 6; i++) Emit(pool, 5);
        Emit(pool, 6);
        var views = new List<ShieldFlareView>();
        pool.CopyTo(views);
        Assert.Equal(4, views.Count(v => v.Target == 5));
        Assert.Equal(4, views.Where(v => v.Target == 5).Select(v => v.Seed).Distinct().Count());
        Assert.Equal(pool.Enumerate(), views);   // classic gets the same hits in the same order
        pool.Update(0.74f); views.Clear(); pool.CopyTo(views);
        Assert.Equal(5, views.Count);
        pool.Update(0.02f); views.Clear(); pool.CopyTo(views);
        Assert.Empty(views);
    }

    [Fact]
    public void A_patch_lies_on_the_shield_that_the_classic_lens_uses()
    {
        var facing = new Orientation(); facing.Set(new SimVec(0.6f, 0.2f, -0.7f));
        var ellipse = new SimVec(9f, 5f, 14f);
        foreach (var from in new[] { new Vector3(1f, 0.2f, 0.1f), new Vector3(0f, 1f, 0f), new Vector3(-0.3f, -0.6f, 0.8f) })
        {
            var hit = new ShieldFlareView(new SimVec(100f, 50f, -20f), default, 0.8f, facing, new SimVec(100f + from.X * 9f, 50f + from.Y * 9f, -20f + from.Z * 9f), ellipse, 14f, 14f);
            var world = ShieldHitRenderer.PatchWorld(hit, new Vector3(100f, 50f, -20f));
            foreach (var p in new[] { Vector3.UnitZ, Vector3.Normalize(new(0.4f, 0f, 1f)), Vector3.Normalize(new(-0.2f, 0.5f, 1f)) })
            {
                var at = Vector3.TransformNormal(p, world);
                var local = facing.TimesInverse(new SimVec(at.X, at.Y, at.Z));
                Assert.Equal(1f, local.X * local.X / 81f + local.Y * local.Y / 25f + local.Z * local.Z / 196f, 3);
            }
            // Its middle is the point of the lens's middle.
            var lens = ShieldFlareCapMath.TransformCapPosition(new SimVec(0f, 0f, -1f), facing, hit.Center, hit.HitWorldPos, ellipse, 14f, 14f);
            var middle = Vector3.TransformNormal(Vector3.UnitZ, world);
            Assert.True((new Vector3(lens.X - 100f, lens.Y - 50f, lens.Z + 20f) - middle).Length() < 0.05f, $"{lens} {middle}");
        }
        // Wide on a fighter, narrow on a capital ship, never below the lens.
        Assert.True(ShieldHitRenderer.HalfAngle(12f) > ShieldHitRenderer.HalfAngle(80f));
        Assert.True(ShieldHitRenderer.HalfAngle(400f) >= MathHelper.ToRadians(30f));
    }

    // ── the beam ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1080)]
    [InlineData(1440)]
    [InlineData(2160)]
    public void The_beam_has_the_same_share_of_every_picture_and_a_least_width(int height)
    {
        float scale = height / 1080f;
        foreach (float distance in new[] { 50f, 200f, 500f, 1500f, 3000f, 8000f })
        {
            float At(int h) => MiningBeamShape.LineWidth(0.9f, 1.2f * h / 2f / distance, h).Pixels;
            Assert.Equal(At(1080) * scale, At(height), 3);
            Assert.True(At(height) >= 1.5f * scale - 1e-4f);
        }
        Assert.Equal(1.5f, MiningBeamShape.LineWidth(0.9f, 0.001f, 480).Pixels);   // a small window keeps the least width
        Assert.True(MiningBeamShape.LineWidth(0.9f, 0.001f, height).Light is > 0.4f and < 1f);
        Assert.Equal(1f, MiningBeamShape.Fade(3000f));
        Assert.Equal(0f, MiningBeamShape.Fade(9000f));
    }

    /// <summary>A round body of radius 1 in triangles.</summary>
    private static RayMesh Ball()
    {
        var points = new List<Vector3>(); var order = new List<uint>();
        const int n = 24;
        for (int a = 0; a <= n; a++)
            for (int b = 0; b <= n; b++)
            {
                float u = MathHelper.Pi * a / n, v = MathHelper.TwoPi * b / n;
                points.Add(new(MathF.Sin(u) * MathF.Cos(v), MathF.Cos(u), MathF.Sin(u) * MathF.Sin(v)));
                if (a == n || b == n) continue;
                uint i = (uint)(a * (n + 1) + b);
                order.AddRange([i, i + 1, i + n + 1, i + 1, i + n + 2, i + n + 1]);
            }
        return new RayMesh(points, points, order);
    }

    [Fact]
    public void The_beam_ends_on_the_drawn_rock_and_touches_nothing_beside_it()
    {
        var ball = Ball();
        var turn = NativeAsteroidResolver.NoseFlip * Matrix.CreateFromYawPitchRoll(0.7f, 1.1f, -0.4f);
        var rock = new Vector3(30f, -20f, -200f);
        var along = Vector3.Normalize(rock);
        // On the rock: at its near side, facing the miner.
        Assert.True(ball.Enter(turn, 60f, rock, Vector3.Zero, along, 400f, out float distance, out var normal));
        Assert.InRange(distance, rock.Length() - 60.5f, rock.Length() - 59f);
        Assert.True(Vector3.Dot(normal, along) < -0.95f);
        // Out of native's reach: no contact.
        Assert.False(ball.Enter(turn, 60f, rock, Vector3.Zero, along, 100f, out _, out _));
        // Beside the rock: no contact.
        var beside = Vector3.Normalize(rock + Vector3.Up * 75f);
        Assert.False(ball.Enter(turn, 60f, rock, Vector3.Zero, beside, 400f, out _, out normal));
        Assert.Equal(Vector3.Zero, normal);
        // From inside, only the way in counts, not the far side.
        Assert.False(ball.Enter(turn, 60f, rock, rock, along, 400f, out _, out _));
    }

    [Fact]
    public void Sparks_drift_on_but_the_beam_stops_with_mining()
    {
        var tracker = new MiningBeamTracker(); var views = new List<MiningBeam>();
        for (int i = 0; i <= 60; i++) tracker.Report(4, new(0, 0, 0), new(0, 0, -20), Vector3.Backward, 15f, 10 + i / 60.0);
        tracker.Gather(11.0, Vector3.Zero, views);
        Assert.True(Assert.Single(views) is { Active: true, Touches: true, Since: 10.0, Until: 11.0 });
        tracker.Gather(12.0, Vector3.Zero, views);
        Assert.True(Assert.Single(views) is { Active: false, Touches: false });
        tracker.Gather(11.0 + MiningBeamTracker.Drift + 0.1, Vector3.Zero, views);
        Assert.Empty(views);
        // Off the rock there is a beam, and nothing that flies off.
        tracker.Report(4, new(0, 0, 0), new(0, 0, -100), Vector3.Zero, 15f, 20.0);
        tracker.Gather(20.0, Vector3.Zero, views);
        Assert.True(Assert.Single(views) is { Active: true, Touches: false } off && off.Normal == Vector3.Zero);
        tracker.Gather(20.0 + MiningBeamTracker.GoesOut + 0.01, Vector3.Zero, views);
        Assert.Empty(views);
    }

    [Fact]
    public void A_beam_comes_up_and_goes_out_without_a_jump()
    {
        var tracker = new MiningBeamTracker(); var views = new List<MiningBeam>();
        var lights = new List<float>();
        for (int i = 0; i <= 120; i++)   // half a second at a quarter of the normal speed
        {
            double now = 10 + i / 240.0;
            if (i <= 60) tracker.Report(4, new(0, 0, 0), new(0, 0, -20), Vector3.Backward, 15f, now);
            tracker.Gather(now, Vector3.Zero, views);
            lights.Add(Assert.Single(views) is { Active: true } beam ? beam.Light : 0f);
        }
        Assert.True(lights[0] is > 0f and < 0.5f);
        Assert.Equal(1f, lights[40]);
        Assert.Equal(1f, lights[60]);
        Assert.Equal(0f, lights[^1]);
        Assert.True(lights.Zip(lights.Skip(1), (a, b) => MathF.Abs(a - b)).Max() < 0.05f);
    }

    [Theory]
    [InlineData(MiningBeamLook.Arc)]
    [InlineData(MiningBeamLook.Drill)]
    public void A_beam_fits_its_buffer_and_repeats_for_the_second_eye(MiningBeamLook look)
    {
        var view = BeamView.From(Matrix.Identity, Matrix.CreatePerspectiveFieldOfView(0.9f, 16f / 9f, 1f, 20000f), 1080);
        var beam = new MiningBeam(3, new(-40f, 0f, -90f), new(80f, 5f, -90f), new(80f, 5f, -90f), Vector3.Left, 60f, true, true, 0, 100);
        foreach (var detail in Enum.GetValues<EffectsDetail>())
        {
            var shape = new MiningBeamShape(1000);
            shape.Add(look, beam, view, 100.0, detail);
            Assert.InRange(shape.Quads, 1, MiningBeamShape.MostQuads);
            var first = shape.Corners[..(shape.Quads * 4)];
            shape.Clear();
            shape.Add(look, beam, view, 100.0, detail);
            Assert.Equal(first, shape.Corners[..(shape.Quads * 4)]);
        }
        var nothing = new MiningBeamShape(1000);
        nothing.Add(MiningBeamLook.Classic, beam, view, 100.0, EffectsDetail.High);
        Assert.Equal(0, nothing.Quads);
    }

    // ── shader and drawn result ─────────────────────────────────────────

    [Fact]
    public void The_committed_shader_belongs_to_its_source()
    {
        byte[] source = File.ReadAllBytes(Path.Combine(Repo, "src/Allegiance.ClientCore.Game/Shaders/ShieldHit.fx"));
        string content = Path.Combine(Repo, "src/Allegiance.ClientCore.MonoGame", ShieldHitRenderer.ShaderPath);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(source)), File.ReadAllText(content.Replace(".ogl.mgfxo", ".fx.sha256")).Trim());
        string compiled = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(content));
        foreach (string part in new[] { "Cells", "Threads", "World", "Eye", "Wave", "Tint", "NoiseTexture" }) Assert.Contains(part, compiled);
    }

    /// <summary>tools/ng2-shield-flares-proof looks-check: hidden by what is in front, no depth written, device state restored, nothing
    /// allocated, four hits show as four and are no white ball, the own ship's are dimmer, the beam's width at 1080, 1440 and 2160.</summary>
    [SkippableFact, Trait("Requires", "Gpu")]
    public async Task Both_effects_keep_the_rules_when_drawn()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string tool = Path.Combine(Repo, "tools/ng2-shield-flares-proof/bin", configuration, "net10.0/ng2-shield-flares-proof.dll");
        Skip.IfNot(File.Exists(tool), "tools/build-tools.sh has not built ng2-shield-flares-proof");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { WorkingDirectory = Repo, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(tool); start.ArgumentList.Add("looks-check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("FX3 check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("FX3_LOOKS_CHECK_PASS", output);
    }
}
