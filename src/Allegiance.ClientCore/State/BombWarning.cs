using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Collision;

namespace Allegiance.ClientCore.State;

/// <summary>A port addition: warns the pilot of an enemy bomb probe (the Nova Bomb Reactor) in the same sector. The server
/// exports an enemy probe only after the pilot's side has seen it, so nothing hidden is given away.</summary>
public sealed class BombWarning
{
    /// <summary>The computer's voice: "Red alert".</summary>
    public const string Voice = "vo_sal_redalert";
    /// <summary>A shot with a blast at least this large makes a probe a bomb; the Nova Bomb has 3,000 m.</summary>
    public const float BombBlast = 1000f;
    /// <summary>Several bombs at once give one call.</summary>
    public const double VoicePause = 6;

    private readonly HashSet<short> _called = [];
    private double _voiceAt = double.NegativeInfinity;

    /// <summary>Metres to the nearest enemy bomb, or null.</summary>
    public float? Distance { get; private set; }

    public static bool IsBomb(StaticCore core, DataProbeTypeIGC probe) =>
        core.ProjectileTypes.TryGetValue(probe.ProjectileTypeId, out var shot) && shot.BlastRadius >= BombBlast;

    /// <summary>An enemy's bomb: the own side's shots spare the pilot.</summary>
    public static bool IsEnemyBomb(ClientWorld world, StaticCore core, ProbeEntity probe, short mySide) =>
        probe.SideId != mySide && !world.AreAllied(probe.SideId, mySide)
        && core.ProbeTypes.TryGetValue(probe.ProbetypeId, out var type) && IsBomb(core, type);

    /// <summary>Looks for bombs in the pilot's sector. True when the voice should speak now.</summary>
    public bool Update(ClientWorld world, StaticCore? core, short sector, short mySide, Vector3 position, double now)
    {
        Distance = null;
        if (core is null) return false;
        _called.RemoveWhere(id => !world.Probes.ContainsKey(id));
        bool fresh = false;
        foreach (var probe in world.Probes.Values)
        {
            if (probe.ClusterId != sector || !IsEnemyBomb(world, core, probe, mySide)) continue;
            float distance = (probe.Position - position).Length();
            if (Distance is not { } nearest || distance < nearest) Distance = distance;
            fresh |= _called.Add(probe.ProbeId);
        }
        if (!fresh || now - _voiceAt < VoicePause) return false;
        _voiceAt = now;
        return true;
    }

    public void Clear() => Distance = null;
}
