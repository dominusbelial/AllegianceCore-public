using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Allegiance.Core.Tests")]
[assembly: InternalsVisibleTo("Allegiance.ClientCore.Tests")]
[assembly: InternalsVisibleTo("Allegiance.SinglePlayer")]   // P775 — TrainingHost.CreateDrone announces its drones (trainingmission.cpp:620-623)
[assembly: InternalsVisibleTo("livecombat")]
[assembly: InternalsVisibleTo("chatdemo")]
[assembly: InternalsVisibleTo("vizfight")]
[assembly: InternalsVisibleTo("hullhit-proof")]
[assembly: InternalsVisibleTo("hitsound-proof")]
[assembly: InternalsVisibleTo("shieldflare-proof")]

[assembly: InternalsVisibleTo("receive-proof")]
// P813c — the fault-injection tool reads the reconnect-grace counters and uses
// ShipSpawner to place a deterministic arena (same seam the test suites use).
[assembly: InternalsVisibleTo("reconnect-fault")]
[assembly: InternalsVisibleTo("p817-gotoplan-proof")]
// P853b — the host-editing proof reads the authoritative mission state (the
// second vantage point for the rename + params echo).
[assembly: InternalsVisibleTo("p853b-hostedit-proof")]

// P895 bounded local transport A/B uses the existing deterministic spawn seam.
[assembly: InternalsVisibleTo("p895-transport-proof")]
// RS-H02 — the journal replay driver (tools/rs-oracle/journal-replay.csproj) reads
// the tape format and the ServerHost drain seeds (PendingLaneSnapshot,
// BufferedBytesForPeer, JournalConfig, the drain-limit statics).
[assembly: InternalsVisibleTo("journal-replay")]
// RS-H04 — the state/offer hash proof runner drives the seeded scenario and reads the
// recorder seams (TestSeedPeers, TestPublicationCapture, FlushBroadcastSnapshots).
[assembly: InternalsVisibleTo("rs-oracle-state-hash-runner")]

// RS-H17: config-only oracle; never boots a world or binds a listener.
[assembly: InternalsVisibleTo("config-dump")]
[assembly: InternalsVisibleTo("rs-oracle-runner")]

// NG2 — the shield-flare capture places the enemy ship beside the pilot (ShipSpawner).
[assembly: InternalsVisibleTo("ng2-shield-flares-proof")]
[assembly: InternalsVisibleTo("ma041-movement-proof")]
[assembly: InternalsVisibleTo("os2-bounce-lab")]   // OS2 — the own-ship bounce against the real server, on a simulated line
[assembly: InternalsVisibleTo("os2-window-proof")]
[assembly: InternalsVisibleTo("ma038-delay-comparison")]
[assembly: InternalsVisibleTo("lm1-bot-match")]   // LM1 — counts hits and lost stations in one bot match
[assembly: InternalsVisibleTo("sb1-battle-log-proof")]   // SB1 — cost and one match seen from both sides
[assembly: InternalsVisibleTo("ac1-commander-proof")]   // AC1 — who commands and who buys, as the server sees it
[assembly: InternalsVisibleTo("fs1-final-shot-proof")]   // FS1 — lets a base fall in a real skirmish
[assembly: InternalsVisibleTo("ap1d-online-proof")]   // AP1D — the wing of the bomber the AI flies, as the server sees it
[assembly: InternalsVisibleTo("bm1-bomb-missions-proof")]   // BM1 — who flies with the leader of a bomb run, as the server sees it
[assembly: InternalsVisibleTo("pz1-prizes-proof")]   // PZ1 — prizes and empty guns in one match, as the server sees them
