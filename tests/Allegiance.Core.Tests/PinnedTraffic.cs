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
}
