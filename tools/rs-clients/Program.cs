using System.Reflection;
using System.Text.Json.Nodes;
using System.Collections;
using System.Runtime.InteropServices;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using RsClients;

if (args is ["--help"] or [])
{
    Console.WriteLine("rs-clients probe <endpoint options> | serve-csharp --ready-file FILE [--artwork DIR] | self-test\n" + EndpointOptions.Help);
    return 0;
}
if (args[0] == "probe") return await EndpointProbe.Run(args[1..], "rs-clients");
if (args[0] == "self-test")
{
    int passed = 0;
    foreach (string uri in new[] { "tcp://127.0.0.1:6073", "udp://localhost:6075", "ws://localhost:6080/game", "wss://example.com/game", "tcp://[::1]:6073" })
    { _ = EndpointOptions.Parse(["--server-endpoint", uri]); passed++; }
    foreach (string uri in new[] { "tcp://localhost", "http://localhost:80", "tcp://localhost:0", "tcp://localhost:65536", "tcp://user@localhost:1", "tcp://localhost:1/path", "udp://localhost:1?q=x", "ws://example.com:80/game", "tcp://localhost:1#", " tcp://localhost:1" })
    {
        try { _ = EndpointOptions.Parse(["--server-endpoint", uri]); throw new InvalidOperationException("accepted invalid URI"); }
        catch (ArgumentException) { passed++; }
    }
    foreach (string[] invalid in new[] {
        new[] { "--server-endpoint" }, new[] { "--server-endpoint", "tcp://localhost:1", "--bogus", "x" },
        new[] { "--server-endpoint", "tcp://localhost:1", "--timeout-seconds", "NaN" },
        new[] { "--server-endpoint", "tcp://localhost:1", "--side", "6" },
        new[] { "--server-endpoint", "tcp://localhost:1", "--server-endpoint", "tcp://localhost:2" } })
    {
        try { _ = EndpointOptions.Parse(invalid); throw new InvalidOperationException("accepted invalid options"); }
        catch (ArgumentException) { passed++; }
    }
    Console.WriteLine($"ENDPOINT_OPTIONS_PASS {passed} cases");
    return 0;
}
if (args[0] != "serve-csharp") throw new ArgumentException("Unknown rs-clients mode");
string ready = EndpointOptions.Value(args, "--ready-file") ?? throw new ArgumentException("Missing --ready-file");
string art = EndpointOptions.Value(args, "--artwork") ?? ExternalPaths.Resolve(ExternalResourceKind.Artwork);
using var server = new Allegiance.Server.Server { SimulationRandom = new Random(20261207) };
server.Boot(new Allegiance.Server.ServerConfig
{
    ArtPath = art, StaticCore = "PCore001.igc", Port = 0, BindAddress = "127.0.0.1", UpdatesPerSecond = 20,
    Discovery = new() { Enabled = false },
    Reconnect = new() { Enabled = true, GraceSeconds = 5 },
    Games = [new() { Name = "RS-H53 join", Map = "XXV_simple.igc", Teams = 2, MaxPlayersPerTeam = 1,
        CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
});
// Match H53's existing independent C# fixture boot, without changing production sources.
const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
typeof(Allegiance.Server.Server).GetField("_staticMaps", fields)!.SetValue(server, new StaticMapRecord[]
{
    new("XXV_simple", "25AnniSimple", 2), new("xxv_special", "25AnniSpecial", 2),
});
typeof(Allegiance.Server.Server).GetField("_broadcastPublisher", fields)!.SetValue(server, null);
server.Missions[0].Stage = MissionStage.Started;
if (EndpointOptions.Value(args, "--fixture") is { } fixture)
{
    var spec = JsonNode.Parse(File.ReadAllText(fixture))!["config"]!;
    typeof(Allegiance.Server.Server).GetField("_staticMaps", fields)!.SetValue(server,
        spec["maps"]!.AsArray().Select(m => new StaticMapRecord(m!["file"]!.GetValue<string>(), m["friendly"]!.GetValue<string>(), m["teams"]!.GetValue<int>())).ToArray());
    if (spec["mission"] is null) ((IList)typeof(Allegiance.Server.Server).GetField("_missions", fields)!.GetValue(server)!).Clear();
    else server.Missions[0].Stage = (MissionStage)(spec["mission"]!["stage"]?.GetValue<int>() ?? 2);
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ready))!);
File.WriteAllText(ready, $"tcp://127.0.0.1:{server.BoundPort}\n");
Console.WriteLine($"port={server.BoundPort}");
bool stopping = false;
Console.CancelKeyPress += (_, e) => { e.Cancel = true; Volatile.Write(ref stopping, true); };
using var term = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal =>
{ signal.Cancel = true; Volatile.Write(ref stopping, true); });
while (!Volatile.Read(ref stopping)) { server.TickSim(); Thread.Sleep(5); }
return 0;
