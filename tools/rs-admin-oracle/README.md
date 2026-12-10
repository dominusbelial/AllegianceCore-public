# RS-H65 — admin/process oracle

The differential proof for the Rust admin and process plane
(`src/Allegiance.Server.Rust/src/service/admin*`) against the unchanged C#
server (`Server.Console.cs`, `Server.AdminCheats.cs`, `Server.Spectate.cs`,
`Server.Skills.cs`, the `RunAsync`/`Shutdown` lifecycle of
`Server.Lifecycle.cs`).

Both arms replay the **same recorded, bounded stdin/chat-command script**:

- **C# arm** (`Program.cs`, `diff` mode): boots the unchanged production
  server (the RS-H55 reflection pattern and `_testSendCapture` seam), feeds
  the console lines through `RequestConsoleCommand` + `ProcessConsoleCommands`,
  the cheat/spectator lines through `TestProcessDatagram`, and runs the drain
  through the `LobbyHeartbeat` internal seam (one synchronous pump, then the
  Dispose DELETE where `Server.Shutdown` disposes the production heartbeat).
- **Rust arm** (`main` driver built as the `admin_oracle` example): the
  `service::admin` plane over the mirrored world facts, the same fake lobby
  (`fake_lobby.py`) for the drain's deregistration DELETE.

`check.py` compares, per step: the console text (chat-ring timestamps and the
console uptime normalized — both per-run by design and named in the report),
the ordered outgoing packets as raw hex per message, the requests the fake
directory recorded (the register body is the RS-H32/H64 payload contract and
is compared by those oracles; the DELETE's path/identity is compared here) and
the plane state (seats, spectator overrides, authenticated set, time scale,
cheat-gate outcome). The seating steps (join/logon/position/advance) and the
ordinary chat relay/fan-out belong to the RS-H53/54/55 planes: their console
noise and packets are excluded by prefix, and only the resulting seats and the
admin plane's own packets (QUIT_MISSION, the individual no-filter replies) are
compared.

Scenarios: `console_basic` (every console command, refusals and caps),
`console_seated` (seated roster, say/whisper/boot with the packet bytes),
`cheats` (unauthorized refused → relayed, wrong-bearer guess counted, secret
bootstrap, authorized relocate/timescale/egress applied with isolated side
effects), `spectate_drain` (spectator recording/clearing/spoof refusal, the
SIGTERM drain: register → DELETE → `[shutdown] clean:` receipt, exit 0).

Negative controls (item 4), each of which `check.py` must catch **and name**
(scenario, step, field):

- `--mutant apply-unauthorized` — a relocate the cheat gate refused for a
  non-privileged sender is applied anyway;
- `--mutant skip-delete` — the SIGTERM drain skips the directory
  deregistration DELETE.

`live.py` (item 3) starts two REAL processes on the same stdin script —
`examples/admin_serve` (real stdin reader + real `signal(2)` handlers) and
the production `Server.RunAsync` via `dotnet rs-admin-oracle.dll serve` —
sends a real SIGTERM and compares the drain order (register, then exactly one
DELETE after the trigger), the `[shutdown] clean:` receipt shape (the tick and
overrun counts are each process's own loop counts), the shared console command
output and the exit code (both 0).

## Run

```sh
python3 tools/rs-admin-oracle/check.py --write   # refresh the owned goldens
python3 tools/rs-admin-oracle/check.py           # strict
python3 tools/rs-admin-oracle/live.py            # the real-process proof
```

No shared file (`Cargo.toml`, `Cargo.lock`, `lib.rs`, `service.rs`, ledgers,
glossary, the frozen modules) is pinned; the manifest pins only this directory
and the owned Rust sources. `.scratch/rs-h65/` holds the per-run working data
and is never read by strict mode.