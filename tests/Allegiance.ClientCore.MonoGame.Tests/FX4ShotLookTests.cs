using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Visual;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>FX4 — the shot looks behind <c>visuals.shots.look</c>: the setting, its key and row, a style and a colour for every
/// projectile type, the numbers of distance and time, the committed shader, and (on a graphics device) the drawn result. No test
/// here touches a player profile.</summary>
public sealed class FX4ShotLookTests
{
    private static readonly string Repo = FindRepo();

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo");
    }

    // ── the setting ─────────────────────────────────────────────────────

    [Fact]
    public void Electric_is_the_default_and_every_unknown_value_falls_back_to_it()
    {
        // The owner chose look A on 2026-12-24.
        Assert.Equal(ShotLook.Arc, ShotLookShape.Of(null));
        var options = new VisualOptions();
        Assert.Equal(ShotLook.Arc, ShotLookShape.Of(options));
        foreach (int index in new[] { -1, 3, 99 })
        {
            options.SetChoice(VisualFlags.ShotLookKey, 0);
            Assert.Equal(ShotLook.Classic, ShotLookShape.Of(options));
            options.SetChoice(VisualFlags.ShotLookKey, index);
            Assert.Equal(ShotLook.Arc, ShotLookShape.Of(options));
        }
        // An unknown name at the start is refused with a warning and leaves the stored choice.
        var stored = JsonSerializer.Deserialize<VisualOptions>("""{"shots.look":"b"}""");
        Assert.Equal(ShotLook.Plasma, ShotLookShape.Of(VisualOptions.Resolve(stored, "shots.look=c", out var warnings)));
        Assert.Single(warnings);
        Assert.Equal(Enum.GetValues<ShotLook>().Length, VisualFlags.Find(VisualFlags.ShotLookKey)!.Choices!.Length);
        // A choice nobody made is not written.
        Assert.DoesNotContain("shots.look", JsonSerializer.Serialize(new VisualOptions()));
    }

    [Theory]
    [InlineData("classic", ShotLook.Classic)]
    [InlineData("a", ShotLook.Arc)]
    [InlineData("B", ShotLook.Plasma)]
    public void A_look_is_chosen_by_name_and_survives_the_profile(string name, ShotLook look)
    {
        Assert.Equal(look, ShotLookShape.Of(VisualOptions.Resolve(null, "shots.look=" + name, out var warnings)));
        Assert.Empty(warnings);
        var profile = JsonSerializer.Deserialize<VisualOptions>($$"""{"shots.look":"{{name}}"}""")!;
        Assert.Equal(look, ShotLookShape.Of(profile));
        Assert.Equal(look, ShotLookShape.Of(JsonSerializer.Deserialize<VisualOptions>(JsonSerializer.Serialize(profile))));
        foreach (string bad in new[] { "\"d\"", "7", "true", "null" })
        {
            var read = JsonSerializer.Deserialize<VisualOptions>($$"""{"shots.look":{{bad}},"viewRange":12000}""")!;
            Assert.Equal(ShotLook.Arc, ShotLookShape.Of(read));
            Assert.Equal(12000f, read.ViewRange);
        }
    }

    [Theory]
    [InlineData(InputLayout.Port)]
    [InlineData(InputLayout.Native)]
    public void Alt_O_is_free_in_both_layouts(InputLayout layout)
    {
        var chord = new KeyBinding(Keys.O, InputModifiers.Alt);
        var map = new ActionMap(InputActionCatalog.For(true), layout);
        Assert.Equal(chord, map.BindingOf(InputActionCatalog.CycleShotLook));
        Assert.True(map.IsDownMostSpecific(new KeyboardState(Keys.LeftAlt, Keys.O), InputActionCatalog.CycleShotLook));
        Assert.Single(map.Definitions, d => map.BindingOf(d.Name) == chord || map.AlternatesOf(d.Name).Contains(chord));
        // Native's own map does not use it (O is VK 79).
        Assert.DoesNotContain(DefaultInputMap.ParseKeyMap(DefaultInputMap.EmbeddedText), b => b.Vk == 79 && b.Modifiers == InputModifiers.Alt);
    }

    [Fact]
    public void The_options_page_shows_the_row()
    {
        var options = new VisualOptions();
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, true, .1f, Visuals: options);
        var menu = new OptionsMenuModel();
        menu.Row0 = menu.Rows(state).ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
        menu.Activate(state);
        foreach (string name in new[] { "Original", "New", "Flowing plasma" })
        {
            options.SetChoice(VisualFlags.ShotLookKey, Array.IndexOf(["Original", "New", "Flowing plasma"], name));
            Assert.Contains(menu.Rows(state), r => r.Label.StartsWith("Weapon shots: " + name + " - "));
        }
    }

    // ── every projectile type ───────────────────────────────────────────

    private static Color[] Pixels(string art, string stem, out int width, out int height)
    {
        var t = MdlTextureDecoder.Decode(File.ReadAllBytes(Path.Combine(art, stem + "bmp.mdl")), flipVertical: true);
        (width, height) = (t.Width, t.Height);
        var pixels = new Color[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(t.Rgba[4 * i], t.Rgba[4 * i + 1], t.Rgba[4 * i + 2]);
        return pixels;
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Every_projectile_type_has_a_look_and_a_colour()
    {
        Require.Artwork();
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        int models = 0;
        foreach (var (id, type) in core.ProjectileTypes)
        {
            var visual = ProjectileVisual.Resolve(type);
            if (visual.Kind == ProjectileVisualKind.Model)
            {
                // 3D rounds keep their model; the laser cannons' get a glow over it, the rock and the drone's round do not.
                models++;
                var glow = ShotStyle.Of(visual, ShotArt.Default, (-10f, 90f));
                Assert.Equal(visual.ModelName.StartsWith("dn_ptlas", StringComparison.OrdinalIgnoreCase), glow is { Over: true, Heart: 0f });
                continue;
            }
            Assert.True(visual.Kind is ProjectileVisualKind.Billboard or ProjectileVisualKind.Directional, $"type {id} is a {visual.Kind}");
            var pixels = Pixels(art, visual.TextureName, out int w, out int h);
            var ring = ShotStyle.RingOf(visual.TextureName);
            var picture = ring is { } r ? ShotArt.RingFromPixels(pixels, w, h, r.Ring) : ShotArt.FromPixels(pixels, w, h);
            Assert.True(picture != ShotArt.Default, $"type {id}: no colour in {visual.TextureName}");
            var style = ShotStyle.Of(visual, picture);
            Assert.True(style is not null, $"type {id}");
            var s = style.Value;
            Assert.InRange(MathF.Max(s.Main.X, MathF.Max(s.Main.Y, s.Main.Z)), 0.9f, 1.001f);
            Assert.Equal(visual.Kind == ProjectileVisualKind.Directional ? ShotForm.Streak : ring is null ? ShotForm.Ball : ShotForm.Ring, s.Form);
            // The size players know: a streak as long as classic's, anything else inside classic's picture.
            if (s.Form == ShotForm.Streak) Assert.Equal(visual.Radius, s.HalfLength);
            else Assert.InRange(s.Radius * MathF.Max(1f, s.SecondRing), 0.14f * visual.Radius, MathF.Max(0.4f, 0.7072f * visual.Radius));
            Assert.InRange(s.Pace, 0.35f, 1f);
        }
        Assert.True(models < 10 && core.ProjectileTypes.Count > 90);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Only_the_nanites_are_repair_rings()
    {
        Require.Artwork();
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        int seen = 0;
        foreach (var part in core.PartTypes.Values)
        {
            if (part.Type is not DataPartTypeIGC.Weapon weapon || !core.ProjectileTypes.TryGetValue(weapon.ProjectileTypeId, out var type)) continue;
            bool repair = ShotStyle.Of(ProjectileVisual.Resolve(type), ShotArt.Default) is { Repair: true };
            Assert.True(repair == part.Name.Contains("Nanite"), part.Name);
            if (repair) seen++;
        }
        Assert.True(seen >= 3);
    }

    [Fact]
    public void A_shot_takes_its_colour_from_its_picture()
    {
        static ShotArt Of(params Color[] bright) => ShotArt.FromPixels([.. Enumerable.Repeat(Color.Black, 64 - bright.Length), .. bright], 8, 8);
        var red = Of(Enumerable.Repeat(new Color(180, 30, 20), 12).ToArray()).Main;
        Assert.True(red.X > 0.95f && red.X > 4 * red.Z);
        var white = Of(Enumerable.Repeat(new Color(220, 220, 220), 12).ToArray()).Main;
        Assert.True(MathF.Min(white.X, white.Y) > 0.7f);
        // Nothing to read is never black.
        Assert.Equal(ShotArt.Default, ShotArt.FromPixels([], 0, 0));
        Assert.Equal(ShotArt.Default, Of());
    }

    // ── time and distance ───────────────────────────────────────────────

    [Fact]
    public void A_shot_starts_and_ends_without_a_pop_and_never_outlives_itself()
    {
        foreach (float life in new[] { 0.1635f, 0.5f, 2f })
        {
            for (float age = 0f; age < life; age += 0.001f)
            {
                Assert.InRange(ShotLookShape.Life(age, life), 0f, 1f);
                Assert.InRange(MathF.Abs(ShotLookShape.Life(age + 0.001f, life) - ShotLookShape.Life(age, life)), 0f, 0.05f);
            }
            Assert.Equal(1f, ShotLookShape.Life(life * 0.5f, life));
            foreach (float after in new[] { 0f, 0.01f, 5f }) Assert.Equal(0f, ShotLookShape.Life(life + after, life));
        }
    }

    [Fact]
    public void Distance_takes_the_light_away_without_a_step()
    {
        foreach (var style in new[] { new ShotStyle(ShotForm.Streak, 1.25f, 15f, Vector3.One, Vector3.One), new(ShotForm.Ring, 3f, 0f, Vector3.One, Vector3.One), new(ShotForm.Ball, 2f, 0f, Vector3.One, Vector3.One) })
        {
            // A shot too small to be seen in classic is gone here too.
            Assert.Equal(0f, ShotLookShape.Far(style, 0.15f), 3);
            Assert.Equal(1f, ShotLookShape.Far(style, 40f), 3);
            for (float px = 0.1f; px < 60f; px *= 1.02f)
            {
                Assert.InRange(ShotLookShape.Far(style, px * 1.02f) - ShotLookShape.Far(style, px), 0f, 0.04f);
                Assert.InRange(ShotLookShape.Detail(px * 1.02f) - ShotLookShape.Detail(px), 0f, 0.06f);
            }
        }
    }

    [Fact]
    public void The_flash_is_short_and_small_and_the_pilots_own_is_dim()
    {
        for (float distance = 1f; distance < 800f; distance += 3f)
            for (float age = 0f; age < 0.12f; age += 0.005f)
            {
                float own = ShotLookShape.Flash(age, distance, true), other = ShotLookShape.Flash(age, distance, false);
                Assert.InRange(own, 0f, 0.4f);
                Assert.True(own <= other * 0.5f);
                if (age >= ShotLookShape.FlashSeconds || distance <= 8f || distance >= ShotLookShape.FlashDistance) Assert.Equal(0f, other);
                // At most a fifth of a cockpit's 60 degrees of height, whatever the shot.
                Assert.InRange(ShotLookShape.FlashRadius(50f, distance) / distance, 0f, 1f / 28f + 1e-5f);
            }
    }

    [Fact]
    public void A_ring_is_never_seen_from_its_edge_and_never_jumps()
    {
        foreach (var direction in new[] { Vector3.Right, Vector3.Forward, Vector3.Up, Vector3.Normalize(new Vector3(1f, 0.4f, -2f)) })
            for (float x = -60f; x < 60f; x += 0.5f)
            {
                var eye = direction * x + Vector3.Normalize(new Vector3(0.3f, 1f, 0.5f)) * 40f;
                Vector3 last = default;
                for (float t = 0f; t < 2f; t += 1f / 60f)
                {
                    var axis = ShotLookRenderer.RingAxis(eye, direction, t, 0.3f);
                    Assert.Equal(1f, axis.Length(), 3);
                    Assert.True(MathF.Abs(Vector3.Dot(axis, Vector3.Normalize(eye))) > 0.4f);
                    if (last != default) Assert.True(Vector3.Dot(axis, last) > 0.98f);
                    last = axis;
                }
            }
    }

    // ── the shader file and the drawn result ────────────────────────────

    [Fact]
    public void The_committed_shader_belongs_to_its_source()
    {
        byte[] source = File.ReadAllBytes(Path.Combine(Repo, "src/Allegiance.ClientCore.Game/Shaders/ShotLook.fx"));
        string content = Path.Combine(Repo, "src/Allegiance.ClientCore.MonoGame", ShotLookRenderer.ShaderPath);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(source)), File.ReadAllText(content.Replace(".ogl.mgfxo", ".fx.sha256")).Trim());
        string compiled = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(content));
        foreach (string part in new[] { "StreakArc", "StreakPlasma", "StreakFar", "RingArc", "RingPlasma", "RingFar", "BallArc", "BallPlasma", "BallFar", "Flash" })
            Assert.Contains(part, compiled);
    }

    /// <summary>On a graphics device, both looks and the Low form: a line is at least 1.5 pixels wide at 1080, 1440 and 2160
    /// lines, a far shot does not flicker, a laser seen end on is a round light, a hull hides what is behind it, a frame of 400
    /// shots allocates nothing, and (with artwork) every type shows its own colour.</summary>
    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task Every_look_keeps_the_rules_when_drawn()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string tool = Path.Combine(Repo, "tools/fx4-shot-proof/bin", configuration, "net10.0/fx4-shot-proof.dll");
        Skip.IfNot(File.Exists(tool), "tools/build-tools.sh has not built fx4-shot-proof");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { WorkingDirectory = Repo, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(tool); start.ArgumentList.Add("check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("FX4 check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("FX4_CHECK_PASS", output);
    }
}
