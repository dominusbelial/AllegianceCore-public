using Allegiance.ClientCore.Session;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

// P1156b — one scripted human for an unattended Humans vs AI match on loopback: no bot secret, takes whatever side the
// server gives, launches whenever it is docked and flies slow turns. It reports its side, station and the result.
if (args.Length != 3 || !ushort.TryParse(args[0], out ushort port) || !int.TryParse(args[2], out int seconds))
{
    Console.Error.WriteLine("usage: p1156b-human-pilot PORT NAME SECONDS   (loopback only)");
    return 2;
}
using var pilot = new ConnectionSession();
pilot.Connect(port, args[1]);
pilot.SendLogonRequest(new() { CharacterName = args[1], CDKey = "ABCDEFGHIJKL", ClientVersion = "2.0.0", FedsrvVer = LogonRequest.MsgVer, Time = 1 });
var clock = System.Diagnostics.Stopwatch.StartNew();
string last = "";
double nextAction = 0;
short? readyShip = null;
bool asked = false;
while (clock.Elapsed.TotalSeconds < seconds && !pilot.Lost)
{
    Thread.Sleep(200);
    if (pilot.Ack is not { } ack) continue;
    if (!ack.FValidated) { Console.WriteLine($"refused: {ack.CharNameOrFailureReason}"); return 1; }
    if (!asked) { pilot.SendPositionReq(-1); asked = true; }
    string state;
    bool docked = false, flying = false;
    short? ship;
    lock (pilot.Gate)
    {
        var world = pilot.World;
        ship = world.MyShipId;
        var me = ship is { } id && world.Ships.TryGetValue(id, out var found) ? found : null;
        docked = me is { StationId: >= 0 };
        flying = me is { StationId: < 0 } && world.Mission?.Stage == MissionStageMessage.StageStarted;
        state = $"side={world.MySideId} stage={world.Mission?.Stage} {(docked ? "docked" : flying ? "flying" : "waiting")}"
            + (world.GameOverResult is { } over ? $" gameOver winner={over.SideWinner} '{over.GameoverMessage}'" : "");
    }
    if (state != last) Console.WriteLine($"t={clock.Elapsed.TotalSeconds:F0} {last = state}");
    if (ship is { } mine && readyShip != mine) { pilot.SendPlayerReady(true, mine); readyShip = mine; }
    if (docked && clock.Elapsed.TotalSeconds >= nextAction) { pilot.SendDocked(); nextAction = clock.Elapsed.TotalSeconds + 5; }
    if (flying) pilot.CommandControls(new ControlData { Throttle = 1, Yaw = 0.2f * MathF.Sin((float)clock.Elapsed.TotalSeconds / 7) });
}
Console.WriteLine($"t={clock.Elapsed.TotalSeconds:F0} done lost={pilot.Lost}");
pilot.SendLogoff();
return 0;
