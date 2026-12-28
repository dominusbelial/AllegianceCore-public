using Allegiance.TestInfra;
using System.Buffers.Binary;
using System.IO.Compression;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// RM1 — a recording must know its map. A match joined straight by host and port has no lobby or discovery name,
/// so the only place the name can come from is what the server says after the join: the mission definition's
/// <c>MissionParams.szCustomMapFile</c> (<c>Allegiance/src/Igc/igc.h:1119</c>), which the client keeps on its
/// mission's parameters (<see cref="Allegiance.ClientCore.State.MissionInfo.Params"/>). The name may arrive after
/// the file began; then the head, the list and — where the system allows it — the file's own name take it.
/// </summary>
public sealed class RM1RecordingMapTests : IDisposable
{
    private const string Version = "1.2.3";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rm1-map-" + Guid.NewGuid().ToString("N"));
    private readonly string? _was = Environment.GetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS");
    private MatchRecordingLibrary Library => new(_folder);

    public RM1RecordingMapTests()
        // The real player's profile must never be touched (the project also isolates it in TestPlayerProfile).
        => Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(_folder, "player.json"));

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", _was);
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    /// <summary>A recorder as the game makes one for a direct join: no lobby name, no discovery name.</summary>
    private MatchRecorder Recorder(string? hint = null, Func<string?>? map = null)
        => new(new() { Library = Library, LimitBytes = 1 << 30, GameVersion = Version, Side = () => 0, MapName = hint, Map = map });

    private static readonly MissionStageMessage Started = new() { Stage = MissionStageMessage.StageStarted };
    private static readonly MissionStageMessage Over = new() { Stage = MissionStageMessage.StageOver };

    /// <summary>The version word of the static core this machine plays back with, so a recorded definition names a
    /// core the replay accepts (the core check is not what these tests are about).</summary>
    private static readonly int CoreVersion = LocalCore()?.Version ?? 1;

    private static Allegiance.Core.Model.StaticCore? LocalCore()
    {
        try
        {
            using var session = new ConnectionSession();
            return session.World.MissionCoreResolver("PCore001");
        }
        catch (Exception) { return null; }
    }

    /// <summary>The server's mission definition: its mission parameters name the map file the mission was built
    /// from (empty when the map was generated, not a file).</summary>
    private static byte[] Definition(string? map, int stage = 0) => new MissionDef
    {
        SzIGCStaticFile = "PCore001", VerIgcCore = CoreVersion, NTems = 2, RgCivId = [25, 3], Stage = stage,
        Params = new MissionParamsMsg { SzIgcStaticFile = "PCore001", SzCustomMapFile = map ?? "", VerIgcCore = CoreVersion, NTems = 2 },
    }.Encode();

    /// <summary>A money message stands for play: small, visible in the world and easy to tell apart.</summary>
    private static byte[] Play(int money) => FedPacket.Pack(new SetMoney { ShipId = 5, Money = money }.Encode());
    private static byte[] Pack(params byte[][] messages) => FedPacket.Pack(messages);

    private static void WaitFile(MatchRecorder recorder) => Assert.True(SpinWait.SpinUntil(() => recorder.LastFile is not null, 5000));

    private void Finish(MatchRecorder recorder, MatchResult result = MatchResult.Left)
    {
        recorder.Finish(result);
        Assert.True(recorder.Completion.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void A_join_that_knew_no_map_is_named_by_the_mission_definition()
    {
        using var recorder = Recorder();
        recorder.Write(Pack(Definition("m2waspnova.igc")));
        recorder.Write(Pack(Started.Encode()));
        recorder.Write(Play(100));
        Finish(recorder);

        var row = Assert.Single(Library.List(Version));
        Assert.Equal("m2waspnova", row.Map);
        Assert.EndsWith("_m2waspnova.alrec", Path.GetFileName(row.Path));
        Assert.Equal(_folder, Path.GetDirectoryName(row.Path));
    }

    [Fact]
    public void A_name_that_arrives_after_the_file_began_reaches_the_head_and_the_list_and_the_file_name()
    {
        using var recorder = Recorder();
        recorder.Write(Pack(Started.Encode()));
        recorder.Write(Play(100));
        WaitFile(recorder);
        string unnamed = recorder.LastFile!;
        Finish(recorder);                       // the run ends before the definition lands
        using (var first = new MatchReplay(unnamed, Version))
            Assert.Equal("Unknown map", first.Header.Map);

        // Same match, but the definition arrives while the file is open.
        string before;
        using (var second = Recorder())
        {
            second.Write(Pack(Started.Encode()));
            second.Write(Play(100));
            WaitFile(second);
            before = second.LastFile!;
            second.Write(Pack(Definition("alpha")));
            Finish(second);

            var row = Assert.Single(Library.List(Version), r => r.Path == second.LastFile);
            Assert.Equal("alpha", row.Map);
            Assert.EndsWith("_alpha.alrec", Path.GetFileName(row.Path));
            Assert.Equal(_folder, Path.GetDirectoryName(row.Path));
            Assert.False(File.Exists(before));      // the old name is gone
            Assert.True(File.Exists(row.Path));
        }
    }

    [Fact]
    public void A_server_that_never_names_the_map_keeps_Unknown_map()
    {
        using var recorder = Recorder();
        recorder.Write(Pack(Definition("")));       // a generated map: no file to name
        recorder.Write(Pack(Started.Encode()));
        recorder.Write(Play(100));
        Finish(recorder);

        var row = Assert.Single(Library.List(Version));
        Assert.Equal("Unknown map", row.Map);
        Assert.EndsWith("_Unknown-map.alrec", Path.GetFileName(row.Path));
    }

    [Fact]
    public void A_strange_name_with_folders_and_dots_never_leaves_the_folder()
    {
        // The wire field is native's char[13] (Igc/igc.h:1119), so a server can only send a path that fits it.
        using var recorder = Recorder();
        recorder.Write(Pack(Started.Encode()));
        recorder.Write(Play(100));
        WaitFile(recorder);
        recorder.Write(Pack(Definition(@"../..\x.igc")));
        Finish(recorder);

        var row = Assert.Single(Library.List(Version));
        Assert.Equal("x", row.Map);                 // the last element only, extension dropped
        Assert.EndsWith("_x.alrec", Path.GetFileName(row.Path));
        Assert.Equal(_folder, Path.GetDirectoryName(row.Path));
        using var replay = new MatchReplay(row.Path, Version);
        Assert.Equal("x", replay.Header.Map);
        Assert.DoesNotContain('\\', replay.Header.Map);
        Assert.DoesNotContain('/', replay.Header.Map);

        // The name the join already knew is a free text (a lobby listing or a discovery answer), so a whole path
        // from another computer can arrive there: dots stay in the head, and the file name is cleaned as always.
        using var hinted = Recorder(hint: @"C:\maps\..\my.odd.name.igc");
        hinted.Write(Pack(Started.Encode()));
        hinted.Write(Play(100));
        Finish(hinted);
        var hintRow = Assert.Single(Library.List(Version), r => r.Path == hinted.LastFile);
        Assert.Equal("my.odd.name", hintRow.Map);
        Assert.EndsWith("_my-odd-name.alrec", Path.GetFileName(hintRow.Path));
        Assert.Equal(_folder, Path.GetDirectoryName(hintRow.Path));
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void The_late_named_recording_still_plays_to_its_end()
    {
        Require.Artwork();
        using var recorder = Recorder();
        recorder.Write(Pack(Started.Encode()));
        recorder.Write(Play(100));
        WaitFile(recorder);
        recorder.Write(Play(200));
        recorder.Write(Pack(Definition("spider")));
        recorder.Write(Play(300));
        Finish(recorder);

        string path = recorder.LastFile!;
        Assert.EndsWith("_spider.alrec", Path.GetFileName(path));
        using var session = new ConnectionSession();
        using var replay = new MatchReplay(path, Version);
        Assert.Equal("spider", replay.Header.Map);
        replay.AdvanceTo(session, long.MaxValue);
        Assert.True(replay.Finished);
        Assert.False(session.Connected);
        Assert.Equal(300, session.World.WalletByShipId[5]);
        // The map the server named is in the file, so the replay shows it too.
        Assert.Contains(Unpack(path), m => BinaryPrimitives.ReadUInt16LittleEndian(m.AsSpan(2)) == MissionDef.Fmid);
    }

    [Fact]
    public void A_next_match_on_the_same_connection_gets_its_own_map_name()
    {
        using var recorder = Recorder();
        recorder.Write(Pack(Definition("first"), Started.Encode()));
        recorder.Write(Play(100));
        recorder.Write(Pack(Over.Encode()));
        recorder.Write(Pack(Definition("second")));
        recorder.Write(Pack(Started.Encode()));
        recorder.Write(Play(200));
        Finish(recorder);

        var rows = Library.List(Version);
        Assert.Equal(new[] { "first", "second" }, rows.Select(r => r.Map).Order().ToArray());
        Assert.Equal(2, rows.Select(r => Path.GetFileName(r.Path)).Distinct().Count());
        Assert.Contains(rows, r => Path.GetFileName(r.Path).EndsWith("_first.alrec"));
        Assert.Contains(rows, r => Path.GetFileName(r.Path).EndsWith("_second.alrec"));
    }

    [Fact]
    public void The_name_the_client_keeps_is_taken_when_no_definition_is_seen()
    {
        // The client's own mission parameters are the second source (where MISSIONDEF's map field is kept).
        using var recorder = Recorder(map: () => "WaspNova.igc");
        recorder.Write(Pack(Started.Encode()));
        recorder.Write(Play(100));
        Finish(recorder);

        var row = Assert.Single(Library.List(Version));
        Assert.Equal("WaspNova", row.Map);
        Assert.EndsWith("_WaspNova.alrec", Path.GetFileName(row.Path));
    }

    /// <summary>The messages the file holds, after unpacking.</summary>
    private static List<byte[]> Unpack(string path)
    {
        var file = File.ReadAllBytes(path);
        var messages = new List<byte[]>();
        for (int at = MatchRecordingHeader.Size; at < file.Length;)
        {
            var raw = new byte[BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at))];
            int packed = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at + 4));
            Assert.True(BrotliDecoder.TryDecompress(file.AsSpan(at + 16, packed), raw, out int got) && got == raw.Length);
            at += 16 + packed;
            for (int p = 0; p < raw.Length;)
            {
                while (raw[p++] >= 0x80) { }
                int size = 0;
                for (int shift = 0; ; shift += 7) { size |= (raw[p] & 0x7F) << shift; if (raw[p++] < 0x80) break; }
                for (int end = p + size; p < end;)
                {
                    int one = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(p));
                    messages.Add(raw.AsSpan(p, one).ToArray());
                    p += one;
                }
            }
        }
        return messages;
    }
}
