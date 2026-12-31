using System;
using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>IB1 — the desktop side of <c>visuals.rockHits.look</c>: which drawn rock a bullet or missile struck, and where on its surface.
/// Which hits there are is decided before, and is the same for every look.</summary>
public sealed partial class Game1
{
    private RockHitRenderer? _rockHitRenderer;
    private readonly HashSet<ExplosionEntity> _rockBlastsSeen = [];

    /// <summary>Android stays classic: nobody has measured it there.</summary>
    private bool RockHitsOn => _visuals.Choice(VisualFlags.RockHitsLookKey) == 1 && !_classicEffects && !OperatingSystem.IsAndroid();

    /// <summary>A round that struck a rock. False: draw it the classic way.</summary>
    private bool AddRockHit(HullHitEntity hit)
    {
        if (!RockHitsOn) return false;
        if (VrRepeatPass) return true;
        return Strike(PoseConverter.ToXna(hit.Position), PoseConverter.ToXna(hit.Normal), hit.Radius, RockHits.Force(HitStrength(hit)));
    }

    /// <summary>A missile that ends on a rock sends no hit, only its blast (native: <c>Igc/missileIGC.cpp</c>), so its place decides.</summary>
    private void AddRockBlasts(List<ExplosionEntity> blasts, long nowMs)
    {
        if (!RockHitsOn) { _rockBlastsSeen.Clear(); return; }
        if (VrRepeatPass) return;
        if (blasts.Count == 0) { _rockBlastsSeen.Clear(); return; }
        foreach (var blast in blasts)
            if (blast.Type == ExplosionType.Missile && !blast.LooksOnly && nowMs - blast.ReceivedLocalMs < 300 && _rockBlastsSeen.Add(blast))
                Strike(PoseConverter.ToXna(blast.Position), default, 0f, RockHits.MissileForce);
        if (_rockBlastsSeen.Count > 256) _rockBlastsSeen.Clear();
    }

    /// <param name="radius">Of the thing that was struck, or 0 when it is not known.</param>
    private bool Strike(Vector3 at, Vector3 normal, float radius, float force)
    {
        foreach (var rock in _drawRooks)
        {
            var place = PoseConverter.ToXna(rock.Pos);
            float away = Vector3.Distance(at, place);
            if (away > rock.Radius * 1.05f + 5f || radius > 0f && MathF.Abs(rock.Radius - radius) > 1f + 0.05f * rock.Radius) continue;
            var outward = away > 0.01f ? (at - place) / away : Vector3.UnitY;
            if (!(normal.LengthSquared() > 1e-8f)) normal = outward;
            if (_asteroidsNative && _nativeAsteroidRenderer.SurfaceOf(rock.ModelStem, rock.Detail) is { } surface)
            {
                // The drawn rock's own skin, under the server's place: the transform it is drawn with (NativeAsteroidRenderer.Draw).
                var turn = NativeAsteroidResolver.NoseFlip * PoseConverter.ToXnaRotation(rock.Ori)
                    * Matrix.CreateFromAxisAngle(new Vector3(rock.Spin.Axis.X, rock.Spin.Axis.Y, rock.Spin.Axis.Z), rock.Spin.Angle);
                float scale = NativeAsteroidResolver.ScaleForRadius(rock.Radius, _nativeAsteroidRenderer.MeshRadius(rock.ModelStem));
                var from = place + outward * (rock.Radius * 1.5f);
                bool found = surface.Enter(turn, scale, place, from, -outward, rock.Radius * 1.5f, out float far, out var facing);
                var met = from - outward * far;
                // A missile's blast near a rock is not a strike.
                if (radius <= 0f && (!found || Vector3.Distance(met, at) > 12f + 0.08f * rock.Radius)) continue;
                if (found) (at, normal) = (met, Vector3.Normalize(facing + 0.5f * outward));
            }
            else if (radius <= 0f && MathF.Abs(away - rock.Radius) > 12f) continue;
            _rockHitRenderer ??= new RockHitRenderer(GraphicsDevice);
            string kind = rock.Detail == RockDetail.Classic ? rock.ModelStem + "/classic" : rock.ModelStem;
            if (_asteroidsNative && _nativeAsteroidRenderer.SkinOf(rock.ModelStem, rock.TextureName, rock.Detail) is { } skin) _rockHitRenderer.Skins.Request(kind, skin.Source, skin.Texture);
            _flightEffects.RockHits.Add(at, normal, force, kind);
            return true;
        }
        return false;
    }

    private void DrawRockHits(Vector3 cameraEye, in Matrix view, in Matrix projection)
    {
        var hits = _flightEffects.RockHits;
        if (!RockHitsOn) { hits.Reset(); return; }
        if (hits.Count == 0 || _rockHitRenderer is null || _vfxAssets is null) return;
        _rockHitRenderer.Draw(hits, _vfxAssets.SoftDisc, cameraEye, view, projection, _sectorLighting, _upscaling.Effects == EffectsDetail.Low);
    }
}
