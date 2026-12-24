using System.Buffers.Binary;
using System.Reflection;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Content;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>MA-042 — the handshake for rulesets and content: the block, the judgement and its sentences, the server at
/// logon and at resume, and the client's answer.</summary>
public sealed class MA042GameTermsTests
{
    private static readonly string HashA = new('A', 64), HashB = new('B', 64);
    private static ContentPack Core(string name = "PCrys001.igc", string? hash = null) => new(ContentKind.Core, name, hash ?? HashA);
    private static ContentPack Models(string? hash = null) => new(ContentKind.Models, "PCrys001", hash ?? HashA);
    private static GameTerms Terms(Ruleset[] rules, params ContentPack[] content) => new() { Rulesets = rules, Content = content };
    private static Ruleset R(string text) => Ruleset.TryParse(text, out var r) ? r : throw new ArgumentException(text);

    // ── the block ────────────────────────────────────────────────────────────

    [Fact]
    public void Both_messages_carry_the_block_behind_everything_else()
    {
        var terms = Terms([R("zombie-1"), R("modern-0")], Core(), Models(HashB));
        var request = new LogonRequest { CharacterName = "P", FedsrvVer = 216, ResumeToken = 7, ClientVersion = "2.0.0", MissionPassword = "pw" };
        byte[] plain = request.Encode();
        request.Terms = terms;
        byte[] with = request.Encode();
        Assert.Equal(plain[2..], with[2..plain.Length]);   // only the message length differs
        var back = LogonRequest.Decode(with);
        Assert.Equal((7u, "2.0.0", "pw"), (back.ResumeToken, back.ClientVersion, back.MissionPassword));
        Same(terms, back.Terms);
        Assert.Null(LogonRequest.Decode(plain).Terms);

        foreach (string? reason in new[] { "why", "", null })
        {
            var ack = LogonAck.Decode(new LogonAck { CharNameOrFailureReason = reason, TimeServer = 5, Terms = terms }.Encode());
            Assert.Equal((reason, 5u), (ack.CharNameOrFailureReason, ack.TimeServer));
            Same(terms, ack.Terms);
        }
        Assert.Contains(FedMessageDumper.DumpPacket(FedPacket.Pack([with])), l => l.Contains("zombie-1"));
    }

    private static void Same(GameTerms a, GameTerms? b)
    {
        Assert.NotNull(b);
        Assert.Equal(a.Rulesets, b.Rulesets);
        Assert.Equal(a.Content, b.Content);
    }

    /// <summary>What an older build does with a block it does not know: it walks over it by its length.</summary>
    [Fact]
    public void An_unknown_block_is_skipped_by_both_messages()
    {
        byte[] unknown = [(byte)'X', (byte)'Y', (byte)'Z', (byte)'9', 5, 0, 0, 0, 1, 2, 3, 4, 5];
        var request = LogonRequest.Decode(Append(new LogonRequest { CharacterName = "P", ResumeToken = 9, ClientVersion = "2.0.0" }.Encode(), unknown));
        Assert.Equal(("P", 9u, "2.0.0"), (request.CharacterName, request.ResumeToken, request.ClientVersion));
        // and one we know behind one we do not
        byte[] ours = Terms([R("zombie-1")]).Encode();
        Assert.Single(LogonRequest.Decode(Append(new LogonRequest { CharacterName = "P" }.Encode(), [.. unknown, .. ours])).Terms!.Rulesets);
        var ack = LogonAck.Decode(Append(new LogonAck { CharNameOrFailureReason = "no" }.Encode(), unknown));
        Assert.Equal("no", ack.CharNameOrFailureReason);
        Assert.Null(ack.Terms);
    }

    private static byte[] Append(byte[] message, byte[] tail)
    {
        byte[] all = [.. message, .. tail];
        BinaryPrimitives.WriteUInt16LittleEndian(all, (ushort)all.Length);
        return all;
    }

    public static TheoryData<string, byte[]> Hostile()
    {
        byte[] good = Terms([R("zombie-1")], Core()).Encode();
        byte[] Edit(Action<byte[]> edit) { var b = good.ToArray(); edit(b); return b; }
        byte[] Block(params byte[] payload)
        {
            byte[] b = [.. good.AsSpan(0, 4), 0, 0, 0, 0, .. payload];
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), (uint)payload.Length);
            return b;
        }
        var data = new TheoryData<string, byte[]>
        {
            { "length far beyond the message", Edit(b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), uint.MaxValue)) },
            { "length one too long", Edit(b => b[4]++) },
            { "length zero", Edit(b => b[4] = 0) },
            { "another format", Edit(b => b[8] = 9) },
            { "255 rulesets announced", Edit(b => b[9] = 255) },
            { "255 contents announced", Edit(b => b[10] = 255) },
            { "one more ruleset than there is", Edit(b => b[9]++) },
            { "name longer than allowed", Edit(b => b[11] = 200) },
            { "empty name", Edit(b => b[11] = 0) },
            { "newline in a name", Edit(b => b[13] = (byte)'\n') },
            { "escape character in a name", Edit(b => b[13] = 0x1B) },
            { "high byte in a name", Edit(b => b[13] = 0x9B) },
            { "path in a name", Edit(b => b[13] = (byte)'/') },
            { "too large altogether", Block([1, 0, 0, .. new byte[GameTerms.MaxBlock]]) },
            { "thousands of entries", Block([1, 255, 255, .. Enumerable.Repeat(new byte[] { 1, (byte)'a', 1, 0 }, 8000).SelectMany(x => x)]) },
        };
        for (int cut = 1; cut < good.Length; cut += 7)
        {
            byte[] shorter = good[..^cut];
            if (shorter.Length >= 8) BinaryPrimitives.WriteUInt32LittleEndian(shorter.AsSpan(4), (uint)(shorter.Length - 8));
            data.Add($"cut by {cut} with a matching length", shorter);
            data.Add($"cut by {cut}", good[..^cut]);
        }
        return data;
    }

    /// <summary>A bad block counts as none. The logon around it still reads, and little memory is used.</summary>
    [Theory, MemberData(nameof(Hostile))]
    public void A_hostile_block_is_no_block(string what, byte[] block)
    {
        byte[] request = Append(new LogonRequest { CharacterName = "P" }.Encode(), block);
        byte[] ack = Append(new LogonAck { CharNameOrFailureReason = "no" }.Encode(), block);
        LogonRequest.Decode(request); LogonAck.Decode(ack);                     // warm up
        long before = GC.GetAllocatedBytesForCurrentThread();
        var read = GameTerms.Find(request, LogonRequest.FixedSize + 2, 0x33383850);
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(read is null, what);
        Assert.True(used < 4096, $"{what}: {used} bytes");
        Assert.Equal("P", LogonRequest.Decode(request).CharacterName);
        Assert.Null(LogonRequest.Decode(request).Terms);
        Assert.Equal("no", LogonAck.Decode(ack).CharNameOrFailureReason);
        Assert.Null(LogonAck.Decode(ack).Terms);
    }

    [Fact]
    public void Random_bytes_never_throw()
    {
        var random = new Random(42);
        byte[] good = Terms([R("zombie-1"), R("modern-0")], Core(), Models()).Encode();
        for (int i = 0; i < 20000; i++)
        {
            byte[] b = good[8..];
            for (int n = random.Next(1, 6); n > 0; n--) b[random.Next(b.Length)] = (byte)random.Next(256);
            if (GameTerms.TryDecode(b.AsSpan(0, random.Next(b.Length + 1))) is not { } read) continue;
            Assert.All(read.Rulesets, r => Assert.True(GameTerms.ValidName(r.Name)));
            Assert.All(read.Content, c => Assert.True(GameTerms.ValidName(c.Name) && c.Sha256.Length == 64));
        }
    }

    [Fact]
    public void A_later_build_may_add_kinds_and_bytes()
    {
        byte[] block = Terms([], new ContentPack((ContentKind)77, "future", HashA)).Encode();
        var read = GameTerms.TryDecode([.. block.AsSpan(8), 1, 2, 3])!;
        Assert.Equal((ContentKind)77, read.Content[0].Kind);
        // content of a kind this build does not know is not installed, never "fine"
        Assert.Equal("Install future to join: this server uses it and your artwork folder does not have it.",
            GameTermsCheck.Refusal(read, InstalledContent.Answer(Path.GetTempPath(), read)));
    }

    [Theory]
    [InlineData("zombie-1", true)] [InlineData("zombie-01", false)] [InlineData("zombie", false)] [InlineData("-1", false)]
    [InlineData("zombie-65536", false)] [InlineData("zombie--1", true)] [InlineData("zom\nbie-1", false)] [InlineData("a/b-1", false)] [InlineData(null, false)]
    public void Ruleset_names(string? text, bool valid)
    {
        Assert.Equal(valid, Ruleset.TryParse(text, out var ruleset));
        if (valid) Assert.Equal(text, ruleset.ToString());
    }

    [Fact]
    public void A_listing_keeps_only_what_an_honest_server_can_send()
    {
        Assert.Null(GameTerms.FromListing(null, null));
        Assert.Null(GameTerms.FromListing(["<b>x</b>-1", null, "zombie"], [new(1, "../x", HashA), new(1, "x", "zz"), new(0, "x", HashA), null, new(1, null!, null!)]));
        var terms = GameTerms.FromListing(["zombie-1", "zombie-1"], [new(1, "PCrys001.igc", HashA.ToLowerInvariant())])!;
        Assert.Single(terms.Rulesets);
        Assert.Equal(HashA, terms.Content[0].Sha256);
        Assert.Equal("zombie-1, PCrys001.igc", terms.Summary);
        Assert.Equal(GameTerms.MaxEntries, GameTerms.FromListing(Enumerable.Range(0, 5000).Select(i => $"r-{i}"), null)!.Rulesets.Count);
    }

    // ── the judgement ────────────────────────────────────────────────────────

    public static TheoryData<string[], int, string[]?, int, string?> Cases() => new()
    {
        // needs: rules, content (0 none, 1 core, 2 core and models); has: rules (null: no block), content (0 none, 1 same, 2 other hash)
        { [], 0, null, 0, null },
        { ["zombie-1"], 0, ["zombie-1", "modern-0"], 0, null },
        { ["zombie-1"], 0, null, 0, "Update your game to join: this server needs the zombie-1 rules, and your game cannot tell whether it has them." },
        { ["zombie-1"], 2, null, 0, "Update your game to join: this server needs the zombie-1 rules, PCrys001.igc and the PCrys001 models, and your game cannot tell whether it has them." },
        { ["other-1"], 0, ["zombie-1"], 0, "Update your game to join: it does not know this server's other-1 rules." },
        { ["zombie-2"], 0, ["zombie-1"], 0, "Update your game to join: this server uses the zombie-2 rules and your game has zombie-1." },
        { ["zombie-1"], 0, ["zombie-2"], 0, "You cannot join: this server still uses the zombie-1 rules, which are older than your game's, and only its owner can change that." },
        { ["zombie-1"], 0, ["zombie-2", "zombie-1"], 0, null },
        { [], 1, ["zombie-1"], 0, "Install PCrys001.igc to join: this server uses it and your artwork folder does not have it." },
        { [], 2, ["zombie-1"], 0, "Install PCrys001.igc and the PCrys001 models to join: this server uses them and your artwork folder does not have them." },
        { [], 1, ["zombie-1"], 1, null },
        { [], 2, ["zombie-1"], 1, null },
        { [], 1, ["zombie-1"], 2, "Install this server's copy of PCrys001.igc to join: yours is different." },
        { [], 2, ["zombie-1"], 2, "Install this server's copy of PCrys001.igc and the PCrys001 models to join: yours are different." },
        { ["other-1"], 1, ["zombie-1"], 0, "Update your game and install PCrys001.igc to join: it does not know this server's other-1 rules." },
        { ["zombie-1"], 1, ["zombie-1"], 0, "Install PCrys001.igc to join: this server uses it and your artwork folder does not have it." },
    };

    [Theory, MemberData(nameof(Cases))]
    public void One_plain_sentence_or_none(string[] rules, int content, string[]? has, int hasContent, string? sentence)
    {
        ContentPack[] needed = content switch { 0 => [], 1 => [Core()], _ => [Core(), Models()] };
        var client = has is null ? null : Terms([.. has.Select(R)], hasContent == 0 ? [] : [.. needed.Select(c => c with { Sha256 = hasContent == 1 ? c.Sha256.ToLowerInvariant() : HashB })]);
        string? refusal = GameTermsCheck.Refusal(Terms([.. rules.Select(R)], needed), client);
        Assert.Equal(sentence, refusal);
        if (refusal is null) return;
        Assert.Equal(refusal, GameTerms.Printable(refusal));              // the fonts can draw it
        // quick play and the browser pass it on instead of taking it for one of the older refusals
        Assert.DoesNotContain("version", refusal);
        Assert.DoesNotContain("already in use", refusal);
        // only what an update cures may bring up the updater's hint
        Assert.Equal(refusal.StartsWith("Update", StringComparison.Ordinal), refusal.Contains("update", StringComparison.OrdinalIgnoreCase));
    }

    // ── the server ───────────────────────────────────────────────────────────

    private static LogonRequest Logon(string name, uint token = 0, GameTerms? terms = null) => new()
    { CharacterName = name, FedsrvVer = LogonRequest.MsgVer, DwCookie = uint.MaxValue, CrcFileList = -1, ResumeToken = token, ClientVersion = "2.0.0", Terms = terms };

    private static LogonAck LastAck(World w, int conn) => LogonAck.Decode(w.SentTo(conn, LogonAck.Fmid)[^1]);

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void A_zombie_server_refuses_at_logon_until_the_client_has_the_rules()
    {
        using var w = new World(World.On);
        // An old client: a refusal it has always understood, with a sentence for its screen, and no seat taken.
        w.Send(5, Logon("OLD"));
        var ack = LastAck(w, 5);
        Assert.False(ack.FValidated);
        Assert.StartsWith("Update your game to join: this server needs the zombie-2 rules", ack.CharNameOrFailureReason);
        Assert.Equal([KnownRulesets.Zombie], ack.Terms!.Rulesets);
        Assert.Empty(w.SentTo(5, SideRoster.Fmid));

        w.Send(5, Logon("OLD", terms: Terms([R("zombie-3")])));
        Assert.StartsWith("You cannot join: this server still uses the zombie-2 rules", LastAck(w, 5).CharNameOrFailureReason);
        w.Send(5, Logon("OLD", terms: Terms([R("other-3")])));
        Assert.Contains("does not know this server's zombie-2 rules", LastAck(w, 5).CharNameOrFailureReason);
        w.Send(5, Logon("OLD", terms: Terms([R("zombie-1")])));             // P1189: a client from before the cure
        Assert.StartsWith("Update your game to join: this server uses the zombie-2 rules", LastAck(w, 5).CharNameOrFailureReason);
        // The name was never reserved, and the same connection may go on.
        w.Send(6, Logon("OLD", terms: Terms([R("zombie-2")])));
        Assert.True(LastAck(w, 6).FValidated);
        Assert.Null(LastAck(w, 6).Terms);
        w.Send(5, Logon("SECOND", terms: Terms([R("zombie-2")])));
        Assert.True(LastAck(w, 5).FValidated);
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Resume_asks_too_and_the_seat_stays_parked_for_its_owner()
    {
        using var w = new World(World.On, configure: c => c.Reconnect = new ReconnectConfig { Enabled = true, GraceSeconds = 30 });
        var rules = Terms([R("zombie-2")]);
        w.Send(7, Logon("RETURNS", 77, rules));
        short id = LastAck(w, 7).ShipID;
        w.Send(7, new PositionReq { SideId = 0 });
        for (int i = 0; i < 400 && w.Server.Ships.All(s => s.Ship.Id != id); i++) w.Tick();
        typeof(Allegiance.Server.Server).GetMethod("ReleasePeer", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(w.Server, [new ConnectionId(7)]);
        w.Tick(5);
        w.Send(8, Logon("RETURNS", 77));
        Assert.False(LastAck(w, 8).FValidated);
        w.Send(8, Logon("RETURNS", 77, Terms([R("zombie-9")])));
        Assert.False(LastAck(w, 8).FValidated);
        w.Send(8, Logon("RETURNS", 77, rules));
        Assert.Equal((true, id), (LastAck(w, 8).FValidated, LastAck(w, 8).ShipID));
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Each_game_has_its_own_rules_and_a_named_one_changes_nothing_but_the_question()
    {
        using var w = new World(null, configure: c => c.Games[0].Ruleset = "modern-0");
        w.Send(5, Logon("P"));
        Assert.Contains("the modern-0 rules", LastAck(w, 5).CharNameOrFailureReason);
        w.Send(5, Logon("P", terms: new() { Rulesets = KnownRulesets.All }));
        Assert.True(LastAck(w, 5).FValidated);
        Assert.Equal(["modern-0"], w.Server.TestLobbyParams().Rulesets!);
    }

    [Theory]
    [InlineData("modern-1")] [InlineData("Modern-0")] [InlineData("zombie-1")] [InlineData("")] [InlineData("x\u001b[31m-1")]
    public void An_unknown_name_stops_the_server_from_starting(string name)
    {
        var error = Assert.Throws<InvalidDataException>(new GameConfig { Ruleset = name }.ValidateRuleset);
        Assert.Contains("games[].ruleset", error.Message);
        Assert.DoesNotContain('\u001b', error.Message);
        new GameConfig { Ruleset = "modern-0" }.ValidateRuleset();
        new GameConfig().ValidateRuleset();
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void A_client_below_the_minimum_is_told_which_build_to_get()
    {
        using var w = new World(World.On, configure: c => c.MinimumClientVersion = "3.0.0");
        w.Send(5, Logon("OLD"));
        Assert.Contains("3.0.0", LastAck(w, 5).CharNameOrFailureReason);
        Assert.Null(LastAck(w, 5).Terms);
    }

    // ── the client ───────────────────────────────────────────────────────────

    /// <summary>A session whose server is this function: it gets each logon and answers with an ack.</summary>
    private static (ConnectionSession Session, List<LogonRequest> Sent) Client(Func<LogonRequest, int, LogonAck?> server)
    {
        var sent = new List<LogonRequest>();
        var session = new ConnectionSession();
        typeof(ConnectionSession).GetProperty("TransportFactoryForTesting", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(session, (Func<ITransportSite, ITransport>)(site => new MA042RecordedTrafficTests.Wire(data =>
            {
                byte[] message = FedPacket.Unpack(data)[0];
                if (FedMessageHeader.Read(message).Fmid != LogonRequest.Fmid) return;
                var request = LogonRequest.Decode(message);
                int n; lock (sent) { sent.Add(request); n = sent.Count; }
                if (server(request, n) is not { } ack) return;
                var answer = new List<byte[]> { ack.Encode() };
                if (ack.FValidated) answer.Add(new DelPositionReq { ShipId = ack.ShipID, SideId = -1, Reason = DelPositionReqReason.BadPassword }.Encode());
                site.OnReceive(ConnectionId.Server, FedPacket.Pack([.. answer]));
            })));
        return (session, sent);
    }

    [Fact]
    public async Task The_client_answers_once_on_the_same_connection_and_then_plays()
    {
        var needs = Terms([R("zombie-1")]);
        var (session, sent) = Client((request, _) => GameTermsCheck.Refusal(needs, request.Terms) is { } why
            ? new LogonAck { CharNameOrFailureReason = why, Terms = needs } : new LogonAck { FValidated = true, ShipID = 9, CharNameOrFailureReason = "P" });
        await using var _ = session;
        Assert.Equal(DelPositionReqReason.BadPassword, (await session.JoinAsync(1, "P", Logon("P", 5)))?.Reason);
        Assert.Equal([false, true], sent.Select(r => r.Terms is not null));
        Assert.Equal((sent[0].CharacterName, sent[0].ResumeToken, sent[0].ClientVersion), (sent[1].CharacterName, sent[1].ResumeToken, sent[1].ClientVersion));
        Assert.Equal(KnownRulesets.All, sent[1].Terms!.Rulesets);
    }

    [Fact]
    public async Task A_server_that_keeps_asking_gets_one_answer_and_its_text_is_cleaned()
    {
        var needs = Terms([R("other-1")]);
        var (session, sent) = Client((_, n) => new LogonAck { CharNameOrFailureReason = "a\u001b[31m\nb\u00e9" + new string('x', 5000), Terms = needs });
        await using var _ = session;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => session.JoinAsync(1, "P", Logon("P")));
        Assert.Equal(2, sent.Count);
        Assert.StartsWith("a [31m b?x", error.Message);
        Assert.Equal(300, error.Message.Length);
    }

    [Fact]
    public async Task A_refusal_without_a_block_is_final_at_once_as_before()
    {
        var (session, sent) = Client((_, _) => new LogonAck { CharNameOrFailureReason = "wrong client version" });
        await using var _ = session;
        Assert.Equal("wrong client version", (await Assert.ThrowsAsync<InvalidOperationException>(() => session.JoinAsync(1, "P", Logon("P")))).Message);
        Assert.Single(sent);
    }

    // ── the listing ──────────────────────────────────────────────────────────

    [Fact]
    public void The_lobby_hands_on_rules_and_content_and_nothing_else()
    {
        var registry = new Allegiance.Lobby.ServerRegistry(TimeProvider.System);
        var request = System.Text.Json.JsonSerializer.Deserialize<Allegiance.Lobby.RegisterRequest>($$"""
            {"name":"s","address":"192.0.2.1","port":1,"game":{"rulesets":["zombie-1","<script>-1"]},
             "content":[{"kind":1,"name":"PCrys001.igc","sha256":"{{HashA}}"},{"kind":1,"name":"..\\x","sha256":"{{HashA}}"},null]}
            """, System.Text.Json.JsonSerializerOptions.Web)!;
        var made = registry.Register(request)!;
        var listed = registry.List()[0];
        Assert.Equal(["zombie-1"], listed.Game!.Rulesets!);
        Assert.Equal([new ListedContent(1, "PCrys001.igc", HashA)], listed.Content!);
        request.Token = made.Token; request.Content = null; request.Game = null;
        Assert.NotNull(registry.Register(request));
        Assert.Null(registry.List()[0].Content);
        Assert.DoesNotContain("content", System.Text.Json.JsonSerializer.Serialize(registry.List()[0], System.Text.Json.JsonSerializerOptions.Web));
    }

    [Fact]
    public void The_local_network_reply_carries_them()
    {
        var terms = Terms([R("zombie-1")], Core());
        using var lan = new DiscoveryResponder(() => new DiscoverySnapshot("s", "m", 0, 0, "1", 6073, Terms: terms), 0);
        byte[] ask = Allegiance.Core.Discovery.DiscoveryProtocol.EncodeRequest("AB");
        byte[] reply = lan.ProcessRequest(ask, ask.Length)!;
        var read = Allegiance.Core.Discovery.DiscoveryProtocol.TryParseReply(reply, reply.Length)!;
        Same(terms, GameTerms.FromListing(read.Rulesets, read.Content));
    }
}
