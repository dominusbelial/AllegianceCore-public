using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

// CH1 — the original's loadout screen in the Classic HUD (Rendering/NativeLoadoutPane.cs). The model, the keys and the purchases are those of the
// port's loadout (Game1.LoadoutV2.cs, LoadoutV2Input).
public sealed partial class Game1
{
    private (ShipStatSheet? Chosen, ShipStatSheet? Factory) _nativeLoadoutSheets;
    private readonly NativeListWindow _loadoutMenuList = new();
    private bool _loadoutHullMenu;

    private bool DrawNativeLoadout(GameTime gameTime, ShopModel shop, Viewport window)
    {
        if (NativePanes is not { } painter || _loadoutV2Frame is not { } frame || _loadoutV2Model is not { } model) return false;
        string icon;
        lock (_session.Gate) icon = FactionArt.IconOf(_session.World, _session.World.MySideId ?? -1).ToLowerInvariant();
        string back = icon + "loadoutpanebmp";
        if (icon.Length == 0 || !painter.Has(back)) back = "loadoutpanebmp";
        if (!painter.Has(back)) return false;
        string table = icon + "hullinfobmp";
        if (icon.Length == 0 || !painter.Has(table)) table = "hullinfobmp";
        _loadoutV2Layout = null;   // the port's own places are not on the screen
        var place = NativePlace.Screen(window.Width, window.Height);
        bool live = LoadoutV2InputLive(composing: false);
        var pane = OpenNativePane(NativeLoadoutPane.Width, NativeLoadoutPane.Height, place);
        if (!live) pane = new NativePane(pane.Width, pane.Height);

        // The menu first: what it covers, the screen below does not see.
        int slotsFocus = frame.SlotFocus, fixedGuns = model.EffectiveHull?.MaxFixedWeapons ?? 0;
        bool hulls = frame.OpenSlot < 0 && (_loadoutHullMenu || frame.HullFocus >= 0 && !model.HullRows[frame.HullFocus].IsChosen);
        var rows = frame.OpenSlot >= 0 ? LoadoutOfferMenu(frame, model) : hulls ? LoadoutHullMenu(frame, model) : [];
        int picked = frame.OpenSlot >= 0 ? frame.OfferFocus : -1;
        (NativePane Pane, NativePlace Place)? menu = null;
        if (rows.Count > 0)
        {
            const int longest = 32;
            _loadoutMenuList.Fit(rows.Count, Math.Min(longest, rows.Count), rows.FindIndex(r => r.Selected));
            int first = _loadoutMenuList.First;
            var shown = rows.GetRange(first, Math.Min(longest, rows.Count - first));
            var font = _nativeFonts!.Get(NativeFont.SmallFont, 1f);
            var (w, h) = NativeMenuPane.Size(shown, text => font.Font.MeasureString(text).X * font.Scale);
            var at = frame.OpenSlot >= 0 && frame.OpenSlot < model.SlotRows.Count
                ? NativeLoadoutPane.PlaceOf(model.SlotRows[frame.OpenSlot].Slot, fixedGuns) + new Point(20, NativeLoadoutPane.SlotSize.Y)
                : NativeLoadoutPane.HullList + new Point(0, 26);
            at = new(Math.Clamp(at.X, 0, Math.Max(0, 800 - w)), Math.Clamp(at.Y, 0, Math.Max(0, 600 - h)));
            var corner = place.Out(new Rectangle(at, new Point(1, 1)));
            var where = new NativePlace(place.Scale, corner.X, corner.Y);
            var list = live ? OpenNativePane(w, h, where) : new NativePane(w, h);
            NativeMenuPane.Build(list, shown);
            list.Wheels.Add((new Rectangle(0, 0, w, h), _loadoutMenuList));
            if (list.Over(0, 0, w, h))
            {
                pane = new NativePane(pane.Width, pane.Height);
                int over = first + (list.Pointer!.Value.Y - CommandBarWingMenu.EdgeNear) / CommandBarWingMenu.RowHeight;
                if (frame.OpenSlot >= 0 && over >= 0 && over < rows.Count) picked = over;
            }
            menu = (list, where);
        }

        int hover = -1;
        var slots = new List<NativeLoadoutPane.Slot>();
        for (int i = 0; i < model.SlotRows.Count; i++)
        {
            var row = model.SlotRows[i];
            var at = NativeLoadoutPane.PlaceOf(row.Slot, fixedGuns);
            if (pane.Over(at.X, at.Y, NativeLoadoutPane.SlotSize.X, NativeLoadoutPane.SlotSize.Y)) hover = i;
            var part = row.ChosenPartId is { } id ? shop.PartById(id) : null;
            bool counted = row.Slot.Type is EquipmentType.Magazine or EquipmentType.Dispenser or EquipmentType.ChaffLauncher;
            slots.Add(new(at, PartArt(painter, part), row.IsTurret && part is not null ? row.GunnerName ?? "<open>" : counted && row.Amount is { } n ? $"{n}" : "",
                row.IsTurret, i == slotsFocus || i == frame.OpenSlot, i));
        }
        foreach (var part in shop.ChosenParts)
            if (part.MountId >= 0x80 && NativeLoadoutPane.PlaceOfCargo(255 - part.MountId) is { } bay)
                slots.Add(new(bay, PartArt(painter, shop.PartById(part.PartId)), $"{part.Amount}", false, false, -1));

        // The table and the bar.
        var (chosen, factory) = _nativeLoadoutSheets;
        NativeLoadoutPane.Item? item = null;
        int about = hover >= 0 ? hover : frame.OpenSlot >= 0 ? frame.OpenSlot : slotsFocus;
        if (chosen is not null && about >= 0 && about < model.SlotRows.Count)
        {
            var slot = model.SlotRows[about].Slot;
            var part = model.SlotRows[about].ChosenPartId is { } id ? shop.PartById(id) : null;
            var sheet = chosen;
            if (hover < 0 && picked >= 0)
            {
                var offers = model.OffersFor(slot);
                part = picked >= 1 && picked <= offers.Count ? offers[picked - 1].Part : null;
                sheet = chosen.WithPart(slot.Type, slot.Mount, part);
            }
            if (part is { } known)
            {
                var (art, values) = NativeLoadoutPane.Values(sheet, slot.Type, slot.Mount);
                item = new(PartArt(painter, known), known.Name, known.Description, art, values);
            }
            else
            {
                var (name, says) = NativeLoadoutPane.Empty(slot.Type);
                item = new("ldefaultbmp", name, says, "", []);
            }
        }

        var ship = place.Out(NativeLoadoutPane.Ship);
        var area = new TouchRect(ship.X, ship.Y, ship.Width, ship.Height);
        LoadoutV2PreviewCamera camera;
        try
        {
            GraphicsDevice.Viewport = new Viewport(ship.X, window.Y + ship.Y, ship.Width, ship.Height);
            camera = DrawDockedHullPreview(gameTime, shop, frame.Comparing ? area : null, backdrop: () =>
            {
                GraphicsDevice.Viewport = window;
                var wall = new NativePane(NativeLoadoutPane.Width, NativeLoadoutPane.Height);
                wall.Picture(back, 0, 0, NativeLoadoutPane.Width, NativeLoadoutPane.Height, keyed: false);
                painter.Draw(wall, place);
                GraphicsDevice.Viewport = new Viewport(ship.X, window.Y + ship.Y, ship.Width, ship.Height);
            });
        }
        finally { GraphicsDevice.Viewport = window; }
        MarkHardpoint(hover >= 0 ? hover : slotsFocus >= 0 ? slotsFocus : frame.OpenSlot, camera, area);

        void Do(LoadoutV2Layout.Kind kind, int index = -1)
        {
            if (LoadoutV2ModelFor(_shopModel) is not { } now || _session.World.MyShipId is not { } me || !_session.World.Ships.TryGetValue(me, out var own)) return;
            _loadoutHullMenu = false;
            ApplyLoadoutV2Request(LoadoutV2InputRouter.Do(now, kind, index), own);
            CloseComparisonAtLaunch();
        }
        string money = "Money: " + (shop.MyMoney is { } have ? $"{have}" : "--") + (shop.CurrentShipValue > 0 ? $" (+ {shop.CurrentShipValue})" : "") + " credits"
            + (shop.NewLoadoutValue > 0 ? $", Price: {shop.NewLoadoutValue}" : "") + (shop.BuyShortfall > 0 ? $", missing {shop.BuyShortfall}" : "");
        if (menu is not null) pane.Click(0, 0, pane.Width, pane.Height, () =>
        {
            _loadoutHullMenu = false;
            if (LoadoutV2ModelFor(_shopModel) is { } now) LoadoutV2InputRouter.ClosePicker(now);
        });
        NativeLoadoutPane.Build(pane, table, slots, item,
            chosen is not null && factory is not null ? NativeLoadoutPane.HullStats(chosen, factory) : [],
            new((model.EffectiveHull?.Name ?? "No ship").ToUpperInvariant(), model.EffectiveHull?.Description ?? "", money, frame.Status.Text,
                frame.PurposeFor(hover >= 0 ? new LoadoutV2Layout.Element(LoadoutV2Layout.Kind.Slot, default, default, hover) : null) ?? "",
                frame.Hint ?? "", frame.Compare?.Text ?? "", !shop.BuyIsConfirmChange),
            new(model.HullRows.Count(h => h.IsBuyable) > 1, shop.BuyEnabled, shop.LaunchEnabled), frame.ActionFocus,
            new(Slot: i => Do(LoadoutV2Layout.Kind.Slot, i),
                Step: by => { _loadoutHullMenu = false; if (LoadoutV2ModelFor(_shopModel) is { } now) LoadoutV2InputRouter.Step(now, by); },
                Hulls: () => { if (LoadoutV2ModelFor(_shopModel) is { } now) LoadoutV2InputRouter.ClosePicker(now); _loadoutHullMenu = !hulls; },
                Default: () => Do(LoadoutV2Layout.Kind.Default), Revert: () => Do(LoadoutV2Layout.Kind.Revert), Buy: () => Do(LoadoutV2Layout.Kind.Buy),
                Launch: () => Do(LoadoutV2Layout.Kind.Launch), Back: () => Do(LoadoutV2Layout.Kind.Back), Undock: () => Do(LoadoutV2Layout.Kind.Undock),
                Compare: () => Do(LoadoutV2Layout.Kind.Compare)));
        if (frame.Comparing)
        {
            var box = NativeLoadoutPane.Ship;
            pane.Write("CLASSIC", box.X, box.Y, HudInk.CortText, w: box.Width / 2, align: NativePane.Align.Center);
            pane.Write("REMODELLED", box.Center.X, box.Y, HudInk.CortText, w: box.Width / 2, align: NativePane.Align.Center);
        }
        if (!live) pane.Hits.Clear();
        ShowNativePane(painter, pane, place);
        if (_loadoutV2Marker is { } marker)
            (_loadoutV2Renderer ??= new LoadoutV2Renderer(_spriteBatch, _whitePixel, _portSmall ?? _hudSmall, _portBig ?? _hudBig))
                .DrawHardpoint(marker, marker.Area ?? area, MathF.Max(1f, place.Scale * 0.8f), _hudSettings.Style);
        if (menu is { } open)
        {
            if (!live) { open.Pane.Hits.Clear(); open.Pane.Wheels.Clear(); }
            ShowNativePane(painter, open.Pane, open.Place);
        }
        return true;
    }

    /// <summary>The picture of a part in its slot is the letter l and the name of its model (WinTrek/load.cpp:133-146).</summary>
    private static string PartArt(NativePanePainter painter, DataPartTypeIGC? part)
    {
        if (part is not { } known) return "";
        string art = $"l{known.ModelName}bmp".ToLowerInvariant();
        return painter.Has(art) ? art : "ldefaultbmp";
    }

    /// <summary>BuyPartMenu, WinTrek/load.cpp:1680-1755; the prices are the port's.</summary>
    private List<NativeMenuPane.Row> LoadoutOfferMenu(LoadoutV2Presentation frame, LoadoutV2Model model)
    {
        var rows = new List<NativeMenuPane.Row>(frame.Offers.Count);
        for (int i = 0; i < frame.Offers.Count; i++)
        {
            int index = i;
            var offer = frame.Offers[i];
            rows.Add(new(i == 0 ? "-Make Slot Empty-" : (offer.Selected ? "* " : "") + offer.Main.Text, "", false, i == frame.OfferFocus,
                () => { if (LoadoutV2ModelFor(_shopModel) is { } now) LoadoutV2InputRouter.Do(now, LoadoutV2Layout.Kind.Offer, index); }));
        }
        return rows;
    }

    /// <summary>HullMenu, WinTrek/load.cpp:1799-1855; below the ships one can have stand, dimmed, those the team could still develop.</summary>
    private List<NativeMenuPane.Row> LoadoutHullMenu(LoadoutV2Presentation frame, LoadoutV2Model model)
    {
        var rows = new List<NativeMenuPane.Row>(frame.Hulls.Count);
        for (int i = 0; i < frame.Hulls.Count; i++)
        {
            int index = i;
            var hull = model.HullRows[i];
            rows.Add(new((hull.IsChosen ? "* " : "") + frame.Hulls[i].Main.Text + (hull.IsBuyable ? "" : "  " + hull.LockReason), "", false, i == frame.HullFocus, () =>
            {
                _loadoutHullMenu = false;
                if (LoadoutV2ModelFor(_shopModel) is { } now) LoadoutV2InputRouter.Do(now, LoadoutV2Layout.Kind.Hull, index);
            }, Dim: !hull.IsBuyable));
        }
        return rows;
    }
}
