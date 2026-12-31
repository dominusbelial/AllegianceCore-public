using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>CH1 — the original's panes in the Classic HUD: what they are made of, what a click hits and where they stand.</summary>
public sealed partial class ClassicNativePanesTests
{
    private static Action Click(NativePane pane, int x, int y) => pane.Hits.Last(h => h.Box.Contains(x, y)).Do;

    [Fact]
    public void A_missing_rock_is_named_and_a_plain_one_only_once()
    {
        Assert.Equal("no asteroid available", Game1.NoAsteroid(DataAsteroidIGC.AabmBuildable));
        Assert.Equal("no Helium 3 asteroid available", Game1.NoAsteroid(DataAsteroidIGC.AabmMineHe3));
    }

    [Fact]
    public void A_button_shows_its_face_and_only_an_open_one_can_be_clicked()
    {
        int clicks = 0;
        NativePane With(Point? at, bool pressed = false, bool enabled = true, bool on = false, int faces = 4)
        {
            var pane = new NativePane(100, 100, at, pressed);
            pane.Button("art", 10, 10, 20, 20, () => clicks++, enabled, on, faces);
            return pane;
        }
        Assert.Equal(NativePane.Up, With(null).Marks[0].Face);
        Assert.Equal(NativePane.Inside, With(new(15, 15)).Marks[0].Face);
        Assert.Equal(NativePane.Down, With(new(15, 15), pressed: true).Marks[0].Face);
        Assert.Equal(NativePane.Disabled, With(new(15, 15), enabled: false).Marks[0].Face);
        Assert.Equal(NativePane.Down, With(null, on: true).Marks[0].Face);
        Assert.Equal(NativePane.Checked, With(null, on: true, faces: 8).Marks[0].Face);
        Assert.Empty(With(null, enabled: false).Hits);
        Click(With(null), 29, 29)();
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void A_list_follows_its_cursor_and_the_wheel_moves_it_alone()
    {
        var list = new NativeListWindow();
        list.Fit(30, 10, 0);
        Assert.Equal(0, list.First);
        list.Fit(30, 10, 14);
        Assert.Equal(5, list.First);
        list.Scroll(100);
        Assert.Equal(20, list.First);
        list.Fit(30, 10, 14);   // the cursor did not move: the wheel's place stays
        Assert.Equal(20, list.First);
        list.Fit(30, 10, 13);
        Assert.Equal(13, list.First);
        list.Fit(4, 10, 3);
        Assert.Equal(0, list.First);
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(3200, 1800)]
    [InlineData(5120, 2160)]
    public void Every_pane_stands_whole_on_the_screen(int w, int h)
    {
        void Whole(NativePlace at, int width, int height)
        {
            var box = at.Out(new Rectangle(0, 0, width, height));
            Assert.True(box.X >= 0 && box.Y >= 0 && box.Right <= w + 1 && box.Bottom <= h + 1, $"{box} on {w}x{h}");
            var inside = at.In(box.Center.X, box.Center.Y);
            Assert.InRange(inside.X, width / 2 - 1, width / 2 + 1);
            Assert.InRange(inside.Y, height / 2 - 1, height / 2 + 1);
        }
        Whole(NativeInvestmentPane.Place(w, h), NativeInvestmentPane.Width, NativeInvestmentPane.Height);
        Whole(NativeTeleportPane.Place(w, h), NativeTeleportPane.Width, NativeTeleportPane.Height);
        Whole(NativePlace.Screen(w, h), 800, 600);
        Whole(NativePlace.Middle(NativeBriefingPane.Width, NativeBriefingPane.Height, w, h), NativeBriefingPane.Width, NativeBriefingPane.Height);
        Whole(NativePlace.Middle(NativeInputMapPane.Width, NativeInputMapPane.Height, w, h), NativeInputMapPane.Width, NativeInputMapPane.Height);
        Whole(NativePlace.Middle(NativeCreditsPane.Width, NativeCreditsPane.Height, w, h), NativeCreditsPane.Width, NativeCreditsPane.Height);
    }

    private static readonly NativeLoadoutPane.Actions NoLoadout = new(_ => { }, _ => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => { });

    private static NativePane Loadout(NativeLoadoutPane.Actions act, IReadOnlyList<NativeLoadoutPane.Slot> slots, NativeLoadoutPane.Item? item = null, bool buys = true)
    {
        var pane = new NativePane(NativeLoadoutPane.Width, NativeLoadoutPane.Height);
        NativeLoadoutPane.Build(pane, "hullinfobmp", slots, item, [], new("SCOUT", "", "Money: 1 credits", "", "", "", "", buys), new(true, true, true), null, act);
        return pane;
    }

    /// <summary>loadout.mdl:41-59.</summary>
    [Fact]
    public void The_loadout_has_the_originals_places()
    {
        SlotDef Gun(byte mount, bool turret) => new(EquipmentType.Weapon, mount, turret);
        Assert.Equal(new Point(19, 33), NativeLoadoutPane.PlaceOf(Gun(0, false), 2));
        Assert.Equal(new Point(19, 72), NativeLoadoutPane.PlaceOf(Gun(1, false), 2));
        Assert.Equal(new Point(19, 305), NativeLoadoutPane.PlaceOf(Gun(2, true), 2));   // the first turret comes after the fixed guns
        Assert.Equal(new Point(19, 344), NativeLoadoutPane.PlaceOf(Gun(3, true), 2));
        Assert.Equal(new Point(19, 226), NativeLoadoutPane.PlaceOf(new(EquipmentType.Magazine, 0, false), 2));
        Assert.Equal(new Point(651, 33), NativeLoadoutPane.PlaceOf(new(EquipmentType.Afterburner, 0, false), 2));
        Assert.Equal(new Point(651, 73), NativeLoadoutPane.PlaceOf(new(EquipmentType.Shield, 0, false), 2));
        Assert.Equal(new Point(651, 110), NativeLoadoutPane.PlaceOf(new(EquipmentType.Cloak, 0, false), 2));
        Assert.Equal(new Point(651, 150), NativeLoadoutPane.PlaceOf(new(EquipmentType.Dispenser, 0, false), 2));
        Assert.Equal(new Point(651, 188), NativeLoadoutPane.PlaceOf(new(EquipmentType.ChaffLauncher, 0, false), 2));
        Assert.Equal(new Point(651, 421), NativeLoadoutPane.PlaceOfCargo(4));
        Assert.Null(NativeLoadoutPane.PlaceOfCargo(5));
        // No two places of a ship with eight guns and eight turrets cover each other.
        var all = Enumerable.Range(0, 16).Select(i => NativeLoadoutPane.PlaceOf(Gun((byte)i, i >= 8), 8)).Append(new(19, 226)).ToList();
        for (int i = 0; i < all.Count; i++)
            for (int j = i + 1; j < all.Count; j++)
                Assert.False(new Rectangle(all[i], NativeLoadoutPane.SlotSize).Intersects(new Rectangle(all[j], NativeLoadoutPane.SlotSize)), $"{i} and {j}");
    }

    [Fact]
    public void The_loadouts_buttons_do_what_they_say()
    {
        var done = new List<string>();
        var act = new NativeLoadoutPane.Actions(i => done.Add($"slot {i}"), by => done.Add($"step {by}"), () => done.Add("hulls"), () => done.Add("default"),
            () => done.Add("revert"), () => done.Add("buy"), () => done.Add("launch"), () => done.Add("back"), () => done.Add("undock"), () => done.Add("compare"));
        var pane = Loadout(act, [new(new(19, 33), "", "", false, false, 3), new(new(651, 267), "", "20", false, false, -1)]);
        foreach (var (x, y) in new[] { (30, 40), (230, 90), (540, 90), (350, 95), (500, 340), (590, 335), (500, 200), (500, 130), (20, 580), (100, 580) }) Click(pane, x, y)();
        Assert.Equal(["slot 3", "step -1", "step 1", "hulls", "default", "revert", "buy", "launch", "back", "undock"], done);
        Assert.DoesNotContain(pane.Hits, h => h.Box.Contains(700, 280));   // cargo is filled by the server
        Assert.Contains(pane.Marks, m => m.Art == "btnbuybmp");
        Assert.Contains(Loadout(act, [], buys: false).Marks, m => m.Art == "btnconfirmchangebmp");
    }

    [Fact]
    public void The_end_of_a_match_says_who_won_and_sorts_by_its_headings()
    {
        var pane = GameOver(out var sorted);
        Assert.Contains(pane.Marks, m => m.Text == "You are victorious!");
        Click(pane, 99 + 100, 60)();
        Click(pane, 99 + 230, 295)();
        Click(pane, 30, 570)();
        Assert.Equal(["player 1", "side 2", "back"], sorted);
        Assert.Contains(pane.Marks, m => m.Art == "headerendplayersbmp");
        Assert.DoesNotContain(pane.Marks, m => m.Art == "headerendplayersejectsbmp");
        Assert.DoesNotContain(pane.Marks, m => m.Text == "Play another match");
        pane = GameOver(out sorted, newMatch: true);
        Click(pane, 200, 575)();
        Assert.Equal(["new match"], sorted);
    }

    private static NativePane GameOver(out List<string> done, bool newMatch = false)
    {
        var log = done = [];
        var pane = new NativePane(NativeGameOverPane.Width, NativeGameOverPane.Height);
        var info = new GameOverPanelInfo(GameOverOutcome.Victory, "", "", "Every base is gone.");
        var tables = new GameOverScreenRenderer.Tables([], [], default, default, new Dictionary<short, Color>(), null);
        NativeGameOverPane.Build(pane, info, tables, ejects: false, 75, [new("a: hello", Color.White)], new(), c => log.Add($"player {(int)c}"),
            c => log.Add($"side {(int)c}"), () => log.Add("back"), "B", newMatch ? () => log.Add("new match") : null);
        return pane;
    }

    [Fact]
    public void The_key_page_marks_a_command_without_a_key_and_ignores_its_headings()
    {
        var chosen = new List<int>();
        int saved = 0;
        var pane = new NativePane(NativeInputMapPane.Width, NativeInputMapPane.Height);
        NativeInputMapPane.Build(pane, [new("FLIGHT", "", -1), new("Fire", "Space", 0), new("Reload", "", 1)], 1, new(), "", "", "",
            new(chosen.Add, () => saved++, () => { }, () => { }));
        Click(pane, 60, 40)();
        Click(pane, 60, 54 + 16)();
        Click(pane, 100, 250)();
        Assert.Equal([1], chosen);
        Assert.Equal(1, saved);
        Assert.Contains(pane.Marks, m => m.Text == "no key");
    }

    /// <summary>FillWinCondition, WinTrek.cpp:1986-2098.</summary>
    [Fact]
    public void The_game_state_ranks_the_best_and_the_own()
    {
        NativeGameStatePane.Entry Of(string name, bool mine, int kills, int deaths, int conquest = 0) =>
            new(name, Color.White, mine, conquest, 0, 0, 0, kills, 0, deaths);
        var sides = new[] { Of("a", false, 5, 1, 20), Of("b", false, 9, 1, 30), Of("mine", true, 5, 2, 50) };
        var rules = new Allegiance.Core.Wire.MissionParamsMsg { IGoalConquestPercentage = 100, IGoalTerritoryPercentage = 100 };
        var tiles = NativeGameStatePane.Tiles(rules, sides, [Of("me", true, 3, 0)], 10);
        Assert.Equal(["wctitleconquestbmp", "wctitledeathsbmp"], tiles.Select(t => t.Art));
        Assert.Equal(["#1 mine 50% owned", "#2 b 30% owned"], tiles[0].Rows.Select(r => $"{r.Rank} {r.Name} {r.Values[0]}"));
        Assert.Equal(["#1 b", "#3 mine", "#1 me"], tiles[1].Rows.Select(r => $"{r.Rank} {r.Name}"));
        var pane = new NativePane(NativeGameStatePane.Width, NativeGameStatePane.Height(tiles));
        bool closed = false;
        NativeGameStatePane.Build(pane, tiles, "Time Elapsed: 1:05", t => t.Length * 6, () => closed = true);
        Click(pane, NativeGameStatePane.Width - 15, 12)();
        Assert.True(closed);
        Assert.All(pane.Marks, m => Assert.True(m.Box.Y >= 0 && m.Box.Bottom <= pane.Height, $"{m}"));
    }

    [Fact]
    public void The_message_box_has_ok_and_abort_at_the_originals_places()   // efpopup.cpp:103-112
    {
        string answer = "";
        var pane = new NativePane(NativeMessagePane.Width, NativeMessagePane.Height);
        NativeMessagePane.Build(pane, "Quit?", "", () => answer = "ok", () => answer = "abort");
        Click(pane, 111, 171)();
        Assert.Equal("ok", answer);
        Click(pane, 291, 171)();
        Assert.Equal("abort", answer);
    }

    [GeneratedRegex("\"([a-z0-9_]+(?:bmp|ej2|foz)|[a-z0-9_/]+\\.png)\"", RegexOptions.IgnoreCase)] private static partial Regex Art();

    /// <summary>Every picture a pane names is in the original's artwork.</summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Every_picture_of_the_panes_is_there()
    {
        Require.Artwork();
        IAssetSource artwork = new DirectoryAssetSource(ExternalPaths.Resolve(ExternalResourceKind.Artwork));
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AllegianceCore.slnx"))) root = Path.GetDirectoryName(root)!;
        int seen = 0;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src", "Allegiance.ClientCore.Game", "Rendering"), "Native*Pane.cs"))
            foreach (Match m in Art().Matches(File.ReadAllText(file)))
            {
                string art = m.Groups[1].Value;
                seen++;
                Assert.True(art.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? artwork.Exists(art) : HangarArt.ResolvePath(artwork, art) is not null,
                    $"{Path.GetFileName(file)}: no '{art}'");
            }
        Assert.True(seen > 40, $"only {seen} names found");
    }

    /// <summary>loadout.mdl itself, so that a change of either is seen.</summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void The_loadouts_places_are_those_of_its_script()
    {
        Require.Artwork();
        string script = File.ReadAllText(Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "loadout.mdl"));
        script = script[script.IndexOf("loadoutDefault =", StringComparison.Ordinal)..];
        script = script[..script.IndexOf(']')];
        var places = Regex.Matches(script, @"\(equipmentType(\w+),\s*(\d+),.*?Point\(\s*(\d+),\s*(\d+)\)");
        Assert.Equal(19, places.Count);
        foreach (Match m in places)
        {
            byte mount = byte.Parse(m.Groups[2].Value);
            var want = new Point(int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value));
            var got = m.Groups[1].Value switch
            {
                "Cargo" => NativeLoadoutPane.PlaceOfCargo(mount),
                "Turret" => NativeLoadoutPane.PlaceOf(new(EquipmentType.Weapon, (byte)(mount + 4), true), 4),
                "Chaff" => NativeLoadoutPane.PlaceOf(new(EquipmentType.ChaffLauncher, mount, false), 4),
                var other => NativeLoadoutPane.PlaceOf(new(Enum.Parse<EquipmentType>(other), mount, false), 4),
            };
            Assert.Equal(want, got);
        }
    }
}
