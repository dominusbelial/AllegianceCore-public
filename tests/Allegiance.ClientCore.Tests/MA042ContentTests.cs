using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;

namespace Allegiance.ClientCore.Tests;

/// <summary>MA-042 — required content over a real connection: a server with an expansion core, and clients whose artwork
/// folder has it, lacks it, or has another build of it.</summary>
[Collection("LiveNetwork")]
[Trait("Requires", "Artwork")]
public sealed class MA042ContentTests(P1160BExpansion expansion) : IClassFixture<P1160BExpansion>, IDisposable
{
    private readonly List<string> _folders = [];
    private readonly string? _artwork = Environment.GetEnvironmentVariable(ExternalPaths.ArtworkEnvVar);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(ExternalPaths.ArtworkEnvVar, _artwork);
        foreach (string folder in _folders) Directory.Delete(folder, true);
    }

    private static string Stock => ExternalPaths.Resolve(ExternalResourceKind.Artwork);

    /// <summary>A small folder with the four files the check looks at.</summary>
    private string Folder(Action<string>? edit = null)
    {
        string dir = Directory.CreateTempSubdirectory("ma042-").FullName;
        _folders.Add(dir);
        foreach (string name in new[] { ExpansionCore.StockFile, P1160BExpansion.File, P1160BExpansion.Model + ".mdl", P1160BExpansion.Model + ".cvh" })
            File.WriteAllBytes(Path.Combine(dir, name), File.ReadAllBytes(Path.Combine(expansion.Dir, name)));
        edit?.Invoke(dir);
        return dir;
    }

    private Srv Server(string? core = null, bool grace = false)
    {
        var server = new Srv { SpawnInitialMinersAtBoot = false };
        server.Boot(new ServerConfig
        {
            ArtPath = expansion.Dir, StaticCore = core ?? P1160BExpansion.File, Port = 0, UpdatesPerSecond = 20,
            Reconnect = new ReconnectConfig { Enabled = grace, GraceSeconds = 30 },
            Games = [new GameConfig { Name = "Hive", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], AutoStart = false }],
        });
        return server;
    }

    private static async Task<T> Pump<T>(Srv server, Task<T> work)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!work.IsCompleted && watch.Elapsed.TotalSeconds < 20) { server.TickSim(); await Task.Delay(2); }
        return await work.WaitAsync(TimeSpan.FromSeconds(1));
    }

    private static async Task<string?> Join(Srv server, ConnectionSession session)
    {
        try
        {
            await Pump(server, session.JoinAsync(server.BoundPort, "PILOT", new LogonRequest
            { CharacterName = "PILOT", FedsrvVer = LogonRequest.MsgVer, DwCookie = uint.MaxValue, CrcFileList = -1, Time = 1 }));
            return null;
        }
        catch (InvalidOperationException refused) { return refused.Message; }
    }

    private static ConnectionSession Client(string artwork) => new() { InstalledTerms = needs => InstalledContent.Answer(artwork, needs) };

    [SkippableFact]
    public void A_stock_server_needs_nothing_and_an_expansion_needs_its_core_and_models()
    {
        Require.Artwork();
        using (var stock = Server(ExpansionCore.StockFile)) Assert.Empty(Needed(stock));
        using var server = Server();
        Assert.Equal([(ContentKind.Core, "TestExp.igc"), (ContentKind.Models, "TestExp")], Needed(server).Select(c => (c.Kind, c.Name)));
        // the same files give the same hashes in another folder
        Assert.Equal(Needed(server), InstalledContent.Answer(Folder(), new() { Content = Needed(server) }).Content);
    }

    /// <summary>A server may name its core by a path; players only see the file name.</summary>
    [SkippableFact]
    public void A_core_outside_the_artwork_folder_is_asked_for_by_its_file_name()
    {
        Require.Artwork();
        using var inside = Server();
        using var outside = Server(Path.Combine(Folder(), P1160BExpansion.File));
        Assert.Equal(Needed(inside), Needed(outside));
    }

    private static IReadOnlyList<ContentPack> Needed(Srv server) =>
        (IReadOnlyList<ContentPack>)typeof(Srv).GetField("_neededContent", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(server)!;

    [SkippableFact]
    public async Task Matching_content_joins_and_missing_or_different_content_is_named()
    {
        Require.Artwork();
        using var server = Server();
        string missing = "Install TestExp.igc and the TestExp models to join: this server uses them and your artwork folder does not have them.";
        (string Folder, string? Sentence)[] cases =
        [
            (Folder(), null),
            (Stock, missing),
            ("", missing),
            (Folder(d => File.AppendAllText(Path.Combine(d, "expfig01.mdl"), "x")), "Install this server's copy of the TestExp models to join: yours are different."),
            (Folder(d => File.Delete(Path.Combine(d, "expfig01.cvh"))), "Install the TestExp models to join: this server uses them and your artwork folder does not have them."),
            (Folder(d => { byte[] b = File.ReadAllBytes(Path.Combine(d, "TestExp.igc")); b[0]++; File.WriteAllBytes(Path.Combine(d, "TestExp.igc"), b); }),
                "Install this server's copy of TestExp.igc to join: yours is different."),
            (Folder(d => File.WriteAllText(Path.Combine(d, "TestExp.igc"), "not a core")), null!),
        ];
        foreach (var (folder, sentence) in cases)
        {
            await using var session = Client(folder);
            string? refusal = await Join(server, session);
            if (sentence is null && folder == cases[^1].Folder) { Assert.StartsWith("Install", refusal); continue; }   // unreadable: named, no crash
            Assert.Equal(sentence, refusal);
        }
    }

    [SkippableFact]
    public async Task A_resume_without_the_content_ends_with_the_sentence()
    {
        Require.Artwork();
        using var server = Server(grace: true);
        await using var session = Client(expansion.Dir);
        session.EnableAutoReconnect(10);
        Assert.Null(await Join(server, session));
        session.InstalledTerms = _ => new() { Rulesets = KnownRulesets.All };   // removed while playing
        var lost = new TaskCompletionSource<bool>();
        session.SessionLost += () => lost.TrySetResult(true);
        typeof(ConnectionSession).GetMethod("StartReconnectLoop", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(session, null);
        Assert.True(await Pump(server, lost.Task));
        Assert.StartsWith("Install TestExp.igc and the TestExp models to join", session.LossReason);
        Assert.Equal(1, session.ResumeAttempts);                                 // dialing again cannot help
    }

    /// <summary>An older server cannot name its core's hash, but its mission names the core and the version.</summary>
    [SkippableTheory]
    [InlineData(false)] [InlineData(true)]
    public async Task From_an_older_server_the_client_compares_what_that_server_says(bool other)
    {
        Require.Artwork();
        using var server = Server();
        typeof(Srv).GetField("_hasTerms", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(server, false);
        string folder = other ? Folder(d => { byte[] b = File.ReadAllBytes(Path.Combine(d, "TestExp.igc")); b[0]++; File.WriteAllBytes(Path.Combine(d, "TestExp.igc"), b); }) : expansion.Dir;
        Environment.SetEnvironmentVariable(ExternalPaths.ArtworkEnvVar, folder);
        await using var session = new ConnectionSession();
        Assert.Null(await Join(server, session));
        session.SendPositionReq(0);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (session.World.JoinError is null && session.World.JoinedShipId is null && watch.Elapsed.TotalSeconds < 20) { server.TickSim(); await Task.Delay(2); }
        Assert.Equal(other ? "Install this server's copy of TestExp.igc to join: yours is different." : null, session.World.JoinError);
        Assert.Equal(!other, session.World.JoinedShipId is not null);
    }

    // ── what the player reads before joining ─────────────────────────────────

    private static ServerListing Listing(string[]? rules = null, ListedContent[]? content = null) => new("id", "Server", "192.0.2.1", 6073, 3, 16,
        "Wing War", "PCore001.igc", "1", default, default, Game: new(true, 3, true, false, true, true, false, false, false, false, false, false, -1, 1000, Rulesets: rules),
        AcceptsGuests: true) { Content = content };

    [Fact]
    public async Task The_list_and_the_details_show_rules_and_content()
    {
        var pack = new ListedContent(1, "PCrys001.igc", new('A', 64));
        var listing = Listing(["zombie-1"], [pack, new(2, "PCrys001", new('B', 64))]);
        Assert.Contains("[zombie-1, PCrys001.igc]", listing.FormatRow());
        var status = new TermsStatus(_ => new() { Rulesets = KnownRulesets.All, Content = [new(ContentKind.Core, "PCrys001.igc", new('C', 64))] });
        await status.PrepareAsync([listing.Terms!]);
        var lines = ServerDirectorySearch.DetailsLines(listing, p => status.State(listing.Terms!, p));
        Assert.Contains("RULES:   zombie-1", lines);
        Assert.Equal(["NEEDS:   PCrys001.igc", "         (different)", "NEEDS:   PCrys001 models", "         (missing)"],
            lines.SkipWhile(l => !l.StartsWith("NEEDS", StringComparison.Ordinal)).Take(4));
        Assert.Equal("Install PCrys001.igc and the PCrys001 models to join: this server uses them and your artwork folder does not have the right files.", status.Problem(listing.Terms));
        // nothing announced, nothing shown
        Assert.DoesNotContain(ServerDirectorySearch.DetailsLines(Listing()), l => l.StartsWith("RULES") || l.StartsWith("NEEDS"));
        Assert.Null(Listing().Terms);
        // text that no honest server sends never reaches the screen
        Assert.Null(Listing(["\u001b[31m-1"], [new(1, "a\nb", new('A', 64))]).Terms);
    }

    [Fact]
    public async Task A_file_installed_meanwhile_is_seen_after_a_refresh()
    {
        bool installed = false;
        var needs = new GameTerms { Content = [new(ContentKind.Core, "X.igc", new('A', 64))] };
        var status = new TermsStatus(n => new() { Content = installed ? n.Content : [] });
        await status.PrepareAsync([needs]);
        Assert.NotNull(status.Problem(needs));
        installed = true;
        await status.PrepareAsync([needs]);
        Assert.NotNull(status.Problem(needs));
        status.Refresh();
        await status.PrepareAsync([needs]);
        Assert.Null(status.Problem(needs));
    }

    [Fact]
    public void Quick_play_passes_over_a_game_it_cannot_play()
    {
        var game = Listing(["other-1"]);
        game = game with { Game = game.Game! with { MaxPlayersPerGame = 16, AnySlotsAvailable = true } };
        var status = new TermsStatus();
        var (server, why) = QuickPlayChoice.Choose([game], "2.0.0", false, lacksContent: s => status.Problem(s.Terms) is not null);
        Assert.Null(server);
        Assert.Equal(QuickPlayChoice.Reject.NeedsContent, why);
        Assert.Contains("rules or content", QuickPlayText.NothingToJoin(why));
        var known = game with { Game = game.Game! with { Rulesets = ["zombie-1"] } };
        Assert.NotNull(QuickPlayChoice.Choose([game, known], "2.0.0", false, lacksContent: s => status.Problem(s.Terms) is not null).Server);
        Assert.StartsWith("Install X", QuickPlayText.Join(new InvalidOperationException("Install X.igc to join: yours is different."), "Server"));
    }
}
