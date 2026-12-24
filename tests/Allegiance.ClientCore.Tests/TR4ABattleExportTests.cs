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

/// <summary>TR4A — a recorded match exported for a trailer: the same file gives the same bytes, a ship flying straight
/// has its nose along its velocity after the documented axes, and no player's name leaves the recording.</summary>
public sealed class TR4ABattleExportTests : IDisposable
{
    private const string Version = "1.2.3";
    private const short Ship = 17, Sector = 3, Hull = 7;
    private static readonly Orientation Straight = Forward(1, 0, 0);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tr4a-" + Guid.NewGuid().ToString("N"));
    public TR4ABattleExportTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private static Orientation Forward(float x, float y, float z)
    {
        var o = new Orientation();
        o.Set(new Vector3(x, y, z), new Vector3(0, 1, 0));
        return o;
    }

    /// <summary>A core with one ship; the real ones are the players' own files and are not in this repository.</summary>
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
        return (StaticCore)constructor.Invoke(values);
    }

    // ── the recording ───────────────────────────────────────────────────────


    private static ServerShipUpdate Pose(float x) => ServerShipUpdate.FromValues(Ship,
        ShipControlState.ForwardButton, new ControlData(0f, 0f, 0f, 1f), 0u,
        new Vector3(x, 0, 0), Straight, new Vector3(100, 0, 0), [0f, 0f, 0f],
        1f, 1f, 0f, 1f, 1f, 0f, 0f);

    /// <summary>One second of a ship flying along +X, a status naming its hull and a "here is your ship" delivery.</summary>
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
        .. Enumerable.Range(0, 10).Select(i => new[] { new SetCluster { SectorId = Sector, Ship = Pose(1000 + 20 * i), Cookie = 1 }.Encode() }),
    ];

    private string Record(string name)
    {
        var deliveries = Deliveries(name);
        var raw = new MemoryStream();
        void Varint(long v) { for (; v >= 0x80; v >>= 7) raw.WriteByte((byte)(v | 0x80)); raw.WriteByte((byte)v); }
        foreach (var messages in deliveries)
        {
            Varint(200_000);
            Varint(messages.Sum(m => (long)m.Length));   // the record's size is its messages, without the packet CRC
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
            Messages = [.. deliveries.SelectMany(d => d).Select(m => Fmid(m)).Distinct()],
        }.Encode();
        SHA256.HashData(head.AsSpan(0, 504)).AsSpan(0, 8).CopyTo(head.AsSpan(504));
        string path = Path.Combine(_folder, "match.alrec");
        File.WriteAllBytes(path, [.. head, .. block]);
        return path;
    }

    private static ushort Fmid(byte[] message) => BinaryPrimitives.ReadUInt16LittleEndian(message.AsSpan(2));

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

    /// <summary>Same file, same bytes: an export is compared, quoted and checked into a report, so two runs of the
    /// same build over the same recording must agree byte for byte.</summary>
    [Fact]
    public void The_same_recording_exported_twice_gives_the_same_bytes()
    {
        string source = Record("Pilot");
        var first = Export(source, "one");
        var second = Export(source, "two");
        Assert.Equal((first.Frames, first.Samples, first.Lives), (second.Frames, second.Samples, second.Lives));
        Assert.True(first.Samples > 0, "the recording has samples");
        Assert.Equal(File.ReadAllBytes(first.BattleJson), File.ReadAllBytes(second.BattleJson));
        Assert.Equal(File.ReadAllBytes(first.ShipsFile), File.ReadAllBytes(second.ShipsFile));
        // The archive is a real .gz, not only our own framing.
        Assert.NotEmpty(Text(first.ShipsFile));
    }

    /// <summary>The documented axes, checked the way a Blender importer has to use them: the quaternion takes the
    /// model's local -Z (its nose) to the ship's forward, so a ship flying straight has its nose along its velocity.</summary>
    [Fact]
    public void A_ship_flying_straight_has_its_nose_along_its_velocity()
    {
        var result = Export(Record("Pilot"), "nose");
        var line = Assert.Single(Lines(result.ShipsFile));
        Assert.Equal("ship 17", line.GetProperty("name").GetString());
        Assert.Equal(0, line.GetProperty("life").GetInt32());
        Assert.Equal(Hull, line.GetProperty("hull").GetInt16());
        Assert.Equal("Scout", line.GetProperty("hullName").GetString());
        Assert.Equal("fig01", line.GetProperty("model").GetString());
        var samples = line.GetProperty("samples");
        Assert.True(samples.GetArrayLength() > 10);
        float lastX = float.MinValue;
        foreach (var sample in samples.EnumerateArray())
        {
            var (qw, qx, qy, qz) = (sample[5].GetSingle(), sample[6].GetSingle(), sample[7].GetSingle(), sample[8].GetSingle());
            var nose = Rotate(qw, qx, qy, qz, new Vector3(0, 0, -1));
            var velocity = new Vector3(sample[9].GetSingle(), sample[10].GetSingle(), sample[11].GetSingle());
            velocity = velocity / velocity.Length();
            Assert.True(nose * velocity > 0.999f, $"nose {nose} is not along the velocity {velocity}");
            Assert.True(sample[2].GetSingle() > lastX, "the ship moves along +X");
            lastX = sample[2].GetSingle();
        }
        Assert.Equal("end", line.GetProperty("ended").GetString());
    }

    /// <summary>A recording holds what real players typed; an export is a file people pass around.</summary>
    [Fact]
    public void No_players_name_reaches_the_export()
    {
        const string name = "Qzx Trailer Pilot";
        var result = Export(Record(name), "privacy");
        string all = File.ReadAllText(result.BattleJson) + Text(result.ShipsFile);
        Assert.DoesNotContain(name, all);
        Assert.DoesNotContain("Qzx", all);
        Assert.Single(Lines(result.ShipsFile));
    }

    /// <summary>TR4B — the exported frame is right-handed: the quaternion takes the model's local X, Y and Z to
    /// three vectors with X x Y = Z. A left-handed basis would give X x Y = -Z, and a Blender importer would mirror
    /// every ship.</summary>
    [Fact]
    public void The_exported_quaternion_turns_x_y_z_into_a_right_handed_frame()
    {
        var result = Export(Record("Pilot"), "handedness");
        var line = Assert.Single(Lines(result.ShipsFile));
        var sample = line.GetProperty("samples")[0];
        var (qw, qx, qy, qz) = (sample[5].GetSingle(), sample[6].GetSingle(), sample[7].GetSingle(), sample[8].GetSingle());
        var x = Rotate(qw, qx, qy, qz, new Vector3(1, 0, 0));
        var y = Rotate(qw, qx, qy, qz, new Vector3(0, 1, 0));
        var z = Rotate(qw, qx, qy, qz, new Vector3(0, 0, 1));
        var cross = Vector3.CrossProduct(x, y);
        Assert.True((cross - z).Length() < 1e-3f, $"X x Y = {cross} is not Z = {z}");
        // And the three are unit and orthogonal, as a rotation's columns must be.
        Assert.Equal(1f, x.Length(), 3);
        Assert.Equal(1f, y.Length(), 3);
        Assert.Equal(1f, z.Length(), 3);
        Assert.True(MathF.Abs(x * y) < 1e-3f && MathF.Abs(y * z) < 1e-3f && MathF.Abs(x * z) < 1e-3f);
        // The file says so too, so an importer needs no page.
        using var battle = JsonDocument.Parse(File.ReadAllText(result.BattleJson));
        Assert.StartsWith("right-handed", battle.RootElement.GetProperty("axes").GetProperty("handedness").GetString());
    }

    /// <summary>Rotation of a local vector by the exported quaternion, the way a Blender importer applies it.</summary>
    private static Vector3 Rotate(float w, float x, float y, float z, Vector3 v)
    {
        var q = new Vector3(x, y, z);
        var t = Vector3.CrossProduct(q, v) * 2f;
        return v + t * w + Vector3.CrossProduct(q, t);
    }
}
