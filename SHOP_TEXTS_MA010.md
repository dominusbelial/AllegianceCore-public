# MA-010, MA-011: "What is this for?" in the shop

Base: `d6e92b095` (integration), branch `claude/MA010`. Changes are left uncommitted in the working tree.
**No experienced player has read the sentences yet.** That is what the table below is for.

## What a player sees

A new option, **Options → Visuals → What is this for?** (`--visuals hangar.itemPurpose=on`), off by default. With it on, the
bottom line of the shop says in one sentence when to pick the ship or part you point at:

![A gun, Modern](docs/reports/MA010_assets/gun-1920x1080-modern.jpg)

- It follows the mouse. With the keyboard or a gamepad it follows the selected row, and after a tap it shows the item you
  tapped. Whatever you used last wins.
- For a slot it describes the part in it. An empty slot, "empty" in a part list, and an item without a sentence show nothing.
- It works on ships you cannot buy yet, so a new player can see what they are for.
- Nothing else on the screen moves: the line uses the empty rest of the bottom band.

More pictures: [a missile, Classic](docs/reports/MA010_assets/missile-1920x1080-classic.jpg),
[a ship, Modern](docs/reports/MA010_assets/ship-1920x1080-modern.jpg). In an 800x600 window:
[gun](docs/reports/MA010_assets/gun-800x600-classic.jpg), [the same with the option off](docs/reports/MA010_assets/gun-flag-off-800x600-classic.jpg),
[missile](docs/reports/MA010_assets/missile-800x600-modern.jpg), [ship](docs/reports/MA010_assets/ship-800x600-classic.jpg),
[the longest sentence this shop can show](docs/reports/MA010_assets/longest-in-shop-800x600-modern.jpg).

**Limits.** Only the Loadout V2 screen (the default) shows it; the old shop does not. Only the Iron Coalition has sentences. A
part that other factions also use shows its sentence there too, because it is the same part. Technologies and stations have
texts, but no screen shows them.

## Questions for an experienced player

Rows with a note in the last column of the table are the ones to read first. The most important:

1. **Mines.** In this core a Prox Mine lasts 15 to 21 seconds and a Mine Pack 5. So the texts say "it lasts seconds", not
   "guard a place with it". Is that how they are used?
2. **EW Galv Blstr:** "small stations". The core gives outposts, refineries and teleports of other factions a weaker armour.
   The Iron Coalition's own stations all have the strong one. Do players know them by another name?
3. **SRM Seismic:** "Destroys asteroids, so that nobody can mine or build there." Is that the use?
4. **Retro Booster:** "Pushes you backwards, so you can move away while your guns still face the enemy." Is that the use?
5. **EW Disruptor 3:** the original's text promises a 5 m blast, but the core has none. The sentence leaves it out.

One item has no sentence: the technology **Weedcore 03**. It is a note by the core's authors and gives nothing.

## How a sentence is kept true

- Each sentence is stored with the claims it makes, such as `dmg.shield = 3 * dmg.light`. A tool checks them against the
  core and writes the check table `docs/shop-texts/iron-coalition.tsv`. How to edit: `docs/shop-texts/README.md`.
- If the core changes, a test names each sentence to read again, with the old and the new numbers.
- The game checks the claims against the core it has loaded, and hides a sentence that is not true there. This matters
  today: the training core differs. Its Troop Transport has guns, for example, so "It has no guns" is not shown there.
- A check proves the numbers, not the advice. "Good for an escort" is a reading of the numbers, and is marked where I was unsure.

## Where the brief or the plan and the code differ

- The brief asks for a key that survives a core edit. A name alone is not enough: eleven factions have a "Scout", and the
  Iron Coalition can own two parts named "Retro Booster". So a name is looked up among the things this faction can own, and
  the second one is `Retro Booster #2`.
- `ma019-look-proof`'s client helper got one optional argument (the faction), so that the new proof tool can use it.
- I did not change the status of MA-010 and MA-011 in the plan. MA-011 asks for a second experienced player first.

## Checks

- `dotnet build AllegianceCore.slnx`: 0 warnings, 0 errors. `tools/build-tools.sh`: all 268 tools build.
- The 13 new tests pass 3 times out of 3 alone.
- One fast suite, 20,454 tests: **4 failed**. Two are the known picture mismatch of `P1091HudOverlapTests`, with the same
  hashes as before this work; they also fail alone. The other two are server tests that pass 3/3 alone. One of these
  (`P865StationDockTechTests.Dock_restock...`) was not in `docs/TEST_FLAKES.md` yet, and I did not look for its cause.
  59 tests took longer than the time limit on the busy machine; I reran only the shop's own (pass 3/3).
- The real client at 800x600, 1280x720, 1920x1080 and 3840x2160, in both HUD styles, with software graphics. A sentence of
  90 characters fits at each size, and switching the option changes only the sentence's own line of the picture. The first
  run found that it did *not* fit at 800x600; the text is now a little smaller.
- **Not done:** the browser version builds and its tests pass, but I did not open the shop in a browser. The Jet HUD has the
  line too, but I did not take a picture. Touch and gamepad are checked by a test, not with a device.
  `scripts/publish-guard.sh` reads only commits; I searched the new files for home paths, emails and IP addresses by hand.

## All sentences

The third column has the numbers of `PCore001.igc`. `x@Item` means that number of another item; `dmg.*` is damage after the
armour table (per second for guns, per hit for missiles); `fits:`, `on:` and `opens:` are 1 for yes and 0 for no. Files in
brackets are the original's code, under `Allegiance/src/`.

### Ships

| Item | Sentence | The core says | Unsure |
|---|---|---|---|
| Scout | For exploring: sees far, lays probes and mines, repairs friends. Breaks easily. | scan 2400 > scan@Enh Fighter 700; fits:EWS Probe 1 = 1; fits:Prox Mine 1 = 1; fits:ER Nanite 1 = 1; hull 200 < hull@Enh Fighter 350 |  |
| Adv Scout | Better version of Scout: sees farther, flies faster and carries more. | scan 3000 > scan@Scout 2400; speed 180 > speed@Scout 160; missiles 15 > missiles@Scout 10; packs 2 >= packs@Scout 2 |  |
| Hvy Scout | Better version of Adv Scout: tougher, and it takes the quick-loading (QL) missiles. | hull 250 > hull@Adv Scout 225; fits:SRM Dumb 1 QL = 1; fits:SRM Dumb 1 QL@Adv Scout = 0 |  |
| Enh Fighter | For dogfights: three guns, missiles and a shield. It cannot hurt big stations. | guns = 3; missiles 20; fits:Sm Shield 1 = 1; fits:MRM Seeker 1 = 1; fits:SRM Anti-Base 1 = 0; fits:EW Galv Blstr = 0 |  |
| Adv Fighter | Better version of Enh Fighter: faster, tougher, and it can take the Galv Blstr. | speed 120 > speed@Enh Fighter 100; hull 450 > hull@Enh Fighter 350; fits:EW Galv Blstr = 1 |  |
| Fighter/Bomber | Attacks stations like a bomber but turns like a fighter; slow without a booster. | fits:SRM Anti-Base 1 = 1; turn 60 = turn@Enh Fighter 60; turn 60 > turn@Bomber 20; speed 70 < speed@Enh Fighter 100; hull 450 < hull@Bomber 800; fits:Lt Booster 1 = 1; fits:Crs Booster = 1 |  |
| Lt Interceptor | Defends near home against fighters and bombers. Sees little and cannot teleport. | scan 400 = min(scan) 400; cannotteleport = 1; hull 600 > hull@Enh Fighter 350; fits:PW Mini-Gun 1 = 1; fits:Sm Shield 1 = 0 (Igc/common.cpp:752, 796-798) | "When to use it" is my reading of the numbers. |
| Interceptor | Better version of Lt Interceptor: faster, tougher and with fuel for longer boosts. | speed 80 > speed@Lt Interceptor 75; hull 700 > hull@Lt Interceptor 600; fuel 15 > fuel@Lt Interceptor 12 |  |
| Hvy Interceptor | Better version of Interceptor: a third gun, faster and tougher. | guns 3 > guns@Interceptor 2; speed 90 > speed@Interceptor 80; hull 750 > hull@Interceptor 700 |  |
| Stealth Fighter | For ambushes: hard to see, can cloak, and has the gun for miners and builders. | signature 0.5 = min(signature) 0.5; fits:Sig Cloak 1 = 1; fits:EW Utl Can 1 = 1; hull 150 = min(hull) 150 (Igc/shipIGC.h:268-271) |  |
| Adv Stl Fighter | Better version of Stealth Fighter: faster, tougher and with more missiles. | speed 160 > speed@Stealth Fighter 140; hull 200 > hull@Stealth Fighter 150; missiles 30 > missiles@Stealth Fighter 20 |  |
| Stealth Bomber | Sneaks up on stations with a cloak and anti-base missiles; its hull is very weak. | fits:Sig Cloak 1 = 1; fits:SRM Anti-Base 1 = 1; signature 1 < signature@Bomber 2; hull 150 = min(hull) 150 (Igc/shipIGC.h:268-271) |  |
| Stealth Bomber [NG] | Captures a station with nerve gas once its shield is down; a cloak helps to get close. | fits:SRM Nerve Gas = 1; fits:SRM Anti-Base 1 = 0; fits:Sig Cloak 1 = 1 (Igc/missileigc.cpp:480-495) |  |
| Bomber | Destroys stations with anti-base missiles. Slow, so bring gunners and an escort. | fits:SRM Anti-Base 1 = 1; turrets = 2; speed 60 = min(speed) 60; turn 20 < turn@Enh Fighter 60 |  |
| Hvy Bomber | Better version of Bomber: faster, tougher, and takes long-range anti-base missiles. | speed 75 > speed@Bomber 60; hull 1200 > hull@Bomber 800; fits:XRM Anti-Base 1 = 1; fits:XRM Anti-Base 1@Bomber = 0 |  |
| Gunship | Escort for bombers: two strong turrets for gunners. It has no missiles for stations. | turrets = 2; fits:PW SkyCap 1 = 1; fits:PW SkyCap 1@Bomber = 0; speed 80 > speed@Bomber 60; fits:SRM Anti-Base 1 = 0 | "When to use it" is my reading of the numbers. |
| Troop Transport | Captures an enemy station: dock with it once its shield is down. It has no guns. | captures = 1; guns = 0; turrets = 0 (Igc/shipIGC.cpp:849-858) |  |
| Hvy Troop Transport | Better version of Troop Transport: faster, tougher and with more EMP missiles. | speed 75 > speed@Troop Transport 60; hull 975 > hull@Troop Transport 750; missiles 45 > missiles@Troop Transport 15; fits:SRM EMP = 1 |  |
| Corvette | The cheapest capital ship: guards the others against fighters with guns and turrets. | price 2000 < price@Attack Carrier [SR] 2500; price 2000 < price@Frigate 3000; price 2000 < price@Assault Ship 4000; guns = 2; turrets = 2; fits:PW Mini-AC 1 = 1 | "When to use it" is my reading of the numbers. |
| Frigate | Capital ship against stations from far away. It can cloak, but turns very slowly. | fits:XRM Cruise 1 = 1; fits:Hvy Cloak 1 = 1; turn 8 < turn@Bomber 20 (Igc/shipIGC.h:268-271) |  |
| Cruiser | The strongest hull for attacks on stations from far away; everybody sees it coming. | hull 4000 = max(hull) 4000; fits:XRM Cruise 1 = 1; signature 4 = max(signature) 4; fits:Hvy Cloak 1 = 0 |  |
| Devastator | Fires the SkyRip gun, which hurts ships and stations alike. It has no missiles. | fits:EW SkyRip = 1; missiles = 0; turrets = 4 |  |
| Assault Ship | Brings a team to the front: friends can teleport to it, and it can cloak on the way. | allteleporttoit = 1; speed 120 > speed@Frigate 75; fits:Hvy Cloak 1 = 1 (Igc/common.cpp:752, 796-798) |  |
| Attack Carrier [SR] | A flying base: small ships dock to rearm, scouts and fighters can teleport to it. | carrier = 1; smallteleporttoit = 1; teleportstosmall@Scout = 1; teleportstosmall@Enh Fighter = 1; teleportstosmall@Bomber = 0; landsoncarrier@Bomber = 1 (Igc/shipIGC.cpp:1046-1052; Igc/common.cpp:752, 796-798) | The original text says that its shield must be off while others dock. |
| Carrier [SR] | A flying base without guns: small ships dock to rearm, scouts and fighters teleport to it. | carrier = 1; smallteleporttoit = 1; guns = 0; turrets = 0 (Igc/shipIGC.cpp:1046-1052; Igc/common.cpp:752, 796-798) |  |
| Enh Carrier [SR] | Better version of Carrier [SR]: faster, tougher and harder to see. | speed 70 > speed@Carrier [SR] 50; hull 5000 > hull@Carrier [SR] 2000; signature 1.75 < signature@Carrier [SR] 2 |  |
| Miner | Collects Helium-3, which pays your team. It has no guns, so protect it. | miner = 1; guns = 0; turrets = 0 (Igc/shipIGC.h:442) |  |
| Enh Miner | Better version of Miner: faster, tougher and harder to see. | speed 110 > speed@Miner 100; hull 1320 > hull@Miner 1056; signature 1.25 < signature@Miner 1.5 |  |
| Adv Miner | Better version of Enh Miner: faster, tougher and harder to see. | speed 120 > speed@Enh Miner 110; hull 1500 > hull@Enh Miner 1320; signature 1 < signature@Enh Miner 1.25 |  |
| Sm Std Constructor | Flies to a rock and builds there. No guns and slow, so protect it on the way. | builder = 1; guns = 0; speed 60 < speed@Miner 100 |  |
| Sm Enh Constructor | Better version of Sm Std Constructor: faster, tougher and harder to see. | speed 80 > speed@Sm Std Constructor 60; hull 1800 > hull@Sm Std Constructor 1440; signature 1.25 < signature@Sm Std Constructor 1.5 |  |
| Sm Adv Constructor | Better version of Sm Enh Constructor: faster, tougher and harder to see. | speed 100 > speed@Sm Enh Constructor 80; hull 2250 > hull@Sm Enh Constructor 1800; signature 1 < signature@Sm Enh Constructor 1.25 |  |
| Lg Std Constructor | Builds like the small constructor with twice the hull. No guns, so protect it. | builder = 1; guns = 0; hull 2880 = 2 * hull@Sm Std Constructor (2880) |  |
| Lg Enh Constructor | Better version of Lg Std Constructor: faster, tougher and harder to see. | speed 80 > speed@Lg Std Constructor 60; hull 3600 > hull@Lg Std Constructor 2880; signature 1.25 < signature@Lg Std Constructor 1.5 |  |
| Lg Adv Constructor | Better version of Lg Enh Constructor: faster, tougher and harder to see. | speed 100 > speed@Lg Enh Constructor 80; hull 4500 > hull@Lg Enh Constructor 3600; signature 1 < signature@Lg Enh Constructor 1.25 |  |
| Lifepod | Your escape pod when your ship is lost. It has no guns: let a friend pick you up. | pod = 1; guns = 0; rescues@Scout = 1 (Igc/shipIGC.cpp:1033-1042) |  |

### Parts

| Item | Sentence | The core says | Unsure |
|---|---|---|---|
| PW Gat Gun 1 | Everyday gun against scouts and fighters. Weak against shields and capital ships. | dmg.light 32 > dmg.medium 24; dmg.light 32 = 2 * dmg.shield (32); dmg.light 32 = 2 * dmg.superheavy (32); energy = 0 |  |
| PW Gat Gun 2 | Better version of PW Gat Gun 1: more damage. | dps 40 > dps@PW Gat Gun 1 32 |  |
| PW Gat Gun 3 | Better version of PW Gat Gun 2: more damage and a little more range. | dps 50 > dps@PW Gat Gun 2 40; range 660 > range@PW Gat Gun 2 600 |  |
| EW Disruptor 1 | Breaks shields and hurts capital ships. Weak against fighters, miners and builders. | dmg.shield 38.4 = 3 * dmg.light (38.4); dmg.heavy 51.2 = 4 * dmg.light (51.2); dmg.light 12.8 < dmg.light@PW Gat Gun 1 32; dmg.utility 6.4 < dmg.light 12.8 |  |
| EW Disruptor 2 | Better version of EW Disruptor 1: more damage. | dps 16 > dps@EW Disruptor 1 12.8 |  |
| EW Disruptor 3 | Better version of EW Disruptor 2: more damage. | dps 20 > dps@EW Disruptor 2 16; blast 0 | The original text promises a 5 m blast; the core has none. |
| EW Galv Blstr | For small stations, shields and capital ships. It cannot hurt big stations. | dmg.smallbase 280 = 10 * dmg.light (280); dmg.shield 84 = 3 * dmg.light (84); dmg.heavy 112 = 4 * dmg.light (112); dmg.bigbase = 0; dmg.bigbaseshield = 0 | Small stations are outposts, refineries and teleports of other factions; are they known by that name? |
| PW Mini-Gun 1 | Strong against fighters and bombers when you are close. Weak against miners. | dps 50 > dps@PW Gat Gun 1 32; range 400 < range@PW Gat Gun 1 600; dmg.medium 35 > dmg.medium@PW Gat Gun 1 24; dmg.utility 10 < dmg.utility@PW Gat Gun 1 16 |  |
| PW Mini-Gun 2 | Better version of PW Mini-Gun 1: more damage. | dps 64.1026 > dps@PW Mini-Gun 1 50 |  |
| PW Mini-Gun 3 | Better version of PW Mini-Gun 2: more damage. | dps 78.125 > dps@PW Mini-Gun 2 64.1026 |  |
| PW EMP Can 1 | Breaks shields but never hurts a hull, so use it together with another gun. | dmg.shield 72 > dmg.shield@EW Disruptor 1 38.4; dmg.light = 0; dmg.medium = 0; dmg.heavy = 0; dmg.utility = 0 |  |
| PW EMP Can 2 | Better version of PW EMP Can 1: more damage to shields. | dmg.shield 90 > dmg.shield@PW EMP Can 1 72 |  |
| EW Utl Can 1 | The gun for miners and builders. Weak against bombers and capital ships. | dmg.utility 55.0898 = 2 * dmg.light (55.0898); dmg.utility 55.0898 > dmg.utility@PW Gat Gun 1 16; dmg.utility 55.0898 > dmg.utility@EW Sniper 1 14; dmg.medium 13.7725 < dmg.light 27.5449; dmg.superheavy 6.8862 < dmg.light 27.5449 |  |
| EW Utl Can 2 | Better version of EW Utl Can 1: more damage and a little more range. | dps 31.1377 > dps@EW Utl Can 1 27.5449; range 850 > range@EW Utl Can 1 750 |  |
| EW Utl Can 3 | Better version of EW Utl Can 2: more damage. | dps 38.9222 > dps@EW Utl Can 2 31.1377 |  |
| EW Sniper 1 | Hits from far away and hardly gives you away. Weak against miners and builders. | range 1050 > range@EW Utl Can 1 750; range 1050 > range@PW Gat Gun 1 600; signature 0.3 < signature@EW Utl Can 1 2; dmg.utility 14 < dmg.light 28 |  |
| EW Sniper 2 | Better version of EW Sniper 1: more damage and less energy per shot. | dps 36 > dps@EW Sniper 1 28; energy 56 < energy@EW Sniper 1 64 |  |
| ER Nanite 1 | Repairs: shoot at a damaged friend or station. It mends the hull, not the shield. | dmg.light -90 < 0; dmg.utility -90 < 0; dmg.bigbase -90 < 0; range 400 < range@PW Gat Gun 1 600 (Igc/shipIGC.cpp:1244-1251; Igc/stationIGC.cpp:147-156) |  |
| ER Nanite 2 | Better version of ER Nanite 1: repairs faster. | dmg.light -120 < dmg.light@ER Nanite 1 -90 |  |
| ER Nanite 3 | Better version of ER Nanite 2: repairs faster. | dmg.light -150 < dmg.light@ER Nanite 2 -120 |  |
| PW Mini-AC 1 | Against fighters, from farther away than a Gat Gun. Weak against capital ships. | dmg.light 90.3615 > dmg.light@PW Gat Gun 1 32; range 1000 > range@PW Gat Gun 1 600; dmg.heavy 45.1807 < dmg.light 90.3615; dmg.superheavy 22.5904 < dmg.light 90.3615 |  |
| PW Mini-AC 2 | Better version of PW Mini-AC 1: more damage. | dps 99.3976 > dps@PW Mini-AC 1 90.3615 |  |
| PW Mini-AC 3 | Better version of PW Mini-AC 2: more damage. | dps 109.3373 > dps@PW Mini-AC 2 99.3976 |  |
| PW AutoCan 1 | Turret gun against fighters and bombers. It uses less ammo than the SkyCap. | dmg.light 117.9518 > dmg.heavy 58.9759; dmg.medium 100.259 > dmg.heavy 58.9759; ammo 12.0482 < ammo@PW SkyCap 1 16; range 1500 < range@PW SkyCap 1 2000 |  |
| PW AutoCan 2 | Better version of PW AutoCan 1: more damage. | dps 149.2771 > dps@PW AutoCan 1 117.9518 |  |
| PW AutoCan 3 | Better version of PW AutoCan 2: more damage. | dps 186.6265 > dps@PW AutoCan 2 149.2771 |  |
| PW SkyCap 1 | Turret gun that reaches farthest: hits fighters early, also with a near miss. | range = 2000; range 2000 > range@PW AutoCan 1 1500; range 2000 > range@EW SkyRip 1600; blast 10 > 0; dmg.light 120 > dmg.heavy 60 |  |
| PW SkyCap 2 | Better version of PW SkyCap 1: more damage. | dps 150 > dps@PW SkyCap 1 120 |  |
| PW SkyCap 3 | Better version of PW SkyCap 2: more damage. | dps 187.5 > dps@PW SkyCap 2 150 |  |
| EW SkyRip | Hurts everything, even big stations. Best against capital ships and base shields. | dmg.bigbase 298.5074 > 0; dmg.smallbase 447.7612 > 0; dmg.light 298.5074 > 0; dmg.heavy 746.2686 = max(dmg.heavy) 746.2686; dmg.bigbaseshield 597.0149 = 2 * dmg.light (597.0149) |  |
| MRM Quickfire 1 | For fighters close by: locks and reloads very fast, but each hit is small. | lock 0.25 < lock@MRM Seeker 1 2; reload 0.25 = min(reload) 0.25; dmg.light 40 < dmg.light@MRM Seeker 1 60; reach 724 < reach@MRM Seeker 1 1230; turn 344 > turn@MRM Seeker 1 55 |  |
| MRM Quickfire 2 | Better version of MRM Quickfire 1: more damage, a faster lock and tighter turns. | dmg.light 45 > dmg.light@MRM Quickfire 1 40; lock 0.2 < lock@MRM Quickfire 1 0.25; turn 458 > turn@MRM Quickfire 1 344 |  |
| MRM Quickfire 3 | Better version of MRM Quickfire 2: more damage, a faster lock and tighter turns. | dmg.light 50 > dmg.light@MRM Quickfire 2 45; lock 0.15 < lock@MRM Quickfire 2 0.2; turn 573 > turn@MRM Quickfire 2 458 |  |
| MRM Seeker 1 | Against fighters and bombers at medium range: wait for the lock, and it follows them. | lock 2 > 0; leads 0.75 > 0; reach 1230 > reach@SRM Dumbfire 1 900; reach 1230 < reach@LRM Hunter 1 1673; dmg.utility 30 < dmg.light 60 (Igc/magazineigc.cpp:148-172; Igc/missileigc.cpp:386) |  |
| MRM Seeker 2 | Better version of MRM Seeker 1: a faster lock and tighter turns. | lock 1.5 < lock@MRM Seeker 1 2; turn 65 > turn@MRM Seeker 1 55 |  |
| MRM Seeker 3 | Better version of MRM Seeker 2: more damage, more range and a faster lock. | dmg.light 75 > dmg.light@MRM Seeker 2 60; reach 1645 > reach@MRM Seeker 2 1230; lock 1 < lock@MRM Seeker 2 1.5 |  |
| MRM Seek 1 QL | MRM Seeker 1 that reloads twice as fast. | reload@MRM Seeker 1 2 = 2 * reload (2); dmg.light 60 = dmg.light@MRM Seeker 1 60; reach 1230 = reach@MRM Seeker 1 1230 |  |
| MRM Seek 2 QL | MRM Seeker 2 that reloads twice as fast. | reload@MRM Seeker 2 2 = 2 * reload (2); dmg.light 60 = dmg.light@MRM Seeker 2 60; reach 1230 = reach@MRM Seeker 2 1230 |  |
| MRM Seek 3 QL | MRM Seeker 3 that reloads twice as fast. | reload@MRM Seeker 3 2 = 2 * reload (2); dmg.light 75 = dmg.light@MRM Seeker 3 75; reach 1645 = reach@MRM Seeker 3 1645 |  |
| SRM Dumbfire 1 | A hard hit at close range, and no waiting for a lock: fire when the enemy is near. | lock = 0; leads = 0; dmg.light 100 > dmg.light@MRM Seeker 1 60; reach 900 < reach@MRM Seeker 1 1230 (Igc/magazineigc.cpp:148-172; Igc/missileigc.cpp:386) |  |
| SRM Dumbfire 2 | Better version of SRM Dumbfire 1: more damage and more range. | dmg.light 125 > dmg.light@SRM Dumbfire 1 100; reach 1125 > reach@SRM Dumbfire 1 900 |  |
| SRM Dumbfire 3 | Better version of SRM Dumbfire 2: more damage and tighter turns. | dmg.light 150 > dmg.light@SRM Dumbfire 2 125; turn 45 > turn@SRM Dumbfire 2 40 |  |
| SRM Dumb 1 QL | SRM Dumbfire 1 that reloads twice as fast. | reload@SRM Dumbfire 1 2 = 2 * reload (2); dmg.light 100 = dmg.light@SRM Dumbfire 1 100; reach 900 = reach@SRM Dumbfire 1 900 |  |
| SRM Dumb 2 QL | SRM Dumbfire 2 that reloads twice as fast. | reload@SRM Dumbfire 2 2 = 2 * reload (2); dmg.light 125 = dmg.light@SRM Dumbfire 2 125; reach 1125 = reach@SRM Dumbfire 2 1125 |  |
| SRM Dumb 3 QL | SRM Dumbfire 3 that reloads twice as fast. | reload@SRM Dumbfire 3 2 = 2 * reload (2); dmg.light 150 = dmg.light@SRM Dumbfire 3 150; reach 1125 = reach@SRM Dumbfire 3 1125 |  |
| LRM Hunter 1 | Opens a fight from long range: it follows its target. Weak against miners. | lock 2 > 0; reach 1673 > reach@MRM Seeker 1 1230; dmg.light 120 > dmg.light@MRM Seeker 1 60; dmg.utility 60 < dmg.light 120 (Igc/magazineigc.cpp:148-172; Igc/missileigc.cpp:386) | "When to use it" is my reading of the numbers. |
| LRM Hunter 2 | Better version of LRM Hunter 1: more range, a faster lock and tighter turns. | reach 1869 > reach@LRM Hunter 1 1673; lock 1.5 < lock@LRM Hunter 1 2; turn 80 > turn@LRM Hunter 1 70 |  |
| LRM Hunter 3 | Better version of LRM Hunter 2: more damage and range, but only two in a load. | dmg.light 144 > dmg.light@LRM Hunter 2 120; reach 2065 > reach@LRM Hunter 2 1869; amount = 2; amount 2 < amount@LRM Hunter 2 10 | "Load" is the launcher amount in the core. |
| LRM Killer 1 | Against capital ships from long range: four times the damage a fighter would take. | dmg.heavy 480 = 4 * dmg.light (480); dmg.superheavy 480 = 4 * dmg.light (480); lock = 0; reach 1840 > reach@LRM Hunter 1 1673 |  |
| LRM Killer 2 | Better version of LRM Killer 1: more damage and more range. | dmg.heavy 600 > dmg.heavy@LRM Killer 1 480; reach 2160 > reach@LRM Killer 1 1840 |  |
| LRM Killer Swarm 1 | Five missiles at once against capital ships; they spread out, so pick a big target. | salvo = 5; dmg.heavy 320 = 4 * dmg.light (320); spread 0.5 > spread@LRM Killer 1 0.05 |  |
| LRM Killer Swarm 2 | Better version of LRM Killer Swarm 1: more damage and more range. | dmg.heavy 400 > dmg.heavy@LRM Killer Swarm 1 320; reach 3750 > reach@LRM Killer Swarm 1 3250 |  |
| XRM Torpedo 1 | One very hard hit on a capital ship from far away; there is only one in a load. | amount = 1; dmg.heavy 1064 > 2 * dmg.heavy@LRM Killer 1 (960); reach 3750 > reach@LRM Killer 1 1840; dmg.heavy 1064 > dmg.light 800 |  |
| XRM Torpedo 2 | Better version of XRM Torpedo 1: more range, and decoys fool it less often. | reach 4250 > reach@XRM Torpedo 1 3750; decoyproof 4.5 > decoyproof@XRM Torpedo 1 3 (clintlib/clintlib.cpp:3287-3306) |  |
| XRM Hunter Klr 1 | Lets a capital ship hit fighters and bombers from very far away; it follows them. | reach 5250 = max(reach) 5250; lock 2 > 0; dmg.light 400 > dmg.light@LRM Hunter 1 120; on:Frigate = 1; on:Cruiser = 1 (Igc/magazineigc.cpp:148-172; Igc/missileigc.cpp:386) |  |
| XRM Hunter Klr 2 | Better version of XRM Hunter Klr 1: more damage and a faster reload. | dmg.light 500 > dmg.light@XRM Hunter Klr 1 400; reload 3 < reload@XRM Hunter Klr 1 4 |  |
| XRM Hunter Klr 3 | Better version of XRM Hunter Klr 2: more damage and a faster lock, but fewer in a load. | dmg.light 600 > dmg.light@XRM Hunter Klr 2 500; lock 1.5 < lock@XRM Hunter Klr 2 2; amount 4 < amount@XRM Hunter Klr 2 10 |  |
| SRM Anti-Base 1 | For destroying stations. It turns too slowly to follow small ships. | dmg.bigbase 4000 = 10 * dmg.light (4000); dmg.smallbase 6000 = 15 * dmg.light (6000); turn 10 < turn@SRM Dumbfire 1 35; lock = 0 |  |
| SRM Anti-Base 2 | Better version of SRM Anti-Base 1: more damage. | dmg.bigbase 5000 > dmg.bigbase@SRM Anti-Base 1 4000 |  |
| SRM Anti-Base 3 | Better version of SRM Anti-Base 2: reloads faster, but fewer in a load. | reload 3.5 < reload@SRM Anti-Base 2 4; dmg.bigbase 5000 = dmg.bigbase@SRM Anti-Base 2 5000; amount 4 < amount@SRM Anti-Base 2 10 |  |
| XRM Anti-Base 1 | Hits stations from three times as far as the SRM Anti-Base, but much more weakly. | reach 3344 > 3 * reach@SRM Anti-Base 1 (3000); dmg.bigbase 1200 < dmg.bigbase@SRM Anti-Base 1 4000 |  |
| XRM Anti-Base 2 | Better version of XRM Anti-Base 1: more damage and a faster reload. | dmg.bigbase 1500 > dmg.bigbase@XRM Anti-Base 1 1200; reload 5 < reload@XRM Anti-Base 1 6 |  |
| XRM Cruise 1 | Lets a capital ship hit stations from very far away; it picks up speed slowly. | dmg.bigbase 4000 = 10 * dmg.light (4000); reach 3300 > 3 * reach@SRM Anti-Base 1 (3000); acceleration 7 < acceleration@SRM Anti-Base 1 60; on:Frigate = 1 |  |
| XRM Cruise 2 | Better version of XRM Cruise 1: more damage. | dmg.bigbase 5000 > dmg.bigbase@XRM Cruise 1 4000 |  |
| SRM Tactical Nuke 1 | Hits stations twice as hard as the XRM Cruise 1, but you must get much closer. | dmg.bigbase 8000 = 2 * dmg.bigbase@XRM Cruise 1 (8000); reach 1320 < reach@XRM Cruise 1 3300 |  |
| SRM Tactical Nuke 2 | Better version of SRM Tactical Nuke 1: more damage and more range. | dmg.bigbase 10000 > dmg.bigbase@SRM Tactical Nuke 1 8000; reach 1680 > reach@SRM Tactical Nuke 1 1320 |  |
| SRM EMP | Breaks a station's shield so that troops can capture it. It never hurts the hull. | dmg.bigbaseshield 7000 > dmg.bigbaseshield@SRM Anti-Base 1 4000; dmg.bigbase = 0; dmg.light = 0; on:Troop Transport = 1 (Igc/shipIGC.cpp:849-858) |  |
| SRM Nerve Gas | Captures a station whose shield is down. Fire it from very close: it hardly flies. | captures = 1; reach 104 = min(reach) 104; acceleration 2 = min(acceleration) 2; amount = 1 (Igc/missileigc.cpp:480-495) |  |
| SRM Seismic | Destroys asteroids, so that nobody can mine or build there. Get very close. | dmg.rock 3000 = 15 * dmg.light (3000); reach 375 < reach@SRM Dumbfire 1 900 | Is this what players use it for? |
| MRM Seismic | Destroys asteroids like the SRM Seismic, but from farther away and with more damage. | reach 1875 > reach@SRM Seismic 375; dmg.rock 7500 > dmg.rock@SRM Seismic 3000 |  |
| LRM Aleph Res 1 | Fire it at an aleph: soon after, all ships near both ends are hit, friends too. | alephbomb = 1; blast = 1000; dmg.light 5000 > 0; dmg.heavy 20000 > 0 (Igc/warpIGC.h:56-90; Igc/missileigc.cpp:460-466) | Friends too: the explosion has no owner (NULL), so the friendly-fire rule of Igc/shipIGC.cpp:1222 does not apply. |
| LRM Aleph Res 2 | Better version of LRM Aleph Res 1: reaches twice as far around both ends. | blast 2000 = 2 * blast@LRM Aleph Res 1 (2000); alephbomb = 1 (Igc/warpIGC.h:56-90; Igc/missileigc.cpp:460-466) |  |
| LRM Aleph Res 3 | Better version of LRM Aleph Res 1: reaches three times as far around both ends. | blast 3000 = 3 * blast@LRM Aleph Res 1 (3000); alephbomb = 1 (Igc/warpIGC.h:56-90; Igc/missileigc.cpp:460-466) |  |
| Prox Mine 1 | Drop it where enemies are about to pass: it lasts seconds and hurts fast ships most. | life 15; dmg.light 400 > dmg.utility 100; life 15 > life@Mine Pack 1 5; radius 100 > radius@Mine Pack 1 75 (Igc/mineigc.h:115-124) | "When to use it" is my reading of the numbers. |
| Prox Mine 2 | Better version of Prox Mine 1: more damage, and it lasts longer. | power 500 > power@Prox Mine 1 400; life 18 > life@Prox Mine 1 15 |  |
| Prox Mine 3 | Better version of Prox Mine 2: more damage, larger, and it lasts longer. | power 600 > power@Prox Mine 2 500; radius 125 > radius@Prox Mine 2 100; life 21 > life@Prox Mine 2 18 |  |
| Mine Pack 1 | Drop it in front of someone who chases you: small and short-lived, but it hits hard. | power 700 > power@Prox Mine 1 400; radius 75 < radius@Prox Mine 1 100; life 5 < life@Prox Mine 1 15 (Igc/mineigc.h:115-124) | "When to use it" is my reading of the numbers. |
| Mine Pack 2 | Better version of Mine Pack 1: more damage. | power 900 > power@Mine Pack 1 700 |  |
| EMP Mine 1 | A large field that breaks shields, never a hull. Drop it on enemies: it lasts seconds. | life 18; radius 200 > radius@Prox Mine 1 100; dmg.shield 250 > 0; dmg.light = 0; dmg.heavy = 0 (Igc/mineigc.h:115-124) | "When to use it" is my reading of the numbers. |
| EMP Mine 2 | Better version of EMP Mine 1: more damage to shields, larger, and it lasts longer. | power 300 > power@EMP Mine 1 250; radius 250 > radius@EMP Mine 1 200; life 21 > life@EMP Mine 1 18 |  |
| EWS Probe 1 | Leave it at an aleph to see who comes through while you are away. | life = 3600; scan = 500; hull 25 | "When to use it" is my reading of the numbers. |
| EWS Probe 2 | Better version of EWS Probe 1: sees farther and is harder to find. | scan 600 > scan@EWS Probe 1 500; probesignature 0.25 < probesignature@EWS Probe 1 0.3 |  |
| EWS Probe 3 | Better version of EWS Probe 2: sees farther and is harder to find. | scan 700 > scan@EWS Probe 2 600; probesignature 0.2 < probesignature@EWS Probe 2 0.25 |  |
| Pulse Probe | Shows everything in a wide area for a few seconds: use it to look for hidden ships. | scan 5000 = max(scan) 5000; life 5 = min(life) 5; life 5 | "Everything" still depends on the signature: a cloaked ship may stay hidden. |
| Rescue | Leave it near a fight: friends in escape pods can fly to it and are rescued. | rescues = 1; life 1200 (Igc/shipIGC.cpp:893-905) |  |
| Teleport Probe 1 | Opens a way for an attack: friends can teleport to it for a short time. | teleport = 1; life = 60; opensafter 30 < life 60 (Igc/shipIGC.cpp:4318-4330; Igc/probeigc.cpp:340-347) |  |
| Teleport Probe 2 | Better version of Teleport Probe 1: opens in half the time, but only one in a load. | opensafter@Teleport Probe 1 30 = 2 * opensafter (30); amount = 1; amount 1 < amount@Teleport Probe 1 2 (Igc/probeigc.cpp:340-347) |  |
| Tower AC Drone | A tower that guards a place: it shoots at enemy ships and missiles by itself. | shootsships = 1; shootsmissiles = 1; range 1000 (Igc/probeigc.cpp:390-435) |  |
| Tower SC Drone | A tower like the Tower AC Drone that shoots farther and also hits with near misses. | range 1333 > range@Tower AC Drone 1000; blast 20 > 0; shootsships = 1 (Igc/probeigc.cpp:390-435) |  |
| Counter 1 | Decoy: drop it when a missile follows you, and the missile may go for it instead. | strength 1.5 (clintlib/clintlib.cpp:3287-3306) |  |
| Counter 2 | Better version of Counter 1: fools missiles more often. | strength 2.25 > strength@Counter 1 1.5 (clintlib/clintlib.cpp:3287-3306) |  |
| Counter 3 | Better version of Counter 2: fools missiles more often. | strength 3.375 > strength@Counter 2 2.25 (clintlib/clintlib.cpp:3287-3306) |  |
| Hvy Counter 1 | Decoy for capital ships: drop it when a missile follows you. | on:Frigate = 1; on:Cruiser = 1; on:Bomber = 0; strength 3 > strength@Counter 1 1.5 (clintlib/clintlib.cpp:3287-3306) |  |
| Hvy Counter 2 | Better version of Hvy Counter 1: fools missiles more often. | strength 4.5 > strength@Hvy Counter 1 3 (clintlib/clintlib.cpp:3287-3306) |  |
| Hvy Counter 3 | Better version of Hvy Counter 2: fools missiles more often. | strength 6.75 > strength@Hvy Counter 2 4.5 (clintlib/clintlib.cpp:3287-3306) |  |
| Sm Shield 1 | Takes the first hits and refills by itself, so pull out of a fight to recover. | strength 150; refill 2 > 0; on:Scout = 1; on:Enh Fighter = 1 (Igc/shipIGC.cpp:1282-1291) |  |
| Sm Shield 2 | Better version of Sm Shield 1: takes more hits and refills faster. | strength 180 > strength@Sm Shield 1 150; refill 3 > refill@Sm Shield 1 2 |  |
| Sm Shield 3 | Better version of Sm Shield 2: takes more hits and refills faster. | strength 225 > strength@Sm Shield 2 180; refill 3.75 > refill@Sm Shield 2 3 |  |
| Med Shield 1 | For bombers, gunships and transports: takes the first hits and refills by itself. | on:Bomber = 1; on:Gunship = 1; on:Troop Transport = 1; strength 300 > strength@Sm Shield 1 150; refill 5 > 0 (Igc/shipIGC.cpp:1282-1291) |  |
| Med Shield 2 | Better version of Med Shield 1: takes more hits and refills faster. | strength 400 > strength@Med Shield 1 300; refill 7 > refill@Med Shield 1 5 |  |
| Med Shield 3 | Better version of Med Shield 2: takes more hits and refills faster. | strength 500 > strength@Med Shield 2 400; refill 10 > refill@Med Shield 2 7 |  |
| Lrg Shield 1 | For capital ships: takes the first hits and refills by itself. | on:Corvette = 1; on:Cruiser = 1; on:Bomber = 0; strength 3000 > strength@Med Shield 1 300; refill 30 > 0 (Igc/shipIGC.cpp:1282-1291) |  |
| Lrg Shield 2 | Better version of Lrg Shield 1: takes more hits and refills faster. | strength 3750 > strength@Lrg Shield 1 3000; refill 35 > refill@Lrg Shield 1 30 |  |
| Lrg Shield 3 | Better version of Lrg Shield 2: takes more hits and refills faster. | strength 4687 > strength@Lrg Shield 2 3750; refill 40 > refill@Lrg Shield 2 35 |  |
| Sig Cloak 1 | Makes you harder to see for a sneak attack or an escape. It drains your energy. | hides 0.6 > 0; energy 120 (Igc/shipIGC.h:268-271; Igc/cloakigc.cpp:95-122) |  |
| Sig Cloak 2 | Better version of Sig Cloak 1: hides you better and uses less energy. | hides 0.7 > hides@Sig Cloak 1 0.6; energy 110 < energy@Sig Cloak 1 120 |  |
| Sig Cloak 3 | Better version of Sig Cloak 2: hides you better and uses less energy. | hides 0.775 > hides@Sig Cloak 2 0.7; energy 100 < energy@Sig Cloak 2 110 |  |
| Hvy Cloak 1 | Hides even a capital ship almost completely, but drains its energy very fast. | hides 0.9 = max(hides) 0.9; hides 0.9; energy 200 = max(energy) 200; on:Frigate = 1; on:Assault Ship = 1; on:Stealth Fighter = 1 (Igc/shipIGC.h:268-271; Igc/cloakigc.cpp:95-122) |  |
| Hvy Cloak 2 | Better version of Hvy Cloak 1: uses less energy. | energy 180 < energy@Hvy Cloak 1 200; hides 0.9 = hides@Hvy Cloak 1 0.9 |  |
| Ammo | Spare ammo for your guns: take it when you will fight for long, far from a station. | packtype = 0; amount 1000 |  |
| Fuel | Spare fuel for your booster: take it for long trips and chases. | packtype = 1; amount 240 |  |
| Booster 1 | Extra speed to catch an enemy or to get away. It uses up fuel. | push 900 > 0; fuel 0.9999 (Igc/shipIGC.cpp:2939-2957; Igc/afterburnerIGC.cpp:150) |  |
| Booster 2 | Better version of Booster 1: the same push for less fuel. | push 900 = push@Booster 1 900; fuel 0.7999 < fuel@Booster 1 0.9999 |  |
| Booster 3 | Better version of Booster 2: the same push for less fuel. | push 900 = push@Booster 2 900; fuel 0.6499 < fuel@Booster 2 0.7999 |  |
| Lt Booster 1 | For long trips: pushes half as hard as Booster 1, but the fuel lasts three times longer. | push@Booster 1 900 = 2 * push (900); fuel@Booster 1 0.9999 > 3 * fuel (0.945) (Igc/shipIGC.cpp:2939-2957; Igc/afterburnerIGC.cpp:150) |  |
| Lt Booster 2 | Better version of Lt Booster 1: more push, and the fuel lasts a little longer. | push 500 > push@Lt Booster 1 450; fuel 0.3 < fuel@Lt Booster 1 0.315 |  |
| Crs Booster | For long trips: pushes like Booster 1 for less fuel, but builds up slowly. | push 900 = push@Booster 1 900; fuel 0.63 < fuel@Booster 1 0.9999; ramp 0.25 < ramp@Booster 1 0.5 (Igc/shipIGC.cpp:2939-2957; Igc/afterburnerIGC.cpp:150) | "When to use it" is my reading of the numbers. |
| Hvy Booster | The strongest and fastest push, to catch or to escape anyone. It burns a lot of fuel. | push 1350 = max(push) 1350; ramp 1 = max(ramp) 1; fuel 1.2749 > fuel@Booster 1 0.9999 (Igc/shipIGC.cpp:2939-2957; Igc/afterburnerIGC.cpp:150) |  |
| Afterburner 1 | Gets an interceptor to a fight near home fast. Uses more fuel than the Lt Booster. | on:Interceptor = 1; push 810 > push@Lt Booster 1 450; fuel 0.8999 > fuel@Lt Booster 1 0.315 (Igc/shipIGC.cpp:2939-2957; Igc/afterburnerIGC.cpp:150) | "When to use it" is my reading of the numbers. |
| Afterburner 2 | Better version of Afterburner 1: more push, and harder to see. | push 900 > push@Afterburner 1 810; signature 1.5 < signature@Afterburner 1 2 |  |
| Afterburner 3 | Better version of Afterburner 2: more push. | push 990 > push@Afterburner 2 900 |  |
| Retro Booster | Pushes you backwards, so you can move away while your guns still face the enemy. | push -1750 < 0; on:Scout = 1 (Igc/shipIGC.cpp:2939-2957; Igc/afterburnerIGC.cpp:150) | Is this how it is used? |
| Retro Booster #2 | Better version of the first Retro Booster: more push. | push -2005 < push@Retro Booster -1750 |  |

### Technologies

| Item | Sentence | The core says | Unsure |
|---|---|---|---|
| Upgrade Garrison | Turns the Garrison into the tougher Garrison (Str), which opens more research. | opens:Garrison (Str) = 1 |  |
| Upgrade Expansion | Leads to Expansion (Adv): for Hvy Interceptors and Troop Transports. | opens:Expansion (Adv) = 1 |  |
| Upgrade Supremacy | Leads to Supremacy (Adv): for the Adv Fighter. | opens:Supremacy (Adv) = 1 |  |
| Upgrade Tactical Lab | Leads to Tactical (Adv): for better stealth fighters and the Stealth Bomber. | opens:Tactical (Adv) = 1 |  |
| Upgrade Medium Class | First step to the biggest ships: gives you the Frigate and the Assault Ship. | opens:Frigate = 1; opens:Assault Ship = 1; opens:Upgrade Heavy Class = 1; opens:Cruiser = 0 |  |
| Upgrade Heavy Class | Second step to the biggest ships: gives you the Cruiser and the Devastator. | opens:Cruiser = 1; opens:Devastator = 1; opens:Shipyard (Dry) = 1 |  |
| Adv Scout | Gives you the Adv Scout, which sees farther. Good when your team needs to find bases. | opens:Adv Scout = 1 | "To find bases" is my reading. |
| Hvy Scout | Gives you Hvy Scout, the better version of Adv Scout. | opens:Hvy Scout = 1 |  |
| Bomber | Gives you the Bomber: research it when your team wants to destroy stations. | opens:Bomber = 1 |  |
| Hvy Bomber | Gives you Hvy Bomber, the better version of Bomber. | opens:Hvy Bomber = 1 |  |
| Fighter/Bomber | Gives you the Fighter/Bomber: many small ships that can attack stations together. | opens:Fighter/Bomber = 1 | "Together" follows the original text, not a number. |
| Gunship | Gives you the Gunship: research it when your bombers need an escort. | opens:Gunship = 1 | "When to use it" is my reading of the numbers. |
| Stealth Bomber | Gives you the Stealth Bomber: for attacks on stations that nobody should see coming. | opens:Stealth Bomber = 1 |  |
| Troop Transport | Gives you the Troop Transport: research it to capture stations, not destroy them. | opens:Troop Transport = 1 (Igc/shipIGC.cpp:849-858) |  |
| Hvy Troop Transport | Gives you Hvy Troop Transport, the better version of Troop Transport. | opens:Hvy Troop Transport = 1 |  |
| Enh Miner | Gives you Enh Miner, the better version of Miner. Good when miners get killed. | opens:Enh Miner = 1 |  |
| Adv Miner | Gives you Adv Miner, the better version of Enh Miner. | opens:Adv Miner = 1 |  |
| Enh Constructor | Gives you faster and tougher constructors, for building farther from home. | opens:Sm Enh Constructor = 1; opens:Lg Enh Constructor = 1 |  |
| Adv Constructor | Gives you better versions of the Enh Constructors: faster and tougher again. | opens:Sm Adv Constructor = 1; opens:Lg Adv Constructor = 1 |  |
| Enh Carrier Drone | Gives you Enh Carrier [SR], the better version of Carrier [SR]. | opens:Enh Carrier [SR] = 1 |  |
| PW Gattling Gun 2 | Gives you PW Gat Gun 2, the better version of PW Gat Gun 1. | opens:PW Gat Gun 2 = 1 |  |
| PW Gattling Gun 3 | Gives you PW Gat Gun 3, the better version of PW Gat Gun 2. | opens:PW Gat Gun 3 = 1 |  |
| EW Disruptor 2 | Gives you EW Disruptor 2, the better version of EW Disruptor 1. | opens:EW Disruptor 2 = 1 |  |
| EW Disruptor 3 | Gives you EW Disruptor 3, the better version of EW Disruptor 2. | opens:EW Disruptor 3 = 1 |  |
| PW Mini-Gun 2 | Gives you PW Mini-Gun 2, the better version of PW Mini-Gun 1. | opens:PW Mini-Gun 2 = 1 |  |
| PW Mini-Gun 3 | Gives you PW Mini-Gun 3, the better version of PW Mini-Gun 2. | opens:PW Mini-Gun 3 = 1 |  |
| PW EMP Cannon 2 | Gives you PW EMP Can 2, the better version of PW EMP Can 1. | opens:PW EMP Can 2 = 1 |  |
| PW SkyCap 2 | Gives you PW SkyCap 2, the better version of PW SkyCap 1. | opens:PW SkyCap 2 = 1 |  |
| PW SkyCap 3 | Gives you PW SkyCap 3, the better version of PW SkyCap 2. | opens:PW SkyCap 3 = 1 |  |
| EW Utl Cannon 2 | Gives you EW Utl Can 2, the better version of EW Utl Can 1. | opens:EW Utl Can 2 = 1 |  |
| EW Utl Cannon 3 | Gives you EW Utl Can 3, the better version of EW Utl Can 2. | opens:EW Utl Can 3 = 1 |  |
| EW Sniper Rifle 2 | Gives you EW Sniper 2, the better version of EW Sniper 1. | opens:EW Sniper 2 = 1 |  |
| ER Nanite 2 | Gives you ER Nanite 2, the better version of ER Nanite 1. | opens:ER Nanite 2 = 1 |  |
| ER Nanite 3 | Gives you ER Nanite 3, the better version of ER Nanite 2. | opens:ER Nanite 3 = 1 |  |
| LRM Hunter 2 | Gives you LRM Hunter 2, the better version of LRM Hunter 1. | opens:LRM Hunter 2 = 1 |  |
| LRM Hunter 3 | Gives you LRM Hunter 3, the better version of LRM Hunter 2. | opens:LRM Hunter 3 = 1 |  |
| LRM Killer 2 | Gives you LRM Killer 2, the better version of LRM Killer 1. | opens:LRM Killer 2 = 1 |  |
| LRM Killer Swarm 2 | Gives you LRM Killer Swarm 2, the better version of LRM Killer Swarm 1. | opens:LRM Killer Swarm 2 = 1 |  |
| XRM Torpedo 2 | Gives you XRM Torpedo 2, the better version of XRM Torpedo 1. | opens:XRM Torpedo 2 = 1 |  |
| XRM Hunter Killer 2 | Gives you XRM Hunter Klr 2, the better version of XRM Hunter Klr 1. | opens:XRM Hunter Klr 2 = 1 |  |
| XRM Hunter Killer 3 | Gives you XRM Hunter Klr 3, the better version of XRM Hunter Klr 2. | opens:XRM Hunter Klr 3 = 1 |  |
| SRM Anti-Base 2 | Gives you SRM Anti-Base 2, the better version of SRM Anti-Base 1. | opens:SRM Anti-Base 2 = 1 |  |
| SRM Anti-Base 3 | Gives you SRM Anti-Base 3, the better version of SRM Anti-Base 2. | opens:SRM Anti-Base 3 = 1 |  |
| XRM Anti-Base 2 | Gives you XRM Anti-Base 2, the better version of XRM Anti-Base 1. | opens:XRM Anti-Base 2 = 1 |  |
| XRM Cruise 2 | Gives you XRM Cruise 2, the better version of XRM Cruise 1. | opens:XRM Cruise 2 = 1 |  |
| SRM Tactical Nuke 2 | Gives you SRM Tactical Nuke 2, the better version of SRM Tactical Nuke 1. | opens:SRM Tactical Nuke 2 = 1 |  |
| LRM Aleph Res 2 | Gives you LRM Aleph Res 2, the better version of LRM Aleph Res 1. | opens:LRM Aleph Res 2 = 1 |  |
| LRM Aleph Res 3 | Gives you LRM Aleph Res 3, the better version of LRM Aleph Res 2. | opens:LRM Aleph Res 3 = 1 |  |
| MRM Quickfire 2 | Gives you MRM Quickfire 2, the better version of MRM Quickfire 1. | opens:MRM Quickfire 2 = 1 |  |
| MRM Quickfire 3 | Gives you MRM Quickfire 3, the better version of MRM Quickfire 2. | opens:MRM Quickfire 3 = 1 |  |
| Prox Mine 2 | Gives you Prox Mine 2, the better version of Prox Mine 1. | opens:Prox Mine 2 = 1 |  |
| Prox Mine 3 | Gives you Prox Mine 3, the better version of Prox Mine 2. | opens:Prox Mine 3 = 1 |  |
| Mine Pack 2 | Gives you Mine Pack 2, the better version of Mine Pack 1. | opens:Mine Pack 2 = 1 |  |
| EMP Mine 2 | Gives you EMP Mine 2, the better version of EMP Mine 1. | opens:EMP Mine 2 = 1 |  |
| EWS Probe 2 | Gives you EWS Probe 2, the better version of EWS Probe 1. | opens:EWS Probe 2 = 1 |  |
| EWS Probe 3 | Gives you EWS Probe 3, the better version of EWS Probe 2. | opens:EWS Probe 3 = 1 |  |
| Teleport Probe 2 | Gives you Teleport Probe 2, the better version of Teleport Probe 1. | opens:Teleport Probe 2 = 1 |  |
| Counter 2 | Gives you Counter 2, the better version of Counter 1. | opens:Counter 2 = 1 |  |
| Counter 3 | Gives you Counter 3, the better version of Counter 2. | opens:Counter 3 = 1 |  |
| Hvy Counter 2 | Gives you Hvy Counter 2, the better version of Hvy Counter 1. | opens:Hvy Counter 2 = 1 |  |
| Hvy Counter 3 | Gives you Hvy Counter 3, the better version of Hvy Counter 2. | opens:Hvy Counter 3 = 1 |  |
| Sm Shield 2 | Gives you Sm Shield 2, the better version of Sm Shield 1. | opens:Sm Shield 2 = 1 |  |
| Sm Shield 3 | Gives you Sm Shield 3, the better version of Sm Shield 2. | opens:Sm Shield 3 = 1 |  |
| Med Shield 2 | Gives you Med Shield 2, the better version of Med Shield 1. | opens:Med Shield 2 = 1 |  |
| Med Shield 3 | Gives you Med Shield 3, the better version of Med Shield 2. | opens:Med Shield 3 = 1 |  |
| Large Shield 2 | Gives you Lrg Shield 2, the better version of Lrg Shield 1. | opens:Lrg Shield 2 = 1 |  |
| Large Shield 3 | Gives you Lrg Shield 3, the better version of Lrg Shield 2. | opens:Lrg Shield 3 = 1 |  |
| Booster 2 | Gives you Booster 2, the better version of Booster 1. | opens:Booster 2 = 1 |  |
| Booster 3 | Gives you Booster 3, the better version of Booster 2. | opens:Booster 3 = 1 |  |
| Lt Booster 2 | Gives you Lt Booster 2, the better version of Lt Booster 1. | opens:Lt Booster 2 = 1 |  |
| Afterburner 2 | Gives you Afterburner 2, the better version of Afterburner 1. | opens:Afterburner 2 = 1 |  |
| Afterburner 3 | Gives you Afterburner 3, the better version of Afterburner 2. | opens:Afterburner 3 = 1 |  |
| Sig Cloak 2 | Gives you Sig Cloak 2, the better version of Sig Cloak 1. | opens:Sig Cloak 2 = 1 |  |
| Sig Cloak 3 | Gives you Sig Cloak 3, the better version of Sig Cloak 2. | opens:Sig Cloak 3 = 1 |  |
| Hvy Sig Cloak 2 | Gives you Hvy Cloak 2, the better version of Hvy Cloak 1. | opens:Hvy Cloak 2 = 1 |  |
| PW Auto-Cannon 2 | Gives you PW AutoCan 2 and PW Mini-AC 2, better versions of the ones before. | opens:PW AutoCan 2 = 1; opens:PW Mini-AC 2 = 1 |  |
| PW Auto-Cannon 3 | Gives you PW AutoCan 3 and PW Mini-AC 3, better versions of the ones before. | opens:PW AutoCan 3 = 1; opens:PW Mini-AC 3 = 1 |  |
| SRM Dumbfire 2 | Gives you SRM Dumbfire 2 and SRM Dumb 2 QL, better versions of the ones before. | opens:SRM Dumbfire 2 = 1; opens:SRM Dumb 2 QL = 1 |  |
| SRM Dumbfire 3 | Gives you SRM Dumbfire 3 and SRM Dumb 3 QL, better versions of the ones before. | opens:SRM Dumbfire 3 = 1; opens:SRM Dumb 3 QL = 1 |  |
| MRM Seeker 2 | Gives you MRM Seeker 2 and MRM Seek 2 QL, better versions of the ones before. | opens:MRM Seeker 2 = 1; opens:MRM Seek 2 QL = 1 |  |
| MRM Seeker 3 | Gives you MRM Seeker 3 and MRM Seek 3 QL, better versions of the ones before. | opens:MRM Seeker 3 = 1; opens:MRM Seek 3 QL = 1 |  |
| EW Galvonic Blaster | Gives you the EW Galv Blstr: Adv Fighters can then attack small stations. | opens:EW Galv Blstr = 1 |  |
| PW EMP Cannon 1 | Gives you the PW EMP Can 1: interceptors can then break shields. | opens:PW EMP Can 1 = 1 |  |
| EW Sniper Rifle 1 | Gives you the EW Sniper 1: stealth fighters can then shoot from farther away. | opens:EW Sniper 1 = 1 |  |
| LRM Killer 1 | Gives you the LRM Killer 1: research it when the enemy has capital ships. | opens:LRM Killer 1 = 1 | "When to use it" is my reading of the numbers. |
| LRM Killer Swarm 1 | Gives you the LRM Killer Swarm 1, for your capital ships against theirs. | opens:LRM Killer Swarm 1 = 1 |  |
| XRM Torpedo 1 | Gives you the XRM Torpedo 1, for your capital ships against theirs. | opens:XRM Torpedo 1 = 1 |  |
| XRM Anti-Base 1 | Gives you the XRM Anti-Base 1: Hvy Bombers can then hit stations from far away. | opens:XRM Anti-Base 1 = 1 |  |
| XRM Cruise 1 | Gives you the XRM Cruise 1: capital ships can then hit stations from far away. | opens:XRM Cruise 1 = 1 |  |
| SRM Seismic | Gives you the SRM Seismic: bombers can then destroy asteroids. | opens:SRM Seismic = 1 |  |
| MRM Seismic | Gives you the MRM Seismic: capital ships can then destroy asteroids. | opens:MRM Seismic = 1 |  |
| SRM EMP Missile | Gives you the SRM EMP: research it with Troop Transports, to break station shields. | opens:SRM EMP = 1 |  |
| SRM Nerve Gas | Gives you nerve gas and a Stealth Bomber for it, to capture stations by surprise. | opens:SRM Nerve Gas = 1; opens:Stealth Bomber [NG] = 1 |  |
| LRM Aleph Res 1 | Gives you the LRM Aleph Res 1, to clear both ends of an aleph before an attack. | opens:LRM Aleph Res 1 = 1 | "When to use it" is my reading of the numbers. |
| Mine Pack 1 | Gives you the Mine Pack 1, which fighters and scouts drop on ships that chase them. | opens:Mine Pack 1 = 1 |  |
| EMP Mine 1 | Gives you the EMP Mine 1, which breaks the shields of enemies that fly through it. | opens:EMP Mine 1 = 1 |  |
| Pulse Probe | Gives you the Pulse Probe: interceptors can then look over a wide area. | opens:Pulse Probe = 1 |  |
| Teleport Probe 1 | Gives you the Teleport Probe 1: scouts can then open a way for an attack. | opens:Teleport Probe 1 = 1 |  |
| Tower SC Drone | Gives you the Tower SC Drone, a tower that shoots farther than the Tower AC Drone. | opens:Tower SC Drone = 1 |  |
| Lt Booster 1 | Gives you the Lt Booster 1, for ships that fly far and need to save fuel. | opens:Lt Booster 1 = 1 |  |
| Cruise Booster | Gives you the Crs Booster: fighters can then boost for longer on the same fuel. | opens:Crs Booster = 1 |  |
| Retro Booster | Gives you the Retro Booster: scouts can then back away while they shoot. | opens:Retro Booster = 1 |  |
| Hvy Booster | Gives you the Hvy Booster, the strongest push for Adv Fighters. | opens:Hvy Booster = 1 |  |
| Hvy Sig Cloak 1 | Gives you the Hvy Cloak 1: Frigates and Assault Ships can then hide. | opens:Hvy Cloak 1 = 1 |  |
| GA: Ship Acceleration 1 | Your ships reach full speed sooner: helps in dogfights. | bonus.thrust 1.1 > 1 |  |
| GA: Ship Acceleration 2 | The next step of GA: Ship Acceleration 1: as much again. | bonus.thrust 1.1 = bonus.thrust@GA: Ship Acceleration 1 1.1 |  |
| GA: Ship Agility 1 | Your ships turn faster: helps in dogfights, and slow bombers too. | bonus.turn 1.1 > 1; bonus.torque 1.21 > 1 |  |
| GA: Ship Agility 2 | The next step of GA: Ship Agility 1: as much again. | bonus.turn 1.1 = bonus.turn@GA: Ship Agility 1 1.1 |  |
| GA: Ship Energy 1 | Your ships hold more energy: for energy guns, cloaks and teleporting. | bonus.energy 1.1 > 1 |  |
| GA: Ship Energy 2 | The next step of GA: Ship Energy 1: as much again. | bonus.energy 1.1 = bonus.energy@GA: Ship Energy 1 1.1 |  |
| GA: EW Range 1 | Your energy guns (EW) shoot farther. Good if you use Disruptors or Snipers. | bonus.energygunrange 1.1 > 1 |  |
| GA: EW Range 2 | The next step of GA: EW Range 1: as much again. | bonus.energygunrange 1.1 = bonus.energygunrange@GA: EW Range 1 1.1 |  |
| GA: PW&EW Damage 1 | All your guns do more damage: useful for every kind of ship with guns. | bonus.gundamage 1.1 > 1 |  |
| GA: PW&EW Damage 2 | The next step of GA: PW&EW Damage 1: as much again. | bonus.gundamage 1.1 = bonus.gundamage@GA: PW&EW Damage 1 1.1 |  |
| GA: Faster He3 1 | Your miners fill up faster, so money comes in sooner. | bonus.miningspeed 1.1 > 1 |  |
| GA: Faster He3 2 | The next step of GA: Faster He3 1: as much again. | bonus.miningspeed 1.1 = bonus.miningspeed@GA: Faster He3 1 1.1 |  |
| GA: He3 Yield 1 | You get more money from the same Helium-3. | bonus.miningyield 1.1 > 1 |  |
| GA: He3 Yield 2 | The next step of GA: He3 Yield 1: as much again. | bonus.miningyield 1.1 = bonus.miningyield@GA: He3 Yield 1 1.1 |  |
| GA: Missile Damage 1 | All your missiles do more damage, also those against stations. | bonus.missiledamage 1.1 > 1 |  |
| GA: Missile Damage 2 | The next step of GA: Missile Damage 1: as much again. | bonus.missiledamage 1.1 = bonus.missiledamage@GA: Missile Damage 1 1.1 |  |
| GA: Missile Track 1 | Your missiles turn faster, so agile ships find it harder to dodge them. | bonus.missileturn 1.1 > 1 |  |
| GA: Missile Track 2 | The next step of GA: Missile Track 1: as much again. | bonus.missileturn 1.1 = bonus.missileturn@GA: Missile Track 1 1.1 |  |
| GA: PW Range 1 | Your guns that use ammo (PW) shoot farther. Good if you use Gat Guns or SkyCaps. | bonus.gunrange 1.1 > 1 |  |
| GA: PW Range 2 | The next step of GA: PW Range 1: as much again. | bonus.gunrange 1.1 = bonus.gunrange@GA: PW Range 1 1.1 |  |
| GA: Ripcord 1 | Your ships teleport faster: helps to defend stations far away. | bonus.teleport 1.15 > 1 (Igc/shipIGC.cpp:4665) |  |
| GA: Ripcord 2 | The next step of GA: Ripcord 1: as much again. | bonus.teleport 1.15 = bonus.teleport@GA: Ripcord 1 1.15 (Igc/shipIGC.cpp:4665) |  |
| GA: Ship Sensors 1 | Your ships see farther, so you find enemies earlier. | bonus.scan 1.1 > 1 |  |
| GA: Ship Sensors 2 | The next step of GA: Ship Sensors 1: as much again. | bonus.scan 1.1 = bonus.scan@GA: Ship Sensors 1 1.1 |  |
| GA: Ship Hull 1 | Your ships survive more hits, also those without a shield. | bonus.shiphull 1.1 > 1 |  |
| GA: Ship Hull 2 | The next step of GA: Ship Hull 1: as much again. | bonus.shiphull 1.1 = bonus.shiphull@GA: Ship Hull 1 1.1 |  |
| GA: Ship Shield 1 | Your ship shields take more hits and refill faster. | bonus.shipshield 1.1 > 1; bonus.shieldrefill 1.1 > 1 |  |
| GA: Ship Shield 2 | The next step of GA: Ship Shield 1: as much again. | bonus.shipshield 1.1 = bonus.shipshield@GA: Ship Shield 1 1.1 |  |
| GA: Ship Signature 1 | Your ships are harder to see: good for stealth fighters, miners and builders. | bonus.signature 1.1 > 1 (Igc/shipIGC.h:353-358) |  |
| GA: Ship Signature 2 | The next step of GA: Ship Signature 1: as much again. | bonus.signature 1.1 = bonus.signature@GA: Ship Signature 1 1.1 (Igc/shipIGC.h:353-358) |  |
| GA: Ship Speed 1 | All your ships fly faster: helps to attack, to escape and to defend. | bonus.speed 1.1 > 1 |  |
| GA: Ship Speed 2 | The next step of GA: Ship Speed 1: as much again. | bonus.speed 1.1 = bonus.speed@GA: Ship Speed 1 1.1 |  |
| GA: Station Hull 1 | Your stations survive more hits: good against bombers. | bonus.stationhull 1.1 > 1; bonus.stationrepair 1.1 > 1 |  |
| GA: Station Hull 2 | The next step of GA: Station Hull 1: as much again. | bonus.stationhull 1.1 = bonus.stationhull@GA: Station Hull 1 1.1 |  |
| GA: Station Shield 1 | Your station shields hold longer: good against bombers and troops. | bonus.stationshield 1.1 > 1; bonus.stationshieldrefill 1.1 > 1 (Igc/shipIGC.cpp:849-858) |  |
| GA: Station Shield 2 | The next step of GA: Station Shield 1: as much again. | bonus.stationshield 1.1 = bonus.stationshield@GA: Station Shield 1 1.1 (Igc/shipIGC.cpp:849-858) |  |
| Weedcore 03 | **missing** |  | A note of the core authors about their changes; it gives nothing. |

### Stations

| Item | Sentence | The core says | Unsure |
|---|---|---|---|
| Garrison | Your first base: launch, repair, unload miners. It counts for victory, so defend it. | start = 1; restart = 1; repair = 1; unload = 1; victory = 1; hull 20000 (Igc/igc.h:744-758) |  |
| Garrison (Str) | Better version of Garrison: tougher and sees farther. | hull 25000 > hull@Garrison 20000; shield 15000 > shield@Garrison 10000; scan 4500 > scan@Garrison 3600 |  |
| Outpost (Hvy) | A small base near the enemy to launch, repair and unload miners. It opens no research. | land = 1; repair = 1; unload = 1; victory = 0; hull 6666 < hull@Garrison 20000; opens:Enh Fighter = 0; opens:Interceptor = 0; opens:Stealth Fighter = 0 (Igc/igc.h:744-758) | "When to use it" is my reading of the numbers. |
| Teleport (Hvy) | Build it where you want to arrive fast: ships can teleport to it, but not dock there. | teleport = 1; land = 0; rescues = 1 (Igc/common.cpp:783; Igc/igc.h:744-758) | "When to use it" is my reading of the numbers. |
| Supremacy | For fighters, their guns, shields and boosters. Needs a carbonaceous rock. | opens:Enh Fighter = 1; opens:PW Gat Gun 2 = 1; opens:Sm Shield 2 = 1; opens:Booster 2 = 1; rock.carbon = 1 (Igc/asteroidigc.cpp:134-136) |  |
| Supremacy (Adv) | Better version of Supremacy: tougher, and it opens the Adv Fighter. | hull 20000 > hull@Supremacy 13333; opens:Adv Fighter = 1 |  |
| Expansion | For interceptors, their guns and afterburners, and for mines. Needs a uranium rock. | opens:Interceptor = 1; opens:PW Mini-Gun 2 = 1; opens:Afterburner 2 = 1; opens:Prox Mine 2 = 1; rock.uranium = 1 (Igc/asteroidigc.cpp:134-136) |  |
| Expansion (Adv) | Better version of Expansion: tougher, for Hvy Interceptors and troops. | hull 20000 > hull@Expansion 13333; opens:Hvy Interceptor = 1; opens:Troop Transport = 1 |  |
| Tactical | For stealth fighters, cloaks and long-range missiles. Needs a silicon rock. | opens:Stealth Fighter = 1; opens:Sig Cloak 2 = 1; opens:LRM Hunter 2 = 1; rock.silicon = 1 (Igc/asteroidigc.cpp:134-136) |  |
| Tactical (Adv) | Better version of Tactical: tougher, and it opens the Stealth Bomber. | hull 20000 > hull@Tactical 13333; opens:Stealth Bomber = 1; opens:Adv Stl Fighter = 1 |  |
| Shipyard | For capital ships: they are bought here, and only here can they dock. | landbigships = 1; landbigships@Garrison = 0; opens:Corvette = 1; opens:Lrg Shield 1 = 1 (Igc/shipIGC.h:2127) | Can a capital ship be bought at another station in play? |
| Shipyard (Dry) | Better version of Shipyard: tougher and sees farther. | hull 20000 > hull@Shipyard 13333; shield 10000 > shield@Shipyard 6666; scan 3000 > scan@Shipyard 2400 |  |

### Drones

| Item | Sentence | The core says | Unsure |
|---|---|---|---|
| .Miner | Buy more of these for more income, and replace the ones you lose. | miner = 1; price 3500 |  |
| .Carrier | Gives you a Carrier [SR]: small ships can rearm near the enemy without a station. | carrier = 1; price 4000 (Igc/shipIGC.cpp:1046-1052) |  |
| .TowerAC | Puts a gun tower where you want it, to guard a station or an aleph. | lays = 1; range 1000; price 1000 (Igc/probeigc.cpp:390-435) | "When to use it" is my reading of the numbers. |
| .TowerSC | Better version of .TowerAC: shoots farther. | lays = 1; range 1333 > range@.TowerAC 1000 (Igc/probeigc.cpp:390-435) |  |
| .Caltrop | Lays a large mine field that stays for minutes: put it where enemies must pass. | lays = 1; radius 200; life 600 (Igc/mineigc.h:115-124) |  |
