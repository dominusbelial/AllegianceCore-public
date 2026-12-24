namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>SD1 — running counts of what happened to sounds, per kind. Written by <see cref="SoundManager"/> on the game
/// thread, read by the measuring tool (<c>tools/sd1-sound-lab</c>). Plain counters: no allocation.</summary>
public sealed class SoundMixStats
{
    private static readonly int Kinds = Enum.GetValues<SoundCategory>().Length;
    /// <summary>A sound was asked for.</summary>
    public readonly int[] Asked = new int[Kinds];
    /// <summary>A sound began to play on the device.</summary>
    public readonly int[] Started = new int[Kinds];
    /// <summary>It was stopped or silenced in its first budget pass: only its first frame was heard.</summary>
    public readonly int[] Clipped = new int[Kinds];
    /// <summary>It was stopped or silenced later, before its own end.</summary>
    public readonly int[] Cut = new int[Kinds];
    /// <summary>A silenced loop became audible again.</summary>
    public readonly int[] Resumed = new int[Kinds];
    /// <summary>It was not started but counted into the distant battle layer, or left out because an equal one had just begun.</summary>
    public readonly int[] Merged = new int[Kinds];
    /// <summary>Voices heard in the last frame.</summary>
    public int Audible;
}
