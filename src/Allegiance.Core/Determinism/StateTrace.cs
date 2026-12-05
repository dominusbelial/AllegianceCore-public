using System.Security.Cryptography;
using Allegiance.Core.Model;

namespace Allegiance.Core.Determinism;

/// <summary>RS-H05 — one labelled span of a canonical family body: the field or
/// entity group name, its byte offset inside the family body and its exact bytes.</summary>
public readonly record struct TraceEntry(string Name, int Offset, int Length, string Hex);

/// <summary>
/// RS-H05 — the field-level companion of <see cref="StateCanon"/>. It serializes a
/// family with the <b>same</b> writer (so the bytes are the hashed bytes) and
/// records the label spans that writer emits, giving the first-divergence
/// drill-down a map from a differing canonical byte to a named field. The digest
/// returned alongside the entries is the canonical digest, so a dump can be
/// checked against the recorded <c>StateHash</c>.
/// </summary>
public static class StateTrace
{
    public static IReadOnlyList<TraceEntry> World(IReadOnlyList<Mission> missions, byte family,
        IReadOnlyList<long>? streamOrdinals, out (ulong A, ulong B, ulong C, ulong D) digest)
    {
        var canon = new CanonicalBytes();
        var entries = new List<TraceEntry>(256);
        canon.EnableTrace((name, start, length) =>
            entries.Add(new TraceEntry(name, start, length, Convert.ToHexString(canon.Written.Slice(start, length)))));
        StateCanon.WriteWorld(canon, missions, family, streamOrdinals);
        canon.EndTrace();
        digest = StateCanon.Digest(canon);
        return entries;
    }

    public static IReadOnlyList<TraceEntry> Mission(Mission mission, byte family,
        IReadOnlyList<long>? streamOrdinals, out (ulong A, ulong B, ulong C, ulong D) digest)
    {
        var canon = new CanonicalBytes();
        var entries = new List<TraceEntry>(64);
        canon.EnableTrace((name, start, length) =>
            entries.Add(new TraceEntry(name, start, length, Convert.ToHexString(canon.Written.Slice(start, length)))));
        StateCanon.WriteMission(canon, mission, family, streamOrdinals);
        canon.EndTrace();
        digest = StateCanon.Digest(canon);
        return entries;
    }

    public static IReadOnlyList<TraceEntry> Sector(Sector sector, byte family, int sideCount,
        out (ulong A, ulong B, ulong C, ulong D) digest)
    {
        var canon = new CanonicalBytes();
        var entries = new List<TraceEntry>(256);
        canon.EnableTrace((name, start, length) =>
            entries.Add(new TraceEntry(name, start, length, Convert.ToHexString(canon.Written.Slice(start, length)))));
        StateCanon.WriteSector(canon, sector, family, sideCount);
        canon.EndTrace();
        digest = StateCanon.Digest(canon);
        return entries;
    }

    /// <summary>The canonical digest of a family body without collecting labels.</summary>
    public static (ulong A, ulong B, ulong C, ulong D) DigestWorld(IReadOnlyList<Mission> missions,
        byte family, IReadOnlyList<long>? streamOrdinals)
    {
        var canon = new CanonicalBytes();
        StateCanon.WriteWorld(canon, missions, family, streamOrdinals);
        return StateCanon.Digest(canon);
    }
}
