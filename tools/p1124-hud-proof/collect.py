#!/usr/bin/env python3
"""Pair completed live captures and retain only sanitized C1/C2 evidence."""
import hashlib
from datetime import datetime
import json
import subprocess
import sys
from pathlib import Path

source, destination = map(Path, sys.argv[1:3])
destination.mkdir(parents=True, exist_ok=True)
review = json.loads((source / "review.json").read_text())
c2 = review.get("slice") == "C2"
assert len(review["captures"]) == (28 if c2 else 20)
assert not review.get("missing")
assert not review["errors"]
receipt = {"layout": "desktop | browser", "browserVersion": review["browser"],
           "slice": "C2" if c2 else "C1", "pageErrors": review["errors"], "cases": []}


def normalize(value):
    if isinstance(value, dict):
        return {key.lower(): normalize(item) for key, item in value.items()}
    if isinstance(value, list):
        return [normalize(item) for item in value]
    return value


for case in review["captures"]:
    name, browser, desktop = case["id"], case["info"], case["desktop"]
    request = desktop["request"]
    assert browser["sectorId"] == desktop["SectorId"]
    assert browser["viewport"]["width"] == request["width"]
    assert browser["viewport"]["height"] == request["height"]
    if c2:
        assert normalize(browser["target"]) == normalize(desktop["targetHud"]["target"])
        assert browser["pane"]["present"] and desktop["targetHud"]["pane"]["Present"]
    else:
        assert normalize(browser["map"]) == normalize(desktop["map"])
    if name.startswith("inventory-"):
        assert browser["inventoryVisible"] and desktop["info"]["InventoryVisible"]
        assert browser["inventorySlide"] >= .999 and desktop["info"]["InventorySlide"] >= .999
    if name.startswith("clock-"):
        assert browser["gameStateVisible"]
    if name.startswith("notice-"):
        for tips in (browser["consoleText"]["ordinaryTips"], desktop["info"]["ConsoleText"]["OrdinaryTips"]):
            assert any("NEW COMMAND RECEIVED" in tip for tip in tips)
    pair = destination / (name + ".png")
    subprocess.run([sys.executable, "tools/p1063-pair-images.py", str(pair),
                    "--height", str(request["height"]),
                    str(source / "desktop" / (name + ".png")),
                    str(source / "browser-captures" / (name + ".png"))], check=True)
    common = {
        "case": name, "pair": pair.name, "widthPerHead": request["width"],
        "height": request["height"], "desktopUtc": desktop["utc"],
        "browserUtc": browser["utc"], "desktopSector": desktop["SectorId"],
        "browserSector": browser["sectorId"], "desktopStation": desktop["StationId"],
        "browserStation": browser["stationId"],
        "captureGapMs": (datetime.fromisoformat(browser["utc"]) - datetime.fromisoformat(desktop["utc"])).total_seconds() * 1000,
        "sha256": hashlib.sha256(pair.read_bytes()).hexdigest()}
    if c2:
        keys = ["target", "pane", "bracket", "bearing", "lockBracket", "lead", "aim",
                "velocity", "reference", "preview", "missileTrack", "lockState", "parts", "buyAcks"]
        native = normalize(desktop["targetHud"])
        web = normalize(browser)
        common.update({"sameSelectedTarget": True,
            "desktopTargetHud": {k: native[k.lower()] for k in keys},
            "browserTargetHud": {k: browser[k] for k in keys},
            "unequalLiveFields": [k for k in keys if native[k.lower()] != web[k.lower()]]})
    else:
        common.update({"desktopInfo": desktop["info"], "desktopMap": desktop["map"],
            "browserMap": browser["map"], "equalMapSites": True,
            "unequalLiveInfoFields": [key for key, value in normalize(desktop["info"]).items()
                                     if value != normalize(browser).get(key)],
            "browserInfo": {k: browser[k] for k in ["consoleText", "notices", "cargo", "parts", "clock", "countdown",
                "inventory", "inventoryVisible", "inventorySlide", "gameStateVisible"]}})
    receipt["cases"].append(common)
(destination / "captures.json").write_text(json.dumps(receipt, indent=2) + "\n")
