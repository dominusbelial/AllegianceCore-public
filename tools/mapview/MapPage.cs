using System.Globalization;
using System.Net;
using System.Text;
using Allegiance.Core;

namespace Allegiance.Tools.MapView;

/// <summary>MA-052: one page with everything in it. No script, no link, no download; every name from the file is escaped.</summary>
public static class MapPage
{
    private const double GraphW = 1200, GraphH = 720, Panel = 420;

    public static string Totals(MapReport r) => string.Join(", ", MapText.Count(r.Map.Clusters.Count, "sector"), MapText.Count(r.Map.Warps.Count, "warp"),
        MapText.Count(r.Map.Stations.Count, "base"), MapText.Count(r.Map.Asteroids.Count, "asteroid"));

    public static IEnumerable<string> Notes(MapReport r)
    {
        if (r.SectorsFilledByServer is > 0 and var n)
            yield return $"{(n == r.Sectors.Count ? "No sector" : n == 1 ? "1 sector" : $"{n} sectors")} {(n == r.Sectors.Count ? "has" : n == 1 ? "has no" : "have no")} asteroids in the file. The server puts random ones there when a game starts.";
        yield return r.CoreName is null
            ? $"No core was found, so the size of the bases is unknown, and every base counts as a place to start. Add --core <core.igc>."
            : $"Sizes and abilities of the bases come from {r.CoreName}.";
    }

    /// <summary>Sides that can start in this sector.</summary>
    public static string StartOf(MapReport r, MapSector s) => string.Join(", ", s.Bases.Where(b => b.IsStart).Select(b => b.Data.SideId + 1).Distinct().Order().Select(i => $"side {i}"));

    public static string Write(MapReport r)
    {
        var o = new StringBuilder();
        o.Append($"<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<title>{E(r.FileName)}</title>\n<style>{Style}</style></head><body>\n");
        o.Append($"<h1>{E(r.FileName)}</h1>\n<p>{E(Totals(r))}.</p>\n");
        foreach (string note in Notes(r)) o.Append($"<p class=\"quiet\">{E(note)}</p>\n");
        if (r.Warnings.Count > 0)
        {
            o.Append($"<section class=\"warn\"><h2>⚠ {MapText.Count(r.Warnings.Count, "warning")}</h2><ul>");
            foreach (var w in r.Warnings) o.Append($"<li>{E(w.Text)}</li>");
            o.Append("</ul></section>\n");
        }
        o.Append("<h2>Sectors and warp links</h2>\n");
        Graph(o, r);
        o.Append("<h2>Inside the sectors</h2>\n");
        o.Append("<p class=\"quiet\">Seen from above. Places and sizes are to scale; the dashed circle is the sector radius ")
            .Append(N(r.SectorRadius)).Append(". Things too small to see get a thin ring around them. Point at anything to read what it is.</p>\n");
        Legend(o);
        o.Append("<div class=\"grid\">\n");
        foreach (var s in r.Sectors) Sector(o, r, s);
        return o.Append("</div>\n</body></html>\n").ToString();
    }

    private static void Graph(StringBuilder o, MapReport r)
    {
        // Same directions as the game's sector map: x to the right, y down (sectormap.cpp:1310-1316).
        double X(MapSector s) => float.IsFinite(s.Data.ScreenX) ? s.Data.ScreenX : 0;
        double Y(MapSector s) => float.IsFinite(s.Data.ScreenY) ? s.Data.ScreenY : 0;
        double x0 = r.Sectors.Min(X), x1 = r.Sectors.Max(X), y0 = r.Sectors.Min(Y), y1 = r.Sectors.Max(Y);
        double scale = Math.Min((GraphW - 200) / Math.Max(x1 - x0, 1e-6), (GraphH - 120) / Math.Max(y1 - y0, 1e-6));
        if (x1 - x0 < 1e-6 && y1 - y0 < 1e-6) scale = 0;
        double height = (y1 - y0) * scale + 120;
        var at = r.Sectors.ToDictionary(s => s.Id, s => (X: GraphW / 2 + (X(s) - (x0 + x1) / 2) * scale, Y: 50 + (Y(s) - y0) * scale));

        o.Append($"<svg class=\"graph\" viewBox=\"0 0 {N(GraphW)} {N(height)}\" role=\"img\" aria-label=\"Sectors and warp links\">\n");
        o.Append("<defs><marker id=\"arrow\" viewBox=\"0 0 10 10\" refX=\"8\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto\"><path d=\"M0 0L10 5L0 10z\" class=\"arrow\"/></marker></defs>\n");
        foreach (var l in r.Links)
        {
            var (a, b) = (at[l.From], at[l.To]);
            double d = Math.Max(1, Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y))), back = Math.Min(20, d / 2) / d;
            var end = l.BothWays ? b : (X: b.X + (a.X - b.X) * back, Y: b.Y + (a.Y - b.Y) * back);
            o.Append($"<line class=\"link{(l.BothWays ? "" : " oneway\" marker-end=\"url(#arrow)")}\" x1=\"{N(a.X)}\" y1=\"{N(a.Y)}\" x2=\"{N(end.X)}\" y2=\"{N(end.Y)}\">" +
                $"<title>{E(r.SectorName(l.From))} {(l.BothWays ? "and" : "to")} {E(r.SectorName(l.To))}{(l.BothWays ? "" : " (one way)")}</title></line>\n");
        }
        var warned = r.Warnings.Where(w => w.Sector is not null).Select(w => w.Sector!.Value).ToHashSet();
        foreach (var s in r.Sectors)
        {
            var (x, y) = at[s.Id];
            string start = StartOf(r, s);
            string sides = string.Join(" ", s.Bases.Select(b => b.Data.SideId + 1).Distinct().Order());
            o.Append($"<a href=\"#s{s.Id}\"><g><title>{E(s.Name)}: {MapText.Count(s.Warps.Count, "warp")}, {MapText.Count(s.Bases.Count, "base")}, {MapText.Count(s.Asteroids.Count, "asteroid")}{(start.Length > 0 ? $". Start of {start}" : "")}</title>");
            o.Append($"<circle class=\"node{(sides.Length > 0 ? " home" : "")}\" cx=\"{N(x)}\" cy=\"{N(y)}\" r=\"15\"/>");
            if (sides.Length > 0) o.Append($"<text class=\"inbase\" x=\"{N(x)}\" y=\"{N(y + 5)}\">{E(sides)}</text>");
            o.Append($"<text class=\"name\" x=\"{N(x)}\" y=\"{N(y + 32)}\">{(warned.Contains(s.Id) ? "⚠ " : "")}{E(s.Name)}</text></g></a>\n");
        }
        o.Append("</svg>\n<p class=\"quiet\">Filled sectors hold bases; the numbers are the sides.");
        if (r.Links.Any(l => !l.BothWays)) o.Append(" A dashed arrow is a link that works in one direction only.");
        o.Append("</p>\n");
    }

    private static void Legend(StringBuilder o)
    {
        o.Append("<p class=\"legend\">");
        Item("<rect class=\"base\" x=\"3\" y=\"3\" width=\"14\" height=\"14\"/><text class=\"inbase\" x=\"10\" y=\"14\">1</text>", "base of side 1");
        Item("<circle class=\"start\" cx=\"10\" cy=\"10\" r=\"9\"/><rect class=\"base\" x=\"5\" y=\"5\" width=\"10\" height=\"10\"/>", "start position");
        Item("<circle class=\"warp\" cx=\"10\" cy=\"10\" r=\"6\"/>", "warp, with the sector it leads to");
        Item("<circle class=\"helium\" cx=\"10\" cy=\"10\" r=\"6\"/>", "He: Helium 3");
        Item("<circle class=\"special\" cx=\"10\" cy=\"10\" r=\"6\"/>", "U: Uranium, Si: Silicon, C: Carbonaceous");
        Item("<circle class=\"plain\" cx=\"10\" cy=\"10\" r=\"6\"/>", "plain asteroid, a base fits");
        Item("<circle class=\"useless\" cx=\"10\" cy=\"10\" r=\"6\"/>", "plain asteroid, no use");
        o.Append("</p>\n");
        void Item(string mark, string text) => o.Append($"<span><svg viewBox=\"0 0 20 20\" width=\"20\" height=\"20\" aria-hidden=\"true\">{mark}</svg> {text}</span> ");
    }

    private static void Sector(StringBuilder o, MapReport r, MapSector s)
    {
        var places = s.Bases.Select(b => b.Data.Position).Concat(s.Warps.Select(w => w.Position)).Concat(s.Asteroids.Select(a => a.Position)).Where(MapReport.HasPlace).ToList();
        // One scale for every sector, unless something lies outside the sector radius.
        double reach = Math.Max(r.SectorRadius, places.Select(p => Math.Max(Math.Abs((double)p[0]), Math.Abs((double)p[1]))).DefaultIfEmpty(0).Max()) * 1.08;
        double scale = Panel / 2 / reach;
        double X(float[] p) => Panel / 2 + p[0] * scale;
        double Y(float[] p) => Panel / 2 - p[1] * scale;

        o.Append($"<article id=\"s{s.Id}\"><h3>{E(s.Name)}</h3><p class=\"quiet\">{MapText.Count(s.Bases.Count, "base")}, {MapText.Count(s.Warps.Count, "warp")}, {MapText.Count(s.Asteroids.Count, "asteroid")}</p>\n");
        o.Append($"<svg viewBox=\"0 0 {N(Panel)} {N(Panel + 24)}\" role=\"img\" aria-label=\"{E(s.Name)}\">\n");
        var labels = new StringBuilder(); // drawn last, so that no asteroid covers a name
        o.Append($"<circle class=\"edge\" cx=\"{N(Panel / 2)}\" cy=\"{N(Panel / 2)}\" r=\"{N(r.SectorRadius * scale)}\"/>\n");
        foreach (var a in s.Asteroids.Where(a => MapReport.HasPlace(a.Position)).OrderByDescending(a => a.Radius))
        {
            string kind = MapReport.KindOf(a);
            int k = Array.IndexOf(MapReport.Kinds, kind);
            Mark(k switch { 0 => "helium", <= 3 => "special", 4 => "plain", _ => "useless" }, a.Position, a.Radius, Tip(MapText.Clean(a.Name), kind, a.Position, a.Radius),
                k switch { 0 => "He", 1 => "U", 2 => "Si", 3 => "C", _ => "" });
        }
        foreach (var w in s.Warps.Where(w => MapReport.HasPlace(w.Position)))
        {
            string to = r.Destination(w) is { } id ? r.SectorName(id) : "nowhere";
            Mark("warp", w.Position, w.Radius, Tip(MapText.Clean(w.Name), $"warp to {to}", w.Position, w.Radius), to);
        }
        foreach (var b in s.Bases.Where(b => MapReport.HasPlace(b.Data.Position)))
        {
            var p = b.Data.Position;
            double half = Math.Max(7, (b.Radius ?? 0) * scale);
            o.Append($"<g><title>{E(Tip(MapText.Clean(b.Data.Name), $"{b.TypeName}, side {b.Data.SideId + 1}{(b.IsStart ? ", start position" : "")}", p, b.Radius))}</title>");
            if (b.IsStart) o.Append($"<circle class=\"start\" cx=\"{N(X(p))}\" cy=\"{N(Y(p))}\" r=\"{N(half * 1.42 + 3)}\"/>");
            o.Append($"<rect class=\"base\" x=\"{N(X(p) - half)}\" y=\"{N(Y(p) - half)}\" width=\"{N(2 * half)}\" height=\"{N(2 * half)}\"/><text class=\"inbase\" x=\"{N(X(p))}\" y=\"{N(Y(p) + 4)}\">{b.Data.SideId + 1}</text></g>\n");
        }
        o.Append(labels);
        double bar = Math.Pow(10, Math.Floor(Math.Log10(reach / 2)));
        if (bar * 5 <= reach / 1.5) bar *= 5; else if (bar * 2 <= reach / 1.5) bar *= 2;
        o.Append($"<path class=\"bar\" d=\"M8 {N(Panel + 8)}v6h{N(bar * scale)}v-6\"/><text class=\"scale\" x=\"{N(14 + bar * scale)}\" y=\"{N(Panel + 16)}\">{N(bar)}</text>\n</svg>\n");
        Table(o, r, s);
        o.Append("</article>\n");

        void Mark(string css, float[] p, double radius, string tip, string label)
        {
            double size = Math.Max(0, radius) * scale;
            o.Append($"<g><title>{E(tip)}</title><circle class=\"{css}\" cx=\"{N(X(p))}\" cy=\"{N(Y(p))}\" r=\"{N(Math.Max(size, 0.8))}\"/>");
            o.Append($"<circle class=\"{(size < 4 ? "ring" : "hit")}\" cx=\"{N(X(p))}\" cy=\"{N(Y(p))}\" r=\"{N(Math.Max(size, size < 4 ? 6 : 9))}\"/>");
            if (label.Length > 0)
            {
                // Labels sit under the mark, and stay inside the picture.
                double half = label.Length * 3.2, x = Math.Clamp(X(p), Math.Min(half + 2, Panel / 2), Math.Max(Panel - half - 2, Panel / 2));
                labels.Append($"<text class=\"label\" x=\"{N(x)}\" y=\"{N(Y(p) + Math.Max(size, 6) + 11)}\">{E(label)}</text>\n");
            }
            o.Append("</g>\n");
        }
    }

    private static string Tip(string name, string kind, float[] p, float? radius) =>
        $"{(name.Length > 0 ? name + ": " : "")}{kind}\nx {N(p[0])}, y {N(p[1])}, height {N(p[2])}{(radius is { } rad ? $", radius {N(rad)}" : "")}";

    private static void Table(StringBuilder o, MapReport r, MapSector s)
    {
        if (s.Bases.Count + s.Warps.Count + s.Asteroids.Count == 0) return;
        o.Append("<details><summary>List</summary><div class=\"scroll\"><table><tr><th>What</th><th>Name</th><th>x</th><th>y</th><th>height</th><th>radius</th></tr>\n");
        foreach (var b in s.Bases) Row($"{b.TypeName}, side {b.Data.SideId + 1}{(b.IsStart ? ", start" : "")}", b.Data.Name, b.Data.Position, b.Radius);
        foreach (var w in s.Warps) Row($"Warp to {(r.Destination(w) is { } id ? r.SectorName(id) : "nowhere")}", w.Name, w.Position, w.Radius);
        foreach (var a in s.Asteroids) Row(MapReport.KindOf(a), a.Name, a.Position, a.Radius);
        o.Append("</table></div></details>\n");
        void Row(string what, string name, float[] p, float? radius) => o.Append($"<tr><td>{E(what)}</td><td>{E(MapText.Clean(name))}</td><td>{N(p[0])}</td><td>{N(p[1])}</td><td>{N(p[2])}</td><td>{(radius is { } v ? N(v) : "?")}</td></tr>\n");
    }

    private static string E(string s) => WebUtility.HtmlEncode(s);
    private static string N(double d) => double.IsFinite(d) ? Math.Round(d, Math.Abs(d) < 1000 ? 1 : 0).ToString("0.#", CultureInfo.InvariantCulture) : "?";

    // Colours: warps, helium and special asteroids are the only three hues; bases and plain asteroids stay neutral, and each mark has a letter, number or name.
    private const string Style = """
        :root{color-scheme:light;--bg:#fff;--ink:#191919;--quiet:#666;--line:#d5d5d5;--warp:#257de0;--special:#f47230;--helium:#00b894;--rock:#a3a3a3}
        @media (prefers-color-scheme:dark){:root{color-scheme:dark;--bg:#191919;--ink:#efefef;--quiet:#9c9c9c;--line:#444;--warp:#338ced;--special:#e76624;--helium:#00a888;--rock:#777}}
        body{margin:0 auto;max-width:1400px;padding:20px;background:var(--bg);color:var(--ink);font:15px/1.45 system-ui,sans-serif}
        h1{font-size:26px;margin:0 0 4px}h2{font-size:19px;margin:28px 0 8px}h3{font-size:16px;margin:0}p{margin:4px 0}
        .quiet{color:var(--quiet)}.warn{border:1px solid var(--line);border-left:4px solid var(--special);padding:8px 16px;margin:16px 0}.warn h2{margin:0}.warn ul{margin:6px 0;padding-left:20px}
        svg{display:block;width:100%;height:auto}.graph{max-height:max(80vh,640px)}text{fill:var(--ink);font-size:11px;text-anchor:middle}
        .graph .name{font-size:15px;paint-order:stroke;stroke:var(--bg);stroke-width:4px}.graph a{color:inherit}.graph .inbase{font-size:14px}
        .link{stroke:var(--warp);stroke-width:2}.oneway{stroke-dasharray:7 5}.arrow{fill:var(--warp)}
        .node{fill:var(--bg);stroke:var(--ink);stroke-width:2}.home,.base{fill:var(--ink)}.inbase{fill:var(--bg);font-weight:700}
        .base{stroke:var(--bg);stroke-width:1}.start{fill:none;stroke:var(--ink);stroke-width:1.5}.helium,.special,.plain{stroke:var(--bg);stroke-width:.75}.warp{fill:var(--warp)}.helium{fill:var(--helium)}.special{fill:var(--special)}.plain{fill:var(--rock)}.useless{fill:none;stroke:var(--rock);stroke-width:1.5}
        .ring{fill:transparent;stroke:var(--quiet);stroke-width:.75}.hit{fill:transparent}.edge{fill:none;stroke:var(--line);stroke-width:1;stroke-dasharray:4 4}
        .label{pointer-events:none;paint-order:stroke;stroke:var(--bg);stroke-width:3px}.bar{fill:none;stroke:var(--quiet)}.scale{text-anchor:start;fill:var(--quiet)}
        .legend{display:flex;flex-wrap:wrap;gap:6px 20px;margin:10px 0}.legend span{display:inline-flex;align-items:center;gap:6px}.legend svg{width:20px;flex:none}
        .grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(min(100%,380px),1fr));gap:20px}article{border:1px solid var(--line);border-radius:6px;padding:12px;min-width:0}article:target{border-color:var(--warp)}
        .scroll{overflow-x:auto}table{border-collapse:collapse;font-size:13px;width:100%}th,td{text-align:left;padding:2px 8px 2px 0;border-bottom:1px solid var(--line)}summary{cursor:pointer;color:var(--quiet)}
        @media (max-width:900px){.graph .name{font-size:22px}}
        """;
}
