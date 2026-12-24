namespace Allegiance.Core.Wire;

/// <summary>Why an infection reading was sent. Everything but <see cref="Infected"/> ends the meter.</summary>
public enum InfectionReason : byte
{
    /// <summary>The ship is infected; the level is current.</summary>
    Infected = 0,
    /// <summary>Cured by docking at a friendly station.</summary>
    Docked = 1,
    /// <summary>The ship was lost.</summary>
    Death = 2,
    /// <summary>Another hull or side.</summary>
    ShipChanged = 3,
    /// <summary>It faded to nothing.</summary>
    Faded = 4,
    /// <summary>The match ended.</summary>
    MatchOver = 5,
}

/// <summary>P1170 port extension <c>INFECTION_UPDATE</c> (223): the infection meter of a zombie game, sent
/// only to the infected pilot. No native counterpart: native's ids end at 200, and 201 to 222 belong to the
/// port (some retired). An older client files it under unknown ids and carries on.
/// Layout: header(4), shipID(2), level %(1), hold-from %(1), hive side(2), flags(1: bit 0 = holding, bit 1 = carried, bit 2 = cure),
/// reason(1) = 12 bytes.</summary>
public sealed class InfectionUpdate : IFedMessage
{
    public const ushort Fmid = 223;
    public const int FixedSize = 12;

    public short ShipId;
    /// <summary>0 to 100; 0 whenever <see cref="Reason"/> ends the meter.</summary>
    public byte LevelPercent;
    /// <summary>The level from which the meter no longer fades.</summary>
    public byte HoldPercent;
    /// <summary>The side the infected pilot would join, -1 when the meter has ended.</summary>
    public short HiveSideId = -1;
    public bool Holding;
    /// <summary>P1168b — the pilot quit while infected and brought it back: docking does not cure it.</summary>
    public bool Carried;
    /// <summary>P1189 — the reading is a cure's: the pilot was converted, and <see cref="HiveSideId"/> is the side they
    /// would go home to. Needs the zombie-2 rules (<see cref="Content.KnownRulesets"/>).</summary>
    public bool Cure;
    public InfectionReason Reason;

    public ushort GetFmid() => Fmid;

    /// <summary>A level of 0 to 1 as a whole percentage: 100 only when full, never 0 while infected. The
    /// tolerance keeps ten hits of 5 % at 50.</summary>
    public static byte Percent(double level) =>
        level <= 0 ? (byte)0 : level >= 1 ? (byte)100 : (byte)Math.Clamp((int)(level * 100 + 0.002), 1, 99);

    public byte[] Encode()
    {
        var bytes = new byte[FixedSize];
        WireWriter w = new(bytes);
        w.WriteU16(FixedSize); w.WriteU16(Fmid); w.WriteI16(ShipId);
        w.WriteByte(LevelPercent); w.WriteByte(HoldPercent); w.WriteI16(HiveSideId);
        w.WriteByte((byte)((Holding ? 1 : 0) | (Carried ? 2 : 0) | (Cure ? 4 : 0))); w.WriteByte((byte)Reason);
        return bytes;
    }

    public static InfectionUpdate Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != FixedSize) throw new ArgumentException($"INFECTION_UPDATE needs {FixedSize} bytes, got {bytes.Length}");
        var hdr = FedMessageHeader.Read(bytes);
        if (hdr.Fmid != Fmid || hdr.CbMsg != FixedSize) throw new ArgumentException("Invalid INFECTION_UPDATE header");
        WireReader r = new(bytes); r.Advance(4);
        var m = new InfectionUpdate
        {
            ShipId = r.ReadI16(), LevelPercent = Math.Min(r.ReadByte(), (byte)100), HoldPercent = Math.Min(r.ReadByte(), (byte)100),
            HiveSideId = r.ReadI16(),
        };
        byte flags = r.ReadByte();
        (m.Holding, m.Carried, m.Cure, m.Reason) = ((flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (InfectionReason)r.ReadByte());
        return m;
    }
}
