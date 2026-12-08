# RS-H47 treasure oracle — C#/Rust differential for treasure and goal objects

Independent proof that the Rust `sim/treasure` module reproduces the C#
treasure slice bit-for-bit: generation/respawn draws and placement, the
analytical drift, the swept pickup pass with its production spatial grid,
ordered pickup candidates and winners, the award tree (cash wallet clamp,
part offer gate, powerup pools, flag attribution), death drops and the
flag/artifact secure counters.

- `Program.cs` — C# driver. Links the **unchanged** production Core and calls
  the real entrypoints (`Mission.GenerateTreasure/PopulateTreasures/
  RespawnArtifact`, the private `RegenerateTreasures`, `Treasure` motion via
  `Model.Update`, `Sector.ResolveTreasurePickups` + `DrainTreasurePickups`,
  `Ship.CreateDropTreasure/CreateFlagTreasure/ApplyPowerup`, the Side
  counters). Private/internal members are reached by reflection only; the
  production `TreasurePickupGrid` is re-asked (Build/Query) to observe the
  pass's `built`/`queried` decisions, then restored to the pass's post-finally
  state so the observation never leaks into the next pass. The only mirrored
  host lines are the cited Server one-liners (wallet clamp FedSrv.CPP:13609;
  secure counters FedSrv.CPP:13127-13136).
- `driver.rs`/`main.rs` — the Rust driver (built as the `treasure_oracle`
  example). Mirrors Program.cs field for field.
- `corpus.py` — deterministic scripts: `smoke` (mixed kinds), `scripted`
  (the brief's case list: simultaneous pickup, indexed-grid candidate order,
  sector-boundary sweep, artifact carry + death drop, flag capture +
  refusals, respawn timer edges, every kind, award gates, drops) and `live`
  (the public RS-H36 1,200-tick control/clock fixture re-targeted onto
  synthetic ships with treasure lines; no world data of its own).
- `check.py` — strict golden comparison (`--write` once, then strict), with
  `--negative-controls` compiling the mutants below in disposable crates.
  Pins only RS-H47-owned files.
- `mutants.py` — two compiled negative controls: `swapped-candidate-order`
  (the grid's sorted walk reversed — caught at the indexed corridor step's
  pick/award order) and `skipped-boundary-check` (the grid domain guard
  removed — caught at the boundary step's `grid` built observation).

Usage:

```
python3 tools/rs-treasure-oracle/check.py --write          # once, with fixtures
python3 tools/rs-treasure-oracle/check.py                  # strict
python3 tools/rs-treasure-oracle/check.py --negative-controls
```