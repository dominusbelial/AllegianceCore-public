using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.LiveProof;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;
using Kind = Allegiance.ClientCore.MonoGame.Rendering.LoadoutV2Layout.Kind;
using Matrix = Microsoft.Xna.Framework.Matrix;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-022 — the look comparison in the loadout screen: when it is offered, how both halves are framed, its
/// button on every input, and its end at launch. The drawing itself runs in <c>ma019-look-proof compare-check</c>.</summary>
[Collection("LiveNetwork")]
public sealed class MA022LookComparisonTests : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ma022-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly string? _player = Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS");
    private string Profile => Path.Combine(_dir, "player.json");

    public MA022LookComparisonTests() => Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Profile);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", _player);
        Directory.Delete(_dir, true);
    }

    // ── when it is offered ──────────────────────────────────────────────

    /// <summary>A pack with a remodel of every ship except <c>bom20</c>.</summary>
    private sealed class Pack
    {
        public readonly HashSet<string> Ready = [], Damaged = [];
        public int Questions;
        public LookComparison View { get; } = new();
        public LookComparisonState Show(string stem)
        {
            View.Update(stem, s => { Questions++; return s != "bom20"; }, Damaged.Contains, Ready.Contains);
            return View.State;
        }
    }

    [Fact]
    public void It_opens_only_when_both_looks_are_ready_and_follows_the_ship_in_the_pane()
    {
        var pack = new Pack();
        Assert.Equal(LookComparisonState.Closed, pack.Show("fig05"));
        Assert.Equal("Compare looks", pack.View.Label?.Text);
        pack.View.Toggle();
        for (int i = 0; i < 3; i++) Assert.Equal(LookComparisonState.Loading, pack.Show("fig05"));
        Assert.Null(pack.View.Stem);                        // nothing half loaded is drawn
        pack.Ready.Add("fig05");
        Assert.Equal(LookComparisonState.Open, pack.Show("fig05"));
        Assert.Equal("fig05", pack.View.Stem);
        Assert.Equal(1, pack.Questions);                    // the pack is asked once per ship, not per frame

        // Another hull loads for itself, and the view stays asked for.
        Assert.Equal(LookComparisonState.Loading, pack.Show("cap403"));
        Assert.Null(pack.View.Stem);
        pack.Ready.Add("cap403");
        Assert.Equal(LookComparisonState.Open, pack.Show("cap403"));
        pack.View.Toggle();
        Assert.Equal((LookComparisonState.Closed, false, (string?)null), (pack.Show("cap403"), pack.View.Wanted, pack.View.Stem));
    }

    [Fact]
    public void A_ship_the_pack_lacks_or_has_damaged_says_so_and_does_not_open()
    {
        var pack = new Pack { Ready = { "fig05", "bom20" } };
        Assert.Equal(LookComparisonState.NoRemodel, pack.Show("bom20"));
        Assert.Equal("No remodel of this ship", pack.View.Label?.Text);
        pack.View.Toggle();
        Assert.Equal((LookComparisonState.NoRemodel, false), (pack.Show("bom20"), pack.View.Wanted));

        pack.Show("fig05"); pack.View.Toggle();
        Assert.Equal(LookComparisonState.Open, pack.Show("fig05"));
        Assert.Equal(LookComparisonState.NoRemodel, pack.Show("bom20"));
        Assert.Null(pack.View.Stem);
        Assert.Equal(LookComparisonState.Open, pack.Show("fig05"));
        pack.Damaged.Add("fig05");                          // found out while loading
        Assert.Equal(LookComparisonState.NoRemodel, pack.Show("fig05"));
        Assert.Null(pack.View.Stem);
    }

    [Fact]
    public void Without_the_pane_there_is_no_control_and_nothing_to_press()
    {
        var pack = new Pack { Ready = { "fig05" } };
        pack.View.Toggle();
        Assert.Equal((LookComparisonState.NotOffered, false), (pack.View.State, pack.View.Wanted));
        Assert.Null(pack.View.Label);
        pack.Show("fig05"); pack.View.Toggle(); pack.Show("fig05");
        pack.View.Leave();
        Assert.Equal((LookComparisonState.NotOffered, (string?)null), (pack.View.State, pack.View.Stem));
        Assert.Equal(LookComparisonState.Open, pack.Show("fig05"));   // back from the hangar, not launched
    }

    // ── same size, same angle ───────────────────────────────────────────

    [Theory]
    [InlineData(640, 480)] [InlineData(800, 480)] [InlineData(1280, 720)] [InlineData(1920, 1080)] [InlineData(3440, 1440)]
    public void Both_halves_have_the_same_whole_pixel_size_and_hold_the_whole_ship(int width, int height)
    {
        foreach (float scale in new[] { 0.8f, 1f, 1.5f })
        {
            LoadoutV2Layout layout = LoadoutV2Layout.Compute(width, height, scale, 25, 9, 0, compare: true);
            var area = layout.CompareArea;
            var (left, right) = LookComparison.Halves(area);
            Assert.Equal((left.Y, left.Width, left.Height), (right.Y, right.Width, right.Height));
            Assert.Equal(left.Right, right.X);
            Assert.All(new[] { left.X, left.Y, left.Width, left.Height }, v => Assert.Equal(MathF.Round(v), v));
            Assert.True(left.X >= area.X && left.Y >= area.Y && right.Right <= area.Right && right.Bottom <= area.Bottom);

            // Points all over the bounding sphere, through a whole turn.
            const float radius = 12f;
            for (float spin = 0; spin < 6.3f; spin += 0.7f)
            {
                var camera = LookComparison.Camera(1, spin, radius, left.Width / left.Height);
                Assert.Equal(DockedHullOrbit.World(spin), camera.World);
                Matrix all = camera.World * camera.View * camera.Projection;
                for (float a = 0; a < 6.3f; a += 0.3f)
                    for (float b = -1.5f; b <= 1.5f; b += 0.3f)
                    {
                        var p = Microsoft.Xna.Framework.Vector4.Transform(new Microsoft.Xna.Framework.Vector4(
                            radius * MathF.Cos(a) * MathF.Cos(b), radius * MathF.Sin(b), radius * MathF.Sin(a) * MathF.Cos(b), 1), all);
                        Assert.True(MathF.Abs(p.X) <= p.W && MathF.Abs(p.Y) <= p.W && p.Z >= 0 && p.Z <= p.W, $"{width}x{height} {scale}: {p}");
                    }
            }
        }
    }

    [Fact]
    public void A_half_as_wide_as_high_or_wider_keeps_natives_distance_and_a_narrow_one_backs_off()
    {
        static float Eye(float aspect) => Matrix.Invert(LookComparison.Camera(1, 0, 10, aspect).View).Translation.Length();
        Assert.Equal(24f, Eye(1.6f), 3);                    // WinTrek/load.cpp:923-933, 2.4 radii
        Assert.Equal(DockedHullPreviewFraming.EyeDistance(10), Eye(1.01f), 1);
        Assert.True(Eye(0.5f) > 30f);
    }

    // ── the button ──────────────────────────────────────────────────────

    [Fact]
    public void Without_a_pack_the_screen_is_laid_out_as_before()
    {
        var layout = LoadoutV2Layout.Compute(1280, 720, 1, 25, 9, 0);
        Assert.DoesNotContain(layout.Elements, e => e.Kind == Kind.Compare);
        Assert.Equal(0, layout.CompareBar.Width);
        Assert.Equal(layout.ShipPreview, layout.CompareArea);
        var with = LoadoutV2Layout.Compute(1280, 720, 1, 25, 9, 0, compare: true);
        Assert.Equal(layout.Elements.Where(e => e.Kind != Kind.Preview), with.Elements.Where(e => e.Kind is not (Kind.Preview or Kind.Compare)));
        Assert.Equal(layout.ShipPreview, with.ShipPreview);
    }

    [Theory]
    [InlineData(HudStyle.Classic, 800, 480)] [InlineData(HudStyle.Modern, 800, 480)]
    [InlineData(HudStyle.Classic, 1920, 1080)] [InlineData(HudStyle.Modern, 1920, 1080)]
    public void Mouse_touch_and_keyboard_open_and_close_it_and_launch_ends_it(HudStyle style, int width, int height)
    {
        using var session = new ConnectionSession();
        var (game, shop, view) = Docked(session, style, pack: true);
        LoadoutV2Layout Draw()
        {
            view!.Update("fig05", _ => true, _ => false, _ => true);
            return this.Draw(game, shop, view, width, height);
        }
        var bar = Draw().Elements.Single(e => e.Kind == Kind.Compare).Bounds;
        Assert.True(bar.Width > 100 && bar.Height >= 18 && bar.Y >= 0);

        // Mouse: a click opens, the button held does not toggle again.
        Set(game, "_hangarScriptMouse", Pointer(bar.CenterX, bar.CenterY, true));
        Frame(game); Frame(game);
        Draw();
        Assert.Equal(LookComparisonState.Open, view!.State);
        Set(game, "_hangarScriptMouse", Pointer(1, 1, false));
        Frame(game);
        Assert.Equal(7, shop.EffectiveHullId);              // it is only a view

        // Touch closes it.
        Call(game, "LoadoutV2Tap", bar.CenterX, bar.CenterY, session.World.Ships[10]);
        Draw();
        Assert.Equal(LookComparisonState.Closed, view.State);

        // Keyboard: Tab to the buttons, right to the last one, Space.
        Frame(game, Keys.Tab); Draw(); Frame(game, Keys.Tab); Draw();
        for (int i = 0; i < 6; i++) { Frame(game, Keys.Right); Draw(); }
        var router = Get<LoadoutV2Input>(game, "_loadoutV2InputState");
        Assert.Equal(Kind.Compare, router.FocusedAction);
        Frame(game, Keys.Space);
        Draw();
        Assert.Equal(LookComparisonState.Open, view.State);

        // Another hull while it is open; then launch.
        Frame(game, Keys.E);
        Assert.Equal(8, shop.EffectiveHullId);
        Assert.True(view.Wanted);
        Assert.False(Get<bool>(game, "_launchSent"));
        Frame(game, Keys.L);
        Assert.True(Get<bool>(game, "_launchSent"));
        Assert.Equal((false, (string?)null), (view.Wanted, view.Stem));
        Assert.NotEqual(LookComparisonState.Open, view.State);
        Assert.False(File.Exists(Profile));                 // no option was saved
        Assert.Equal(ShipLook.Classic, Get<NativeShipRenderer>(game, "_nativeShipRenderer").Look);
    }

    [Theory]
    [InlineData("_launchSent", true)]
    [InlineData("_dockedActive", false)]
    public void Any_way_out_of_the_station_ends_it_and_it_is_not_offered_in_flight(string field, bool value)
    {
        using var session = new ConnectionSession();
        var (game, _, view) = Docked(session, HudStyle.Classic, pack: true);
        view!.Update("fig05", _ => true, _ => false, _ => true);
        view.Toggle();
        view.Update("fig05", _ => true, _ => false, _ => true);
        Assert.Equal(LookComparisonState.Open, view.State);
        Set(game, field, value);
        Call(game, "UpdateLookComparison");
        Assert.Equal((LookComparisonState.NotOffered, false), (view.State, view.Wanted));
        view.Toggle();
        Assert.False(view.Wanted);
    }

    [Fact]
    public void Without_a_pack_the_client_has_no_comparison_at_all()
    {
        using var session = new ConnectionSession();
        var (game, shop, view) = Docked(session, HudStyle.Modern, pack: false);
        Assert.Null(view);
        Call(game, "UpdateLookComparison");
        Assert.DoesNotContain(Draw(game, shop, null, 1280, 720).Elements, e => e.Kind == Kind.Compare);
        Assert.Null(typeof(Game1).GetField("_lookComparison", Hidden)!.GetValue(game));
        // The button row still ends at Launch.
        Frame(game, Keys.Tab); Draw(game, shop, null, 1280, 720); Frame(game, Keys.Tab); Draw(game, shop, null, 1280, 720);
        for (int i = 0; i < 6; i++) Frame(game, Keys.Right);
        Assert.Equal(Kind.Launch, Get<LoadoutV2Input>(game, "_loadoutV2InputState").FocusedAction);
    }

    [Fact]
    public void The_focus_leaves_the_button_when_it_is_no_longer_offered()
    {
        var shop = TwoHulls();
        var model = new LoadoutV2Model(shop);
        var input = new LoadoutV2Input();
        LoadoutV2Layout Lay(bool compare) => input.Arrange(1280, 720, 1, 2, 0, 0, -1, 8, compare);
        void Press(LoadoutV2Keys keys, bool compare)
        {
            input.Step(model, Lay(compare), true, keys, new(-10, -10, false, 0));
            input.Step(model, Lay(compare), true, default, new(-10, -10, false, 0));
        }
        input.Step(model, Lay(true), true, default, new(-10, -10, false, 0));
        for (int i = 0; i < 3 && input.Column != LoadoutV2Column.Actions; i++)
            Press(LoadoutV2Input.Keys(a => new ActionMap(InputActionCatalog.Definitions).IsDownMostSpecific(new KeyboardState(Keys.Tab), a), false), true);
        for (int i = 0; i < 6; i++) Press(new LoadoutV2Keys { Right = true }, true);
        Assert.Equal(Kind.Compare, input.FocusedAction);
        Press(default, false);
        Assert.Equal(Kind.Launch, input.FocusedAction);
    }

    // ── on a real GL context ────────────────────────────────────────────

    /// <summary>The real client against a real server: the same model in both looks gives the same picture in both
    /// halves (and the miner its own size rule), a missing ship, buying and launching with the view open, and 50 times
    /// open and closed without a new GPU resource.</summary>
    [Trait("Requires", "Gpu"), Trait("Requires", "Artwork"), Trait("Tier", "Live")]
    [SkippableFact]
    public async Task Both_looks_have_one_scale_and_angle_and_nothing_leaks_on_real_gl()
    {
        Require.Artwork();
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        string repo = dir?.FullName ?? throw new DirectoryNotFoundException("repo");
        string tool = Path.Combine(repo, "tools/ma019-look-proof/bin/Debug/net10.0/ma019-look-proof.dll");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        start.ArgumentList.Add(tool);
        start.ArgumentList.Add("compare-check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("MA022 check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("MA022_CHECK_PASS", output);
    }

    // ── harness ─────────────────────────────────────────────────────────

    private static void Set(object owner, string name, object? value) => owner.GetType().GetField(name, Hidden)!.SetValue(owner, value);
    private static T Get<T>(object owner, string name) => (T)owner.GetType().GetField(name, Hidden)!.GetValue(owner)!;
    private static object? Call(Game1 game, string name, params object?[] args) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, args);
    private static MouseState Pointer(float x, float y, bool pressed) => new((int)x, (int)y, 0,
        pressed ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);

    private static void Frame(Game1 game, params Keys[] keys)
    {
        Assert.True((bool)Call(game, "HandleDockedScreen", new KeyboardState(keys), false)!);
        Assert.True((bool)Call(game, "HandleDockedScreen", new KeyboardState(), false)!);
    }

    private LoadoutV2Layout Draw(Game1 game, ShopModel shop, LookComparison? view, int width, int height)
    {
        var model = typeof(Game1).GetField("_loadoutV2Model", Hidden)!.GetValue(game) as LoadoutV2Model ?? new LoadoutV2Model(shop);
        Set(game, "_loadoutV2Model", model);
        var router = (LoadoutV2Input)typeof(Game1).GetProperty("LoadoutV2InputRouter", Hidden)!.GetValue(game)!;
        var layout = LoadoutV2Presentation.Build(model, null, null, router, comparison: view).Layout(width, height, 1f, router);
        Set(game, "_loadoutV2Layout", layout);
        return layout;
    }

    private static ShopModel TwoHulls()
    {
        var hull = new DataHullTypeIGC
        {
            HullId = 7, SuccessorHullId = -1, Name = "Scout", ModelName = "fig05", Hardpoints = [],
            PmEquipment = [], PreferredPartsTypes = [], TtbmRequired = [], TtbmEffects = [],
        };
        return new ShopModel(new ShopCatalog([hull, hull with { HullId = 8, Name = "Fighter" }], []), 7, Array.Empty<ExpandedPartData>());
    }

    private (Game1 Game, ShopModel Shop, LookComparison? View) Docked(ConnectionSession session, HudStyle style, bool pack)
    {
        session.World.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromValues(10, 0, default, 0,
            Vector3.Zero, Orientation.Identity, Vector3.Zero, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1) });
        session.World.Apply(new ExportShip { ShipId = 10, SideId = 0, CharacterName = "MA022 pilot" });
        session.World.Apply(new ShipStatusMessage { ShipId = 10, SectorId = 1, StationId = 42, ParentId = -1, State = ShipStatusMessage.StateDocked });
        var ships = (NativeShipRenderer)RuntimeHelpers.GetUninitializedObject(typeof(NativeShipRenderer)); GC.SuppressFinalize(ships);
        var empty = new DirectoryAssetSource(_dir);
        if (pack) Set(ships, "_remodel", new LookAssetSource(empty, empty, _ => { }));
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1)); GC.SuppressFinalize(game);
        var shop = TwoHulls();
        Set(game, "_nativeShipRenderer", ships);
        Set(game, "_playerPrefsPath", Profile);
        Set(game, "_session", session);
        Set(game, "_hudSettings", new HudSettings { Style = style });
        Set(game, "_autoPlan", new AutoProofPlan());
        Set(game, "_hangarLaunch", new HangarLaunchSequence());
        Set(game, "_hangarLaunchAnimation", new HangarLaunchAnimation());
        Set(game, "_hangarEdges", new ActionPressEdges());
        Set(game, "_investmentTabs", new InvestmentTabsInput());
        Set(game, "_investmentFunding", new InvestmentFundingInput());
        Set(game, "_consolePressEdges", new ActionPressEdges());
        Set(game, "_pilotBuf", new StringBuilder());
        Set(game, "_directBuf", new StringBuilder());
        Set(game, "_joinLinkEvents", new ConcurrentQueue<string>());
        Set(game, "_customLoadoutDigits", new CustomLoadoutDigits());
        Set(game, "_dockedActive", true);
        Set(game, "_cameraMode", CameraMode.Cockpit);
        Set(game, "_touchChecked", true);
        var state = typeof(Game1).GetField("_state", Hidden)!;
        state.SetValue(game, Enum.Parse(state.FieldType, "Flying"));
        var visuals = new VisualOptions();
        visuals.SetToggle(VisualFlags.LoadoutV2Key, true);
        Set(game, "_visuals", visuals);
        Set(game, "_shopModel", shop);
        Set(game, "_hangarScriptMouse", Pointer(1, 1, false));
        var view = (LookComparison?)typeof(Game1).GetProperty("Comparison", Hidden)!.GetValue(game);
        return (game, shop, view);
    }
}
