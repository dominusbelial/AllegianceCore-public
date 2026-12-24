using System.Globalization;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Model;

/// <summary>What goes on around the pilot, second by second, without a window: to find the moments worth listening to.</summary>
internal static class Survey
{
    public static int Run(string recording, string output)
    {
        using var replay = new MatchReplay(recording, "survey");
        using var session = new ConnectionSession();
        session.World.OwnEchoDropPredicate = static (_, _, _, _) => false;
        session.World.ReckonOwnShip = true;
        replay.CheckCore(session.World.MissionCoreResolver);
        double length = replay.DurationMicroseconds / 1e6;
        Console.WriteLine($"length {length:0} s");
        using var csv = new StreamWriter(output);
        csv.WriteLine("second,docked,sector,ships_sector,bolts_sector,bolts_600m,bolts_3km,hits,hits_me,explosions,missiles_sector,tracked,nearest_ship,speed,new_contacts");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int second = 0; second < length; second++)
        {
            int bolts = 0, near = 0, mid = 0, hits = 0, mine = 0, blasts = 0, tracked = 0, contacts = 0;
            for (int step = 1; step <= 10; step++)
            {
                replay.AdvanceTo(session, (long)((second + step / 10d) * 1e6));
                lock (session.Gate)
                {
                    var w = session.World;
                    var me = w.MyShipId is { } id && w.Ships.TryGetValue(id, out var own) ? own : null;
                    long now = (long)((second + step / 10d) * 1000);
                    w.PruneExpiredProjectiles(now);
                    foreach (var h in w.TakeHitSoundEvents()) if (h.ClusterId == me?.SectorId) { hits++; if (h.TargetId == w.MyShipId) mine++; }
                    foreach (var e in w.TakeExplosionSoundEvents()) if (e.ClusterId == me?.SectorId) blasts++;
                    w.TakeCollisionEvents(); w.TakeSoundEvents(); w.TakeClusterWarningCues(); w.TakeFeedbackLines(); w.TakeCameraOverrideRequests();
                    contacts += w.TakeNewContactCues().Count(c => c.IsEnemy);
                    if (w.MissileTrack.IsTracked) tracked++;
                    if (step != 10 || me?.Latest is not { } up) continue;
                    foreach (var p in w.Projectiles)
                    {
                        float d = (p.PositionAt(now) - up.Position).Length();
                        bolts++;
                        if (d < 600) near++;
                        if (d < 3000) mid++;
                    }
                    float nearest = float.MaxValue;
                    int ships = 0;
                    foreach (var s in w.Ships.Values)
                        if (s.SectorId == me.SectorId && s != me && !s.IsDead && !s.IsGone && s.StationId < 0 && s.Latest is { } o) { ships++; nearest = Math.Min(nearest, (o.Position - up.Position).Length()); }
                    csv.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"{second},{(me.StationId >= 0 ? 1 : 0)},{me.SectorId},{ships},{bolts},{near},{mid},{hits},{mine},{blasts},{w.Missiles.Values.Count(m => m.ClusterId == me.SectorId)},{tracked},{(nearest == float.MaxValue ? -1 : nearest):0},{up.Velocity.Length():0},{contacts}"));
                }
            }
        }
        Console.WriteLine($"played silently in {clock.Elapsed.TotalSeconds:0.0} s");
        return 0;
    }
}
