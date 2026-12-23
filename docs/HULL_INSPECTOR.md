# Hull Inspector (P565) — `--inspect`

The offline hull inspector is a client-only review mode that loads the static core + art
and shows **one hull at a time** under a free mouse camera, so you can eyeball every ship
for transparent/missing parts, flat shading, scale and texture issues *before* fixing them.

It runs **completely offline** — no server, nothing on the wire.

```
dotnet run --project src/Allegiance.ClientCore.MonoGame -- --inspect [--window 2560x1440]
```

## Launch flags

| Flag | Meaning |
|------|---------|
| `--inspect` | Open the offline hull inspector (no server connect). |
| `--inspect-civ <key\|name>` | Preselect the first civilization (e.g. `dreg`, `ic`, `bios`). |
| `--inspect-hull <id\|name>` | Preselect the first hull (by HullId or name, e.g. `"Adv Fighter"`). |
| `--inspect-shots <n>` | Unattended: screenshot `n` successive hulls (real backbuffer, ~0.7 s apart) then exit. |
| `--inspect-demo` | Unattended: run the scripted showcase sequence (close-up, cloak, damage+engine+explosion, guns+missiles, mines, chaos, side-by-side, fly-by) then exit. |
| `--inspect-vfx <list>` | Unattended proof without the demo: switch VFX on for the shot (`engine`, `smoke`, `explosion`, `projectiles`, `missiles`, `mines`, `ribbon`, `chaos`; comma-separated). `ribbon` alone draws just the motion-trail ribbon(s) at the hull's authored hardpoints. |
| `--inspect-yaw <deg>` | Orbit azimuth (0 = eye on +Z, straight astern). Effects that run along the hull's aft axis — the motion-trail ribbon — foreshorten to a point at yaw 0, so use e.g. `90` (side) or `55` (three-quarter) to review them. |
| `--inspect-pitch <deg>` | Orbit elevation (default 22). |
| `--window WxH` | Window/backbuffer size (proof uses `2560x1440`). |

Existing look flags still apply: `--ships native|meshy`, `--fx native|enhanced`,
`--soft off`, `--bloom on`, `--asteroids …`, `--debris …`, `--flightFov …`.

## Controls

### Navigation
| Key | Action |
|-----|--------|
| `PgUp` / `PgDn` | Previous / next hull |
| `[` / `]` | Previous / next civilization |
| `D` | Toggle drone/utility hulls |

### Camera
| Input | Action |
|-------|--------|
| Left-drag | Orbit around the hull |
| Right- or middle-drag | Pan |
| Mouse wheel | Zoom (far ↔ very close) |
| Double-click | Focus |
| `R` | Reset to native preview framing |
| `A` | Slow auto-orbit (native hangar spin) |
| `F` | Toggle fly-by (cinematic pass) |
| `T` | In fly-by: toggle "hull moves past the camera" |

### Look
| Key | Action |
|-----|--------|
| `M` | Toggle native ⇄ Meshy art for this hull (preview) |
| `S` | Side-by-side (native left, Meshy right) |
| `M`, with a remodel pack | Swap the ship in place: classic → remodelled (→ Meshy, if that pack is installed too). Camera and effects stay as they are |
| `S`, with a remodel pack | Side-by-side: classic left, remodelled right |
| `K` | **Keep this choice** → writes `assets/ships/ship-art.json` |
| `C` | Cloak on/off; `+` / `-` cloak fraction |
| `L` | Cycle lighting (stock / bright / dark / Alderan) |
| `Q` | Soft particles on/off |
| `O` | Bloom on/off |
| `X` | Wireframe reference frame |
| `Z` | Normals (local axes) |
| `V` | Back-faces |
| `Y` | Side tint |

The remodelled look needs `ALLEGIANCE_REMODEL_PACK_PATH` (see `local.env.example`). The `look:` line shows what is on
screen, and says so when a ship has no remodel and stays classic. `K` does not save the remodelled look, and the look chosen for matches (Alt+L, MA-020) is separate. In the HD
comparison (`H`), `M` still switches the material. With `ships.damageWear` on, `2` also shows damage wear on the remodel.

### VFX sandbox (freely combinable — real renderers, real assets)
| Key | Action |
|-----|--------|
| `1` | Engine trail + nozzle glow |
| `2` | Damage smoke (25% hull fraction) |
| `3` | Explosion near the hull |
| `4` | Projectile stream (picker selects type) |
| `5` | Missile volley (picker selects type) |
| `6` | Mine field (picker selects type) |
| `8` | Motion-trail ribbon(s) only (native anchor / `trail.perEngine`), without the exhaust plume — the readable proof view |
| `9` | **Chaos** — everything on at once |
| `0` | Pause/step time |
| `Home` / `End` | Slower / faster slow-motion |
| `,` / `.` | Previous / next **projectile** type |
| `;` / `'` | Previous / next **missile** type |
| `?` | Next **mine** type |

The weapon/missile/mine pickers enumerate the **real core** (every `ProjectileType`,
missile type, mine type) — not a hard-coded list.

### Capture & notes
| Key | Action |
|-----|--------|
| `F11` | Real-backbuffer screenshot → `screenshots/inspect_<hull>_<ts>.png` |
| `Tab` | Cycle mark-bad tag (holes / transparent / flat / scale / texture / vfx-overlap / none) |
| `Enter` | **Mark bad** → append a line to `inspector-notes.jsonl` (hull, civ, camera pose, toggles, active VFX, screenshot) |
| `?` | (console) help |

## Per-hull art override (`assets/ships/ship-art.json`)

A committed map `{ "<ModelName|HullId>": "native" | "meshy" }`. Unlisted hulls default to
**native** (P566). The game (flight, hangar preview, remote ships) resolves each hull as:

> global `--ships` flag → per-hull override → native default

A Meshy override whose asset is missing falls back to native (logged once). Use the
inspector's `M` (preview) + `K` (keep this choice) keys to build this file — it is the
curated "good Meshy ships" list. Meshy assets are never deleted.

## Proofs

See `docs/reports/P565_HULL_INSPECTOR.md` and `docs/reports/P565_assets/` for real-window
2560×1440 screenshots of every showcase state.
