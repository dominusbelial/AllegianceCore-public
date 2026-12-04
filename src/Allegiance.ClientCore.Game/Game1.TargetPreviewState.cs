using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    /// <summary>HUD-21b — the allocating art resolve, run by the preview cache
    /// only on a key change. Null = no native mesh (cached; the gate then shows
    /// the native empty fallback).</summary>
    private PreviewArt? ResolvePreviewArtWithLog(TargetPreviewKey key)
    {
        var art = ResolvePreviewArt(key);
        // P805b — one line per target/model change (this runs only on a key
        // change) in an automated run, so a real-window proof log shows exactly
        // which native art each preview kind resolved and where it draws. Silent
        // in ordinary play (no --auto-* plan → no extra console traffic).
        if (_auto is null) return art;
        Console.WriteLine(art is null
            ? $"[preview] {key.Kind} target={key.TargetId} stem='{key.ModelStem ?? "-"}' tex='{key.TextureHint ?? "-"}': NO ART (native empty viewport)"
            : $"[preview] {key.Kind} target={key.TargetId} stem='{key.ModelStem ?? "-"}' tex='{key.TextureHint ?? "-"}': "
              + $"{TargetModelPreview.DrawPathFor(key.Kind, art.StationGeo is not null || art.ShipGeo is not null, art.Treasure is not null, art.Treasure is { IsDecal: true }, art.WarpTextureName is not null)}"
              + $" scale={art.NativeScale:0.###} treasure={(art.Treasure is { } t ? t.Kind + "/" + (t.TextureStem ?? t.ModelStem ?? "-") : "-")}"
              + $" warpTex='{art.WarpTextureName ?? "-"}'");
        return art;
    }

    private double PreviewTreasureAge(short id) => _treasureAge.TryGetValue(id, out var age) ? age : 0;
    private Matrix PreviewAsteroidRotation(short id) => _asteroidSpins.TryGetValue(id, out var spin)
        ? Matrix.CreateFromAxisAngle(new Vector3(spin.Axis.X, spin.Axis.Y, spin.Axis.Z), spin.Angle) : Matrix.Identity;
}
