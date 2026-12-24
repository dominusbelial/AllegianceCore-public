namespace Allegiance.Core.Wire;

/// <summary>P1156b port extension <c>BOT_LOGINS</c> (224): the ships in the recipient's game whose player logged in
/// with <c>botAuthenticationSecret</c>. Sent only in a Humans vs AI game and only to connections that did so
/// themselves: the bot driver sizes the AI side by the humans, and a name does not say who is one. No native
/// counterpart; native's ids end at 200. Layout: header(4), shipID(2) each.</summary>
public sealed class BotLogins : IFedMessage
{
    public const ushort Fmid = 224;

    public IReadOnlyList<short> ShipIds { get; set; } = [];

    public ushort GetFmid() => Fmid;

    public byte[] Encode()
    {
        var bytes = new byte[FedMessageHeader.HeaderSize + 2 * ShipIds.Count];
        WireWriter w = new(bytes);
        w.WriteU16((ushort)bytes.Length); w.WriteU16(Fmid);
        foreach (short id in ShipIds) w.WriteI16(id);
        return bytes;
    }

    public static BotLogins Decode(ReadOnlySpan<byte> bytes)
    {
        var hdr = FedMessageHeader.Read(bytes);
        if (hdr.Fmid != Fmid || hdr.CbMsg != bytes.Length || bytes.Length % 2 != 0) throw new ArgumentException("Invalid BOT_LOGINS");
        WireReader r = new(bytes); r.Advance(FedMessageHeader.HeaderSize);
        var ids = new short[(bytes.Length - FedMessageHeader.HeaderSize) / 2];
        for (int i = 0; i < ids.Length; i++) ids[i] = r.ReadI16();
        return new BotLogins { ShipIds = ids };
    }
}
