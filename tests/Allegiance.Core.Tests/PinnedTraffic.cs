using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Core.Tests;

/// <summary>For tests that pin every byte the server sends: what came after their pins and may be left out.</summary>
internal static class PinnedTraffic
{
    /// <summary>GH1 — "this ship entered your sector", one guaranteed message in a packet of its own.</summary>
    public static bool IsArrival(byte[] packet) => packet.Length >= 6
        && BitConverter.ToUInt16(packet, 2) == SingleShipUpdate.Fmid && BitConverter.ToInt16(packet, 4) == SingleShipUpdate.ArrivalTarget
        && packet.Length - FedPacket.CrcWidth == BitConverter.ToUInt16(packet, 0);

    private static int _cores;

    /// <summary>The art folder under a name of its own, so that the server reads its own copy of the core. The cache shares a
    /// core by its path, and some tests replace ship and station types in the shared one (SH1: that changes which scout a
    /// player starts in, and with it the recorded bytes).</summary>
    public static string OwnCoreArtPath() =>
        TestArtRoot.Value + string.Concat(Enumerable.Repeat("/.", Interlocked.Increment(ref _cores)));
}
