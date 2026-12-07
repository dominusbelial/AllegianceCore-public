using System.Collections;
using System.Reflection;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Server;

namespace RsDirectoryOracle;

/// <summary>
/// Scripted replay of the unchanged Allegiance.Server.DiscoveryLatch (sim-thread
/// discovered-object membership: per-recipient slots over per-object bitsets).
/// The type is internal, so it is driven by reflection and dumped from its
/// private storage; nothing in the production source changes.
/// </summary>
internal static class LatchOracle
{
    internal sealed record ObjectRow(byte Kind, short Id, string[] Words);
    internal sealed record SlotRow(uint Recipient, int Slot);
    internal sealed record State(int Count, long RemovalVersion, int ObjectCount,
        ObjectRow[] Objects, SlotRow[] Slots);
    internal sealed record Row(int Step, string Op, bool? Added, State State);

    public static int Run(string scriptPath)
    {
        JsonNode root = Program.Parse(scriptPath);
        Type type = typeof(DiscoveryResponder).Assembly.GetType("Allegiance.Server.DiscoveryLatch")!;
        object latch = Activator.CreateInstance(type, nonPublic: true)!;
        MethodInfo add = type.GetMethod("Add", Program.Private)!;
        MethodInfo removePeer = type.GetMethod("RemovePeer", Program.Private)!;
        MethodInfo removePeers = type.GetMethod("RemovePeers", Program.Private)!;
        MethodInfo clear = type.GetMethod("Clear", Program.Private)!;
        MethodInfo trim = type.GetMethod("TrimExcessIfWorthwhile", Program.Private)!;
        Type entry = add.GetParameters()[0].ParameterType;

        var rows = new List<Row>();
        int step = 0;
        foreach (JsonNode? node in root["actions"]!.AsArray())
        {
            JsonNode action = node!;
            string op = action["op"]!.GetValue<string>();
            bool? added = null;
            switch (op)
            {
                case "add":
                    added = (bool)add.Invoke(latch, [Activator.CreateInstance(entry,
                        new ConnectionId(action["recipient"]!.GetValue<uint>()),
                        (byte)action["kind"]!.GetValue<int>(), (short)action["id"]!.GetValue<int>())])!;
                    break;
                case "removePeer":
                    removePeer.Invoke(latch, [new ConnectionId(action["recipient"]!.GetValue<uint>())]);
                    break;
                case "removePeers":
                    removePeers.Invoke(latch, [new HashSet<ConnectionId>(
                        action["recipients"]!.AsArray().Select(r => new ConnectionId(r!.GetValue<uint>())))]);
                    break;
                case "clear": clear.Invoke(latch, []); break;
                case "trim": trim.Invoke(latch, []); break;
                default: throw new InvalidDataException($"unknown op {op}");
            }
            rows.Add(new Row(step++, op, added, Snapshot(latch, type)));
        }
        Console.WriteLine(Program.Print(rows));
        return 0;
    }

    private static T Read<T>(object latch, string name) =>
        (T)latch.GetType().GetProperty(name, Program.Private)!.GetValue(latch)!;

    private static State Snapshot(object latch, Type type)
    {
        var objects = new List<ObjectRow>();
        foreach (DictionaryEntry item in (IDictionary)type.GetField("_objects", Program.Private)!.GetValue(latch)!)
        {
            object key = item.Key;
            FieldInfo kind = key.GetType().GetField("Item1")!,
                id = key.GetType().GetField("Item2")!;
            var words = (ulong[])item.Value!;
            objects.Add(new ObjectRow((byte)kind.GetValue(key)!, (short)id.GetValue(key)!,
                [.. words.Select(w => w.ToString("x16"))]));
        }
        var slots = new List<SlotRow>();
        foreach (DictionaryEntry item in (IDictionary)type.GetField("_slots", Program.Private)!.GetValue(latch)!)
            slots.Add(new SlotRow(((ConnectionId)item.Key!).Value, (int)item.Value!));
        objects.Sort((a, b) => a.Kind != b.Kind ? a.Kind - b.Kind : a.Id - b.Id);
        slots.Sort((a, b) => a.Recipient.CompareTo(b.Recipient));
        return new State(Read<int>(latch, "Count"), Read<long>(latch, "RemovalVersion"),
            Read<int>(latch, "ObjectCount"), [.. objects], [.. slots]);
    }
}
