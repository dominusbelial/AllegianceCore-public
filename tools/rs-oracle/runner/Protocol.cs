using System.Security.Cryptography;
using System.Text;

namespace RsOracle.Runner;

/// <summary>
/// RS-H05 — the manifest both differential sides are started with: the world shape
/// (seed, population, viewers, map) and the tick budget. It is the one thing the
/// tape does <b>not</b> carry (the tape carries inputs, not the scenario's build
/// parameters), so the driver hands the identical manifest to both processes and
/// records its digest on every tick line.
/// </summary>
public sealed record Manifest(int Seed, int Ships, int Viewers, int Ticks, string Map, int Teams)
{
    public static Manifest Default => new(0x5EED, 16, 4, 500, "XXV_simple.igc", 2);

    public string Digest
    {
        get
        {
            string canonical = $"{Seed}|{Ships}|{Viewers}|{Ticks}|{Map}|{Teams}";
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        }
    }

    public string ToJson() =>
        $"{{\"seed\":{Seed},\"ships\":{Ships},\"viewers\":{Viewers},\"ticks\":{Ticks},\"map\":\"{Map}\",\"teams\":{Teams}}}";

    public static Manifest Parse(string json)
    {
        int seed = Int(json, "seed"), ships = Int(json, "ships"), viewers = Int(json, "viewers"),
            ticks = Int(json, "ticks"), teams = Int(json, "teams");
        string map = Str(json, "map");
        return new Manifest(seed, ships, viewers, ticks, map, teams);
    }

    private static int Int(string json, string name)
    {
        int at = ValueStart(json, name);
        int end = at;
        while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '-')) end++;
        return int.Parse(json[at..end], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Str(string json, string name)
    {
        int at = ValueStart(json, name);
        if (at >= json.Length || json[at] != '"') throw new FormatException("manifest " + name + " is not a string");
        int end = json.IndexOf('"', at + 1);
        return json[(at + 1)..end];
    }

    /// <summary>The first value character after "name":, tolerating whitespace.</summary>
    private static int ValueStart(string json, string name)
    {
        string marker = "\"" + name + "\"";
        int at = json.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0) throw new FormatException("manifest missing " + name);
        at += marker.Length;
        while (at < json.Length && (json[at] == ' ' || json[at] == '\t')) at++;
        if (at >= json.Length || json[at] != ':') throw new FormatException("manifest " + name + " has no value");
        at++;
        while (at < json.Length && (json[at] == ' ' || json[at] == '\t')) at++;
        return at;
    }
}

/// <summary>
/// RS-H05 — one tick's comparable digest. The driver compares the components in
/// the plan's order: admission first (selected stream, charges, carry-over), then
/// the RS-H04 phase hashes in stage order, then the offers, then the callbacks;
/// the RNG/time spans and the injected-external trace follow so a divergence in
/// any of them names its component too.
/// </summary>
public sealed record TickLine(
    ulong Tick,
    string ManifestDigest,
    string Admission,
    string Carry,
    string Charges,
    string Counts,
    IReadOnlyList<string> Selected,
    IReadOnlyList<StateLine> State,
    IReadOnlyList<OfferLine> Offers,
    IReadOnlyList<string> Callbacks,
    string Rng,
    string Time,
    string Ext,
    string ExtState,
    IReadOnlyList<string> ExtDetail);

public readonly record struct StateLine(byte StageCode, string Stage, string Digest);

public readonly record struct OfferLine(uint Peer, byte StageCode, string Stage, string Digest);

/// <summary>Hand-written JSON for one tick line (deterministic field order; no
/// reflection serializer, so the tool stays trimming-friendly).</summary>
public static class TickLineJson
{
    public static string Write(TickLine line)
    {
        var sb = new StringBuilder(512);
        sb.Append("{\"tick\":").Append(line.Tick)
          .Append(",\"manifestDigest\":\"").Append(line.ManifestDigest).Append('"')
          .Append(",\"admission\":\"").Append(line.Admission).Append('"')
          .Append(",\"carry\":\"").Append(line.Carry).Append('"')
          .Append(",\"charges\":\"").Append(line.Charges).Append('"')
          .Append(",\"counts\":\"").Append(Escape(line.Counts)).Append('"')
          .Append(",\"selected\":[");
        for (int i = 0; i < line.Selected.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('"').Append(Escape(line.Selected[i])).Append('"');
        }
        sb.Append("],\"state\":[");
        for (int i = 0; i < line.State.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append("{\"stage\":\"").Append(line.State[i].Stage).Append("\",\"digest\":\"")
              .Append(line.State[i].Digest).Append("\"}");
        }
        sb.Append("],\"offers\":[");
        for (int i = 0; i < line.Offers.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append("{\"peer\":").Append(line.Offers[i].Peer)
              .Append(",\"stage\":\"").Append(line.Offers[i].Stage)
              .Append("\",\"digest\":\"").Append(line.Offers[i].Digest).Append("\"}");
        }
        sb.Append("],\"callbacks\":[");
        for (int i = 0; i < line.Callbacks.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('"').Append(line.Callbacks[i]).Append('"');
        }
        sb.Append("],\"rng\":\"").Append(line.Rng)
          .Append("\",\"time\":\"").Append(line.Time)
          .Append("\",\"ext\":\"").Append(line.Ext)
          .Append("\",\"extState\":\"").Append(Escape(line.ExtState)).Append('"')
          .Append(",\"extDetail\":[");
        for (int i = 0; i < line.ExtDetail.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('"').Append(Escape(line.ExtDetail[i])).Append('"');
        }
        return sb.Append("]}").ToString();
    }

    /// <summary>The manifest digest rides every tick line so a mismatched manifest is
    /// refused at the first line instead of producing a plausible-looking diff.</summary>
    public static TickLine WithManifest(this TickLine line, string manifestDigest) =>
        line with { ManifestDigest = manifestDigest };

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
