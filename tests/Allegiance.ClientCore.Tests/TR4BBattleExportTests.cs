using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Allegiance.ClientCore.Replay;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>TR4B — shots, missiles, explosions and the events a composer hears: the same file twice gives the same
/// bytes for every file, a round shorter than one playback step is there, a death gives one explosion and one event,
/// and no player's name leaves the recording.</summary>
public sealed class TR4BBattleExportTests : IDisposable
{
    private const string Version = "1.2.3";
    private const short Ship = 17, Sector = 3, Hull = 7, Shooter = 18, Victim = 19;
    private static readonly Orientation Straight = Forward(1, 0, 0);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tr4b-" + Guid.NewGuid().ToString("N"));
    public TR4BBattleExportTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private static Orientation Forward(float x, float y, float z)
    {
        var o = new Orientation();
        o.Set(new Vector3(x, y, z), new Vector3(0, 1, 0));
        return o;
    }

    /// <summary>A core with one ship and one projectile type; the real ones are the players' own files.</summary>
    private static StaticCore Core()
    {
        var constructor = typeof(StaticCore).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var values = constructor.GetParameters().Select(p => p.ParameterType == typeof(int) ? 990051329 : Activator.CreateInstance(p.ParameterType)).ToArray();
        var hulls = values.OfType<Dictionary<short, DataHullTypeIGC>>().Single();
        hulls[Hull] = default(DataHullTypeIGC) with
        {
            HullId = Hull, Name = "Scout", ModelName = "fig01", Speed = 100f, Thrust = 100f,
            Mass = 10f, SideMultiplier = 1f, BackMultiplier = 1f, Length = 8f,
            MaxTurnRates = new float[3], TurnTorques = new float[3], MaxAmmo = 0,
        };
        var projectiles = values.OfType<Dictionary<short, DataProjectileTypeIGC>>().Single();
        projectiles[GunType] = default(DataProjectileTypeIGC) with
        {
            ProjectileTypeId = GunType, ModelName = "gun01bmp", TextureName = "gun01", Color = [0f, 0f, 0f],
            Radius = 2f, Speed = 400f, Lifespan = ShortRoundSeconds, Width = 0f,
        };
        return (StaticCore)constructor.Invoke(values);
    }

    private const short GunType = 12;
    /// <summary>A round that is created and gone again inside one 1/30 s playback step.</summary>
    private const float ShortRoundSeconds = 0.01f;

    // ── the recording ───────────────────────────────────────────────────────

    private static ServerShipUpdate Pose(short ship, float x) => ServerShipUpdate.FromValues(ship,
        ShipControlState.ForwardButton, new ControlData(0f, 0f, 0f, 1f), 0u,
        new Vector3(x, 0, 0), Straight, new Vector3(100, 0, 0), [0f, 0f, 0f],
        1f, 1f, 0f, 1f, 1f, 0f, 0f);

    /// <summary>One second: the recording's own ship and the shooter flying, a round that lives 10 ms, a death with
    /// its blast, and the same for a second life later in the second.</summary>
    private static byte[][][] Deliveries(string name) =>
    [
        [new MissionDef
        {
            SzIGCStaticFile = "MyCore", VerIgcCore = 990051329, NTems = 2, Stage = MissionStageMessage.StageStarted,
            Params = new MissionParamsMsg { SzIgcStaticFile = "MyCore", VerIgcCore = 990051329, SzCustomMapFile = "spider", NTems = 2 },
        }.Encode()],
        [new JoinedMission { ShipId = Ship, DwCookie = 1 }.Encode()],
        [new LogonAck { CharNameOrFailureReason = name, FValidated = true, ShipID = Ship }.Encode()],
        [new ShipStatusMessage { ShipId = Ship, HullId = Hull, SectorId = Sector, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying, StateTime = 0 }.Encode()],
        [new ShipStatusMessage { ShipId = Shooter, HullId = Hull, SectorId = Sector, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying, StateTime = 0 }.Encode()],
        // The round: the muzzle at the shooter's nose, 10 ms of life.
        [new ProjectileInstance
        {
            TimeCreate = 1, ProjectileTypeId = GunType, Forward = new Vector3(1, 0, 0), Velocity = new Vector3(400, 0, 0),
            Lifespan = ShortRoundSeconds, Position = new Vector3(50, 0, 0), LauncherId = Shooter, LauncherType = IgcObjectType.Ship,
        }.Encode()],
        // A death: KILL_SHIP names it, then the blast that the client claims for it (ShockRing.cs:44-57).
        [new KillShip { ShipId = Victim, TypeCredit = 0, IdCredit = Shooter, SideIdKiller = 0, BDeathCredit = true }.Encode(),
         new ExplosionEvent { Type = ExplosionType.SmallShip, ClusterId = Sector, Scale = 70f, Position = new Vector3(60, 0, 0), Velocity = new Vector3(0, 0, 0) }.Encode()],
        .. Enumerable.Range(0, 10).Select(i => new[] { new SetCluster { SectorId = Sector, Ship = Pose(Ship, 1000 + 20 * i), Cookie = 1 }.Encode() }),
        .. Enumerable.Range(0, 5).Select(i => new[] { new SetCluster { SectorId = Sector, Ship = Pose(Shooter, 500 + 20 * i), Cookie = 1 }.Encode() }),
    ];

    private string Record(string name)
    {
        var deliveries = Deliveries(name);
        var raw = new MemoryStream();
        void Varint(long v) { for (; v >= 0x80; v >>= 7) raw.WriteByte((byte)(v | 0x80)); raw.WriteByte((byte)v); }
        foreach (var messages in deliveries)
        {
            Varint(200_000);
            Varint(messages.Sum(m => (long)m.Length));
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
            GameVersion = Version, Map = "spider", Finished = true, Blocks = 1, BodyBytes = block.Length,
            DurationMicroseconds = deliveries.Length * 200_000L, CoreContent = MatchRecordingCore.Content(Core()),
            Messages = [.. deliveries.SelectMany(d => d).Select(m => BinaryPrimitives.ReadUInt16LittleEndian(m.AsSpan(2))).Distinct()],
        }.Encode();
        SHA256.HashData(head.AsSpan(0, 504)).AsSpan(0, 8).CopyTo(head.AsSpan(504));
        string path = Path.Combine(_folder, "match.alrec");
        File.WriteAllBytes(path, [.. head, .. block]);
        return path;
    }

    private BattleExport.Result Export(string source, string folder) => BattleExport.Write(new BattleExport.Options
    {
        Source = source, OutputFolder = Path.Combine(_folder, folder), FromSeconds = 0, Rate = 30,
        GameVersion = Version, CoreResolver = _ => Core(),
    });

    private static string Text(string path)
    {
        using var gzip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static List<JsonElement> Lines(string path) =>
        Text(path).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList();

    // ── the tests ───────────────────────────────────────────────────────────

    /// <summary>Same file, same bytes — every file, not only the two of part 1: an export is compared and quoted in a
    /// report, so two runs of the same build over the same recording must agree byte for byte.</summary>
    [Fact]
    public void The_same_recording_exported_twice_gives_the_same_bytes_of_every_file()
    {
        string source = Record("Pilot");
        var first = Export(source, "one");
        var second = Export(source, "two");
        Assert.True(first.Shots > 0, "the recording has a round");
        foreach (string file in new[] { "battle.json", "ships.ndjson.gz", "shots.ndjson.gz", "missiles.ndjson.gz", "explosions.ndjson.gz", "events.json" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(_folder, "one", file)), File.ReadAllBytes(Path.Combine(_folder, "two", file)));
        // The archives are real .gz, not only our own framing.
        Assert.NotEmpty(Text(first.ShotsFile));
        Assert.NotEmpty(Text(first.BlastsFile));
        Assert.NotEmpty(File.ReadAllText(first.EventsFile));
    }

    /// <summary>The playback goes in steps of 1/30 s; a round that starts and ends inside one step must still be
    /// there, whole: its muzzle, its speed, its life and where it ran out.</summary>
    [Fact]
    public void A_round_shorter_than_one_step_is_in_the_export()
    {
        var result = Export(Record("Pilot"), "short");
        var shot = Assert.Single(Lines(result.ShotsFile));
        Assert.Equal(Sector, shot.GetProperty("sector").GetInt16());
        Assert.Equal(Shooter, shot.GetProperty("shooter").GetInt16());
        Assert.Equal("ship", shot.GetProperty("shooterKind").GetString());
        Assert.Equal(GunType, shot.GetProperty("type").GetInt16());
        Assert.Equal("gun01bmp", shot.GetProperty("model").GetString());
        Assert.Equal("gun01", shot.GetProperty("texture").GetString());
        Assert.Equal(ShortRoundSeconds, shot.GetProperty("life").GetSingle(), 4);
        Assert.Equal("ran out", shot.GetProperty("ended").GetString());
        Assert.Equal(50f, shot.GetProperty("position")[0].GetSingle());
        // 400 units a second for 10 ms: four units past the muzzle, and the end is where it stopped.
        Assert.Equal(shot.GetProperty("startMs").GetInt32() + 10, shot.GetProperty("endMs").GetInt32());
        Assert.Equal(54f, shot.GetProperty("endPosition")[0].GetSingle(), 3);
        // It is one event too, so the music hears it.
        var events = JsonDocument.Parse(File.ReadAllText(result.EventsFile)).RootElement.GetProperty("events");
        Assert.Contains(events.EnumerateArray(), e => e.GetProperty("kind").GetString() == "shot");
    }

    /// <summary>A death appears once: one explosion that knows the ship it took, and one event. The blast is the one
    /// the client claims for the KILL_SHIP before it (<c>ClientWorld.ShockRing.cs:44-57</c>).</summary>
    [Fact]
    public void A_death_gives_one_explosion_and_one_event()
    {
        var result = Export(Record("Pilot"), "death");
        var blast = Assert.Single(Lines(result.BlastsFile));
        Assert.Equal("small ship", blast.GetProperty("kind").GetString());
        Assert.Equal("ship", blast.GetProperty("blewUp").GetString());
        Assert.Equal(Victim, blast.GetProperty("id").GetInt16());
        var events = JsonDocument.Parse(File.ReadAllText(result.EventsFile)).RootElement.GetProperty("events");
        var deaths = events.EnumerateArray().Where(e => e.GetProperty("kind").GetString() == "ship destroyed").ToList();
        var death = Assert.Single(deaths);
        Assert.Equal(Victim, death.GetProperty("id").GetInt16());
    }

    /// <summary>A recording holds what real players typed; an export is a file people pass around.</summary>
    [Fact]
    public void No_players_name_reaches_the_export()
    {
        const string name = "Qzx Trailer Pilot";
        var result = Export(Record(name), "privacy");
        string all = File.ReadAllText(result.BattleJson) + Text(result.ShipsFile) + Text(result.ShotsFile)
            + Text(result.MissilesFile) + Text(result.BlastsFile) + File.ReadAllText(result.EventsFile);
        Assert.DoesNotContain(name, all);
        Assert.DoesNotContain("Qzx", all);
    }
}
