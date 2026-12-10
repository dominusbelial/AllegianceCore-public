#!/usr/bin/env python3
"""RS-H71 semantic validator: the emitted windows must reproduce the plan's known
exclusive/inclusive costs, means, p95 and max exactly, and a double-counted
nested scope must be caught and named.
"""
from __future__ import annotations

import json
import math
import sys
from decimal import ROUND_HALF_UP, Decimal
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import parse  # noqa: E402


def r2(value: float) -> float:
    """Metrics::number(.., 2, false): round half away from zero, 2 places."""
    return float(Decimal(repr(value)).quantize(Decimal("0.01"), rounding=ROUND_HALF_UP))


def mean(values: list[float]) -> float:
    return sum(values) / len(values) if values else 0.0


def p95(values: list[float]) -> float:
    if not values:
        return 0.0
    ordered = sorted(values)
    index = min(max(math.ceil(0.95 * len(ordered)) - 1, 0), len(ordered) - 1)
    return ordered[index]


def stage_series(plan: dict, first: int, count: int) -> dict[str, tuple[list[float], list[float]]]:
    """Per plan node: (exclusive ms list, inclusive ms list) over the tick range."""
    series: dict[str, tuple[list[float], list[float]]] = {}

    def walk(node: dict, tick: int) -> float:
        cost = node["exclusive_us"][tick % len(node["exclusive_us"])] / 1000.0
        inclusive = cost
        for child in node.get("children", []):
            inclusive += walk(child, tick)
        entry = series.setdefault(node["name"], ([], []))
        entry[0].append(cost)
        entry[1].append(inclusive)
        return inclusive

    for tick in range(first, first + count):
        for node in plan["stages"]:
            walk(node, tick)
    return series


def tie(plan: dict, tick: int) -> float:
    total = sum(node_cost(node, tick) for node in plan["stages"])
    return total + plan["overhead_us"][tick % len(plan["overhead_us"])]


def node_cost(node: dict, tick: int) -> float:
    return sum(node_cost(child, tick) for child in node.get("children", [])) + node[
        "exclusive_us"
    ][tick % len(node["exclusive_us"])]


def validate_run(directory: Path, plan_path: Path) -> list[str]:
    """Return the list of failures; empty means the run reproduces the plan."""
    errors: list[str] = []
    plan = json.loads(Path(plan_path).read_text())
    stdout = (directory / "stdout.log").read_text()
    parsed = parse.parse_log(stdout)
    expected_windows = plan["windows"]
    if len(parsed.windows) != expected_windows:
        errors.append(f"windows: emitted {len(parsed.windows)} != plan {expected_windows}")
    offset = 0
    for number, window in enumerate(parsed.windows):
        first = offset
        offset += window.ticks
        walls = [tie(plan, tick) / 1000.0 for tick in range(first, offset)]
        wanted = {
            "tick-wall mean": r2(mean(walls)),
            "tick-wall p95": r2(p95(walls)),
            "tick-wall max": r2(max(walls)),
        }
        got = {
            "tick-wall mean": window.mean,
            "tick-wall p95": window.p95,
            "tick-wall max": window.max,
        }
        for field, value in wanted.items():
            if got[field] != value:
                errors.append(
                    f"window {number} {field}: {got[field]} != known {value}"
                )
        series = stage_series(plan, first, window.ticks)
        emitted = {stage.name: stage for stage in (parsed.stages[number] if number < len(parsed.stages) else [])}
        for name, (exclusive, inclusive) in series.items():
            stage = emitted.get(name)
            if stage is None:
                errors.append(f"window {number} stage {name}: missing [stage] line")
                continue
            known = {
                "exclusive mean": r2(mean(exclusive)),
                "exclusive p95": r2(p95(exclusive)),
                "exclusive max": r2(max(exclusive)),
                "inclusive mean": r2(mean(inclusive)),
            }
            seen = {
                "exclusive mean": stage.exclusive_mean,
                "exclusive p95": stage.exclusive_p95,
                "exclusive max": stage.exclusive_max,
                "inclusive mean": stage.inclusive_mean,
            }
            for field, value in known.items():
                if seen[field] != value:
                    hint = ""
                    if field == "exclusive mean" and seen[field] > value * 1.5:
                        hint = " (double-counted nested scope)"
                    errors.append(
                        f"window {number} stage {name} {field}: {seen[field]} != known {value}{hint}"
                    )
        exclusive_total = sum(mean(values[0]) for values in series.values())
        unattributed_known = r2(mean(
            [plan["overhead_us"][tick % len(plan["overhead_us"])] / 1000.0
             for tick in range(first, offset)]
        ))
        budget = parsed.budgets[number] if number < len(parsed.budgets) else {}
        if "unattributedMeanMs" not in budget:
            errors.append(f"window {number} [budget]: missing unattributedMeanMs")
        elif float(budget["unattributedMeanMs"]) != unattributed_known:
            errors.append(
                f"window {number} unattributedMeanMs: {budget['unattributedMeanMs']} "
                f"!= known {unattributed_known}"
            )
        elif r2(r2(mean(walls)) - exclusive_total) != unattributed_known:
            errors.append(
                f"window {number} exclusive+unattributed: {r2(mean(walls))} - "
                f"{r2(exclusive_total)} != tick wall"
            )
        if budget.get("playerSeconds") and abs(
            float(budget["playerSeconds"]) - plan["players"] * window.ticks * plan["period_ms"] / 1000.0
        ) > 1e-6:
            errors.append(f"window {number} playerSeconds: {budget['playerSeconds']}")
    # Samples CSV columns, row cadence and peer count (allegiance-index reads it).
    samples = parse.read_samples(directory / "samples.csv")
    if not samples:
        errors.append("samples.csv: no rows")
    for _, peers in samples:
        if peers != plan["players"]:
            errors.append(f"samples.csv peers {peers} != plan {plan['players']}")
            break
    return errors


if __name__ == "__main__":
    failures = validate_run(Path(sys.argv[1]), Path(sys.argv[2]))
    if failures:
        for failure in failures:
            print(f"FAIL {failure}")
        sys.exit(1)
    print("PASS plan reproduced exactly")
