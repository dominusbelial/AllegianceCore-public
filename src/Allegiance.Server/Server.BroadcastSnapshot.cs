using System.Diagnostics;
using Allegiance.Core.Collision;
using Allegiance.Core.Profiling;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

public sealed partial class Server
{
    internal bool _broadcastSnapshotEnabled;
    internal bool _broadcastEncodeOnceEnabled;
    internal readonly ShipUpdateEncodingCounters ShipEncodingCounters = new();
    // Keys never leave the projection thread/workers. Clear when the tick seals;
    // the publisher owns only detached records and their shared byte buffers.
    private readonly Dictionary<(Ship Ship, uint Time), HeavyShipUpdateEntry> _sharedHeavy = new();
    private readonly Dictionary<Ship, LightShipUpdateEntry> _sharedLight = new();
    private readonly Dictionary<byte[], BroadcastPacket> _encodedEventPackets = new();
    internal BroadcastPublisher? TestPublisher => _broadcastPublisher;
    private BroadcastPublisher? _broadcastPublisher;
    private BroadcastSnapshot? _buildingBroadcastSnapshot;
    private readonly object _snapshotCaptureGate = new(); // P603 sector workers may project concurrently
    private long _snapshotBuildStart, _snapshotAllocStart;
    internal long SnapshotBuildTimestampTicks, SnapshotBuildAllocatedBytes, SnapshotsBuilt;

    internal static bool ResolveSnapshotFlag(bool configured, string? environment) => environment?.Trim().ToLowerInvariant() switch
    {
        null or "" => configured,
        "1" or "true" => true,
        "0" or "false" => false,
        _ => throw new InvalidDataException("ALLEGIANCE_BROADCAST_SNAPSHOT must be 0/1 or false/true"),
    };

    internal static bool ResolveEncodeOnceFlag(bool configured, string? environment, bool snapshot)
    {
        bool enabled = environment?.Trim().ToLowerInvariant() switch
        {
            // Default-on (2026-10-27): with the snapshot turned off, the config
            // value quietly follows it; only an explicit env "1" is an error.
            null or "" => configured && snapshot,
            "1" or "true" => true,
            "0" or "false" => false,
            _ => throw new InvalidDataException("ALLEGIANCE_BROADCAST_ENCODE_ONCE must be 0/1 or false/true"),
        };
        if (enabled && !snapshot)
            throw new InvalidDataException("broadcast.encodeOnce requires broadcast.immutableSnapshot");
        return enabled;
    }

    internal static bool ResolvePendingStreamIndexFlag(bool configured, string? environment)
        => environment?.Trim().ToLowerInvariant() switch
        {
            null or "" => configured,
            "1" or "true" => true,
            "0" or "false" => false,
            _ => throw new InvalidDataException("ALLEGIANCE_BROADCAST_PENDING_STREAM_INDEX must be 0/1 or false/true"),
        };

    private bool _broadcastPendingStreamIndex;

    private void ResolveBroadcastSnapshot()
    {
        _broadcastInterestTiersEnabled = ResolveInterestTiersFlag(_config.Broadcast?.InterestTiers ?? false,
            Environment.GetEnvironmentVariable("ALLEGIANCE_BROADCAST_TIERS"));
        _broadcastSnapshotEnabled = ResolveSnapshotFlag(_config.Broadcast?.ImmutableSnapshot ?? true,
            Environment.GetEnvironmentVariable("ALLEGIANCE_BROADCAST_SNAPSHOT")) || _broadcastInterestTiersEnabled;
        _broadcastEncodeOnceEnabled = ResolveEncodeOnceFlag(_config.Broadcast?.EncodeOnce ?? true,
            Environment.GetEnvironmentVariable("ALLEGIANCE_BROADCAST_ENCODE_ONCE"), _broadcastSnapshotEnabled) || _broadcastInterestTiersEnabled;
        _broadcastPendingStreamIndex = ResolvePendingStreamIndexFlag(_config.Broadcast?.PendingStreamIndex ?? false,
            Environment.GetEnvironmentVariable("ALLEGIANCE_BROADCAST_PENDING_STREAM_INDEX"));
        Console.WriteLine($"[boot] broadcast.pendingStreamIndex = {_broadcastPendingStreamIndex}");
        Console.WriteLine($"[boot] broadcast.interestTiers = {_broadcastInterestTiersEnabled}");
        Console.WriteLine($"[boot] broadcast.immutableSnapshot = {_broadcastSnapshotEnabled}");
        Console.WriteLine($"[boot] broadcast.encodeOnce = {_broadcastEncodeOnceEnabled}");
    }

    private void StartBroadcastPublisher()
    {
        if (!_broadcastSnapshotEnabled) return;
        _broadcastPublisher = new BroadcastPublisher((delivery, bytes) =>
            PublishMemory(delivery, bytes), _broadcastMaxParallelism, true, _broadcastPendingStreamIndex)
        {
            OnError = e => Console.Error.WriteLine($"[broadcast-publish] {e}"),
        };
    }

    private BroadcastMessage Message(IFedMessage message) => new(message, _broadcastSnapshotEnabled);
    private BroadcastPacket PackBroadcast(BroadcastMessage message) => PackBroadcast(new[] { message });
    private BroadcastPacket PackBroadcast(byte[] encodedMessage)
        => PackBroadcast(new BroadcastMessage(encodedMessage));
    private BroadcastPacket PackBroadcast(ReadOnlySpan<BroadcastMessage> messages)
    {
        var packet = new BroadcastPacket(messages.ToArray());
        return _broadcastSnapshotEnabled ? packet : new BroadcastPacket(packet.Encode());
    }

    private BroadcastPacket PackOwnPose(Ship ship, uint tick, bool mining)
    {
        int extra = mining ? ShipControlState.MiningMask : 0;
        if (!_broadcastEncodeOnceEnabled || _buildingBroadcastSnapshot is null)
            return PackBroadcast(Message(new SingleShipUpdate { OidTarget = ship.Id, BIsRipcording = ship.IsRipcordActive,
                Ship = CaptureShipUpdate(ship.Id, ship, tick, extra, carryEndurance: true) }));
        var packet = PooledPosePacket.Rent(SingleShipUpdate.FixedSize + FedPacket.CrcWidth);
        var bytes = packet.Buffer;
        bytes.Slice(0, SingleShipUpdate.FixedSize).Clear();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes, SingleShipUpdate.FixedSize);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(2), SingleShipUpdate.Fmid);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bytes.Slice(6), ship.Id);
        ServerShipUpdate.WriteModel(bytes.Slice(8), ship.Id, ship, tick, extra, carryEndurance: true);
        // SINGLE_SHIP_UPDATE.bIsRipcording (FedSrv/fsship.cpp:542,807).
        bytes[SingleShipUpdate.FixedSize - 1] = ship.IsRipcordActive ? (byte)1 : (byte)0;
        Interlocked.Increment(ref ShipEncodingCounters.SingleRecords);
        packet.Seal(SingleShipUpdate.FixedSize);
        return packet;
    }

    private ServerShipUpdate CaptureShipUpdate(short id, Ship ship, uint tick,
        int extraStateBits = 0, bool carryEndurance = false)
        => _broadcastSnapshotEnabled
            ? ServerShipUpdate.CaptureModel(id, ship, tick, extraStateBits, carryEndurance, ShipEncodingCounters)
            : ServerShipUpdate.FromModel(id, ship, tick, extraStateBits, carryEndurance);

    private HeavyShipUpdateEntry CaptureHeavyUpdate(uint tick, Vector3 position, Ship ship, uint time)
    {
        if (!_broadcastSnapshotEnabled) return HeavyShipUpdateEntry.From(tick, position, ship, time);
        if (!_broadcastEncodeOnceEnabled || _buildingBroadcastSnapshot is null)
            return HeavyShipUpdateEntry.Capture(tick, position, ship, time, ShipEncodingCounters);
        lock (_snapshotCaptureGate)
        {
            if (!_sharedHeavy.TryGetValue((ship, time), out var shared))
            {
                shared = HeavyShipUpdateEntry.Capture(time, ship.Position, ship, time, ShipEncodingCounters);
                _sharedHeavy.Add((ship, time), shared);
            }
            return shared.RelativeTo(tick, position);
        }
    }

    private LightShipUpdateEntry CaptureLightUpdate(Ship ship)
    {
        lock (_snapshotCaptureGate)
        {
            bool share = _broadcastEncodeOnceEnabled && _buildingBroadcastSnapshot is not null;
            if (share && _sharedLight.TryGetValue(ship, out var shared)) return shared;
            var entry = LightShipUpdateEntry.From(ship.Id, ship.StateM, ship.Controls);
            Interlocked.Increment(ref ShipEncodingCounters.LightRecords);
            if (share) _sharedLight.Add(ship, entry = entry.EncodeOnce());
            return entry;
        }
    }

    internal void BeginBroadcastSnapshot()
    {
        BeginGunfireTick();
        if (!_broadcastSnapshotEnabled || _broadcastPublisher is null) return;
        if (_buildingBroadcastSnapshot is not null) throw new InvalidOperationException("Snapshot already being built");
        _sharedHeavy.Clear();
        _sharedLight.Clear();
        _encodedEventPackets.Clear();
        _buildingBroadcastSnapshot = _broadcastPublisher.Rent(TickIndex);
    }

    private void StartBroadcastProjectionMeasurement()
    {
        if (_broadcastPublisher is null || _snapshotBuildStart != 0) return;
        _snapshotBuildStart = Stopwatch.GetTimestamp();
        _snapshotAllocStart = GC.GetAllocatedBytesForCurrentThread();
    }

    internal void CompleteBroadcastSnapshot()
    {
        _collisionRoster = null;
        CompleteGunfireTick();
        if (_buildingBroadcastSnapshot is not { } snapshot) return;
        using (TickProfiler.Enter("broadcast.snapshotPublish"))
        {
            // RS-H04 — hash every packet this snapshot offers to each recipient BEFORE
            // it is published, so the digest is built on the sim thread from the build
            // order and no publisher worker can race it.
            HashOffers(snapshot, (uint)TickIndex);
            _buildingBroadcastSnapshot = null;
            _sharedHeavy.Clear();
            _sharedLight.Clear();
            _encodedEventPackets.Clear();
            _broadcastPublisher!.Submit(snapshot);
        }
        if (_snapshotBuildStart != 0)
        {
            SnapshotBuildTimestampTicks += Stopwatch.GetTimestamp() - _snapshotBuildStart;
            SnapshotBuildAllocatedBytes += GC.GetAllocatedBytesForCurrentThread() - _snapshotAllocStart;
            _snapshotBuildStart = 0;
        }
        SnapshotsBuilt++;
    }

    private void EmitBroadcastSnapshotMetrics()
    {
        if (_broadcastPublisher is not { } publisher) return;
        long published = Interlocked.Read(ref publisher.PublishedSnapshots);
        Console.WriteLine(FormattableString.Invariant($"[broadcast-snapshot] built={SnapshotsBuilt} buildMeanMs={SnapshotBuildTimestampTicks * 1000d / Stopwatch.Frequency / Math.Max(1, SnapshotsBuilt):0.###} buildBytesPerTick={SnapshotBuildAllocatedBytes / Math.Max(1, SnapshotsBuilt)} publishMeanMs={Interlocked.Read(ref publisher.PublishTimestampTicks) * 1000d / Stopwatch.Frequency / Math.Max(1, published):0.###} published={published} coalesced={Interlocked.Read(ref publisher.CoalescedSnapshots)} droppedStreams={Interlocked.Read(ref publisher.DroppedStreamFrames)} failures={Interlocked.Read(ref publisher.EncodeFailures)} containers={Interlocked.Read(ref publisher.SnapshotContainersCreated)} heavyEncodes={Interlocked.Read(ref ShipEncodingCounters.HeavyRecords)} singleEncodes={Interlocked.Read(ref ShipEncodingCounters.SingleRecords)} lightEncodes={Interlocked.Read(ref ShipEncodingCounters.LightRecords)} relativePositions={Interlocked.Read(ref ShipEncodingCounters.RelativePositions)} publishAllocatedBytes={Interlocked.Read(ref publisher.PublishAllocatedBytes)}"));
    }

    internal void FlushBroadcastSnapshots()
    {
        _tickHashes?.PublisherFlush();
        _broadcastPublisher?.Flush();
    }

    /// <summary>Run <paramref name="action"/> once everything already queued for
    /// the wire has been handed to the transport: after the snapshot being built
    /// is published when one is open, otherwise after draining the publisher.
    /// LOGOFF uses it so its close-after-flush cannot overtake its own echo.</summary>
    private void AfterQueuedSends(Action action)
    {
        if (_buildingBroadcastSnapshot is { } snapshot)
        {
            lock (_snapshotCaptureGate) snapshot.AfterPublish.Add(action);
            return;
        }
        FlushBroadcastSnapshots();
        action();
    }

    private void SendPeer(ConnectionId peer, BroadcastPacket packet, BroadcastCategory category = BroadcastCategory.Other)
    {
        if (HasPendingGunfire(peer) && packet.HasGunfireBoundary())
            SendGunfireBuilder(peer, _gunfireBuilders[peer]);
        QueueBroadcast(peer, packet, 0, true, category);
    }
    private void SendPeerCoalescing(ConnectionId peer, BroadcastPacket packet, int key, bool guaranteed = false,
        BroadcastCategory category = BroadcastCategory.Other, int splitBytes = 0)
        => QueueBroadcast(peer, packet, key, guaranteed, category, splitBytes);

    // An event already owns immutable encoded bytes. Its N recipients can share
    // one wrapper within the open snapshot, preserving delivery order and lanes.
    private void QueueEncodedEvent(ConnectionId peer, byte[] bytes, int key, bool guaranteed,
        BroadcastCategory category = BroadcastCategory.Other)
    {
        if (!TestLegacySurgeProjection && _buildingBroadcastSnapshot is { } snapshot)
        {
            lock (_snapshotCaptureGate)
            {
                if (!_encodedEventPackets.TryGetValue(bytes, out var packet))
                    _encodedEventPackets.Add(bytes, packet = new BroadcastPacket(bytes));
                snapshot.Deliveries.Add(new(peer, packet, key, guaranteed, category));
            }
            return;
        }
        QueueBroadcast(peer, new BroadcastPacket(bytes), key, guaranteed, category);
    }

    private void QueueBroadcast(ConnectionId peer, BroadcastPacket packet, int key, bool guaranteed,
        BroadcastCategory category = BroadcastCategory.Other, int splitBytes = 0)
    {
        if (_shutdown)
        {
            packet.Release();
            return;
        }
        if (_buildingBroadcastSnapshot is { } snapshot)
        {
            lock (_snapshotCaptureGate) snapshot.Deliveries.Add(new(peer, packet, key, guaranteed, category, splitBytes));
            return;
        }
        // Direct test/admin calls outside a sim tick cannot overtake the last
        // queued tick. Production per-tick broadcasts always use the snapshot.
        FlushBroadcastSnapshots();
        PublishBytes(peer, packet.Encode(), key, guaranteed, category, splitBytes);
    }

    private void PublishMemory(BroadcastDelivery delivery, ReadOnlyMemory<byte> memory)
        => PublishMemory(delivery.Peer, memory, delivery.Key, delivery.Guaranteed, delivery.Category, delivery.SplitBytes);

    // Compatibility shape for the P869 shutdown seam (and tools that reflect the
    // old four-argument sink); the delivery form above is the production call.
    private void PublishMemory(ConnectionId peer, ReadOnlyMemory<byte> memory, int key, bool guaranteed)
        => PublishMemory(peer, memory, key, guaranteed, BroadcastCategory.Other, 0);

    private void PublishMemory(ConnectionId peer, ReadOnlyMemory<byte> memory, int key, bool guaranteed,
        BroadcastCategory category, int splitBytes = 0)
    {
        if (_shutdown) return;
        // Capture hooks retain arrays, so give them an owned copy. Production
        // encoding and transport consume only the valid span of the lease.
        if (_captureStream is not null || _testSendCapture is not null
            || TestPublicationCapture is not null || _testSendCoalescingCapture is not null)
        {
            PublishBytes(peer, memory.ToArray(), key, guaranteed, category, splitBytes);
            return;
        }
        TestPublicationSizeCapture?.Invoke(peer, memory.Length, key, guaranteed);
        Interlocked.Add(ref _egressPayloadOfferedBytes, memory.Length);
        Interlocked.Increment(ref _egressPacketsOffered);
        // P983 — count exactly the bytes handed to the transport, with the
        // delivery's category (null field = the off path: no counter work).
        // P990 — the frame's own headers are read here on the ordered lane, so
        // the per-fmid breakdown needs no tag from any send site.
        _broadcastTelemetry?.RecordSendFrame(peer, key, category, memory.Span, splitBytes);
        if (key == 0) _host.Send(peer, memory.Span);
        else if (guaranteed) _host.SendGuaranteedCoalescing(peer, memory.Span, key);
        else _host.SendCoalescing(peer, memory.Span, key);
    }

    // The sole publishing sink. No sim state, latches, visibility, ranking or
    // cadence objects are read here. Transport queues are already thread-safe.
    private void PublishBytes(ConnectionId peer, byte[] bytes, int key, bool guaranteed)
        => PublishBytes(peer, bytes, key, guaranteed, BroadcastCategory.Other, 0);

    private void PublishBytes(ConnectionId peer, byte[] bytes, int key, bool guaranteed,
        BroadcastCategory category, int splitBytes = 0)
    {
        if (_shutdown) return;
        lock (_captureLock)
            _captureStream?.Write(CaptureStream.EncodeFrame(sent: true, bytes));
        TestPublicationSizeCapture?.Invoke(peer, bytes.Length, key, guaranteed);
        Interlocked.Add(ref _egressPayloadOfferedBytes, bytes.Length);
        Interlocked.Increment(ref _egressPacketsOffered);
        _testSendCapture?.Invoke(peer, bytes);
        TestPublicationCapture?.Invoke(peer, bytes, key, guaranteed);
        _broadcastTelemetry?.RecordSendFrame(peer, key, category, bytes, splitBytes);
        if (key == 0) _host.Send(peer, bytes);
        else
        {
            _testSendCoalescingCapture?.Invoke(peer, bytes, key, guaranteed);
            if (guaranteed) _host.SendGuaranteedCoalescing(peer, bytes, key);
            else _host.SendCoalescing(peer, bytes, key);
        }
    }
}
