using System.Text.Json;
using Allegiance.ClientCore.Session;

namespace RsIdentityOracle;

/// <summary>
/// RS-H33 item 4 — the unchanged client sign-in path:
/// <see cref="LobbyIdentityClient"/> starts a device grant, polls it to
/// approval and presents the lobby-issued join token (<c>JoinTokenAsync</c>).
/// The operator approval itself is driven by the proof harness (a seeded
/// operator session against the genuine lobby); this process only runs the
/// production client code.
/// </summary>
internal static class ClientProbe
{
    public static int Run(string[] args)
    {
        // client <url> <serverId> [timeoutSeconds]
        string url = args[1];
        string serverId = args[2];
        double timeout = args.Length > 3 ? double.Parse(args[3]) : 60;
        // Compact one-line JSON: the harness reads phase lines from stdout.
        var jsonOptions = new System.Text.Json.JsonSerializerOptions
        {
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        };
        using var client = new LobbyIdentityClient(url);
        using var cts = new CancellationTokenSource();
        var device = client.StartAsync(cts.Token).GetAwaiter().GetResult();
        Console.WriteLine(JsonSerializer.SerializeToElement(new
        {
            phase = "start",
            deviceCode = device.DeviceCode,
            userCode = device.UserCode,
            verificationUri = device.VerificationUri,
        }, jsonOptions).GetRawText());
        Console.Out.Flush();
        var deadline = DateTime.UtcNow.AddSeconds(timeout);
        string status = "expired";
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(1000);
            status = client.PollAsync(device, cts.Token).GetAwaiter().GetResult();
            if (status is "approved" or "expired") break;
        }
        if (status != "approved")
        {
            Console.Error.WriteLine($"client poll never approved (last status {status})");
            return 1;
        }
        string token = client.JoinTokenAsync(serverId, cts.Token).GetAwaiter().GetResult();
        Console.WriteLine(JsonSerializer.SerializeToElement(new
        {
            phase = "done",
            status,
            account = client.Account is null ? null : new { id = client.Account.Id, callsign = client.Account.Callsign },
            token,
        }, jsonOptions).GetRawText());
        return 0;
    }
}