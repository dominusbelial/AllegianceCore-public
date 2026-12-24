using Allegiance.ClientCore.MonoGame.Flight;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

public enum LookComparisonState
{
    /// <summary>No remodel pack, or nothing in the pane that has looks. There is no control.</summary>
    NotOffered,
    Closed,
    /// <summary>Asked for, but something is still on its way to the GPU. The normal preview stays.</summary>
    Loading,
    Open,
    /// <summary>The pack has no usable remodel of this ship. The control says so.</summary>
    NoRemodel,
}

/// <summary>
/// MA-022 — the ship in the loadout screen in both looks, side by side. This class holds what the player asked for and
/// the framing; it touches no graphics object. A port addition: native's loadout pane shows one model
/// (<c>WinTrek/load.cpp:860-935</c>), and both halves use that pane's motion, tilt and field of view.
/// </summary>
public sealed class LookComparison
{
    private string? _asked;
    private bool _mayHave;

    /// <summary>What the player asked for. It stays while other hulls are looked at, and ends at launch.</summary>
    public bool Wanted { get; private set; }
    public LookComparisonState State { get; private set; }
    /// <summary>The model whose two looks may be drawn, or null.</summary>
    public string? Stem { get; private set; }

    public void Toggle()
    {
        if (State is LookComparisonState.NotOffered or LookComparisonState.NoRemodel) return;
        Wanted = !Wanted;
        if (Wanted) State = LookComparisonState.Loading; else Close();
    }

    public void Close()
    {
        Wanted = false;
        Stem = null;
        if (State is LookComparisonState.Loading or LookComparisonState.Open) State = LookComparisonState.Closed;
    }

    /// <summary>The pane is not on screen, or shows nothing that has looks.</summary>
    public void Leave() { Stem = _asked = null; State = LookComparisonState.NotOffered; }

    /// <summary>Once per frame while <paramref name="modelStem"/> is the ship in the pane. <paramref name="mayHaveRemodel"/> is asked once per ship, <paramref name="ready"/> only until both
    /// looks have been complete once.</summary>
    public void Update(string modelStem, Func<string, bool> mayHaveRemodel, Func<string, bool> decidedAgainst, Func<string, bool> ready)
    {
        if (_asked != modelStem) { _asked = modelStem; _mayHave = mayHaveRemodel(modelStem); }
        if (Stem != modelStem) Stem = null;
        if (!_mayHave || decidedAgainst(modelStem)) { Stem = null; State = LookComparisonState.NoRemodel; return; }
        if (!Wanted) { State = LookComparisonState.Closed; return; }
        if (Stem is null && ready(modelStem)) Stem = modelStem;
        State = Stem is null ? LookComparisonState.Loading : LookComparisonState.Open;
    }

    /// <summary>The control's text; null when there is no control.</summary>
    public LoadoutV2Text? Label => State switch
    {
        LookComparisonState.Closed => new("Compare looks", LoadoutV2Ink.Accent),
        LookComparisonState.Loading => new("Loading remodel...", LoadoutV2Ink.Muted),
        LookComparisonState.Open => new("Close comparison", LoadoutV2Ink.Accent),
        LookComparisonState.NoRemodel => new("No remodel of this ship", LoadoutV2Ink.Muted),
        _ => null,
    };

    // ── framing ─────────────────────────────────────────────────────────

    /// <summary>Two halves of exactly the same whole-pixel size: classic left, remodelled right.</summary>
    public static (TouchRect Classic, TouchRect Remodelled) Halves(TouchRect area)
    {
        float x = MathF.Ceiling(area.X), y = MathF.Ceiling(area.Y);
        float width = MathF.Max(1, MathF.Floor((area.Right - x) / 2)), height = MathF.Max(1, MathF.Floor(area.Bottom - y));
        return (new(x, y, width, height), new(x + width, y, width, height));
    }

    /// <summary>The one camera both halves use. Native's distance is 2.4 radii at a 50 degree field of view
    /// (<c>WinTrek/load.cpp:864,923-933</c>), which holds the ship while the picture is at least as wide as high. A
    /// half is narrower, so the eye backs off until the whole sphere fits across it too.</summary>
    /// <param name="radius">Of the sphere that holds both looks as drawn.</param>
    public static LoadoutV2PreviewCamera Camera(short hullId, float spin, float radius, float aspect)
    {
        float across = MathF.Atan(aspect * MathF.Tan(DockedHullPreviewFraming.FovRadians / 2));
        float eye = MathF.Max(DockedHullPreviewFraming.EyeDistance(radius), radius / MathF.Sin(across) * 1.02f);
        return new(hullId, DockedHullOrbit.World(spin), Matrix.CreateLookAt(new(0, 0, eye), Vector3.Zero, Vector3.Up),
            Matrix.CreatePerspectiveFieldOfView(DockedHullPreviewFraming.FovRadians, aspect,
                DockedHullPreviewFraming.NativeZClipNear, MathF.Max(DockedHullPreviewFraming.NativeZClipFar, eye + 2 * radius)));
    }
}
