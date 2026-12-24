using Allegiance.Core;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P577 — the common surface of the per-sector sky renderers so the aleph
/// destination-glimpse (P576-B) can render either tier. Both the native tier
/// (<see cref="NativeSkyRenderer"/>, seeded stars + native dome + native
/// planet) and the HD tier (<see cref="HdSkyRenderer"/>, NASA star cubemap +
/// HD nebula + HD planet) switch sky on <see cref="SetCluster"/> and draw it
/// camera-centred behind everything on <see cref="Draw"/>.
/// </summary>
public interface ISkyRenderer : IDisposable
{
    /// <summary>Switch the sky to a cluster's data (called on sector change).</summary>
    void SetCluster(DataClusterIGC cluster);

    /// <summary>Draw the sky behind everything for the flight camera.</summary>
    void Draw(Matrix view, Matrix projection, Vector3 cameraEye, SpaceVisualFrame frame = default);

    /// <summary>SK1 — this sector's sky can be drawn now. A sky that is still being computed answers false and gets
    /// ready in the background; the tiers made of pictures always answer true.</summary>
    bool Ready(DataClusterIGC cluster) => true;

    /// <summary>SK1 — the sky has clouds right up to the edge of a glimpse picture, so the glimpse must round them off.
    /// The tiers with a black background need no edge.</summary>
    bool FillsGlimpse => false;

    /// <summary>P1073 — a verified pack was promoted: forget cached "missing"
    /// answers so a texture that arrived after the first frame is loaded instead
    /// of staying absent for the sector visit.</summary>
    void InvalidateMissingArt() { }
}
