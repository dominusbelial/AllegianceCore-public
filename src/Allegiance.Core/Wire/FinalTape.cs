using Allegiance.Core.Collision;
using System.IO.Compression;
using System.Text;

namespace Allegiance.Core.Wire;

/// <summary>FS1 — a missile and a round as the server sees them at one moment.</summary>
public readonly record struct TapeMissile(short Id, short Type, short Launcher, sbyte TargetType, short Target, Vector3 Position, Vector3 Forward, float Age);
public readonly record struct TapeRound(short Type, short Launcher, Vector3 Position, Vector3 Velocity, Vector3 Forward, float Lifespan);

/// <summary>FS1 — one moment of one sector: everything in it that flies, and what exploded since the moment before.</summary>
/// <param name="Health">The state of the event's base; null when it is not there (it has fallen, or is not yet built) or the event has none.</param>
public sealed record SectorTapeFrame(double At, (short Hull, short Side, ServerShipUpdate Pose)[] Ships, TapeMissile[] Missiles,
    TapeRound[] Rounds, ExplosionEvent[] Blasts, StationsUpdateEntry? Health);

/// <summary>FS1/FS2 — what happened in the sector of the event that decided a match, in the seconds before and after it.</summary>
/// <param name="At">When it happened, on the clock of <see cref="SectorTapeFrame.At"/>.</param>
/// <param name="Base">The base of the event as it was before (one that was built: as it is after); null for a ship.</param>
public sealed record FinalTape(FinalEvent What, double At, ExportStation? Base, SectorTapeFrame[] Frames)
{
    public short Sector => What.Sector;
    /// <summary>The sender's word is not trusted: no more than this is unpacked.</summary>
    public const int MostPacked = 16 << 20, MostUnpacked = 128 << 20;
    private const int MostFrames = 2000, MostThings = 8192;
    /// <summary>1 (FS1): only a base that fell, without the event. 2 (FS2): the event stands at the head.</summary>
    public const byte Version = 2;

    /// <summary>For the network: every <paramref name="nth"/> moment, packed. The explosions of the others go into the next one.</summary>
    /// <param name="version">1 for a client from before FS2; only for a base that was destroyed.</param>
    public byte[] Pack(int nth = 1, byte version = Version)
    {
        if (version == 1 && (What.Kind != FinalEventKind.BaseDestroyed || Base is null)) throw new ArgumentException("Version 1 holds only a base that fell");
        using var packed = new MemoryStream();
        using (var w = new BinaryWriter(new BrotliStream(packed, CompressionLevel.Optimal), Encoding.UTF8))
        {
            var kept = new List<SectorTapeFrame>();
            var blasts = new List<ExplosionEvent>();
            for (int i = 0; i < Frames.Length; i++)
            {
                blasts.AddRange(Frames[i].Blasts);
                // The moment of the event is never left out.
                bool falls = Frames[i].At >= At && (i == 0 || Frames[i - 1].At < At);
                if (i % nth != 0 && i != Frames.Length - 1 && !falls) continue;
                kept.Add(Frames[i] with { Blasts = blasts.ToArray() });
                blasts.Clear();
            }
            w.Write(version);
            if (version == 1) { w.Write(Sector); w.Write(What.Subject); w.Write(At); Block(w, Base!.Encode()); }
            else { Block(w, What.Encode()); w.Write(At); w.Write(Base is not null); if (Base is { } b) Block(w, b.Encode()); }
            w.Write(kept.Count);
            Span<byte> pose = stackalloc byte[ServerShipUpdate.Width], health = stackalloc byte[StationsUpdateEntry.Size];
            foreach (var f in kept)
            {
                w.Write(f.At);
                w.Write(f.Health is not null);
                if (f.Health is { } h) { WireWriter hw = new(health); h.Write(ref hw); w.Write(health); }
                w.Write(f.Ships.Length);
                foreach (var s in f.Ships) { w.Write(s.Hull); w.Write(s.Side); WireWriter pw = new(pose); s.Pose.EncodeBody(ref pw); w.Write(pose); }
                w.Write(f.Missiles.Length);
                foreach (var m in f.Missiles) { w.Write(m.Id); w.Write(m.Type); w.Write(m.Launcher); w.Write(m.TargetType); w.Write(m.Target); Vec(w, m.Position); Vec(w, m.Forward); w.Write(m.Age); }
                w.Write(f.Rounds.Length);
                foreach (var p in f.Rounds) { w.Write(p.Type); w.Write(p.Launcher); Vec(w, p.Position); Vec(w, p.Velocity); Vec(w, p.Forward); w.Write(p.Lifespan); }
                w.Write(f.Blasts.Length);
                foreach (var b in f.Blasts) Block(w, b.Encode());
            }
        }
        return packed.ToArray();
    }

    /// <exception cref="InvalidDataException">Not a tape.</exception>
    public static FinalTape Unpack(byte[] packed)
    {
        try
        {
            using var limited = new LimitedStream(new BrotliStream(new MemoryStream(packed), CompressionMode.Decompress), MostUnpacked);
            using var r = new BinaryReader(limited, Encoding.UTF8);
            FinalEvent what;
            double when;
            ExportStation? home;
            switch (r.ReadByte())
            {
                case 1:   // a server from before FS2
                    what = new() { Kind = FinalEventKind.BaseDestroyed, Sector = r.ReadInt16(), Subject = r.ReadInt16() };
                    when = Finite(r.ReadDouble());
                    home = ExportStation.Decode(Block(r));
                    what = what with { SubjectName = home.Station.Name };
                    break;
                case 2:
                    what = FinalEvent.Decode(Block(r));
                    when = Finite(r.ReadDouble());
                    home = r.ReadBoolean() ? ExportStation.Decode(Block(r)) : null;
                    break;
                default: throw new InvalidDataException("tape version");
            }
            if (what.OfBase && home?.Station.StationId != what.Subject) throw new InvalidDataException("tape base");
            var frames = new SectorTapeFrame[Count(r, MostFrames)];
            double last = double.NegativeInfinity;
            for (int i = 0; i < frames.Length; i++)
            {
                double at = Finite(r.ReadDouble());
                if (at < last) throw new InvalidDataException("tape order");
                last = at;
                StationsUpdateEntry? health = r.ReadBoolean() ? StationsUpdateEntry.Read(Exactly(r, StationsUpdateEntry.Size)) : null;
                var ships = new (short, short, ServerShipUpdate)[Count(r, MostThings)];
                for (int n = 0; n < ships.Length; n++)
                {
                    short hull = r.ReadInt16(), side = r.ReadInt16();
                    WireReader pose = new(Exactly(r, ServerShipUpdate.Width));
                    ships[n] = (hull, side, ServerShipUpdate.DecodeBody(ref pose));
                }
                var missiles = new TapeMissile[Count(r, MostThings)];
                for (int n = 0; n < missiles.Length; n++)
                    missiles[n] = new(r.ReadInt16(), r.ReadInt16(), r.ReadInt16(), r.ReadSByte(), r.ReadInt16(), Vec(r), Vec(r), (float)Finite(r.ReadSingle()));
                var rounds = new TapeRound[Count(r, MostThings)];
                for (int n = 0; n < rounds.Length; n++) rounds[n] = new(r.ReadInt16(), r.ReadInt16(), Vec(r), Vec(r), Vec(r), (float)Finite(r.ReadSingle()));
                var blasts = new ExplosionEvent[Count(r, MostThings)];
                for (int n = 0; n < blasts.Length; n++) blasts[n] = ExplosionEvent.Decode(Block(r));
                frames[i] = new(at, ships, missiles, rounds, blasts, health);
            }
            return new(what, when, home, frames);
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException or IndexOutOfRangeException) { throw new InvalidDataException("not a tape: " + e.Message, e); }
    }

    private static void Vec(BinaryWriter w, Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
    private static Vector3 Vec(BinaryReader r) => new((float)Finite(r.ReadSingle()), (float)Finite(r.ReadSingle()), (float)Finite(r.ReadSingle()));
    private static double Finite(double v) => double.IsFinite(v) ? v : throw new InvalidDataException("tape number");
    private static int Count(BinaryReader r, int most) => r.ReadInt32() is var n && n >= 0 && n <= most ? n : throw new InvalidDataException("tape count");
    private static void Block(BinaryWriter w, byte[] bytes) { w.Write((ushort)bytes.Length); w.Write(bytes); }
    private static byte[] Block(BinaryReader r) => Exactly(r, r.ReadUInt16());
    private static byte[] Exactly(BinaryReader r, int n) => r.ReadBytes(n) is var b && b.Length == n ? b : throw new EndOfStreamException();

    private sealed class LimitedStream(Stream inner, long left) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int n = inner.Read(buffer);
            return (left -= n) >= 0 ? n : throw new InvalidDataException("tape too long");
        }
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>FS1 port extension <c>FINAL_TAPE</c> (227), no native counterpart. Client to server, after the end of a match: send me the last
/// seconds around the event that decided it (<see cref="Total"/> and <see cref="Part"/> empty). Server to client: one part of the packed
/// <see cref="FinalTape"/>, in order; a total of 0 says that there is none.
/// Layout: header(4), subject(2), version(2), total(4), offset(4), bytes.</summary>
public sealed class FinalTapePart : IFedMessage
{
    public const ushort Fmid = 227;
    public const int MostBytes = 16 * 1024;
    private const int Fixed = FedMessageHeader.HeaderSize + 12;

    /// <summary>The base or ship of the event. The answer repeats it. A client from before FS2 always asks for a base.</summary>
    public short Subject { get; set; }
    /// <summary>In a request: the newest tape version the client reads. FS1 wrote 0 here and ignored it.</summary>
    public ushort Version { get; set; }
    public int Total { get; set; }
    public int Offset { get; set; }
    public byte[] Part { get; set; } = [];

    public ushort GetFmid() => Fmid;

    public byte[] Encode()
    {
        var bytes = new byte[Fixed + Part.Length];
        WireWriter w = new(bytes);
        w.WriteU16((ushort)bytes.Length); w.WriteU16(Fmid);
        w.WriteI16(Subject); w.WriteU16(Version); w.WriteI32(Total); w.WriteI32(Offset);
        w.WriteBytes(Part);
        return bytes;
    }

    public static FinalTapePart Decode(ReadOnlySpan<byte> bytes)
    {
        var hdr = FedMessageHeader.Read(bytes);
        if (hdr.Fmid != Fmid || hdr.CbMsg != bytes.Length || bytes.Length < Fixed || bytes.Length > Fixed + MostBytes) throw new ArgumentException("Invalid FINAL_TAPE");
        WireReader r = new(bytes); r.Advance(FedMessageHeader.HeaderSize);
        short subject = r.ReadI16(); ushort version = r.ReadU16();
        int total = r.ReadI32(), offset = r.ReadI32(), n = bytes.Length - Fixed;
        if (total is < 0 or > FinalTape.MostPacked || offset < 0 || offset > total - n) throw new ArgumentException("Invalid FINAL_TAPE");
        return new() { Subject = subject, Version = version, Total = total, Offset = offset, Part = bytes[Fixed..].ToArray() };
    }
}
