namespace Allegiance.Core.Wire;

/// <summary>MA-045 port extension <c>PART_DAMAGE_UPDATE</c> (225): the damaged parts of the ship the receiver flies in, sent
/// when they change, only to its pilot and gunners and only in a game with the <c>modern-1</c> rules. No native
/// counterpart: native ships have one hull value.
/// Layout: header(4), shipID(2), engine step(1: 0 whole to 4), offline mount(1: 255 none) = 8 bytes.</summary>
public sealed class PartDamageUpdate : IFedMessage
{
    public const ushort Fmid = 225;
    public const int FixedSize = 8;
    private const byte NoneOffline = 255;

    public short ShipId;
    /// <summary>0 to <see cref="Sim.PartDamageRules.EngineSteps"/>.</summary>
    public byte EngineStep;
    /// <summary>The gun mount that does not fire, or -1.</summary>
    public int OfflineMount = -1;

    public ushort GetFmid() => Fmid;

    public byte[] Encode()
    {
        var bytes = new byte[FixedSize];
        WireWriter w = new(bytes);
        w.WriteU16(FixedSize); w.WriteU16(Fmid); w.WriteI16(ShipId);
        w.WriteByte(EngineStep); w.WriteByte(OfflineMount < 0 ? NoneOffline : (byte)OfflineMount);
        return bytes;
    }

    public static PartDamageUpdate Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != FixedSize) throw new ArgumentException($"PART_DAMAGE_UPDATE needs {FixedSize} bytes, got {bytes.Length}");
        var hdr = FedMessageHeader.Read(bytes);
        if (hdr.Fmid != Fmid || hdr.CbMsg != FixedSize) throw new ArgumentException("Invalid PART_DAMAGE_UPDATE header");
        WireReader r = new(bytes); r.Advance(4);
        short ship = r.ReadI16();
        byte step = Math.Min(r.ReadByte(), (byte)Sim.PartDamageRules.EngineSteps), mount = r.ReadByte();
        return new() { ShipId = ship, EngineStep = step, OfflineMount = mount == NoneOffline ? -1 : mount };
    }
}
