# RS-H61 export oracle

An independent differential for the Rust visibility-export port
(`src/Allegiance.Server.Rust/src/broadcast/export.rs`). The C# arm drives the
**unchanged production sweeps** inside a bare `Server` (a synthetic mission, the
P603 peer seam, the real `BroadcastPublisher` sink); the Rust arm drives
`broadcast::export` and offers into the RS-H60 `broadcast::publisher`. Both print
the same trace — step, tick, recipient, frame index, message ids and the frame as
raw hex — and the traces must be identical, then identical to the goldens.

```
python3 tools/rs-export-oracle/check.py --write   # first run / refresh goldens
python3 tools/rs-export-oracle/check.py           # strict (8 tapes + 2 controls)
python3 tools/rs-export-oracle/live.py            # two unchanged clients, two sides
```

Tapes (`scripts/*.script`, JSON; the world is synthetic — no corpus, no private
data):

| tape | case |
| --- | --- |
| `first-discovery` | first sight of every object kind (ship, station, mine, probe, asteroid + building effect, warp, treasure), per-side station identity, the status audience vs the identity gate |
| `lost-cloak` | a cloak-hidden enemy: no identity while unseen, spotted copy on sight, hidden last-known copy (Unknown bit) when the contact is lost |
| `id-reuse` | a destroyed ship whose id is reused: latch/cache expiry, the fresh identity, the fresh ship's hidden edge |
| `invisible-enemy-join` | a joiner on a side that has never seen an enemy: the join dump carries no field of it |
| `allied-sharing` | two allied sides see the same statics; both audiences receive them |
| `three-side-groups`, `four-side-groups` | 3- and 4-side fan-out, several peers per side, mines to three seeing sides |
| `join-refresh` | the 600-tick identity self-heal by phase slot, the join announcement/dump |
| `live-session` | the two-side tape used by `live.py` |

Negative controls compile real source mutants in a disposable `.scratch` copy of
the crate (the tree is never mutated) and require the check to fail with the
step, tick, recipient, object and field named:

* `unseen-status-leak` — a side that lost sight of an enemy is still handed the
  spotted copy (the hidden-unchanged early return is disabled);
* `swapped-sweep-order` — the discovery sweep emits rocks before warps.

`live.py` seats two unchanged clients (`Allegiance.Core.Transport.TcpTransport`)
on two sides through `examples/join_serve`; the per-recipient export frames the
C# sweeps computed for the same tape are fed through the Rust publisher, and each
client's received messages must equal that peer's C# frames byte for byte.
