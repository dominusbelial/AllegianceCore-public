using Allegiance.Core;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the loadout as the original showed it, a screen of its own: Artwork/loadoutpane.mdl, partinfo.mdl, hullinfo.mdl and the slots of
/// loadout.mdl:38-60 (every hull uses that list, :208-236), filled by WinTrek/load.cpp. What the port added (going back to the own ship's parts,
/// undocking from here, the comparison of looks, locked ships with their reason) stands beside it in small text.</summary>
internal static class NativeLoadoutPane
{
    /// <summary>One place for a part. <paramref name="Index"/> is the row of the port's model, -1 for cargo, which the server fills.</summary>
    internal readonly record struct Slot(Point At, string Art, string Foot, bool Turret, bool Focused, int Index);

    /// <summary>What the lower bar tells about: a mounted part, an offered one or an empty place.</summary>
    internal sealed record Item(string Art, string Name, string Text, string Back, IReadOnlyList<Value> Values);

    /// <summary>One number of the lower bar and its gauge, 0 to 1. Without a gauge it is a word.</summary>
    internal readonly record struct Value(int Column, int Row, string Text, float? Gauge, int GaugeInset = 0);

    /// <summary>One line of the ship's table, with the ship as it is chosen and as it leaves the factory.</summary>
    internal readonly record struct HullStat(string Text, float Now, float Factory);

    internal sealed record Text(string Ship, string About, string Money, string Status, string Purpose, string Keys, string Compare, bool Buys);
    internal sealed record Enabled(bool Step, bool Buy, bool Launch);
    internal sealed record Actions(Action<int> Slot, Action<int> Step, Action Hulls, Action Default, Action Revert, Action Buy, Action Launch, Action Back,
        Action Undock, Action Compare);

    public const int Width = 800, Height = 600;
    /// <summary>geoPosition and geoSize, loadoutpane.mdl:107-108.</summary>
    public static readonly Rectangle Ship = new(170, 180, 310, 185);
    /// <summary>hullListBtnPosition, loadoutpane.mdl:87; the menu opens under it.</summary>
    public static readonly Point HullList = new(298, 82);
    public static readonly Point SlotSize = new(133, 37);   // load.cpp:163

    private static readonly int[] Weapons = [33, 72, 110, 150], Turrets = [305, 344, 382, 420], Cargo = [267, 305, 344, 383, 421];
    private const int Left = 19, Right = 651, Beside = Left + 136;

    /// <summary>loadout.mdl:41-59. A ship with more than four guns or turrets, which the original never had, gets the rest beside them.</summary>
    public static Point PlaceOf(SlotDef slot, int fixedWeapons)
    {
        if (slot.Type == EquipmentType.Weapon)
        {
            int mount = slot.IsTurret ? slot.Mount - fixedWeapons : slot.Mount;
            var rows = slot.IsTurret ? Turrets : Weapons;
            return new(Left + mount / 4 * (Beside - Left), rows[mount % 4]);
        }
        return slot.Type switch
        {
            EquipmentType.Magazine => new(Left, 226),
            EquipmentType.Afterburner => new(Right, 33),
            EquipmentType.Shield => new(Right, 73),
            EquipmentType.Cloak => new(Right, 110),
            EquipmentType.Dispenser => new(Right, 150),
            EquipmentType.ChaffLauncher => new(Right, 188),
            _ => new(Beside, 226),
        };
    }

    public static Point? PlaceOfCargo(int bay) => bay >= 0 && bay < Cargo.Length ? new(Right, Cargo[bay]) : null;

    /// <summary>The words for an empty place, partinfo.mdl:59-171.</summary>
    public static (string Name, string Text) Empty(EquipmentType type) => type switch
    {
        EquipmentType.Weapon => ("Weapon Slot", "Can hold either a projectile or energy weapon"),
        EquipmentType.Magazine => ("Missile Slot", "Holds one pack of missiles"),
        EquipmentType.Dispenser => ("Dispenser Slot", "Can hold probes and mines"),
        EquipmentType.Shield => ("Shield Slot", "Holds one ship shield"),
        EquipmentType.Cloak => ("Cloak Slot", "Can hold a cloaking device"),
        EquipmentType.Afterburner => ("Afterburner Slot", "Can hold an afterburner"),
        EquipmentType.ChaffLauncher => ("Chaff Slot", "Can hold a chaff"),
        _ => ("Cargo Slot", "Can hold any type of part"),
    };

    /// <summary>The lower bar of a part: the six places of partinfo.mdl:271-305 with the numbers of load.cpp:1064-1250 and the full gauges of
    /// partinfo.mdl:225-262.</summary>
    public static (string Back, IReadOnlyList<Value> Values) Values(ShipStatSheet sheet, EquipmentType type, int mount)
    {
        double? Raw(string field) => sheet.Find(StatKey.Slot(type, mount, field))?.Value;
        string Word(string field) => sheet.Find(StatKey.Slot(type, mount, field))?.Text ?? "NA";
        Value At(int column, int row, string field, double full, string unit = "", int inset = 0) =>
            Raw(field) is { } v ? new(column, row, Number(v) + unit, (float)(v / full), inset) : new(column, row, "", 0f, inset);
        switch (type)
        {
            case EquipmentType.Weapon:
                return ("partinfoweaponbmp", [At(0, 0, ShipStatField.DamagePerSecond, 50, inset: 10), At(0, 1, ShipStatField.ShotsPerSecond, 15, inset: 10),
                    At(0, 2, ShipStatField.Signature, 200, "%"), At(1, 0, ShipStatField.Range, 2000), At(1, 1, ShipStatField.ProjectileSpeed, 1250),
                    new(1, 2, Word(ShipStatField.DamageClass), null)]);
            case EquipmentType.Shield:
                return ("partinfoshieldbmp", [At(0, 0, ShipStatField.ShieldStrength, 400), At(0, 1, ShipStatField.ShieldRecharge, 10),
                    At(0, 2, ShipStatField.Signature, 200, "%"), new(1, 0, Word(ShipStatField.DefenseType), null)]);
            case EquipmentType.Magazine:
                return ("partinfomagazinebmp", [At(0, 0, ShipStatField.MissileDamage, 2000), At(0, 1, ShipStatField.Signature, 200, "%"),
                    At(0, 2, ShipStatField.Range, 6000), At(1, 0, ShipStatField.LockTime, 2), At(1, 1, ShipStatField.MaxLock, 100, "%"),
                    new(1, 2, Word(ShipStatField.DamageClass), null)]);
            case EquipmentType.Cloak:
                double recharge = sheet.Hull.RechargeRate, longest = recharge < 150 ? sheet.Energy / (150 - recharge) : 1;
                return ("partinfocloakbmp", [At(0, 0, ShipStatField.Cloaking, 100, "%"), Raw(ShipStatField.CloakDuration) is null
                    ? new(0, 1, Word(ShipStatField.CloakDuration), null) : At(0, 1, ShipStatField.CloakDuration, longest)]);
            case EquipmentType.Afterburner:
                double fastest = sheet.MaxSpeed * (1 + 1125 / Math.Max(1.0, sheet.Hull.Thrust));
                return ("partinfoafterburnerbmp", [At(0, 0, ShipStatField.AfterburnerTopSpeed, fastest, inset: 12),
                    At(0, 1, ShipStatField.AfterburnerDuration, .0012, inset: 12), At(0, 2, ShipStatField.Signature, 200, "%")]);
            case EquipmentType.ChaffLauncher:
                return ("partinfochaffbmp", [At(0, 0, ShipStatField.ChaffStrength, 90, "%")]);
            case EquipmentType.Dispenser when Raw(ShipStatField.ProbeHitPoints) is not null:
                return ("partinfoprobebmp", [At(0, 0, ShipStatField.ProbeHitPoints, 200), At(0, 1, ShipStatField.Lifespan, 3600),
                    At(0, 2, ShipStatField.Visibility, 100, "%"), At(1, 0, ShipStatField.Range, 5000)]);
            case EquipmentType.Dispenser:
                return ("partinfominebmp", [At(0, 0, ShipStatField.MineDamage, 600), At(0, 1, ShipStatField.Lifespan, 25),
                    At(0, 2, ShipStatField.Visibility, 100, "%"), At(1, 0, ShipStatField.MineRadius, 100)]);
            default: return ("", []);
        }
    }

    /// <summary>The eight fields of hullinfo.mdl:150-255 in their order, with the full gauges of :13-20 (load.cpp:960-1054).</summary>
    public static IReadOnlyList<HullStat> HullStats(ShipStatSheet now, ShipStatSheet factory)
    {
        HullStat Of(double a, double b, double full) => new(Number(a), (float)(a / full), (float)(b / full));
        return
        [
            Of(now.MaxSpeed, factory.MaxSpeed, 180), Of(now.Acceleration, factory.Acceleration, 32), Of(now.TurnRateDegrees, factory.TurnRateDegrees, 60),
            Of(now.HullHitPoints, factory.HullHitPoints, 6000), Of(now.Energy, factory.Energy, 2400), Of(now.ScanRange, factory.ScanRange, 7200),
            // The gauge is the inverse: a quiet ship fills it.
            new(Number(now.SignaturePercent), (float)(50 / Math.Max(1.0, now.SignaturePercent)), (float)(50 / Math.Max(1.0, factory.SignaturePercent))),
            new(ShipStatSheet.HullDefenseClass(now.Hull.DefenseType), 0f, 0f),
        ];
    }

    /// <summary>NumberString, engine/modeler.cpp:2005-2008.</summary>
    private static string Number(double value) => $"{(int)(value + 0.5)}";

    public static void Build(NativePane pane, string hullArt, IReadOnlyList<Slot> slots, Item? item, IReadOnlyList<HullStat> stats, Text text, Enabled can,
        LoadoutV2Layout.Kind? focused, Actions act)
    {
        string hint = "";
        void Hint(int x, int y, int w, int h, string says) { if (pane.Over(x, y, w, h)) hint = says; }

        // The ship: its name in the drop-down, what it is for, its table.
        pane.Button("btnpreviousshipbmp", 200, 75, 98, 40, () => act.Step(-1), can.Step);
        pane.Button("btnnextshipbmp", 500, 75, 90, 40, () => act.Step(1), can.Step);
        pane.Picture("btndrop2bmp", HullList.X, HullList.Y, 205, 26, keyed: false);
        pane.Click(HullList.X, HullList.Y, 205, 26, act.Hulls);
        pane.Write(text.Ship, HullList.X + 5, HullList.Y + 5, Color.White, NativeFont.LargeBoldFont, 175, NativePane.Align.Center);
        pane.Paragraph(text.About, 212, 118, 260, 110, 13, Color.White, NativeFont.MedVerdana);
        pane.Picture(hullArt, 225, 368, keyed: false);
        for (int i = 0; i < stats.Count; i++)
        {
            int x = 225 + i / 4 * 182, y = 368 + new[] { 13, 35, 58, 80 }[i % 4];
            pane.Write(stats[i].Text, x + 112 + i / 4, y, Color.White, NativeFont.MedVerdana, 50, NativePane.Align.Right);
            Gauge(pane, "loadoutgaugenowbmp", x + 70, y + 2, 52, stats[i].Now);
            Gauge(pane, "loadoutgaugebasebmp", x + 70, y + 7, 52, stats[i].Factory);
        }

        foreach (var slot in slots)
        {
            var (x, y) = (slot.At.X, slot.At.Y);
            pane.Picture(slot.Art.Length > 0 ? slot.Art : "slotemptybmp", x, y, SlotSize.X, SlotSize.Y, keyed: slot.Art.Length == 0);
            // load.cpp:176-222: who sits in a turret, how much a launcher holds.
            pane.Write(slot.Foot, x + 3, y + 24, Color.White, w: 127, align: slot.Turret ? NativePane.Align.Left : NativePane.Align.Right);
            if (slot.Focused || slot.Index >= 0 && pane.Over(x, y, SlotSize.X, SlotSize.Y)) Frame(pane, x, y, SlotSize.X, SlotSize.Y);
            if (slot.Index < 0) continue;
            int index = slot.Index;
            pane.Click(x, y, SlotSize.X, SlotSize.Y, () => act.Slot(index));
        }

        // The lower bar.
        if (item is { } shown)
        {
            pane.Picture(shown.Art, 20, 510, SlotSize.X, SlotSize.Y, keyed: false);
            pane.Write(shown.Name, 184, 505, Color.White, NativeFont.MedBoldVerdana, 262, NativePane.Align.Center);
            pane.Paragraph(shown.Text, 184, 519, 262, 36, 12, Color.White, align: NativePane.Align.Center);
            if (shown.Back.Length > 0) pane.Picture(shown.Back, 454, 497, keyed: false);
            foreach (var v in shown.Values)
            {
                int x = 514 + v.Column * 158, y = 505 + new[] { 0, 18, 37 }[v.Row];
                if (v.Gauge is { } gauge)
                {
                    Gauge(pane, "loadoutgaugebmp", x + v.GaugeInset, 510 + 18 * v.Row, 41, gauge);
                    pane.Write(v.Text, x + 38, y, Color.White, NativeFont.MedVerdana, 50, NativePane.Align.Right);
                }
                else pane.Write(v.Text, x - 12, y, Color.White, NativeFont.MedVerdana, 100, NativePane.Align.Right);
            }
        }
        else pane.Picture("ldefaultbmp", 20, 510, SlotSize.X, SlotSize.Y, keyed: false);

        pane.Button("btnlaunch2bmp", 480, 118, 93, 40, act.Launch, can.Launch);
        pane.Button(text.Buys ? "btnbuybmp" : "btnconfirmchangebmp", 482, 190, 87, 40, act.Buy, can.Buy);
        pane.Button("btndefaultbmp", 482, 318, 87, 40, act.Default);
        pane.Button("btnbackbmp", 5, 565, 72, 32, act.Back);
        pane.Paragraph(text.Money, 482, 262, 150, 42, 13, Color.White, NativeFont.MedBoldVerdana);
        (int X, int Y, int W, int H)? at = focused switch
        {
            LoadoutV2Layout.Kind.Launch => (480, 118, 93, 40), LoadoutV2Layout.Kind.Buy => (482, 190, 87, 40),
            LoadoutV2Layout.Kind.Default => (482, 318, 87, 40), LoadoutV2Layout.Kind.Revert => (574, 328, 56, 16),
            LoadoutV2Layout.Kind.Compare => (172, 346, 200, 16), _ => null,
        };
        if (at is { } b) Frame(pane, b.X, b.Y, b.W, b.H);

        // The port's own.
        void Word(string says, int x, int y, int w, Action go)
        {
            if (says.Length == 0) return;
            pane.Write(says, x + 3, y + 1, pane.Over(x, y, w, 16) ? HudInk.DialogYellow : HudInk.CortText, w: w);
            pane.Click(x, y, w, 16, go);
        }
        Word("Revert", 574, 328, 56, act.Revert);
        Word("Undock", 84, 574, 60, act.Undock);
        Word(text.Compare, 172, 346, 200, act.Compare);
        pane.Paragraph(text.Keys, 180, 6, 440, 40, 13, HudInk.CortText, align: NativePane.Align.Center);
        pane.Write(text.Status, 150, 566, Color.White, NativeFont.MedBoldVerdana, 384);
        pane.Write(text.Purpose, 150, 582, HudInk.CortText, w: 384);

        // hoverString, loadoutpane.mdl:28-44.
        Hint(0, 500, 800, 66, "Part Info");
        Hint(225, 350, 378, 120, "Ship Statistics");
        Hint(212, 118, 260, 110, "Ship Statistics");
        Hint(482, 318, 87, 40, "Buy default loadout");
        Hint(200, 75, 98, 40, "Go to previous ship");
        Hint(500, 75, 90, 40, "Go to next ship");
        Hint(480, 118, 93, 40, "Launch with this loadout");
        Hint(482, 190, 87, 40, text.Buys ? "Buy new ship" : "Confirm changing to new ship");
        Hint(HullList.X, HullList.Y, 205, 26, "Choose from a list of ships");
        pane.Paragraph(hint, 540, 565, 150, 30, 13, Color.White, NativeFont.MedBoldVerdana);
    }

    /// <summary>engine/image.cpp:489-540: the left part of the picture, as wide as the number says.</summary>
    private static void Gauge(NativePane pane, string art, int x, int y, int w, float value)
    {
        int part = float.IsFinite(value) ? (int)(w * Math.Clamp(value, 0f, 1f)) : 0;
        if (part > 0) pane.Picture(art, x, y, part, 4, keyed: false);
    }

    private static void Frame(NativePane pane, int x, int y, int w, int h)
    {
        pane.Fill(x, y, w, 1, HudInk.DialogYellow);
        pane.Fill(x, y + h - 1, w, 1, HudInk.DialogYellow);
        pane.Fill(x, y, 1, h, HudInk.DialogYellow);
        pane.Fill(x + w - 1, y, 1, h, HudInk.DialogYellow);
    }
}
