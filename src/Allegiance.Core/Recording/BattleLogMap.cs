using System.Text.Json;
using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.Core.Recording;

/// <summary>SB1 — the first block of a battle log: what the match looked like at its first tick. Holds no player name,
/// no game name, no address.</summary>
public sealed class BattleLogMap
{
    public string StartedUtc = "", Map = "", Core = "", Server = "";
    /// <summary>Wire tick (<c>ServerShipUpdate.Time</c>) and server clock at match time zero.</summary>
    public uint FirstTick;
    public double ServerSeconds;
    public readonly List<Side> Sides = [];
    public readonly List<Sector> Sectors = [];
    public readonly List<Station> Stations = [];
    public readonly List<Rock> Rocks = [];
    public readonly List<Aleph> Alephs = [];

    public sealed record Side(short Id, string Name, short Race, string RaceName, float Red, float Green, float Blue);
    public sealed record Sector(short Id, string Name);
    public sealed record Station(short Id, short SectorId, short SideId, short Type, string Model, Vector3 Position,
        Vector3 Forward, Vector3 Up, float Radius, float Hull, float Shield);
    /// <summary>A rock turns by <paramref name="Rate"/> radians a second about its own <paramref name="Axis"/> from the
    /// attitude given, which holds at match time zero.</summary>
    public sealed record Rock(short Id, short SectorId, string Model, Vector3 Position, Vector3 Forward, Vector3 Up,
        Vector3 Axis, float Rate, float Radius, float Ore);
    /// <param name="Target">The map's own destination id: usually the aleph at the other end.</param>
    public sealed record Aleph(short Id, short SectorId, short Target, short TargetSector, Vector3 Position, float Radius);

    public byte[] ToJson()
    {
        using var bytes = new MemoryStream();
        using (var w = new Utf8JsonWriter(bytes))
        {
            w.WriteStartObject();
            w.WriteString("format", "allegiance-battle-log");
            w.WriteNumber("version", BattleLogFormat.Version);
            w.WriteString("startedUtc", StartedUtc);
            w.WriteString("map", Map);
            w.WriteString("core", Core);
            w.WriteString("server", Server);
            w.WriteNumber("firstTick", FirstTick);
            w.WriteNumber("serverSeconds", ServerSeconds);
            w.WriteStartArray("sides");
            foreach (var s in Sides)
            {
                w.WriteStartObject();
                w.WriteNumber("id", s.Id); w.WriteString("name", s.Name); w.WriteNumber("race", s.Race);
                w.WriteString("raceName", s.RaceName); Put(w, "colour", new(s.Red, s.Green, s.Blue));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("sectors");
            foreach (var s in Sectors)
            {
                w.WriteStartObject(); w.WriteNumber("id", s.Id); w.WriteString("name", s.Name); w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("stations");
            foreach (var s in Stations)
            {
                w.WriteStartObject();
                w.WriteNumber("id", s.Id); w.WriteNumber("sector", s.SectorId); w.WriteNumber("side", s.SideId);
                w.WriteNumber("type", s.Type); w.WriteString("model", s.Model);
                Put(w, "position", s.Position); Put(w, "forward", s.Forward); Put(w, "up", s.Up);
                w.WriteNumber("radius", s.Radius); w.WriteNumber("hull", s.Hull); w.WriteNumber("shield", s.Shield);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("asteroids");
            foreach (var r in Rocks)
            {
                w.WriteStartObject();
                w.WriteNumber("id", r.Id); w.WriteNumber("sector", r.SectorId); w.WriteString("model", r.Model);
                Put(w, "position", r.Position); Put(w, "forward", r.Forward); Put(w, "up", r.Up);
                Put(w, "axis", r.Axis); w.WriteNumber("rate", r.Rate); w.WriteNumber("radius", r.Radius);
                w.WriteNumber("ore", r.Ore);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("alephs");
            foreach (var a in Alephs)
            {
                w.WriteStartObject();
                w.WriteNumber("id", a.Id); w.WriteNumber("sector", a.SectorId); w.WriteNumber("target", a.Target);
                w.WriteNumber("targetSector", a.TargetSector);
                Put(w, "position", a.Position); w.WriteNumber("radius", a.Radius);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return bytes.ToArray();
    }

    public static BattleLogMap FromJson(ReadOnlyMemory<byte> json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var map = new BattleLogMap
        {
            StartedUtc = Text(root, "startedUtc"), Map = Text(root, "map"), Core = Text(root, "core"),
            Server = Text(root, "server"), FirstTick = root.GetProperty("firstTick").GetUInt32(),
            ServerSeconds = root.GetProperty("serverSeconds").GetDouble(),
        };
        foreach (var s in root.GetProperty("sides").EnumerateArray())
        {
            var colour = Vector(s, "colour");
            map.Sides.Add(new(Short(s, "id"), Text(s, "name"), Short(s, "race"), Text(s, "raceName"), colour.X, colour.Y, colour.Z));
        }
        foreach (var s in root.GetProperty("sectors").EnumerateArray()) map.Sectors.Add(new(Short(s, "id"), Text(s, "name")));
        foreach (var s in root.GetProperty("stations").EnumerateArray())
            map.Stations.Add(new(Short(s, "id"), Short(s, "sector"), Short(s, "side"), Short(s, "type"), Text(s, "model"),
                Vector(s, "position"), Vector(s, "forward"), Vector(s, "up"), Single(s, "radius"), Single(s, "hull"), Single(s, "shield")));
        foreach (var r in root.GetProperty("asteroids").EnumerateArray())
            map.Rocks.Add(new(Short(r, "id"), Short(r, "sector"), Text(r, "model"), Vector(r, "position"), Vector(r, "forward"),
                Vector(r, "up"), Vector(r, "axis"), Single(r, "rate"), Single(r, "radius"), Single(r, "ore")));
        foreach (var a in root.GetProperty("alephs").EnumerateArray())
            map.Alephs.Add(new(Short(a, "id"), Short(a, "sector"), Short(a, "target"), Short(a, "targetSector"), Vector(a, "position"), Single(a, "radius")));
        return map;
    }

    private static void Put(Utf8JsonWriter w, string name, Vector3 v)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(Finite(v.X)); w.WriteNumberValue(Finite(v.Y)); w.WriteNumberValue(Finite(v.Z));
        w.WriteEndArray();
    }

    private static float Finite(float value) => float.IsFinite(value) ? value : 0f;
    private static string Text(JsonElement e, string name) => e.GetProperty(name).GetString() ?? "";
    private static short Short(JsonElement e, string name) => e.GetProperty(name).GetInt16();
    private static float Single(JsonElement e, string name) => e.GetProperty(name).GetSingle();
    private static Vector3 Vector(JsonElement e, string name)
    {
        var a = e.GetProperty(name);
        return new(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle());
    }
}
