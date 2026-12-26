using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Allegiance.Core.Visual;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>FX4 — the desktop side of <c>visuals.shots.look</c>: the flight key, each type's style, and the pass that draws the
/// frame's shots with <see cref="ShotLookRenderer"/>. Classic runs none of it. Which shots are drawn, where and for how long
/// is decided before this, by the same tests as in classic.</summary>
public sealed partial class Game1
{
    /// <summary>What the looks need of a shot beside its entry in <c>_drawBolts</c>; the two lists run side by side.</summary>
    private readonly record struct ShotMoment(short Type, float Age, float Lifespan, float Seed, SimVec Spawn, short Launcher);

    private readonly List<ShotMoment> _drawShotMoments = [];
    private readonly Dictionary<short, ShotStyle?> _shotStyles = [], _cannonStyles = [];
    private ShotLookRenderer? _shotLookRenderer;
    private bool _shotLookKeyHeld, _shotLookTried;

    internal static string ShotLookName(ShotLook look) => look switch
    {
        ShotLook.Arc => "A, electric", ShotLook.Plasma => "B, plasma", _ => "Classic",
    };

    private void UpdateShotLookInput(KeyboardState keys, bool focused)
    {
        if (VisualFlags.Find(VisualFlags.ShotLookKey) is not { } row) return;   // the browser has no such row
        var map = KeyBindingStore.Instance.Map;
        bool down = map.IsDown(keys, InputActionCatalog.CycleShotLook);
        if (down && !_shotLookKeyHeld && !AppearanceKeyBlocked(map, keys, InputActionCatalog.CycleShotLook, focused))
        {
            StepVisualChoice(row);
            _hudSkinNotice = "SHOTS: " + ShotLookName(ShotLookShape.Of(_visuals));
            _hudSkinNoticeUntil = _nowSeconds + 2;
        }
        _shotLookKeyHeld = down;
    }

    /// <summary>The renderer when a new look is on and can run. Android stays classic: nobody has measured it there.</summary>
    private ShotLookRenderer? ActiveShotLook()
    {
        if ((ShotLookShape.Of(_visuals) == ShotLook.Classic && ShotLookShape.CannonOf(_visuals) == LaserCannonLook.Standard) || OperatingSystem.IsAndroid()) return null;
        if (!_shotLookTried)
        {
            _shotLookTried = true;
            if (_shaders?.Load(ShotLookRenderer.ShaderPath) is { } effect) _shotLookRenderer = new ShotLookRenderer(effect);
        }
        return _shotLookRenderer;
    }

    /// <summary>A type's style, worked out from its native picture the first time it is seen; null keeps the classic form.</summary>
    private ShotStyle? ShotStyleOf(short type, in ProjectileVisual visual)
    {
        if (_shotStyles.TryGetValue(type, out var known)) return known;
        ShotStyle? style = null;
        if (visual.Kind is ProjectileVisualKind.Billboard or ProjectileVisualKind.Directional)
        {
            // Without its picture a round keeps the classic fallback box.
            if (_projectileSpriteRenderer.TextureFor(visual.TextureName) is { } picture) style = ShotStyle.Of(visual, ArtOf(picture, visual.TextureName));
        }
        else if (visual.Kind == ProjectileVisualKind.Model && _projectileModelRenderer.TextureFor(visual.ModelName) is { } skin)
            style = ShotStyle.Of(visual, ArtOf(skin, ""), _projectileModelRenderer.SpanOf(visual.ModelName), _projectileModelRenderer.ScaleOf(visual));
        _shotStyles[type] = style;
        return style;
    }

    /// <summary>FX5 — the heavy bolt of a laser cannon type; null for every other type.</summary>
    private ShotStyle? CannonStyleOf(short type, in ProjectileVisual visual)
    {
        if (_cannonStyles.TryGetValue(type, out var known)) return known;
        ShotStyle? style = null;
        if (visual.Kind == ProjectileVisualKind.Model && _projectileModelRenderer.TextureFor(visual.ModelName) is { } skin)
        {
            var (from, to) = _projectileModelRenderer.SpanOf(visual.ModelName);
            style = ShotStyle.CannonOf(visual, ArtOf(skin, ""), (from, to, _projectileModelRenderer.ThicknessOf(visual.ModelName)), _projectileModelRenderer.ScaleOf(visual));
        }
        _cannonStyles[type] = style;
        return style;
    }

    private static ShotArt ArtOf(Texture2D picture, string stem)
    {
        var pixels = new Color[picture.Width * picture.Height];
        picture.GetData(pixels);
        return ShotStyle.RingOf(stem) is { } ring ? ShotArt.RingFromPixels(pixels, picture.Width, picture.Height, ring.Ring)
            : ShotArt.FromPixels(pixels, picture.Width, picture.Height);
    }

    private void AddShotMoment(short type, long startMs, long nowMs, float lifespan, SimVec spawn, short launcher)
        => _drawShotMoments.Add(new(type, Math.Max(0f, (nowMs - startMs) / 1000f), lifespan,
            ShotLookShape.Seed(type, startMs, PoseConverter.ToXna(spawn)), spawn, launcher));

    /// <summary>Queues one shot of <c>_drawBolts</c>. False leaves it to the classic path as well.</summary>
    private bool QueueShotLook(ShotLookRenderer shots, int index, Vector3 cameraEye, short me)
    {
        var (position, direction, _, spin, visual) = _drawBolts[index];
        var moment = _drawShotMoments[index];
        var at = PoseConverter.ToXna(position) - cameraEye;
        var along = PoseConverter.ToXna(direction);
        if (visual.Kind == ProjectileVisualKind.Model && ShotLookShape.CannonOf(_visuals) != LaserCannonLook.Standard && CannonStyleOf(moment.Type, visual) is { } cannon)
        {
            shots.AddCannon(cannon, at, along, spin, moment.Age, moment.Seed, ShotLookShape.Life(moment.Age, moment.Lifespan));
            if (moment.Age < ShotLookShape.CannonFlashSeconds)
            {
                // A turret gunner sits on the ship that fires.
                bool own = moment.Launcher >= 0 && (moment.Launcher == me || moment.Launcher == _turretCarrierId);
                var muzzle = MuzzleOf(moment, cameraEye);
                shots.AddCannonFlash(cannon, muzzle, along, moment.Age / ShotLookShape.CannonFlashSeconds, moment.Seed, ShotLookShape.CannonFlash(moment.Age, muzzle.Length(), own), own);
            }
            return true;
        }
        if (ShotLookShape.Of(_visuals) == ShotLook.Classic || ShotStyleOf(moment.Type, visual) is not { } style) return false;
        shots.Add(style, at, along, spin, moment.Age, moment.Seed, ShotLookShape.Life(moment.Age, moment.Lifespan), (position - moment.Spawn).Length());
        if (moment.Age < ShotLookShape.FlashSeconds)
        {
            var gun = MuzzleOf(moment, cameraEye);
            shots.AddFlash(style, gun, along, moment.Seed, ShotLookShape.Flash(moment.Age, gun.Length(), moment.Launcher == me));
        }
        return !style.Over;
    }

    /// <summary>Where a shot's gun is now: it moves on with its ship while the flash lasts.</summary>
    private Vector3 MuzzleOf(in ShotMoment moment, Vector3 cameraEye)
    {
        var gun = PoseConverter.ToXna(moment.Spawn) - cameraEye;
        if (moment.Launcher >= 0 && _frame.Ships.TryGetValue(moment.Launcher, out var ship))
            gun += PoseConverter.ToXna(ship.Latest.Velocity) * moment.Age;
        return gun;
    }
}
