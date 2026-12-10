using System.Diagnostics;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Wire;
using RsClients;

namespace Allegiance.Tools.ReconnectFault;

internal static class ExternalReconnect
{
    internal static async Task<int> Run(string[] args)
    {
        if (args.Contains("--endpoint-help"))
        {
            Console.WriteLine(EndpointOptions.Help + " Reconnect: [--rounds N] [--grace N]. --logon-only performs only the transport smoke.");
            return 0;
        }
        try
        {
            var options = EndpointOptions.Parse(args, "--rounds", "--grace");
            if (options.LogonOnly) return await EndpointProbe.Run(args, "reconnect-fault", "--rounds", "--grace");
            if (options.Endpoint.Scheme != "tcp") throw new ArgumentException("The reconnect kill-switch proxy requires a TCP endpoint");
            int rounds = int.Parse(EndpointOptions.Value(args, "--rounds") ?? "1", System.Globalization.CultureInfo.InvariantCulture);
            double grace = double.Parse(EndpointOptions.Value(args, "--grace") ?? "5", System.Globalization.CultureInfo.InvariantCulture);
            if (rounds is < 1 or > 10 || !double.IsFinite(grace) || grace is < 1 or > 30) throw new ArgumentException("rounds=1..10; grace=1..30");
            using var proxy = new EndpointFaultProxy(options.Endpoint.Host, (ushort)options.Endpoint.Port);
            using var session = new ConnectionSession { TransportProtocol = "tcp" };
            session.ClientVersion = options.ClientVersion;
            session.EnableAutoReconnect(grace);
            var request = new LogonRequest { CharacterName = options.Name, MissionPassword = options.Password,
                ZoneTicket = options.TicketFile is { } ticket ? File.ReadAllBytes(ticket) : [],
                ClientVersion = options.ClientVersion,
                FedsrvVer = LogonRequest.MsgVer, DwCookie = uint.MaxValue, CrcFileList = -1, Time = 100 };
            var refused = await session.JoinAsync(proxy.Port, options.Name, request, timeout: options.Timeout);
            if (refused is not null) throw new InvalidOperationException("Initial mission join refused: " + refused.Reason);
            session.SendPositionReq(options.Side);
            await Wait(() => { lock (session.Gate) return session.World.MyShipId is not null; }, options.Timeout);
            short ship;
            lock (session.Gate) ship = session.World.MyShipId!.Value;
            for (int round = 0; round < rounds; round++)
            {
                int before = session.ResumeSuccesses;
                proxy.DropAll();
                await Wait(() => session.ResumeSuccesses > before && !session.Reconnecting && !session.Lost, TimeSpan.FromSeconds(grace + 6));
                lock (session.Gate)
                    if (session.World.MyShipId != ship) throw new InvalidOperationException("Reconnect replaced the server-assigned seat");
            }
            EndpointProbe.Write(new { consumer = "reconnect-fault", passed = true, rounds, sameSeat = true, resumed = session.ResumeSuccesses }, options.Output);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("ENDPOINT_RECONNECT_FAIL " + error.GetType().Name + ": " + error.Message);
            return 1;
        }
    }

    private static async Task Wait(Func<bool> condition, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > timeout) throw new TimeoutException("External reconnect deadline exceeded");
            await Task.Delay(5);
        }
    }
}
