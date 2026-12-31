using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Platform;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>The docked screen's two views: hulls and parts.</summary>
public enum ShopTab
{
    /// <summary>Pick / cycle the hull (native's HullMenu + next/prev buttons).</summary>
    Hulls,
    /// <summary>Slot-driven equipment: pick a slot, then a compatible part to fill it.</summary>
    Parts,
}

/// <summary>
/// P519 — one equipment slot of the effective hull, the slot-driven analogue of
/// native <c>LoadoutImpl::Slot</c> (load.cpp:58-83): a single
/// (<see cref="EquipmentType"/>, mount) pair. A weapon slot is one hardpoint
/// (mount = hardpoint index); every other equipment type has one slot (mount 0)
/// when the hull has a socket for it (<c>PmEquipment[et] != 0</c>, native
/// <c>SlotValidForHull</c> else-branch, load.cpp:112-122).
/// </summary>
public readonly record struct SlotDef(EquipmentType Type, byte Mount, bool IsTurret)
{
    public bool IsWeapon => Type == EquipmentType.Weapon;

    /// <summary>A short display label: weapon hardpoint number / turret / the type name.</summary>
    public string Label
    {
        get
        {
            if (Type == EquipmentType.Weapon)
                return IsTurret ? $"TURRET {Mount + 1}" : $"WEAPON {Mount + 1}";
            return Type.ToString().ToUpperInvariant();
        }
    }
}

/// <summary>
/// P519 — the redesigned docked loadout interaction model. Two tabs
/// (<see cref="ShopTab.Hulls"/> / <see cref="ShopTab.Parts"/>); the PARTS tab is
/// slot-driven: it lists the effective hull's real slots and, once a slot is
/// opened, only the parts that fit that slot+mount (native BuyPartMenu,
/// load.cpp:1680-1751: group/CanBuy/!IsObsolete, then equipment-type equality +
/// <c>CanMount(part, slotMount)</c>). Hulls are cycled next/previous through the
/// station's buyable, non-obsolete, GroupID≥0 hulls (native GetNextHullType,
/// load.cpp:1568-1616).
///
/// <para><b>Bug 3 (highest priority): BUY_LOADOUT always carries the full
/// intended loadout.</b> <see cref="ChosenParts"/> is seeded from the ship's
/// real mounted parts (the P519 dock-sync BUY_LOADOUT_ACK tail) and every edit
/// (fill a slot / clear a slot / swap hull) mutates that same pending list — so
/// a launch sends N &gt; 0 parts equal to the ship's intended loadout, never 0.
/// On a hull change NOTHING is carried over from the previous hull (P1012):
/// native <c>BuyHull</c> terminates every pending part and rebuilds the ship
/// from custom-loadout slot 0 for the new hull, else the hull's default
/// loadout (<c>load.cpp:1453-1490</c>, <c>clintlib.h:1790-1802</c>).</para>
///
/// <para>Model, not view: MonoGame-free and headless-testable (the
/// <see cref="ScoreboardLayout"/> discipline). The <em>current page</em> (hull
/// list / slot list / open-slot part list) is rendered as rows by
/// <see cref="ShopLayout"/>, navigated with <see cref="MoveCursor"/> /
/// <see cref="Activate"/> / <see cref="Back"/>, and detailed by
/// <see cref="PartInfoLayout"/> via <see cref="FocusHull"/>/<see cref="FocusPart"/>.</para>
/// </summary>
public sealed class ShopModel
{
    private ShopCatalog _cat;
    private readonly List<ExpandedPartData> _chosenParts = new();

    /// <summary>
    /// P759 — the in-memory custom-loadout slot 0 (native
    /// <c>m_customLoadouts[0]</c>, <c>clintlib.h:1155</c> + <c>SaveCustomLoadout</c>,
    /// <c>clintlib.h:1425-1428</c>), keyed by hull id. Native persists this list
    /// to disk (<c>SaveCustomLoadoutFile</c>, clintlib.h:1944-1956); the port keeps
    /// the session slot and uses it for the hull-swap refresh
    /// (<c>BuyHull</c> → <c>RefreshLoadout(customLoadouts[0], phullType)</c>,
    /// load.cpp:1478-1486), which is the behaviour this row pins.
    /// </summary>
    private readonly Dictionary<(short HullId, int Slot), List<ExpandedPartData>> _customLoadouts;
    private readonly ShopCustomLoadouts _customStore;

    /// <summary>P1012 — the docked ship's cargo hold (negative native mounts), kept
    /// only to value the ship the server will refund: native <c>GetValue</c> sums
    /// every part including cargo (<c>shipIGC.h:396-406</c>), and the server refunds
    /// that whole value before pricing the new loadout (<c>FedSrv.CPP:6183-6193</c>).
    /// The shop does not edit cargo (the existing shop gap).</summary>
    public IReadOnlyList<ExpandedPartData> CurrentCargo { get; private set; }

    /// <summary>P1017 — false when the docked ship's hull was never paid for (the
    /// spawn hull): the server refunds nothing for it and charges nothing to keep
    /// it (<c>Ship.RefundableHullValue</c>).</summary>
    public bool CurrentHullPaid { get; private set; } = true;

    /// <summary>P1017 — the docked ship's parts that were never paid for (the
    /// spawn kit), by type and amount. See <see cref="FreeHardware"/>.</summary>
    public IReadOnlyList<FreeHardware.Unit> CurrentFreeParts { get; private set; } = [];

    /// <summary>P434/P435 — the real launcher/dispenser offers (missile + mine +
    /// chaff + probe), normalized to empty so a null Launchers is safe.</summary>
    private IReadOnlyList<LauncherOffer> _launchers;

    /// <summary>The ship's currently-mounted hull id (from SHIP_STATUS).</summary>
    public short CurrentHullId { get; private set; }

    /// <summary>The ship's currently-mounted parts (the P519 dock-sync
    /// BUY_LOADOUT_ACK tail). Kept as a separate read-only snapshot; the shop
    /// never mutates it.</summary>
    public IReadOnlyList<ExpandedPartData> CurrentParts { get; private set; }

    /// <summary>The hull the player picked (null = keep the current hull).</summary>
    public short? ChosenHullId { get; private set; }

    /// <summary>The parts to send as the full intended loadout on launch.</summary>
    public IReadOnlyList<ExpandedPartData> ChosenParts => _chosenParts;

    /// <summary>The active tab (HULLS or PARTS).</summary>
    public ShopTab Tab { get; private set; } = ShopTab.Hulls;

    /// <summary>P519 — the active page of the current tab: the hull list, the
    /// slot list, or the parts of an open slot. Drives rows + row navigation.</summary>
    public ShopPage Page { get; private set; } = ShopPage.HullList;

    /// <summary>P519 — whether the PARTS tab is drilling into a slot (showing
    /// its compatible parts) rather than the slot list.</summary>
    public bool SlotOpen => Page == ShopPage.SlotParts;

    /// <summary>P519 — the slot currently open (drilled into), when
    /// <see cref="SlotOpen"/>.</summary>
    public SlotDef? OpenSlot { get; private set; }

    // ── navigation cursors (indices into the current page's row list) ───────
    private int _hullCursor;
    private int _slotCursor;
    private int _partCursor;

    /// <summary>P519 — the hull id the screen will request: the chosen one,
    /// else the current.</summary>
    public short EffectiveHullId => ChosenHullId ?? CurrentHullId;

    /// <summary>P519 — the catalogue record for <see cref="EffectiveHullId"/>,
    /// or null if that hull isn't in the catalogue.</summary>
    public DataHullTypeIGC? EffectiveHull
    {
        get
        {
            foreach (var h in _cat.Hulls)
                if (h.HullId == EffectiveHullId) return h;
            return null;
        }
    }

    /// <summary>P519 — true when a genuinely different hull is chosen (a real
    /// hull swap will occur on launch), the server's P334 CanMount-drop scope.</summary>
    public bool WillSwapHull => ChosenHullId is { } c && c != CurrentHullId;

    /// <summary>
    /// P519 — the chosen parts the server will DROP on buy because the effective
    /// hull can't mount them at their mount. P1012: the test is the server's own,
    /// per mount (native <c>m_myHullType.CanMount(ppt, ppdNext-&gt;mountID)</c>,
    /// <c>shipIGC.h:1029-1031</c>), and it is no longer gated on a pending hull
    /// swap. A hull change rebuilds the pending loadout from parts that fit
    /// (native <c>BuyHull</c>), so this is normally empty; it stays as the honest
    /// projection for anything that slipped through (a P996 restored part in a
    /// hardpoint whose mask rejects it, a part the docked ship itself carries in
    /// a mount the hull record does not accept).
    /// </summary>
    public IReadOnlyList<ExpandedPartData> ChosenPartsThatDontFitEffectiveHull
    {
        get
        {
            if (EffectiveHull is not { } eff) return [];
            var bad = new List<ExpandedPartData>();
            foreach (var p in _chosenParts)
            {
                var pt = LookupPart(p.PartId);
                if (pt is { } part && !eff.CanMountPart(part, unchecked((sbyte)p.MountId))) bad.Add(p);
            }
            return bad;
        }
    }

    // ── pricing (native GetValue: hull price + Σ part instance prices) ──────

    /// <summary>P468 — the local player's wallet (P442), or null until the first
    /// SET_MONEY. When null the shop can't judge affordability.</summary>
    public int? MyMoney { get; private set; }

    public bool AffordabilityKnown => MyMoney is not null;

    /// <summary>Native <c>IshipIGC::GetValue</c> (<c>shipIGC.h:396-406</c>): the
    /// hull price plus every part INSTANCE's price. P1012: an expendable launcher
    /// instance costs <c>amount × launcher price</c> (<c>magazineigc.h:85-88</c>,
    /// <c>dispenserigc.h:86-89</c>), a pack costs nothing (<c>packigc.h:80-83</c>),
    /// every other part its type price — the same sum the server debits
    /// (<c>FedSrv.CPP:6183-6199</c>).</summary>
    public long ValueOf(short hullId, IReadOnlyList<ExpandedPartData> parts) =>
        HullValue(hullId) + PartsValue(parts);

    private long HullValue(short hullId)
    {
        foreach (var h in _cat.Hulls)
            if (h.HullId == hullId) return h.Price;
        return 0;
    }

    private long PartsValue(IReadOnlyList<ExpandedPartData> parts)
    {
        long v = 0;
        foreach (var p in parts)
            if (LookupPart(p.PartId) is { } pc) v += PartInstancePrice(pc, p.Amount);
        return v;
    }

    /// <summary>P1012 — one mounted part's native price (see <see cref="ValueOf"/>).</summary>
    public static long PartInstancePrice(in DataPartTypeIGC part, short amount)
    {
        if (part.Type is DataPartTypeIGC.Pack) return 0;
        return IsExpendableLauncher(part) ? (long)part.Price * Math.Max((short)0, amount) : part.Price;
    }

    /// <summary>Native <c>IlauncherTypeIGC::IsLauncherType</c>: magazine,
    /// dispenser or chaff launcher.</summary>
    public static bool IsExpendableLauncher(in DataPartTypeIGC part) =>
        part.EquipmentType is EquipmentType.Magazine or EquipmentType.Dispenser or EquipmentType.ChaffLauncher;

    /// <summary>The docked ship's refundable value: mounted parts AND the cargo
    /// hold (P1012 — the server refunds both, <c>FedSrv.CPP:6183</c>).</summary>
    /// <para>P1017 — hardware the player never paid for is left out: the server
    /// refunds nothing for a free hull or a free part (<see cref="FreeHardware"/>),
    /// so this is the refund the server will really give.</para>
    public long CurrentShipValue
    {
        get
        {
            long value = (CurrentHullPaid ? HullValue(CurrentHullId) : 0) + PartsValue(CurrentParts) + PartsValue(CurrentCargo);
            foreach (var free in CurrentFreeParts)
                if (LookupPart(free.PartId) is { } part) value -= PartInstancePrice(part, free.Amount);
            return value;
        }
    }

    /// <summary>What the server will price the pending ship at: the full native
    /// value (<see cref="ValueOf"/>) less the free hardware it keeps — the free
    /// hull when the hull does not change, and each free part that is still in
    /// the loadout (<see cref="FreeHardware.Kept"/>).</summary>
    public long NewLoadoutValue
    {
        get
        {
            long value = ValueOf(EffectiveHullId, _chosenParts);
            if (!CurrentHullPaid && EffectiveHullId == CurrentHullId) value -= HullValue(CurrentHullId);
            if (CurrentFreeParts.Count == 0) return value;
            bool[] kept = FreeHardware.Kept(CurrentFreeParts, Units(_chosenParts));
            for (int i = 0; i < kept.Length; i++)
                if (kept[i] && LookupPart(_chosenParts[i].PartId) is { } part)
                    value -= PartInstancePrice(part, _chosenParts[i].Amount);
            return value;
        }
    }

    private static FreeHardware.Unit[] Units(IReadOnlyList<ExpandedPartData> parts)
    {
        var units = new FreeHardware.Unit[parts.Count];
        for (int i = 0; i < units.Length; i++) units[i] = new(parts[i].PartId, parts[i].Amount);
        return units;
    }

    public long Cost => NewLoadoutValue - CurrentShipValue;

    // ── P1017: native button state (UpdateButtons, load.cpp:2139-2190) ─────────

    /// <summary>Native <c>loadoutShipState</c> (<c>load.cpp:2171-2178</c>).</summary>
    public enum ShipState
    {
        /// <summary>0 — the pending ship is the docked ship (<c>EquivalentShip</c>).</summary>
        Current,
        /// <summary>1 — the pending ship is worth nothing (<c>cost &lt;= 0</c>).</summary>
        Free,
        /// <summary>2 — affordable.</summary>
        Affordable,
        /// <summary>3 — not affordable.</summary>
        Unaffordable,
    }

    /// <summary>The four texts <c>loadoutpane.mdl</c> carries for
    /// <c>loadoutShipState</c> (its <c>stateString</c>, lines 48-57). The shipped
    /// file has that block commented out, so native draws none of them; they are
    /// still native's own wording for these four states.</summary>
    public static string StateText(ShipState state) => state switch
    {
        ShipState.Current => "This is your current loadout.",
        ShipState.Free => "Press 'confirm change' to select this loadout.",
        ShipState.Affordable => "Press 'buy' to purchase this loadout.",
        _ => "You can't afford this loadout.",
    };

    /// <summary>Native's message box after a buy the server could not complete
    /// (<c>OnPurchaseCompleted(false)</c>, <c>load.cpp:2195-2199</c>).</summary>
    public const string PartsUnavailableText = "Some of the parts you requested are no longer available";

    /// <summary>Native <c>EquivalentShip</c> as the buttons use it
    /// (<c>load.cpp:2148</c>): same hull, same parts at the same mounts with the
    /// same amounts.</summary>
    public bool AlreadyOwn
    {
        get
        {
            var current = new List<ExpandedPartData>(CurrentParts);
            current.AddRange(CurrentCargo);
            if (EffectiveHullId != CurrentHullId || _chosenParts.Count != current.Count) return false;
            var mine = current;
            foreach (var p in _chosenParts)
            {
                int at = mine.FindIndex(c => c.PartId == p.PartId && c.MountId == p.MountId && c.Amount == p.Amount);
                if (at < 0) return false;
                mine.RemoveAt(at);
            }
            return true;
        }
    }

    public ShipState State => AlreadyOwn ? ShipState.Current
        : ValueOf(EffectiveHullId, _chosenParts) <= 0 ? ShipState.Free
        : BuyShortfall > 0 ? ShipState.Unaffordable : ShipState.Affordable;

    /// <summary>Native <c>m_pbuttonLaunch-&gt;SetEnabled(bAlreadyOwn || bCanAfford)</c>
    /// (<c>load.cpp:2180</c>). Launch buys and launches in one message when it is
    /// affordable and does nothing otherwise (<c>OnButtonLaunch</c>,
    /// <c>load.cpp:1498-1509</c>); it never asks the team for money.</summary>
    public bool LaunchEnabled => AlreadyOwn || BuyShortfall <= 0;

    /// <summary>The richest teammate's money, or null when not known. Native's
    /// "can anyone on the team afford it" (<c>load.cpp:2152-2166</c>).</summary>
    public long? RichestTeammate { get; private set; }

    public void RefreshTeamMoney(long? richestTeammate) => RichestTeammate = richestTeammate;

    /// <summary>Native <c>m_pbuttonBuy-&gt;SetEnabled(!bAlreadyOwn &amp;&amp; bCanBuy)</c>
    /// (<c>load.cpp:2181</c>): a short buyer may still press Buy while a teammate
    /// holds at least the shortfall — the press asks for it
    /// (<c>load.cpp:1513-1520</c>). With the team's money unknown the button
    /// stays live and the server decides.</summary>
    public bool BuyEnabled => !AlreadyOwn
        && (BuyShortfall <= 0 || RichestTeammate is not { } best || best >= BuyShortfall);

    /// <summary>Native swaps the Buy button for "Confirm change" when the pending
    /// ship is worth nothing (<c>load.cpp:2184-2190</c>).</summary>
    public bool BuyIsConfirmChange => ValueOf(EffectiveHullId, _chosenParts) == 0;

    public bool CanAffordTotal => AffordabilityKnown && Cost <= MyMoney!.Value;

    /// <summary>
    /// P759 — the native <c>OnButtonBuy</c> shortfall (<c>load.cpp:1513-1520</c>):
    /// <c>cost = new - (current + money)</c>, i.e. the amount the server must
    /// grant via <c>REQUEST_MONEY</c> before the buy can complete. 0 when the
    /// player can already afford the loadout (or money is unknown — then the
    /// server stays authoritative and the client does not fabricate a request).
    /// </summary>
    public long BuyShortfall =>
        AffordabilityKnown ? Math.Max(0L, Cost - MyMoney!.Value) : 0L;

    public string? BlockReason { get; private set; }

    public bool TryLaunch()
    {
        if (AffordabilityKnown && Cost > MyMoney!.Value)
        {
            // Native text (StateText) first; the numbers are the port's detail.
            BlockReason = $"{StateText(ShipState.Unaffordable)} (cannot afford: loadout cost ${Cost} > money ${MyMoney.Value})";
            _blockedForMoney = true;
            return false;
        }
        BlockReason = null;
        return true;
    }

    public bool HullRowGreyed(DataHullTypeIGC hull)
    {
        if (!AffordabilityKnown || hull.HullId == EffectiveHullId) return false;
        long inc = EffectiveHull is { } c ? (long)hull.Price - c.Price : hull.Price;
        return inc > MyMoney!.Value;
    }

    public bool PartRowGreyed(short partId, int price)
    {
        if (!AffordabilityKnown) return false;
        if (IsPartChosen(partId)) return false;
        return price > MyMoney!.Value;
    }

    // ── P519 hulls: the buyable hull list + cycling ─────────────────────────

    /// <summary>The station's buyable hulls (GroupID ≥ 0 ∧ CanBuy ∧ !IsObsolete,
    /// via the already-filtered catalogue). This is the HULLS tab's list.</summary>
    public IReadOnlyList<DataHullTypeIGC> BuyableHulls => _cat.Hulls;

    public int HullCursor
    {
        get => _hullCursor;
        private set => _hullCursor = Math.Clamp(value, 0, Math.Max(0, BuyableHulls.Count - 1));
    }

    /// <summary>P519 — cycle to the next/previous buyable hull (native
    /// OnButtonNext/OnButtonPrevious → GetNextHullType, load.cpp:1568-1636),
    /// wrapping around the buyable list. A different hull is bought the native
    /// way (<see cref="BuyHull"/>); coming full circle to the same hull changes
    /// nothing (<c>if (pht != phtCurrent) BuyHull(pht)</c>, load.cpp:1618-1625).</summary>
    public void CycleHull(bool forward)
    {
        if (BuyableHulls.Count == 0) return;
        int idx = IndexOfHull(EffectiveHullId);
        idx = (idx + (forward ? 1 : -1) + BuyableHulls.Count) % BuyableHulls.Count;
        var next = BuyableHulls[idx];
        HullCursor = idx;
        BuyHull(next.HullId, next.HullId);
        BlockReason = null;
    }

    /// <summary>P519 — select the hull under the HULLS-list cursor (the native
    /// hull-menu click, <c>OnMenuCommand</c>, load.cpp:1894-1899). P1012: picking
    /// the hull that is already pending does nothing — native only calls
    /// <c>BuyHull</c> when <c>phullType != m_pship-&gt;GetBaseHullType()</c>
    /// (load.cpp:1896), so the player's slot edits survive and no sound plays.
    /// Picking any other hull — including the docked ship's own hull after
    /// another one was pending — buys it (<see cref="BuyHull"/>).</summary>
    public void SelectHullAtCursor()
    {
        if (BuyableHulls.Count == 0) return;
        var hull = BuyableHulls[HullCursor];
        bool changed = BuyHull(hull.HullId, hull.HullId == CurrentHullId ? null : hull.HullId);
        BlockReason = null;
        if (changed)
            HullChosen?.Invoke();            // native mountSound in BuyHull, load.cpp:1487
    }

    /// <summary>The hull row the HULLS cursor is on (for the detail panel).</summary>
    public DataHullTypeIGC? HullUnderCursor =>
        BuyableHulls.Count > 0 && _hullCursor < BuyableHulls.Count ? BuyableHulls[_hullCursor] : null;

    /// <summary>
    /// P1010 — pick a hull BY ID (the Loadout V2 hull column's click), the
    /// targeted form of <see cref="SelectHullAtCursor"/>. Only a hull the
    /// station offers is selectable (the gate is native <c>GetNextHullType</c>'s
    /// <c>GroupID &gt;= 0 &amp;&amp; pstation-&gt;CanBuy(pht) &amp;&amp;
    /// !pstation-&gt;IsObsolete(pht)</c>, <c>WinTrek/load.cpp:1603-1606</c>, which
    /// <see cref="BuyableHulls"/> already encodes). P1012: the same rule as the
    /// hull menu — picking the hull already pending is a no-op (native only calls
    /// <c>BuyHull</c> when <c>phullType != m_pship-&gt;GetBaseHullType()</c>,
    /// <c>load.cpp:1896</c>); any other hull, the docked one included, is bought
    /// the native way (<see cref="BuyHull"/>: nothing carried over, custom slot 0
    /// for that hull else its default) and raises <see cref="HullChosen"/> for
    /// the <c>mountSound</c> (<c>load.cpp:1487</c>).
    /// </summary>
    /// <returns>False when the hull is not offered at this station.</returns>
    public bool SelectHull(short hullId)
    {
        if (!InHullCatalog(hullId)) return false;
        HullCursor = IndexOfHull(hullId);
        bool changed = BuyHull(hullId, hullId == CurrentHullId ? null : hullId);
        BlockReason = null;
        if (changed) HullChosen?.Invoke();
        return true;
    }

    // ── P519 slots (the PARTS tab) ─────────────────────────────────────────

    /// <summary>P519 — the effective hull's real equipment slots, in display
    /// order: weapons per hardpoint (turrets labelled), then the single-mount
    /// equipment sockets the hull actually has (<c>PmEquipment[et] != 0</c>).</summary>
    public IReadOnlyList<SlotDef> Slots
    {
        get
        {
            var hull = EffectiveHull;
            if (hull is null) return Array.Empty<SlotDef>();
            var slots = new List<SlotDef>();
            // Weapons: one slot per hardpoint.
            for (int mount = 0; mount < hull.Value.Hardpoints.Length; mount++)
            {
                bool fixed_ = mount < hull.Value.MaxFixedWeapons;
                slots.Add(new SlotDef(EquipmentType.Weapon, (byte)mount, IsTurret: !fixed_));
            }
            // Single-mount equipment sockets the hull actually supports.
            foreach (var et in new[]
            {
                EquipmentType.Magazine, EquipmentType.Dispenser,
                EquipmentType.ChaffLauncher, EquipmentType.Shield,
                EquipmentType.Cloak, EquipmentType.Afterburner,
            })
            {
                int idx = (int)et;
                if (idx < hull.Value.PmEquipment.Length && hull.Value.PmEquipment[idx] != 0)
                    slots.Add(new SlotDef(et, 0, IsTurret: false));
            }
            return slots;
        }
    }

    public int SlotCursor
    {
        get => _slotCursor;
        private set => _slotCursor = Math.Clamp(value, 0, Math.Max(0, Slots.Count - 1));
    }

    public SlotDef? SlotUnderCursor => Slots.Count > 0 && _slotCursor < Slots.Count ? Slots[_slotCursor] : null;

    /// <summary>P519 — the part currently mounted in a slot (from the pending
    /// loadout), or null if the slot is empty.</summary>
    public ExpandedPartData? PartInSlot(SlotDef slot)
    {
        foreach (var p in _chosenParts)
        {
            var pt = LookupPart(p.PartId);
            if (pt is null) continue;
            if (slot.IsWeapon)
            {
                if (pt.Value.EquipmentType == EquipmentType.Weapon && p.MountId == slot.Mount) return p;
            }
            else if (pt.Value.EquipmentType == slot.Type && p.MountId == 0)
            {
                return p;
            }
        }
        return null;
    }

    /// <summary>P519 — whether a slot is filled in the pending loadout.</summary>
    public bool SlotFilled(SlotDef slot) => PartInSlot(slot) is not null;

    /// <summary>P519 — open a slot in the PARTS tab to list its compatible parts.</summary>
    public void OpenSlotAtCursor()
    {
        var slot = SlotUnderCursor;
        if (slot is null) return;
        OpenSlot = slot;
        Page = ShopPage.SlotParts;
        _partCursor = 0;
    }

    /// <summary>P519 — the compatible parts for the open slot, in a stable order.
    /// Only parts that fit this slot's type AND mount are ever listed (native
    /// BuyPartMenu: equipment-type equality + <c>CanMount(part, slotMount)</c>).</summary>
    public IReadOnlyList<SlotPartOffer> OpenSlotParts =>
        OpenSlot is { } slot ? SlotOffers(slot) : Array.Empty<SlotPartOffer>();

    /// <summary>
    /// P1010 — the compatible parts for ANY slot of the effective hull, without
    /// opening it in the tab/page machinery (<see cref="OpenSlotParts"/> is this
    /// same list for the opened slot). One predicate, so the Loadout V2 inline
    /// pickers and the old screen's open-slot menu can never disagree: the part
    /// must be the slot's equipment type and pass the per-mount mask test
    /// <see cref="PartFitsSlot"/> (native <c>IhullTypeIGC::CanMount(part, mount)</c>,
    /// <c>src/Igc/hullTypeIGC.h:163-176,199-213</c>, which is the term
    /// <c>LoadoutImpl::BuyPartMenu</c> applies at <c>WinTrek/load.cpp:1734-1735</c>).
    /// The catalogue is already the station's tech-filtered one
    /// (<see cref="ShopCatalog.FilteredFor"/> = native <c>pstation-&gt;CanBuy</c>,
    /// <c>Igc/stationIGC.h:383-391</c>), so every offer is something the side can
    /// buy. Order is stable: price, then name, then id.
    /// </summary>
    public IReadOnlyList<SlotPartOffer> SlotOffers(SlotDef slot)
    {
        var hull = EffectiveHull;
        if (hull is null) return Array.Empty<SlotPartOffer>();
        var list = new List<SlotPartOffer>();
        foreach (var p in _cat.Parts)
            if (PartFitsSlot(hull.Value, slot, p))
                list.Add(new SlotPartOffer(p, DefaultAmount(p), false));
        // P1012 — a launcher is bought with the amount the PENDING hull holds
        // (native BuyPart, load.cpp:1440-1444: GetAmount(m_pship)).
        if (_launchers is { } ls)
            foreach (var l in ls)
                if (PartFitsSlot(hull.Value, slot, l.Part))
                    list.Add(new SlotPartOffer(l.Part, DefaultAmmoFor(hull.Value, l.Part.PartId, l.Part), true));
        // Stable, deterministic order: by price then name then id.
        list.Sort((a, b) =>
        {
            int c = a.Part.Price.CompareTo(b.Part.Price);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.Part.Name, b.Part.Name);
            if (c != 0) return c;
            return a.Part.PartId.CompareTo(b.Part.PartId);
        });
        return list;
    }

    public int OpenSlotCursor
    {
        get => _partCursor;
        private set => _partCursor = Math.Clamp(value, 0, OpenSlotParts.Count); // +1 reserved for the "(empty)" row
    }

    /// <summary>P755 — a slot part choice was made from the open-slot menu:
    /// <c>true</c> = a part was mounted, <c>false</c> = the slot was emptied
    /// (the native loadout menu plays mountSound / unmountSound here,
    /// load.cpp:1887/1889). Game1 maps these to SoundManager.PlayMountPart /
    /// PlayUnmountPart.</summary>
    public event Action<bool>? SlotPartChosen;

    /// <summary>P755 — a different hull was picked from the HULLS list, so the
    /// pending loadout was rebased onto its default loadout (the native hull-menu
    /// selection plays mountSound here, load.cpp:1480-1487). Game1 maps it to
    /// SoundManager.PlayMountPart.</summary>
    public event Action? HullChosen;

    /// <summary>P519 — choose the part under the open-slot cursor, filling the
    /// open slot in the pending loadout, then return to the slot list.</summary>
    public void ChoosePartInOpenSlot()
    {
        if (OpenSlot is not { } slot) return;
        // Last row is the "(make slot empty)" clear action (native "-Make Slot Empty-").
        if (_partCursor >= OpenSlotParts.Count)
        {
            ClearSlot(slot, notify: true);   // native unmountSound, load.cpp:1889
        }
        else
        {
            var offer = OpenSlotParts[_partCursor];
            FillSlot(slot, offer);
            SlotPartChosen?.Invoke(true);    // native mountSound, load.cpp:1887
        }
        CloseSlot();
        BlockReason = null;
    }

    /// <summary>P519 — fill a slot with a part in the pending loadout.</summary>
    private void FillSlot(SlotDef slot, SlotPartOffer offer)
    {
        if (slot.IsWeapon)
            _chosenParts.RemoveAll(p => (LookupPart(p.PartId) is { } pt && pt.EquipmentType == EquipmentType.Weapon) && p.MountId == slot.Mount);
        else
            _chosenParts.RemoveAll(p => unchecked((sbyte)p.MountId) >= 0
                && LookupPart(p.PartId) is { } pt && pt.EquipmentType == slot.Type);
        _chosenParts.Add(new ExpandedPartData(offer.Part.PartId, offer.Amount, slot.Mount, ExpandedPartData.FullyMounted));
        NormalizeWeaponMounts();
    }

    /// <summary>P519 — empty a slot (remove its part from the pending loadout).</summary>
    /// <param name="notify">P1010 — raise <see cref="SlotPartChosen"/>(false) for the
    /// native <c>unmountSound</c> (<c>WinTrek/load.cpp:1889</c>). The old screen's
    /// open-slot menu passes <c>true</c> through
    /// <see cref="ChoosePartInOpenSlot"/>; the Loadout V2 clear action does the
    /// same. Default <c>false</c> keeps the pre-P1010 silent overload for every
    /// existing caller.</param>
    public void ClearSlot(SlotDef slot, bool notify = false)
    {
        if (slot.IsWeapon)
            _chosenParts.RemoveAll(p => (LookupPart(p.PartId) is { } pt && pt.EquipmentType == EquipmentType.Weapon) && p.MountId == slot.Mount);
        else
            _chosenParts.RemoveAll(p => unchecked((sbyte)p.MountId) >= 0
                && LookupPart(p.PartId) is { } pt && pt.EquipmentType == slot.Type);
        NormalizeWeaponMounts();
        if (notify) SlotPartChosen?.Invoke(false);
    }

    /// <summary>
    /// P1010 — mount an offered part into an explicit slot (the Loadout V2
    /// inline picker), instead of the tab/cursor walk of
    /// <see cref="ChoosePartInOpenSlot"/>. Same rule and same effect: only an
    /// offer from <see cref="SlotOffers"/>(<paramref name="slot"/>) is accepted
    /// (native <c>BuyPartMenu</c>: equipment-type equality + <c>CanMount(part,
    /// slotMount)</c>, <c>WinTrek/load.cpp:1734-1743</c>), the slot's existing
    /// part is replaced, non-weapons are pinned to mount 0 (P437), and
    /// <see cref="SlotPartChosen"/>(true) fires for the native
    /// <c>mountSound</c> (<c>WinTrek/load.cpp:1887</c>).
    /// </summary>
    /// <returns>True when the part was mounted.</returns>
    public bool MountInSlot(SlotDef slot, SlotPartOffer offer)
    {
        bool fits = false;
        foreach (var o in SlotOffers(slot))
            if (o.Part.PartId == offer.Part.PartId) { fits = true; break; }
        if (!fits) return false;
        FillSlot(slot, offer);
        BlockReason = null;
        SlotPartChosen?.Invoke(true);
        return true;
    }

    /// <summary>P519 — leave the open-slot view, back to the slot list.</summary>
    public void CloseSlot()
    {
        OpenSlot = null;
        Page = ShopPage.SlotList;
    }

    /// <summary>P519 — back out of the current page: slot parts → slot list;
    /// slot list → hull list (PARTS tab head); hull list stays (consumed).</summary>
    public void Back()
    {
        if (Page == ShopPage.SlotParts) CloseSlot();
        else if (Page == ShopPage.SlotList) { SwitchTab(ShopTab.Hulls); }
    }

    /// <summary>P519 — switch to the given tab (HULLS or PARTS), resetting to its
    /// head page.</summary>
    public void SwitchTab(ShopTab tab)
    {
        Tab = tab;
        if (tab == ShopTab.Hulls)
        {
            Page = ShopPage.HullList;
            OpenSlot = null;
        }
        else
        {
            Page = ShopPage.SlotList;
            OpenSlot = null;
            SlotCursor = 0;
        }
    }

    public void ToggleTab() => SwitchTab(Tab == ShopTab.Hulls ? ShopTab.Parts : ShopTab.Hulls);

    // ── unified row navigation (rendered as rows; touch maps taps to MoveCursor
    //    then Activate, the same contract the old flat model had) ─────────────

    /// <summary>P519 — the page currently displayed (which set of rows).</summary>
    public enum ShopPage
    {
        /// <summary>HULLS tab: the buyable hull list.</summary>
        HullList,
        /// <summary>PARTS tab: the effective hull's slot list.</summary>
        SlotList,
        /// <summary>PARTS tab: the parts that fit the open slot (last row = make empty).</summary>
        SlotParts,
    }

    /// <summary>P519 — number of rows in the current page (for touch hit-testing).</summary>
    public int RowCount => Page switch
    {
        ShopPage.HullList => BuyableHulls.Count,
        ShopPage.SlotList => Slots.Count,
        ShopPage.SlotParts => OpenSlotParts.Count + 1, // +1 "(empty)"
        _ => 0,
    };

    /// <summary>P519 — the row cursor position in the current page.</summary>
    public int Cursor => Page switch
    {
        ShopPage.HullList => HullCursor,
        ShopPage.SlotList => SlotCursor,
        ShopPage.SlotParts => OpenSlotCursor,
        _ => 0,
    };

    /// <summary>P519 — move the current page's cursor by <paramref name="delta"/>.</summary>
    public void MoveCursor(int delta)
    {
        switch (Page)
        {
            case ShopPage.HullList: HullCursor += delta; break;
            case ShopPage.SlotList: SlotCursor += delta; break;
            case ShopPage.SlotParts: OpenSlotCursor += delta; break;
        }
    }

    /// <summary>P519 — activate the current page's cursor row (pick hull / open
    /// slot / choose part), the unified analogue of the old flat <c>Activate()</c>.</summary>
    public void Activate()
    {
        switch (Page)
        {
            case ShopPage.HullList: SelectHullAtCursor(); break;
            case ShopPage.SlotList: OpenSlotAtCursor(); break;
            case ShopPage.SlotParts: ChoosePartInOpenSlot(); break;
        }
    }

    // ── detail-panel focus (consumed by PartInfoLayout) ─────────────────────

    /// <summary>P519 — the hull the detail panel describes: the cursor hull on
    /// the HULLS list, else the effective hull.</summary>
    public DataHullTypeIGC? FocusHull => Page == ShopPage.HullList ? HullUnderCursor : EffectiveHull;

    /// <summary>P519 — the part the detail panel describes: the cursor part on an
    /// open-slot list; else the part mounted in the cursor slot (PARTS slot list).</summary>
    public DataPartTypeIGC? FocusPart
    {
        get
        {
            if (Page == ShopPage.SlotParts)
            {
                if (_partCursor < OpenSlotParts.Count) return OpenSlotParts[_partCursor].Part;
                return null; // the "(empty)" clear row
            }
            if (Page == ShopPage.SlotList && SlotUnderCursor is { } slot && PartInSlot(slot) is { } mounted)
                return LookupPart(mounted.PartId);
            return null;
        }
    }

    // ── construction + helpers ───────────────────────────────────────────────

    /// <param name="customLoadouts">P1012 — the client's custom-loadout slots.
    /// Native keeps them on the client for the whole session and on disk
    /// (<c>m_customLoadouts</c>, clintlib.h:826, clintlib.cpp:1155); pass the
    /// session's store so a slot saved at one dock is still there at the next.
    /// Null = a private store that lives as long as this model.</param>
    /// <param name="currentCargo">P1012 — the docked ship's cargo hold, counted in
    /// <see cref="CurrentShipValue"/> only.</param>
    public ShopModel(ShopCatalog catalog, short currentHullId, IReadOnlyList<ExpandedPartData> currentParts,
        int? money = null, ShopCustomLoadouts? customLoadouts = null,
        IReadOnlyList<ExpandedPartData>? currentCargo = null,
        bool currentHullPaid = true, IReadOnlyList<FreeHardware.Unit>? currentFreeParts = null)
    {
        CurrentHullPaid = currentHullPaid;
        CurrentFreeParts = currentFreeParts ?? [];
        _cat = catalog;
        _launchers = catalog.Launchers ?? Array.Empty<LauncherOffer>();
        _customStore = customLoadouts ?? new ShopCustomLoadouts();
        _customLoadouts = _customStore.Slots;
        CurrentHullId = currentHullId;
        CurrentParts = currentParts ?? Array.Empty<ExpandedPartData>();
        CurrentCargo = currentCargo ?? Array.Empty<ExpandedPartData>();
        MyMoney = money;

        // P394 + P519 Bug 3 — seed the pending loadout verbatim from the ship's
        // real mounted parts (the P519 dock-sync ACK tail), preserving each
        // part's real Amount + FractionMounted + wire MountId, so relaunching
        // without touching the shop re-sends the FULL intended loadout (never 0,
        // which previously stripped the ship). Weapons included (judgement: the
        // shop reflects "here's what you have"; idempotent with MountCombatWeapon).
        foreach (var p in CurrentParts)
            _chosenParts.Add(p);
        // P1149 — the pending ship carries the docked cargo hold too at native's
        // negative mounts (-c_maxCargo..-1, Igc/igc.h:845), so Default/Buy/Launch
        // send it and the server does not sell it back (clintlib.h:1480-1636).
        foreach (var p in CurrentCargo)
            _chosenParts.Add(p);
        NormalizeWeaponMounts();

        // Put the HULLS cursor on the current hull if it's in the buyable list.
        int idx = IndexOfHull(EffectiveHullId);
        if (idx >= 0) HullCursor = idx;
    }

    public ShopCatalog Catalog => _cat;

    /// <summary>
    /// P1017 — the server answered with the ship it really has now
    /// (<c>FM_S_BUY_LOADOUT_ACK</c>). Native applies the acknowledged loadout to
    /// the real ship and then tells the loadout screen
    /// (<c>clintlib/appmsg.cpp:3183-3187</c> → <c>OnPurchaseCompleted</c>,
    /// <c>WinTrek/load.cpp:2193-2210</c>):
    /// <list type="bullet">
    /// <item>always: the old-ship cost and the buttons are recomputed from the
    /// real ship (<c>load.cpp:2207-2209</c>) — here the docked-ship snapshot is
    /// replaced, so cost, refund and <see cref="AlreadyOwn"/> follow it;</item>
    /// <item>when the buy was not complete: the message
    /// <see cref="PartsUnavailableText"/> and the pending ship becomes a copy of
    /// the real one (<c>load.cpp:2195-2205</c>). A buy the server refused for
    /// money leaves the real ship as it was, so the same copy is the revert; the
    /// text is then native's "can't afford" state text.</item>
    /// </list>
    /// A pending loadout the player had not edited keeps following the ship (an
    /// unsolicited dock sync that arrives after the screen opened).
    /// </summary>
    /// <param name="complete">False when the server did not grant everything
    /// that was asked for. Pass true for an acknowledgement that answers no
    /// request of ours.</param>
    /// <param name="refusedForMoney">The server left the ship unchanged and the
    /// request cost more than the wallet held.</param>
    public void PurchaseCompleted(short hullId, IReadOnlyList<ExpandedPartData> parts,
        IReadOnlyList<ExpandedPartData>? cargo, bool complete, bool refusedForMoney = false,
        bool hullPaid = true, IReadOnlyList<FreeHardware.Unit>? freeParts = null)
    {
        bool follow = !complete || AlreadyOwn;
        bool same = hullId == CurrentHullId && parts.SequenceEqual(CurrentParts)
            && (cargo ?? []).SequenceEqual(CurrentCargo);
        // The pending hull is "whatever the ship has" only while it follows it.
        if (!follow) ChosenHullId ??= CurrentHullId;
        CurrentHullId = hullId;
        CurrentParts = parts.ToArray();
        CurrentCargo = cargo?.ToArray() ?? [];
        CurrentHullPaid = hullPaid;
        CurrentFreeParts = freeParts ?? [];
        if (ChosenHullId == hullId) ChosenHullId = null;
        if (!follow || (complete && same)) return;
        RevertToCurrentLoadout();     // m_pship = CopyCurrentShip(), load.cpp:2201-2204
        if (!complete)
        {
            BlockReason = refusedForMoney ? StateText(ShipState.Unaffordable) : PartsUnavailableText;
            _blockedForMoney = false;     // this line is the server's answer: it stays until the next edit
        }
    }

    /// <summary>P1017 — Buy was pressed while short: the shortfall was requested
    /// from the team (native sends <c>REQUEST_MONEY</c> and shows nothing,
    /// <c>load.cpp:1513-1520</c>). The line pairs native's state text with what
    /// was done about it.</summary>
    public void NoteMoneyRequested(long amount)
    {
        BlockReason = $"{StateText(ShipState.Unaffordable)} Asked your team for ${amount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}.";
        _blockedForMoney = true;
    }

    /// <summary>
    /// P996 — the native client's <c>RestoreLoadout(station)</c> for a hangar
    /// opened while the local ship is BERTHED IN A LIFEPOD
    /// (<c>clintlib.h:1876-1886</c>). Native's handler chain is
    /// <c>appmsg.cpp:2022-2023</c> (`pod hull &amp;&amp; GetStation()` →
    /// <c>RestoreLoadout(station)</c>) → <c>RestoreLoadout(m_ship, pship, station,
    /// m_ship-&gt;GetValue() + GetMoney())</c>, whose pod/no-matching-loadout branch
    /// is `ReplaceLoadout(sink, pstation, NULL, budget, m_loadouts)`
    /// (<c>clintlib.h:1631-1633</c>): take the head of the cached loadout list —
    /// the ship the player last flew — upgrade the hull to
    /// <c>pstation-&gt;GetSuccessor(hull)</c>, clone every part the new hull can mount
    /// (<c>clintlib.h:1806-1848</c>), and — when the hull was upgraded — fill the
    /// remaining slots with its default parts (<c>TryToBuyParts</c>,
    /// <c>clintlib.h:1341-1368</c>). If the saved hull is unaffordable/unbuyable
    /// native falls back to the first hull in core order that the station can buy
    /// within budget, with its default loadout (<c>clintlib.h:1850-1868</c>).
    /// <para>Native then SENDS that restored loadout to the server with
    /// <c>BuyLoadout(pship, false)</c> (<c>clintlib.h:1883</c>), so the docked ship
    /// really becomes the real hull — the port reaches the same end state because
    /// the shop's Launch/Buy both send <see cref="EffectiveHullId"/> +
    /// <see cref="ChosenParts"/> (<c>Game1.PurchaseHangarLoadout</c>), and the
    /// server's own P488 successor upgrade then applies to hull and parts.</para>
    /// The port's shop carries the mounted loadout only (cargo is the existing
    /// shop gap, not a P996 decision); cargo parts are therefore not replayed.
    /// </summary>
    /// <param name="savedHullId">The last real hull the local player flew
    /// (<see cref="Allegiance.ClientCore.State.ClientWorld.OwnSavedLoadout"/>).</param>
    /// <param name="savedParts">That hull's mounted parts.</param>
    /// <returns>True when a real (non-pod) hull is now the selection.</returns>
    public bool RestoreSavedLoadout(short savedHullId, IReadOnlyList<ExpandedPartData> savedParts)
    {
        // P1149 — native RestoreLoadout's same-hull branch (clintlib.h:1480-1636):
        // when the cached loadout head is for the docked ship's own base hull,
        // upgrade the hull to its successor if buyable, re-buy the mounted parts
        // as station successors, and refill cargo and empty slots from the cache
        // within budget = money + ship value.
        if (savedHullId == CurrentHullId && savedHullId >= 0)
            return RestoreSameHullLoadout(savedHullId, savedParts);

        // Budget = m_ship->GetValue() + GetMoney() (clintlib.h:1880). A berthed pod
        // is worth nothing (price 0), so the wallet is the budget; when the wallet
        // is not known yet, stay permissive and let the server's funds gate decide
        // (native never has that uncertainty — it always has GetMoney()).
        long budget = MyMoney ?? long.MaxValue;

        short? hullId = BuyableHullOrDefault(savedHullId);
        if (hullId is { } candidate && HullPrice(candidate) <= budget)
        {
            SelectRestoredHull(candidate, savedParts, upgradedFrom: candidate != savedHullId);
            return true;
        }

        return RestoreDefaultLoadout(budget);
    }

    /// <summary>P1149 — true once the same-hull RestoreLoadout branch ran at
    /// screen open, so the docked frame loop never replays it over the player's
    /// edits.</summary>
    public bool RestoredAtOpen { get; private set; }

    /// <summary>Native fallback (clintlib.h:1850-1868): the first hull in core order
    /// the station can buy within budget, then BuyDefaultLoadout. Also the whole
    /// answer when there is NO saved loadout (native ReplaceLoadout with an empty
    /// m_loadouts, clintlib.h:1632-1633): a pod berthed at a station is always
    /// offered a fresh ship, never relaunched as the pod.</summary>
    public bool RestoreDefaultLoadout() => RestoreDefaultLoadout(MyMoney ?? long.MaxValue);

    /// <summary>SS2 — one offered hull with its native default loadout (BuyDefaultLoadout, clintlib/clintlib.h:2110-2160),
    /// without touching the pilot's saved custom loadouts. False when it is not offered or its price is out of reach.</summary>
    public bool SelectDefaultLoadout(short hullId)
    {
        if (!TryHullRecord(hullId, out var hull) || !InHullCatalog(hullId) || hull.Price > (MyMoney ?? long.MaxValue)) return false;
        SelectRestoredHull(hullId, savedParts: null, upgradedFrom: true);
        return true;
    }

    private bool RestoreDefaultLoadout(long budget)
    {
        foreach (var hull in BuyableHulls)
        {
            if (hull.Price > budget) continue;
            SelectRestoredHull(hull.HullId, savedParts: null, upgradedFrom: true);
            return true;
        }
        return false;
    }

    /// <summary>P996 — apply one restored selection: the hull (if it differs from
    /// the berthed pod) plus either the saved parts that fit it or, when there is
    /// no saved list for that hull (fallback/default hull), its native default
    /// loadout. Native's clone loop mounts only the saved parts
    /// <c>phtSuccessor-&gt;CanMount(ppt, mount)</c> accepts
    /// (<c>clintlib.h:1810-1812</c>) and then fills the remaining slots when the
    /// hull was upgraded (<c>:1620-1624</c>).</summary>
    private void SelectRestoredHull(short hullId, IReadOnlyList<ExpandedPartData>? savedParts, bool upgradedFrom)
    {
        ChosenHullId = hullId == CurrentHullId ? null : hullId;
        HullCursor = IndexOfHull(hullId);
        _chosenParts.Clear();
        if (EffectiveHull is not { } eff)
        {
            NormalizeWeaponMounts();
            return;
        }
        if (savedParts is null)
        {
            foreach (var p in DefaultLoadoutFor(eff)) _chosenParts.Add(p);
        }
        else
        {
            foreach (var p in savedParts)
            {
                if (LookupPart(p.PartId) is not { } part) continue;      // not offered here
                int mount = unchecked((sbyte)p.MountId);
                if (!eff.CanMountPart(part, mount)) continue;            // native CanMount clone gate
                bool occupied = mount < 0
                    ? _chosenParts.Any(c => unchecked((sbyte)c.MountId) == mount)
                    : _chosenParts.Any(c => c.MountId == p.MountId && LookupPart(c.PartId) is { } have
                        && have.EquipmentType == part.EquipmentType);
                if (occupied) continue;
                _chosenParts.Add(p);
            }
            // Native TryToBuyParts runs only when the hull was upgraded
            // (`if (pcl->pht != pht)`, clintlib.h:1620): keep the cloned parts and
            // fill the slots the NEW hull leaves empty.
            if (upgradedFrom) FillEmptySlotsWithDefaults(eff);
        }
        NormalizeWeaponMounts();
        SlotCursor = 0;
        BlockReason = null;
    }

    /// <summary>P996 — append the mounted defaults of <see cref="DefaultMountedLoadoutFor"/>
    /// for every slot the pending loadout still leaves empty (native
    /// <c>TryToBuyParts</c>, <c>clintlib.h:1341-1368</c>: it only mounts where
    /// <c>GetMountedPart(et, i) == NULL</c>). Cargo defaults are not part of
    /// TryToBuyParts.</summary>
    private void FillEmptySlotsWithDefaults(in DataHullTypeIGC hull)
    {
        foreach (var d in DefaultMountedLoadoutFor(hull))
        {
            if (LookupPart(d.PartId) is not { } part) continue;
            bool occupied = _chosenParts.Any(p =>
                unchecked((sbyte)p.MountId) >= 0
                && LookupPart(p.PartId) is { } have &&
                (part.EquipmentType == EquipmentType.Weapon
                    ? have.EquipmentType == EquipmentType.Weapon && p.MountId == d.MountId
                    : have.EquipmentType == part.EquipmentType && p.MountId == 0));
            if (!occupied) _chosenParts.Add(d);
        }
    }

    // ── P1149 — same-hull RestoreLoadout (clintlib.h:1480-1636) ─────────────

    private sealed class CachedLoadoutEntry
    {
        public short PartId;
        public int SignedMount;
        public bool Duplicated;
    }

    /// <summary>
    /// Native <c>RestoreLoadout</c> same-hull branch (<c>clintlib.h:1489-1628</c>):
    /// cached head loadout for the docked hull. The hull is upgraded to
    /// <c>GetSuccessor(hull)</c> when the station can buy it; each mounted part
    /// on the docked ship is mounted on the successor hull — re-bought as the
    /// station's successor when buyable, else re-used with its old amount — and
    /// the cached entries not yet consumed refill empty module slots and the
    /// cargo hold (cargo starts at -c_maxCargo). Every purchase spends the native
    /// <c>BuyPartOnBudget</c> budget (money + ship value, minus the hull price).
    /// </summary>
    private bool RestoreSameHullLoadout(short savedHullId, IReadOnlyList<ExpandedPartData> cachedParts)
    {
        if (!TryHullRecord(savedHullId, out var savedHull)) return false;

        short successorId = savedHullId;
        if (BuyableHullOrDefault(savedHullId) is { } buyable) successorId = buyable;
        if (!TryHullRecord(successorId, out var successorHull)) successorHull = savedHull;

        // Budget = GetMoney() + pshipSource->GetValue() (clintlib.h:1880, :1505).
        long budget = MyMoney is { } money ? money + CurrentShipValue : long.MaxValue / 4;
        budget -= HullPrice(successorId);

        ChosenHullId = successorId == CurrentHullId ? null : successorId;
        HullCursor = IndexOfHull(successorId);
        if (EffectiveHull is null && successorId == CurrentHullId)
        {
            // Keep the docked hull's record usable even when the station no
            // longer offers it (the pending ship still carries its real hull).
        }

        var cached = cachedParts
            .Select(p => new CachedLoadoutEntry { PartId = p.PartId, SignedMount = unchecked((sbyte)p.MountId) })
            .OrderBy(e => e.SignedMount)
            .ToList();

        _chosenParts.Clear();

        // Copy the parts mounted on the docked ship (mount >= 0).
        foreach (var source in CurrentParts)
        {
            int mount = unchecked((sbyte)source.MountId);
            if (mount < 0) continue;
            if (!TryPartRecord(source.PartId, out var ppt)) continue;
            if (!successorHull.CanMountPart(ppt, mount)) continue;

            if (BuyablePartOrDefault(source.PartId) is { } buyableId && TryPartRecord(buyableId, out var buyPart))
            {
                BuyPartOnBudget(_chosenParts, successorHull, buyableId, buyPart, source.MountId, ref budget);
            }
            else
            {
                // Re-use the old part when the station no longer sells it
                // (clintlib.h:1528-1555). Native's non-launcher budget test is
                // written `else if (budget >= price) amount = 0` (:1546), which
                // drops affordable parts and keeps unaffordable ones; the
                // surrounding code's unambiguous intent is "skip when the budget
                // cannot cover it" (same defect class as shipIGC.h:1075).
                long price = ppt.Price;
                short amount = source.Amount;
                if (price != 0)
                {
                    if (IsExpendableLauncher(ppt))
                    {
                        if (price * amount > budget) amount = (short)(budget / price);
                        price *= amount;
                    }
                    else if (budget < price) amount = 0;
                }
                if (amount != 0)
                {
                    short clamped = Ship.ClampPartAmount(successorHull, _cat.Core, ppt, amount);
                    if (clamped != 0)
                    {
                        budget -= price;
                        _chosenParts.Add(new ExpandedPartData(source.PartId, clamped, source.MountId,
                            ExpandedPartData.FullyMounted));
                    }
                }
            }
            MarkCachedDuplicated(cached, ppt.PartId, mount);
        }

        // Fill all cargo slots with what was there before. Also fill module slots
        // which were empty (clintlib.h:1586-1622). Cargo starts at -c_maxCargo.
        int cargo = -Ship.CargoCapacity;
        foreach (var cpl in cached)
        {
            if (cpl.Duplicated) continue;
            short? resolvedId = BuyablePartOrDefault(cpl.PartId) ?? ResolveSimilarPart(cpl.PartId);
            if (resolvedId is not { } id || !TryPartRecord(id, out var ppt)) continue;
            if (cpl.SignedMount >= 0
                && !HasMountedEquipment(_chosenParts, ppt.EquipmentType, cpl.SignedMount)
                && successorHull.CanMountPart(ppt, cpl.SignedMount))
            {
                BuyPartOnBudget(_chosenParts, successorHull, id, ppt,
                    unchecked((byte)(sbyte)cpl.SignedMount), ref budget);
            }
            else if (cargo < 0)
            {
                BuyPartOnBudget(_chosenParts, successorHull, id, ppt,
                    unchecked((byte)(sbyte)cargo), ref budget);
                cargo++;
            }
        }

        if (successorId != savedHullId)
            TryToBuyPartsOnBudget(_chosenParts, successorHull, ref budget);

        NormalizeWeaponMounts();
        SlotCursor = 0;
        BlockReason = null;
        RestoredAtOpen = true;
        return true;
    }

    /// <summary>Native <c>clintlib.h:1557-1578</c> duplicate marking of the
    /// cached loadout entry matched by a copied mounted part.</summary>
    private static void MarkCachedDuplicated(List<CachedLoadoutEntry> cached, short partId, int mount)
    {
        bool found = false;
        CachedLoadoutEntry? wrongMount = null;
        for (int i = cached.Count - 1; i >= 0; i--)
        {
            var entry = cached[i];
            if (entry.PartId != partId || entry.Duplicated) continue;
            if (entry.SignedMount == mount)
            {
                entry.Duplicated = true;
                found = true;
                break;
            }
            wrongMount = entry;
        }
        if (!found && wrongMount is not null) wrongMount.Duplicated = true;
    }

    /// <summary>Native <c>GetMountedPart(et, mount) == NULL</c> for positive mounts:
    /// cargo (negative mounts) is never returned.</summary>
    private bool HasMountedEquipment(List<ExpandedPartData> parts, EquipmentType type, int mount)
    {
        foreach (var p in parts)
        {
            int signed = unchecked((sbyte)p.MountId);
            if (signed < 0) continue;
            if (!TryPartRecord(p.PartId, out var have)) continue;
            if (type == EquipmentType.Weapon)
            {
                if (have.EquipmentType == EquipmentType.Weapon && signed == mount) return true;
            }
            else if (have.EquipmentType == type && (mount == 0 || signed == mount))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Native <c>BuyPartOnBudget</c> (<c>clintlib.h:1305-1339</c>) with
    /// the hull's <c>SetAmount</c> clamp (<c>magazineigc.h:107-126</c>,
    /// <c>dispenserigc.h:108-129</c>, <c>packigc.h:102-124</c>). Returns the
    /// mounted amount (0 = nothing mounted).</summary>
    private short BuyPartOnBudget(List<ExpandedPartData> parts, in DataHullTypeIGC hull,
        short partId, in DataPartTypeIGC part, byte wireMount, ref long budget)
    {
        long price = part.Price;
        short amount;
        if (price != 0)
        {
            if (IsExpendableLauncher(part))
            {
                amount = Ship.ClampPartAmount(hull, _cat.Core, part, short.MaxValue);
                if (price * amount > budget) amount = (short)(budget / price);
                price *= amount;
            }
            else
            {
                amount = budget >= price ? (short)0x7fff : (short)0;
            }
        }
        else
        {
            amount = (short)0x7fff;
        }
        if (amount == 0) return 0;
        amount = Ship.ClampPartAmount(hull, _cat.Core, part, amount);
        if (amount == 0) return 0;
        budget -= price;
        parts.Add(new ExpandedPartData(partId, amount, wireMount, ExpandedPartData.FullyMounted));
        return amount;
    }

    /// <summary>Native <c>TryToBuyParts</c> for the upgraded hull's remaining empty
    /// slots (<c>clintlib.h:1341-1381</c>), with the same budget stop on a zero
    /// <c>BuyPartOnBudget</c> result. Unlike BuyDefaultLoadout it never fills
    /// cargo.</summary>
    private void TryToBuyPartsOnBudget(List<ExpandedPartData> parts, in DataHullTypeIGC hull, ref long budget)
    {
        foreach (var rawPartId in hull.PreferredPartsTypes)
        {
            if (rawPartId == -1) break;
            if (BuyablePartOrDefault(rawPartId) is not { } partId || !TryPartRecord(partId, out var part)) continue;
            EquipmentType et = part.EquipmentType;
            int mountMax = et == EquipmentType.Weapon ? hull.MaxWeapons : 1;
            for (int mount = 0; mount < mountMax; mount++)
            {
                if (!HasMountedEquipment(parts, et, mount) && hull.CanMountPart(part, mount))
                {
                    if (BuyPartOnBudget(parts, hull, partId, part, unchecked((byte)(sbyte)mount), ref budget) == 0)
                        break;      // ran out of budget: no more instances of this part
                }
            }
        }
    }

    private short? ResolveSimilarPart(short partId)
    {
        if (BuyablePartOrDefault(partId) is { } buyable) return buyable;
        if (_cat.Core is not { } core) return null;
        short cur = partId;
        for (int guard = 0; guard < 64; guard++)
        {
            short? pred = null;
            foreach (var kv in core.PartTypes.OrderBy(kv => kv.Key))
                if (kv.Value.SuccessorPartId == cur && kv.Key != cur) { pred = kv.Key; break; }
            if (pred is null)
                foreach (var id in core.Launchers.Keys.OrderBy(k => k))
                    if (id != cur && core.TryBuildExpendableLauncher(id, out var lp) && lp.SuccessorPartId == cur) { pred = id; break; }
            if (pred is not { } found) return null;
            if (InCatalog(found)) return found;
            cur = found;
        }
        return null;
    }

    private short? FurthestOfferedPartOrDefault(short rawPartId)
    {
        short? best = null;
        short? cur = rawPartId;
        for (int guard = 0; cur is { } id && id >= 0 && guard < 32768; guard++)
        {
            if (InCatalog(id)) best = id;
            if (!TryCorePart(id, out var part) || part.SuccessorPartId < 0 || part.SuccessorPartId == id) break;
            cur = part.SuccessorPartId;
        }
        return best;
    }

    private bool TryHullRecord(short hullId, out DataHullTypeIGC hull)
    {
        if (_cat.Core?.HullTypes is { } hulls && hulls.TryGetValue(hullId, out hull)) return true;
        foreach (var h in _cat.Hulls)
            if (h.HullId == hullId) { hull = h; return true; }
        hull = default;
        return false;
    }

    private bool TryPartRecord(short partId, out DataPartTypeIGC part)
    {
        if (_cat.Core?.PartTypes is { } pts && pts.TryGetValue(partId, out part)) return true;
        if (_cat.Core is not null && _cat.Core.TryBuildExpendableLauncher(partId, out part)) return true;
        if (LookupPart(partId) is { } offered) { part = offered; return true; }
        part = default;
        return false;
    }

    /// <summary>P996 — walk a saved hull's successor chain to the furthest hull the
    /// docked station actually offers, native <c>pstation-&gt;GetSuccessor(pht)</c>
    /// (<c>stationIGC.h:399-440</c>: <c>pSuccessor = pht</c>, then follow
    /// <c>GetSuccessorHullType()</c> while <c>CanBuy(pNext)</c>). The catalogue's
    /// <see cref="BuyableHulls"/> is already the CanBuy∧!IsObsolete set, so
    /// membership is the CanBuy test. Null when neither the hull nor any successor
    /// is offered.</summary>
    private short? BuyableHullOrDefault(short rawHullId)
    {
        short? best = InHullCatalog(rawHullId) ? rawHullId : null;
        short cur = rawHullId;
        for (int guard = 0; guard < 64; guard++)
        {
            if (!TryCoreHull(cur, out var hull) || hull.SuccessorHullId < 0 || hull.SuccessorHullId == cur) break;
            cur = hull.SuccessorHullId;
            if (InHullCatalog(cur)) best = cur;
        }
        return best;
    }

    /// <summary>P996 — whether the docked station offers this hull (it is in the
    /// already tech-filtered catalogue the shop shows).</summary>
    private bool InHullCatalog(short hullId)
    {
        foreach (var h in _cat.Hulls) if (h.HullId == hullId) return true;
        return false;
    }

    /// <summary>P996 — a hull's core record for successor-chain stepping (the shop's
    /// filtered list cannot link an un-offered hull to its successor).</summary>
    private bool TryCoreHull(short hullId, out DataHullTypeIGC hull)
    {
        if (_cat.Core?.HullTypes is { } hulls && hulls.TryGetValue(hullId, out hull)) return true;
        hull = default;
        return false;
    }

    private long HullPrice(short hullId)
    {
        if (TryCoreHull(hullId, out var hull)) return hull.Price;
        foreach (var h in _cat.Hulls) if (h.HullId == hullId) return h.Price;
        return 0;
    }

    // Native load.cpp:1554-1565,1603-1606 refreshes offers on tech changes while the
    // player stays docked. Keep the pending loadout and navigation intact.
    public void RefreshOffers(ShopCatalog catalog, int? money)
    {
        _cat = catalog;
        _launchers = catalog.Launchers ?? Array.Empty<LauncherOffer>();
        MyMoney = money;
        HullCursor = _hullCursor;
        SlotCursor = _slotCursor;
    }

    public void RefreshMoney(int? money)
    {
        MyMoney = money;
        // P1017 — a "can't afford" line goes away when the money arrives.
        if (_blockedForMoney && BuyShortfall <= 0)
        {
            _blockedForMoney = false;
            BlockReason = null;
        }
    }

    private bool _blockedForMoney;

    private void NormalizeWeaponMounts()
    {
        // P437 — per-equipment-type mounts: weapons keep their (hardpoint) mount
        // ids, every other type occupies mount 0. We preserve the wire/seeded
        // weapon mounts (they ARE hardpoint indices); non-weapons are pinned to 0.
        for (int i = 0; i < _chosenParts.Count; i++)
        {
            var p = _chosenParts[i];
            if (unchecked((sbyte)p.MountId) < 0) continue;   // P1149 — cargo keeps its negative mount
            bool isWeapon = LookupPart(p.PartId) is { } pt && pt.EquipmentType == EquipmentType.Weapon;
            if (!isWeapon) _chosenParts[i] = p with { MountId = 0 };
        }
    }

    /// <summary>
    /// P1012 — native <c>LoadoutImpl::BuyHull</c> (<c>load.cpp:1476-1490</c>), the
    /// one path every hull change takes (hull menu <c>:1894-1898</c>, Next/Previous
    /// <c>:1618-1625</c>). Nothing is carried over from the hull being left:
    /// <c>RefreshLoadout</c> terminates every pending part (<c>:1453-1470</c>) and
    /// <c>ReplaceLoadout(ship, station, hull, moneyLots, customLoadouts[0])</c>
    /// (<c>clintlib.h:1790-1802</c>) rebuilds the ship as
    /// <list type="bullet">
    /// <item>the custom-loadout slot 0 saved for THAT hull, when there is one
    /// (<see cref="ReplaySavedLoadout"/>), else</item>
    /// <item>the hull's default loadout (<c>BuyDefaultLoadout</c>,
    /// <see cref="DefaultLoadoutFor"/>).</item>
    /// </list>
    /// The budget is <c>moneyLots</c>, so the player's wallet never trims the
    /// rebuilt loadout; affordability is judged at Buy/Launch
    /// (<c>load.cpp:1498-1531</c>). The rule has no special case for the hull the
    /// docked ship already has: going A → B → A rebuilds A from slot 0 / the
    /// default, it does not bring back the docked ship's parts or the edits made
    /// before leaving A (those go to <c>m_loadouts</c> via <c>SaveLoadout</c>,
    /// <c>load.cpp:1478</c>, which <c>BuyHull</c> never reads back).
    /// </summary>
    /// <returns>True when the hull changed (native plays <c>mountSound</c>).</returns>
    private bool BuyHull(short hullId, short? chosenHullId)
    {
        if (hullId == EffectiveHullId) return false;     // load.cpp:1623 / :1896
        ChosenHullId = chosenHullId;
        _chosenParts.Clear();
        if (EffectiveHull is { } eff)
        {
            if (_customLoadouts.TryGetValue((eff.HullId, 0), out var saved))
                ReplaySavedLoadout(eff, saved);
            else
                _chosenParts.AddRange(DefaultLoadoutFor(eff));
        }
        NormalizeWeaponMounts();
        SlotCursor = 0;
        return true;
    }

    /// <summary>
    /// P1012 — native <c>ReplaceLoadout</c>'s clone loop for a cached loadout
    /// (<c>clintlib.h:1824-1845</c>). Each saved part is re-resolved against what
    /// the station sells NOW — the buyable successor when the part can be bought,
    /// else the nearest buyable predecessor (<c>GetSimilarPart</c>,
    /// <c>stationIGC.h:453-470</c>), else it is dropped — and is mounted only when
    /// the hull accepts it at the saved mount (<c>pht-&gt;CanMount(ppt, cpl.mount)</c>).
    /// It is bought fresh (<c>BuyPartOnBudget</c>, <c>clintlib.h:1305-1339</c>): a
    /// launcher gets the amount this hull holds, the part is fully mounted.
    /// </summary>
    private void ReplaySavedLoadout(in DataHullTypeIGC hull, IReadOnlyList<ExpandedPartData> saved)
    {
        foreach (var p in saved)
        {
            if (ResolveSavedPart(p.PartId) is not { } partId) continue;
            if (LookupPart(partId) is not { } part) continue;
            int mount = unchecked((sbyte)p.MountId);
            if (!hull.CanMountPart(part, mount)) continue;
            bool occupied = mount < 0
                ? _chosenParts.Any(c => unchecked((sbyte)c.MountId) == mount)
                : _chosenParts.Any(c => c.MountId == p.MountId
                    && LookupPart(c.PartId) is { } have && have.EquipmentType == part.EquipmentType);
            if (occupied) continue;
            short amount = IsExpendableLauncher(part)
                ? DefaultAmmoFor(hull, partId, part)
                : mount < 0 ? Ship.ClampPartAmount(hull, _cat.Core, part, p.Amount) : p.Amount;
            _chosenParts.Add(new ExpandedPartData(partId, amount, p.MountId, ExpandedPartData.FullyMounted));
        }
    }

    /// <summary>P1012 — the part a saved loadout entry buys today (native
    /// <c>clintlib.h:1828-1835</c>): its highest offered successor, else the
    /// nearest offered predecessor (<c>GetSimilarPart</c>). Null = not for sale in
    /// any form.</summary>
    private short? ResolveSavedPart(short savedPartId)
    {
        if (BuyablePartOrDefault(savedPartId) is { } buyable) return buyable;
        if (_cat.Core is not { } core) return null;
        short cur = savedPartId;
        for (int guard = 0; guard < 64; guard++)
        {
            short? pred = null;
            foreach (var kv in core.PartTypes.OrderBy(kv => kv.Key))
                if (kv.Value.SuccessorPartId == cur && kv.Key != cur) { pred = kv.Key; break; }
            if (pred is null)
                foreach (var id in core.Launchers.Keys.OrderBy(k => k))
                    if (id != cur && core.TryBuildExpendableLauncher(id, out var lp) && lp.SuccessorPartId == cur) { pred = id; break; }
            if (pred is not { } found) return null;
            if (InCatalog(found)) return found;
            cur = found;
        }
        return null;
    }

    /// <summary>
    /// P759 — save the current pending loadout as the native custom-loadout slot 0
    /// for the effective hull (<c>SaveCustomLoadout(m_pship, 0)</c>, load.cpp:1521/
    /// 1646; <c>clintlib.h:1425-1428</c>). Idempotent; the next swap to this hull
    /// re-seeds from this list.
    /// </summary>
    public void SaveCustomLoadout()
    {
        SaveCustomLoadoutToSlot(0);
    }

    /// <summary>
    /// P764 — save the pending loadout into custom-loadout slot
    /// <paramref name="slot"/> for the effective hull (native
    /// <c>SaveCustomLoadout(m_pship, num)</c>, load.cpp:2232 +
    /// clintlib.h:1425-1432; <c>MAX_CUSTOM_LOADOUTS = 10</c>, clintlib.h:825).
    /// Native then persists the slot file (<c>SaveCustomLoadoutFile</c>) and
    /// cues only on success — the port's store is in-memory, so a save always
    /// succeeds and Game1 always cues (SIM-0325).
    /// </summary>
    public void SaveCustomLoadoutToSlot(int slot)
    {
        _customLoadouts[(EffectiveHullId, slot)] = new List<ExpandedPartData>(_chosenParts);
    }

    /// <summary>P1149 — native <c>SaveCustomLoadoutFile</c> (<c>clintlib.h:1944-1975</c>):
    /// write the Ctrl+digit slots of this core through the client's profile
    /// storage. A memory-only store (no core configured) reports success.</summary>
    public bool SaveCustomLoadoutFile() => _customStore.SaveCustomLoadoutFile();

    /// <summary>
    /// P764 — restore custom-loadout slot <paramref name="slot"/> as the
    /// pending loadout (native load.cpp:2236-2247:
    /// <c>RefreshLoadout(m_customLoadouts[num], GetBaseHullType())</c> +
    /// <c>UpdateHullType()</c>): the saved part list replaces the pending
    /// loadout wholesale.
    /// <b>P764b</b> — a slot that has never been saved restores the hull's
    /// DEFAULT loadout, not an empty hold: <c>RefreshLoadout</c> terminates
    /// every current part (load.cpp:1453-1466) and then hands the (possibly
    /// empty) cached list to <c>ReplaceLoadout</c>, which buys the hull's
    /// default loadout when there is no cached loadout link for that hull
    /// (clintlib.h:1796-1800 — <c>else BuyDefaultLoadout(...)</c>). Only a
    /// slot the player actually saved EMPTY restores empty. Game1 cues
    /// <c>mountSound</c> unconditionally afterwards (load.cpp:2247, SIM-0326).
    /// </summary>
    public void RestoreCustomLoadout(int slot)
    {
        _chosenParts.Clear();
        if (EffectiveHull is { } eff)
        {
            if (_customLoadouts.TryGetValue((eff.HullId, slot), out var saved))
                ReplaySavedLoadout(eff, saved);   // P1012 — the same clone loop a hull change uses
            else                                  // P764b — no cached loadout for the hull → the default (clintlib.h:1796-1800)
                _chosenParts.AddRange(DefaultLoadoutFor(eff));
        }
        NormalizeWeaponMounts();
        BlockReason = null;
    }

    /// <summary>
    /// P759 — the native <c>OnButtonDefault</c> action (<c>load.cpp:1639-1648</c>):
    /// replace the pending loadout with the hull's native default
    /// (<c>BuyDefaultLoadout</c>, clintlib.h:2110-2160) and save it back to the
    /// custom-loadout slot 0 (<c>SaveCustomLoadout(m_pship, 0)</c>).
    /// </summary>
    public void ApplyDefaultLoadout()
    {
        if (EffectiveHull is not { } eff) return;
        _chosenParts.Clear();
        foreach (var p in DefaultLoadoutFor(eff))
            _chosenParts.Add(p);
        NormalizeWeaponMounts();
        SaveCustomLoadout();
        BlockReason = null;
    }

    /// <summary>CH1 — the parts the hull comes with: what the original's screen calls "factory spec" (load.cpp:521-533, :1455-1457).</summary>
    internal IReadOnlyList<ExpandedPartData> FactoryParts => EffectiveHull is { } hull ? [.. DefaultLoadoutFor(hull)] : [];

    /// <summary>
    /// P1010 — the Loadout V2 "Revert" action: drop every pending edit and go
    /// back to the docked ship's real loadout. This is the state the shop opens
    /// in (<see cref="CurrentParts"/> seeded verbatim, the P394/P519 Bug-3 dock
    /// sync) with no hull swap pending, i.e. the native end state of
    /// <c>RestoreLoadout</c> for the ship's OWN cached loadout
    /// (<c>clintlib.h:1824-1844</c> clones exactly the parts the hull can mount
    /// from the cached list, and <c>BuyLoadout(pship, false)</c> re-sends it at
    /// <c>:1883</c>). No new rule: it is the constructor's seeding applied again
    /// after edits.
    /// </summary>
    public void RevertToCurrentLoadout()
    {
        ChosenHullId = null;
        _chosenParts.Clear();
        foreach (var p in CurrentParts)
            _chosenParts.Add(p);
        foreach (var p in CurrentCargo)
            _chosenParts.Add(p);
        NormalizeWeaponMounts();
        HullCursor = IndexOfHull(EffectiveHullId);
        SwitchTab(Tab);          // keep the page consistent with the active tab
        BlockReason = null;
    }

    /// <summary>P1010 — a part's core record as the shop knows it (the filtered
    /// catalogue plus the real launcher table), or null when the station does not
    /// offer it. The Loadout V2 rows/totals resolve part names and types through
    /// this, never through a second catalogue copy.</summary>
    public DataPartTypeIGC? PartById(short partId) => LookupPart(partId);

    /// <summary>P571 — the hull's NATIVE default loadout as a pending part list:
    /// walk <see cref="DataHullTypeIGC.PreferredPartsTypes"/> in order and mount
    /// each part that fits (native <c>TryToBuyParts</c>, clintlib.h:1341-1368:
    /// <c>if (GetMountedPart(et,i)==NULL) &amp;&amp; pht-&gt;CanMount(ppt,i)</c> —
    /// a weapon is mounted into EVERY empty hardpoint that accepts it
    /// (<c>iMountMax = GetMaxWeapons()</c>), every other equipment type into its
    /// single socket (<c>iMountMax = 1</c>)). Preferred parts that don't mount on
    /// the hull (P555 masks — e.g. the gunship's Prox Mine) are skipped, exactly
    /// as native's <c>CanMount</c> does.</summary>
    private List<ExpandedPartData> DefaultLoadoutFor(in DataHullTypeIGC hull)
    {
        var list = DefaultMountedLoadoutFor(hull);
        // P1149 — BuyDefaultLoadout's cargo section (clintlib.h:2143-2296).
        AddDefaultCargo(hull, list);
        return list;
    }

    private List<ExpandedPartData> DefaultMountedLoadoutFor(in DataHullTypeIGC hull)
    {
        var list = new List<ExpandedPartData>();
        var taken = new HashSet<(EquipmentType, int)>();
        foreach (var rawPartId in hull.PreferredPartsTypes)
        {
            if (rawPartId == -1) break;
            // Resolve the preferred part to the actual part the shop would mount:
            // the raw preferred part when the shop offers it (the task's expected
            // defaults — Sm Shield 1 / PW Gat Gun 1 / MRM Seeker 1 / Counter 1),
            // else its highest OFFERED successor (native TryToBuyParts →
            // pstation->GetSuccessor(ppt), clintlib.h:1357 + stationIGC.h:399-435:
            // a preferred part the station has out-teched is upgraded to the
            // buyable successor). Without this, the allTech/testUnlock debug maps
            // cull every entry-tier preferred part as obsolete and the default is
            // spuriously EMPTY.
            if (BuyablePartOrDefault(rawPartId) is not { } partId) continue;
            if (LookupPart(partId) is not { } part) continue;
            if (!hull.CanMountPart(part)) continue;
            if (part.EquipmentType == EquipmentType.Weapon)
            {
                for (int m = 0; m < hull.Hardpoints.Length; m++)
                {
                    if ((part.PartMask & ~hull.Hardpoints[m].PartMask) != 0) continue;
                    if (!taken.Add((EquipmentType.Weapon, m))) continue;
                    list.Add(new ExpandedPartData(partId, DefaultAmmoFor(hull, partId, part), (byte)m, ExpandedPartData.FullyMounted));
                }
            }
            else
            {
                if (!taken.Add((part.EquipmentType, 0))) continue;
                list.Add(new ExpandedPartData(partId, DefaultAmmoFor(hull, partId, part), 0, ExpandedPartData.FullyMounted));
            }
        }
        return list;
    }

    /// <summary>P1149 — native BuyDefaultLoadout's cargo section
    /// (<c>clintlib.h:2143-2296</c>), in native order: nanite (successor of part
    /// 91 when hull mount 0 accepts it), ammo pack when an ammo weapon is mounted
    /// (two packs when <c>GetMaxWeapons() &gt; 2</c>), fuel pack when an
    /// afterburner is mounted (second on combat ships), dispenser item for
    /// combat ships, prox/plasma for scout-like hulls (<c>!combatShip</c>:
    /// light armour, scanner &gt;= 2200), then spare missiles / dispenser / fuel
    /// / ammo / chaff over the remaining slots. Every station check is the
    /// catalogue's offer list (native <c>CanBuy</c>), and amounts are the native
    /// <c>SetAmount</c> clamps for the hull.</summary>
    private void AddDefaultCargo(DataHullTypeIGC hull, List<ExpandedPartData> list)
    {
        bool HasMounted(EquipmentType et, int mount) => MountedPartAt(list, et, mount) is not null;

        short? pptFuel = null;
        if (HasMounted(EquipmentType.Afterburner, 0) && CorePackId(1) is { } fuelId && InCatalog(fuelId))
            pptFuel = fuelId;

        bool carryAmmo = false;
        for (int i = 0; i < hull.MaxWeapons; i++)
        {
            if (MountedPartAt(list, EquipmentType.Weapon, i) is { } weapon
                && weapon.Type is DataPartTypeIGC.Weapon wp && wp.CAmmoPerShot > 0)
            {
                carryAmmo = true;
                break;
            }
        }
        short? pptAmmo = carryAmmo && CorePackId(0) is { } ammoId && InCatalog(ammoId) ? ammoId : null;

        short? pptMissile = MountedPartAt(list, EquipmentType.Magazine, 0) is { } magazine
            && InCatalog(magazine.PartId) ? magazine.PartId : null;

        short? pptDispenser = null;
        if (MountedPartAt(list, EquipmentType.Dispenser, 0) is { } dispenser
            && dispenser.PartMask != 2 && InCatalog(dispenser.PartId))
            pptDispenser = dispenser.PartId;

        short? nanId = FurthestOfferedPartOrDefault(91);
        if (nanId is { } nid)
        {
            if (!TryPartRecord(nid, out var nanPart) || !hull.CanMountPart(nanPart, 0) || !InCatalog(nid))
                nanId = null;
        }

        bool combatShip = !(hull.DefenseType == 1 && hull.ScannerRange >= 2200.0f);

        int cargo = -Ship.CargoCapacity;
        void BuyCargo(short partId)
        {
            if (cargo >= 0) return;
            if (!TryPartRecord(partId, out var part)) { cargo++; return; }
            short amount = Ship.ClampPartAmount(hull, _cat.Core, part, short.MaxValue);
            if (amount != 0)
                list.Add(new ExpandedPartData(partId, amount, unchecked((byte)(sbyte)cargo), ExpandedPartData.FullyMounted));
            cargo++;
        }

        // Buy nan (a hull whose mount 0 accepts the nanite weapon mask).
        if (nanId is { } nan && cargo < 0) BuyCargo(nan);
        // Buy ammo.
        if (pptAmmo is { } ammo && cargo < 0)
        {
            BuyCargo(ammo);
            if (hull.MaxWeapons > 2 && cargo < 0) BuyCargo(ammo);
        }
        // Buy fuel (second pack on combat ships).
        if (pptFuel is { } fuel && cargo < 0) BuyCargo(fuel);
        if (pptFuel is { } fuel2 && cargo < 0 && combatShip) BuyCargo(fuel2);
        // One dispenser item for combat ships.
        if (combatShip && pptDispenser is { } disp && cargo < 0) BuyCargo(disp);
        // Non-combat scout-like hulls: extra ammo for missile-less scouts, then
        // prox (twice for the GT scout's extra range: cargo < -2 after the first)
        // or the Technoflux plasma generator (twice).
        if (!combatShip)
        {
            if (pptMissile is null && pptAmmo is { } extraAmmo && cargo < 0) BuyCargo(extraAmmo);
            short? proxId = FurthestOfferedPartOrDefault(59);
            if (proxId is { } pid && TryPartRecord(pid, out var proxPart) && InCatalog(pid)
                && hull.CanMountPart(proxPart, 0))
            {
                if (cargo < 0) BuyCargo(pid);
                if (cargo < -2) BuyCargo(pid);
            }
            else
            {
                short? plasId = FurthestOfferedPartOrDefault(65);
                if (plasId is { } plid && TryPartRecord(plid, out var plasPart) && InCatalog(plid)
                    && hull.CanMountPart(plasPart, 0))
                {
                    if (cargo < 0) BuyCargo(plid);
                    if (cargo < 0) BuyCargo(plid);
                }
            }
        }

        // Fill up any remaining slots.
        bool bBuyFuel = true;
        while (cargo < 0)
        {
            if (pptMissile is { } missile) BuyCargo(missile);
            else if (pptDispenser is { } dispenserId) BuyCargo(dispenserId);
            else if (pptFuel is { } fuelId2 && bBuyFuel)
            {
                BuyCargo(fuelId2);
                bBuyFuel = pptAmmo is null;
            }
            else if (pptAmmo is { } ammoId2) BuyCargo(ammoId2);
            else
            {
                // Nothing else needed: an extra counter for an empty transport /
                // EW bomber, then stop (remaining slots stay empty).
                if (MountedPartAt(list, EquipmentType.ChaffLauncher, 0) is { } chaff
                    && InCatalog(chaff.PartId))
                    BuyCargo(chaff.PartId);
                break;
            }
        }
    }

    private DataPartTypeIGC? MountedPartAt(List<ExpandedPartData> list, EquipmentType type, int mount)
    {
        foreach (var p in list)
        {
            int signed = unchecked((sbyte)p.MountId);
            if (signed < 0) continue;
            if (!TryPartRecord(p.PartId, out var part) || part.EquipmentType != type) continue;
            if (type == EquipmentType.Weapon ? signed == mount : signed == 0) return part;
        }
        return null;
    }

    private short? CorePackId(byte packType)
    {
        if (_cat.Core?.PartTypes is { } parts)
            foreach (var kv in parts.OrderBy(kv => kv.Key))
                if (kv.Value.Type is DataPartTypeIGC.Pack pack && pack.PackType == packType)
                    return kv.Key;
        foreach (var p in _cat.Parts)
            if (p.Type is DataPartTypeIGC.Pack pack && pack.PackType == packType)
                return p.PartId;
        return null;
    }

    /// <summary>P571 — resolve a preferred part id to the part the shop would
    /// mount for the default loadout: the raw preferred part when the station's
    /// (filtered) catalogue offers it, else the highest part in its successor
    /// chain that IS offered (native <c>pstation-&gt;GetSuccessor</c> walked to the
    /// highest buyable successor, stationIGC.h:399-435). Returns null when
    /// neither the preferred part nor any successor is offered.</summary>
    private short? BuyablePartOrDefault(short rawPartId)
    {
        if (InCatalog(rawPartId)) return rawPartId;
        short? best = null;
        short? cur = rawPartId;
        int guard = 0;
        while (cur is { } id && id >= 0 && ++guard <= 32768)
        {
            if (InCatalog(id)) best = id;
            if (!TryCorePart(id, out var part) || part.SuccessorPartId < 0 || part.SuccessorPartId == id) break;
            cur = part.SuccessorPartId;
        }
        return best;
    }

    /// <summary>Whether a part id is present in the shop's (filtered) catalogue —
    /// the station actually offers it (native's <c>CanBuy</c> for the shop view).</summary>
    private bool InCatalog(short partId)
    {
        foreach (var p in _cat.Parts) if (p.PartId == partId) return true;
        foreach (var l in _launchers) if (l.Part.PartId == partId) return true;
        return false;
    }

    /// <summary>Look up a part's core record (parts OR expendable launcher tables)
    /// for successor-chain stepping — the same dual-table resolve the core's
    /// <see cref="Allegiance.Core.Model.SuccessorUpgrade"/> uses.</summary>
    private bool TryCorePart(short id, out DataPartTypeIGC part)
    {
        if (_cat.Core?.PartTypes is { } pts && pts.TryGetValue(id, out part)) return true;
        part = default;
        return _cat.Core is not null && _cat.Core.TryBuildExpendableLauncher(id, out part);
    }

    /// <summary>P571/P1012 — the amount a freshly bought part carries. A launcher
    /// gets what the HULL holds — native <c>IlauncherTypeIGC::GetAmount(pship)</c>,
    /// <c>launchertypeigc.h:130-142</c>: hull capacity for the equipment type /
    /// expendable size, minimum 1 — which is why the same missile rack carries a
    /// different count (and costs a different amount) on a different hull. Without
    /// the parsed core the launcher's own stock amount stands in. Everything else
    /// gets the standard toggle amount (<see cref="DefaultAmount"/>).</summary>
    private short DefaultAmmoFor(in DataHullTypeIGC hull, short partId, in DataPartTypeIGC part)
    {
        if (IsExpendableLauncher(part) && _cat.Core is { } core)
            return Ship.ClampPartAmount(hull, core, part, short.MaxValue);
        if (_launchers is { } ls)
            foreach (var l in ls)
                if (l.Part.PartId == partId) return l.Ammo;
        return DefaultAmount(part);
    }

    private int IndexOfHull(short hullId)
    {
        for (int i = 0; i < BuyableHulls.Count; i++)
            if (BuyableHulls[i].HullId == hullId) return i;
        return 0;
    }

    private bool IsPartChosen(short partId)
    {
        foreach (var p in _chosenParts)
            if (p.PartId == partId) return true;
        return false;
    }

    private DataPartTypeIGC? LookupPart(short partId)
    {
        foreach (var p in _cat.Parts)
            if (p.PartId == partId) return p;
        foreach (var l in _launchers)
            if (l.Part.PartId == partId) return l.Part;
        return null;
    }

    /// <summary>P519 — whether <paramref name="part"/> fits <paramref name="slot"/>
    /// of <paramref name="hull"/>: equipment-type equality + mountability at that
    /// specific mount (a weapon must fit the hardpoint's part mask; an equipment
    /// part must fit the hull's <c>PmEquipment[type]</c> socket).</summary>
    private static bool PartFitsSlot(in DataHullTypeIGC hull, SlotDef slot, in DataPartTypeIGC part)
    {
        if (part.EquipmentType != slot.Type) return false;
        if (slot.IsWeapon)
        {
            if (slot.Mount >= hull.Hardpoints.Length) return false;
            return (part.PartMask & ~hull.Hardpoints[slot.Mount].PartMask) == 0;
        }
        int idx = (int)slot.Type;
        if (idx >= hull.PmEquipment.Length || hull.PmEquipment[idx] == 0) return false;
        return (part.PartMask & ~hull.PmEquipment[idx]) == 0;
    }

    /// <summary>A sensible stock amount for a newly toggled part (weapons get a
    /// real ammo reserve; one-off mounts get 1). Launchers carry their real ammo
    /// (from <see cref="LauncherOffer.Ammo"/>).</summary>
    public static short DefaultAmount(in DataPartTypeIGC part) =>
        part.EquipmentType == EquipmentType.Weapon ? (short)20 : (short)1;
}

/// <summary>P519 — one part offered in an open slot: the real part plus the ammo
/// to grant when it's mounted (the launcher's real reserve when <see cref="IsLauncher"/>).</summary>
public readonly record struct SlotPartOffer(DataPartTypeIGC Part, short Amount, bool IsLauncher);

/// <summary>
/// P1012 — the client's custom-loadout slots (native <c>m_customLoadouts</c>,
/// <c>clintlib.h:826</c>: <c>MAX_CUSTOM_LOADOUTS</c> lists, each holding one saved
/// loadout per hull). Slot 0 is the one a hull change rebuilds from and the one
/// Buy / Default write (<c>load.cpp:1481</c>, <c>:1524-1527</c>, <c>:1643</c>).
/// Native keeps the slots for the life of the client and on disk; the port keeps
/// them for the life of the client process — one instance is shared by every
/// <see cref="ShopModel"/> the session opens.
/// </summary>
public sealed class ShopCustomLoadouts
{
    internal Dictionary<(short HullId, int Slot), List<ExpandedPartData>> Slots { get; } = new();

    private string? _coreName;
    private IProfileStorage? _storage;
    private string? _directory;

    /// <summary>Whether a loadout was saved for this hull in this slot.</summary>
    public bool Has(short hullId, int slot) => Slots.ContainsKey((hullId, slot));

    /// <summary>P1149 — the extensionless core name whose file this store holds,
    /// or null for an in-memory-only store.</summary>
    public string? CoreName => _coreName;

    /// <summary>The native file name pattern, per core (<c>loadouts_&lt;IGCStaticFile&gt;</c>,
    /// clintlib.h:1908-1909,1956-1957), as JSON in this port.</summary>
    public string FileName => _coreName is null ? "" : $"loadouts_{_coreName}.json";

    /// <summary>P1149 — memory-only store (the pre-persistence behaviour used by
    /// tests and models that are not a player profile).</summary>
    public ShopCustomLoadouts() { }

    /// <summary>P1149 — a store bound to one core's slot file: loads it at once,
    /// dropping hulls/parts the core no longer has (native ImportCachedLoadout,
    /// clintlib.h:2035-2107).</summary>
    public ShopCustomLoadouts(string coreName, ShopCatalog? catalog = null,
        IProfileStorage? storage = null, string? directory = null)
    {
        LoadCore(coreName, catalog, storage, directory);
    }

    /// <summary>P1149 — load the core's slot file (<c>LoadCustomLoadoutFile</c>,
    /// clintlib.h:1901-1941). One file per core; switching cores clears the old
    /// slots and reads the new file. A missing or corrupt file leaves an empty
    /// store and never throws, and no other profile file is touched.</summary>
    public bool LoadCore(string coreName, ShopCatalog? catalog = null,
        IProfileStorage? storage = null, string? directory = null)
    {
        string normalized = NormalizeCoreName(coreName);
        if (normalized.Length == 0) return false;
        storage ??= ProfileStorage.Default;
        if (_coreName == normalized && _storage == storage && _directory == directory) return true;

        _coreName = normalized;
        _storage = storage;
        _directory = directory;
        Slots.Clear();
        return LoadFile(catalog);
    }

    private static string NormalizeCoreName(string coreName)
    {
        if (string.IsNullOrWhiteSpace(coreName)) return "";
        string name = Path.GetFileName(coreName.Trim());
        if (name.EndsWith(".igc", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name;
    }

    private string FilePath() =>
        Path.Combine(_directory ?? IntroPreferences.DirectoryPath, FileName);

    private bool LoadFile(ShopCatalog? catalog)
    {
        if (_storage is not { } storage) return false;
        try
        {
            string path = FilePath();
            if (!storage.Exists(path)) return true;
            string text = storage.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text)) return true;
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            if (doc.RootElement.TryGetProperty("core", out var coreProp)
                && coreProp.ValueKind == JsonValueKind.String
                && !string.Equals(coreProp.GetString(), _coreName, StringComparison.OrdinalIgnoreCase))
                return false;   // another core's payload: never mix slots
            if (!doc.RootElement.TryGetProperty("entries", out var entries)
                || entries.ValueKind != JsonValueKind.Array)
                return false;

            static bool HullKnown(ShopCatalog? cat, short id)
            {
                if (cat is null) return true;
                if (cat.Core is { } core) return core.HullTypes.ContainsKey(id);
                return cat.Hulls.Any(h => h.HullId == id);
            }
            static bool PartKnown(ShopCatalog? cat, short id)
            {
                if (cat is null) return true;
                if (cat.Core is { } core) return core.PartTypes.ContainsKey(id) || core.Launchers.ContainsKey(id);
                return cat.Parts.Any(p => p.PartId == id)
                    || (cat.Launchers?.Any(l => l.Part.PartId == id) ?? false);
            }

            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                if (!entry.TryGetProperty("slot", out var slotProp) || !slotProp.TryGetInt32(out int slot)) continue;
                if (slot < 0 || slot >= 10) continue;
                if (!entry.TryGetProperty("hullId", out var hullProp) || !hullProp.TryGetInt32(out int hullValue)) continue;
                if (hullValue < short.MinValue || hullValue > short.MaxValue) continue;
                short hullId = (short)hullValue;
                if (!HullKnown(catalog, hullId)) continue;
                if (!entry.TryGetProperty("parts", out var partsProp) || partsProp.ValueKind != JsonValueKind.Array) continue;

                var parts = new List<ExpandedPartData>();
                foreach (var part in partsProp.EnumerateArray())
                {
                    if (part.ValueKind != JsonValueKind.Object) continue;
                    if (!part.TryGetProperty("partId", out var partProp) || !partProp.TryGetInt32(out int partValue)) continue;
                    if (partValue < short.MinValue || partValue > short.MaxValue) continue;
                    short partId = (short)partValue;
                    if (!PartKnown(catalog, partId)) continue;
                    if (!part.TryGetProperty("amount", out var amountProp) || !amountProp.TryGetInt32(out int amountValue)) continue;
                    if (amountValue < 0 || amountValue > short.MaxValue) continue;
                    if (!part.TryGetProperty("mount", out var mountProp) || !mountProp.TryGetInt32(out int mount)) continue;
                    if (mount < sbyte.MinValue || mount > sbyte.MaxValue) continue;
                    if (mount >= -5 && mount < 0 && parts.Any(p => unchecked((sbyte)p.MountId) == mount)) continue;
                    int fraction = ExpandedPartData.FullyMounted;
                    if (part.TryGetProperty("fractionMounted", out var fracProp)
                        && fracProp.TryGetInt32(out int fracValue))
                        fraction = Math.Clamp(fracValue, 0, 255);
                    parts.Add(new ExpandedPartData(partId, (short)amountValue,
                        unchecked((byte)(sbyte)mount), unchecked((byte)fraction)));
                }
                Slots[(hullId, slot)] = parts;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or InvalidDataException or ArgumentException or FormatException)
        {
            Slots.Clear();
            return false;
        }
    }

    /// <summary>P1149 — native <c>SaveCustomLoadoutFile</c> (<c>clintlib.h:1944-1975</c>):
    /// serialize every slot to the core's file atomically. A memory-only store
    /// returns true (the in-memory save succeeded); storage failures return false
    /// without throwing.</summary>
    public bool SaveCustomLoadoutFile()
    {
        if (_storage is not { } storage || _coreName is null) return true;
        try
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", 1);
                writer.WriteString("core", _coreName);
                writer.WriteStartArray("entries");
                foreach (var kv in Slots.OrderBy(kv => kv.Key.Slot).ThenBy(kv => kv.Key.HullId))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("slot", kv.Key.Slot);
                    writer.WriteNumber("hullId", kv.Key.HullId);
                    writer.WriteStartArray("parts");
                    foreach (var part in kv.Value)
                    {
                        writer.WriteStartObject();
                        writer.WriteNumber("partId", part.PartId);
                        writer.WriteNumber("amount", part.Amount);
                        writer.WriteNumber("mount", (sbyte)part.MountId);
                        writer.WriteNumber("fractionMounted", part.FractionMounted);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            string json = Encoding.UTF8.GetString(stream.ToArray());
            string path = FilePath();
            storage.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            storage.WriteAllText(path + ".tmp", json);
            storage.Move(path + ".tmp", path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or ArgumentException)
        {
            return false;
        }
    }
}
