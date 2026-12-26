using Allegiance.ClientCore.MonoGame;
using Allegiance.Core;
using Allegiance.Update.Remodel;
using Command = Allegiance.ClientCore.MonoGame.RemodelPackScreenModel.Command;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>RP1 — what the menu offers in every state, and where the game finds the pack. The download itself is tested in Allegiance.Update.Tests.</summary>
public class RP1RemodelMenuTests
{
    private static RemodelPackManifest Pack(RemodelPackKind kind, string version = "1.0.0") => new()
    {
        Format = RemodelPackFormat.Format, Name = "Remodelled ships", Version = version, Kind = RemodelPackFormat.KindName(kind), UnpackedBytes = 4_000_000_000,
        FileCount = 10, Index = new("x", 1, ""), Parts = [new("x", kind == RemodelPackKind.Full ? 1_990_000_000 : 1_500_000_000, "", 1)],
    };

    private static readonly RemodelStatus None = new() { Look = RemodelLook.NotPublished };
    private static readonly RemodelStatus Offers = new() { Look = RemodelLook.Published, Standard = Pack(RemodelPackKind.Standard), Full = Pack(RemodelPackKind.Full) };
    private static readonly RemodelStatus Installed = Offers with { Installed = new("standard-1.0.0-00000000", "standard", "Remodelled ships", "1.0.0", null, true) };
    private static readonly RemodelStatus Loading = Offers with { Phase = RemodelPhase.Downloading, Kind = RemodelPackKind.Full, Version = "1.0.0", Done = 500_000_000, Total = 2_000_000_000, SecondsLeft = 100, Part = 1, Parts = 2 };

    private static RemodelPackScreenModel Open(RemodelStatus status)
    {
        var screen = new RemodelPackScreenModel();
        screen.Open(status);
        return screen;
    }

    private static Command[] Commands(RemodelStatus status) => [.. Open(status).Buttons.Select(b => b.Command)];
    private static string Words(RemodelPackScreenModel screen) => string.Join("\n", screen.Lines().Select(l => l.Text));

    [Fact]
    public void Every_state_has_its_buttons()
    {
        Assert.Equal([Command.GetStandard, Command.GetFull, Command.Leave], Commands(Offers));
        Assert.Equal([Command.Look, Command.Leave], Commands(None));
        Assert.Equal([Command.Leave], Commands(Offers with { OwnFolder = true }));
        Assert.Equal([Command.Pause, Command.Cancel, Command.Leave], Commands(Loading));
        Assert.Equal([Command.GoOn, Command.Cancel, Command.Leave], Commands(Loading with { Phase = RemodelPhase.Paused }));
        Assert.Equal([Command.GoOn, Command.Cancel, Command.Leave], Commands(Loading with { Phase = RemodelPhase.Failed }));
        Assert.Equal([Command.GetFull, Command.Remove, Command.Leave], Commands(Installed));   // the one that is there is not offered again
        Assert.Equal([Command.GetStandard, Command.GetFull, Command.Remove, Command.Leave], Commands(Installed with { Standard = Pack(RemodelPackKind.Standard, "1.0.1") }));
        Assert.Equal([Command.GetStandard, Command.GetFull, Command.Remove, Command.Leave], Commands(Installed with { Damage = "damaged" }));
    }

    [Fact]
    public void The_words_name_sizes_progress_and_versions()
    {
        string offers = Words(Open(Offers));
        Assert.Contains("1.5 GB to download", offers);
        Assert.Contains("of free disk space", offers);
        Assert.Contains("500 of 2,000 MB (25 %), about 2 minutes left", Words(Open(Loading)));
        Assert.Contains("version 1.0.0", Words(Open(Installed)));
        Assert.Contains("1.0.1", Words(Open(Installed with { Standard = Pack(RemodelPackKind.Standard, "1.0.1") })));
        Assert.Contains("start it again", Words(Open(Installed with { RestartNeeded = true })));
        Assert.Contains("not published yet", Words(Open(None)));
        Assert.Equal("not published yet", RemodelPackScreenModel.Short(None));
        Assert.Equal("less than a minute left", RemodelPackScreenModel.TimeLeft(20));
        Assert.Equal("about 1 h 30 min left", RemodelPackScreenModel.TimeLeft(5400));
    }

    [Fact]
    public void Cancel_and_remove_ask_first_and_no_is_highlighted()
    {
        foreach (var (status, command) in new[] { (Loading, Command.Cancel), (Installed, Command.Remove) })
        {
            var screen = Open(status);
            screen.Select(1);
            Assert.Equal(Command.None, screen.Activate());
            Assert.Equal(Command.No, screen.Buttons[screen.Selected].Command);
            Assert.False(screen.Back());   // ESC is a "no", not a way out
            screen.Select(1);
            screen.Activate();
            screen.Move(-1);
            Assert.Equal(command, screen.Activate());
        }
    }

    /// <summary>The download ends just when the player presses ENTER on "Pause": that must not start another pack.</summary>
    [Fact]
    public void A_button_that_goes_away_never_becomes_a_download()
    {
        var screen = Open(Loading);
        Assert.Equal(Command.Pause, screen.Buttons[screen.Selected].Command);
        screen.Show(Loading with { Phase = RemodelPhase.Paused });
        Assert.Equal(Command.GoOn, screen.Buttons[screen.Selected].Command);
        screen.Show(Installed with { RestartNeeded = true });
        Assert.Equal(Command.Leave, screen.Activate());
    }

    [Fact]
    public void The_main_menu_offers_once_there_is_something_and_until_it_is_dismissed()
    {
        Assert.Equal((null, false), RemodelPackScreenModel.MainMenu(None, false));
        Assert.Equal((null, false), RemodelPackScreenModel.MainMenu(new() { Look = RemodelLook.Unreachable }, false));
        Assert.True(RemodelPackScreenModel.MainMenu(Offers, false).Dismissable);
        Assert.Equal((null, false), RemodelPackScreenModel.MainMenu(Offers, true));
        Assert.Equal((null, false), RemodelPackScreenModel.MainMenu(Installed, false));
        Assert.Equal((null, false), RemodelPackScreenModel.MainMenu(Offers with { OwnFolder = true }, false));
        Assert.Equal(("Remodels: 25 %", false), RemodelPackScreenModel.MainMenu(Loading, true));   // the player's own download stays visible
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    public void Nothing_lies_over_anything_else(int w, int h)
    {
        var entries = IntroScreenModel.Entries(lanHosting: true, lanDiscovery: true, recordings: true, challenges: true, quickSkirmish: "QUICK SKIRMISH");
        var layout = IntroScreenModel.MainLayout(w, h, entries);
        var places = RemodelPackScreenModel.MainMenuPlaces(w, h, entries, 2);
        Assert.Equal(2, places.Length);
        Assert.True(places[0].Bottom <= places[1].Y && places[1].Right <= w);
        Assert.All(places, p => Assert.All(layout.Rows, r => Assert.True(p.X >= r.Right)));
        Assert.True(QuickPlayScreenModel.Entry(w, h, entries)!.Value.Bottom <= places[0].Y);

        var screen = Open(Installed with { Standard = Pack(RemodelPackKind.Standard, "1.0.1") });
        var bar = screen.BarPlace(w, h);
        Assert.True(bar.Bottom < screen.Row(0, w, h).Y);
        for (int i = 0; i < screen.Buttons.Count; i++) Assert.Equal(i, screen.Hit(screen.Row(i, w, h).CenterX, screen.Row(i, w, h).CenterY, w, h));
        Assert.True(screen.Row(3, w, h).Bottom < h - 40);
    }

    [Fact]
    public void The_options_have_the_row_only_where_packs_can_be_downloaded()
    {
        var menu = new OptionsMenuModel();
        var state = new OptionsMenuModel.OptionsState(false, false, false, false, false, 0.05f);
        Assert.DoesNotContain(menu.Rows(state), r => r.Command == OptionsMenuModel.OptionsCommand.OpenRemodels);
        var row = menu.Rows(state with { Remodels = "not published yet" })[1];
        Assert.Equal(("Remodelled Ships: not published yet", OptionsMenuModel.OptionsCommand.OpenRemodels), (row.Label, row.Command!.Value));
    }

    [Fact]
    public void The_dismissed_offer_is_saved_and_an_untouched_profile_stays_as_it_was()
    {
        string file = Path.Combine(Directory.CreateTempSubdirectory("rp1").FullName, "player.json");
        try
        {
            new IntroPreferences().Save(file);
            Assert.DoesNotContain("RemodelOffer", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
            new IntroPreferences { RemodelOfferDismissed = true }.Save(file);
            Assert.True(IntroPreferences.Load(file).RemodelOfferDismissed);
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, true); }
    }

    [Fact]
    public void The_game_finds_the_installed_pack_and_a_named_folder_wins()
    {
        string home = Directory.CreateTempSubdirectory("rp1").FullName, root = Path.Combine(home, "packs", "remodel"), pack = Path.Combine(root, "full-1.2.0-0123abcd");
        try
        {
            string Resolve(string? named) => ExternalPaths.Resolve(ExternalResourceKind.RemodelPack, home, home, name => name switch
            {
                "ALLEGIANCE_PLAYER_SETTINGS" => Path.Combine(home, "player.json"),
                "ALLEGIANCE_REMODEL_PACK_PATH" => named,
                _ => null,
            });
            File.WriteAllText(Path.Combine(home, "local.env"), "");
            Assert.Equal("", Resolve(null));
            Directory.CreateDirectory(pack);
            File.WriteAllText(Path.Combine(root, "current.json"), """{ "folder": "full-1.2.0-0123abcd" }""");
            Assert.Equal(pack, Resolve(null));
            Assert.Equal("elsewhere", Resolve("elsewhere"));
            foreach (string bad in new[] { "{", "[]", "{}", """{ "folder": "../../secret" }""", """{ "folder": "full-9.9.9-0123abcd" }""" })
            {
                File.WriteAllText(Path.Combine(root, "current.json"), bad);
                Assert.Equal("", Resolve(null));
            }
        }
        finally { Directory.Delete(home, true); }
    }
}
