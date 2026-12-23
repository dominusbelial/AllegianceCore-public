#!/usr/bin/env python3
"""MA043 - turn a hit location log into one table per hull.

Usage: tools/hit-location-table.py LOG.jsonl [LOG2.jsonl ...] [--hull NAME_OR_ID] [--min-hits N]
       [--source gun,missile,collision] [--zones]

The log comes from the server option "hitLocationLog" (one JSON object per line). For every hull:
hits per part, the share of the hits that landed on the hull, and the average damage. Hits that have
no part (shield, blast, mines and so on) are counted below the parts, outside the share.
--zones adds where the contact points lie in the ship's own frame (front is -Z). It is the only
answer for the many hulls whose collision file has a single part.
Unreadable lines (a log cut off mid-line) are counted and skipped."""
import argparse
import collections
import json
import sys

OTHER = (("shield", "shield"), ("blast", "blast"), ("whole", "no collision file"), ("none", "no contact"))


def read(paths):
    hits, bad = [], 0
    for path in paths:
        with open(path, encoding="utf-8", errors="replace") as log:
            for line in log:
                if not line.strip():
                    continue
                try:
                    hit = json.loads(line)
                    hit["hull"], hit["hullId"], hit["place"], hit["damage"] + 0.0, hit["hullDamage"] + 0.0
                    if hit["place"] == "part":
                        hit["part"] + 0
                    hits.append(hit)
                except (ValueError, KeyError, TypeError):
                    bad += 1
    return hits, bad


def mean(values):
    values = list(values)
    return sum(values) / len(values) if values else 0.0


def zone(point):
    """The side of the ship the point lies furthest towards."""
    x, y, z = point
    if max(abs(x), abs(y)) > abs(z):
        return ("right" if x > 0 else "left") if abs(x) >= abs(y) else ("top" if y > 0 else "bottom")
    return "front" if z < 0 else "rear"


def table(hits, zones=False):
    """The lines for one hull."""
    first = hits[0]
    parts = max(h.get("parts", 0) for h in hits)
    on_hull = [h for h in hits if h["place"] == "part"]
    lines = [f"{first['hull']} (hull {first['hullId']}, model {first.get('model', '?')}, {parts} part{'s' * (parts != 1)}): "
             f"{len(hits)} hits, {len(on_hull)} on a part, {sum(1 for h in hits if h.get('killed'))} kills",
             f"  {'part':<20}{'hits':>7}{'share':>9}{'avg damage':>12}{'avg to hull':>13}"]

    def row(name, group, share):
        lines.append(f"  {name:<20}{len(group):>7}{share:>9}{mean(h['damage'] for h in group):>12.1f}"
                     f"{mean(h['hullDamage'] for h in group):>13.1f}")

    by_part = collections.defaultdict(list)
    for hit in on_hull:
        by_part[hit["part"]].append(hit)
    for part in range(max([parts] + [p + 1 for p in by_part])):          # a part nobody hit still shows
        row(str(part), by_part[part], f"{100 * len(by_part[part]) / len(on_hull):.1f}%" if on_hull else "-")
    for place, name in OTHER:
        group = [h for h in hits if h["place"] == place]
        if group:
            row(name, group, "")
            broke = [h for h in group if place == "shield" and h["hullDamage"] > 0]
            if broke:
                row("  broke through", broke, "")
    if zones:
        points = collections.Counter(zone(h["at"]) for h in on_hull if "at" in h)
        total = sum(points.values())
        lines.append("  contact points: " + ", ".join(f"{n} {100 * c / total:.0f}%" for n, c in points.most_common()))
    return lines


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("logs", nargs="+")
    parser.add_argument("--hull", help="only this hull: id, or part of the name")
    parser.add_argument("--min-hits", type=int, default=1)
    parser.add_argument("--source", help="only these sources, comma separated")
    parser.add_argument("--zones", action="store_true")
    args = parser.parse_args(argv)
    hits, bad = read(args.logs)
    if args.source:
        hits = [h for h in hits if h.get("source") in args.source.split(",")]
    hulls = collections.defaultdict(list)
    for hit in hits:
        if args.hull is None or args.hull == str(hit["hullId"]) or args.hull.lower() in hit["hull"].lower():
            hulls[hit["hullId"]].append(hit)
    shown = [g for g in sorted(hulls.values(), key=len, reverse=True) if len(g) >= args.min_hits]
    print("\n\n".join("\n".join(table(g, args.zones)) for g in shown) if shown else "no hits")
    if bad:
        print(f"{bad} unreadable line(s) skipped", file=sys.stderr)
    return 0 if shown else 1


if __name__ == "__main__":
    sys.exit(main())
