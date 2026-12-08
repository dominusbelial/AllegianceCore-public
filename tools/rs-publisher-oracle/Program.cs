using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Transport;

namespace RsPublisherOracle;

/// <summary>
/// RS-H60 publisher differential driver (C# arm). Runs a scripted tape
/// against the production <c>BroadcastPublisher</c> (reached through
/// reflection, exactly like the other rs-*-oracles) and prints the canonical
/// offer/completion trace that <c>check.py</c> compares against the Rust
/// arm's trace (<c>tools/rs-publisher-oracle/main.rs</c>).
///
/// The builder lifecycle ops (begin/queue/complete/abort) emulate the Server
/// side of <c>BeginBroadcastSnapshot</c>/<c>CompleteBroadcastSnapshot</c>
/// (<c>Server.BroadcastSnapshot.cs:143-183</c>) around the real publisher:
/// the open-snapshot flag and the per-snapshot encoded-event memo live here,
/// because the oracle must not boot a full Server.
///
/// Identity rules (shared with the Rust arm): frozen and shared-event packets
/// are identified by the queue op that created them (stable across cycles);
/// pooled leases by the observed buffer identity (the private <c>_buffer</c>
/// array reference). Ordinals number first observation in trace order.
/// </summary>
internal static class Program
{
    internal const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private static readonly Assembly ServerAssembly = typeof(Allegiance.Server.Server).Assembly;
    internal static readonly Type PublisherType = ServerAssembly.GetType("Allegiance.Server.BroadcastPublisher")!;
    internal static readonly Type SnapshotType = ServerAssembly.GetType("Allegiance.Server.BroadcastSnapshot")!;
    internal static readonly Type DeliveryType = ServerAssembly.GetType("Allegiance.Server.BroadcastDelivery")!;
    internal static readonly Type PacketType = ServerAssembly.GetType("Allegiance.Server.BroadcastPacket")!;
    internal static readonly Type PooledType = ServerAssembly.GetType("Allegiance.Server.PooledPosePacket")!;
    internal static readonly Type CategoryType = ServerAssembly.GetType("Allegiance.Server.BroadcastCategory")!;

    // ---- tape state --------------------------------------------------------
    private static readonly List<string> Trace = new();
    private static readonly ConcurrentQueue<PendingOffer> SinkEvents = new();
    private static object _publisher;
    private static MethodInfo _rent, _submit, _flush, _dispose;
    private static FieldInfo _beforeEncode, _pending;
    private static readonly Dictionary<string, FieldInfo> Counters = new();

    private static object _building;          // the open BroadcastSnapshot
    private static bool _buildingOpen;         // _buildingBroadcastSnapshot != null
    private static readonly Dictionary<string, object> SharedMemo = new(); // _encodedEventPackets
    private static readonly Dictionary<long, object> FrozenByOp = new();   // op -> BroadcastPacket
    private static readonly Dictionary<object, long> ObjectToOp = new();   // packet -> op (reference keys)
    private static long _opIndex;
    private static int _step;

    // sink schedule + rendezvous
    private static HashSet<long> _blockOffers = new();
    private static HashSet<long> _failOffers = new();
    private static long _offers;
    private static ManualResetEventSlim _blockedSignal = new(false);
    private static ManualResetEventSlim _releaseEvent = new(false);
    private static ManualResetEventSlim _stallBlocked = new(false);
    private static ManualResetEventSlim _stallRelease = new(false);
    private static bool _stalled;
    private static readonly Dictionary<object, int> LeaseOrdinals = new(); // array identity -> ordinal

    private sealed record PendingOffer(long Peer, int Key, bool Guaranteed, int Category,
        object Identity, string Hex, object Packet);

    private static int Main(string[] args)
    {
        // The booted C# server writes megabytes of [boot]/[join] console
        // lines; only the tool's own dump may reach stdout (the RS-H53
        // pattern). Errors still go to stderr.
        var stdout = Console.Out;
        if (Environment.GetEnvironmentVariable("RS_PUBLISHER_TRACE") != "1")
            Console.SetOut(TextWriter.Null);
        try
        {
            return Dispatch(args, stdout);
        }
        finally
        {
            Console.SetOut(stdout);
        }
    }

    private static int Dispatch(string[] args, TextWriter stdout)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: rs-publisher-oracle diff <script.json>");
            return 2;
        }
        if (args[0] == "diff")
        {
            return Diff(args[1], stdout);
        }
        if (args[0] == "frame")
        {
            return Live.Frame(args[1..], stdout);
        }
        if (args[0] == "live-server")
        {
            return Live.Server(args[1], stdout);
        }
        if (args[0] == "client")
        {
            return Live.ClientMode(args[1], stdout);
        }
        if (args[0] == "bench")
        {
            return Bench.Run(args[1..], stdout);
        }
        Console.Error.WriteLine($"unknown mode {args[0]}");
        return 2;
    }

    private static int Diff(string path, TextWriter stdout)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        _blockOffers = Numbers(root, "sink_block_offers");
        _failOffers = Numbers(root, "sink_fail_offers");
        var index = root.GetProperty("pending_stream_index").GetBoolean();

        // The production publisher: memory sink, four workers, optional index.
        var actionType = typeof(Action<,>).MakeGenericType(DeliveryType, typeof(ReadOnlyMemory<byte>));
        var handlerMethod = typeof(Program).GetMethod(nameof(SinkHandler), BindingFlags.Static | BindingFlags.NonPublic)!;
        var paramDelivery = Expression.Parameter(DeliveryType, "d");
        var paramMemory = Expression.Parameter(typeof(ReadOnlyMemory<byte>), "m");
        var body = Expression.Call(handlerMethod, Expression.Convert(paramDelivery, typeof(object)), paramMemory);
        var sink = Expression.Lambda(actionType, body, paramDelivery, paramMemory).Compile();
        var ctor = PublisherType.GetConstructors(F).Single(c => c.GetParameters().Length == 4
            && c.GetParameters()[0].ParameterType == actionType);
        _publisher = ctor.Invoke(new object[] { sink, 4, true, index });
        _rent = PublisherType.GetMethod("Rent", F)!;
        _submit = PublisherType.GetMethod("Submit", F)!;
        _flush = PublisherType.GetMethod("Flush", F)!;
        _dispose = PublisherType.GetMethod("Dispose", F)!;
        _beforeEncode = PublisherType.GetField("BeforeEncode", F)!;
        _pending = PublisherType.GetField("_pending", F)!;
        foreach (var name in new[] { "CoalescedSnapshots", "DroppedStreamFrames", "PublishedSnapshots",
                                     "SnapshotContainersCreated", "EncodeFailures" })
            Counters[name] = PublisherType.GetField(name, F)!;

        var steps = root.GetProperty("steps").EnumerateArray().ToList();
        for (var i = 0; i < steps.Count; i++)
        {
            _step = i;
            Op(steps[i]);
        }
        foreach (var line in Trace)
            stdout.WriteLine(line);
        return 0;
    }

    private static HashSet<long> Numbers(JsonElement root, string name) => root.TryGetProperty(name, out var value)
        ? value.EnumerateArray().Select(v => v.GetInt64()).ToHashSet()
        : new HashSet<long>();

    // ---- ops ---------------------------------------------------------------
    private static void Op(JsonElement step)
    {
        var op = step.GetProperty("op").GetString()!;
        switch (op)
        {
            case "arm_stall":
                _stalled = false;
                _stallBlocked.Reset();
                _stallRelease.Reset();
                _blockedSignal.Reset();
                _releaseEvent.Reset();
                _beforeEncode.SetValue(_publisher, new Action(() =>
                {
                    if (!_stalled)
                    {
                        _stalled = true;
                        _stallBlocked.Set();
                        _stallRelease.Wait();
                    }
                }));
                break;
            case "wait_stall_blocked":
                if (!_stallBlocked.Wait(5000))
                    throw new TimeoutException("the publisher never reached its stall");
                break;
            case "stall_release":
                _stallRelease.Set();
                break;
            case "begin":
                Begin(step.GetProperty("tick").GetInt64());
                break;
            case "queue":
                Queue(step);
                break;
            case "queue_lease":
                QueueLease(step);
                break;
            case "shared_event":
                SharedEvent(step);
                break;
            case "after_publish":
                AddAfterPublish(new Action(() => SinkEvents.Enqueue(new PendingOffer(-1, 0, false, 0,
                    null, "marker:" + step.GetProperty("marker").GetString(), null))));
                break;
            case "after_publish_panic":
                AddAfterPublish(new Action(() => throw new InvalidOperationException("contained action failure")));
                break;
            case "complete":
                Complete();
                break;
            case "abort":
                // The aborted builder: the container and its leases stay
                // checked out and the open flag stays set (C# leaks the same
                // way; Server.BroadcastSnapshot.cs:145).
                _building = null;
                break;
            case "flush":
                _flush.Invoke(_publisher, null);
                Drain();
                break;
            case "counters":
                Drain();
                Trace.Add(CountersLine());
                break;
            case "wait_sink_blocked":
                if (!_blockedSignal.Wait(5000))
                    throw new TimeoutException("the sink never reached its blocked offer");
                break;
            case "sink_release":
                _releaseEvent.Set();
                break;
            case "pending_tick":
                Drain();
                Trace.Add($"pending_tick step={_step} tick={PendingTick()}");
                break;
            case "free_leases":
                Drain();
                Trace.Add(FreeLeases());
                break;
            case "shutdown":
                _dispose.Invoke(_publisher, null);
                Drain();
                Trace.Add(CountersLine());
                break;
            default:
                throw new InvalidOperationException($"unknown op {op}");
        }
    }

    private static void Begin(long tick)
    {
        if (_buildingOpen)
        {
            // BeginBroadcastSnapshot's refusal (Server.BroadcastSnapshot.cs:145).
            Trace.Add($"begin_refused step={_step} message=Snapshot already being built");
            return;
        }
        _building = _rent.Invoke(_publisher, new object[] { tick });
        _buildingOpen = true;
        SharedMemo.Clear();
        OpIndex();
    }

    private static long OpIndex() => _opIndex++;

    private static void Queue(JsonElement step)
    {
        var op = OpIndex();
        var bytes = Unhex(step.GetProperty("bytes").GetString()!);
        if (!FrozenByOp.TryGetValue(op, out var packet))
            FrozenByOp[op] = packet = CreatePacket(bytes);
        ObjectToOp[packet] = op;
        AddDelivery(step, packet);
    }

    private static void QueueLease(JsonElement step)
    {
        var op = OpIndex();
        var capacity = step.GetProperty("capacity").GetInt32();
        var rent = PooledType.GetMethod("Rent", F)!;
        var packet = rent.Invoke(null, new object[] { capacity })!;
        var buffer = (byte[])PooledType.GetField("_buffer", F)!.GetValue(packet)!;
        var message = Unhex(step.GetProperty("bytes").GetString()!);
        Array.Clear(buffer, 0, buffer.Length);
        message.CopyTo(buffer, 0);
        var messageLength = step.TryGetProperty("message_len", out var declared)
            ? declared.GetInt32()
            : message.Length;
        PooledType.GetMethod("Seal", F)!.Invoke(packet, new object[] { messageLength });
        ObjectToOp[packet] = op;
        AddDelivery(step, packet);
    }

    private static void SharedEvent(JsonElement step)
    {
        var op = OpIndex();
        var name = step.GetProperty("event").GetString()!;
        // _encodedEventPackets memoizes by byte-array reference within the
        // open snapshot; the driver clones the bytes per snapshot, so the same
        // event name shares one packet within a snapshot and a fresh one
        // across snapshots (Server.BroadcastSnapshot.cs:222-236).
        if (!SharedMemo.TryGetValue(name, out var packet))
        {
            packet = CreatePacket(Unhex(step.GetProperty("bytes").GetString()!));
            SharedMemo[name] = packet;
        }
        ObjectToOp[packet] = op;
        AddDelivery(step, packet);
    }

    private static object CreatePacket(byte[] bytes) =>
        Activator.CreateInstance(PacketType, F, null, new object[] { bytes }, null)!;

    private static void AddDelivery(JsonElement step, object packet)
    {
        var peer = new ConnectionId((uint)step.GetProperty("peer").GetInt64());
        var key = step.GetProperty("key").GetInt32();
        var guaranteed = step.GetProperty("guaranteed").GetBoolean();
        var category = Enum.ToObject(CategoryType, step.GetProperty("category").GetInt32());
        var delivery = Activator.CreateInstance(DeliveryType, F, null,
            new object[] { peer, packet, key, guaranteed, category, 0 }, null)!;
        var deliveries = (System.Collections.IList)SnapshotType.GetField("Deliveries", F)!.GetValue(_building)!;
        deliveries.Add(delivery);
    }

    private static void AddAfterPublish(Action action) =>
        ((System.Collections.IList)SnapshotType.GetField("AfterPublish", F)!.GetValue(_building)!).Add(action);

    private static void Complete()
    {
        _submit.Invoke(_publisher, new object[] { _building });
        _building = null;
        _buildingOpen = false;
        SharedMemo.Clear();
    }

    private static string PendingTick()
    {
        var pending = _pending.GetValue(_publisher);
        return pending is null ? "-" : SnapshotType.GetField("Tick", F)!.GetValue(pending).ToString()!;
    }

    private static string CountersLine()
    {
        Drain();
        var builder = new StringBuilder($"counters step={_step}");
        foreach (var (name, field) in Counters)
            builder.Append(' ').Append(name switch
            {
                "CoalescedSnapshots" => "coalesced",
                "DroppedStreamFrames" => "dropped",
                "PublishedSnapshots" => "published",
                "SnapshotContainersCreated" => "containers",
                _ => "failures",
            }).Append('=').Append(field.GetValue(_publisher));
        return builder.ToString();
    }

    private static string FreeLeases()
    {
        // PooledPosePacket.Pools: the private static bucket stacks.
        var pools = (Array)PooledType.GetField("Pools", F)!.GetValue(null)!;
        var parts = new List<string>();
        for (var i = 0; i < pools.Length; i++)
        {
            var items = (System.Collections.ICollection)pools.GetValue(i)!.GetType()
                .GetField("_items", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pools.GetValue(i))!;
            if (items.Count > 0)
                parts.Add($"bucket={i} count={items.Count}");
        }
        return $"free_leases step={_step} {(parts.Count == 0 ? "none" : string.Join(' ', parts))}";
    }

    // ---- sink ---------------------------------------------------------------
    private static void SinkHandler(object delivery, ReadOnlyMemory<byte> memory)
    {
        var ordinal = Interlocked.Increment(ref _offers);
        if (_blockOffers.Contains(ordinal))
        {
            _blockedSignal.Set();
            _releaseEvent.Wait();
        }
        if (_failOffers.Contains(ordinal))
            throw new InvalidOperationException("injected send failure");

        var peer = DeliveryType.GetProperty("Peer")!.GetValue(delivery) is ConnectionId id ? id.Value : 0u;
        var key = (int)DeliveryType.GetProperty("Key")!.GetValue(delivery)!;
        var guaranteed = (bool)DeliveryType.GetProperty("Guaranteed")!.GetValue(delivery)!;
        var category = (byte)Convert.ToByte(DeliveryType.GetProperty("Category")!.GetValue(delivery));
        var packet = DeliveryType.GetProperty("Packet")!.GetValue(delivery)!;
        // Buffer identity only exists for pooled leases; frozen packets own
        // their bytes and print "-" (the Rust arm agrees).
        var identity = packet.GetType() == PooledType
            ? PooledType.GetField("_buffer", F)!.GetValue(packet)
            : null;
        SinkEvents.Enqueue(new PendingOffer(peer, key, guaranteed, category, identity,
            Convert.ToHexString(memory.Span).ToLowerInvariant(), packet));
    }

    private static readonly Dictionary<long, int> OpOrdinals = new();

    private static void Drain()
    {
        while (SinkEvents.TryDequeue(out var pending))
        {
            if (pending.Packet is null)
            {
                // an after-publish marker
                Trace.Add($"after_publish step={_step} marker={pending.Hex["marker:".Length..]}");
                continue;
            }
            var op = ObjectToOp.TryGetValue(pending.Packet, out var mapped) ? mapped : -1;
            var opOrdinal = op < 0
                ? 0
                : OpOrdinals.TryGetValue(op, out var seen) ? seen : (OpOrdinals[op] = OpOrdinals.Count + 1);
            var lease = pending.Identity is null
                ? "-"
                : LeaseOrdinals.TryGetValue(pending.Identity, out var ordinal)
                    ? ordinal.ToString()
                    : (LeaseOrdinals[pending.Identity] = LeaseOrdinals.Count + 1).ToString();
            Trace.Add($"offer step={_step} peer={pending.Peer} key={pending.Key} " +
                      $"guaranteed={pending.Guaranteed.ToString().ToLowerInvariant()} category={pending.Category} " +
                      $"op={opOrdinal} lease={lease} bytes={pending.Hex}");
        }
    }

    private static byte[] Unhex(string text)
    {
        var bytes = new byte[text.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = Convert.ToByte(text.Substring(2 * i, 2), 16);
        return bytes;
    }
}