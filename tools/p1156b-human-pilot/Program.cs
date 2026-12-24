using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

// P1156b — one scripted human for an unattended Humans vs AI match on loopback: no bot secret, takes whatever side the
// server gives and launches whenever it is docked. P1156b2 — it fights: it flies at the nearest enemy it sees and
// shoots, comes home when a base there is hit, and otherwise goes to an enemy base it has seen or on through the least used exit. It buys the same
// fighter every time and nothing else, and leaves command alone. It reports its side, its bases, the score and the result.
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
double nextAction = 0, nextMissile = 0, nextReport = 0;
short? readyShip = null, exitTaken = null;
short lastSector = -1;
var shields = new Dictionary<short, float>();
var hitUntil = new Dictionary<short, double>();
var used = new Dictionary<short, int>();
// PCore001: a light interceptor with two mini-guns, an afterburner and chaff. Every Iron Coalition garrison sells
// it. The ship the server gives at first (an advanced scout) is not for sale at the start of a match.
const short Fighter = 415;
ExpandedPartData[] weapons = [new(120, 1, 0, 255), new(120, 1, 1, 255), new(125, 1, 0, 255), new(80, 1, 0, 255)];
bool asked = false;
int launches = 0;
float worstShield = 1, worstHull = 1;
while (clock.Elapsed.TotalSeconds < seconds && !pilot.Lost)
{
    Thread.Sleep(50);
    if (pilot.Ack is not { } ack) continue;
    if (!ack.FValidated) { Console.WriteLine($"refused: {ack.CharNameOrFailureReason}"); return 1; }
    if (!asked) { pilot.SendPositionReq(-1); asked = true; }
    double now = clock.Elapsed.TotalSeconds;
    lock (pilot.Gate)
    {
        var world = pilot.World;
        var me = world.MyShipId is { } id && world.Ships.TryGetValue(id, out var found) ? found : null;
        bool docked = me is { StationId: >= 0 };
        bool flying = me is { StationId: < 0 } && world.Mission?.Stage == MissionStageMessage.StageStarted;
        string state = $"side={world.MySideId} stage={world.Mission?.Stage} {(docked ? "docked" : flying ? "flying" : "waiting")}"
            + (world.GameOverResult is { } over ? $" gameOver winner={over.SideWinner} '{over.GameoverMessage}'" : "");
        if (state != last) Console.WriteLine($"t={now:F0} {last = state}");
        if (me is null || world.MySideId is not { } side) continue;
        if (readyShip != me.ShipId) { pilot.SendPlayerReady(true, me.ShipId); readyShip = me.ShipId; }

        foreach (var (station, live) in world.StationLive)
            if (world.Stations.TryGetValue(station, out var own) && own.SideId == side)
            {
                // A new base starts without a shield and charges it; only a falling one is under attack.
                float before = shields.GetValueOrDefault(station, live.ShieldFraction);
                shields[station] = live.ShieldFraction;
                if (live.ShieldFraction < before - .001f) hitUntil[station] = now + 40;
                if (hitUntil.ContainsKey(station)) worstShield = Math.Min(worstShield, live.ShieldFraction);
                worstHull = Math.Min(worstHull, live.HullFraction);
            }
        if (now >= nextReport)
        {
            nextReport = now + 30;
            string Bases(bool ours) => string.Join(",", world.Stations.Values.Where(s => s.SideId == side == ours).OrderBy(s => s.StationId)
                .Select(s => world.StationLive.TryGetValue(s.StationId, out var l) ? $"{s.StationId}:{l.ShieldFraction:F2}/{l.HullFraction:F2}" : $"{s.StationId}"));
            var score = world.ScoreRoster.FirstOrDefault(s => s.CharacterName == args[1]);
            Console.WriteLine($"t={now:F0} score kills={score.Kills} deaths={score.Deaths} hull={me.HullId} guns={me.Loadout?.Count ?? 0} launches={launches} sector={me.SectorId} own=[{Bases(true)}] seen=[{Bases(false)}] worst={worstShield:F2}/{worstHull:F2}");
        }
        if (docked)
        {
            if (now < nextAction) continue;
            nextAction = now + 5;
            launches++;
            pilot.SendBuyLoadout(Fighter, true, weapons);
            continue;
        }
        if (!flying || me.Latest is not { } pose) continue;
        bool pod = me.Loadout is not { Count: > 0 };

        var enemy = pod ? null : world.Ships.Values.Where(s => s.SideId >= 0 && s.SideId != side && !s.IsNotVisible && !s.IsDead
            && s.Latest is not null && s.SectorId == me.SectorId).OrderBy(s => (s.Latest!.Position - pose.Position).LengthSquared()).FirstOrDefault();
        if (enemy?.Latest is { } target)
        {
            float distance = (target.Position - pose.Position).Length();
            var aim = target.Position + (target.Velocity - pose.Velocity) * Math.Min(1.5f, distance / 900f);
            var control = AutopilotSteering.Pursue(pose.Position, pose.Orientation, aim);
            if (distance < 250) control = control with { Throttle = .3f };
            pilot.CommandControls(control, distance < 1200 ? ShipControlState.AllWeapons : 0);
            if (distance < 1500 && now >= nextMissile) { pilot.SendFireMissile(); nextMissile = now + 8; }
            continue;
        }
        // Nobody here: home if a base is hit or this is a pod, else to an enemy base, else on through the least used exit.
        if (me.SectorId != lastSector) { lastSector = me.SectorId; exitTaken = null; }
        var bases = world.Stations.Values.Where(s => s.Position is { Length: 3 }).ToArray();
        var homes = bases.Where(s => s.SideId == side).ToArray();
        var wanted = pod ? homes : homes.Where(s => hitUntil.GetValueOrDefault(s.StationId) > now).ToArray();
        if (wanted.Length == 0) wanted = bases.Where(s => s.SideId >= 0 && s.SideId != side).ToArray();
        Vector3? point = null;
        if (wanted.OrderBy(s => s.ClusterId == me.SectorId ? 0 : 1).ThenBy(s => s.StationId).FirstOrDefault() is { Position.Length: 3 } goal)
        {
            if (goal.ClusterId == me.SectorId)
            {
                point = new Vector3(goal.Position[0], goal.Position[1], goal.Position[2]);
                // Circle a base instead of flying into it: touching one's own base docks the ship.
                if (!pod) point += new Vector3(MathF.Cos((float)now / 9), MathF.Sin((float)now / 9), .3f) * 900;
            }
            else if (world.Graph?.FindShortestPath(me.SectorId, goal.ClusterId) is { Count: > 1 } path)
            {
                var exit = world.Warps.Values.FirstOrDefault(w => w.ClusterId == path[0] && w.Position is { Length: 3 }
                    && world.Warps.TryGetValue(w.DestinationId, out var partner) && partner.ClusterId == path[1]);
                if (exit.Position is { Length: 3 } p) point = new Vector3(p[0], p[1], p[2]);
            }
        }
        if (point is null)
        {
            var exits = world.Warps.Where(w => w.Value.ClusterId == me.SectorId && w.Value.Position is { Length: 3 }).ToArray();
            if (exitTaken is null && exits.Length > 0)
            {
                exitTaken = exits.OrderBy(w => used.GetValueOrDefault(w.Key)).ThenBy(w => w.Key).First().Key;
                used[exitTaken.Value] = used.GetValueOrDefault(exitTaken.Value) + 1;
            }
            if (exitTaken is { } chosen && world.Warps.TryGetValue(chosen, out var way)) point = new Vector3(way.Position[0], way.Position[1], way.Position[2]);
        }
        pilot.CommandControls(point is { } to ? AutopilotSteering.Pursue(pose.Position, pose.Orientation, to)
            : new ControlData { Throttle = 1, Yaw = 0.2f * MathF.Sin((float)now / 7) });
    }
}
Console.WriteLine($"t={clock.Elapsed.TotalSeconds:F0} done lost={pilot.Lost} worst own base shield/hull {worstShield:F2}/{worstHull:F2}");
pilot.SendLogoff();
return 0;
