using System.Globalization;
using System.Text;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>MA-039 — whole local matches against bots over the real loopback connection, recorded and replayed.</summary>
[Trait("Tier", "Live")]   // whole local matches (about a minute each)
[Trait("Requires", "Artwork")]
public sealed class MA039LiveMatchRecordingTests(ITestOutputHelper output) : IDisposable
{
    private const string Password = "Sesame77", Pilot = "ma039-pilot";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ma039-live-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    /// <summary>Hands every delivery to the recorder and photographs the live world just before the stage Over
    /// clears it. Runs on the receive thread, the only writer of the world.</summary>
    internal sealed class Tap(MatchRecorder recorder, ConnectionSession session) : IWireRecorder
    {
        public long Bytes;
        public volatile string? AtEnd;
        public void Write(ReadOnlySpan<byte> packet)
        {
            recorder.Write(packet);
            Bytes += packet.Length;
            if (AtEnd is null && FedPacket.Unpack(packet).Any(m => MA039MatchRecordingTests.Fmid(m) == MissionStageMessage.Fmid
                && MissionStageMessage.Decode(m).Stage == MissionStageMessage.StageOver)) AtEnd = Picture(session);
        }
    }

    /// <summary>The state a viewer can see, as text, so a difference can be read.</summary>
    internal static string Picture(ConnectionSession session)
    {
        var text = new StringBuilder();
        void Line(FormattableString s) => text.AppendLine(s.ToString(CultureInfo.InvariantCulture));
        lock (session.Gate)
        {
            var w = session.World;
            Line($"me {w.MyShipId} side {w.MySideId} stage {w.Mission?.Stage} winner {w.GameOverResult?.SideWinner} money {w.MyMoney}");
            foreach (var s in w.Ships.Values.OrderBy(s => s.ShipId))
            {
                Line($"ship {s.ShipId} {s.CharacterName} hull {s.HullId} side {s.SideId} sector {s.SectorId} base {s.StationId} in {s.ParentId} dead {s.IsDead} hidden {s.IsNotVisible} parts {string.Join(',', (s.Loadout ?? []).Select(p => p.PartId))}");
                if (s.Latest is { } p) Line($"  at {p.Position} v {p.Velocity} f {p.Orientation.GetForward()} hull {p.HullFraction} shield {p.ShieldFraction} m {p.StateM} t {s.LastUpdateTick}");
            }
            foreach (var s in w.Stations.Values.OrderBy(s => s.StationId)) Line($"station {s.StationId} {s.Name} type {s.StationTypeId} side {s.SideId} in {s.ClusterId}");
            foreach (var a in w.Asteroids.Values.OrderBy(a => a.AsteroidId)) Line($"rock {a.AsteroidId} in {a.ClusterId}");
            Line($"sectors {string.Join(',', w.Clusters.Keys.Order())} warps {string.Join(',', w.Warps.Keys.Order())} probes {string.Join(',', w.Probes.Keys.Order())} mines {string.Join(',', w.Mines.Keys.Order())}");
            Line($"wallets {string.Join(',', w.WalletByShipId.OrderBy(x => x.Key))}");
            foreach (var r in w.ScoreRoster) Line($"score {r}");
        }
        return text.ToString();
    }

    private static string Replay(MatchRecordingEntry row, double step = 1 / 60d)
    {
        using var session = new ConnectionSession();
        using var replay = new MatchReplay(row.Path, MA039MatchRecordingTests.Version);
        for (double at = 0; !replay.Finished; at += step) replay.AdvanceTo(session, (long)(at * 1e6));
        Assert.False(session.Lost);
        Assert.Equal(0, session.MalformedMessageCount);
        return Picture(session);
    }

    internal static async Task Until(Func<bool> done, int seconds, string what, Action? each = null)
    {
        long end = Environment.TickCount64 + seconds * 1000;
        while (!done())
        {
            if (Environment.TickCount64 > end) throw new TimeoutException(what);
            each?.Invoke();
            await Task.Delay(50);
        }
    }

    internal static async Task<(ConnectionSession Session, MatchRecorder Recorder, Tap Tap)> Join(SkirmishHost host, MatchRecordingLibrary library)
    {
        var session = new ConnectionSession();
        var recorder = new MatchRecorder(new()
        {
            Library = library, LimitBytes = 1L << 30, GameVersion = MA039MatchRecordingTests.Version, Side = () => session.World.MySideId, Core = () => session.World.MissionCore,
            MapName = Path.GetFileNameWithoutExtension(host.Options.Map), Secrets = [Password, "127.0.0.1"],
        });
        var tap = new Tap(recorder, session);
        session.Recording = tap;
        session.Connect(host.Port, Pilot);
        session.SendLogonRequest(new()
        {
            CharacterName = Pilot, FedsrvVer = LogonRequest.MsgVer, ZoneTicket = "TICKET-ma039-secret"u8.ToArray(), CDKey = "ABCDEFGHIJKL",
            MissionPassword = Password, Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 72701,
        });
        session.WaitForAck(10000);
        session.SendPositionReq(0);
        await Until(() => session.World.MyShipId is not null && session.World.MySideId == 0, 20, "no seat");
        return (session, recorder, tap);
    }

    internal static Action Fly(ConnectionSession session)
    {
        long nextLaunch = 0;
        int ticks = 0;
        return () =>
        {
            lock (session.Gate)
            {
                if (session.World.MyShipId is not { } me || !session.World.Ships.TryGetValue(me, out var ship)) return;
                if (Environment.TickCount64 >= nextLaunch)
                {
                    session.SendPlayerReady(true, me);
                    if (ship.StationId >= 0 && session.World.Mission?.Stage == MissionStageMessage.StageStarted)
                        session.SendBuyLoadout(ship.HullId, true, ship.Loadout);
                    nextLaunch = Environment.TickCount64 + 2000;
                }
                session.CommandControls(new ControlData(.12f, .04f, 0, 1), ShipControlState.AllWeapons);
                if (ticks++ % 40 == 0) session.SendPing();
            }
        };
    }

    [SkippableFact]
    public async Task A_whole_match_against_bots_replays_to_the_same_final_state_and_the_next_match_too()
    {
        Require.Artwork();
        var options = new SkirmishOptions { Size = SkirmishSize.Small, Seed = 39, StartCountdownSeconds = 3, TechMode = "unlocked",
            StartAsSpectator = false, Goals = new MissionGoals { GameLengthSeconds = 45 } };
        using var host = await SkirmishHost.StartAsync(options);
        var library = new MatchRecordingLibrary(_folder);
        var (session, recorder, tap) = await Join(host, library);
        using var _ = session;
        var fly = Fly(session);
        await Until(() => tap.AtEnd is not null, 150, "the match did not end", fly);
        long firstBytes = tap.Bytes;
        await Until(() => recorder.State == MatchRecorderState.Recording && library.List(MA039MatchRecordingTests.Version).Count == 2, 90, "no next match", fly);
        for (int i = 0; i < 100; i++) { fly(); await Task.Delay(50); }
        session.Dispose();
        recorder.Finish(MatchResult.Left);
        await recorder.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        string nextAtEnd = Picture(session);

        var rows = library.List(MA039MatchRecordingTests.Version);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Null(r.Problem));
        var (next, first) = (rows[0], rows[1]);
        output.WriteLine($"first {first.Length} {first.Result} {first.Map} {first.Bytes} of {firstBytes} bytes; next {next.Length} {next.Result} {next.Bytes}");
        // 45 s of play, less what passed before this client had its seat: 4 s on a quiet machine, more on a busy one.
        Assert.InRange(first.Length.TotalSeconds, 30, 90);
        Assert.Contains(first.Result, new[] { MatchResult.Won, MatchResult.Lost, MatchResult.Draw });
        Assert.Equal(MatchResult.Left, next.Result);
        string replayed = Replay(first);
        Assert.Contains("score", replayed);
        Assert.Equal(tap.AtEnd, replayed);
        Assert.Equal(replayed, Replay(first, step: 4 / 60d));   // a faster speed changes nothing
        Assert.Equal(nextAtEnd, Replay(next));

        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc")));
        foreach (var row in rows)
        {
            // MA-039b: the second match too, although the client is not told its core again.
            using (var file = File.OpenRead(row.Path)) Assert.Equal(MatchRecordingCore.Content(core), MatchRecordingHeader.Read(file).CoreContent);
            var (messages, everything) = MA039MatchRecordingTests.Unpack(row.Path);
            foreach (string secret in new[] { Password, "TICKET-ma039", "ABCDEFGHIJKL", "127.0.0.1", _folder })
                Assert.False(MA039MatchRecordingTests.Holds(everything, secret), secret);
            Assert.True(everything.AsSpan().IndexOf(BitConverter.GetBytes(session.ResumeToken)) < 0, "resume token");
            Assert.DoesNotContain(messages, m => MA039MatchRecordingTests.Fmid(m) is ChatMessage.Fmid or ChatBuoy.Fmid);
        }
    }

    [SkippableFact]
    public async Task A_connection_lost_in_the_middle_leaves_a_playable_file_that_says_so()
    {
        Require.Artwork();
        var host = await SkirmishHost.StartAsync(new() { Size = SkirmishSize.Small, Seed = 40, StartCountdownSeconds = 3, StartAsSpectator = false });
        var library = new MatchRecordingLibrary(_folder);
        var (session, recorder, _) = await Join(host, library);
        using (session)
        {
            var fly = Fly(session);
            await Until(() => recorder.State == MatchRecorderState.Recording, 60, "no match", fly);
            for (int i = 0; i < 100; i++) { fly(); await Task.Delay(50); }
            await host.StopAsync();
            await Until(() => session.Lost, 40, "the loss was not seen");
            recorder.Finish(MatchResult.Disconnected);
            await recorder.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            var row = Assert.Single(library.List(MA039MatchRecordingTests.Version));
            Assert.Equal((null, MatchResult.Disconnected), (row.Problem, row.Result));
            Assert.Equal(Picture(session), Replay(row));
        }
    }
}
