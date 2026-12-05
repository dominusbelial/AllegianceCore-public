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
if review.get('commandViewB'):
    def lower(value):
        if isinstance(value,dict):return {key.lower():lower(item) for key,item in value.items()}
        if isinstance(value,list):return [lower(item) for item in value]
        return value
    assert not review['errors'],review['errors']
    models=review.get('dockedModels',False)
    scenes=['docked-command'] if models else ['three-quarter','top-down','drag-group','ordered','drone-follow','drone-cockpit','docked-command']
    expected={f'{scene}-{style}-{width}' for scene in scenes for style in ['Classic','Modern'] for width in [1920,800]}
    assert {c['id'] for c in review['captures']}==expected,'Incomplete command view matrix'
    assert len(review['captures'])==len(expected)
    if not models:
        assert len(review['viewDeliveries'])==4 and all(d['realWire'] for d in review['viewDeliveries']) and any(d['moved'] for d in review['viewDeliveries'])
    groups={}
    for case in review['captures']:
        name=case['id'];native=lower(case['desktop']['commands']);web=lower(case['info'])
        assert native['cameramode']==web['cameramode'],name
        assert native['rendersector']==web['rendersector'],name
        expectedMode={'drone-follow':'DroneFollow','drone-cockpit':'DroneCockpit'}.get(case['scene'],'Command')
        assert native['cameramode']==expectedMode,(name,'wrong scene camera')
        if expectedMode=='Command':assert native['topdown']==web['topdown']==(case['scene']!='three-quarter'),name
        for field in ['lines','wing','column','verb']:
            assert native[field]==web[field],(name,field)
        # Each real pilot excludes itself and can select the other human.
        # Exact same-own-id selection equality is separately covered headlessly.
        nativeGroup=sorted('other-human' if id==review['pilots']['webId'] else str(id) for id in native['group'])
        webGroup=sorted('other-human' if id==review['pilots']['desktopId'] else str(id) for id in web['group'])
        assert nativeGroup==webGroup,(name,'group recipients')
        cameraFields=['cameraeye','view','projection','viewport']
        sameCamera=all(native['radar'][field]==web['radar'][field] for field in cameraFields)
        if case['scene'] not in ['drone-follow','drone-cockpit']:
            assert sameCamera,(name,'camera numbers differ')
        if case['scene']=='docked-command':assert native['stationid']==web['stationid'] and web['stationid']>=0
        if models:
            assert web['models']['rocks']>0 and web['models']['meshes']>0 and web['models']['pending']==0,(name,'models missing')
        pair=destination/(name+'.png')
        subprocess.run([sys.executable,'tools/p1063-pair-images.py',str(pair),'--height',str(case['height']),
            str(source/'desktop'/(name+'.png')),str(source/'browser-captures'/(name+'.png'))],check=True)
        group=groups.setdefault(f"{case['style']}-{case['width']}",{'style':case['style'],'widthPerHead':case['width'],'height':case['height'],'cases':[]})
        fields=['cameramode','commandview','topdown','focus','distance','group','lines','wing','column','verb','stationid','rendersector']
        group['cases'].append({'scene':case['scene'],'pair':pair.name,'sha256':hashlib.sha256(pair.read_bytes()).hexdigest(),
            'sameCamera':sameCamera,'sameCommandFields':True,'selectionEquivalentWithPilotIdentity':True,'desktopUtc':native['utc'],'browserUtc':web['utc'],
            'captureGapMs':round((datetime.fromisoformat(web['utc'])-datetime.fromisoformat(native['utc'])).total_seconds()*1000,3),
            'desktop':{key:native.get(key) for key in fields},'browser':{key:web.get(key) for key in fields}})
        if models:
            group['cases'][-1]['browserModels']={key:web['models'][key] for key in ['rocks','ships','meshes','standins','pending']}
    summary={'slice':'Commands B','layout':'desktop | browser','browserVersion':review['browser'],'pageErrors':review['errors'],
        'cases':len(expected),'pilots':review['pilots'],'deliveries':review.get('viewDeliveries',[]),'groups':[]}
    for name,group in groups.items():
        file='captures-'+name+'.json';(destination/file).write_text(json.dumps(group,separators=(',',':'))+'\n');summary['groups'].append(file)
    (destination/'captures.json').write_text(json.dumps(summary,separators=(',',':'))+'\n')
    sys.exit(0)

if review.get('slice') == 'Commands':
    def normalize_commands(value):
        if isinstance(value,dict): return {key.lower():normalize_commands(item) for key,item in value.items()}
        if isinstance(value,list): return [normalize_commands(item) for item in value]
        return value
    assert not review['errors'],review['errors']
    expected={f'{scene}-{style}-{width}' for scene in ['received','accepted','commandee','issued','ripcord']
              for style in ['Classic','Modern'] for width in [1920,800]}
    assert {case['id'] for case in review['captures']}==expected,'Incomplete/duplicated command matrix'
    assert len(review['captures'])==20
    assert review['acknowledgement']['seenByDesktop'] and review['delivery']['realWire']
    groups={}
    for case in review['captures']:
        name=case['id'];native=normalize_commands(case['desktop']['commands']);web=normalize_commands(case['info'])
        assert native['sectorid']==web['sectorid']
        for field in ['cameraeye','view','projection','viewport']:
            assert native['radar'][field]==web['radar'][field],(name,field)
        assert web['radar']['viewport']=={'width':case['width'],'height':case['height']}
        assert native['arrows']==web['arrows'],(name,'arrows')
        assert native['turret']==web['turret'] and native['leader']==web['leader'],name
        if case['scene']=='received':assert native['queued']==web['queued'] and web['queued']
        if case['scene']=='accepted':assert native['accepted']==web['accepted'] and web['accepted']
        if case['scene']=='ripcord':assert native['ripcord'] and web['ripcord'] and native['ripcordactive'] and web['ripcordactive']
        pair=destination/(name+'.png')
        subprocess.run([sys.executable,'tools/p1063-pair-images.py',str(pair),'--height',str(case['height']),
            str(source/'desktop'/(name+'.png')),str(source/'browser-captures'/(name+'.png'))],check=True)
        group=groups.setdefault(f"{case['style']}-{case['width']}",{'style':case['style'],'widthPerHead':case['width'],
            'height':case['height'],'sameCamera':True,'sameArrows':True,'cases':[]})
        fields=['queued','accepted','current','commandee','label','ripcord','ripcordactive','turret','leader']
        group['cases'].append({'scene':case['scene'],'pair':pair.name,'sha256':hashlib.sha256(pair.read_bytes()).hexdigest(),
            'desktopUtc':native['utc'],'browserUtc':web['utc'],
            'captureGapMs':round((datetime.fromisoformat(web['utc'])-datetime.fromisoformat(native['utc'])).total_seconds()*1000,3),
            'arrows':web['arrows'],'desktop':{k:native[k] for k in fields},'browser':{k:web[k] for k in fields}})
    summary={'slice':'Commands','layout':'desktop | browser','browserVersion':review['browser'],'pageErrors':review['errors'],
        'cases':20,'pilots':review['pilots'],'acknowledgement':review['acknowledgement'],'delivery':review['delivery'],
        'ripcordAnchor':review['ripcordAnchor'],'optional':review['optional'],'groups':[]}
    for name,group in groups.items():
        file='captures-'+name+'.json';(destination/file).write_text(json.dumps(group,separators=(',',':'))+'\n');summary['groups'].append(file)
    (destination/'captures.json').write_text(json.dumps(summary,separators=(',',':'))+'\n')
    sys.exit(0)

c2 = review.get("slice") == "C2"
c3 = review.get("slice") == "C3"
c4 = review.get("slice") == "C4"
radar = review.get("slice") == "Radar"
assert len(review["captures"]) == ((20 if review.get("lastBase",{}).get("reached") else 16) if c4 else 16 if radar or c3 else 28 if c2 else 20)
if c4:
    assert "lastBase" in review, "C4 run did not complete its lifecycle matrix"
    scenes=["flying","hit","pod","death"] + (["last-base"] if review["lastBase"]["reached"] else [])
    expected={f"{scene}-{style}-{width}" for scene in scenes for style in ("Classic","Modern") for width in (1920,800)}
    assert {case["id"] for case in review["captures"]} == expected, "Incomplete or duplicated C4 cases"
assert not review.get("missing")
assert not review["errors"]
receipt = {"layout": "desktop | browser", "browserVersion": review["browser"],
           "slice": "C4" if c4 else "C3" if c3 else "Radar" if radar else "C2" if c2 else "C1", "pageErrors": review["errors"], "cases": []}
if radar:
    receipt["radar"] = {"camerasByViewport": {}, "countsByMode": {}}


def normalize(value):
    if isinstance(value, dict):
        return {key.lower(): normalize(item) for key, item in value.items()}
    if isinstance(value, list):
        return [normalize(item) for item in value]
    return value


for case in review["captures"]:
    name, browser, desktop = case["id"], case["browser"] if c4 else case["info"], case["desktop"]
    request = desktop["request"]
    assert browser["sectorId"] == desktop["SectorId"]
    viewport = ({"width":case["width"],"height":case["height"]} if c4 and browser["radar"] is None else browser["radar"]["viewport"]) if c3 or c4 else browser["viewport"]
    assert viewport["width"] == request["width"]
    assert viewport["height"] == request["height"]
    if c4:
        native = normalize(desktop["c4"]); web = normalize(browser)
        if native["radar"] is not None and web["radar"] is not None:
            for key in ("cameraeye", "view", "projection", "viewport"):
                assert native["radar"][key] == web["radar"][key], (name,key)
        assert native["ghost"] == web["ghost"], name
        if native["hudrendered"] and web["hudrendered"]:
            for key in ("flight","instruments","pod","death","instruction"):
                assert native[key] == web[key], (name,key)
        if name.startswith("last-base-"):
            assert native["objectives"] and native["objectives"] == web["objectives"], name
        if name.startswith("pod-"):
            assert native["pod"] and web["pod"]
        if name.startswith("death-"):
            assert native["drawndeath"] and web["drawndeath"] and web["ghost"]
        if name.startswith("hit-"):
            assert native["hit"] and web["hit"]
    elif c3:
        native = normalize(desktop["chat"])
        web = normalize(browser)
        for key in ("cameraeye", "view", "projection", "viewport"):
            assert native["radar"][key] == web["radar"][key], (name,key)
        assert native["signature"] == web["signature"],name
        assert native["chat"]["lines"] == web["chat"]["lines"],name
        assert native["ordinary"] == web["ordinary"],name
        if name.startswith("compose-"):
            for key in ("input","recipient","composestate","composing"):
                assert native["chat"][key] == web["chat"][key],(name,key)
    elif radar:
        native = normalize(desktop["radar"])
        web = normalize(browser)
        for key in ("cameraeye", "view", "projection", "mode"):
            assert native[key] == web[key], (name, key)
        assert native["viewport"] == web["viewport"], name
    elif c2:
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
    if c4:
        common.update({"sameCamera":web["radar"] is not None,"desktopScreen":native["screen"],"browserScreen":web["screen"],"desktopDrawnDeath":native["drawndeath"],"browserDrawnDeath":web["drawndeath"],"flight":web["flight"],"instruments":web["instruments"],
            "pod":web["pod"],"death":web["death"],"ghost":web["ghost"],"hit":web["hit"],
            "instruction":web["instruction"],"desktopOxygen":native["frame"]["oxygensecondsremaining"] if native["frame"] else None,
            "browserOxygen":web["frame"]["oxygensecondsremaining"] if web["frame"] else None,"objectives":web["objectives"]})
    elif c3:
        common.update({"sameCamera":True,"signature":web["signature"],"sameChatLines":True,
            "lines":web["chat"]["lines"],"desktopColours":native["chat"]["linecolors"],"browserColours":web["chat"]["linecolors"],
            "desktopOrdinary":native["ordinary"],"browserOrdinary":web["ordinary"],
            "compose":{"input":web["chat"]["input"],"recipient":web["chat"]["recipient"],"state":web["chat"]["composestate"]}})
    elif radar:
        # Common live inputs are identical throughout this matrix. Retain them
        # once, and fail rather than silently compressing unequal receipts.
        shared = receipt["radar"]
        for key in ("desktopSector", "browserSector", "desktopStation", "browserStation"):
            value = common.pop(key)
            assert shared.setdefault(key, value) == value, (name, key)
        for key, value in (("desktopOwnPosition", desktop["radar"]["ownPosition"]),
                           ("browserOwnPosition", browser["ownPosition"])):
            assert shared.setdefault(key, value) == value, (name, key)
        camera = {key: browser[key] for key in ("cameraEye", "view", "projection")}
        viewport = f'{request["width"]}x{request["height"]}'
        assert shared["camerasByViewport"].setdefault(viewport, camera) == camera
        assert desktop["radar"]["counts"] == browser["counts"], name
        assert shared["countsByMode"].setdefault(browser["mode"], browser["counts"]) == browser["counts"]
        native_target = next(c for c in native["contacts"] if c["selected"])
        web_target = next(c for c in web["contacts"] if c["selected"])
        for key in ("kind", "name", "x", "y", "screenradius", "distancetoedge"):
            assert native_target[key] == web_target[key], (name, key)
        target = {"id": request["stationId"], "name": web_target["name"],
                  "desktopRange": native_target["range"], "browserRange": web_target["range"]}
        assert shared.setdefault("selectedStation", target) == target
        common.update({"mode": browser["mode"], "sameCamera": True, "sameCounts": True})
    elif c2:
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
if c4:
    groups = {}
    for case in receipt.pop("cases"):
        _, style, width = case["case"].rsplit("-", 2)
        groups.setdefault(f"{style}-{width}", {"style":style,"widthPerHead":case["widthPerHead"],
            "height":case["height"],"cases":[]})["cases"].append(case)
    receipt["groups"] = []
    for name, group in groups.items():
        file = "captures-" + name + ".json"
        (destination/file).write_text(json.dumps(group,separators=(",",":"))+"\n")
        receipt["groups"].append(file)
    receipt["lastBase"] = review.get("lastBase")
    receipt["events"] = {"baseDestroyed":review.get("baseDestroyed",{}).get("details"),
        "eject":[dict(ship=e["ship"],**e["details"]) for e in review.get("eject",[])],
        "death":[dict(ship=e["ship"],**e["details"]) for e in review.get("death",[])]}
if c3:
    # Keep reviewed evidence small: four independently readable viewport/style
    # receipts, with repeated text/colour/tip values interned within each one.
    groups = {}
    for case in receipt.pop("cases"):
        _, style, width = case["case"].rsplit("-", 2)
        group = groups.setdefault(f"{style}-{width}", {"widthPerHead": case["widthPerHead"],
            "height": case["height"], "desktopSector": case["desktopSector"], "browserSector": case["browserSector"],
            "signature": case["signature"], "sameCamera": True, "sameChatLines": True,
            "lines": [], "colours": [], "tips": [], "cases": []})
        def intern(pool, value):
            if value not in pool: pool.append(value)
            return pool.index(value)
        row = {key: case[key] for key in ("case", "pair", "desktopUtc", "browserUtc", "captureGapMs", "sha256", "compose")}
        row["lines"] = [intern(group["lines"], value) for value in case["lines"]]
        for head in ("desktop", "browser"):
            row[head + "Colours"] = [intern(group["colours"], value) for value in case[head + "Colours"]]
            row[head + "Ordinary"] = intern(group["tips"], case[head + "Ordinary"])
        group["cases"].append(row)
    receipt["groups"] = []
    for name, group in groups.items():
        file = "captures-" + name + ".json"
        (destination / file).write_text(json.dumps(group, separators=(",", ":")) + "\n")
        receipt["groups"].append(file)
    receipt["wireEvidence"] = {
        "probe": review["probe"]["details"], "probeDestroyed": review["probeDestroy"]["details"],
        "kill": [dict(ship=entry["ship"], **entry["details"]) for entry in review["kill"]],
        "delivery": review["delivery"], "composeNeutral": review["composeNeutral"],
        "chatControls": review["chatControls"],
        "quickChatOpenedAndCancelled": review["quickChatOpenedAndCancelled"]}
    first, last = review["captures"][0], review["captures"][-1]
    web, native = normalize(first["info"]), normalize(first["desktop"]["chat"])
    receipt["camera"] = {"eye": web["radar"]["cameraeye"], "view": web["radar"]["view"], "projections": {}}
    receipt["pilots"] = {"desktop": {"ship": native["shipid"], "position": native["radar"]["ownposition"]},
        "browser": {"ship": web["shipid"], "position": web["radar"]["ownposition"]}}
    for case in review["captures"]:
        radar_info = normalize(case["info"])["radar"]
        assert receipt["camera"]["eye"] == radar_info["cameraeye"]
        assert receipt["camera"]["view"] == radar_info["view"]
        viewport = radar_info["viewport"]
        size = f'{viewport["width"]}x{viewport["height"]}'
        assert receipt["camera"]["projections"].setdefault(size, radar_info["projection"]) == radar_info["projection"]
    web, native = normalize(last["info"]), normalize(last["desktop"]["chat"])
    victims = {entry["ship"] for entry in review["kill"]}
    receipt["wireEvidence"]["creditedDeaths"] = [entry for entry in web["kills"] if entry["shipid"] in victims and entry["bdeathcredit"]]
    assert {entry["shipid"] for entry in receipt["wireEvidence"]["creditedDeaths"]} == victims
    messages = []
    for text in ["P1127 browser team", "P1127 browser all", "P1127 browser wing", "P1127 browser sector",
                 "P1127 composing wads / gm", "P1127 desktop all", "P1127 desktop team"]:
        browser_message = next(entry for entry in web["rawchats"] if entry["message"] == text)
        desktop_message = next(entry for entry in native["rawchats"] if entry["message"] == text)
        assert browser_message == desktop_message, text
        messages.append({"text": text, "sender": browser_message["sidsender"], "target": browser_message["chattarget"],
            "recipient": browser_message["oidrecipient"], "bothHistories": True})
    receipt["wireEvidence"]["messages"] = messages
(destination / "captures.json").write_text(json.dumps(receipt, indent=None if radar or c3 else 2, separators=(",", ":") if radar or c3 else None) + "\n")
