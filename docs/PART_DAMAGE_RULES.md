# Part damage: the rules of `modern-1`

A prototype (MA-045), off by default and for skirmish only. A server that is listed in a lobby refuses to start with it.
Without `modern-1` nothing on this page applies. The hull, the shield and death work as they always have; the parts come
on top. The numbers are constants in `src/Allegiance.Core/Sim/PartDamage.cs`.

## Where a hit counts

A hit counts for a part when it **reaches the hull** within **30 % of the ship's radius** of an engine or a gun mount. The
nearest one gets it. Everywhere else a hit is an ordinary hull hit.

- **Engine points** are where the original draws the engine glow. **Gun points** are where the rounds leave the ship.
- **A hull whose engines and guns are closer together than two of these distances has no part damage**, and neither has a
  hull without engine points or without gun mounts. Reason: "you hit the engine" would be a coin toss.
- **Only direct hits by guns and missiles count.** The others do not:

| Hit | Counts | Why |
| --- | --- | --- |
| On a shield that is up, also the hit that breaks it | no | The original tests a raised shield as an ellipse, so there is no place on the hull |
| Blast, mine | no | They have a centre or a field, not a place on the ship |
| Ramming | no | There is a contact point, but nobody aims a collision, and scraping a rock would cost you the engine |
| Sector edge, crowded sector | no | They touch the whole ship |

**Who has parts:** ships flown by players and bots, small and large. Pods have none: a pod is the way home. Miners,
constructors, layers and other drones have none: their retreat rule looks at the hull only, and a crawling constructor would
hold up a team that cannot help it.

## What breaks

**Engines.** All engines of a ship share one health. Thrust falls in four steps: 100, 87.5, 75, 62.5, **50 %**. Top speed,
acceleration, braking and side thrust fall with it. Turning stays, and the afterburner keeps its own push, so there is
always a way out while the fuel lasts. Steps, because a pilot can notice a step, and both computers can fly the same number.

| At the floor | Full speed | Slowest speed |
| --- | --- | --- |
| Scout | 160 | 80 |
| Fighter/Bomber | 70 | 35 |
| Bomber | 60 | 30 |

**Guns.** One mount can go offline, never a second one at the same time. It does not fire until it is repaired. **The last gun
that works never fails**, and neither does the last one the pilot fires alone: a ship that cannot shoot is only a target. So
a ship with one gun, such as most scouts, never loses it. Missiles, mines and chaff are not guns.

## How much it takes

What the hull loses to a hit near a part is also counted against that part, after shield and armour. So an armour class or a
weapon that is weak against a ship is just as weak against its parts, and larger ships have tougher ones.

| Part | Fails after losing |
| --- | --- |
| Engines, each of the four steps | 9 % of the full hull (36 % to the floor) |
| A gun mount | 12 % of the full hull |

## What repairs it

| Way | Hull (as always) | Parts | Why |
| --- | --- | --- | --- |
| Nanite | gets the points | engines and guns get the same points, also when the hull is already full | One medic helps the whole ship, wherever the round lands |
| Launching from a station that repairs | full | full | A free full repair stays right: it costs the trip |
| Refinery, teleporter, platform | not repaired | not repaired | They do not repair a hull either |
| Landing on a carrier, a new ship | full | full | The hull is made full there too |
| Hull powerup | full | full | Same rule: what fills the hull fixes the parts |
| Time | nothing | nothing | A hull does not heal by itself either. Otherwise hiding would beat a medic |

## The questions of pillar P6

| System | Answer |
| --- | --- |
| Nanite repair | Both the hull and the parts |
| Docking repair | Yes, a free full repair is still right |
| Powerups | The hull powerup restores the parts |
| Kill credit and death | Only hull zero kills, and credit is unchanged. Part damage adds no hull damage |
| Ramming | No part takes it |
| Drone and miner retreat | Unchanged: drones have no part damage |
| Damage table by armour class | Unchanged, and it applies to the parts because they count what the hull really lost |
| Radar and target bars | The enemy sees nothing new. They may notice that you are slow |
| Training conditions | Lessons stay native: `modern-1` is not available there |
| Port messages, bots, replay checks | A message of its own (225) to the ship's crew only, when something changes. Part state is in the state hash and in recordings. Bots do not know the rule yet |

## Three choices for the owner, after playing

1. **How slow is a ship without engines?** Pick: 50 %. Lower makes engine hits decide fights, and a bomber needs minutes to get home.
2. **How much does a part take?** Pick: the table above. It decides how often a part fails before the ship dies.
3. **Do parts heal with time?** Pick: no. If players feel stuck far from home, a slow repair is the first thing to try.
