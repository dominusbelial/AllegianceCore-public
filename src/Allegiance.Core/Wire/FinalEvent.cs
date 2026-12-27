using Allegiance.Core.Collision;
using System.Text;

namespace Allegiance.Core.Wire;

/// <summary>FS2 — what ended a match, when there is a moment to show. The numbers travel; never change one.</summary>
public enum FinalEventKind : byte { BaseDestroyed = 1, BaseCaptured = 2, BaseBuilt = 3, ShipDestroyed = 4, FlagHome = 5, ArtifactHome = 6 }

/// <summary>FS2 port extension <c>FINAL_EVENT</c> (228), no native counterpart: the event that decided the match. The server sends it once,
/// directly before the result (GAME_OVER), and only when there is such an event; an older client ignores it. The same bytes stand at the head
/// of a <see cref="FinalTape"/>.
/// Layout: header(4), kind(1), blast(1), flags(1), 0(1), subject(2), actor(2), sector(2), side(2), ago(4), position(12), velocity(12),
/// radius(4), then two texts of one length byte and UTF-8 each: the actor's name, the subject's name.</summary>
public sealed record FinalEvent : IFedMessage
{
    public const ushort Fmid = 228;
    public const int MostNameBytes = 64;
    private const int Fixed = FedMessageHeader.HeaderSize + 44;

    public FinalEventKind Kind { get; init; }
    /// <summary>The base (a base event, or where the flag came home) or the ship that was destroyed.</summary>
    public short Subject { get; init; } = -1;
    /// <summary>The ship that did it; -1 when it was not a ship.</summary>
    public short Actor { get; init; } = -1;
    public short Sector { get; init; } = -1;
    /// <summary>The side that did it, -1 for none. After a capture the base is theirs.</summary>
    public short Side { get; init; } = -1;
    /// <summary>Seconds of the match between the event and the result.</summary>
    public float Ago { get; init; }
    public Vector3 Position { get; init; }
    public Vector3 Velocity { get; init; }
    public float Radius { get; init; }
    /// <summary>The <see cref="Sim.ExplosionType"/> of the ship that was destroyed; 0 otherwise.</summary>
    public byte Blast { get; init; }
    /// <summary>The pilot of the ship lives on in a pod, in the same place.</summary>
    public bool Ejected { get; init; }
    public string ActorName { get; init; } = "";
    public string SubjectName { get; init; } = "";

    public bool OfBase => Kind is FinalEventKind.BaseDestroyed or FinalEventKind.BaseCaptured or FinalEventKind.BaseBuilt;

    /// <summary>After this event the ship is no longer in the sector: destroyed, or docked.</summary>
    public bool EndsFlightOf(short ship) => Kind switch
    {
        FinalEventKind.ShipDestroyed => ship == Subject && !Ejected,
        FinalEventKind.BaseDestroyed => false,
        _ => ship == Actor,
    };

    /// <summary>The same event with the pilot names the game shows: the server sends the technical names of the bots.</summary>
    public FinalEvent WithShownNames() => this with
    {
        ActorName = Identity.BotPilotNames.Shown(ActorName), SubjectName = OfBase ? SubjectName : Identity.BotPilotNames.Shown(SubjectName),
    };

    /// <summary>One line for the picture: "Ann destroys Bob", "Ann captures the Garrison".</summary>
    public string Line()
    {
        string who = ActorName, what = OfBase ? "the " + (SubjectName.Length > 0 ? SubjectName : "base") : SubjectName.Length > 0 ? SubjectName : "a ship";
        string first = OfBase || SubjectName.Length == 0 ? char.ToUpperInvariant(what[0]) + what[1..] : what;   // a pilot's name stays as it is
        return Kind switch
        {
            FinalEventKind.BaseCaptured => who.Length > 0 ? $"{who} captures {what}" : $"{first} is captured",
            FinalEventKind.BaseBuilt => who.Length > 0 ? $"{who} builds {what}" : $"{first} is built",
            FinalEventKind.FlagHome => who.Length > 0 ? $"{who} brings the flag home" : "The flag is brought home",
            FinalEventKind.ArtifactHome => who.Length > 0 ? $"{who} brings the artifact home" : "The artifact is brought home",
            _ => who.Length > 0 ? $"{who} destroys {what}" : $"{first} is destroyed",
        };
    }

    public ushort GetFmid() => Fmid;

    public byte[] Encode()
    {
        byte[] actor = Name(ActorName), subject = Name(SubjectName);
        var bytes = new byte[Fixed + 2 + actor.Length + subject.Length];
        WireWriter w = new(bytes);
        w.WriteU16((ushort)bytes.Length); w.WriteU16(Fmid);
        w.WriteZeros(4);
        bytes[4] = (byte)Kind; bytes[5] = Blast; bytes[6] = (byte)(Ejected ? 1 : 0);
        w.WriteI16(Subject); w.WriteI16(Actor); w.WriteI16(Sector); w.WriteI16(Side);
        Float(ref w, Ago); Vec(ref w, Position); Vec(ref w, Velocity); Float(ref w, Radius);
        bytes[Fixed] = (byte)actor.Length; actor.CopyTo(bytes, Fixed + 1);
        bytes[Fixed + 1 + actor.Length] = (byte)subject.Length; subject.CopyTo(bytes, Fixed + 2 + actor.Length);
        return bytes;
    }

    public static FinalEvent Decode(ReadOnlySpan<byte> bytes)
    {
        var hdr = FedMessageHeader.Read(bytes);
        if (hdr.Fmid != Fmid || hdr.CbMsg != bytes.Length || bytes.Length < Fixed + 2) throw new ArgumentException("Invalid FINAL_EVENT");
        var kind = (FinalEventKind)bytes[4];
        if (!Enum.IsDefined(kind)) throw new ArgumentException("Unknown FINAL_EVENT kind");
        bool ship = bytes[5] is (byte)Sim.ExplosionType.SmallShip or (byte)Sim.ExplosionType.BigShip;
        if (ship != (kind == FinalEventKind.ShipDestroyed)) throw new ArgumentException("Invalid FINAL_EVENT explosion");
        int first = bytes[Fixed], second = Fixed + 1 + first;
        if (second >= bytes.Length || second + 1 + bytes[second] != bytes.Length) throw new ArgumentException("Invalid FINAL_EVENT text");
        WireReader r = new(bytes); r.Advance(8);
        return new()
        {
            Kind = kind, Blast = bytes[5], Ejected = (bytes[6] & 1) != 0,
            Subject = r.ReadI16(), Actor = r.ReadI16(), Sector = r.ReadI16(), Side = r.ReadI16(),
            Ago = Float(ref r), Position = Vec(ref r), Velocity = Vec(ref r), Radius = Float(ref r),
            ActorName = Encoding.UTF8.GetString(bytes.Slice(Fixed + 1, first)), SubjectName = Encoding.UTF8.GetString(bytes[(second + 1)..]),
        };
    }

    // Whole characters only.
    private static byte[] Name(string name)
    {
        while (Encoding.UTF8.GetByteCount(name) > MostNameBytes) name = name[..^1];
        return Encoding.UTF8.GetBytes(name);
    }

    private static void Float(ref WireWriter w, float v) => w.WriteU32(BitConverter.SingleToUInt32Bits(v));
    private static float Float(ref WireReader r) => BitConverter.UInt32BitsToSingle(r.ReadU32()) is var v && float.IsFinite(v) ? v : throw new ArgumentException("FINAL_EVENT number");
    private static void Vec(ref WireWriter w, Vector3 v) { Float(ref w, v.X); Float(ref w, v.Y); Float(ref w, v.Z); }
    private static Vector3 Vec(ref WireReader r) => new(Float(ref r), Float(ref r), Float(ref r));
}
