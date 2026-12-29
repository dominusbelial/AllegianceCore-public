using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Diagnostics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.Core;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-020 — the live look switch: its key, its row, the saved choice, and (on a GPU) the switch itself.</summary>
[Collection("LiveNetwork")]
public sealed class MA020LiveLookTests : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Action = InputActionCatalog.SwitchShipLook;
    private static readonly KeyboardState AltL = new(Keys.LeftAlt, Keys.L);
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ma020-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly string? _hud = Environment.GetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS"), _graphics = Environment.GetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS");
    private readonly FieldInfo _store = typeof(KeyBindingStore).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly object? _oldStore;
    private string Profile => Path.Combine(_dir, "player.json");

    public MA020LiveLookTests()
    {
        _oldStore = _store.GetValue(null);
        Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", Path.Combine(_dir, "hud.json"));
        Environment.SetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS", Path.Combine(_dir, "graphics.json"));
    }

    public void Dispose()
    {
        _store.SetValue(null, _oldStore);
        Environment.SetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS", _hud);
        Environment.SetEnvironmentVariable("ALLEGIANCE_GRAPHICS_SETTINGS", _graphics);
        Directory.Delete(_dir, true);
    }

    // ── the key ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(InputLayout.Port)]
    [InlineData(InputLayout.Native)]
    public void Alt_L_is_free_in_both_presets_and_can_be_rebound(InputLayout layout)
    {
        var chord = new KeyBinding(Keys.L, InputModifiers.Alt);
        // Free before the action existed: no action, no second chord, and nothing in native's own map (L is VK 76).
        var before = new ActionMap(InputActionCatalog.For(false), layout);
        Assert.DoesNotContain(before.Definitions, d => before.BindingOf(d.Name) == chord || before.AlternatesOf(d.Name).Contains(chord));
        Assert.DoesNotContain(before.ToHelpGroups().SelectMany(g => g.Entries), e => e.Key == chord.Label);
        Assert.DoesNotContain(DefaultInputMap.ParseKeyMap(DefaultInputMap.EmbeddedText), b => b.Vk == 76 && b.Modifiers == InputModifiers.Alt);

        var map = new ActionMap(InputActionCatalog.For(true), layout);
        Assert.Equal(chord, map.BindingOf(Action));
        Assert.Single(map.ToHelpGroups().SelectMany(g => g.Entries), e => e.Key == chord.Label);
        // The plain L actions neither fire with it nor lose their key.
        Assert.True(map.IsDownMostSpecific(AltL, Action));
        foreach (string plain in new[] { "LockVector", "ShopLaunch", "LobbyGameFilters" })
        {
            Assert.False(map.IsDownMostSpecific(AltL, plain));
            Assert.True(map.IsDownMostSpecific(new(Keys.L), plain));
        }
        Assert.False(map.IsDownMostSpecific(new(Keys.L), Action));

        Assert.Null(map.SetBinding(Action, new(Keys.F15, InputModifiers.None)));
        var again = new ActionMap(InputActionCatalog.For(true), layout);
        again.ApplyJson(map.ToJson());
        Assert.True(again.IsDownMostSpecific(new(Keys.F15), Action));
        Assert.False(again.IsDownMostSpecific(AltL, Action));
        Assert.Equal("LockVector", map.SetBinding(Action, new(Keys.L, InputModifiers.None)));   // a clash is still reported
    }

    [Fact]
    public void Without_a_pack_the_action_does_not_exist_and_Alt_L_is_L()
    {
        Assert.DoesNotContain(InputActionCatalog.For(false), d => d.Name == Action);
        var map = new ActionMap(InputActionCatalog.For(false));
        Assert.True(map.IsDownMostSpecific(AltL, "LockVector"));
        Assert.DoesNotContain(Action, map.ToJson());
    }

    [Fact]
    public void A_rebound_key_survives_a_session_without_the_pack()
    {
        var with = new ActionMap(InputActionCatalog.For(true));
        with.SetBinding(Action, new(Keys.F15, InputModifiers.None));
        var without = new ActionMap(InputActionCatalog.For(false));
        without.ApplyJson(with.ToJson());
        without.SetBinding("LockVector", new(Keys.F16, InputModifiers.None));
        var back = new ActionMap(InputActionCatalog.For(true));
        back.ApplyJson(without.ToJson());
        Assert.Equal(Keys.F15, back.BindingOf(Action).Key);
        Assert.Equal(Keys.F16, back.BindingOf("LockVector").Key);
        without.ResetToDefaults();
        Assert.DoesNotContain(Action, without.ToJson());
    }

    // ── the saved choice ────────────────────────────────────────────────

    [Fact]
    public void New_and_old_profiles_stay_classic_and_do_not_change()
    {
        Assert.False(IntroPreferences.Load(Profile).Remodelled);
        IntroPreferences.Load(Profile).Save(Profile);
        string old = File.ReadAllText(Profile);
        Assert.DoesNotContain("ShipLook", old, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Remodelled", old, StringComparison.OrdinalIgnoreCase);

        var prefs = IntroPreferences.Load(Profile);
        prefs.Remodelled = true; prefs.Save(Profile);
        Assert.True(IntroPreferences.Load(Profile).Remodelled);
        prefs.Remodelled = false; prefs.Save(Profile);
        Assert.Equal(old, File.ReadAllText(Profile));

        File.WriteAllText(Profile, "{\"Pilot\":\"Old\",\"ShipLook\":\"something else\"}");
        Assert.False(IntroPreferences.Load(Profile).Remodelled);
    }

    // ── the switch in the client ────────────────────────────────────────

    [Theory]
    [InlineData(HudSkinIds.Classic)]
    [InlineData(HudSkinIds.Modern)]
    public void The_key_switches_once_per_press_and_saves_for_this_player(string hud)
    {
        var (game, ships) = NewGame(hud, pack: true);
        void Input(KeyboardState keys, bool focused = true) => Call(game, "UpdateShipLookInput", keys, focused);
        Assert.Equal(ShipLook.Classic, ships.Look);
        for (int i = 0; i < 5; i++) Input(AltL);        // held
        Assert.Equal(ShipLook.Remodelled, ships.Look);
        Assert.True(IntroPreferences.Load(Profile).Remodelled);
        Assert.StartsWith("LOOK: ", Get<string>(game, "_hudSkinNotice"));   // WL1

        // A restart reads it back.
        var (second, restarted) = NewGame(hud, pack: true);
        Call(second, "LoadShipLook");
        Assert.Equal(ShipLook.Remodelled, restarted.Look);

        // Chat, menus and a window in the background use the press up, also when they close while it is held.
        foreach (string field in new[] { "_chatActive", "_graphicsSettingsVisible", "_keyBindVisible", "_mainMenuVisible" })
        {
            Input(new()); Set(game, field, true); Input(AltL);
            Set(game, field, false); Input(AltL);
            Assert.Equal(ShipLook.Remodelled, ships.Look);
        }
        Input(new()); Input(AltL, focused: false); Input(AltL);
        Assert.Equal(ShipLook.Remodelled, ships.Look);
        Input(new()); Input(AltL);
        Assert.Equal(ShipLook.Classic, ships.Look);
        Assert.False(IntroPreferences.Load(Profile).Remodelled);

        // WL1 — the whole look went back to 2000, and the next press brings the new one.
        Assert.True(Get<bool>(game, "_classicEffects"));
        var saved = IntroPreferences.Load(Profile);
        Assert.True(saved.ClassicEffects); Assert.False(saved.NewSoundMix); Assert.False(saved.NewEffects);
        Assert.False(saved.Visuals!.IsOn(VisualFlags.SunKey));
        Input(new()); Input(AltL);
        saved = IntroPreferences.Load(Profile);
        Assert.False(Get<bool>(game, "_classicEffects"));
        Assert.False(saved.ClassicEffects); Assert.True(saved.NewSoundMix); Assert.True(saved.NewEffects); Assert.True(saved.Remodelled);
        Assert.True(saved.Visuals!.IsOn(VisualFlags.SunKey));
    }

    /// <summary>Without a sound device the mixer says "classic". The look key must not save that as the player's choice.</summary>
    [Fact]
    public void Switching_the_look_without_a_sound_device_keeps_the_new_sound_mix()
    {
        var (game, _) = NewGame(HudSkinIds.Modern, pack: true);
        using var services = new Microsoft.Xna.Framework.Content.ContentManager(new Microsoft.Xna.Framework.GameServiceContainer(), "missing-audio-content");
        using var sound = new SoundManager(services, new AudioDevice(() => throw new Microsoft.Xna.Framework.Audio.NoAudioHardwareException("none"), _ => { }));
        Set(game, "_sound", sound); Set(game, "_warpSoundPlanner", new WarpSoundPlanner());
        Call(game, "ApplySoundPreferences", IntroPreferences.Load(Profile));
        for (int i = 0; i < 4; i++) Call(game, "SwitchWholeLook");
        var saved = IntroPreferences.Load(Profile);
        var newSide = saved.ClassicEffects ? saved.OtherLook!.NewSoundMix : saved.NewSoundMix;
        Assert.True(newSide);
    }

    [Theory]
    [InlineData(HudSkinIds.Classic)]
    [InlineData(HudSkinIds.Modern)]
    public void The_graphics_row_switches_and_another_option_does_not_undo_it(string hud)
    {
        var (game, ships) = NewGame(hud, pack: true);
        Call(game, "EnsureOptionsPrefs", Profile);         // a snapshot from before the switch
        Assert.Equal(26, Rows(game));   // 24, ship look, texture memory
        Set(game, "_graphicsSettingsVisible", true); Set(game, "_graphicsRow", 24);
        Call(game, "UpdateGraphicsSettings", new KeyboardState(Keys.Right));
        Assert.Equal(ShipLook.Remodelled, ships.Look);
        Assert.False(File.Exists(Path.Combine(_dir, "graphics.json")));
        Call(game, "SaveMousePreferences");
        Assert.True(IntroPreferences.Load(Profile).Remodelled);
        Call(game, "UpdateGraphicsSettings", new KeyboardState());
        Call(game, "UpdateGraphicsSettings", new KeyboardState(Keys.Left));
        Assert.Equal(ShipLook.Classic, ships.Look);
        Assert.Equal("Ship look: Classic", Game1.ShipLookRowLabel(ShipLook.Classic));
    }

    [Fact]
    public void Without_a_pack_there_is_no_row_and_nothing_to_switch()
    {
        var (game, ships) = NewGame(HudSkinIds.Classic, pack: false);
        Assert.Equal(24, Rows(game));
        Call(game, "SwitchShipLook");
        Assert.Equal(ShipLook.Classic, ships.Look);
        Assert.False(File.Exists(Profile));
        ships.Look = ShipLook.Remodelled;                  // as from a profile saved with a pack
        Assert.Equal(ShipLook.Classic, ships.ShownLook("fig05"));
        var bare = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1)); GC.SuppressFinalize(bare);
        Assert.Equal(24, Rows(bare));                      // no renderer at all
    }

    /// <summary>With a pack and VR the panel has both kinds of extra rows, and each changes only its own setting.</summary>
    [Fact]
    public void Ship_look_and_VR_rows_do_not_take_each_others_place()
    {
        var (game, ships) = NewGame("classic", pack: true);
        var host = RuntimeHelpers.GetUninitializedObject(typeof(Game1).GetField("_vrHost", Hidden)!.FieldType);
        Set(game, "_vrHost", host);
        Assert.Equal(28, Rows(game));   // 24, ship look, texture memory, vignette, snap turn
        void Right(int row)
        {
            Set(game, "_graphicsSettingsVisible", true);
            Set(game, "_graphicsRow", row);
            Set(game, "_graphicsPrevious", new KeyboardState());
            Call(game, "UpdateGraphicsSettings", new KeyboardState(Keys.Right));
        }
        (ShipLook, Vr.VrVignetteLevel, bool) Now() => (ships.Look, Get<Vr.VrVignetteLevel>(game, "_vrVignette"), Get<bool>(game, "_vrSnapTurn"));
        Set(game, "_vrVignetteMotion", new Vr.VrVignetteMotion());
        Set(game, "_vrSnap", new Vr.VrSnapTurn());
        Right(24);
        Assert.Equal((ShipLook.Remodelled, Vr.VrVignetteLevel.Off, false), Now());
        Right(26);
        Assert.Equal((ShipLook.Remodelled, Vr.VrVignetteLevel.Low, false), Now());
        Right(27);
        Assert.Equal((ShipLook.Remodelled, Vr.VrVignetteLevel.Low, true), Now());
    }

    [SkippableFact]
    public void Pods_and_drones_are_loaded_ahead_as_ships_and_stations_are_not()
    {
        Require.Artwork();
        var core = ShopCatalog.TryLoad(new DirectoryAssetSource(ExternalPaths.Require(ExternalResourceKind.Artwork)))!.Core!;
        var civ = core.Civilizations[1];
        var models = HdPrewarm.ModelsFor(core, [1]);
        Assert.Contains(models, m => m.Ship && m.Stem == core.HullTypes[civ.Lifepod].ModelName.Trim().ToLowerInvariant());
        Assert.Contains(models, m => !m.Ship && m.Stem == core.StationTypes[civ.InitialStationTypeId].ModelName.Trim().ToLowerInvariant());
        var hulls = core.HullTypes.Values.Select(h => h.ModelName?.Trim().ToLowerInvariant()).ToHashSet();
        Assert.All(models.Where(m => m.Ship), m => Assert.Contains(m.Stem, hulls));
    }

    /// <summary>On a real GL context, one upload slice per frame, in every HD mode: the old look stays whole until the
    /// new one is complete, the same final picture as a whole load, missing and damaged remodels, a press taken back,
    /// 50 switches without a leak, and closing the client in the middle of a load.</summary>
    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task The_switch_never_waits_mixes_or_leaks_on_real_gl()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        string repo = dir?.FullName ?? throw new DirectoryNotFoundException("repo");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        start.ArgumentList.Add(Path.Combine(repo, "tools/ma019-look-proof/bin/Debug/net10.0/ma019-look-proof.dll"));
        start.ArgumentList.Add("live");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("MA020 GL check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("RM1 stations, missiles, pickups and probes: both looks in the same place", output);
        Assert.Contains("MA020_GL_PASS", output);
    }

    // ── harness ─────────────────────────────────────────────────────────

    private static int Rows(Game1 game) => (int)typeof(Game1).GetProperty("PanelRowCount", Hidden)!.GetValue(game)!;
    private static void Set(object owner, string name, object? value) => owner.GetType().GetField(name, Hidden)!.SetValue(owner, value);
    private static T Get<T>(object owner, string name) => (T)owner.GetType().GetField(name, Hidden)!.GetValue(owner)!;
    private static void Call(Game1 game, string name, params object?[] args) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, args);

    private (Game1 Game, NativeShipRenderer Ships) NewGame(string hud, bool pack)
    {
        var ships = (NativeShipRenderer)RuntimeHelpers.GetUninitializedObject(typeof(NativeShipRenderer)); GC.SuppressFinalize(ships);
        var empty = new DirectoryAssetSource(_dir);
        if (pack) Set(ships, "_remodel", new LookAssetSource(empty, empty, _ => { }));
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1)); GC.SuppressFinalize(game);
        Set(game, "_nativeShipRenderer", ships);
        Set(game, "_playerPrefsPath", Profile);
        Set(game, "_hudSettings", new HudSettings { Skin = hud });
        Set(game, "_pilotProfile", new PilotInfoLayout.ProfileEditor());
        Set(game, "_flightGc", new FlightGcLatency(false));
        Set(game, "_upscaling", new UpscalingSettings()); Set(game, "_resolutionController", new DynamicResolutionController());
        Set(game, "_mouseFlight", new Flight.MouseFlightController());
        Set(game, "_optionsPrefs", new IntroPreferences());
        var state = typeof(Game1).GetField("_state", Hidden)!;
        state.SetValue(game, Enum.Parse(state.FieldType, "Flying"));
        // The store of a client that has a pack.
        var store = RuntimeHelpers.GetUninitializedObject(typeof(KeyBindingStore));
        Set(store, "<Map>k__BackingField", new ActionMap(InputActionCatalog.For(pack)));
        _store.SetValue(null, store);
        return (game, ships);
    }
}
