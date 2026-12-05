using Allegiance.Core.Model;

namespace Allegiance.Server;

/// <summary>Creation-time NA fill: Igc/igc.h:1280-1281 initializes rgCivID to NA;
/// FedSrv/fsmission.cpp:175-198 draws by swap-remove and refills on exhaustion.
/// P825 uses the lobby's legal pool (WinTrek/teamscreen.cpp:897-916) and excludes
/// configured fixed sides before each refill, as required by the match config.</summary>
internal static class MatchCivilizations
{
    internal static void Validate(GameConfig game, StaticCore core, bool research = false)
    {
        if (game.Teams < 1 || game.Teams > short.MaxValue)
            throw new InvalidDataException($"game '{game.Name}': teams must be between 1 and {short.MaxValue}");
        if (game.CivIds is null || game.CivIds.Length < game.Teams)
            throw new InvalidDataException($"game '{game.Name}': civIds requires at least one entry per team (null or -1 = random)");
        for (int side = 0; side < game.Teams; side++)
        {
            int id = game.CivIds[side];
            if (id == -1) continue;
            if (id < 0 || id > short.MaxValue)
                throw new InvalidDataException($"game '{game.Name}' side {side}: civilization ID {id} is out of range; use null or -1 for random");
            if (!core.Civilizations.ContainsKey((short)id))
            {
                string context = $"game '{game.Name}' side {side} civ {id}: ";
                string detail = $"unknown civilization ID {id}; use null or -1 for random";
                if (research) throw new InvalidDataException(context + "no valid research plan: " + detail);
                // Preserve the fixed, non-research Mission.Assemble error contract.
                throw new InvalidOperationException(context + detail);
            }
        }
        if (game.CivIds.Take(game.Teams).Contains(-1) && Pool(game, core).Length == 0)
            throw new InvalidDataException($"game '{game.Name}': no legal random civilizations remain after excluding fixed sides");
    }

    /// <summary>P929 experiment policy, not a native rule: with civRotation=alternate, match N
    /// gives side s the civilization resolved for side (s + N - 1) mod teams. Match 1 is unchanged.</summary>
    internal static int[] Rotate(GameConfig game, int[] civIds, int match)
    {
        if (game.CivRotation is not ("off" or "alternate"))
            throw new InvalidDataException($"game '{game.Name}': civRotation must be off or alternate");
        int shift = game.CivRotation == "off" || civIds.Length < 2 ? 0 : (match - 1) % civIds.Length;
        return shift == 0 ? civIds : Enumerable.Range(0, civIds.Length).Select(s => civIds[(s + shift) % civIds.Length]).ToArray();
    }

    internal static string Describe(GameConfig game, int match) => game.CivRotation == "off" ? ""
        : $" civRotation={game.CivRotation} civShift={(match - 1) % Math.Max(1, game.Teams)}";

    private static int[] Pool(GameConfig game, StaticCore core) => Server.LegalLobbyCivs(core)
        .Select(c => (int)c.CivilizationId).Except(game.CivIds.Take(game.Teams).Where(id => id >= 0)).ToArray();

    internal static int[] Resolve(GameConfig game, StaticCore core, int seed,
        Allegiance.Core.Determinism.ISimTape? tape = null)
    {
        Validate(game, core);
        var result = game.CivIds.Take(game.Teams).ToArray();
        var pool = Pool(game, core);
        var remaining = (int[])pool.Clone();
        // RS-H03 — the civ-selection generator is its own stream; with a recorder the
        // SAME seeded instance draws and one record is written per draw.
        Random random = tape is null ? new Random(seed)
            : new Allegiance.Core.Determinism.RecordingRandom(new Random(seed),
                Allegiance.Core.Determinism.TapeStreams.Civ, tape);
        int count = remaining.Length;
        for (int side = 0; side < result.Length; side++)
        {
            if (result[side] != -1) continue;
            int index = count == 1 ? 0
                : Allegiance.Core.Determinism.Rng.Next(random, Allegiance.Core.Determinism.TapeSites.CivResolveDraw, count);
            result[side] = remaining[index];
            remaining[index] = remaining[--count];
            if (count == 0) { pool.CopyTo(remaining, 0); count = pool.Length; }
        }
        return result;
    }
}
