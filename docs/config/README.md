# Additive server configuration manifests

`server-options.v2.json` records post-freeze C# settings using RS-H17's stable
`owner_class.property` ids, public JSON paths, activation, sensitivity and
supported/refused dispositions. Its `extends` names the frozen v1 manifest.
Absent `quickPlayBalance` is false. The public perpetual-battle preset opts in.
The option applies only to NA side requests; explicit side choices do not change.
Human classification reuses the operator's `playLog.botNames` patterns; NPCs and
matching external bot peers contribute to the total-count tie breaker.

This additive file is documentation for the C# change and the subsequent Rust
compatibility review. The frozen oracle and Rust sources are outside P1132's
scope and remain untouched. A Rust lane must consume this extension, refresh its
resolved-config corpus and enforce the new refused setting before claiming v2
configuration compatibility. This file does not enable a Rust backend.
