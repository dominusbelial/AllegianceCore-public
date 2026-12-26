using System.Reflection;
using System.Text;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;
using AiPilot = Allegiance.Tools.McpSpawner.AiPilot;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>AP1B — the key from every place in a battle, the line and the camera. The same window-less <c>Game1</c> as stage 1; here the
/// key goes the whole way, with the real brain behind it. Every one of these places also in the real window: <c>tools/ap1-pilot-proof</c>.</summary>
public sealed partial class AP1AiPilotTests
{
    private AiPilot RealPilot()
    {
        var pilot = (AiPilot)Activator.CreateInstance(typeof(AiPilot), Hidden, null, [(Func<IDisposable?>)(() => null)], null)!;
        typeof(SkirmishHost).GetField("_aiPilotGate", Hidden)!.SetValue(_host, new object());
        typeof(SkirmishHost).GetField("_aiPilot", Hidden)!.SetValue(_host, pilot);
        Set("_pilotProfile", new PilotInfoLayout.ProfileEditor());
        Set("_chatBuffer", new StringBuilder());
        Set("_qcMenuPath", Activator.CreateInstance(Info("_qcMenuPath").FieldType));
        Set("_qcKeysPrev", Activator.CreateInstance(Info("_qcKeysPrev").FieldType));
        Set("_keyBindController", new KeyBindingController(new ActionMap(InputActionCatalog.Definitions)));
        return pilot;
    }

    private void Key(params Keys[] down) => Call("StepAiPilotKey", (KeyboardState)Call("WithoutAiPilotKey", new KeyboardState(down))!);
    private object? Paused { set => typeof(Allegiance.Server.Server).GetProperty("SinglePlayerPaused", Hidden | BindingFlags.Public)!.SetValue(typeof(SkirmishHost).GetField("_server", Hidden)!.GetValue(_host), value); }

    public static TheoryData<string> Places => new("flying", "aleph", "turret", "pod", "hangar", "no ship for a moment", "map", "chat line", "chat recipient",
        "quick chat", "Escape menu", "Options", "Controls", "waiting for a key", "help", "credits", "pings", "profile text", "wing menu", "investment",
        "teleport", "leave the hangar?", "paused", "score", "command view", "director", "HUD hidden");

    [Theory]
    [MemberData(nameof(Places))]
    public void One_press_hands_over_from_everywhere_and_one_takes_back(string place)
    {
        using var pilot = RealPilot();
        switch (place)
        {
            case "aleph": Status(sector: 2); break;
            case "turret": Status(parent: 9); Set("_turretSeeded", true); break;
            case "pod": Status(); break;
            case "hangar": Status(station: 7); Set("_dockedActive", true); break;
            case "no ship for a moment": typeof(Allegiance.ClientCore.State.ClientWorld).GetProperty("MyShipId")!.SetValue(_session.World, null); break;
            case "map": Set("_minimapExpanded", true); break;
            case "chat line": Call("SetComposeState", NativeComposeState.Chat); Get<StringBuilder>("_chatBuffer").Append("hel"); break;
            case "chat recipient": Call("SetComposeState", NativeComposeState.Command); break;
            case "quick chat": Set("_qcMenuOpen", true); break;
            case "Escape menu": Set("_mainMenuVisible", true); break;
            case "Options": Set("_graphicsSettingsVisible", true); break;
            case "Controls": Set("_keyBindVisible", true); break;
            case "waiting for a key": Set("_keyBindVisible", true); Get<KeyBindingController>("_keyBindController").SelectCurrent(); break;
            case "help": Set("_helpVisible", true); break;
            case "credits": Set("_creditsVisible", true); break;
            case "pings": Set("_playerPingsVisible", true); break;
            case "profile text": Get<PilotInfoLayout.ProfileEditor>("_pilotProfile").BeginEdit(); break;
            case "wing menu": Set("_wingMenuState", OpenWingMenu()); break;
            case "investment": Set("_investActive", true); break;
            case "teleport": Set("_teleportActive", true); break;
            case "leave the hangar?": Status(station: 7); Set("_dockedActive", true); Set("_hangarQuitConfirm", true); break;
            case "paused": Paused = true; break;
            case "score": Set("_scoreboardVisible", true); break;
            case "command view": Set("_cameraMode", CameraMode.Command); break;
            case "director": Set("_directorActive", true); break;
            case "HUD hidden": Set("_hudHidden", true); break;
        }
        Key();
        Key(Keys.LeftAlt, Keys.P);
        Assert.True(BotFlies, $"{place}: {string.Join(" / ", _session.World.Events.Chats.Select(c => c.Message))}");
        Assert.True(Lease.Valid);
        // Nothing waits for an answer any more, and nothing has the keys.
        foreach (string panel in new[] { "_chatActive", "_qcMenuOpen", "_mainMenuVisible", "_graphicsSettingsVisible", "_keyBindVisible", "_helpVisible", "_creditsVisible",
            "_playerPingsVisible", "_investActive", "_teleportActive", "_hangarQuitConfirm" }) Assert.False(Get<bool>(panel), panel);
        Assert.False(Get<PilotInfoLayout.ProfileEditor>("_pilotProfile").Editing);
        Assert.NotEqual(true, Get<CommandBarWingMenu?>("_wingMenuState")?.IsOpen);
        Assert.Equal(0, Get<StringBuilder>("_chatBuffer").Length);
        Assert.Equal(place == "paused", Get<Task?>("_skirmishPause") is not null);   // the battle goes on
        Assert.DoesNotContain(Allegiance.Core.Wire.ChatMessage.Fmid, _wire.Sent);     // the half line was not sent

        Key(Keys.LeftAlt, Keys.P); Assert.True(BotFlies);   // still the same press
        Key(Keys.P); Assert.True(BotFlies);                 // Alt came up first
        Key();
        Set("_mainMenuVisible", true);                      // and back, also from behind a menu
        Key(Keys.LeftAlt, Keys.P);
        Assert.False(BotFlies);
        Assert.False(Get<bool>("_mainMenuVisible"));
        Assert.Contains(Get<CameraMode>("_cameraMode"), new[] { CameraMode.Cockpit, CameraMode.Chase });
        Assert.False(Get<bool>("_directorActive"));
        Assert.Equal(place == "HUD hidden", Get<bool>("_hudHidden"));
    }

    private static CommandBarWingMenu OpenWingMenu()
    {
        var menu = new CommandBarWingMenu();
        menu.Open(new MouseState(200, 200, 0, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released), 1280, 720);
        Assert.True(menu.IsOpen);
        return menu;
    }

    [Fact]
    public void Written_letters_are_not_the_key()
    {
        using var pilot = RealPilot();
        Call("SetComposeState", NativeComposeState.Chat);
        foreach (var letter in new[] { Keys.H, Keys.E, Keys.L, Keys.P }) { Key(letter); Assert.False(BotFlies); }
        Key(Keys.LeftShift, Keys.P); Assert.False(BotFlies);
        Assert.True(Get<bool>("_chatActive"));
        Assert.True(Game1.TypesText(new(Keys.P, InputModifiers.None)));
        Assert.True(Game1.TypesText(new(Keys.P, InputModifiers.Shift)));
        Assert.False(Game1.TypesText(new(Keys.P, InputModifiers.Alt)));
        Assert.False(Game1.TypesText(new(Keys.F9, InputModifiers.None)));
    }

    private bool OwnHullHidden() => (bool)typeof(Game1).GetProperty("EyeInOwnShip", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_game)!;

    [Fact]
    public void The_view_the_player_chose_stays_through_the_hangar_and_ends_with_the_flight()
    {
        HandOver(brain: false);
        Set("_directorActive", true);
        Call("RememberAiPilotView");                          // F2
        Set("_dockedActive", true); Set("_directorActive", false);   // the hangar has its own picture
        Call("WatchAiPilot");
        Assert.False(Get<bool>("_directorActive"));
        Set("_dockedActive", false);
        Call("WatchAiPilot");
        Assert.True(Get<bool>("_directorActive"));
        Assert.True(BotFlies);
        Set("_cameraMode", CameraMode.Cockpit);     // every launch ends there, and the cockpit hides the own hull
        Assert.False(OwnHullHidden());
        Set("_directorActive", false);
        Assert.True(OwnHullHidden());
        Set("_directorActive", true);
        Set("_hudHidden", true);                              // Ctrl+F1
        Frame(); Frame(Keys.W);
        Assert.False(BotFlies);
        Assert.False(Get<bool>("_directorActive"));
        Assert.False(Get<bool>("_hudHidden"));                // the instruments come back with the ship
        Call("WatchAiPilot");
        Assert.False(Get<bool>("_directorActive"));           // and the wish is forgotten
    }

    [Fact]
    public void The_line_says_how_to_take_over_and_then_what_it_does()
    {
        string hint = Game1.AiPilotLine("Alt+P");
        Assert.Equal(hint, Game1.AiPilotLine("Alt+P", "escorting the bombers", 1));
        Assert.Equal(hint, Game1.AiPilotLine("Alt+P", "", 100));
        Assert.Equal("AI PILOT: escorting the bombers (Alt+P)", Game1.AiPilotLine("Alt+P", "escorting the bombers", 100));
        // The place on the screen was made for the first line; no text of the bot is longer (they are at most 25 letters).
        Assert.True(Game1.AiPilotLine("Alt+P", new string('x', 25), 100).Length <= hint.Length);
    }

    [Fact]
    public void The_lease_tells_the_screen_what_the_bot_does()
    {
        HandOver(brain: false);
        Assert.Equal(PilotMoment.Nothing, Lease.Moment);
        Lease.Beat(3, new("Duel", "in a duel", 3, -1));
        Assert.Equal(("in a duel", (short)3), (Lease.Moment.Doing, Lease.Moment.Ship));
        Lease.Beat(null);
        Assert.Equal("Duel", Lease.Moment.Name);
    }
}

/// <summary>AP1B — the director while the AI pilot flies.</summary>
public sealed class AP1BDirectorTests
{
    private const float Aspect = 16f / 9, Dt = 1 / 60f;

    private static DirectorSnapshot Snap(Vector3 own, Vector3? subject, string moment = "Duel", bool changed = false) =>
        new([], own, changed, false) { Pilot = new(Vector3.Backward, subject, moment) };

    private static float Off(Matrix view, Vector3 eye, Vector3 what)
    {
        var seen = Vector3.Transform(what - eye, view);
        return MathHelper.ToDegrees(MathF.Acos(Math.Clamp(-seen.Z / seen.Length(), -1f, 1f)));
    }

    [Fact]
    public void The_own_ship_is_always_in_the_picture_also_a_fast_one()
    {
        var director = new Director(7);
        var kinds = new HashSet<ShotKind>();
        var own = Vector3.Zero;
        for (int i = 0; i < 60 * 120; i++)
        {
            own += new Vector3(0, 0, -300 * Dt);                      // 300 m/s for two minutes
            var subject = i / 600 % 2 == 0 ? own + new Vector3(900, 100, -1500) : (Vector3?)null;
            var (view, lens, eye, _) = director.Update(Dt, Snap(own, subject, $"{i / 1200}"), Vector3.Backward, 12, 24, Aspect);
            kinds.Add(director.Kind);
            Assert.InRange((eye - own).Length(), 15f, 400f);
            var at = Vector4.Transform(new Vector4(own - eye, 1f), view * lens);
            Assert.True(at.W > 0f && MathF.Abs(at.X / at.W) < 0.95f && MathF.Abs(at.Y / at.W) < 0.95f, $"frame {i}, {director.Kind}: {at / at.W}");
        }
        Assert.Equal([ShotKind.Chase, ShotKind.Orbit, ShotKind.FlyBy, ShotKind.Pass], kinds.Order());
    }

    [Fact]
    public void A_new_moment_begins_with_what_it_is_about()
    {
        var director = new Director(3);
        var bomber = new Vector3(600, 0, -900);
        for (int i = 0; i < 180; i++) director.Update(Dt, Snap(default, null, ""), Vector3.Backward, 12, 24, Aspect);
        Matrix view = default; Vector3 eye = default;
        for (int i = 0; i < 180; i++) (view, _, eye, _) = director.Update(Dt, Snap(default, bomber, "EscortBomber"), Vector3.Backward, 12, 24, Aspect);
        Assert.Equal(ShotKind.FlyBy, director.Kind);
        Assert.InRange(Off(view, eye, bomber), 0f, 25f);
        Assert.InRange(Off(view, eye, Vector3.Zero), 0f, 40f);
    }

    [Fact]
    public void After_an_aleph_it_cuts_and_does_not_sweep()
    {
        var director = new Director(3);
        for (int i = 0; i < 60; i++) director.Update(Dt, Snap(default, null), Vector3.Backward, 12, 24, Aspect);
        var there = new Vector3(9000, 0, 4000);
        var (_, _, eye, cut) = director.Update(Dt, Snap(there, null, changed: true), Vector3.Backward, 12, 24, Aspect);
        Assert.True(cut);
        Assert.InRange((eye - there).Length(), 15f, 400f);
    }

    /// <summary>What it films without the AI pilot is what it always filmed: nothing of the pilot's is touched.</summary>
    [Fact]
    public void Without_the_AI_pilot_nothing_changed()
    {
        Assert.Null(new DirectorSnapshot([], default, false, false).Pilot);
        var subjects = new[] { new DirectorSubject(new(0, 0, 500), SubjectCategory.Station, 40, "base"), new DirectorSubject(new(500, 0, 0), SubjectCategory.Warp, 30, "aleph") };
        var director = new Director(42);
        for (int i = 0; i < 60 * 30; i++) director.Update(Dt, new(subjects, new(i, 0, 0), false, false), Vector3.Backward, 30, 60, Aspect);
        Assert.InRange(director.SubjectIndex, 0, 1);
        Assert.Equal("", typeof(Director).GetField("_pilotMoment", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(director));
    }
}
