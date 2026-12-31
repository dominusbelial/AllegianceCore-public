// P256 — internal test seams. The in-repo MonoGame test project and the /tmp
// live-verify harness both reach the headless candidate-ordering core
// (Game1.SelectCandidates + its support types) to prove the autopilot-target
// priority tiers against a real server/client session. Mirrors the existing
// InternalsVisibleTo usage on Allegiance.Server (Properties/AssemblyInfo.cs).
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Allegiance.ClientCore.MonoGame.Tests")]
[assembly: InternalsVisibleTo("P256Verify")]
[assembly: InternalsVisibleTo("p1090-smoke-proof")]
[assembly: InternalsVisibleTo("hud2-proof")]
[assembly: InternalsVisibleTo("br1-ready-looks")]
[assembly: InternalsVisibleTo("sm1-sector-map-proof")]
[assembly: InternalsVisibleTo("sk1-sky-proof")]
[assembly: InternalsVisibleTo("ma031-vr-comfort-proof")]
[assembly: InternalsVisibleTo("ma013-joystick-proof")]
[assembly: InternalsVisibleTo("ma027-cockpit-proof")]
[assembly: InternalsVisibleTo("bm1-bomb-missions-proof")]
