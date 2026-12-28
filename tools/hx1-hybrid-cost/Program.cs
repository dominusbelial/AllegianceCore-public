// HX1 — what the hybrid explosions (visuals.explosions.ejecta) cost on a real graphics card, and pictures of them.
//
//   hx1-hybrid-cost cost OUT_DIR SCENE[,SCENE] [--size 3840x2160] [--detail Medium] [--passes 6] [--battle FILE.alr]
//                   [--msaa Off|Msaa4] [--marks block|all] [--visuals key=on,...]
//       Plays each scene again and again on a fixed clock, by turns with the flag off and on, and compares the same
//       frame of each pass. Never waits for vertical sync; two frames may be on their way to the card, as in the game.
//       SCENE: far1 far5 far20 far100 fill1 fill5 inside base battle calm.
//       --battle: ships, shots and trails of a cut recording around the blasts (see "cut"); without it the own ship is alone.
//       --marks all: time after every part of the explosion pass. That slows the card a little, so take totals from "block".
//   hx1-hybrid-cost first on|off [--size ...] [--detail ...]     the first blast of a fresh game: is there a hitch?
//   hx1-hybrid-cost pictures OUT_DIR [--size ...] [--detail ...] [--types 3,4,7] [--dist near,middle,far] [--ages 0.1,0.3,...] [--flag on|off]
//   hx1-hybrid-cost hide [--types 3,4,7] [--flag on|off]         how much of what lies behind a blast can be seen, every half second
//   hx1-hybrid-cost series OUT_DIR SCENE FROM COUNT STEP [--crop WxH] [...]    frames FROM, FROM+STEP, ... of a scene
//   hx1-hybrid-cost scan RECORDING.alrec [SECTOR_MIN_SHIPS]       the busiest stretches of a match recording
//   hx1-hybrid-cost cut RECORDING.alrec START_SECOND SECONDS FILE.alr
//
// --clock SECONDS: how long the game has been running already; --detail, --msaa, --size and --visuals go with every command that draws.
// Run from the repository root after building the game in the same configuration, with ALSOFT_DRIVERS=null SDL_VIDEODRIVER=offscreen.
// ALLEGIANCE_ARTWORK_PATH must be set. Recordings and cuts contain other people's names: keep them out of the repository.
using System.Globalization;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Option(string name, string fallback) => Array.IndexOf(args, name) is >= 0 and var i ? args[i + 1] : fallback;
switch (args[0])
{
    case "scan": return Recording.Scan(args[1], args.Length > 2 ? int.Parse(args[2]) : 20);
    case "cut": return Recording.Cut(args[1], double.Parse(args[2]), double.Parse(args[3]), args[4]);
}
string work = Path.Combine(Path.GetTempPath(), "hx1-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(work);
try
{
    int[] size = [.. Option("--size", "3840x2160").Split('x').Select(int.Parse)];
    using var stage = new Stage(work, size[0], size[1], Option("--detail", "Medium"), Option("--msaa", "Off"), Option("--visuals", ""), Option("--battle", "")) { Clock = Option("--clock", "") is { Length: > 0 } clock ? double.Parse(clock) : null };
    switch (args[0])
    {
        case "cost": Cost.Run(stage, args[1], args[2].Split(','), int.Parse(Option("--passes", "6")), Option("--marks", "block") == "all"); break;
        case "first": Cost.First(stage, args[1] == "on"); break;
        case "pictures": Pictures.Stills(stage, args[1], Option("--types", "3,4,7"), Option("--dist", "near,middle,far"), Option("--ages", "0.1,0.3,0.8,2,4"), Option("--flag", "on")); break;
        case "hide": Pictures.Hide(stage, Option("--types", "3,4,7"), Option("--flag", "on")); break;
        case "series": Pictures.Series(stage, args[1], args[2], int.Parse(args[3]), int.Parse(args[4]), int.Parse(args[5]), Option("--crop", ""), Option("--flag", "on")); break;
        default: throw new ArgumentException("see the header of Program.cs");
    }
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
finally { Directory.Delete(work, true); }
