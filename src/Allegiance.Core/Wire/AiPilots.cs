namespace Allegiance.Core.Wire;

/// <summary>AP1D port extension <c>AI_PILOTS</c> (226): the AI pilot online. No native counterpart; native's ids end at 200.
/// <para>Client to server: <see cref="Flying"/> asks to let the AI fly, without it the player has the ship again. <see cref="Number"/>
/// counts the client's requests.</para>
/// <para>Server to client: whether this server allows the AI pilot, whether the recipient's own ship counts as flown by the AI, the
/// number of the last request it has seen, and the ships of the recipient's game that the AI flies. A server with
/// <c>allowAiPilot</c> off sends it only as the refusal of a request, so its traffic is the same as before.</para>
/// Layout: header(4), flags(1), 0(1), number(2), shipID(2) each.</summary>
public sealed class AiPilots : IFedMessage
{
    public const ushort Fmid = 226;
    private const int Fixed = FedMessageHeader.HeaderSize + 4;

    public bool Allowed { get; set; }
    public bool Flying { get; set; }
    public ushort Number { get; set; }
    public IReadOnlyList<short> ShipIds { get; set; } = [];

    public ushort GetFmid() => Fmid;

    public byte[] Encode()
    {
        var bytes = new byte[Fixed + 2 * ShipIds.Count];
        WireWriter w = new(bytes);
        w.WriteU16((ushort)bytes.Length); w.WriteU16(Fmid);
        w.WriteU16((ushort)((Allowed ? 1 : 0) | (Flying ? 2 : 0))); w.WriteU16(Number);
        foreach (short id in ShipIds) w.WriteI16(id);
        return bytes;
    }

    public static AiPilots Decode(ReadOnlySpan<byte> bytes)
    {
        var hdr = FedMessageHeader.Read(bytes);
        if (hdr.Fmid != Fmid || hdr.CbMsg != bytes.Length || bytes.Length < Fixed || bytes.Length % 2 != 0) throw new ArgumentException("Invalid AI_PILOTS");
        WireReader r = new(bytes); r.Advance(FedMessageHeader.HeaderSize);
        ushort flags = r.ReadU16(), number = r.ReadU16();
        var ids = new short[(bytes.Length - Fixed) / 2];
        for (int i = 0; i < ids.Length; i++) ids[i] = r.ReadI16();
        return new AiPilots { Allowed = (flags & 1) != 0, Flying = (flags & 2) != 0, Number = number, ShipIds = ids };
    }
}
