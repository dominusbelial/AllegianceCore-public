using System.IO.Compression;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Wire;

/// <summary>Finds and cuts a busy stretch of a match recording, for the ships and shots around the blasts.</summary>
internal static class Recording
{
    private static (MatchReplay, ConnectionSession) Open(string file)
    {
        var replay = new MatchReplay(file, "hx1");
        var session = new ConnectionSession();
        session.World.OwnEchoDropPredicate = static (_, _, _, _) => false;
        replay.CheckCore(session.World.MissionCoreResolver);
        return (replay, session);
    }

    public static int Scan(string file, int leastShips)
    {
        var (replay, session) = Open(file);
        using var _ = replay; using var __ = session;
        const int Window = 14;
        var rows = new List<(int Second, int Blasts, int Big, int Ships, int Shots, int Sector, bool Docked)>();
        for (int second = 0; second < replay.DurationMicroseconds / 1e6; second++)
        {
            int blasts = 0, big = 0, ships = 0, shots = 0, sector = -1; bool docked = true;
            for (int step = 1; step <= 5; step++)
            {
                replay.AdvanceTo(session, (long)((second + step / 5d) * 1e6));
                lock (session.Gate)
                {
                    var w = session.World;
                    var me = w.MyShipId is { } id && w.Ships.TryGetValue(id, out var own) ? own : null;
                    w.PruneExpiredProjectiles((long)((second + step / 5d) * 1000));
                    foreach (var e in w.TakeExplosionSoundEvents())
                        if (e.ClusterId == me?.SectorId) { blasts++; if (e.Type > 3) big++; }
                    w.TakeHitSoundEvents(); w.TakeCollisionEvents(); w.TakeSoundEvents(); w.TakeClusterWarningCues(); w.TakeFeedbackLines(); w.TakeCameraOverrideRequests();
                    if (step != 5 || me is null) continue;
                    (sector, docked) = (me.SectorId, me.StationId >= 0);
                    ships = w.Ships.Values.Count(s => s.SectorId == me.SectorId && !s.IsDead && !s.IsGone && s.StationId < 0);
                    shots = w.Projectiles.Count;
                }
            }
            rows.Add((second, blasts, big, ships, shots, sector, docked));
        }
        Console.WriteLine($"HX1_SCAN {rows.Count} s; blasts in one second at most {rows.Max(r => r.Blasts)}");
        var windows = Enumerable.Range(0, Math.Max(0, rows.Count - Window)).Select(i => rows.GetRange(i, Window))
            .Where(w => w.All(r => !r.Docked && r.Sector == w[0].Sector) && w.Average(r => r.Ships) >= leastShips)
            .OrderByDescending(w => w.Sum(r => r.Blasts));
        var shown = new List<int>();
        foreach (var w in windows)
        {
            if (shown.Any(s => Math.Abs(s - w[0].Second) < Window)) continue;
            shown.Add(w[0].Second);
            Console.WriteLine($"HX1_SCAN from {w[0].Second,5} s: {w.Sum(r => r.Blasts) / (double)Window:0.0} blasts/s ({w.Sum(r => r.Big)} large), {w.Average(r => r.Ships):0} ships, {w.Average(r => r.Shots):0} shots, sector {w[0].Sector}");
            if (shown.Count == 8) break;
        }
        return 0;
    }

    /// <summary>What only lives for a moment is left out of the time before the cut; the world of that time is kept.</summary>
    private static readonly HashSet<ushort> Passing =
    [
        LightShipsUpdate.Fmid, HeavyShipsUpdate.Fmid, GunfireBatch.Fmid, ProjectileInstance.Fmid, ProjectileHullHit.Fmid, ShieldFlare.Fmid,
        ExplosionEvent.Fmid, MissileUpdate.Fmid, MissileLockUpdate.Fmid,
    ];

    private sealed class Cutter(BinaryWriter writer, double start) : IWireRecorder
    {
        public double Now;
        public int Kept;
        public void Write(ReadOnlySpan<byte> packet)
        {
            var messages = FedPacket.Unpack(packet);
            if (Now < start - 8) messages = [.. messages.Where(m => !Passing.Contains(BitConverter.ToUInt16(m, 2)))];
            if (messages.Length == 0) return;
            var whole = FedPacket.Pack(messages);
            // The eight seconds before the cut fill the sector with ships again; they are played in one second.
            double at = Now < start ? Math.Max(0, 1 + (Now - start) / 8) : 1 + Now - start;
            writer.Write((long)(at * 1e6)); writer.Write(whole.Length); writer.Write(whole);
            Kept++;
        }
    }

    public static int Cut(string file, double start, double seconds, string output)
    {
        var (replay, session) = Open(file);
        using var _ = replay; using var __ = session;
        using var writer = new BinaryWriter(new GZipStream(File.Create(output), CompressionLevel.Fastest));
        writer.Write("P729RPL2");
        var cutter = new Cutter(writer, start);
        session.Recording = cutter;
        for (long tick = 0; tick < (long)((start + seconds) * 60); tick++)
        {
            cutter.Now = tick / 60d;
            replay.AdvanceTo(session, (long)(cutter.Now * 1e6));
        }
        Console.WriteLine($"HX1_CUT {cutter.Kept} deliveries, {seconds:0} s from {start:0} s");
        return 0;
    }
}
