using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>MA-039b — recordings made by another version of the game: which play, which are refused and with which words,
/// and the committed files that every later build must still play.</summary>
public sealed class MA039BOlderRecordingsTests : IDisposable
{
    private const string Mine = "2.0.0", Theirs = "1.2.3";
    private const string Outdated = "This recording is from version 1.2.3, too old for this game to play.";
    private const string Newer = "Update the game to watch this recording from version 1.2.3.";
    private readonly ITestOutputHelper _output;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ma039b-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_folder, "match.alrec");
    public MA039BOlderRecordingsTests(ITestOutputHelper output) { _output = output; Directory.CreateDirectory(_folder); }
    public void Dispose() => Directory.Delete(_folder, true);

    private static byte[] Money(int money) => new SetMoney { ShipId = 5, Money = money }.Encode();
    private static byte[] Unknown(ushort id, int size)
    {
        var message = new byte[size];
        Random.Shared.NextBytes(message);
        BinaryPrimitives.WriteUInt16LittleEndian(message, (ushort)size);
        BinaryPrimitives.WriteUInt16LittleEndian(message.AsSpan(2), id);
        return message;
    }
    private static byte[] Mission(string core, int version) => new MissionDef
    {
        SzIGCStaticFile = core, VerIgcCore = version, NTems = 2, Stage = MissionStageMessage.StageStarted,
        Params = new MissionParamsMsg { SzIgcStaticFile = core, VerIgcCore = version, SzCustomMapFile = "spider", NTems = 2 },
    }.Encode();

    /// <summary>A sound file, one second between deliveries, as some version of the game would have written it.</summary>
    private void Write(byte[][][] deliveries, int format = MatchRecordingHeader.FormatVersion, ulong core = 0,
        Dictionary<ushort, byte>? layouts = null, string version = Theirs)
    {
        var raw = new MemoryStream();
        void Varint(long v) { for (; v >= 0x80; v >>= 7) raw.WriteByte((byte)(v | 0x80)); raw.WriteByte((byte)v); }
        foreach (var messages in deliveries)
        {
            Varint(1_000_000);
            Varint(messages.Sum(m => m.Length));
            foreach (var m in messages) raw.Write(m);
        }
        var packed = new byte[BrotliEncoder.GetMaxCompressedLength((int)raw.Length)];
        Assert.True(BrotliEncoder.TryCompress(raw.ToArray(), packed, out int size));
        var block = new byte[16 + size];
        BinaryPrimitives.WriteInt32LittleEndian(block, (int)raw.Length);
        BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(4), size);
        packed.AsSpan(0, size).CopyTo(block.AsSpan(16));
        SHA256.HashData(block.AsSpan(16)).AsSpan(0, 8).CopyTo(block.AsSpan(8));
        var head = new MatchRecordingHeader
        {
            GameVersion = version, Map = "spider", Finished = true, Blocks = 1, BodyBytes = block.Length, DurationMicroseconds = deliveries.Length * 1_000_000L,
            CoreContent = core, Layouts = layouts ?? [], Messages = [.. deliveries.SelectMany(d => d).Select(MA039MatchRecordingTests.Fmid).Distinct()],
        }.Encode();
        if (format == 1) head.AsSpan(194, 310).Clear();
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(8), format);
        Seal(head);
        File.WriteAllBytes(FilePath, [.. head, .. block]);
    }
    private static void Seal(Span<byte> head) => SHA256.HashData(head[..504]).AsSpan(0, 8).CopyTo(head[504..]);

    private ConnectionSession Play(Func<string, StaticCore?>? cores = null, Dictionary<ushort, byte>? changed = null)
    {
        var session = new ConnectionSession();
        if (cores is not null) session.World.MissionCoreResolver = cores;
        try
        {
            using var replay = new MatchReplay(FilePath, Mine, changed);
            for (long at = 0; !replay.Finished; at += 250_000) replay.AdvanceTo(session, at);
            Assert.Equal(0, session.MalformedMessageCount);
            Assert.False(session.Lost);
            return session;
        }
        catch { session.Dispose(); throw; }
    }
    private string Refusal(Func<string, StaticCore?>? cores = null, Dictionary<ushort, byte>? changed = null)
        => Assert.Throws<MatchRecordingRefusedException>(() => Play(cores, changed).Dispose()).Message;

    // ── versions, formats and layouts ───────────────────────────────────────

    [Theory] [InlineData(1)] [InlineData(2)]
    public void A_recording_of_another_version_is_listed_with_a_note_and_plays_to_the_end(int format)
    {
        Write([[Money(100)], [Money(200)], [Money(300)]], format);
        var library = new MatchRecordingLibrary(_folder);
        var row = Assert.Single(library.List(Mine));
        Assert.Equal((null, Theirs, "spider"), (row.Problem, row.OtherVersion, row.Map));
        Assert.Null(Assert.Single(library.List(Theirs)).OtherVersion);
        using var session = Play();
        Assert.Equal(300, session.World.WalletByShipId[5]);
    }

    [Fact]
    public void A_changed_layout_is_refused_in_both_directions_and_only_for_a_message_the_file_holds()
    {
        var changed = new Dictionary<ushort, byte> { [SetMoney.Fmid] = 2 };
        foreach (int format in new[] { 1, 2 })
        {
            Write([[Money(1)]], format);
            Assert.Equal(Outdated, Refusal(changed: changed));
            // A change to a message this match never used costs nothing.
            Play(changed: new() { [InfectionUpdate.Fmid] = 2 }).Dispose();
        }
        // The other way round: a newer game wrote the file.
        Write([[Money(1)]], layouts: changed);
        Assert.Equal(Newer, Refusal());
        Assert.Equal(Newer, Assert.Single(new MatchRecordingLibrary(_folder).List(Mine)).Problem);
        Play(changed: changed).Dispose();
        Assert.Equal(Outdated, Refusal(changed: new() { [SetMoney.Fmid] = 3 }));
    }

    [Fact]
    public void A_retired_message_makes_the_recordings_that_hold_it_unplayable()
    {
        const ushort retired = 700;     // was recorded once; this game lists it only in MatchRecordingLayout
        Write([[Unknown(retired, 20)], [Money(1)]]);
        Play().Dispose();
        Assert.Equal(Outdated, Refusal(changed: new() { [retired] = 2 }));
    }

    [Theory] [InlineData(1)] [InlineData(2)]
    public void Messages_this_game_does_not_know_are_skipped_and_the_match_after_them_is_right(int format)
    {
        Write([[Unknown(700, 40), Money(100), Unknown(1000, 4)], [Unknown(701, 5000)], [Unknown(ChatMessage.Fmid, 60)],   // known, but never recorded
             [Money(200), Unknown(700, 7)]],
            format, layouts: format == 1 ? null : new() { [700] = 4 });
        using var session = Play();
        Assert.Equal(200, session.World.WalletByShipId[5]);
    }

    [Fact]
    public void Another_format_and_a_damaged_or_cut_file_of_another_version_keep_their_own_sentences()
    {
        Write([[Money(1)], [Unknown(700, 9000)], [Money(2)]], format: 3);
        Assert.Equal("This recording was made by another version of the game and cannot be played.", Refusal());
        Write([[Money(1)], [Unknown(700, 9000)], [Money(2)]]);
        var good = File.ReadAllBytes(FilePath);
        void With(byte[] bytes, string sentence) { File.WriteAllBytes(FilePath, bytes); Assert.Equal(sentence, Refusal()); }
        const string cut = "This recording is cut short and cannot be played.", damaged = "This recording is damaged and cannot be played.";
        With(good[..(good.Length / 2)], cut);
        With(good[..^1], cut);
        foreach (int at in new[] { 131, 195, 203, 330, good.Length - 3 }) { var bad = good.ToArray(); bad[at] ^= 0x55; With(bad, damaged); }
        var crowded = good.ToArray();             // a sum that is right around a list that cannot be
        crowded[330] = 200;
        Seal(crowded);
        With(crowded, damaged);
        Write([[Money(1), [3, 0, 1, 0]]]);        // a message shorter than its own head
        Assert.Equal(damaged, Refusal());
    }

    [Fact]
    public void A_message_that_cannot_be_read_ends_a_recording_of_another_version_instead_of_a_wrong_picture()
    {
        var bad = Money(2)[..^2];
        BinaryPrimitives.WriteUInt16LittleEndian(bad, (ushort)bad.Length);
        Write([[Money(1)], [bad], [Money(3)]]);
        Assert.Equal("This recording does not fit this version of the game, so playback was stopped.", Refusal());
    }

    // ── the static core ─────────────────────────────────────────────────────

    /// <summary>A core with one ship; the real ones are the players' own files and are not in this repository.</summary>
    private static StaticCore Core(int version, string ship = "Scout", float speed = 100)
    {
        var constructor = typeof(StaticCore).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var values = constructor.GetParameters().Select(p => p.ParameterType == typeof(int) ? version : Activator.CreateInstance(p.ParameterType)).ToArray();
        var hulls = values.OfType<Dictionary<short, DataHullTypeIGC>>().Single();
        hulls[7] = default(DataHullTypeIGC) with { HullId = 7, Name = ship, ModelName = "fig01", Speed = speed };
        return (StaticCore)constructor.Invoke(values);
    }

    [Fact]
    public void A_missing_changed_or_broken_core_is_named_and_refused()
    {
        var made = Core(990051329);
        Write([[Mission("MyCore", 990051329)], [Money(5)]], core: MatchRecordingCore.Content(made));
        using (var session = Play(_ => made)) Assert.Equal(5, session.World.WalletByShipId[5]);
        // Another balance is only "may look different"; another ship under the same number is not.
        Play(_ => Core(990051400, speed: 150)).Dispose();
        const string other = "This recording used another version of the game data \"MyCore\".";
        Assert.Equal(other, Refusal(_ => Core(990051329, ship: "Bomber")));
        Assert.Equal("This recording needs the game data \"MyCore\", which is not installed.", Refusal(_ => null));
        Assert.Equal("This recording needs the game data \"MyCore\", which cannot be read.", Refusal(_ => throw new IndexOutOfRangeException()));
        // A text core always says 1337, so only its content can tell.
        Write([[Mission("MyCore", StaticCoreCache.TextVersion)]], core: MatchRecordingCore.Content(Core(StaticCoreCache.TextVersion)));
        Play(_ => Core(StaticCoreCache.TextVersion)).Dispose();
        Assert.Equal(other, Refusal(_ => Core(StaticCoreCache.TextVersion, ship: "Bomber")));
        // Format 1 knows no more than the version word.
        Write([[Mission("MyCore", 990051329)]], format: 1);
        Play(_ => Core(990051329)).Dispose();
        Assert.Equal(other, Refusal(_ => Core(990051400)));
    }

    [Fact]
    public void The_recorder_notes_the_core_also_for_the_second_match_when_the_client_has_let_go_of_it()
    {
        var core = Core(1);
        StaticCore? held = core;
        var library = new MatchRecordingLibrary(_folder);
        using var recorder = new MatchRecorder(new() { Library = library, LimitBytes = 1 << 30, GameVersion = Theirs, Side = () => 0, Core = () => held });
        byte[] Stage(int stage) => FedPacket.Pack(new MissionStageMessage { Stage = stage }.Encode());
        recorder.Write(Stage(MissionStageMessage.StageStarted));
        recorder.Write(FedPacket.Pack(Money(1)));
        Assert.True(SpinWait.SpinUntil(() => recorder.State == MatchRecorderState.Recording, 5000));
        held = null;
        recorder.Write(Stage(MissionStageMessage.StageOver));
        recorder.Write(Stage(MissionStageMessage.StageStarted));
        recorder.Write(FedPacket.Pack(Money(2)));
        recorder.Dispose();
        var files = Directory.GetFiles(_folder, "*.alrec");
        Assert.Equal(2, files.Length);
        foreach (string file in files)
        {
            using var stream = File.OpenRead(file);
            var head = MatchRecordingHeader.Read(stream);
            Assert.Equal((MatchRecordingCore.Content(core), MatchRecordingHeader.FormatVersion), (head.CoreContent, head.Format));
            Assert.Contains(SetMoney.Fmid, head.Messages);
            Assert.Equal(MatchRecordingLayout.Changed.Keys.Intersect(head.Messages).Order(), head.Layouts.Keys.Order());
        }
    }

    /// <summary>SD1 — "the last 15 seconds once more": back to the start and silently on gives the same world as playing on.</summary>
    [Fact]
    public void Going_back_and_playing_on_shows_the_same_moment()
    {
        var file = File.ReadAllBytes(MA039MatchRecordingTests.Find(Fixtures + "ma039b-format2.alrec"));
        var mission = MA039MatchRecordingTests.Unpack(MA039MatchRecordingTests.Find(Fixtures + "ma039b-format2.alrec")).Messages.First(m => MA039MatchRecordingTests.Fmid(m) == MissionDef.Fmid);
        file.AsSpan(194, 8).Clear(); Seal(file);
        File.WriteAllBytes(FilePath, file);
        using var replay = new MatchReplay(FilePath, "9999.0.0");
        ConnectionSession Fresh()
        {
            var session = new ConnectionSession();
            session.World.MissionCoreResolver = _ => Core(MissionDef.Decode(mission).VerIgcCore);
            return session;
        }
        using var first = Fresh();
        replay.AdvanceTo(first, 20_000_000);
        string then = Picture(first, 20);
        replay.AdvanceTo(first, 30_000_000);
        Assert.NotEqual(then, Picture(first, 20));

        replay.Rewind();
        Assert.Equal(0, replay.PositionMicroseconds);
        using var again = Fresh();
        for (long at = 0; at <= 20_000_000; at += 500_000) replay.AdvanceTo(again, at);
        Assert.Equal(then, Picture(again, 20));
        Assert.Equal((0, false), (again.MalformedMessageCount, again.Lost));
    }

    // ── the committed recordings ────────────────────────────────────────────

    private const string Fixtures = "tests/Allegiance.ClientCore.Tests/Fixtures/recordings/";
    public static TheoryData<string> Committed => ["ma039-format1", "ma039b-format2"];

    /// <summary>What the match looks like at one moment, coarse enough to be the same on every machine.</summary>
    private static string Picture(ConnectionSession session, double seconds)
    {
        var text = new StringBuilder();
        void Line(FormattableString s) => text.Append(FormattableString.Invariant(s)).Append('\n');
        var w = session.World;
        Line($"== {seconds:0} s: me {w.MyShipId} side {w.MySideId} stage {w.Mission?.Stage} core {w.Mission?.StaticCoreFile} winner {w.GameOverResult?.SideWinner} money {w.MyMoney}");
        foreach (var s in w.Ships.Values.OrderBy(s => s.ShipId))
        {
            string at = s.Latest is { } p ? FormattableString.Invariant($" at {p.Position.X:0} {p.Position.Y:0} {p.Position.Z:0} hull {p.HullFraction:0.0}") : "";
            Line($"ship {s.ShipId} {s.CharacterName} hull {s.HullId} side {s.SideId} sector {s.SectorId} base {s.StationId} dead {s.IsDead}{at}");
        }
        foreach (var s in w.Stations.Values.OrderBy(s => s.StationId)) Line($"station {s.StationId} {s.Name} type {s.StationTypeId} side {s.SideId} in {s.ClusterId}");
        Line($"sectors {string.Join(',', w.Clusters.Values.OrderBy(c => c.ClusterId).Select(c => c.Name))}; alephs {w.Warps.Count}; rocks {w.Asteroids.Count}; probes {w.Probes.Count}; mines {w.Mines.Count}");
        return text.ToString();
    }

    /// <summary>To the end in steps of a frame, with a look every 15 seconds.</summary>
    private string Watch(string path, Func<string, StaticCore?>? cores)
    {
        using var session = new ConnectionSession();
        if (cores is not null) session.World.MissionCoreResolver = cores;
        using var replay = new MatchReplay(path, "9999.0.0");
        var seen = new StringBuilder();
        for (long at = 0, next = 15_000_000; ; at += 16_667)
        {
            replay.AdvanceTo(session, at);
            if (!replay.Finished && at < next) continue;
            next += 15_000_000;
            seen.Append(Picture(session, replay.PositionMicroseconds / 1e6));
            if (replay.Finished) break;
        }
        Assert.Equal(0, session.MalformedMessageCount);
        Assert.False(session.Lost);
        return seen.ToString();
    }

    [Theory] [MemberData(nameof(Committed))]
    public void Every_build_still_plays_the_committed_recordings(string name)
    {
        string source = MA039MatchRecordingTests.Find(Fixtures + name + ".alrec");
        Assert.InRange(new FileInfo(source).Length, 1, 200_000);
        // Without the players' own artwork there is no real core, so the file is told not to know its content and the
        // stand-in has the version word the match asks for. The next test plays the file as it is.
        var file = File.ReadAllBytes(source);
        var mission = MA039MatchRecordingTests.Unpack(source).Messages.First(m => MA039MatchRecordingTests.Fmid(m) == MissionDef.Fmid);
        if (BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8)) > 1) { file.AsSpan(194, 8).Clear(); Seal(file); }
        File.WriteAllBytes(FilePath, file);
        string seen = Watch(FilePath, _ => Core(MissionDef.Decode(mission).VerIgcCore));
        Expect(name, seen);
    }

    [SkippableTheory] [MemberData(nameof(Committed))]
    [Trait("Requires", "Artwork")]
    public void The_committed_recordings_play_with_the_real_core(string name)
    {
        Require.Artwork();
        Expect(name, Watch(MA039MatchRecordingTests.Find(Fixtures + name + ".alrec"), null));
    }

    private void Expect(string name, string seen)
    {
        string expected = File.ReadAllText(MA039MatchRecordingTests.Find(Fixtures + name + ".txt")).ReplaceLineEndings("\n");
        if (seen == expected) return;
        string now = Path.Combine(Path.GetTempPath(), name + ".seen.txt");
        File.WriteAllText(now, seen);
        var (a, b) = (expected.Split('\n'), seen.Split('\n'));
        int line = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(i => a[i] != b[i], Math.Min(a.Length, b.Length));
        Assert.Fail($"""
            An old recording shows another match than it used to. First difference, line {line + 1}:
              was  {a.ElementAtOrDefault(line)}
              now  {b.ElementAtOrDefault(line)}
            Players' files would show the same difference. Never replace the recording. If this build is right and the old
            picture was not, put {now} in the place of {Fixtures}{name}.txt and say why.
            """);
    }

    [Theory] [MemberData(nameof(Committed))]
    public void The_committed_recordings_hold_no_persons_data(string name)
    {
        var (messages, everything) = MA039MatchRecordingTests.Unpack(MA039MatchRecordingTests.Find(Fixtures + name + ".alrec"));
        string text = Encoding.Latin1.GetString(everything);
        Assert.DoesNotMatch(@"\d{1,3}(\.\d{1,3}){3}|[\w.+-]{2,}@[\w-]{2,}\.[a-z]{2,}|/home/|\\Users\\", text);
        var names = messages.Where(m => MA039MatchRecordingTests.Fmid(m) == PlayerInfo.Fmid).Select(m => PlayerInfo.Decode(m).CharacterName).Distinct().Order().ToArray();
        _output.WriteLine(string.Join(", ", names));
        Assert.NotEmpty(names);
        Assert.All(names, n => Assert.Matches(new Regex(@"^(ma039-pilot|mcp-[a-z0-9-]+|\.Miner\d+)$"), n));
    }
}
