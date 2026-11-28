"""Summarize a completed opening. Redirect the proof's console to MATCH/server.log."""
import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path
import re


def summarize(directory):
    samples = [json.loads(line) for line in (directory / "samples.jsonl").read_text().splitlines()]
    final = {row["side"]: row for row in samples if row["stage"] == "Over"}
    if len(final) != 2:
        raise ValueError("missing terminal samples for both sides")

    screens = defaultdict(set)
    for log in directory.glob("err.worker-*.log"):
        with log.open() as worker:
            for line in worker:
                if match := re.match(r"\[home-departure\] screen side=(\d+) ship=(\d+)", line):
                    screens[int(match[1])].add(int(match[2]))

    screen_ids = set().union(*screens.values())
    pod_screens = set()
    fighting_screens_crossed = set()
    seated = {}
    casualties = {}
    losses = defaultdict(Counter)
    exits = defaultdict(Counter)
    crossed = set()
    deadline = None
    seed = None
    for line in (directory / "server.log").open():
        if line.startswith("[sideselect]"):
            seat = re.search(r"'mcp-(?:w\d+-)?b\d+-\d+' chose side (\d+) \(ship (\d+)\)", line)
            if seat:
                side, ship = map(int, seat.groups())
                seated[ship] = side
        elif line.startswith("[warp] ship "):
            warp = re.search(r"ship (\d+) crossed from .*? \((\d+)\) to .*? via warp (\d+)", line)
            if warp:
                ship, sector, mouth = map(int, warp.groups())
                side = seated.get(ship)
                if side in final and sector == final[side]["homeSector"]:
                    if ship in screen_ids and ship not in pod_screens:
                        fighting_screens_crossed.add(ship)
                    if ship not in crossed:
                        crossed.add(ship)
                        exits[side][mouth] += 1
        elif line.startswith("[kill]"):
            hit = re.search(r"ship (\d+) side (\d+) (killed|podded) by .* via (\w+).* dmgtype \d+ sector (\d+)", line)
            if hit:
                ship, side, outcome, kind, sector = hit.groups()
                casualties[int(ship)] = (int(side), int(sector), outcome, kind)
                if int(ship) in screen_ids and outcome == "podded":
                    pod_screens.add(int(ship))
        elif pod_screens and line.startswith("[pod-trip] {"):
            trip = json.loads(line.removeprefix("[pod-trip] "))
            pod_screens.discard(trip["Ship"])
        elif line.startswith("[scoring]"):
            score = re.search(r"(?:victim )?ship (\d+) (death|ejection) \+1 \(player peer\)", line)
            if score and int(score[1]) in seated:
                ship = int(score[1])
                side, sector, outcome, kind = casualties.pop(ship)
                if sector == final[side]["homeSector"]:
                    assert (outcome == "killed") == (score[2] == "death")
                    losses[side][score[2], kind] += 1
        elif line.startswith("[matchup]") and seed is None:
            seed = int(re.search(r"match=1 seed=(\d+)", line)[1])
        elif line.startswith("[finale] deadline"):
            deadline = line.split(" epoch=")[0].strip()

    ready = None
    heartbeats = 0
    failures = 0
    with (directory / "driver.jsonl").open() as stream:
        for line in stream:
            row = json.loads(line)
            if row["type"] == "ready":
                ready = row
            if row["type"] == "health":
                heartbeats += 1
                failures += not row["healthy"]
    if ready is None or not heartbeats or failures:
        raise ValueError(f"ready receipt present: {ready is not None}, {failures} unhealthy of {heartbeats} heartbeats")
    result = {"seed": seed, "end": deadline, "workers": len(ready["pids"]), "sides": []}
    for label in ("sideA", "sideB"):
        receipt = ready["scenario"][label]
        side = receipt["side"]
        if receipt["failed"] or receipt["spawned"] != receipt["requested"]:
            raise ValueError(f"incomplete side {side}: {receipt}")
        result["sides"].append({
            **final[side], "admitted": receipt["spawned"], "firstMouths": dict(exits[side]),
            "screenAssigned": len(screens[side]), "screenCrossed": len(screens[side] & crossed),
            "screenFightersCrossed": len(screens[side] & fighting_screens_crossed),
            "homeEjections": sum(n for (score, _), n in losses[side].items() if score == "ejection"),
            "homeDeaths": sum(n for (score, _), n in losses[side].items() if score == "death"),
            "homeLosses": {f"{score}-{kind}": n for (score, kind), n in sorted(losses[side].items())},
        })
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("match", type=Path)
    print(json.dumps(summarize(parser.parse_args().match), indent=2))
