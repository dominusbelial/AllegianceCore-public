#!/usr/bin/env python3
"""RS-H71 independent parser: one code path reads the C# V0 profiler logs, the C#
10 s samples CSV and Rust's synthetic `perf` windows.

It re-derives the fields `scripts/allegiance-index.py` reports (5 s `[tickprof]`
windows, busy/good windows, nearest-sample players, median p95, AIX) without
importing or copying that script's aggregation, so `check.py` can compare the two
implementations field by field. Stdlib only.

Formats read (C# is the oracle, `TickProfiler.cs:451-548` and `Server.Lifecycle.cs`):
  [tickprof] window 5s ticks=91 [label] tick-wall mean=20.00ms p95=24.21ms max=60.00ms
  [gcprof] window 5s ticks=91 pause=21.8ms (...) gc gen0=2 gen1=1 gen2=1 alloc=26.8MB ...
  [tidi] scale=1 cost=0.2ms mode=auto
  [overrun] tick cost 50.55 ms exceeded period 50 ms by 0.55 ms (sim continues at full rate)
  [tick-quantiles] ticks=100 p50Ms=... p95Ms=... p99Ms=... histogramUs=...
  "  step:drain                        mean    0.50  p95    0.52  max    0.52ms  (  5.7%)"
  "  [stage] step:drain  exclusive mean 0.50ms p95 0.52ms max 0.52ms  inclusive mean 0.50ms"
  [budget] window=5s ticks=100 periodMs=50 playerSeconds=... ...
"""
from __future__ import annotations

import csv
import math
import re
import statistics
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path

NUMBER = r"\d+(?:\.\d+)?"
STAMP = re.compile(r"\d{4}-\d\d-\d\d[T ]\d\d:\d\d:\d\d(?:\.\d+)?(?:Z|[+-]\d\d:\d\d)?")
TICK = re.compile(
    r"\[tickprof\] window (" + NUMBER + r")s ticks=(\d+)(.*?)tick-wall mean=("
    + NUMBER + r")ms p95=(" + NUMBER + r")ms max=(" + NUMBER + r")ms"
)
GCPROF = re.compile(
    r"\[gcprof\] window (" + NUMBER + r")s ticks=(\d+) pause=(" + NUMBER + r")ms.*?"
    r"gc gen0=(\d+) gen1=(\d+) gen2=(\d+) alloc=(absent|" + NUMBER + r")MB \(("
    + NUMBER + r"|absent)KB/tick\) heapAfterGc=(absent|" + NUMBER + r")MB worstPause=("
    + NUMBER + r")ms"
)
TIDI = re.compile(r"\[tidi\] scale=(" + NUMBER + r") cost=(" + NUMBER + r")ms mode=(\S+)")
OVERRUN = re.compile(
    r"\[overrun\] tick cost (" + NUMBER + r") ms exceeded period (" + NUMBER + r") ms by ("
    + NUMBER + r") ms"
)
QUANTILES = re.compile(
    r"\[tick-quantiles\] ticks=(\d+) p50Ms=(" + NUMBER + r") p95Ms=(" + NUMBER + r")"
    r" p99Ms=(" + NUMBER + r") histogramUs=(\S+)"
)
BUCKET = re.compile(
    r"^\s+(?!\[)(\S+)\s+mean\s+(" + NUMBER + r")\s+p95\s+(" + NUMBER + r")"
    r"\s+max\s+(" + NUMBER + r")ms\s+\(\s*(" + NUMBER + r")%\)"
)
STAGE = re.compile(
    r"^\s+\[stage\] (\S+)\s+exclusive mean (" + NUMBER + r")ms p95 (" + NUMBER + r")ms max ("
    + NUMBER + r")ms\s+inclusive mean (" + NUMBER + r")ms"
)
BUDGET = re.compile(r"^\s*\[budget\] (.*)$")
SAMPLES = "ts,peers,proc_cpu_pct,main_thread_cpu_pct,threads,rss_mb,tx_bytes,rx_bytes,tx_kbps,rx_kbps"
WINDOW_SECONDS = 5.0
BUSY_MEAN_MS = 5.0
GOOD_TICKS = 95
GOOD_P95_MS = 40.0
GOOD_DILATION = 0.95
HEADROOM_CAP = 4.0
DEFAULT_K = 0.5


class ParseError(ValueError):
    """A format or value the parser refuses (never silently coerced)."""


def timestamp(text: str) -> float | None:
    match = STAMP.search(text)
    if not match:
        return None
    value = datetime.fromisoformat(match[0].replace("Z", "+00:00"))
    return value.replace(tzinfo=value.tzinfo or timezone.utc).timestamp()


@dataclass
class Window:
    ticks: int
    mean: float
    p95: float
    max: float
    seconds: float = WINDOW_SECONDS
    time: float | None = None
    dilation: float | None = None

    @property
    def busy(self) -> bool:
        return self.mean >= BUSY_MEAN_MS

    @property
    def good(self) -> bool:
        return (
            self.ticks >= GOOD_TICKS
            and self.p95 <= GOOD_P95_MS
            and (self.dilation is None or self.dilation >= GOOD_DILATION)
        )


@dataclass
class Gc:
    seconds: float
    ticks: int
    pause_ms: float
    gen: tuple[int, int, int]
    alloc_mb: str
    alloc_kb_per_tick: str
    heap_mb: str
    worst_pause_ms: float


@dataclass
class Stage:
    name: str
    exclusive_mean: float
    exclusive_p95: float
    exclusive_max: float
    inclusive_mean: float


@dataclass
class Bucket:
    name: str
    mean: float
    p95: float
    max: float
    pct: float


@dataclass
class Parsed:
    windows: list[Window] = field(default_factory=list)
    gc: list[Gc] = field(default_factory=list)
    tidi: list[tuple[float | None, float, float, str]] = field(default_factory=list)
    overruns: list[tuple[float, float, float]] = field(default_factory=list)
    quantiles: list[dict] = field(default_factory=list)
    stages: list[list[Stage]] = field(default_factory=list)
    buckets: list[list[Bucket]] = field(default_factory=list)
    budgets: list[dict[str, str]] = field(default_factory=list)
    notes: list[str] = field(default_factory=list)


def parse_log(text: str) -> Parsed:
    parsed = Parsed()
    seen: dict[float, Window] = {}
    last: Window | None = None
    for raw in text.splitlines():
        # C# log captures prefix every line with an ISO stamp; strip it for the
        # anchored bucket/stage patterns, keep it for the window/dilation times.
        stamp = STAMP.match(raw)
        line = raw[stamp.end():] if stamp else raw
        match = TICK.search(line)
        if match:
            seconds, ticks, label, mean, p95, maximum = match.groups()
            if float(seconds) != WINDOW_SECONDS:
                parsed.notes.append("Ignored non-5s profiler window")
                last = None
                continue
            window = Window(
                ticks=int(ticks),
                mean=float(mean),
                p95=float(p95),
                max=float(maximum),
                time=timestamp(raw),
            )
            scale = re.search(r"\bsim\.timeScale=(" + NUMBER + r")", label)
            if scale:
                window.dilation = float(scale[1])
            if window.time is not None and window.time in seen:
                previous = seen[window.time]
                if (previous.ticks, previous.mean, previous.p95) != (
                    window.ticks,
                    window.mean,
                    window.p95,
                ):
                    raise ParseError("conflicting profiler windows at one timestamp")
                last = previous
                continue
            parsed.windows.append(window)
            parsed.stages.append([])
            parsed.buckets.append([])
            if window.time is not None:
                seen[window.time] = window
            last = window
            continue
        match = GCPROF.search(line)
        if match:
            seconds, ticks, pause, g0, g1, g2, alloc, kb, heap, worst = match.groups()
            parsed.gc.append(
                Gc(float(seconds), int(ticks), float(pause), (int(g0), int(g1), int(g2)),
                   alloc, kb, heap, float(worst))
            )
            continue
        match = TIDI.search(line)
        if match:
            parsed.tidi.append((timestamp(raw), float(match[1]), float(match[2]), match[3]))
            if last is not None:
                last.dilation = float(match[1])
            continue
        match = OVERRUN.search(line)
        if match:
            parsed.overruns.append((float(match[1]), float(match[2]), float(match[3])))
            continue
        match = QUANTILES.search(line)
        if match:
            parsed.quantiles.append(
                {
                    "ticks": int(match[1]),
                    "p50": float(match[2]),
                    "p95": float(match[3]),
                    "p99": float(match[4]),
                    "histogram": match[5],
                }
            )
            continue
        match = STAGE.match(line)
        if match:
            if not parsed.stages:
                parsed.stages.append([])
            parsed.stages[-1].append(
                Stage(match[1], *(float(match[i]) for i in range(2, 6)))
            )
            continue
        match = BUCKET.match(line)
        if match:
            if not parsed.buckets:
                parsed.buckets.append([])
            parsed.buckets[-1].append(Bucket(match[1], *(float(match[i]) for i in range(2, 6))))
            continue
        match = BUDGET.match(line)
        if match:
            parsed.budgets.append(dict(token.split("=", 1) for token in match[1].split() if "=" in token))
            continue
    return parsed


def read_samples(path: Path) -> list[tuple[float, float]]:
    """C# 10 s samples CSV: the header must match exactly; peers finite, >= 0."""
    samples: dict[float, float] = {}
    with Path(path).open(newline="") as stream:
        reader = csv.DictReader(stream)
        if reader.fieldnames is None or ",".join(reader.fieldnames) != SAMPLES:
            raise ParseError(f"{path}: samples header {reader.fieldnames} != C# columns")
        for row in reader:
            time = timestamp(row["ts"])
            if time is None:
                raise ParseError(f"{path}: samples row without ISO timestamp")
            try:
                value = float(row["peers"])
            except (TypeError, ValueError) as error:
                raise ParseError(f"{path}: peers {row['peers']!r}") from error
            if not math.isfinite(value) or value < 0:
                raise ParseError(f"{path}: peers {value} must be finite and nonnegative")
            if time in samples and samples[time] != value:
                raise ParseError(f"{path}: conflicting peers at one timestamp")
            samples[time] = value
    return sorted(samples.items())


def read_profile_csv(path: Path) -> list[dict]:
    """P600 rows: exact header, one row per bucket per window."""
    header = ["window_start_unix", "window_seconds", "bucket", "count", "mean_ms", "p95_ms",
              "max_ms", "total_ms"]
    rows = []
    with Path(path).open(newline="") as stream:
        lines = [line for line in stream if not line.startswith("#")]
    reader = csv.DictReader(lines)
    if reader.fieldnames != header:
        raise ParseError(f"{path}: profiler CSV header {reader.fieldnames} != P600")
    for row in reader:
        if len(row) != len(header):
            raise ParseError(f"{path}: profiler CSV row width")
        rows.append(row)
    return rows


def players_for_busy(busy: list[Window], samples: list[tuple[float, float]],
                     final_peers: list[int], cli: float | None) -> tuple[float, str]:
    """Nearest sample within 10 s for every busy window, else the finale peers."""
    times = [time for time, _ in samples]
    matched: list[float] = []
    for window in busy:
        if window.time is None or not times:
            break
        assert window.time is not None
        pos = bisect(times, window.time)
        candidates = samples[max(0, pos - 1):pos + 1]
        nearest = min(candidates, key=lambda item: abs(item[0] - window.time))
        if abs(nearest[0] - window.time) > 10:
            break
        matched.append(nearest[1])
    if matched and len(matched) == len(busy):
        return statistics.mean(matched), "samples (nearest within 10s, all busy windows)"
    if final_peers:
        return statistics.mean(final_peers), "gameover-timing (final winner summaries only)"
    if cli is not None and math.isfinite(cli) and cli > 0:
        return cli, "CLI --players"
    raise ParseError("no aligned peers samples or final gameover peers")


def bisect(times: list[float], value: float) -> int:
    low, high = 0, len(times)
    while low < high:
        middle = (low + high) // 2
        if times[middle] < value:
            low = middle + 1
        else:
            high = middle
    return low


def final_peers(text: str) -> list[int]:
    found = []
    for line in text.splitlines():
        match = re.search(r"\[gameover-timing\].*\bwinner=\S+ peers=(\d+)", line)
        if match:
            found.append(int(match[1]))
    return found


def compute(windows: list[Window], samples: list[tuple[float, float]],
            peers: list[int], k: float = DEFAULT_K, factor: float = 1.0,
            cli_players: float | None = None) -> dict:
    """AIX core (allegiance-index.py:compute), independently re-derived."""
    busy = [window for window in windows if window.busy]
    if not busy:
        raise ParseError("no busy 5s tickprof windows (mean >= 5ms)")
    players, source = players_for_busy(busy, samples, peers, cli_players)
    quality = sum(window.good for window in busy) / len(busy)
    median = statistics.median(window.p95 for window in busy)
    if median <= 0:
        raise ParseError("busy-window p95 must be positive")
    headroom = min(HEADROOM_CAP, GOOD_P95_MS / median)
    aix = players * quality * headroom**k * factor
    return {
        "aix": aix,
        "players": players,
        "players_source": source,
        "quality": quality,
        "headroom": headroom,
        "k": k,
        "factor": factor,
        "median_p95_ms": median,
        "windows": len(windows),
        "busy_windows": len(busy),
        "good_windows": sum(window.good for window in busy),
        "dilation_windows": sum(window.dilation is not None for window in busy),
    }
