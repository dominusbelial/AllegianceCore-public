using System;
using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Flight;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MA028 — what the cockpit display says: a copy of the six gauges and the active weapon as the HUD shows them this
/// frame, through the HUD model's own <see cref="HudModel.Shown"/> and <see cref="HudModel.Gauge"/>. What the HUD does
/// not know, or was told not to show, is "--" here.
/// <para>All storage is made once; reading a frame makes no garbage.</para>
/// </summary>
public sealed class CockpitDisplayContent
{
    /// <summary>What a value the HUD does not have looks like.</summary>
    public const string Unknown = "--";

    private static readonly GaugeKind[] Order =
        [GaugeKind.Energy, GaugeKind.Fuel, GaugeKind.Ammo, GaugeKind.Hull, GaugeKind.Shield, GaugeKind.Thrust];
    private static readonly string[] Percents = MakePercents();
    private static readonly string[] Mounts = MakeMounts();

    private static readonly Color Dim = new(128, 150, 150);
    private static readonly Color Text = new(222, 232, 232);
    /// <summary>The Modern gauges' own colour for a low value with the colour-blind safe palette.</summary>
    private static readonly Color SafeLow = new(255, 179, 71);

    /// <summary>One gauge. <paramref name="Percent"/> is -1 when it is not known.</summary>
    public readonly record struct Row(string Label, int Percent, Color Color)
    {
        public string Value => Percent < 0 ? Unknown : Percents[Percent];
    }

    private readonly Row[] _rows = new Row[Order.Length];

    /// <summary>Nothing is known yet.</summary>
    public CockpitDisplayContent() => Read(null, false, false, false, false, false);

    public ReadOnlySpan<Row> Rows => _rows;
    /// <summary>The weapon that fires: its name, or the HUD's own "WEAPONS: ALL".</summary>
    public string Weapon { get; private set; } = Unknown;
    /// <summary>Its state in the HUD's words; with all weapons on, the name if there is only one.</summary>
    public string WeaponNote { get; private set; } = "";
    public Color WeaponNoteColor { get; private set; }

    /// <summary>Take this frame's values.</summary>
    /// <param name="frame">The telemetry the HUD model of this frame is made from; null when there is none.</param>
    /// <param name="gaugesShown">The player has the HUD's centre group on.</param>
    /// <param name="weaponListShown">The HUD's weapon list is up; the inventory pane replaces it.</param>
    /// <param name="modern">The Modern HUD rounds a half percent up, Classic to the even number.</param>
    /// <param name="ink">The colours of a player's HUD skin; null for a built-in one.</param>
    public void Read(HudFrame? frame, bool turret, bool gaugesShown, bool weaponListShown, bool modern, bool colorBlindSafe,
        Skins.HudSkinInk? ink = null)
    {
        if (frame is not { } telemetry)
        {
            for (int i = 0; i < _rows.Length; i++) _rows[i] = new(Name(Order[i]), -1, Dim);
            Weapon = Unknown;
            WeaponNote = "";
            WeaponNoteColor = Dim;
            return;
        }
        var shown = HudModel.Shown(telemetry, turret);
        for (int i = 0; i < _rows.Length; i++)
        {
            var gauge = HudModel.Gauge(shown, Order[i]);
            if (!gaugesShown || !float.IsFinite(gauge.Fraction))
            {
                _rows[i] = new(gauge.Label, -1, Dim);
                continue;
            }
            // HudStringCache.Percent and HudFormat.FormatPercent, without their strings.
            int percent = modern ? (int)MathF.Round(gauge.Fraction * 100f, MidpointRounding.AwayFromZero)
                : (int)Math.Round(gauge.Fraction * 100f);
            var color = colorBlindSafe && !gauge.DamageFlash && gauge.Kind != GaugeKind.Thrust && gauge.Fraction <= 0.5f
                ? SafeLow : new Color(gauge.Color.R, gauge.Color.G, gauge.Color.B);
            _rows[i] = new(gauge.Label, percent, color);
        }
        ReadWeapon(shown, weaponListShown, ink);
    }

    private void ReadWeapon(in HudFrame shown, bool listShown, Skins.HudSkinInk? ink)
    {
        IReadOnlyList<WeaponStatusRow>? systems = shown.WeaponSystems;
        WeaponNote = "";
        WeaponNoteColor = Dim;
        if (shown.GroupFire)
        {
            Weapon = "WEAPONS: ALL";
            string? only = null;
            for (int i = 0; i < (systems?.Count ?? 0); i++)
            {
                if (systems![i].IsLauncher) continue;
                if (only is not null) return;
                only = systems[i].Name;
            }
            if (only is not null) WeaponNote = HudFormat.Printable(only);
            return;
        }
        for (int i = 0; i < (systems?.Count ?? 0); i++)
        {
            var row = systems![i];
            if (row.MountId != shown.SelectedMount || row.IsLauncher) continue;
            Weapon = HudFormat.Printable(row.Name);
            if (listShown) (WeaponNote, WeaponNoteColor) = HudRenderer.StatusTag(row.Status, ink);
            return;
        }
        Weapon = shown.SelectedMount >= 0 && shown.SelectedMount < Mounts.Length ? Mounts[shown.SelectedMount] : Unknown;
        WeaponNote = Unknown;
    }

    public bool SameAs(CockpitDisplayContent other) =>
        _rows.AsSpan().SequenceEqual(other._rows) && Weapon == other.Weapon && WeaponNote == other.WeaponNote
        && WeaponNoteColor == other.WeaponNoteColor;

    public void CopyFrom(CockpitDisplayContent other)
    {
        other._rows.CopyTo(_rows, 0);
        Weapon = other.Weapon;
        WeaponNote = other.WeaponNote;
        WeaponNoteColor = other.WeaponNoteColor;
    }

    public static Color LabelColor => Dim;
    public static Color TextColor => Text;

    private static string Name(GaugeKind kind) => HudModel.Gauge(default, kind).Label;

    private static string[] MakePercents()
    {
        var all = new string[101];
        for (int i = 0; i < all.Length; i++) all[i] = FormattableString.Invariant($"{i}%");
        return all;
    }

    private static string[] MakeMounts()
    {
        var all = new string[16];
        for (int i = 0; i < all.Length; i++) all[i] = FormattableString.Invariant($"MOUNT {i}");
        return all;
    }
}
