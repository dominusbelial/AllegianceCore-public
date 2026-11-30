using System.Diagnostics;
using System.Globalization;
using Allegiance.ClientCore.MonoGame;
using Allegiance.Server;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1116 (Quest Q4) — the offline skirmish on the Android/Quest panel:
/// the offline profile (2v2 default, 4v4 max, in-process bots, bounded bot
/// threads), the server's extracted artwork set, the LAN-hidden intro menu,
/// the lifecycle rule (pause/resume/stop), the no-ASP.NET boot seam and the
/// loopback-only contract, each with its own proof.
/// </summary>
[Collection("LiveNetwork")]
public sealed class P1116OfflineSkirmishTests(ITestOutputHelper output)
{
    // ── item 3 — the phone-class budget ───────────────────────────────────────
    [Fact]
    public void Panel_profile_defaults_to_2v2_and_offers_at_most_4v4()
    {
        var profile = SkirmishProfile.Panel;
        Assert.Equal([SkirmishSize.Duo, SkirmishSize.Squad], profile.Sizes);
        Assert.Equal(SkirmishSize.Duo, profile.DefaultSize);
        Assert.Equal(4, profile.MaxTeamSize);

        var options = profile.Apply(new SkirmishOptions { Size = profile.DefaultSize });
        Assert.True(options.OfflinePanel);
        Assert.True(options.InProcessBots);
        Assert.Equal(SkirmishSize.Duo, options.Size);
        Assert.Equal(2, options.TeamSize);
        Assert.Equal(2 * 2 + 4, options.SeatCount);

        // A bigger request is clamped to the largest offered fleet, never hosted.
        Assert.Equal(SkirmishSize.Squad, profile.ClampSize(SkirmishSize.Grand));
        Assert.Equal(SkirmishSize.Squad, profile.ClampSize(SkirmishSize.Small));   // 5v5 is above the 4v4 ceiling
        Assert.Equal(SkirmishSize.Squad, profile.Apply(new SkirmishOptions { Size = SkirmishSize.Medium }).Size);
        Assert.Equal(SkirmishSize.Squad, profile.Apply(new SkirmishOptions { Size = SkirmishSize.Squad }).Size);
        Assert.Equal(4, profile.Apply(new SkirmishOptions { Size = SkirmishSize.Grand }).TeamSize);

        // Desktop is the identity function: same sizes, same defaults as P727.
        var desktop = SkirmishProfile.Desktop;
        Assert.Equal(SkirmishSize.Small, desktop.Apply(new SkirmishOptions()).Size);
        Assert.Equal(5, desktop.Sizes.Length);
        Assert.False(desktop.Apply(new SkirmishOptions()).InProcessBots);
    }

    [Fact]
    public void Panel_budget_keeps_cores_for_the_render_thread_and_the_server()
    {
        var panel = new SkirmishOptions { OfflinePanel = true, Size = SkirmishSize.Duo };
        var eight = SkirmishBudget.ForOptions(panel, 8);
        Assert.Equal(1, eight.Workers);                 // one bot worker, not four
        Assert.Equal(3, eight.CoresPerWorker);          // 8 - 3 reserved, capped at 3
        Assert.Equal(2, eight.ComputeThreads);          // decision passes use two threads
        Assert.True(8 - eight.Workers * eight.ComputeThreads >= 3, "render + server + OS keep 3 cores");

        var four = SkirmishBudget.ForOptions(panel, 4);
        Assert.Equal(1, four.Workers);
        Assert.Equal(1, four.ComputeThreads);           // a 4-core phone collapses to one thread

        for (int cores = 4; cores <= 32; cores += 4)
        {
            var budget = SkirmishBudget.ForOptions(panel, cores);
            Assert.Equal(1, budget.Workers);
            Assert.InRange(budget.ComputeThreads, 1, 2);
            Assert.True(cores - budget.Workers * budget.ComputeThreads >= 3,
                $"{cores} cores: bots take {budget.Workers * budget.ComputeThreads}, render needs a core");
        }

        // Desktop sizing is unchanged: the P889 shared-machine resolver, 1..4 workers.
        var desktop = SkirmishBudget.ForOptions(new SkirmishOptions { Size = SkirmishSize.Small }, 16);
        Assert.InRange(desktop.Workers, 1, 4);
        Assert.True(desktop.Workers * desktop.CoresPerWorker <= 16);
    }

    [Fact]
    public void Panel_config_is_loopback_only_and_refuses_lan_hosting()
    {
        var panel = new SkirmishOptions { OfflinePanel = true, Size = SkirmishSize.Duo };
        var config = panel.CreateConfig();
        Assert.Equal("127.0.0.1", config.BindAddress);
        Assert.Equal(0, config.Port);                        // ephemeral loopback port
        Assert.False(config.Discovery?.Enabled);
        Assert.Null(config.Lobby);
        Assert.Null(config.Updates);
        Assert.False(config.WebSocket.Enabled);
        Assert.Empty(SkirmishOfflinePolicy.Audit(config));
        Assert.Equal(2 * 2 + 4, config.ExpectedPlayers);

        // LAN/internet hosting is refused outright on the panel, and a bigger
        // fleet cannot be smuggled through a raw option either.
        Assert.Throws<ArgumentException>(() => (panel with { HostLan = true }).CreateConfig());
        Assert.Throws<ArgumentException>(() => (panel with { HostLan = true, HostInternet = true }).CreateConfig());
        Assert.Throws<ArgumentException>(() => (panel with { Size = SkirmishSize.Grand }).CreateConfig());
    }

    [Fact]
    public void Offline_policy_names_every_network_escape()
    {
        ServerConfig Config() => new SkirmishOptions { OfflinePanel = true, Size = SkirmishSize.Duo }.CreateConfig();
        Assert.Empty(SkirmishOfflinePolicy.Audit(Config()));

        var bind = Config(); bind.BindAddress = "0.0.0.0";
        Assert.Contains(SkirmishOfflinePolicy.Audit(bind), v => v.Contains("bindAddress", StringComparison.Ordinal));

        var discovery = Config(); discovery.Discovery = new() { Enabled = true };
        Assert.Contains(SkirmishOfflinePolicy.Audit(discovery), v => v.Contains("discovery", StringComparison.Ordinal));

        var websocket = Config(); websocket.WebSocket = new() { Enabled = true };
        Assert.Contains(SkirmishOfflinePolicy.Audit(websocket), v => v.Contains("WebSocket", StringComparison.Ordinal));

        var lobby = Config(); lobby.Lobby = new();
        Assert.Contains(SkirmishOfflinePolicy.Audit(lobby), v => v.Contains("lobby", StringComparison.Ordinal));

        var updates = Config(); updates.Updates = new();
        Assert.Contains(SkirmishOfflinePolicy.Audit(updates), v => v.Contains("update", StringComparison.Ordinal));

        var udp = Config(); udp.Transport = new() { Protocol = "udp" };
        Assert.Contains(SkirmishOfflinePolicy.Audit(udp), v => v.Contains("protocol", StringComparison.Ordinal));

        Assert.False(SkirmishOfflinePolicy.IsOffline(bind));
        Assert.True(SkirmishOfflinePolicy.IsOffline(Config()));
    }

    // ── item 2 — the server's artwork set ────────────────────────────────────
    [SkippableFact]
    public void Server_asset_set_is_exactly_what_the_server_opens_from_its_root()
    {
        // The four named files are the core, the two catalogs and the skirmish map;
        // the .cvh corpus covers the collision/landing-bay/muzzle caches.
        Assert.Equal(["PCore001.igc", "maps.txt", "ranks.txt", "m2xspiderw.igc"], ServerAssetSet.RequiredFiles);
        Assert.True(ServerAssetSet.IsServerFile("PCore001.igc"));
        Assert.True(ServerAssetSet.IsServerFile("cap01.cvh"));
        Assert.False(ServerAssetSet.IsServerFile("bgrnd05bmp.mdl"));

        // The default skirmish map and the static core are part of the set.
        var config = new SkirmishOptions().CreateConfig();
        Assert.Contains(config.Games[0].Map, ServerAssetSet.RequiredFiles);
        Assert.Contains(config.StaticCore, ServerAssetSet.RequiredFiles);

        var root = Directory.CreateTempSubdirectory("p1116-assets-");
        try
        {
            Assert.Equal(4, ServerAssetSet.MissingRequired(root.FullName).Length);
            foreach (string name in ServerAssetSet.RequiredFiles)
                File.WriteAllText(Path.Combine(root.FullName, name), "x");
            Assert.Empty(ServerAssetSet.MissingRequired(root.FullName));

            var fingerprint = ServerAssetSet.FingerprintDirectory(root.FullName);
            Assert.True(ServerAssetSet.IsVersionToken(fingerprint));
            File.AppendAllText(Path.Combine(root.FullName, "maps.txt"), "more");   // an update changes a file
            Assert.NotEqual(fingerprint, ServerAssetSet.FingerprintDirectory(root.FullName));

            File.Delete(Path.Combine(root.FullName, "PCore001.igc"));
            Assert.Equal(["PCore001.igc"], ServerAssetSet.MissingRequired(root.FullName));
        }
        finally { root.Delete(true); }

        // The packer stages the same set and the same version token.
        string script = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "pack-android-assets.sh"));
        Assert.Contains(ServerAssetSet.VersionFileName, script);
        Assert.Contains(".cvh", script);
        foreach (string name in ServerAssetSet.RequiredFiles) Assert.Contains(name, script);
        Assert.Contains("server", script);   // Assets/server
    }

    // ── item 1 — the menu a panel offers ─────────────────────────────────────
    [Fact]
    public void Intro_menu_hides_lan_hosting_on_the_panel_only()
    {
        var full = IntroScreenModel.Entries(lanHosting: true, lanDiscovery: true);
        Assert.Equal(IntroScreenModel.MainLabels.Length, full.Length);
        for (int i = 0; i < full.Length; i++)
        {
            Assert.Equal(IntroScreenModel.Activate(i), full[i].Command);
            Assert.Equal(IntroScreenModel.Activate(full, i), full[i].Command);
        }

        var panel = IntroScreenModel.Entries(lanHosting: false, lanDiscovery: false);
        Assert.DoesNotContain(panel, e => e.Command is IntroCommand.FindServer
            or IntroCommand.HostLan
            or IntroCommand.HostInternet);
        Assert.Contains(panel, e => e.Command == IntroCommand.SinglePlayer);
        Assert.Contains(panel, e => e.Command == IntroCommand.Lobby);   // connect screen stays reachable
        Assert.Equal(IntroScreenModel.MainLabels.Length - 3, panel.Length);
        // The single-player entry still opens the skirmish setup screen.
        Assert.Equal(IntroCommand.SinglePlayer,
            IntroScreenModel.Activate(panel, 0));
    }

    [Fact]
    public void Intro_taps_hit_the_rows_the_layout_draws()
    {
        var layout = IntroLayout.Compute(1024, 640, 13);
        for (int i = 0; i < layout.Rows.Length; i++)
        {
            var row = layout.Rows[i];
            Assert.Equal(i, IntroScreenModel.HitRow(layout.Rows, row.CenterX, row.CenterY));
            Assert.Equal(i, IntroScreenModel.HitRow(layout.Rows, row.X + 1, row.Y + 1));
        }
        Assert.Equal(-1, IntroScreenModel.HitRow(layout.Rows, 1, 1));
        Assert.Equal(-1, IntroScreenModel.HitRow(layout.Rows, 1024, 640));

        var panel = IntroLayout.Compute(1024, 640, 10);
        Assert.Equal(10, panel.Rows.Length);   // the filtered menu shares the same geometry
    }

    [Fact]
    public void Panel_setup_screen_cycles_only_2v2_and_4v4()
    {
        var menu = new SkirmishScreenModel(SkirmishProfile.Panel);
        Assert.Equal(SkirmishSize.Duo, menu.Options.Size);
        Assert.True(menu.Options.OfflinePanel);
        Assert.True(menu.Options.InProcessBots);
        Assert.Contains("Size: Duo 2v2", menu.Rows);

        menu.Select(2);
        menu.Change(1);
        Assert.Equal(SkirmishSize.Squad, menu.Options.Size);
        menu.Change(1);
        Assert.Equal(SkirmishSize.Duo, menu.Options.Size);      // wraps inside the offered pair
        menu.Change(-1);
        Assert.Equal(SkirmishSize.Squad, menu.Options.Size);

        // Remembered desktop choices cannot raise the panel's ceiling.
        menu.ApplyRemembered(new SkirmishPrefs(Size: SkirmishSize.Grand));
        Assert.Equal(SkirmishSize.Squad, menu.Options.Size);
        Assert.True(menu.Options.InProcessBots);

        // The desktop screen still walks the five native-scale sizes (P727/P789).
        var desktop = new SkirmishScreenModel();
        desktop.Select(2);
        desktop.Change(-1);
        Assert.Equal(SkirmishSize.Grand, desktop.Options.Size);
        desktop.Change(-1);
        Assert.Equal(SkirmishSize.Epic, desktop.Options.Size);
        Assert.False(desktop.Options.InProcessBots);
    }

    // ── item 4 — the lifecycle rule ──────────────────────────────────────────
    [Theory]
    [InlineData(true, false, SkirmishLifecycleAction.Pause)]
    [InlineData(true, true, SkirmishLifecycleAction.None)]
    [InlineData(false, false, SkirmishLifecycleAction.None)]
    public void Backgrounding_pauses_a_local_match_once(bool local, bool paused, SkirmishLifecycleAction expected) =>
        Assert.Equal(expected, SkirmishLifecycleModel.OnBackgrounded(local, paused));

    [Theory]
    [InlineData(true, true, SkirmishLifecycleAction.Resume)]
    [InlineData(true, false, SkirmishLifecycleAction.None)]
    [InlineData(false, true, SkirmishLifecycleAction.None)]
    public void Foregrounding_resumes_only_a_paused_local_match(bool local, bool paused, SkirmishLifecycleAction expected) =>
        Assert.Equal(expected, SkirmishLifecycleModel.OnForegrounded(local, paused));

    [Fact]
    public void Destroying_stops_the_local_match()
    {
        Assert.Equal(SkirmishLifecycleAction.Stop, SkirmishLifecycleModel.OnDestroyed(localMatch: true));
        Assert.Equal(SkirmishLifecycleAction.None, SkirmishLifecycleModel.OnDestroyed(localMatch: false));
    }

    // ── items 4 & 5 — a real panel skirmish: lifecycle and loopback only ────
    [SkippableFact, Trait("Tier", "Live")]
    public async Task Panel_skirmish_starts_pauses_resumes_and_stops_without_orphans()
    {
        Require.Artwork();
        int threads = Threads(), sockets = SocketCount();
        var children = Children();
        int port;
        SkirmishHost host = await SkirmishHost.StartAsync(PanelTwoOnTwo());
        try
        {
            Assert.True(host.Options.OfflinePanel);
            Assert.True(host.InProcessBots);
            Assert.Equal(2, host.Options.TeamSize);
            Assert.Empty(host.BotProcessIds);          // bots are threads in this process
            Assert.Equal(children, Children());        // no child program at all
            Assert.True(host.BotsAlive, host.Failure);
            port = host.Port;

            // item 5 — loopback only: the config forbids every public path, and every
            // socket row that terminates at this run's own port is loopback. Scoped to
            // the port (not the process) so tests running concurrently in the same
            // process cannot contribute unrelated listeners.
            Assert.Empty(SkirmishOfflinePolicy.Audit(host.Options.CreateConfig()));
            var endpoints = SocketEndpointsForPort(port);
            Assert.Contains(endpoints, e => e.State == "0A");            // the run's listener is there
            Assert.DoesNotContain(endpoints, e => e.OutsideLoopback);     // and nothing at it is public
            output.WriteLine($"panel skirmish: port {port}, {endpoints.Count} socket row(s) at the run port, all loopback");

            // item 4 — background pauses the sim, foreground resumes it, same host.
            await host.SetPausedAsync(true);
            Assert.True(host.Paused);
            double frozen = host.SimulationSeconds;
            await Task.Delay(400);
            Assert.Equal(frozen, host.SimulationSeconds);
            await host.SetPausedAsync(false);
            Assert.False(host.Paused);
            await Settle(() => host.SimulationSeconds > frozen, () => "the sim did not resume");
        }
        finally { await host.StopAsync(); }

        // Stop releases the loopback port and returns the process to its baseline.
        // The process thread pool is shared with the rest of the test host (and warms
        // up differently under load), so the count is compared to the baseline with a
        // small band; the leak check below requires it to stop growing.
        await Settle(() => Threads() <= threads + 4 && SocketCount() <= sockets + 2,
            () => $"after stop: threads {Threads()} (baseline {threads}), sockets {SocketCount()} (baseline {sockets})");
        int settled = Threads();
        await Task.Delay(500);
        Assert.True(Threads() <= settled + 2, $"threads still growing after stop: {settled} -> {Threads()}");
        Assert.DoesNotContain(port.ToString(CultureInfo.InvariantCulture), Listeners());
        Assert.Equal(children, Children());
    }

    // ── item 4b — the skirmish boot path loads no ASP.NET ───────────────────
    [SkippableFact, Trait("Tier", "Live")]
    public async Task Skirmish_boot_path_loads_no_aspnetcore_type()
    {
        Require.Artwork();
        Assert.DoesNotContain(AspnetAssemblies(), name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        using var host = await SkirmishHost.StartAsync(PanelTwoOnTwo());
        Assert.True(host.BotsAlive, host.Failure);
        // Booting the embedded server over TCP loopback, with the WebSocket listener
        // off, must not resolve a Microsoft.AspNetCore.* type: the Android APK has
        // no such runtime. Any such type reached would have loaded its assembly.
        var aspnet = AspnetAssemblies();
        Assert.Empty(aspnet);
        output.WriteLine($"no ASP.NET assemblies after boot (loaded assemblies: {AppDomain.CurrentDomain.GetAssemblies().Length})");
    }

    [Fact]
    public void Only_the_websocket_listener_names_aspnetcore_and_the_factory_is_the_seam()
    {
        string server = Path.Combine(RepoRoot(), "src", "Allegiance.Server");
        var offenders = Directory.EnumerateFiles(server, "*.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadLines(path).Any(line => line.TrimStart().StartsWith("using Microsoft.AspNetCore", StringComparison.Ordinal)))
            .Select(path => Path.GetRelativePath(server, path))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["Transport/WebSocketServerTransport.cs"], offenders);

        string lifecycle = File.ReadAllText(Path.Combine(server, "Server.Lifecycle.cs"));
        Assert.DoesNotContain("new WebSocketServerTransport(", lifecycle);
        Assert.Contains("WebSocketTransportFactory.Create(", lifecycle);

        string lifecycleServer = File.ReadAllText(Path.Combine(server, "Server.cs"));
        Assert.Contains("IServerTransport? _webSocketTransport", lifecycleServer);
        Assert.DoesNotContain("WebSocketServerTransport? _webSocketTransport", lifecycleServer);
    }

    // ── helpers ──────────────────────────────────────────────────────────────
    private static SkirmishOptions PanelTwoOnTwo() => new()
    {
        OfflinePanel = true,
        Size = SkirmishSize.Duo,
        TechMode = "unlocked",
        StartCountdownSeconds = 1,
    };

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("repo root (AllegianceCore.slnx) not found above " + AppContext.BaseDirectory);
    }

    private static IEnumerable<string> AspnetAssemblies() =>
        AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName().Name ?? "")
            .Where(name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));

    private static async Task Settle(Func<bool> ready, Func<string> why, int seconds = 30)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            if (ready()) return;
            await Task.Delay(100);
        }
        Assert.Fail(why());
    }

    private static int Threads() => Process.GetCurrentProcess().Threads.Count;

    private static int SocketCount() => SocketFileDescriptors().Count();

    private static List<string> SocketFileDescriptors()
    {
        var rows = new List<string>();
        foreach (string fd in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
        {
            try
            {
                var target = new FileInfo(fd).LinkTarget;
                if (target is not null && target.StartsWith("socket:[", StringComparison.Ordinal)) rows.Add(target);
            }
            catch (IOException) { }   // a descriptor closed during enumeration
        }
        return rows;
    }

    private readonly record struct SocketEndpoint(string Family, string State, string Local, string Remote)
    {
        /// <summary>True when the peer (or, for a listener, the bind address) escapes loopback.</summary>
        public bool OutsideLoopback => State == "0A"
            ? !Loopback(Local)
            : Address(Remote).Any(c => c != '0') && !Loopback(Remote);
    }

    /// <summary>The address half of a /proc "addr:port" endpoint.</summary>
    private static string Address(string endpoint) => endpoint.Contains(':') ? endpoint.Split(':')[0] : endpoint;

    /// <summary>
    /// Every socket row in the kernel's tables whose LOCAL port is <paramref name="port"/>
    /// — the listener plus every accepted/bound connection at this run's port. Fields:
    /// sl, local, remote, state (0A = LISTEN), … (the inode sits at index 9).
    /// </summary>
    private static List<SocketEndpoint> SocketEndpointsForPort(int port)
    {
        string hexPort = port.ToString("X4", CultureInfo.InvariantCulture);
        var rows = new List<SocketEndpoint>();
        foreach (var table in new[] { ("tcp", "/proc/net/tcp"), ("tcp6", "/proc/net/tcp6"), ("udp", "/proc/net/udp"), ("udp6", "/proc/net/udp6") })
        {
            if (!File.Exists(table.Item2)) continue;
            foreach (string line in File.ReadAllLines(table.Item2).Skip(1))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 10) continue;
                if (!fields[1].EndsWith(":" + hexPort, StringComparison.Ordinal)) continue;
                rows.Add(new(table.Item1, fields[3], fields[1], fields[2]));
            }
        }
        return rows;
    }

    /// <summary>/proc prints addresses as host-order hex words: 127.0.0.1 = 0100007F,
    /// ::1 = 00000000000000000000000001000000.</summary>
    private static bool Loopback(string endpoint)
    {
        string hex = Address(endpoint);
        if (hex.Length == 8)
        {
            var bytes = Convert.FromHexString(hex);
            return bytes[3] == 127;                                  // 127.x.x.x (little-endian word)
        }
        if (hex.Length == 32)
        {
            var bytes = Convert.FromHexString(hex);
            if (bytes.All(b => b == 0)) return true;                 // unbound
            // An IPv4-mapped address (a dual-stack listener/client): ::ffff:a.b.c.d.
            if (bytes[8] == 0xFF && bytes[9] == 0xFF && bytes.Skip(12).Any(b => b != 0)) return bytes[15] == 127;
            return bytes[12] == 1 && bytes.Where((_, i) => i != 12).All(b => b == 0);   // ::1
        }
        return false;
    }

    /// <summary>TCP listeners (state 0A) from <c>/proc/net/tcp*</c>, as port strings.</summary>
    private static List<string> Listeners()
    {
        var rows = new List<string>();
        foreach (string table in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
        {
            if (!File.Exists(table)) continue;
            foreach (string line in File.ReadAllLines(table).Skip(1))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 4 || fields[3] != "0A") continue;
                rows.Add(int.Parse(fields[1].Split(':')[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    .ToString(CultureInfo.InvariantCulture));
            }
        }
        return rows;
    }

    private static string[] Children()
    {
        var rows = new List<string>();
        int parent = Environment.ProcessId;
        foreach (string dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out int pid)) continue;
            try
            {
                string stat = File.ReadAllText(Path.Combine(dir, "stat"));
                int end = stat.LastIndexOf(')');
                if (end < 0) continue;
                var fields = stat[(end + 2)..].Split(' ');
                if (fields.Length > 1 && fields[1] == parent.ToString(CultureInfo.InvariantCulture))
                    rows.Add(pid.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        rows.Sort(StringComparer.Ordinal);
        return [.. rows];
    }
}
