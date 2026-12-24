using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Srv = Allegiance.Server.Server;

namespace Allegiance.ClientCore.Tests;

/// <summary>P1191 — a crystal pack beside the untouched stock artwork: absent, partial, wrong, hostile and correct. The
/// pack is made at run time in the temp folder from <see cref="P1160BExpansion"/>'s small core.</summary>
[Collection("LiveNetwork")]
[Trait("Requires", "Artwork")]
public sealed class P1191PackTests(P1160BExpansion expansion, Xunit.Abstractions.ITestOutputHelper output) : IClassFixture<P1160BExpansion>, IDisposable
{
    private const string Core = P1160BExpansion.File, Mesh = P1160BExpansion.Model + ".mdl", Shape = P1160BExpansion.Model + ".cvh";
    private readonly List<string> _folders = [];
    private readonly string? _before = Environment.GetEnvironmentVariable(ExternalPaths.CrystalPackEnvVar);

    public void Dispose()
    {
        Use(_before);
        foreach (string folder in _folders) Directory.Delete(folder, true);
    }

    private static string Stock => ExternalPaths.Resolve(ExternalResourceKind.Artwork);
    private static void Use(string? pack) => Environment.SetEnvironmentVariable(ExternalPaths.CrystalPackEnvVar, pack);
    private static string? Problem(string pack) { var (loaded, problem) = ExpansionPack.Load(pack, Stock); Assert.Null(loaded); return problem; }

    private string Temp()
    {
        string dir = Directory.CreateTempSubdirectory("p1191-").FullName;
        _folders.Add(dir);
        return dir;
    }

    /// <summary>A correct pack, then <paramref name="files"/> changes its files before they are listed, and
    /// <paramref name="manifest"/> what is listed.</summary>
    private string Pack(Action<string>? files = null, Action<JsonObject>? manifest = null)
    {
        Require.Artwork();
        string dir = Temp();
        foreach (string name in new[] { Core, Mesh, Shape }) File.WriteAllBytes(Path.Combine(dir, name), File.ReadAllBytes(Path.Combine(expansion.Dir, name)));
        files?.Invoke(dir);
        var list = new JsonArray();
        foreach (string file in Directory.EnumerateFiles(dir).Order(StringComparer.Ordinal))
        {
            byte[] bytes = File.ReadAllBytes(file);
            list.Add(new JsonObject { ["name"] = Path.GetFileName(file), ["size"] = bytes.Length, ["sha256"] = Convert.ToHexString(SHA256.HashData(bytes)) });
        }
        var json = new JsonObject { ["format"] = 1, ["core"] = Core, ["files"] = list };
        manifest?.Invoke(json);
        File.WriteAllText(Path.Combine(dir, ExpansionPack.ManifestFile), json.ToJsonString());
        return dir;
    }

    private static JsonObject Entry(JsonObject manifest, string name) => manifest["files"]!.AsArray().Select(f => f!.AsObject()).Single(f => (string?)f["name"] == name);

    // ── the folder ───────────────────────────────────────────────────────────

    [SkippableFact]
    public void A_correct_pack_loads_and_serves_only_what_it_lists()
    {
        string dir = Pack();
        File.WriteAllText(Path.Combine(dir, "readme.txt"), "not listed");
        var (pack, problem) = ExpansionPack.Load(dir, Stock);
        Assert.Null(problem);
        Assert.Equal((P1160BExpansion.Race, "Test Hive", "the TestExp pack"), ((short)pack!.Expansion.NewRaces[0].Id, pack.Expansion.NewRaces[0].Name, pack.Label));
        Assert.Equal([Shape, Mesh, Core], pack.Names.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(Mesh, pack.NameOf(Mesh.ToUpperInvariant()));
        Assert.Null(pack.NameOf("readme.txt"));
        Assert.Null(pack.NameOf("../" + Mesh));
        Assert.Throws<FileNotFoundException>(() => pack.Read("readme.txt"));
        // changed after it was checked: the bytes are never handed out
        File.AppendAllText(Path.Combine(dir, Mesh), "x");
        Assert.ThrowsAny<Exception>(() => pack.Read(Mesh));
    }

    [SkippableFact]
    public void No_folder_or_an_unrelated_one_is_no_pack_and_no_complaint()
    {
        Assert.Equal(default, ExpansionPack.Load("", Stock));
        Assert.Equal(default, ExpansionPack.Load(Path.Combine(Temp(), "none"), Stock));
        string dir = Temp();
        File.WriteAllText(Path.Combine(dir, "README.txt"), "put the pack here");
        Assert.Equal(default, ExpansionPack.Load(dir, Stock));
        File.WriteAllText(Path.Combine(dir, Mesh), "x");
        Assert.Equal("pack.json is missing.", Problem(dir));
    }

    [SkippableFact]
    public void A_partial_or_changed_pack_is_refused_whole()
    {
        string partial = Pack();
        File.Delete(Path.Combine(partial, Shape));
        Assert.Equal("it is not complete: expfig01.cvh is missing.", Problem(partial));
        Assert.Equal("it is not complete: expfig01.cvh missing.", Problem(Pack(d => File.Delete(Path.Combine(d, Shape)))));
        string changed = Pack();
        byte[] mesh = File.ReadAllBytes(Path.Combine(changed, Mesh));
        mesh[^1] ^= 1;
        File.WriteAllBytes(Path.Combine(changed, Mesh), mesh);
        Assert.Equal("expfig01.mdl is not the file pack.json describes. Copy the pack again.", Problem(changed));
        // its texture is neither in the pack nor in the artwork folder
        Assert.Equal("it is not complete: fig3zbmp.mdl, the texture of expfig01.mdl, is missing.", Problem(Pack(d => Rename(d, "fig30bmp", "fig3zbmp"))));
    }

    private static void Rename(string dir, string from, string to)
    {
        byte[] b = File.ReadAllBytes(Path.Combine(dir, Mesh)), name = System.Text.Encoding.ASCII.GetBytes(from);
        int at = b.AsSpan().IndexOf(name);
        Assert.True(at > 0);
        System.Text.Encoding.ASCII.GetBytes(to).CopyTo(b, at);
        File.WriteAllBytes(Path.Combine(dir, Mesh), b);
    }

    /// <summary>By name in any case, and by name with another ending: a new <c>bom20.cvh</c> beside a stock
    /// <c>bom20.mdl</c> would change a stock ship too.</summary>
    [SkippableTheory]
    [InlineData("fig30.cvh")] [InlineData("FIG30.mdl")] [InlineData("fig30bmp.cvh")]
    public void A_pack_that_names_a_stock_file_is_refused(string name)
    {
        string? problem = Problem(Pack(d => File.WriteAllText(Path.Combine(d, name), "x")));
        Assert.StartsWith($"it brings {name}, but the artwork folder already has fig30", problem);
        Assert.EndsWith("A pack may only add files.", problem);
    }

    [SkippableFact]
    public void Installed_by_hand_as_well_the_pack_steps_back_and_the_loose_files_keep_working()
    {
        Use(Pack());
        var (pack, problem) = ExpansionPack.Installed(expansion.Dir);
        Assert.Null(pack);
        Assert.Contains("already has", problem);
        Assert.Single(SkirmishCore.Installed(expansion.Dir), c => c.FileName == Core);
    }

    [SkippableFact]
    public void A_core_that_is_not_an_expansion_is_refused()
    {
        string stockCopy = Pack(d => File.WriteAllBytes(Path.Combine(d, Core), File.ReadAllBytes(Path.Combine(Stock, ExpansionCore.StockFile))));
        Assert.StartsWith("TestExp.igc does not fit PCore001.igc", Problem(stockCopy));
        Assert.Equal("TestExp.igc is damaged.", Problem(Pack(d => File.WriteAllText(Path.Combine(d, Core), "not a core"))));
        Assert.Equal("expfig01.mdl is damaged.", Problem(Pack(d => File.WriteAllText(Path.Combine(d, Mesh), "not a model"))));
        Assert.Equal("expfig01.cvh is damaged.", Problem(Pack(d => File.WriteAllText(Path.Combine(d, Shape), "not a shape"))));
        Assert.Equal("other01.cvh does not belong to a ship or station that it adds.", Problem(Pack(d => File.WriteAllText(Path.Combine(d, "other01.cvh"), "x"))));
    }

    // ── hostile manifests ────────────────────────────────────────────────────

    [SkippableTheory]
    [InlineData("../expfig01.mdl")] [InlineData("..\\expfig01.mdl")] [InlineData("sub/expfig01.mdl")] [InlineData("/etc/x.mdl")] [InlineData("C:x.mdl")]
    [InlineData("x.mdl:y.mdl")] [InlineData(".mdl")] [InlineData("..mdl")] [InlineData("a.b.mdl")] [InlineData("con.mdl")] [InlineData("Lpt1.mdl")] [InlineData("x.dll")]
    [InlineData("x.mdl ")] [InlineData("a\nb.mdl")] [InlineData("é.mdl")] [InlineData("")] [InlineData("pack.json")]
    public void A_name_that_is_not_a_plain_file_name_is_refused(string name)
    {
        string? problem = Problem(Pack(manifest: m => Entry(m, Mesh)["name"] = name));
        Assert.EndsWith("is not a file name a pack may use.", problem);
        Assert.Equal(problem, GameTerms.Printable(problem));
    }

    [SkippableFact]
    public void Sizes_and_counts_are_limited_and_odd_manifests_refused()
    {
        Assert.Equal("expfig01.mdl has a size that is not allowed.", Problem(Pack(manifest: m => Entry(m, Mesh)["size"] = ExpansionPack.MaxFileBytes + 1)));
        Assert.Equal("expfig01.mdl has a size that is not allowed.", Problem(Pack(manifest: m => Entry(m, Mesh)["size"] = -1)));
        Assert.Equal("pack.json lists EXPFIG01.MDL twice.", Problem(Pack(manifest: m => { var e = Entry(m, Mesh).DeepClone(); e["name"] = "EXPFIG01.MDL"; m["files"]!.AsArray().Add(e); })));
        void Many(JsonObject m, int count, long size) { for (int i = 0; i < count; i++) { var e = Entry(m, Mesh).DeepClone(); e["name"] = $"m{i}.mdl"; e["size"] = size; m["files"]!.AsArray().Add(e); } }
        Assert.Equal("it is larger than 512 MB.", Problem(Pack(manifest: m => Many(m, 9, ExpansionPack.MaxFileBytes))));
        Assert.Equal("pack.json must list 1 to 512 files.", Problem(Pack(manifest: m => Many(m, 512, 1))));
        Assert.Equal("pack.json must list 1 to 512 files.", Problem(Pack(manifest: m => m["files"] = new JsonArray())));
        Assert.Equal("it was made for another version of the game.", Problem(Pack(manifest: m => m["format"] = 2)));
        Assert.Equal("it must hold exactly one core, the one it names.", Problem(Pack(manifest: m => m["core"] = "Other.igc")));
        foreach (Action<JsonObject> odd in new Action<JsonObject>[] { m => m["run"] = "x", m => m.Remove("files"), m => m.Remove("format"), m => m["files"] = 5, m => m["core"] = 5,
            m => Entry(m, Mesh)["sha256"] = "zz", m => Entry(m, Mesh)["size"] = "1", m => Entry(m, Mesh)["size"] = 1.5, m => Entry(m, Mesh)["url"] = "x", m => m["files"]!.AsArray().Add(null) })
            Assert.Equal("pack.json is damaged.", Problem(Pack(manifest: odd)));
        foreach (string text in new[] { "{", "[]", "null", "{\"format\":1,\"format\":1}", new string('[', 5000) })
        {
            string dir = Pack();
            File.WriteAllText(Path.Combine(dir, ExpansionPack.ManifestFile), text);
            Assert.Equal("pack.json is damaged.", Problem(dir));
        }
        string big = Pack();
        File.WriteAllText(Path.Combine(big, ExpansionPack.ManifestFile), new string(' ', ExpansionPack.MaxManifestBytes + 1));
        Assert.Equal("pack.json is empty or too large.", Problem(big));
    }

    [SkippableTheory]
    [InlineData(Mesh)] [InlineData(Core)] [InlineData(ExpansionPack.ManifestFile)]
    public void A_link_is_refused_even_when_it_points_at_the_right_bytes(string name)
    {
        Skip.If(OperatingSystem.IsWindows(), "links need a privilege there");
        string dir = Pack(), outside = Path.Combine(Temp(), name);
        File.Move(Path.Combine(dir, name), outside);
        File.CreateSymbolicLink(Path.Combine(dir, name), outside);
        Assert.Equal($"{name} is a link. A pack must hold the files themselves.", Problem(dir));
    }

    /// <summary>A model file may describe a tree far larger or deeper than itself.</summary>
    [Fact]
    public void A_crafted_model_file_is_refused_and_does_not_end_the_process()
    {
        static byte[] File(uint exports, Action<BinaryWriter> body)
        {
            using var m = new MemoryStream();
            using var w = new BinaryWriter(m);
            foreach (uint v in new uint[] { 0xDEBADF00, 0x00010000, 0, 0, exports, 0 }) w.Write(v);
            if (exports == 1) w.Write("object\0\0"u8);
            body(w);
            return m.ToArray();
        }
        Assert.Throws<InvalidDataException>(() => MdlFile.Parse(File(1, w => { w.Write(0u); for (int i = 0; i < 1_000_000; i++) { w.Write(5u); w.Write(1u); } })));
        Assert.Throws<InvalidDataException>(() => MdlFile.Parse(File(uint.MaxValue, _ => { })));
        Assert.Throws<InvalidDataException>(() => MdlFile.Parse(File(1, w => { w.Write(0u); w.Write(5u); w.Write(uint.MaxValue / 2); })));
    }

    // ── where it is looked for ───────────────────────────────────────────────

    [Fact]
    public void The_fixed_folder_lies_beside_the_player_settings_and_a_setting_can_name_another()
    {
        string home = Temp(), empty = Temp();
        string? Env(string name) => name == ExternalPaths.PlayerSettingsEnvVar ? Path.Combine(home, "player.json") : null;
        string folder = Path.Combine(home, "packs", "crystal");
        Assert.Equal(folder, ExternalPaths.CrystalPackFolder(Env));
        Assert.Equal("", ExternalPaths.Resolve(ExternalResourceKind.CrystalPack, empty, empty, Env));
        Directory.CreateDirectory(folder);
        Assert.Equal(folder, ExternalPaths.Resolve(ExternalResourceKind.CrystalPack, empty, empty, Env));
        Assert.Equal("/other", ExternalPaths.Resolve(ExternalResourceKind.CrystalPack, empty, empty, n => n == ExternalPaths.CrystalPackEnvVar ? "/other" : Env(n)));
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AllegianceCore", "packs", "crystal"), ExternalPaths.CrystalPackFolder(_ => null));
    }

    // ── everybody who opens the core ─────────────────────────────────────────

    private static Srv Boot(string artwork, string core)
    {
        var server = new Srv { SpawnInitialMinersAtBoot = false };
        try
        {
            server.Boot(new ServerConfig
            {
                ArtPath = artwork, StaticCore = core, Port = 0, UpdatesPerSecond = 20,
                Games = [new GameConfig { Name = "Hive", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], AutoStart = false }],
            });
            return server;
        }
        catch { server.Dispose(); throw; }
    }

    private static T Hidden<T>(Srv server, string field) => (T)typeof(Srv).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(server)!;
    private static IReadOnlyList<ContentPack> Needed(Srv server) => Hidden<IReadOnlyList<ContentPack>>(server, "_neededContent");
    private static CvhFile? Hull(Srv server, string model) =>
        (CvhFile?)typeof(Srv).GetMethod("LoadHull", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(server, [model]);

    [SkippableFact]
    public void Server_client_screen_bots_and_drawing_all_use_the_pack_and_uninstalling_returns_to_stock()
    {
        string dir = Pack();
        Use(dir);
        // Skirmish
        var choice = SkirmishCore.Installed().Single(c => !c.IsStock);
        Assert.Equal((Core, "Test Hive"), (choice.FileName, choice.Name));
        choice.RequireFiles(Stock);
        // server
        using (var server = Boot(Stock, Core))
        {
            using var loose = Boot(expansion.Dir, Core);
            Assert.Equal(Needed(loose), Needed(server));                          // the wire does not know how it was installed
            // client: the same bytes for the core, and for the shape a server collides with
            Assert.Equal(Needed(server), InstalledContent.Answer(new() { Content = Needed(server) }).Content);
            var assets = AssetSources.WithExpansion(new DirectoryAssetSource(Stock), ExpansionPack.Installed(Stock).Pack);
            byte[] onDisk = File.ReadAllBytes(Path.Combine(dir, Shape));
            Assert.Equal(SHA256.HashData(onDisk), SHA256.HashData(AssetSources.ReadAllBytes(assets, Shape)));
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(CvhReader.Parse(AssetSources.ReadAllText(assets, Shape))), System.Text.Json.JsonSerializer.Serialize(Hull(server, P1160BExpansion.Model)));
            Assert.True(assets.Exists(Mesh));
            Assert.True(assets.Exists("fig30.mdl"));
            Assert.Null(Hull(server, "nothing"));
        }
        // the hangar's, the replay's and each bot connection's core
        using (var session = new ConnectionSession()) Assert.True(session.World.MissionCoreResolver(P1160BExpansion.File)!.Civilizations.ContainsKey(P1160BExpansion.Race));
        // the bots' own planning core
        using (P1160BExpansion.Drive(Stock, Core)) Assert.True(Catalog.RepresentativeCore().HullTypes.ContainsKey(P1160BExpansion.Fighter));

        // a stock server does not look at it
        using (var stock = Boot(Stock, ExpansionCore.StockFile))
        {
            Assert.Empty(Needed(stock));
            Assert.Null(Hull(stock, P1160BExpansion.Model));
        }

        // uninstalled
        Use(Path.Combine(dir, "gone"));
        Assert.Same(SkirmishCore.Stock, Assert.Single(SkirmishCore.Installed()));
        var bare = new DirectoryAssetSource(Stock);
        Assert.Same(bare, AssetSources.WithExpansion(bare, ExpansionPack.Installed(Stock).Pack));
        using (var session = new ConnectionSession()) Assert.Null(session.World.MissionCoreResolver(Core));
        Assert.Contains("not found under artPath", Assert.Throws<InvalidDataException>(() => Boot(Stock, Core)).Message);
    }

    [SkippableFact]
    public void A_server_with_a_broken_pack_says_why_it_does_not_start()
    {
        string dir = Pack();
        File.Delete(Path.Combine(dir, Shape));
        Use(dir);
        Assert.EndsWith("the crystal pack was not loaded: it is not complete: expfig01.cvh is missing.",
            Assert.Throws<InvalidDataException>(() => Boot(Stock, Core)).Message);
        using var stock = Boot(Stock, ExpansionCore.StockFile);                   // and a stock game does not care
    }

    /// <summary>The sky pack lies over the artwork, the crystal pack under it: a stock file always wins.</summary>
    [SkippableFact]
    public void A_stock_file_wins_over_the_pack()
    {
        string late = Temp();
        var (pack, _) = ExpansionPack.Load(Pack(), Stock);
        var assets = AssetSources.WithExpansion(new DirectoryAssetSource(late), pack);
        Assert.Equal(pack!.Read(Mesh), AssetSources.ReadAllBytes(assets, Mesh));
        File.WriteAllText(Path.Combine(late, Mesh), "stock");
        Assert.Equal("stock", AssetSources.ReadAllText(assets, Mesh));
        Assert.Equal([Shape, Core], assets.Enumerate(".").Where(n => n != Mesh).Order(StringComparer.OrdinalIgnoreCase));
    }

    // ── joining ──────────────────────────────────────────────────────────────

    private static async Task<string?> Join(Srv server, ConnectionSession session)
    {
        var join = session.JoinAsync(server.BoundPort, "PILOT", new LogonRequest
        { CharacterName = "PILOT", FedsrvVer = LogonRequest.MsgVer, DwCookie = uint.MaxValue, CrcFileList = -1, Time = 1 });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!join.IsCompleted && watch.Elapsed.TotalSeconds < 20) { server.TickSim(); await Task.Delay(2); }
        try { await join.WaitAsync(TimeSpan.FromSeconds(1)); return null; }
        catch (InvalidOperationException refused) { return refused.Message; }
    }

    [SkippableFact]
    public async Task Absent_partial_wrong_and_correct_packs_at_a_server()
    {
        Use(Pack());
        using var server = Boot(Stock, Core);
        string partial = Pack(), other = Pack(d => { byte[] b = File.ReadAllBytes(Path.Combine(d, Core)); b[0]++; File.WriteAllBytes(Path.Combine(d, Core), b); });
        File.Delete(Path.Combine(partial, Mesh));
        const string install = "Install the TestExp pack to join: this server uses it and you do not have it. README-PLAYERS.txt says how.";
        foreach (var (pack, sentence) in new[]
        {
            (Pack(), null),
            (Path.Combine(partial, "none"), install),
            (partial, install + " Your crystal pack was not loaded: it is not complete: expfig01.mdl is missing."),
            (other, "Install this server's copy of the TestExp pack to join: yours is different. README-PLAYERS.txt says how."),
        })
        {
            Use(pack);
            await using var session = new ConnectionSession();
            Assert.Equal(sentence, await Join(server, session));
            // the same words before joining, in the game list
            var needs = new GameTerms { Content = Needed(server) };
            var status = new TermsStatus();
            await status.PrepareAsync([needs]);
            Assert.Equal(sentence, status.Problem(needs));
            if (sentence is not null) continue;
            session.SendPositionReq(0);                                           // the mission's own core check
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (session.World.JoinError is null && session.World.JoinedShipId is null && watch.Elapsed.TotalSeconds < 20) { server.TickSim(); await Task.Delay(2); }
            Assert.Null(session.World.JoinError);
            Assert.True(session.World.MissionCore!.HullTypes.ContainsKey(P1160BExpansion.Fighter));
        }
        // installed by hand, the old way, against a server with the pack
        Use(null);
        await using var byHand = new ConnectionSession { InstalledTerms = needs => InstalledContent.Answer(expansion.Dir, needs) };
        Assert.Null(await Join(server, byHand));
    }

    // ── whole matches ────────────────────────────────────────────────────────

    /// <summary>Bots in this process and in their own, beside the stock artwork: they buy the new race's fighter and
    /// hit with its gun, and with the pack gone the next match has neither.</summary>
    [SkippableTheory]
    [Trait("Tier", "Live")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Bots_play_a_whole_match_from_the_pack(bool inProcess)
    {
        await P1160BSkirmishLiveTests.Play(inProcess, SkirmishCore.Stock, output);
        Use(Pack());
        await P1160BSkirmishLiveTests.Play(inProcess, SkirmishCore.Installed().Single(c => !c.IsStock), output);
        Use(Path.Combine(Temp(), "none"));
        await P1160BSkirmishLiveTests.Play(inProcess, Assert.Single(SkirmishCore.Installed()), output);
    }

    [SkippableFact]
    [Trait("Tier", "Live")]
    public async Task A_recording_needs_the_pack_it_was_made_with()
    {
        Use(Pack());
        using var host = await SkirmishHost.StartAsync(new SkirmishOptions().On(SkirmishCore.Installed().Single(c => !c.IsStock)) with
        { PlayerCiv = P1160BExpansion.Race, EnemyCiv = 25, Seed = 1191, StartCountdownSeconds = 1 });
        var library = new MatchRecordingLibrary(Temp());
        var (session, recorder, _) = await MA039LiveMatchRecordingTests.Join(host, library);
        using (session)
        {
            var fly = MA039LiveMatchRecordingTests.Fly(session);
            await MA039LiveMatchRecordingTests.Until(() => recorder.State == MatchRecorderState.Recording, 60, "no match", fly);
            for (int i = 0; i < 60; i++) { fly(); await Task.Delay(50); }
            await host.StopAsync();
            recorder.Finish(MatchResult.Disconnected);
            await recorder.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
        string file = Assert.Single(library.List(MA039MatchRecordingTests.Version)).Path;
        StaticCore? Check()
        {
            using var viewer = new ConnectionSession();
            using var replay = new MatchReplay(file, MA039MatchRecordingTests.Version);
            return replay.CheckCore(viewer.World.MissionCoreResolver);
        }
        Assert.True(Check()!.HullTypes.ContainsKey(P1160BExpansion.Fighter));
        Use(Path.Combine(Temp(), "none"));
        Assert.Contains("\"TestExp\", which is not installed", Assert.Throws<MatchRecordingRefusedException>(Check).Message.Replace(".igc", ""));
    }
}
