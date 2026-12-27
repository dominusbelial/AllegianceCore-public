using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// RM1 — the remodels of everything that is not a ship: stations, probes, missiles and pickups. Their own renderers ask here first and
/// draw the classic model when the answer is no, so the world, the target pane, the inspector and the depth pass always agree. Loading,
/// the switch (<see cref="Look"/>) and "whole or not at all" are the ships' (<see cref="ShownLook"/>). Place, scale, lights and collision
/// stay with the classic model: only the picture changes.
/// </summary>
public sealed partial class NativeShipRenderer
{
    /// <param name="local">From the file's own axes to the world, scale included, exactly as the classic mesh is drawn.</param>
    /// <param name="textureStem">The texture the classic model wears. A remodel wears it only when the pack has a version of it.</param>
    /// <returns>False: draw the classic model.</returns>
    public bool TryDrawOther(string? modelStem, string? textureStem, in Matrix local, in Matrix view, in Matrix projection,
        SectorLighting? lighting, HullWearLook wear = default)
    {
        if (OtherFor(modelStem, local, view, projection) is not { } mesh) return false;
        string? stem = TextureStemFor(modelStem!, textureStem, ShipLook.Remodelled);
        // Draw turns the model round first (NoseFlip is its own inverse), and local has every turn already.
        Draw(mesh, stem is null ? null : TextureFor(stem, ShipLook.Remodelled), NoseFlip * local, view, projection, 1f, 1f, lighting,
            modelStem, stem, wear: wear, wanted: ShipLook.Remodelled);
        return true;
    }

    /// <summary>The same mesh for a depth pass.</summary>
    public bool TryDrawOtherDepth(string? modelStem, in Matrix local, in Matrix view, in Matrix projection, Effect depthEffect,
        float near, float far, bool trueDepth)
    {
        if (OtherFor(modelStem, local, view, projection) is not { } mesh) return false;
        DrawDepth(mesh, NoseFlip * local, view, projection, 1f, depthEffect, near, far, trueDepth, modelStem);
        return true;
    }

    private NativeShipGeometry? OtherFor(string? modelStem, in Matrix local, in Matrix view, in Matrix projection)
    {
        if (_remodel is null || string.IsNullOrEmpty(modelStem) || ShownLook(modelStem) != ShipLook.Remodelled
            || MeshFor(modelStem, ShipLook.Remodelled) is not { } full) return null;
        if (LodLevelCount(modelStem, ShipLook.Remodelled) == 0) return full;
        float radius = full.MaxVertexRadius * local.Right.Length();
        // The target pane has no perspective (M44 = 1): there the size does not depend on the distance.
        float pixels = projection.M44 == 1f ? radius * Math.Abs(projection.M22) * _gd.Viewport.Height / 2f
            : ShipLod.ProjectedPixelRadius(local.Translation, radius, view, projection, _gd.Viewport.Height);
        int level = ShipLod.NativeLodLevelFor(pixels, LodPixelRadii(modelStem, ShipLook.Remodelled));
        return level > 0 ? LodLevel(modelStem, level - 1, ShipLook.Remodelled) ?? full : full;
    }
}
