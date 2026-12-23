using Allegiance.Core.Collision;

namespace Allegiance.Core.Wire;

/// <summary>
/// <b>This-port-only extension (no native counterpart).</b> NG2 — a ship's working shield
/// took damage, so whoever can see that ship lights its shield up. Native clients run the
/// damage themselves and call <c>AddFlare(timeCollision, deltaP, ...)</c> in process
/// (<c>Igc/shieldIGC.cpp:170-171</c>); here the server simulates, so the call's input
/// crosses the wire.
/// </summary>
/// <remarks>
/// <para>Separate from <see cref="ProjectileHullHit"/> (213), which only covers gun rounds,
/// goes to those who can see the <em>shooter</em>, and drives hit sounds and bot metrics.</para>
/// <code>
///   offset  0: ushort cbmsg
///   offset  2: ushort fmid = 222
///   offset  4: short  shipId     (the ship whose shield was hit)
///   offset  6: short  clusterId  (its sector)
///   offset  8: Vector3 offset    (native deltaP: hit point minus ship position, world axes)
///   = 20 B fixed, no var items
/// </code>
/// </remarks>
public sealed class ShieldFlare : IFedMessage
{
    /// <summary>Above native's highest id, 200 (<c>Inc/Messages.h</c>).</summary>
    public const ushort Fmid = 222;
    public const int FixedSize = 20;

    public short ShipId;
    public short ClusterId;

    /// <summary>Native <c>deltaP = position2 - position1</c> (<c>Igc/shipIGC.cpp:1284</c>).</summary>
    public Vector3 Offset;

    public ushort GetFmid() => Fmid;

    public byte[] Encode()
    {
        var buf = new byte[FixedSize];
        WireWriter w = new(buf);
        w.WriteU16(FixedSize);
        w.WriteU16(Fmid);
        w.WriteI16(ShipId);
        w.WriteI16(ClusterId);
        w.WriteU32(BitConverter.SingleToUInt32Bits(Offset.X));
        w.WriteU32(BitConverter.SingleToUInt32Bits(Offset.Y));
        w.WriteU32(BitConverter.SingleToUInt32Bits(Offset.Z));
        return buf;
    }

    public static ShieldFlare Decode(ReadOnlySpan<byte> buf)
    {
        if (buf.Length < FixedSize)
            throw new ArgumentException($"SHIELD_FLARE needs >= {FixedSize} bytes, got {buf.Length}");
        var hdr = FedMessageHeader.Read(buf);
        if (hdr.Fmid != Fmid) throw new ArgumentException($"expected SHIELD_FLARE fmid={Fmid}, got {hdr.Fmid}");
        if (hdr.CbMsg != buf.Length) throw new ArgumentException($"cbmsg={hdr.CbMsg} != buffer length {buf.Length}");
        WireReader r = new(buf);
        r.Advance(4);
        return new ShieldFlare
        {
            ShipId = r.ReadI16(),
            ClusterId = r.ReadI16(),
            Offset = new(BitConverter.UInt32BitsToSingle(r.ReadU32()),
                BitConverter.UInt32BitsToSingle(r.ReadU32()),
                BitConverter.UInt32BitsToSingle(r.ReadU32())),
        };
    }
}
