using System.Text.Json.Serialization;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>SD1 — which volume setting a sound belongs to.</summary>
public enum SoundGroup { Effects, OwnShip, Voices, Music }

/// <summary>SD1 — the player's volumes in percent, saved in <c>player.json</c>. 100 is the level the game always had, so the
/// default changes nothing for anybody.</summary>
[method: JsonConstructor]
public readonly record struct SoundVolumes(int All = 100, int Effects = 100, int OwnShip = 100, int Voices = 100, int Music = 100)
{
    public const int Step = 10;
    public static readonly SoundVolumes Default = new(100, 100, 100, 100, 100);

    public SoundVolumes Normalized() => new(Fit(All), Fit(Effects), Fit(OwnShip), Fit(Voices), Fit(Music));
    private static int Fit(int percent) => Math.Clamp(percent, 0, 100);

    /// <summary>Squared, so that half way down sounds like about half: 50 is -12 dB.</summary>
    public static float Curve(int percent) { float x = Fit(percent) / 100f; return x * x; }

    /// <summary>In the order of the menu: 0 all, 1 effects, 2 own ship, 3 voices and warnings, 4 music.</summary>
    public int this[int row] => row switch { 0 => All, 1 => Effects, 2 => OwnShip, 3 => Voices, _ => Music };
    public SoundVolumes With(int row, int percent) => row switch
    {
        0 => this with { All = Fit(percent) }, 1 => this with { Effects = Fit(percent) }, 2 => this with { OwnShip = Fit(percent) },
        3 => this with { Voices = Fit(percent) }, _ => this with { Music = Fit(percent) },
    };

    public float Gain(SoundGroup group) => Curve(All) * Curve(group switch
    {
        SoundGroup.Effects => Effects, SoundGroup.OwnShip => OwnShip, SoundGroup.Voices => Voices, _ => Music,
    });
}
