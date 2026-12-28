using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Model;
using Allegiance.Core;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>AL1 — the aleph looks behind <c>visuals.aleph.look</c>: the setting, its key and row, the shapes against the real
/// entrance, the type colours, the clock, the committed shader, and (on a graphics device) the drawn result. No test here
/// touches a player profile: the options live in memory.</summary>
public sealed class AL1AlephLookTests
{
    private static readonly AlephLook[] New = [AlephLook.Well, AlephLook.Spiral, AlephLook.Bent];
    private static readonly string Repo = FindRepo();

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo");
    }

    // ── the setting ─────────────────────────────────────────────────────

    [Fact]
    public void The_well_is_the_default_and_every_unknown_value_falls_back_to_it()
    {
        // AL2 — the owner chose look A on 2026-12-24.
        Assert.Equal(AlephLook.Well, AlephLookShape.Of(null));
        Assert.Equal("New", VisualOptions.DescribeValue(VisualFlags.Find(VisualFlags.AlephLookKey)!, null));
        var options = new VisualOptions();
        Assert.Equal(AlephLook.Well, AlephLookShape.Of(options));
        foreach (int index in new[] { -1, 4, 99 })
        {
            options.SetChoice(VisualFlags.AlephLookKey, 0);
            Assert.Equal(AlephLook.Classic, AlephLookShape.Of(options));
            options.SetChoice(VisualFlags.AlephLookKey, index);
            Assert.Equal(AlephLook.Well, AlephLookShape.Of(options));
        }
        // An unknown name at the start is refused with a warning and leaves the stored choice.
        var stored = JsonSerializer.Deserialize<VisualOptions>("""{"aleph.look":"classic"}""");
        Assert.Equal(AlephLook.Classic, AlephLookShape.Of(VisualOptions.Resolve(stored, "aleph.look=d", out var warnings)));
        Assert.Single(warnings);
        // The names and the enum are the same list in the same order.
        Assert.Equal(Enum.GetValues<AlephLook>().Length, VisualFlags.Find(VisualFlags.AlephLookKey)!.Choices!.Length);
    }

    [Theory]
    [InlineData("classic", AlephLook.Classic)]
    [InlineData("a", AlephLook.Well)]
    [InlineData("B", AlephLook.Spiral)]
    [InlineData("c", AlephLook.Bent)]
    public void A_look_is_chosen_by_name_and_survives_the_profile(string name, AlephLook look)
    {
        var profile = JsonSerializer.Deserialize<VisualOptions>($$"""{"aleph.look":"{{name}}"}""")!;
        Assert.Equal(look, AlephLookShape.Of(profile));
        string saved = JsonSerializer.Serialize(profile);
        Assert.Contains($"\"aleph.look\":\"{name.ToLowerInvariant()}\"", saved);
        Assert.Equal(look, AlephLookShape.Of(JsonSerializer.Deserialize<VisualOptions>(saved)));
        // A word or a type the setting does not know counts as never chosen, and does not break the rest of the profile.
        foreach (string bad in new[] { "\"d\"", "7", "true", "null" })
        {
            var read = JsonSerializer.Deserialize<VisualOptions>($$"""{"aleph.look":{{bad}},"viewRange":12000}""")!;
            Assert.Equal(AlephLook.Well, AlephLookShape.Of(read));
            Assert.Equal(12000f, read.ViewRange);
        }
    }

    [Fact]
    public void A_profile_keeps_a_choice_and_never_writes_one_nobody_made()
    {
        string path = Path.Combine(Path.GetTempPath(), "al2-" + Guid.NewGuid().ToString("N"), "player.json");
        try
        {
            // An old profile: other visuals were saved before the looks existed.
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """{"visuals":{"radialVisibility":true,"viewRange":12000,"aleph.glimpse":true}}""");
            var profile = IntroPreferences.Load(path);
            Assert.Equal(AlephLook.Well, AlephLookShape.Of(profile.Visuals));
            // Changing something else must not turn the default into a choice.
            profile.Visuals!.SetToggle(VisualFlags.AlephGlimpseKey, false);
            profile.Save(path);
            Assert.DoesNotContain(VisualFlags.AlephLookKey, File.ReadAllText(path));
            Assert.Contains("\"viewRange\": 12000", File.ReadAllText(path));

            // classic, chosen, survives loading, the launch override and later saves; so does the default's own name.
            foreach (var look in new[] { AlephLook.Classic, AlephLook.Well })
            {
                profile = IntroPreferences.Load(path);
                profile.Visuals!.SetChoice(VisualFlags.AlephLookKey, (int)look);
                profile.Save(path);
                profile = IntroPreferences.Load(path);
                Assert.Equal(AlephLook.Spiral, AlephLookShape.Of(VisualOptions.Resolve(profile.Visuals, "aleph.look=b", out _)));
                profile.Visuals!.SetToggle(VisualFlags.SubtleDustKey, false);
                profile.Save(path);
                Assert.Equal(look, AlephLookShape.Of(IntroPreferences.Load(path).Visuals));
                Assert.Contains($"\"aleph.look\": \"{(look == AlephLook.Well ? "a" : "classic")}\"", File.ReadAllText(path));
            }
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Theory]
    [InlineData(HudStyle.Classic)]
    [InlineData(HudStyle.Modern)]
    public void The_options_page_shows_and_steps_the_look_in_both_hud_styles(HudStyle style)
    {
        Assert.Equal(style, new HudSettings { Style = style }.Style);
        var options = new VisualOptions();
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, true, .1f, Visuals: options);
        var menu = new OptionsMenuModel();
        menu.Row0 = menu.Rows(state).ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
        menu.Activate(state);
        Assert.Contains(menu.Rows(state), r => r.Label.StartsWith("Aleph look: New - "));   // nothing chosen yet
        foreach (string name in new[] { "Original", "New", "Gas spiral", "Bent space" })
        {
            options.SetChoice(VisualFlags.AlephLookKey, Array.IndexOf(["Original", "New", "Gas spiral", "Bent space"], name));
            Assert.Contains(menu.Rows(state), r => r.Label.StartsWith("Aleph look: " + name + " - "));
        }
        Assert.Equal(OptionsMenuModel.OptionsCommand.ToggleVisualFlag, menu.CommandForHotkey('Y', state));
        Assert.Equal(VisualFlags.AlephLookKey, menu.VisualKeyAt(menu.Row0, state));
        Assert.Single(VisualFlags.Definitions, d => d.Hotkey == 'Y');
    }

    [Theory]
    [InlineData(InputLayout.Port)]
    [InlineData(InputLayout.Native)]
    public void Alt_Y_was_free_in_both_layouts(InputLayout layout)
    {
        var chord = new KeyBinding(Keys.Y, InputModifiers.Alt);
        var map = new ActionMap(InputActionCatalog.For(true), layout);
        Assert.Equal(chord, map.BindingOf(InputActionCatalog.CycleAlephLook));
        Assert.Single(map.Definitions, d => map.BindingOf(d.Name) == chord || map.AlternatesOf(d.Name).Contains(chord));
        // Native's own map does not use it (Y is VK 89), and the plain Y actions do not fire with it.
        Assert.DoesNotContain(DefaultInputMap.ParseKeyMap(DefaultInputMap.EmbeddedText), b => b.Vk == 89 && b.Modifiers == InputModifiers.Alt);
        Assert.True(map.IsDownMostSpecific(new KeyboardState(Keys.LeftAlt, Keys.Y), InputActionCatalog.CycleAlephLook));
    }

    // ── size, countdown, colours ────────────────────────────────────────

    [Fact]
    public void The_drawn_throat_is_the_circle_that_takes_a_ship_through()
    {
        // Native's trigger is the disc of the warp's raw radius (Igc/modelIGC.cpp:127-130). One unit is the drawn rim.
        Assert.Equal(1f / Sector.WarpVisualScale, AlephLookShape.Entrance, 5);
        Assert.Equal(WarpRenderer.VisualScaleMultiplier, Sector.WarpVisualScale);
        foreach (Func<float, float> wall in new Func<float, float>[] { AlephLookShape.WellZ, AlephLookShape.SpiralZ, AlephLookShape.StreamZ })
        {
            // The wall passes through the crossing plane at the entrance, comes forward outside it and falls back inside it.
            Assert.InRange(wall(AlephLookShape.Entrance), -0.002f, 0.002f);
            for (float r = 0.05f; r < 1f; r += 0.05f) Assert.True(wall(r) > wall(r + 0.05f));
            Assert.InRange(wall(1f), -0.25f, -0.08f);
        }
    }

    [Fact]
    public void The_shader_and_the_simple_meshes_share_one_shape()
    {
        string fx = File.ReadAllText(Path.Combine(Repo, "src/Allegiance.ClientCore.Game/Shaders/AlephLook.fx"));
        string code = File.ReadAllText(Path.Combine(Repo, "src/Allegiance.ClientCore.Game/Rendering/AlephLook.cs"));
        foreach (string name in new[] { "WellZ", "SpiralZ", "StreamZ" })
            Assert.Equal(Regex.Match(fx, $@"float {name}\(float r\) {{ return (.*?); }}").Groups[1].Value,
                Regex.Match(code, $@"float {name}\(float r\) => (.*?);").Groups[1].Value.Replace("f", ""));
    }

    [Fact]
    public void The_bomb_countdown_does_not_know_the_look()
    {
        // effect/alephgeo.cpp:157-186. Eight peaks, then the collapse; the same numbers whatever is drawn around the star.
        for (int i = 0; i <= 420; i++)
        {
            double remaining = 10 - i / 40.0;
            var bomb = new WarpBombVisual.Countdown(remaining, 10, 1);
            float native = WarpVortex.StarScaleCountdown(remaining, 10);
            foreach (var look in Enum.GetValues<AlephLook>())
            {
                var options = new VisualOptions();
                options.SetChoice(VisualFlags.AlephLookKey, (int)look);
                Assert.Equal(native, WarpBombVisual.ResolveStarScale(options, bomb, 1f));
                Assert.Equal(WarpVortex.StarBaseScaleFraction, WarpBombVisual.ResolveStarScale(options, null, 1f));
                Assert.Equal(0f, WarpBombVisual.OptionalPulse(options, bomb, 1));
            }
        }
    }

    [Fact]
    public void A_look_takes_its_colour_from_the_type_texture()
    {
        static AlephPalette Of(params Color[] bright) => AlephPalette.FromPixels([.. Enumerable.Repeat(new Color(4, 0, 0), 500), .. bright]);
        var blue = Of(new Color(60, 120, 220), new Color(40, 90, 200));
        Assert.True(blue.Mid.Z > blue.Mid.Y && blue.Mid.Y > blue.Mid.X);
        Assert.True(blue.Core.Z >= blue.Core.X && blue.Core.X > 0.7f, "the core is nearly white");
        var grey = Of(new Color(200, 200, 200));
        Assert.InRange(grey.Mid.X - grey.Mid.Z, -0.01f, 0.01f);
        Assert.InRange(grey.Edge.X - grey.Edge.Z, -0.01f, 0.01f);
        var red = Of(new Color(220, 60, 40));
        Assert.True(red.Mid.X > 2 * red.Mid.Z);
        // Nothing to read, or a black texture: the default blue, never black.
        foreach (var none in new[] { AlephPalette.FromPixels([]), AlephPalette.FromPixels([Color.Black]) }) Assert.Equal(AlephPalette.Default, none);
    }

    // ── motion, distance, near ──────────────────────────────────────────

    [Fact]
    public void The_flow_is_endless_smooth_and_inwards()
    {
        foreach (double start in new[] { 0.0, 60.9, 3600, 86400 * 3 })
            for (double s = start; s < start + 130; s += 1 / 30.0)
            {
                var from = AlephFlow.Offsets(s); var to = AlephFlow.Offsets(s + 1 / 30.0);
                foreach (var (a, b) in new[] { (from.X, to.X), (from.Y, to.Y), (from.Z, to.Z), (from.W, to.W) })
                {
                    Assert.InRange(a, 0f, 1f);
                    float step = b - a < -0.5f ? b - a + 1f : b - a;     // a wrap is no jump: the texture repeats at 1
                    Assert.InRange(step, 0.0001f, 0.004f);
                }
                float turn = MathHelper.WrapAngle(AlephFlow.Arms(s + 1 / 30.0) - AlephFlow.Arms(s));
                Assert.InRange(turn, 0.001f, 0.01f);
            }
        // The layers do not come back together within a long match.
        var first = AlephFlow.Offsets(0);
        for (double s = 5; s < 3600; s += 0.05)
        {
            static float Off(float a, float b) { float d = MathF.Abs(a - b); return MathF.Min(d, 1f - d); }
            var now = AlephFlow.Offsets(s);
            Assert.False(Off(now.X, first.X) < 0.004f && Off(now.Y, first.Y) < 0.004f && Off(now.Z, first.Z) < 0.004f && Off(now.W, first.W) < 0.004f, $"the picture repeats after {s} s");
        }
    }

    [Fact]
    public void The_noise_has_no_seam()
    {
        var pixels = AlephNoise.Pixels();
        const int size = AlephNoise.Size;
        int inside = 0, seam = 0;
        for (int i = 0; i < size; i++)
            for (int x = 0; x < size; x++)
            {
                int step = Math.Abs(pixels[i * size + x].R - pixels[i * size + (x + 1) % size].R);
                if (x == size - 1) seam = Math.Max(seam, step); else inside = Math.Max(inside, step);
            }
        Assert.InRange(seam, 0, inside);
    }

    [Fact]
    public void Distance_takes_light_and_detail_away_without_a_step()
    {
        foreach (var look in New)
        {
            Assert.Equal(1f, AlephLookRenderer.Fade(look, 170f, 0f), 3);
            Assert.InRange(AlephLookRenderer.Fade(look, 10f, 0f), 0.02f, 0.1f);
            for (float px = 5f; px < 400f; px *= 1.02f)
            {
                Assert.InRange(AlephLookRenderer.Fade(look, px * 1.02f, 0f) - AlephLookRenderer.Fade(look, px, 0f), 0f, 0.03f);
                Assert.InRange(AlephLookRenderer.Detail(px * 1.02f) - AlephLookRenderer.Detail(px), 0f, 0.05f);
            }
        }
        Assert.InRange(AlephLookRenderer.Detail(AlephLookRenderer.FarPixels), 0f, 0.06f);   // the cheaper shader starts there
    }

    [Fact]
    public void Only_the_wells_light_is_turned_down_and_only_away_from_the_near_view()
    {
        static float Left(float pixels, float rims) => AlephLookRenderer.Light(AlephLook.Well, rims) * AlephLookRenderer.Fade(AlephLook.Well, pixels, rims);
        for (float rims = 0.1f; rims <= 40f; rims += 0.1f)
        {
            foreach (var other in new[] { AlephLook.Spiral, AlephLook.Bent }) Assert.Equal(1f, AlephLookRenderer.Light(other, rims));
            float left = Left(100f, rims);
            if (rims <= 4f) Assert.Equal(1f, left, 4);          // up to 1,000 units as the owner saw it
            if (rims >= 6f) Assert.InRange(left, 0f, AlephLookRenderer.WellAway + 0.001f);
            if (rims <= 20f) Assert.True(left > 0.4f);          // still there at 5,000 units
            // No visible step on the way in, no light added, and the same in every window.
            Assert.InRange(left - Left(100f, rims + 0.1f), -0.0001f, 0.05f);
            Assert.InRange(AlephLookRenderer.Light(AlephLook.Well, rims), 0f, 1f);
            Assert.Equal(left, Left(20f, rims));
        }
        Assert.Equal(1f, Left(1000f, 0f));                      // the target pane has no distance
    }

    [Fact]
    public void A_pilot_who_just_arrived_sees_the_own_ship_through_the_matter()
    {
        Assert.Equal(1f, AlephLookRenderer.Opacity(new Vector3(0, 0, -0.5f)));        // in front of the disc, on the way in
        Assert.Equal(1f, AlephLookRenderer.Opacity(new Vector3(0, 0, 2f)));           // far behind it
        Assert.InRange(AlephLookRenderer.Opacity(new Vector3(0, 0, 0.4f)), 0f, 0.2f); // inside, behind the disc: the chase camera on arrival
    }

    [Fact]
    public void The_glimpse_stays_inside_the_real_entrance_of_a_new_look()
    {
        Assert.Equal(AlephGlimpseRenderer.RestingDiscRadiusFactor, AlephLookShape.GlimpseRadiusFactor(AlephLook.Classic));
        foreach (var look in New) Assert.InRange(AlephLookShape.GlimpseRadiusFactor(look), 0.8f, 1f);
    }

    // ── the shader file and the drawn result ────────────────────────────

    [Fact]
    public void The_committed_shader_belongs_to_its_source()
    {
        byte[] source = File.ReadAllBytes(Path.Combine(Repo, "src/Allegiance.ClientCore.Game/Shaders/AlephLook.fx"));
        string content = Path.Combine(Repo, "src/Allegiance.ClientCore.MonoGame", AlephLookRenderer.ShaderPath);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(source)), File.ReadAllText(content.Replace(".ogl.mgfxo", ".fx.sha256")).Trim());
        string compiled = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(content));
        foreach (string part in new[] { "Well", "WellFar", "Spiral", "SpiralFar", "Bent", "BentSky", "SkyTexture", "NoiseTexture" })
            Assert.Contains(part, compiled);
    }

    /// <summary>The real WarpRenderer on a graphics device, shader and simple form: the outline contains the entrance and ends
    /// inside the drawn rim, the side view has a depth and a height, the bomb star grows and collapses, the type colours stay
    /// (with artwork), far away it is dim, the well is about as bright as classic at 1,500, 3,000 and 5,000 units (with artwork),
    /// and a draw allocates nothing.</summary>
    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task Every_look_keeps_the_rules_when_drawn()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string tool = Path.Combine(Repo, "tools/al1-aleph-proof/bin", configuration, "net10.0/al1-aleph-proof.dll");
        Skip.IfNot(File.Exists(tool), "tools/build-tools.sh has not built al1-aleph-proof");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { WorkingDirectory = Repo, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(tool); start.ArgumentList.Add("check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("AL1 check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("AL1_CHECK_PASS", output);
    }
}
