namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>The times of the picture that is kept between the end of a match and its final shot.</summary>
public static class EndPicture
{
    public const double Fade = 0.6, Unexplained = 0.3;

    /// <summary>It stays while the replay is made ready. Before anybody knows that, for a moment only: a ship can also just be gone.</summary>
    public static bool Holds(bool replayComes, double age) => replayComes || age < Unexplained;

    /// <summary>The own ship went down with its side's last base: the result is due at once. If it does not come, the game goes on.</summary>
    public static bool WaitsForResult(double seconds) => seconds < 0.8;

    /// <summary>1 when the replay begins, 0 when only the replay is left.</summary>
    public static float FadeLeft(double seconds) => 1f - (float)Math.Clamp(seconds / Fade, 0, 1);

    /// <summary>It moves in slowly, or it would look as if the game had stopped.</summary>
    public static float Zoom(double age) => 1f + 0.012f * (float)Math.Clamp(age, 0, 8);
}
