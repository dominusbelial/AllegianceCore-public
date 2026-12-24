using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>MA-039 — the match recording file: what enters it, what is refused, limits and failures. The live match
/// against bots is in <see cref="MA039LiveMatchRecordingTests"/>.</summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class MA039MatchRecordingTests(ITestOutputHelper output) : IDisposable
{
    internal const string Version = "1.2.3";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ma039-" + Guid.NewGuid().ToString("N"));
    private MatchRecordingLibrary Library => new(_folder);
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private MatchRecorder Recorder(long limit = 1 << 30, Func<string, Stream>? create = null, params string?[] secrets)
        => new(new() { Library = Library, LimitBytes = limit, GameVersion = Version, Side = () => 0, MapName = "Test Map", Create = create, Secrets = secrets });

    private static byte[] Pack(params IFedMessage[] messages) => FedPacket.Pack(messages.Select(m => m.Encode()));
    private static MissionStageMessage Stage(int stage) => new() { Stage = stage };
    private static readonly MissionStageMessage Started = Stage(MissionStageMessage.StageStarted), Over = Stage(MissionStageMessage.StageOver);

    /// <summary>A money message stands for play: small, visible in the world and easy to tell apart.</summary>
    private static byte[] Play(int money) => Pack(new SetMoney { ShipId = 5, Money = money });
    /// <summary>Data that does not compress, so a file grows by about its size.</summary>
    private static byte[] Bulk(int bytes)
    {
        var random = new byte[bytes];
        Random.Shared.NextBytes(random);
        BinaryPrimitives.WriteUInt16LittleEndian(random, (ushort)bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(random.AsSpan(2), HeavyShipsUpdate.Fmid);
        return FedPacket.Pack(random);
    }

    private string Record(params byte[][] play)
    {
        using var recorder = Recorder();
        recorder.Write(Pack(Started));
        foreach (var packet in play) recorder.Write(packet);
        recorder.Dispose();
        return recorder.LastFile!;
    }

    private static string Refusal(string path, string version = Version)
        => Assert.Throws<MatchRecordingRefusedException>(() => { using var replay = new MatchReplay(path, version); }).Message;

    /// <summary>Everything the file holds after unpacking, plus the raw bytes of the file itself.</summary>
    internal static (List<byte[]> Messages, byte[] Everything) Unpack(string path)
    {
        var file = File.ReadAllBytes(path);
        var all = new MemoryStream();
        all.Write(file);
        all.Write(Encoding.UTF8.GetBytes(Path.GetFileName(path)));
        var messages = new List<byte[]>();
        for (int at = MatchRecordingHeader.Size; at < file.Length;)
        {
            var raw = new byte[BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at))];
            int packed = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at + 4));
            Assert.True(BrotliDecoder.TryDecompress(file.AsSpan(at + 16, packed), raw, out int got) && got == raw.Length);
            all.Write(raw);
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
        // Two messages are compressed text themselves.
        foreach (var m in messages)
            if (Fmid(m) == MissionBriefingInfo.Fmid)
            {
                var text = MissionBriefingInfo.Decode(m);
                all.Write(Encoding.Latin1.GetBytes(string.Join('\n', text.SideName, text.CivName, text.BriefingText)));
            }
        return (messages, all.ToArray());
    }
    internal static ushort Fmid(byte[] message) => BinaryPrimitives.ReadUInt16LittleEndian(message.AsSpan(2));
    internal static bool Holds(byte[] everything, string text)
        => everything.AsSpan().IndexOf(Encoding.Latin1.GetBytes(text)) >= 0 || everything.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) >= 0;

    [Fact]
    public async Task A_match_is_named_by_date_and_map_and_plays_back_in_order_at_its_own_pace()
    {
        using var recorder = Recorder();
        recorder.Write(Pack(Started));
        recorder.Write(Play(100));
        Thread.Sleep(300);
        recorder.Write(Play(200));
        recorder.Finish(MatchResult.Left);
        await recorder.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        var row = Assert.Single(Library.List(Version));
        Assert.Null(row.Problem);
        Assert.Matches(@"^\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d_Test-Map\.alrec$", Path.GetFileName(row.Path));
        Assert.Equal(("Test Map", MatchResult.Left), (row.Map, row.Result));
        Assert.InRange(row.Length.TotalMilliseconds, 250, 5000);
        Assert.InRange((DateTime.Now - row.StartLocal).TotalSeconds, 0, 60);

        using var session = new ConnectionSession();
        using var replay = new MatchReplay(row.Path, Version);
        replay.AdvanceTo(session, replay.DurationMicroseconds - 200_000);
        Assert.Equal(100, session.World.WalletByShipId[5]);
        Assert.False(replay.Finished);
        Assert.Equal(replay.PositionMicroseconds / 1e6, session.World.NowSeconds());
        replay.AdvanceTo(session, long.MaxValue);
        Assert.Equal(200, session.World.WalletByShipId[5]);
        Assert.True(replay.Finished);
        Assert.False(session.Connected);
    }

    [Theory]
    [InlineData((short)0, MatchResult.Won)] [InlineData((short)1, MatchResult.Lost)] [InlineData((short)-1, MatchResult.Draw)]
    public void The_stage_Over_ends_one_file_and_the_next_match_gets_its_own(short winner, MatchResult result)
    {
        using var recorder = Recorder();
        recorder.Write(Pack(new LogonAck { CharNameOrFailureReason = "Pilot", FValidated = true, ShipID = 5 }));
        recorder.Write(Pack(Started));
        recorder.Write(Play(100));
        recorder.Write(Pack(new GameOver { Sides = [.. Enumerable.Repeat(new SideEndgameInfo { SideName = "" }, 6)], SideWinner = winner, GameoverMessage = "done" }));
        recorder.Write(Pack(Over));
        recorder.Write(Play(700));        // the next world arrives before the next start
        recorder.Write(Pack(Started));
        recorder.Write(Play(800));
        recorder.Dispose();

        var rows = Library.List(Version);
        Assert.Equal(2, rows.Count);
        var first = Assert.Single(rows, r => r.Result == result);
        var second = Assert.Single(rows, r => r.Result == MatchResult.Left);
        var stages = Unpack(first.Path).Messages.Where(m => Fmid(m) == MissionStageMessage.Fmid);
        Assert.DoesNotContain(stages, m => MissionStageMessage.Decode(m).Stage == MissionStageMessage.StageOver);
        using (var session = new ConnectionSession())
        using (var replay = new MatchReplay(first.Path, Version))
        {
            replay.AdvanceTo(session, long.MaxValue);
            Assert.Equal(winner, session.World.GameOverResult!.SideWinner);
            Assert.Equal(100, session.World.WalletByShipId[5]);   // the last picture is still there
        }
        Assert.Equal(new[] { LogonAck.Fmid, SetMoney.Fmid, MissionStageMessage.Fmid, SetMoney.Fmid }, Unpack(second.Path).Messages.Select(Fmid));
    }

    [Fact]
    public void An_eliminated_side_that_leaves_has_lost()
    {
        using var recorder = Recorder();
        recorder.Write(Pack(Started));
        recorder.Write(Pack(new GameOver { Sides = [.. Enumerable.Repeat(new SideEndgameInfo { SideName = "" }, 6)], SideWinner = GameOver.NA, GameoverMessage = "Your side has been eliminated." }));
        recorder.Dispose();
        Assert.Equal(MatchResult.Lost, Assert.Single(Library.List(Version)).Result);
    }

    [Fact]
    public void Nothing_is_written_when_no_match_starts()
    {
        using var recorder = Recorder();
        recorder.Write(Pack(new LogonAck { CharNameOrFailureReason = "Wrong password", FValidated = false }));
        recorder.Write(Play(1));
        recorder.Dispose();
        Assert.False(Directory.Exists(_folder));
        Assert.Equal(MatchRecorderState.Closed, recorder.State);
    }

    [Fact]
    public void Another_format_a_cut_file_a_changed_file_and_foreign_files_are_each_refused_with_one_sentence()
    {
        string path = Record(Play(1), Bulk(40_000), Play(2));
        var good = File.ReadAllBytes(path);
        string bad = Path.Combine(_folder, "bad.alrec");
        string With(byte[] bytes) { File.WriteAllBytes(bad, bytes); return Refusal(bad); }
        byte[] Changed(int at) { var b = good.ToArray(); b[at] ^= 0x55; return b; }

        new MatchReplay(path, "1.2.4").Dispose();        // MA-039b: the version text alone is no reason any more
        const string otherFormat = "This recording was made by another version of the game and cannot be played.";
        Assert.Equal(otherFormat, With(Changed(8)));    // file format
        Assert.Equal(otherFormat, With(Changed(12)));   // wire version
        const string foreign = "This file is not an Allegiance match recording.";
        Assert.Equal(foreign, With([]));
        Assert.Equal(foreign, With("PK\u0003\u0004 a zip renamed by hand"u8.ToArray()));
        File.Copy(BattlePath(), bad, true);             // the benchmark's own recording is a different thing
        Assert.Equal(foreign, Refusal(bad));
        const string damaged = "This recording is damaged and cannot be played.";
        Assert.Equal(damaged, With(Changed(50)));
        Assert.Equal(damaged, With(Changed(good.Length - 5)));
        Assert.Equal(damaged, With([.. good, 1, 2, 3]));
        const string cut = "This recording is cut short and cannot be played.";
        foreach (int length in new[] { 9, 511, 512, 520, good.Length / 2, good.Length - 1 }) Assert.Equal(cut, With(good[..length]));
        Assert.Equal("This recording cannot be opened.", Refusal(Path.Combine(_folder, "gone.alrec")));
        Assert.Equal("This recording cannot be opened.", Refusal(_folder));

        // The list shows the same files as rows with a reason and does not fail.
        var rows = Library.List(Version);
        Assert.Equal(2, rows.Count);
        Assert.Equal(cut, rows.Single(r => r.Path == bad).Problem);
    }

    [Fact]
    public void Random_damage_never_gets_past_the_refusal()
    {
        var good = File.ReadAllBytes(Record(Play(1), Bulk(20_000), Play(2)));
        string bad = Path.Combine(_folder, "bad.alrec");
        var random = new Random(39);
        for (int i = 0; i < 300; i++)
        {
            var b = good.ToArray();
            for (int n = random.Next(1, 5); n > 0; n--) b[random.Next(b.Length)] ^= (byte)random.Next(1, 256);
            File.WriteAllBytes(bad, random.Next(4) == 0 ? b[..random.Next(b.Length)] : b);
            string sentence = Refusal(bad);
            Assert.EndsWith(".", sentence);
            Assert.DoesNotContain("\n", sentence);
        }
    }

    /// <summary>Correct checksums around nonsense: a crafted file, not a broken one.</summary>
    [Fact]
    public void A_crafted_body_is_refused_too()
    {
        void Craft(byte[] raw, int? claimed = null)
        {
            var packed = new byte[BrotliEncoder.GetMaxCompressedLength(raw.Length)];
            BrotliEncoder.TryCompress(raw, packed, out int n);
            var block = new byte[16 + n];
            BinaryPrimitives.WriteInt32LittleEndian(block, claimed ?? raw.Length);
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(4), n);
            packed.AsSpan(0, n).CopyTo(block.AsSpan(16));
            System.Security.Cryptography.SHA256.HashData(block.AsSpan(16)).AsSpan(0, 8).CopyTo(block.AsSpan(8));
            var head = new MatchRecordingHeader { GameVersion = Version, Finished = true, BodyBytes = block.Length, Blocks = 1, DurationMicroseconds = 1000 };
            string path = Path.Combine(_folder, "crafted.alrec");
            File.WriteAllBytes(path, [.. head.Encode(), .. block]);
            Assert.Equal("This recording is damaged and cannot be played.", Refusal(path));
        }
        Directory.CreateDirectory(_folder);
        Craft([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 1]);
        Craft([0, 200, 1, 2]);                                 // a record longer than its block
        Craft([0xFF, 0xFF, 0x7F, 1, 1]);                       // a record after the end of the match
        Craft([0, 0]);                                         // an empty record
        Craft(new byte[5_000_000], claimed: 100);              // unpacks to more than it says
        Craft([0, 1, 1], claimed: int.MaxValue);
        Craft([0, 1, 1], claimed: -1);
    }

    [Fact]
    public void A_reconnect_inside_a_match_clears_the_world_before_the_second_join()
    {
        var logon = Pack(new LogonAck { CharNameOrFailureReason = "Pilot", FValidated = true, ShipID = 5 });
        string path = Record(logon, Play(100), logon, Pack(new SetMoney { ShipId = 6, Money = 7 }));
        using var session = new ConnectionSession();
        using var replay = new MatchReplay(path, Version);
        replay.AdvanceTo(session, long.MaxValue);
        Assert.Equal(new short[] { 6 }, session.World.WalletByShipId.Keys);
    }

    [Fact]
    public void At_the_limit_the_oldest_recording_goes_first_and_other_files_are_never_touched()
    {
        const int size = 300_000, piece = 50_000;
        string One()
        {
            string path = Record(Enumerable.Range(0, size / piece).Select(_ => Bulk(piece)).ToArray());
            Thread.Sleep(20);
            return path;
        }
        string first = One(), second = One(), third = One();
        // Files this feature did not write: something else with our ending, a recording from another profile (same
        // format, an id this index does not have) and a plain text. All are older than everything else.
        string foreign = Path.Combine(_folder, "0000_holiday.alrec"), notes = Path.Combine(_folder, "notes.txt");
        File.WriteAllBytes(foreign, new byte[size]);
        File.WriteAllText(notes, "mine");
        string borrowed = Path.Combine(_folder, "0001_from-a-friend.alrec");
        var head = new MatchRecordingHeader { Id = Guid.NewGuid(), GameVersion = Version, Finished = true, Blocks = 1 };
        File.WriteAllBytes(borrowed, [.. head.Encode(), .. new byte[size]]);
        string renamed = Path.Combine(_folder, "zz-my-best-match.alrec");
        File.Move(first, renamed);        // still ours, still the oldest

        using var recorder = Recorder(limit: (long)(size * 3.4));
        recorder.Write(Pack(Started));
        for (int i = 0; i < size / piece; i++) recorder.Write(Bulk(piece));
        recorder.Dispose();
        Assert.Equal(1, recorder.DeletedForRoom);
        Assert.False(File.Exists(renamed));
        Assert.All(new[] { second, third, recorder.LastFile!, foreign, notes, borrowed }, p => Assert.True(File.Exists(p), p));
        Assert.True(Library.OwnBytes() <= size * 3.4);

        // Without the index nothing counts as ours, so nothing may go.
        File.Delete(Path.Combine(_folder, MatchRecordingLibrary.IndexName));
        Assert.Equal(0, Library.MakeRoom(0, 1));
        Assert.True(File.Exists(second));
    }

    [Fact]
    public void A_recording_that_reaches_the_limit_alone_stops_and_stays_playable()
    {
        using var recorder = Recorder(limit: 600_000);
        recorder.Write(Pack(Started));
        for (int i = 0; i < 40; i++) recorder.Write(Bulk(50_000));
        Assert.True(SpinWait.SpinUntil(() => recorder.State == MatchRecorderState.SizeLimit, 5000));
        recorder.Write(Play(1));
        recorder.Dispose();
        var row = Assert.Single(Library.List(Version));
        Assert.Equal((null, MatchResult.SizeLimit), (row.Problem, row.Result));
        Assert.True(row.Bytes <= 600_000);
        new MatchReplay(row.Path, Version).Dispose();
    }

    private sealed class SmallDisk(Stream inner, long room) : Stream
    {
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            int fits = (int)Math.Clamp(room - inner.Position, 0, buffer.Length);
            inner.Write(buffer[..fits]);         // a real disk also takes what still fits
            if (fits < buffer.Length) throw new IOException("No space left on device", 28);
        }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); }
    }

    [Fact]
    public void A_full_disk_stops_the_recording_keeps_what_fits_and_never_reaches_the_caller()
    {
        using var recorder = Recorder(create: p => new SmallDisk(File.Create(p), 400_000));
        recorder.Write(Pack(Started));
        for (int i = 0; i < 40; i++) recorder.Write(Bulk(50_000));
        Assert.True(SpinWait.SpinUntil(() => recorder.State == MatchRecorderState.DiskFull, 5000));
        for (int i = 0; i < 100; i++) recorder.Write(Play(i));
        recorder.Dispose();
        var row = Assert.Single(Library.List(Version));
        Assert.Equal((null, MatchResult.DiskFull), (row.Problem, row.Result));
        using var replay = new MatchReplay(row.Path, Version);
        using var session = new ConnectionSession();
        replay.AdvanceTo(session, long.MaxValue);
        Assert.True(replay.Finished);
    }

    [Fact]
    public void The_real_kernel_error_of_a_full_device_counts_as_disk_full()
    {
        if (!File.Exists("/dev/full")) return;
        using var recorder = Recorder(create: _ => new FileStream("/dev/full", FileMode.Open, FileAccess.Write));
        recorder.Write(Pack(Started));
        Assert.True(SpinWait.SpinUntil(() => recorder.State == MatchRecorderState.DiskFull, 5000), recorder.State.ToString());
    }

    [Fact]
    public void A_folder_that_cannot_be_made_stops_the_recording_only()
    {
        File.WriteAllText(_folder, "a file where the folder should be");
        try
        {
            using var recorder = Recorder();
            recorder.Write(Pack(Started));
            Assert.True(SpinWait.SpinUntil(() => recorder.State == MatchRecorderState.Failed, 5000), recorder.State.ToString());
            recorder.Write(Play(1));
        }
        finally { File.Delete(_folder); }
    }

    // ── privacy ─────────────────────────────────────────────────────────────

    [Fact]
    public void Password_host_addresses_and_chat_do_not_reach_the_file()
    {
        const string password = "Sesame77", host = "play.example.org", ip = "203.0.113.9", mail = "someone@example.org";
        var def = new MissionDef
        {
            SzIGCStaticFile = "PCore001", VerIgcCore = 1, NTems = 2, RgCivId = [25, 3], Stage = MissionStageMessage.StageStarted,
            Params = new MissionParamsMsg { StrGameName = $"Bob at {ip}", StrGamePassword = password, SzIgcStaticFile = "PCore001", SzCustomMapFile = "spider", VerIgcCore = 1, NTems = 2 },
        }.Encode();
        Encoding.Latin1.GetBytes("secret server").CopyTo(def, 472);
        Encoding.Latin1.GetBytes("198.51.100.7").CopyTo(def, 497);
        Assert.Equal(password, MissionDef.Decode(def).Params!.StrGamePassword);   // the stream really holds it
        using var recorder = Recorder(secrets: [password, host, "pw", null]);
        recorder.Write(FedPacket.Pack(def));
        recorder.Write(Pack(new ChatMessage { SidSender = 7, Message = "whisper words", ChatTarget = 1 }));
        recorder.Write(Pack(new ChatBuoy { Message = "buoy words" }));
        recorder.Write(Pack(new MissionParamsMsg { StrGamePassword = password }));
        recorder.Write(Pack(new SetBriefingText { Text = $"Join {host} or {ip}:6073 or [2001:db8:0:1:2:3:4:5], ask {mail}" }));
        recorder.Write(Pack(new QuitMission { ShipId = 3, Message = "bye " + ip }));
        recorder.Dispose();

        var (messages, everything) = Unpack(recorder.LastFile!);
        foreach (string secret in new[] { password, host, ip, mail, "2001:db8", "198.51.100.7", "secret server", "whisper", "buoy words", _folder, Environment.UserName + "@" })
            Assert.False(Holds(everything, secret), secret);
        Assert.Equal(new[] { MissionDef.Fmid, SetBriefingText.Fmid, QuitMission.Fmid }, messages.Select(Fmid));
        var kept = MissionDef.Decode(messages[0]);
        Assert.Equal(("spider", (short)2, ""), (kept.Params!.SzCustomMapFile, kept.NTems, kept.Params.StrGamePassword));
        Assert.StartsWith("Bob at *", kept.Params.StrGameName);
        Assert.Equal("spider", Library.List(Version)[0].Map);
        Assert.False(MatchRecordingHeader.Read(File.OpenRead(recorder.LastFile!)).ChatIncluded);
    }

    /// <summary>A server message the client learns later must be sorted into "recorded" or "left out" by a person.</summary>
    [Fact]
    public void Every_message_the_client_consumes_is_recorded_or_left_out_on_purpose()
    {
        string source = File.ReadAllText(Find("src/Allegiance.ClientCore/Session/ConnectionSession.cs"));
        var types = typeof(FedPacket).Assembly.GetTypes().Where(t => t.Namespace == typeof(FedPacket).Namespace)
            .GroupBy(t => t.Name).ToDictionary(g => g.Key, g => g.First());
        var consumed = Regex.Matches(source, @"case (?:Allegiance\.Core\.Wire\.)?(\w+)\.Fmid:")
            .Select(m => (ushort)types[m.Groups[1].Value].GetField("Fmid")!.GetRawConstantValue()!).ToHashSet();
        Assert.True(consumed.Count > 100);
        Assert.Empty(MatchRecordingPrivacy.Recorded.Intersect(MatchRecordingPrivacy.LeftOut));
        Assert.Equal(consumed.Order(), MatchRecordingPrivacy.Recorded.Union(MatchRecordingPrivacy.LeftOut).Order());
    }

    // ── cost ────────────────────────────────────────────────────────────────

    [Fact]
    public void Recording_adds_no_allocation_to_the_receive_thread()
    {
        var packet = Play(1);
        using var recorder = Recorder();
        recorder.Write(Pack(Started));
        for (int i = 0; i < 5000; i++) recorder.Write(packet);
        Thread.Sleep(700);                   // both buffers have been through a swap
        for (int i = 0; i < 100; i++) recorder.Write(packet);
        long allocated;
        long started = Stopwatch.GetTimestamp();
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 2000; i++) recorder.Write(packet);
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        double each = Stopwatch.GetElapsedTime(started).TotalMicroseconds / 2000;
        Assert.Equal(0, allocated);
        output.WriteLine($"{each:0.000} us per delivery");
    }

    private static string BattlePath() => Find("data/benchmarks/battle.alr");
    internal static string Find(string relative)
    {
        for (var root = new DirectoryInfo(AppContext.BaseDirectory); root is not null; root = root.Parent)
            if (File.Exists(Path.Combine(root.FullName, relative))) return Path.Combine(root.FullName, relative);
        throw new FileNotFoundException(relative);
    }
}
