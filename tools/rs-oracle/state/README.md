# tools/rs-oracle/state — canonical state and output hashes (RS-H04)

The **output** half of the differential proof (`docs/plans/RUST_SERVER_PLAN.md` §4,
"Tick journal" / "Differential runner" / "First-divergence artifact"): what one C#
tick *produced*. RS-H02 recorded the inputs, RS-H03 the clocks and draws; this
directory specifies the canonical serialization that turns the world after each
phase of a tick into a 256-bit digest, the per-recipient offer digest, and the
ordered callback-sequence digest. They are written as the reserved journal records
`StateHash` (`0x0200`) and `OfferHash` (`0x0201`)
(`tools/rs-oracle/journal/README.md`, `schema.v2.json`).

* **Format version:** `1` (`StateCanon.FormatVersion`). A layout change bumps it
  **and** `tools/rs-oracle/state/schema.json`; the journal format version does not
  change because no record layout changes (see "No schema bump" below).
* **Writer (production):** `src/Allegiance.Core/Determinism/StateCanon.cs` (the
  serializer + digest), `src/Allegiance.Server/Server.TickHashes.cs` (the per-tick
  recorder, phases, offers, callbacks).
* **Recorder:** the existing opt-in switch — `ALLEGIANCE_INBOUND_JOURNAL` /
  `journal.enabled`. There is **no second switch**: the hashes are typed records in
  the same tape, with one null test per phase/offer when the recorder is off.
* **Machine-readable schema:** `schema.json` (record semantics, phase/family
  composition, field order). Spec prose is this file.

## Phases (`stage` high nibble)

Each `StateHash` record's `stage u8` is `(phase << 4) | family`. One record therefore
names both the tick phase and the component family; a divergence names its subsystem
without a second lookup. The phases are the real boundaries of `Server.SimPass`
(`src/Allegiance.Server/Server.Broadcast.cs`) and `Mission`/`Sector`:

| Phase | Value | Boundary and citation |
|---|---:|---|
| drain | 1 | after `_host.Drain(...)` applied every admitted event — `Server.Broadcast.cs` SimPass stage `"drain"`; drain semantics `ServerHost.cs:2475` (P1101) |
| model | 2 | after each sector's model loop (movement, AI, equipment), before the collision block — `src/Allegiance.Core/Model/Sector.cs` `sim.models`, native `clusterIGC.cpp:243` (models loop) vs `:255` (collision gate) |
| resolution | 3 | at the end of each sector's cluster `Update`: collisions, mines, economy, rescue, docking, visibility — native `clusterIGC.cpp:255-357` |
| rules | 4 | after the mission's once-per-`Update` side pass, before its sectors tick — `Mission.Update` (`missionigc.cpp:3127-3185`) |
| visibility | 5 | after the post-update detection/visibility sweeps — SimPass stage `"shipDetection"` (`FedSrv.CPP:3663-3700`, P132/P797) |
| encode | 6 | after `CompleteBroadcastSnapshot`: shared records and per-viewer packets built and published — `Server.BroadcastSnapshot.cs` |
| callbacks | 7 | the ordered drained-handler sequence `(kind, peer, ordinal)`, written once per tick |
| offers | 8 | the per-recipient offer digest of the completed snapshot |

`drain`, `visibility` and `encode` hash the **whole world** (all missions in cookie
order). `rules` hashes one mission (its side/tech/economy and its counters), so a
multi-mission server writes one record per mission in cookie order. `model` and
`resolution` hash one **sector** (the one that just completed its pass): one record
per (phase, family, sector) in the order the sectors tick (ascending `Sector.Id`).

## Component families (`stage` low nibble)

| Family | Value | Contents |
|---|---:|---|
| whole | 0 | every family below, concatenated in family order |
| ships | 1 | id, hull, pilot type, side, is-NPC, pose (position/velocity/orientation basis), health/shield fractions, energy, ammo, fuel, ore, controls, `StateM`, station/parent/turret/wing bits, command/pickup/repair/goto targets, accepted/queued command ids + queue time, inventory (parts sorted by mount id then part id, each with its weapon fire clock/rounds/flags), clocks (last update, warp/launch/dock/mine/pod/reload timers, launch slot), cloak fraction, per-side visibility + eye latches |
| stations | 2 | station id, side, cluster, centre, armor/shield fractions, consumed rock id, stale rock sides, visibility latches |
| rocks | 3 | asteroid id, cluster, position, radius, ore remaining/max, fraction, per-side ore seen, building effect/constructed station, visibility latches |
| ordnance | 4 | ranked by kind then id: projectiles (velocity, expiry, lifespan), missiles (velocity, fraction, expiry, target), mines (fraction, expiry, side), probes (fraction, ammo, expiry, side, forward, target) |
| treasures | 5 | id, treasure id, code, amount, position, velocity, created/expiry clock, visibility latches |
| warps | 6 | warp id, cluster, destination, position, radius, mass limit, visibility latches |
| sides | 7 | id, pooled money, development/building tech bitmaps (`TechTreeBitMask.AsSpan`, 50 bytes), kills/deaths/ejections/base kills/base captures/flags/artifacts, ready/active, conquest percent, territory count, update count, last update |
| mission | 8 | cookie, stage, last sim time, next-object-id counter, visibility-refresh counter, next payday time, counts, RNG positions (mission generator ordinal + the host's 9 stream ordinals from RS-H03), and the per-sector scheduled-work queue counts |

**Ordering is explicit and stable.** Missions by `Cookie`; sectors by `Id`; sides by
`Id`; ships/probes/mines/missiles/projectiles/treasures by model `Id` within their
kind; stations by `StationId`; rocks by `AsteroidId`; warps by `WarpId`. No
dictionary, `HashSet` or live `_models` insertion order enters a digest, and no host
pointer, capacity or bucket index is written.

**Floats are exact.** Every float is written as its raw IEEE-754 bit pattern
(`BinaryPrimitives.WriteSingleLittleEndian` / the `double` form): signed zero,
denormals, NaN payloads and `f32`/`f64` width survive. There is **no** quantisation
(contrast P928's portable trace, `tools/p928-allocation-proof/P928Trace.cs`, which
rounds because it must compare across hosts; RS-H04 compares on matched hosts, so it
hashes exact bits, as §4 "Order of proof" requires).

**Length-delimited.** Every family body starts `u16 formatVersion, u8 family,
u32 count`; every variable list is preceded by a `u32` count. A truncated or extended
stream cannot be mistaken for a valid one. Target references are written as
`u8 present, i16 id, u8 wireKind` with the canonical kind table 1 ship, 2 station,
3 asteroid, 4 treasure, 5 probe, 6 mine, 7 warp, 8 missile, 9 projectile, 0xFE
other, 0xFF absent (native `OT_*` has no missile/projectile object type).

## `StateHash` (0x0200) — one record per (phase, family)

| Field | Type | Meaning |
|---|---|---|
| `tick` | u64 | drain segment the hash was taken in (the journal's own segment counter, so state and inputs share one tick id) |
| `stage` | u8 | `(phase << 4) | family` — see the tables above |
| `hash` | u64 × 4 | SHA-256 of the canonical family bytes, as four little-endian 64-bit words |

## `OfferHash` (0x0201) — one record per (tick, recipient)

Every packet the tick offered to a peer, from the **completed snapshot's delivery
list** (built on the simulation thread before publishing, so no publisher worker
order can race the digest). Each offer is decided at its send site:
`Server.BroadcastSnapshot.cs:217` (`SendPeer`), `:223` (`SendPeerCoalescing`), `:229`
(`QueueEncodedEvent`), `:245` (`QueueBroadcast` — lane, key, guarantee, category; the
`Coalesce*` key constants at `:48-70`), and handed to the transport in
`PublishMemory`/`PublishBytes` (`:272`, `:302`). The digest is taken in
`CompleteBroadcastSnapshot` (`:171-182`) before `Submit`:

| Field | Type | Meaning |
|---|---|---|
| `tick` | u64 | drain segment |
| `stage` | u8 | `(offers << 4) | whole` = `0x80` |
| `peer` | u32 | recipient connection id |
| `hash` | u64 × 4 | SHA-256 over this recipient's offers, in delivery order |

Each offer contributes: `u8 lane` (0 ordered reliable key 0, 1 guaranteed
coalescing, 2 best-effort coalescing, 3 unkeyed best-effort), `u8 guarantee`,
`i32 key`, `i32 splitBytes`, `u32 category`, `u32 byteLength`, then the **complete
packet bytes including padding and the CRC** (`BroadcastPacket.Encode()`). The
record-level `u32 count` is folded in as the fourth field of the digest, and the
stream ends with the recipient's flush/close markers (`u8 1` close-after-flush,
`u8 2` publisher flush) and a `u8 0xFF` terminator, so a reordered close is caught
even when the bytes agree. Peers are emitted in ascending id order.

**Opt-in full-bytes mode.** `ALLEGIANCE_RSH04_OFFER_BYTES=<path>` writes a side file
(not a journal record — the tape layout never changes) with, per offer,
`u32 payloadBytes, u64 tick, u32 peer, u8 lane, u8 guarantee, i32 key, u32 byteLength,
u32 category, bytes`. Debug only; off by default.

## Callbacks (0x0200 with `stage = 0x70`)

`(callbacks << 4) | whole`. The body is `u16 version, u8 stage, u32 count`, then for
every event the drain selected **in handler order**: `u8 kind` (0 receive, 1 join,
2 leave, 3 session lost — the RS-H02 `Evt*` values), `u32 peer`, `i64 queue ordinal`.
The selection is captured by the journal before any handler runs
(`InboundJournal.DrainSelected`), so a handler reordered in code changes this digest
even when the final state agrees.

## "No schema bump" — and why

The `0x0200`/`0x0201` layouts reserved in journal v1/v2 are used unchanged. The
brief's "rolling hash and count" is satisfied by folding the count into the digest
(as the last field hashed) rather than adding a field; the full-bytes debug file
carries the count verbatim. The only new semantics are the `stage` composition and
the offer-stream markers, both documented above and in `schema.json`. No journal
format version changes, so every existing reader (journal-replay, RS-H02 tests)
keeps its v1/v2 contract.

## Cost

* **Off:** `Server._tickHashes` is null — one null test at each of the four SimPass
  hooks, at `CompleteBroadcastSnapshot`, at each offer/flush/close hook, and at the
  three mission/sector phase boundaries. No allocation, no delegate, no interface
  dispatch (the phase probe is a null field; only an installed recorder is an
  `ITickPhaseObserver`).
* **On:** one reusable `CanonicalBytes` per stream, `SHA256.HashData` per record, and
  `List`/`SortedDictionary` scratch per phase. The measurements in the report
  (`docs/reports/RS_H04_STATE_OUTPUT_HASHES.md`) are the evidence.

## Proof runner

```sh
dotnet build tools/rs-oracle/state-hash-runner/state-hash-runner.csproj
dotnet tools/rs-oracle/state-hash-runner/bin/Debug/net10.0/rs-oracle-state-hash-runner.dll \
    --tape out.alj --out out.json [--ticks 32] [--journal 0] \
    [--perturb-position TICK] [--perturb-offer TICK:PEER:OFFSET] [--tie TICK[:reversed]] [--dump-world]
```

It runs the shared scenario (`Scenario.cs`, also compiled into the test) in a fresh OS
process and prints a JSON document with every record line, the published-packet capture
digest, the canonical world digest, and the tick-loop cost/allocations. `--journal 0`
is the recorder-off control; `--perturb-*` and `--tie` are the sensitivity controls;
`--dump-world` prints the boot-time rocks/treasures for field-level diffs.

## Tests

`tests/Allegiance.Core.Tests/Determinism/RSH04StateHashTests.cs` — two fresh OS
processes (`tools/rs-oracle/state-hash-runner`) record the same seeded 32-tick
crowded scenario plus a join and a leave and must produce identical state, offer and
callback digests including packet CRC; then three sensitivity controls (a flipped
float bit names phase/family/tick, a changed offer byte names the recipient/tick, a
swapped equal-time event names the callback/phase), and a recorder-off run that must
match master's packets and state.
