using System.Collections.Generic;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>CS1 — one station under construction that can be heard this frame. <paramref name="Id"/> is that of its asteroid.</summary>
public readonly record struct ConstructionSource(short Id, SimVec At, float Distance);

/// <summary>What to do with one construction's hum this frame.</summary>
public readonly record struct ConstructionSoundCommand(short Id, StationSoundAction Action, float Volume, SimVec At);

/// <summary>
/// CS1 — the hum of a station under construction: native's <c>AmbientSoundSite(pmodel, buildSound)</c> on every building effect
/// (<c>WinTrek/trekigc.cpp:1440-1442</c>), a loop that starts once and is held until its effect ends or leaves the view of the
/// sector (<c>:694-724</c>). Pure, and after its lists have grown it allocates nothing.
/// </summary>
public sealed class ConstructionSoundPlanner
{
    /// <summary>With 3D sound off: silent from here, native's authored distance (<c>ThreeDSound(1000)</c>, <c>sounddef.mdl:380</c>).</summary>
    public const float AudibleRadius = 1000f;

    /// <summary>With 3D sound off: the volume at the site itself, that of a station's own loop.</summary>
    public const float MaxVolume = StationAmbientSoundCurve.MaxVolume;

    /// <summary>More sites than this in one sector start with the nearest; the mix then keeps the loudest few of all world loops.</summary>
    public const int MaxLoops = 16;

    private readonly List<short> _playing = new();
    private readonly List<ConstructionSoundCommand> _commands = new();

    public int Playing => _playing.Count;

    public static float VolumeForDistance(float distance) =>
        distance >= AudibleRadius ? 0f : MaxVolume * (1f - System.MathF.Max(distance, 0f) / AudibleRadius);

    /// <summary>The commands of this frame, valid until the next call. An empty <paramref name="live"/> stops every hum.
    /// <paramref name="live"/> is cut to the nearest <see cref="MaxLoops"/>.</summary>
    public List<ConstructionSoundCommand> Plan(List<ConstructionSource> live)
    {
        _commands.Clear();
        while (live.Count > MaxLoops)
        {
            int far = 0;
            for (int i = 1; i < live.Count; i++) if (live[i].Distance > live[far].Distance) far = i;
            live.RemoveAt(far);
        }
        for (int i = _playing.Count - 1; i >= 0; i--)
        {
            bool still = false;
            foreach (var source in live) still |= source.Id == _playing[i];
            if (still) continue;
            _commands.Add(new(_playing[i], StationSoundAction.Stop, 0f, default));
            _playing.RemoveAt(i);
        }
        foreach (var source in live)
        {
            bool started = _playing.Contains(source.Id);
            if (!started) _playing.Add(source.Id);
            _commands.Add(new(source.Id, started ? StationSoundAction.Update : StationSoundAction.Start, VolumeForDistance(source.Distance), source.At));
        }
        return _commands;
    }
}
