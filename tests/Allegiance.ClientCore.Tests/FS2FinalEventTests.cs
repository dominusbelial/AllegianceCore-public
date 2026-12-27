using System.Buffers.Binary;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Xunit;

namespace Allegiance.ClientCore.Tests;

/// <summary>FS2 — the event that ends a match: on the wire, in a recording, on the server's tape, and with a server or client from before it.</summary>
public sealed class FS2FinalEventTests : IDisposable
{
    private const string Version = "1.2.3";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fs2-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    internal static FinalEvent Kill(short victim = 7, short by = 9, bool ejected = true) => new()
    {
        Kind = FinalEventKind.ShipDestroyed, Subject = victim, Actor = by, Sector = 10, Side = 1, Ago = 6, Position = new(1, 2, 3), Velocity = new(40, 0, -5),
        Radius = 12, Blast = (byte)ExplosionType.SmallShip, Ejected = ejected, ActorName = "Ann", SubjectName = "Bob",
    };

    // ---- the message ----

    [Theory]
    [InlineData(FinalEventKind.ShipDestroyed, "Ann", "Bob", "Ann destroys Bob")]
    [InlineData(FinalEventKind.ShipDestroyed, "", "bob", "bob is destroyed")]
    [InlineData(FinalEventKind.ShipDestroyed, "Ann", "", "Ann destroys a ship")]
    [InlineData(FinalEventKind.BaseDestroyed, "Ann", "", "Ann destroys the base")]
    [InlineData(FinalEventKind.BaseCaptured, "Ann", "Garrison", "Ann captures the Garrison")]
    [InlineData(FinalEventKind.BaseBuilt, "", "Outpost", "The Outpost is built")]
    [InlineData(FinalEventKind.FlagHome, "Ann", "Garrison", "Ann brings the flag home")]
    [InlineData(FinalEventKind.ArtifactHome, "", "", "The artifact is brought home")]
    public void It_is_said_in_one_line(FinalEventKind kind, string actor, string subject, string line)
        => Assert.Equal(line, new FinalEvent { Kind = kind, ActorName = actor, SubjectName = subject }.Line());

    /// <summary>The line on the screen names a bot as everywhere else in the game; persons, bases and names already shown stay.</summary>
    [Fact]
    public void The_line_shows_the_pilot_name_of_a_bot()
    {
        const string bot = "mcp-w1-b055-5033";
        string shown = Allegiance.Core.Identity.BotPilotNames.Shown(bot);
        Assert.EndsWith("_bot", shown);
        var fallen = new FinalEvent { Kind = FinalEventKind.BaseDestroyed, ActorName = bot, SubjectName = "Garrison" };
        Assert.Equal($"{shown} destroys the Garrison", fallen.WithShownNames().Line());
        Assert.Equal(fallen.WithShownNames(), fallen.WithShownNames().WithShownNames());
        Assert.Equal((shown, shown), (Kill() with { ActorName = bot, SubjectName = bot }).WithShownNames() is var k ? (k.ActorName, k.SubjectName) : default);
        Assert.Equal(Kill(), Kill().WithShownNames());
    }

    [Fact]
    public void The_message_comes_back_as_it_was_and_a_broken_one_is_refused()
    {
        var what = Kill() with { ActorName = "Änn ✈" };
        var bytes = what.Encode();
        Assert.Equal(what, FinalEvent.Decode(bytes));
        Assert.Equal(bytes.Length, BinaryPrimitives.ReadUInt16LittleEndian(bytes));

        var longest = what with { ActorName = string.Concat(Enumerable.Repeat("✈", 60)) };
        Assert.Equal(new string('✈', 21), FinalEvent.Decode(longest.Encode()).ActorName);   // whole characters only

        for (int cut = 1; cut < bytes.Length - 4; cut++)
        {
            var part = bytes[..^cut];
            BinaryPrimitives.WriteUInt16LittleEndian(part, (ushort)part.Length);
            Assert.ThrowsAny<ArgumentException>(() => FinalEvent.Decode(part));
        }
        var other = bytes.ToArray(); other[4] = 99;
        Assert.ThrowsAny<ArgumentException>(() => FinalEvent.Decode(other));
        foreach (byte blast in new byte[] { 0, (byte)ExplosionType.LargeStation, 99 })     // the client draws it: only what a ship can have
        {
            other = bytes.ToArray(); other[5] = blast;
            Assert.ThrowsAny<ArgumentException>(() => FinalEvent.Decode(other));
        }
        other = bytes.ToArray(); BinaryPrimitives.WriteSingleLittleEndian(other.AsSpan(16), float.NaN);
        Assert.ThrowsAny<ArgumentException>(() => FinalEvent.Decode(other));
    }

    // ---- in the player's recording ----

    private MatchReplay Record(params (int WaitMs, IFedMessage Message)[] play)
    {
        using var recorder = new MatchRecorder(new() { Library = new(_folder), LimitBytes = 1 << 30, GameVersion = Version, Side = () => 0, MapName = "Test" });
        recorder.Write(FedPacket.Pack([new MissionStageMessage { Stage = MissionStageMessage.StageStarted }.Encode()]));
        foreach (var (wait, message) in play) { Thread.Sleep(wait); recorder.Write(FedPacket.Pack([message.Encode()])); }
        recorder.Dispose();
        return new(recorder.LastFile!, Version);
    }

    [Fact]
    public void The_moment_is_that_of_the_message_the_event_caused()
    {
        KillShip Dies(short id) => new() { ShipId = id };
        using var replay = Record((0, Dies(7)), (300, Dies(7)), (100, Dies(8)), (100, Kill() with { Ago = 0.2f }));
        var (at, what) = replay.Decided!.Value;
        Assert.Equal((FinalEventKind.ShipDestroyed, (short)7, "Ann"), (what.Kind, what.Subject, what.ActorName));
        Assert.InRange(at, 290_000, 420_000);   // the second death of 7: not the first one, not that of 8, not the end
    }

    [Fact]
    public void A_captured_base_and_a_flag_are_found_the_same_way()
    {
        using (var replay = Record((50, new StationCapture { StationId = 5, SidOld = 0, SidNew = 1, ShipIdCredit = 9 }),
            (200, new FinalEvent { Kind = FinalEventKind.BaseCaptured, Subject = 5, Actor = 9, Sector = 10, Ago = 0.2f })))
            Assert.InRange(replay.Decided!.Value.At, 40_000, 150_000);
        using (var replay = Record((50, new GainFlag { ShipidRecipient = 9, SideidFlag = 0 }), (100, new GainFlag { ShipidRecipient = 9, SideidFlag = GainFlag.NA }),
            (200, new FinalEvent { Kind = FinalEventKind.FlagHome, Subject = 5, Actor = 9, Sector = 10, Ago = 0.2f })))
            Assert.InRange(replay.Decided!.Value.At, 140_000, 260_000);
    }

    /// <summary>A server from before FS2 sends no FINAL_EVENT; its fallen base is found as FS1 did. Any other end has no replay.</summary>
    [Fact]
    public void With_an_older_server_a_fallen_base_is_still_found()
    {
        using (var replay = Record((50, new StationDestroyed { StationId = 5, Launcher = 9 }), (100, new SetMoney { ShipId = 5, Money = 1 })))
        {
            var (_, what) = replay.Decided!.Value;
            Assert.Equal((FinalEventKind.BaseDestroyed, (short)5, (short)9), (what.Kind, what.Subject, what.Actor));
        }
        using (var replay = Record((50, new KillShip { ShipId = 7 }), (100, new SetMoney { ShipId = 5, Money = 1 }))) Assert.Null(replay.Decided);
    }

    /// <summary>What an older client does with it: a message it does not know is counted and left alone.</summary>
    [Fact]
    public void A_client_that_does_not_know_a_message_goes_on()
    {
        using var session = new ConnectionSession();
        var unknown = Kill().Encode();
        BinaryPrimitives.WriteUInt16LittleEndian(unknown.AsSpan(2), 229);   // to this client 229 is what 228 is to an older one
        session.ReplayPacket(FedPacket.Pack([unknown, Kill().Encode(), new SetMoney { ShipId = 5, Money = 77 }.Encode()]), 1);
        Assert.Equal(77, session.World.WalletByShipId[5]);
        Assert.Equal(Kill(), session.World.DecidedBy);
    }

    // ---- the server's tape ----

    private static Mission Started()
    {
        Require.Artwork();
        var mission = P1099ObservationTests.MissionFixture();
        mission.Stage = MissionStage.Started;
        mission.Update(mission.LastUpdate + 0.05);
        return mission;
    }

    internal static Ship Put(Mission mission, short id, short side, Vector3 at, short sector = 10)
    {
        var hull = mission.Core.HullTypes.Values.First(h => !h.HasCapability(DataHullTypeIGC.HabmLifepod));
        var ship = new Ship(id, hull, at, new(57, -1, 9), Orientation.Identity) { SideId = side };
        mission.PlaceShip(ship, mission.Sectors.First(s => s.Id == sector));
        return ship;
    }

    private static void Run(FinalTapeKeeper keeper, Mission mission, double seconds, params short[] where)
    {
        for (double end = mission.LastUpdate + seconds; mission.LastUpdate < end;)
        {
            mission.Update(mission.LastUpdate + 0.05);
            keeper.Sample(mission, (_, _) => where);
        }
    }

    [SkippableFact]
    public void A_kill_is_on_the_tape_with_its_explosion_and_a_second_event_changes_nothing()
    {
        var mission = Started();
        var prey = Put(mission, 7, 0, new(300, 0, 0));
        Put(mission, 9, 1, new(900, 0, 0));
        var keeper = new FinalTapeKeeper();
        Run(keeper, mission, 3, 10, 20);
        Assert.Equal(2, keeper.Sectors);
        Assert.Null(keeper.Of());                       // nothing is decided: nothing is given away
        prey.Sector!.Remove(prey);
        keeper.Decided(mission, Kill(), null, last: false);
        keeper.Decided(mission, Kill(victim: 9, by: 7) with { Sector = 20 }, null, last: false);   // in the same tick
        Run(keeper, mission, 8, 20);

        Assert.Equal(1, keeper.Sectors);
        var tape = FinalTape.Unpack(keeper.Of()!.Pack(2));
        Assert.Equal(Kill(), tape.What);
        Assert.Null(tape.Base);
        Assert.All(tape.Frames, f => Assert.Equal(f.At < tape.At, f.Ships.Any(s => s.Pose.ShipId == 7)));
        var blast = Assert.Single(tape.Frames.SelectMany(f => f.Blasts));
        Assert.Equal((Kill().Blast, Kill().Position), ((byte)blast.Type, blast.Position));
        Assert.InRange(tape.Frames[^1].At - tape.At, 6.3, 6.7);
    }

    /// <summary>With no wait for the result nothing can be recorded after the event; its own moment, with the explosion, is.</summary>
    [SkippableFact]
    public void When_the_result_comes_at_once_the_tape_closes_with_the_event()
    {
        var mission = Started();
        var prey = Put(mission, 7, 0, new(300, 0, 0));
        var keeper = new FinalTapeKeeper();
        Run(keeper, mission, 2, 10);
        prey.Sector!.Remove(prey);
        keeper.Decided(mission, Kill(), null, last: true);
        mission.Stage = MissionStage.Over;
        Run(keeper, mission, 2, 10);
        var tape = keeper.Of()!;
        Assert.Equal(tape.At, tape.Frames[^1].At);
        Assert.Single(tape.Frames[^1].Blasts);
        Assert.Contains(tape.Frames[^2].Ships, s => s.Pose.ShipId == 7);
    }

    /// <summary>The deciding event may happen where nobody expected it; then the tape has only what follows.</summary>
    [SkippableFact]
    public void An_event_in_a_sector_that_was_not_watched_still_gives_a_tape()
    {
        var mission = Started();
        var keeper = new FinalTapeKeeper();
        Run(keeper, mission, 1, 20);
        keeper.Decided(mission, Kill(), null, last: false);
        Run(keeper, mission, 7, 20);
        Assert.Equal(10, keeper.Of()!.Sector);
        Assert.Equal(keeper.Of()!.At, keeper.Of()!.Frames[0].At);
    }

    [SkippableFact]
    public void A_sector_is_kept_twelve_seconds_after_it_mattered_and_no_longer()
    {
        var mission = Started();
        var keeper = new FinalTapeKeeper();
        Run(keeper, mission, 1, 10);
        Assert.True(keeper.Bytes > 0);
        Run(keeper, mission, 10);
        Assert.Equal(1, keeper.Sectors);
        Run(keeper, mission, 3);
        Assert.Equal((0, 0L), (keeper.Sectors, keeper.Bytes));
    }

    [SkippableFact]
    public void A_captured_base_is_on_the_tape_as_it_was_and_changes_hands_with_the_event()
    {
        var mission = Started();
        var keeper = new FinalTapeKeeper();
        Run(keeper, mission, 1, 10);
        var station = mission.Sectors.SelectMany(s => s.StationRuntimes).First(s => s.StationId == 200);
        var home = ExportStation.FromStation(station.Data);
        station.Capture(1);
        keeper.Decided(mission, new() { Kind = FinalEventKind.BaseCaptured, Subject = 200, Actor = 9, Sector = 10, Side = 1 }, home, last: false);
        Run(keeper, mission, 1);
        var tape = FinalTape.Unpack(keeper.Of()!.Pack());
        Assert.Equal(0, tape.Base!.Station.SideId);

        var world = new ClientWorld();
        world.EnterSectorTape(tape);
        Assert.Equal(0, world.Stations[200].SideId);
        world.ApplyTapeEvent(tape.What, tape.Base);
        Assert.Equal(1, world.Stations[200].SideId);
    }

    /// <summary>The own ship dies: its recording ends the picture there, so the tape shows it from outside, under a number of its own.</summary>
    [SkippableFact]
    public void The_own_ship_is_on_the_tape_as_one_of_many()
    {
        var mission = Started();
        var own = Put(mission, 7, 0, new(300, 0, 0));
        var keeper = new FinalTapeKeeper();
        Run(keeper, mission, 1, 10);
        own.Sector!.Remove(own);
        keeper.Decided(mission, Kill(ejected: false), null, last: false);
        Run(keeper, mission, 1);
        var tape = keeper.Of()!;

        var world = new ClientWorld();
        world.Apply(new ExportShip { ShipId = 7, HullId = own.HullType.HullId, SideId = 0, CharacterName = "Bob" });
        world.Apply(new SetCluster { SectorId = 20, Ship = tape.Frames[0].Ships.First(s => s.Pose.ShipId == 7).Pose });
        Assert.Equal((short)7, world.MyShipId);
        world.EnterSectorTape(tape, showOwn: true);
        short shown = world.TapeShip(7);
        Assert.NotEqual((short)7, shown);
        world.ApplySectorTape(10, tape.Frames[0], 1000);
        Assert.Equal((10, -1), (world.Ships[shown].SectorId, world.Ships[shown].StationId));
        Assert.Equal(shown, world.Ships[shown].Latest!.ShipId);
        Assert.False(world.Ships[shown].IsMine);
        world.ApplySectorTape(10, tape.Frames[^1], 2000);
        Assert.NotEqual(10, world.Ships[shown].SectorId);
    }

    [SkippableFact]
    public void Without_a_tape_the_event_is_still_seen_where_it_happened()
    {
        var world = new ClientWorld();
        world.Apply(new ExportShip { ShipId = 7, HullId = 1, SideId = 0, CharacterName = "Bob" });
        world.Apply(new SetCluster { SectorId = 20, Ship = ServerShipUpdate.CaptureModel(7, Put(Started(), 7, 0, default), 1) });
        world.ShowEventWithoutTape(Kill());
        Assert.Equal(10, world.Ships[7].SectorId);
        Assert.Single(world.Explosions);
    }

    // ---- old versions of the tape ----

    /// <summary>The bytes FS1 wrote: version, sector, base, moment, the base, then the moments.</summary>
    [SkippableFact]
    public void A_client_from_before_gets_the_tape_it_knows_and_the_tape_of_a_server_from_before_is_read()
    {
        var mission = Started();
        var keeper = new FinalTapeKeeper();
        Run(keeper, mission, 1, 10);
        var station = mission.Sectors.SelectMany(s => s.StationRuntimes).First(b => b.StationId == 200);
        mission.Sectors.First(s => s.Id == 10).RemoveStation(station);
        keeper.Decided(mission, new() { Kind = FinalEventKind.BaseDestroyed, Subject = 200, Actor = 9, ActorName = "Ann", Sector = 10 }, ExportStation.FromStation(station.Data), last: false);
        Run(keeper, mission, 1);
        var tape = keeper.Of()!;

        var old = tape.Pack(1, version: 1);
        using (var r = new BinaryReader(new System.IO.Compression.BrotliStream(new MemoryStream(old), System.IO.Compression.CompressionMode.Decompress)))
        {
            Assert.Equal((byte)1, r.ReadByte());
            Assert.Equal((10, 200, tape.At), (r.ReadInt16(), r.ReadInt16(), r.ReadDouble()));
            Assert.Equal(200, ExportStation.Decode(r.ReadBytes(r.ReadUInt16())).Station.StationId);
            Assert.Equal(tape.Frames.Length, r.ReadInt32());
        }
        var read = FinalTape.Unpack(old);
        Assert.Equal((FinalEventKind.BaseDestroyed, (short)200, (short)10, tape.At), (read.What.Kind, read.What.Subject, read.Sector, read.At));
        Assert.Equal(tape.Frames.Length, read.Frames.Length);
        Assert.Throws<ArgumentException>(() => (tape with { What = Kill(), Base = null }).Pack(1, version: 1));
    }

    [Fact]
    public void A_request_says_which_tapes_the_client_reads_and_an_older_one_says_nothing()
    {
        Assert.Equal(FinalTape.Version, FinalTapePart.Decode(new FinalTapePart { Subject = 5, Version = FinalTape.Version }.Encode()).Version);
        byte[] fs1 = [16, 0, 227, 0, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var asked = FinalTapePart.Decode(fs1);
        Assert.Equal((5, 0), (asked.Subject, asked.Version));
        Assert.Equal(fs1, asked.Encode());
    }
}
