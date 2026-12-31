using System.Net.Http;
using System.Net.Http.Json;
using System.Linq;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.QuickChat;
using Allegiance.ClientCore.MonoGame.Capture;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
using XnaModel = Microsoft.Xna.Framework.Graphics.Model;
using NumericsVec2 = System.Numerics.Vector2;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// The panes slice of <see cref="Game1"/> (P384 stage-6 split from <c>Game1.cs</c>).
/// Partial class — shares the <c>Game1</c> type, so private field/method access
/// across the split files is unaffected.
/// </summary>
public sealed partial class Game1
{
    /// <summary>P757 — a refused teleport (BOARD_NACK) ends the pending
    /// intentional action exactly like native's lockdown release
    /// (<c>EndLockDown</c>, appmsg.cpp:1903-1905, feeding
    /// <c>TeleportPane::OnBoardFailed</c>, teleportpane.cpp:276-294): clear the
    /// launch latch so the teleport pane/shop stay usable and the player can
    /// reselect and retry. Production seam extracted from
    /// <see cref="HandleDockedScreen"/> so the recovery is provable headlessly
    /// (the P748 <c>HandleHangarQuitInput</c> discipline).</summary>
    private void ReleaseTeleportOnBoardRefusal()
    {
        if (_launchSent && _session.World.BoardFailureRevision != _teleportBoardFailure)
        {
            _teleportBoardFailure = _session.World.BoardFailureRevision;
            _launchSent = false;
            Console.WriteLine("[monogame] teleport: board refused - pane released for reselection");
        }
        // A station teleport keeps the ship docked (just at another station), so
        // the fresh-dock path that normally clears the latch never runs: before
        // this, a station-to-station teleport left launch/undock/shop/teleport
        // dead until restart (Domingo 2026-11-09, "could not undock"). Native
        // ends the lockdown on every TELEPORT_ACK (appmsg.cpp:1856-1866).
        if (_launchSent && _session.World.TeleportAckRevision != _teleportAckSeen)
        {
            _teleportAckSeen = _session.World.TeleportAckRevision;
            _launchSent = false;
            Console.WriteLine("[monogame] teleport: ack received - hangar released");
        }
    }

    /// <summary>
    /// P268 — the docked/hangar loadout screen. Returns true (meaning "consume
    /// this frame: show the hangar, no flight input") while the local ship is
    /// docked (its <see cref="State.ShipEntity.StationId"/> is latched non-NA by
    /// the real DockedNotify / SHIP_STATUS wire traffic). Behaviour:
    ///   UP/DOWN     move the shop cursor (hulls then parts);
    ///   SPACE       select — pick the hull, or toggle a part in/out of the loadout;
    ///   L           LAUNCH — send a real BUY_LOADOUT(fLaunch=true) with the chosen
    ///               hull + toggled parts (HangarScreen::OnButtonLaunch →
    ///               BuyLoadout(ship,true), hangarscreen.cpp:145-160);
    ///   U           UNDOCK without buying — send the plain FM_C_DOCKED(NA).
    /// P519 — there is NO auto-launch fallback: the player launches only on
    /// their own action (L / pad Y / touch Launch), matching native docked
    /// players who stay docked until they launch.
    /// The hangar exits itself once the server undocks (StationId reverts to NA).
    /// </summary>
    private bool TrainingAllowsHangar => _trainingSession is not { } training
        || (training.AllowHangar && _trainingMissionId != 5);

    /// <summary>The shop for one docked ship: the hangar's, and quick play's default
    /// purchase before any hangar is shown (MA007).</summary>
    private Rendering.ShopModel BuildDockedShop(ClientWorld world, ShipEntity mySe, out ShopCatalog offerCat)
    {
        // P284 — gate the offered hulls/parts by the docked station's
        // tech and the side's researched developments: an item shows iff
        // TtbmRequired ⊆ (stationLocal | mySideDev), the exact P283
        // containment. The docked station resolves through the world's
        // station table → its StationTypeIGC (TtbmLocal); the side's
        // live DevelopmentTechs comes from the wire (CREATE_BUCKETS at
        // join, SIDE_TECH_CHANGE on research). If either can't be
        // resolved, FilteredFor degrades to the full catalogue.
        offerCat = _shopCatalog ?? Rendering.ShopCatalog.Empty;
        if (_shopCatalog is { StationTypes: not null } scat
            && world.Stations.TryGetValue(mySe.StationId, out var dockStation)
            && scat.StationTypes.TryGetValue(dockStation.StationTypeId, out var stype))
        {
            // P468 fail-closed: route BOTH terms through FilteredFor even
            // when the side's dev mask is unknown — FilteredFor then
            // offers ONLY no-tech items, never the full catalogue. (The
            // old path left offerCat as the unfiltered _shopCatalog
            // whenever the mask was unknown, silently offering every
            // item the player hadn't researched or couldn't afford.)
            offerCat = _shopCatalog.FilteredFor(stype.TtbmLocal, world.DevelopmentTechsFor(world.MySideId ?? -1));
        }
        // P1149 — native LoadCustomLoadoutFile reads this core's custom
        // loadout slots at mission entry (clintlib.h:1901-1941, appmsg.cpp:3043).
        string coreName = world.Mission?.StaticCoreFile ?? "";
        if (string.IsNullOrWhiteSpace(coreName))
            coreName = System.IO.Path.GetFileNameWithoutExtension(ShopCatalog.CoreFileName);
        _shopCustomLoadouts.LoadCore(coreName, _shopCatalog ?? offerCat,
            Allegiance.ClientCore.MonoGame.Platform.ProfileStorage.Default);
        return new Rendering.ShopModel(
            offerCat,
            mySe.HullId,
            mySe.Loadout ?? Array.Empty<ExpandedPartData>(),
            world.MyMoney,
            _shopCustomLoadouts,
            mySe.Cargo,
            // P1017 — value the docked ship as the server will refund it.
            // Local training has no wallet and no free-hardware rule.
            currentHullPaid: _embeddedHost is not null || world.OwnHardware.HullPaid(mySe.HullId),
            currentFreeParts: _embeddedHost is not null ? null : world.OwnHardware.FreeParts.ToArray());
    }

    private bool HandleDockedScreen(KeyboardState ks, bool composing)
    {
        // Observe held devices even on the early hangar/command/flight exits.
        // A V2 picker or old hit rectangles must not survive leaving its screen.
        if (_loadoutV2InputState is not null && !LoadoutV2Shown)
            UpdateLoadoutV2Input(ks, GamePadNavNow(), composing, null);
        if (!TrainingAllowsHangar) return false;
        var world = _session.World;
        short me = world.MyShipId ?? -1;
        bool myDocked = world.Ships.TryGetValue(me, out _) && world.Ships[me].StationId != -1;

        if (myDocked)
        {
            var mySe = world.Ships[me]; // non-null (myDocked guaranteed membership)

            // P799 — GHOST VIEW MODE (trekigc.cpp:2832-2857, WinTrek.cpp:2332):
            // a docked ghost lands in COMMAND VIEW, never the hangar — native
            // SetViewMode(IsGhost ? vmCommand : vmHangar) on dock/spawn, and the
            // back button never returns a ghost to the hangar (console.cpp:1128,
            // `if (!IsGhost()) SetViewMode(... vmHangar)`). Ghosts cannot buy or
            // launch (FedSrv.CPP:6156,7048), so the shop is meaningless for
            // them; the command view is where native leaves them. The ghost
            // test is exactly the native client's: mission deaths > iLives
            // (shipIGC.h:2465-2469) — unlimited lives never ghosts.
            bool ownGhost = world.OwnIsGhost;
            if (ownGhost)
            {
                if (_dockedActive)
                {
                    // Defensive: a ghost must never sit in the hangar UI (native
                    // never opens vmHangar for one). Tear down the docked panes
                    // exactly like the undock path below.
                    _dockedActive = false;
                    _hangarLaunch.Cancel();
                    _shopModel = null;
                    _teleportModel = null;
                    _teleportActive = false;
                }
                if (_cameraMode != CameraMode.Command)
                {
                    _cameraMode = CameraMode.Command;
                    Console.WriteLine("[monogame] ghost docked: command view, not hangar (trekigc.cpp:2832-2857)");
                    // P571's dock teardown applies to the ghost's dock too: the eject
                    // pod autopilot must not survive the respawn dock.
                    if (!EjectAutopilotStaysEngaged(myDocked))
                        DisengageAutopilot(AutopilotDisengageReason.Docked);
                }
                return false;   // command view processes the frame (same contract as the docked T-command-view path below)
            }
            // P499 — read the pad once per docked frame so the shop/teleport/
            // invest panes can accept DPAD+face-button navigation alongside the
            // keyboard (all-false on desktop without a connected pad).
            var nav = GamePadNavNow();
            // Enter the hangar once per dock: build a fresh shop model from the
            // current ship + catalogue (never mutate the current ship itself).
            if (!_dockedActive)
            {
                _dockedActive = true;
                // P945 — native docks into the HANGAR screen (vmHangar,
                // WinTrek.cpp:6565/9381 → CreateHangarScreen at :6706); the
                // loadout screen is one click away (hangar.mdl's Loadout pane,
                // OnButtonLoadout → SetViewMode(vmLoadout), hangarscreen.cpp:186-190).
                // Pre-P945 the port opened the loadout view here, which is why the
                // native hangar art was never the first docked screen.
                _hangarOnly = true;
                // P571 — entering the docked hangar tears down the P540 eject/pod
                // autopilot (and any autopilot goto/target), so a freshly launched
                // hull never resumes steering to the garrison after death. Native
                // enters the docked ship state (DockWithStationEvent →
                // c_ssDocked, trekigc.cpp:4146) and leaves the flight interface —
                // incl. the eject goto + autopilot (appmsg.cpp:235) — behind; the
                // pod autopilot lives only while actually in the pod (P540), i.e.
                // only while NOT docked.
                if (!EjectAutopilotStaysEngaged(myDocked))
                    DisengageAutopilot(AutopilotDisengageReason.Docked);
                _launchSent = false;
                _shopModel = BuildDockedShop(world, mySe, out var offerCat);
                BuyFlow.Attach(world.OwnHardware);
                // P996 — BERTHED IN A LIFEPOD: the ship's current hull is the pod,
                // which the station does not offer, so without this the hangar
                // shows/launches the pod (the P996 loop: BUY_LOADOUT(pod hull,
                // fLaunch) → launch → instant stale-oxygen death). Native restores
                // the player's last loadout instead: the LOADOUT_CHANGE handler's
                // `pod hull && GetStation()` branch calls RestoreLoadout(station)
                // (appmsg.cpp:2022-2023 → clintlib.h:1876-1886), which replays the
                // head of the cached loadout list. Same model, same rule.
                // (The restore itself runs every docked frame below: the dock can
                // open the hangar before the death's lifepod hull/station reach the
                // world, so a once-at-dock check missed it and the pod was shown.)
                // P755 — the loadout menu's own-deploy cues: part chosen / slot
                // emptied → mountSound/unmountSound (load.cpp:1887/1889); a hull
                // pick rebases the default loadout → mountSound (load.cpp:1480-1487).
                _shopModel.SlotPartChosen += mounted => _sound?.PlayWarnPartSound(
                    mounted ? Allegiance.Core.FlightPartAction.Mount : Allegiance.Core.FlightPartAction.Unmount);
                _shopModel.HullChosen += () => _sound?.PlayMountPart();
                _shopHoverRow = -1;   // P787b — a fresh dock rebuilds the list; native's last-hover resets with it
                // P273 — build the teleport destination list from the live world.
                _teleportModel = BuildTeleportModel(world, mySe);
                _teleportActive = false;
                // P487 — synthesize the side's bucket definitions once per mission
                // (first dock after the side's techs are known) so their ids stay
                // aligned with the server's fixed bucket list. Lazily re-attempted
                // while null (e.g. techs not yet observed), never rebuilt later.
                _investDefs ??= BuildInvestDefs();
                Console.WriteLine($"[monogame] docked: hangar/loadout screen ({offerCat.Hulls.Count} hulls, {offerCat.Parts.Count} parts, {offerCat.Launchers?.Count ?? 0} launchers offered)");
            }

            RefreshDockedOffers(world, mySe);
            SyncShopWithServer(world, mySe);   // P1017
            RestoreLifepodLoadout(world, mySe);
            ContinueHangarLaunch(mySe);
            ReleaseTeleportOnBoardRefusal();   // P757 — EndLockDown equivalent
            if (UpdateHangarControls(ks, composing)) return true;
            if (HandleInvestmentScreen(ks, composing)) return true;
            if (CommandCameraActive) return false;

            // P273 — T toggles the docked sub-view between the hangar loadout
            // shop and the teleport pane (edge-triggered like every toggle).
            bool tKey = ActionDown(ks, "ToggleTeleportPane");
            if (!composing && !_launchSent && tKey && !_telTWasDown)
            {
                _teleportActive = !_teleportActive;
                // Rebuild the destination list each time the pane opens so it
                // reflects the current world (a teammate may have docked/left).
                if (_teleportActive && world.Ships.TryGetValue(me, out var myNow))
                    _teleportModel = BuildTeleportModel(world, myNow);
                Console.WriteLine($"[monogame] teleport pane {( _teleportActive ? "OPEN" : "CLOSED" )}");
            }
            _telTWasDown = tKey;

            // P501 — touch: docked verb taps (launch/undock, pane toggles, and
            // row-tap to buy/select/invest on the active sub-view).
            HandleDockedTouch(mySe);

            // P787b — SIM-0321/0327: mouse hover over the docked loadout list
            // (native OnListHover, loadout.cpp:1173-1190, and the slot
            // MouseEnter, load.cpp:233-237): hovering a row moves the shop
            // cursor onto it and cues mouseoverSound when the hovered row
            // changed. Mouse-only: no-ops without a real pointer position.
            HandleShopMouseHover();
            // P1015 — the Loadout V2 router: live only while that screen is shown
            // and ungated; otherwise it just tracks held keys/buttons.
            UpdateLoadoutV2Input(ks, nav, composing, mySe);

            if (!composing && !_launchSent && _teleportActive && _teleportModel is { } tel)
            {
                // P273 — the teleport pane's own keys (sub-view of the docked screen).
                // P499 — DPAD Up/Down = cursor, A = select, B = back to hangar.
                bool up = ActionDown(ks, "MenuUp") || nav.Up;
                bool down = ActionDown(ks, "MenuDown") || nav.Down;
                bool space = ActionDown(ks, "MenuSelect") || nav.Accept;
                bool bKey = ActionDown(ks, "MenuBack") || nav.Back;

                if (up && !_telUpWasDown) { tel.MoveCursor(-1); Console.WriteLine($"[monogame] teleport cursor -> {tel.Cursor}"); }
                if (down && !_telDownWasDown) { tel.MoveCursor(+1); Console.WriteLine($"[monogame] teleport cursor -> {tel.Cursor}"); }
                if (space && !_telSpaceWasDown)
                {
                    ActivateTeleport(tel, mySe);
                }
                if (bKey && !_telBWasDown)
                {
                    _teleportActive = false;
                    Console.WriteLine("[monogame] teleport -> back to hangar");
                }

                _telUpWasDown = up; _telDownWasDown = down;
                _telSpaceWasDown = space; _telBWasDown = bKey;
            }
            // While composing (chat) the shop keys yield to the text line.
            else if (!composing && !_launchSent && _shopModel is { } shop)
            {
                // P572 — --auto-launch + the dock-preview sweep, before the keys
                // so an automated run never contends with (or needs) a keypress.
                ApplyAutoProofDocked(shop);

                // P1015 — with the V2 screen shown its router owns the shop
                // verbs; the old cursor/tab/select keys below are off.
                if (LoadoutV2Shown)
                {
                    HandleLoadoutV2DockedKeys(shop, ks, nav);
                    return true;
                }

                // P499/P519 — merge the pad's DPAD/face/shoulder buttons into the
                // shop keys: DPAD Up/Down = cursor, A = select, Y = launch, B =
                // back, shoulders = switch HULLS/PARTS tab. P519 added the Tab,
                // Q/E (hull cycle), Enter (select) and B (back) keyboard verbs.
                bool up = ActionDown(ks, "MenuUp") || nav.Up;
                bool down = ActionDown(ks, "MenuDown") || nav.Down;
                bool space = ActionDown(ks, "MenuSelect") || nav.Accept;
                bool enter = ActionDown(ks, "MenuConfirm") || nav.Accept;
                bool tabKey = ActionDown(ks, "ShopTabSwitch");
                bool lKey = ActionDown(ks, "ShopLaunch") || nav.Extra;
                bool uKey = ActionDown(ks, "ShopUndock");
                bool bKey = ActionDown(ks, "MenuBack") || nav.Back;
                bool qKey = ActionDown(ks, "ShopCycleHullPrev") || nav.Left;
                bool eKey = ActionDown(ks, "ShopCycleHullNext") || nav.Right;

                if (!_hangarOnly && up && !_dockUpWasDown) { shop.MoveCursor(-1); Console.WriteLine($"[monogame] shop cursor -> {shop.Cursor}"); }
                if (!_hangarOnly && down && !_dockDownWasDown) { shop.MoveCursor(+1); Console.WriteLine($"[monogame] shop cursor -> {shop.Cursor}"); }

                // P519 — switch the HULLS/PARTS tab (Tab key or pad shoulders).
                if (!_hangarOnly && (tabKey || nav.LeftShoulder || nav.RightShoulder) && !_dockTabWasDown)
                {
                    shop.ToggleTab();
                    Console.WriteLine($"[monogame] docked tab -> {shop.Tab}");
                }
                // P519 — cycle the hull next/previous (Q/E or pad Left/Right),
                // like native OnButtonNext/OnButtonPrevious.
                if (qKey && !_dockQWasDown) { shop.CycleHull(false); Console.WriteLine($"[monogame] hull cycle prev -> {shop.EffectiveHullId}"); }
                if (eKey && !_dockEWasDown) { shop.CycleHull(true); Console.WriteLine($"[monogame] hull cycle next -> {shop.EffectiveHullId}"); }

                if (!_hangarOnly && (space || enter) && !_dockSpaceWasDown)
                {
                    shop.Activate();
                    Console.WriteLine($"[monogame] shop select: page={shop.Page} hull={shop.EffectiveHullId} parts={shop.ChosenParts.Count}");
                }
                if (bKey && !_dockBWasDown)
                {
                    shop.Back();
                    Console.WriteLine($"[monogame] shop back -> {shop.Page}");
                }

                if (lKey && !_dockLWasDown)
                {
                    LaunchFromHangar(mySe);
                }
                else if (uKey && !_dockUWasDown)
                {
                    _session.SendDocked();
                    _launchSent = true;
                    // P445 — undock (no buy) also returns to full-throttle flight.
                    _throttle = LaunchThrottle;
                    Console.WriteLine("[monogame] UNDOCK (no buy) -> FM_C_DOCKED(NA)");
                }

                _dockUpWasDown = up; _dockDownWasDown = down;
                _dockSpaceWasDown = space || enter; _dockLWasDown = lKey; _dockUWasDown = uKey;
                _dockTabWasDown = tabKey || nav.LeftShoulder || nav.RightShoulder;
                _dockQWasDown = qKey; _dockEWasDown = eKey; _dockBWasDown = bKey; _dockEnterWasDown = enter;

                HandleCustomLoadoutKeys(shop, ks);
            }
            else if (_launchSent)
            {
                // Launch requested; release key latches so a held key can't
                // re-fire if we somehow re-enter before undock completes.
                _dockUpWasDown = _dockDownWasDown = _dockSpaceWasDown = _dockLWasDown = _dockUWasDown = false;
                _dockTabWasDown = _dockQWasDown = _dockEWasDown = _dockBWasDown = _dockEnterWasDown = false;
            }

            return true; // docked → consume the frame, no flight input
        }

        ClearUndockedHangar();
        return HandleInvestmentScreen(ks, composing);
    }

    // Native station departure replaces the hangar with the launch view
    // (trekigc.cpp:2917-2918), then vmCombat (WinTrek.cpp:6544-6546).
    // Run this before modal input can return, including investment/command view.
    private void ClearUndockedHangar()
    {
        var world = _session.World;
        if (!_dockedActive || world.MyShipId is not { } me
            || !world.Ships.TryGetValue(me, out var own)) return;
        if (own.StationId != -1) { RememberHangar(world, own); return; }
        _dockedActive = false;
        ArmLaunchView(own);   // LV1
        _hangarLaunch.Cancel();
        _shopModel = null;
        _teleportModel = null;
        _teleportActive = false;
        _hangarHover = HangarAction.None;
        Console.WriteLine("[monogame] undocked: leaving hangar");
    }

    /// <summary>P764/P1150 — the custom-loadout digit keys, the port of native
    /// load.cpp:2219-2250: with the loadout screen active, Ctrl+0..9 saves the
    /// pending loadout into slot N ("Saved &lt;hull&gt; loadout N", and
    /// native plays <c>positiveButtonClickSound</c> only when the file save
    /// succeeds — the port's store is always in-memory, so a save always
    /// "succeeds", SIM-0325); plain 0..9 restores slot N ("Loaded &lt;hull&gt;
    /// loadout N" + <c>mountSound</c>, load.cpp:2236-2247, SIM-0326). Native's
    /// guards (not in a turret, no keystroke capture) map to the docked shop
    /// being open and the chat composer closed — the handler only runs inside
    /// the docked shop key block, and <c>composing</c> gates it upstream.
    /// Top-row digits only (native <c>ks.vk - 48</c>). P1150 — the verb decision
    /// and the two chat lines live in the shared
    /// <see cref="Rendering.CustomLoadoutDigits"/> the browser hangar also steps,
    /// so the two clients cannot drift; this method only applies the verbs.</summary>
    // Lazily created: a headless Game1 image skips field initializers.
    private Rendering.CustomLoadoutDigits? _customLoadoutDigits;

    private void HandleCustomLoadoutKeys(Rendering.ShopModel shop, Microsoft.Xna.Framework.Input.KeyboardState ks)
    {
        string hull = shop.EffectiveHull?.Name ?? "hull";
        var digits = _customLoadoutDigits ??= new Rendering.CustomLoadoutDigits();
        foreach (var digit in digits.Step(ks, LoadoutV2Shown, LoadoutV2FocusDigit))
        {
            // P1015 — on the Loadout V2 screen a plain digit bound to a column-focus
            // verb (default 1 and 2) is that verb, not a restore (step() filters it).
            if (digit.Verb == Rendering.CustomLoadoutDigits.Verb.Save)
            {
                shop.SaveCustomLoadoutToSlot(digit.Slot);
                // Native load.cpp:2233-2235 — post the save line, then cue only
                // on the slot file save's success (P1149: a memory-only store
                // reports success, as before).
                _session.World.PostSystemLine(Rendering.CustomLoadoutDigits.ChatLine(
                    Rendering.CustomLoadoutDigits.Verb.Save, hull, digit.Slot));
                bool saved = shop.SaveCustomLoadoutFile();
                if (saved) UiSounds?.PlayPositiveClick();
                Console.WriteLine($"[monogame] custom loadout {digit.Slot} saved for hull {shop.EffectiveHullId} (file saved={saved}, positiveButtonClickSound={(saved ? "yes" : "no")})");
            }
            else if (digit.Verb == Rendering.CustomLoadoutDigits.Verb.Restore)
            {
                // Native load.cpp:2236-2247 — restore (a slot the player saved EMPTY
                // restores empty; a never-saved slot restores the hull default, like
                // ReplaceLoadout, clintlib.h:1796-1800) and cue mountSound
                // unconditionally.
                shop.RestoreCustomLoadout(digit.Slot);
                _session.World.PostSystemLine(Rendering.CustomLoadoutDigits.ChatLine(
                    Rendering.CustomLoadoutDigits.Verb.Restore, hull, digit.Slot));
                UiSounds?.PlayMountPart();
                Console.WriteLine($"[monogame] custom loadout {digit.Slot} restored for hull {shop.EffectiveHullId} (mountSound)");
            }
        }
    }

    private Allegiance.Core.Model.TechTreeBitMask? _dockOfferTechs;
    private short _dockOfferStationType = -1;
    private void RefreshDockedOffers(ClientWorld world, ShipEntity own)
    {
        if (_shopModel is null || _shopCatalog is not { } catalog) return;
        _shopModel.RefreshMoney(world.MyMoney);
        if (!world.Stations.TryGetValue(own.StationId, out var dock)
            || catalog.StationTypes?.TryGetValue(dock.StationTypeId, out var type) != true) return;
        var techs = world.DevelopmentTechsFor(world.MySideId ?? -1);
        if (techs is { } known)
        {
            foreach (var owned in world.Stations.Values.Where(s => s.SideId == world.MySideId))
                if (catalog.StationTypes.TryGetValue(owned.StationTypeId, out var ownedType))
                    known = known.Or(Allegiance.Core.Model.TechTreeBitMask.FromBytes(ownedType.TtbmEffects));
            techs = known;
        }
        if (_dockOfferTechs == techs && _dockOfferStationType == dock.StationTypeId) return;
        _dockOfferTechs = techs;
        _dockOfferStationType = dock.StationTypeId;
        _shopModel.RefreshOffers(catalog.FilteredFor(type.TtbmLocal, techs), world.MyMoney);
    }

    // Native investment is an overlay in both flight and command view:
    // WinTrek/WinTrek.cpp:10029-10033, hangarscreen.cpp:201-206.
    private readonly Flight.InvestmentFundingInput _investmentFunding = new();

    // P752 — the team pane's selected-player controls (native teampane.cpp:
    // 1104-1367): the selection cursor over the pane's roster plus the
    // donate/stop/take-me-to/accept verbs acting on it.
    private readonly Flight.TeamPaneControls _teamPaneControls = new();
    private int _investGroup;
    private readonly Flight.InvestmentTabsInput _investmentTabs = new();

    /// <summary>P761b — hull id → hull NAME, the native team-pane SHIP sort key
    /// (<c>tekClient.GetCore()-&gt;GetHullType(id)-&gt;GetName()</c>,
    /// teampane.cpp:1504-1510, 1586-1621). Resolved from the parsed static core
    /// the client already owns. P761c — a hull the core does not know reads
    /// "&lt;none&gt;" (native ShipName(), teampane.cpp:1612); with NO catalog the
    /// id text keeps the sort and the cell meaningful instead of empty.</summary>
    private string HullNameForSort(short hullId)
        => _shopCatalog is null
            ? $"HLD{hullId}"
            : _shopCatalog.Hulls.Where(h => h.HullId == hullId).Select(h => h.Name).FirstOrDefault() ?? "<none>";
    /// <summary>P752 — the team pane's selected-player controls, one input step
    /// while the pane is the active in-flight overlay. Routes the funding verbs
    /// (<c>InvestDonate</c> $100 / <c>InvestDonateLarge</c> $500 /
    /// <c>InvestAutoDonate</c> wallet / <c>InvestToggleDonate</c> leader
    /// stop-toggle) to the pane's SELECTED player — native teampane.cpp:1141-1245's
    /// button row — plus Tab selection cycling and Y's take-me-to/accept
    /// (teampane.cpp:1248-1354). The investment pane is modal and wins when both
    /// are up (its handler early-returns the flight input).</summary>
    private void HandleTeamPaneControls(Microsoft.Xna.Framework.Input.KeyboardState ks, bool composing)
    {
        bool active = _teamPaneVisible && !_investActive && (!_dockedActive || _cameraMode == CameraMode.Command)
            && _state == ClientState.Flying && !composing;
        bool ballot;
        Flight.TeamPaneControls.Result r;
        lock (_session.Gate)
        {
            ballot = _session.World.ActiveBallot is not null;
            r = _teamPaneControls.Step(ks, Rendering.KeyBindingStore.Instance.Map, _session.World, active, ballot,
                HullNameForSort);
        }
        // P764 — native OnPlayerClicked plays mouseclickSound on a player-list
        // selection change, toggling the highlight on a second click
        // (teamscreen.cpp:2434-2437). The pane's selection cycle is the port's
        // player-list selection, so the same cue rides SelectionChanged
        // (SIM-0336).
        if (r.SelectionChanged)
            UiSounds?.PlayMapClick();
        if (r.Gift is { } gift)
        {
            // P764 — native plays positiveButtonClickSound for a money gift with
            // a selected other player and money > 0 BEFORE sending (teampane.cpp:
            // 1173-1176); the TeamPaneControls gift intent encodes exactly those
            // conditions, so the cue rides the intent (SIM-0333).
            UiSounds?.PlayPositiveClick();
            _session.SendPlayerDonation(gift);
            // Native posts the cross-side gift feedback line (teampane.cpp:1152-1158,
            // 1181-1188): "You now have $" is money MINUS the gift, never the old
            // balance.
            lock (_session.Gate)
            {
                var world = _session.World;
                if (world.Ships.TryGetValue(gift.ShipID, out var to) && to.SideId != world.MySideId)
                {
                    world.PostSystemLine(Flight.TeamPaneControls.CrossSideGiftLine(
                        to.CharacterName, world.MyMoney ?? 0, gift.MoneyGiven));
                }
            }
        }
        if (r.Auto is { } auto)
        {
            _session.SendAutoDonate(auto.SidDonateTo, auto.Amount);
            // Native OnButtonAutoDonate zeroes the local wallet right after
            // sending (teampane.cpp:1241, SetMoney(0)); the amount==-1 leader
            // stop-toggle never touches money.
            if (auto.Amount != -1)
            {
                lock (_session.Gate) _session.World.ZeroOwnWallet();
            }
        }
        if (r.AcceptShipId is { } ship)
        {
            short mySide;
            lock (_session.Gate) mySide = _session.World.MySideId ?? -1;
            Console.WriteLine($"[monogame] team pane: accept join request ship {ship} into side {mySide} (POSITIONACK)");
            _session.SendPositionAck(ship, mySide, accepted: true);
        }
        if (r.TakeMeToShipId is { } target)
            TakeMeToSelected(target, r.TakeMeToSectorId);
    }

    /// <summary>P752 — native <c>OnButtonTakeMeTo</c> (teampane.cpp:1288-1330):
    /// always close the team overlay and pick the selected player as the
    /// current target (<c>PickShip</c>, teampane.cpp:1330), then — only when the
    /// target's ship-status sector is known and the viewer is in the same
    /// sector or docked — reposition the command view on them (or request the
    /// sector through the view-cluster stream when docked).</summary>
    private void TakeMeToSelected(short shipId, short? sectorId)
    {
        // Native TurnOffOverlayFlags(ofExpandedTeam | ofTeam) (teampane.cpp:1293)
        // runs first, unconditionally — the team pane closes even when the
        // camera jump is skipped.
        _teamPaneVisible = false;
        _consolePanes = _consolePanes with { Team = TeamConsoleSize.Hidden };

        short? mySector = null;
        bool docked = false;
        string name = $"ship {shipId}";
        Vector3? position = null;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own))
            {
                mySector = own.SectorId;
                docked = own.StationId != -1;
            }
            if (world.Ships.TryGetValue(shipId, out var sel))
            {
                name = sel.CharacterName;
                // Native positions on the player only when they are visible to
                // the side (SeenBySide gate, teampane.cpp:1318-1321).
                position = sel.Latest is { } u ? PoseConverter.ToXna(u.Position) : null;
            }
        }

        // The camera jump is gated exactly like native (teampane.cpp:1305-1328):
        // only when the ship-status sector is known AND (same sector OR docked).
        // PickShip below still runs regardless.
        if ((!TrainingActive || _trainingSession!.Mission.CommandViewEnabled)
            && sectorId is { } targetSector && (mySector == targetSector || docked))
        {
            if (docked)
            {
                // Native requests the player's sector via the view-cluster stream.
                _session.SendViewClusterRequest(targetSector);
                Console.WriteLine($"[monogame] team pane: take-me-to {name} — docked, view sector {targetSector}");
            }
            else
            {
                // Native PositionCommandView(pos, 2.0f) on the visible player; when
                // the side cannot see the target (native passes NULL and keeps the
                // default command position) the port leaves the current focus
                // rather than inventing a world-origin target.
                if (position is { } visiblePos)
                {
                    _commandCamera.Center(visiblePos, 2.0f, explicitPosition: true);
                    Console.WriteLine($"[monogame] team pane: take-me-to {name} — command view on their position");
                }
                else
                {
                    Console.WriteLine($"[monogame] team pane: take-me-to {name} — unseen target, command view keeps default position (teampane.cpp:1318-1321)");
                }
            }
            _commandCentered = true;
            _cameraMode = CameraMode.Command;
            _directorActive = false;
            _freeCamActive = _orbitCamActive = false;
        }
        else
        {
            Console.WriteLine($"[monogame] team pane: take-me-to {name} — different sector and not docked (or unknown sector), selection only (teampane.cpp:1305-1330)");
        }

        // PickShip: select the player as the current target (native
        // GetConsoleData()->PickShip, teampane.cpp:1330) — always, even when
        // the camera did not move.
        CommitTargetForPlayer(new AutopilotTarget(TargetKind.Ship, shipId, name));
    }

    private bool HandleInvestmentScreen(KeyboardState ks, bool composing)
    {
        _investDefs ??= BuildInvestDefs();
        var nav = GamePadNavNow();
        // P487 — I toggles the investment pane (native's Invest button /
        // ofInvestment overlay). Opening it banishes the teleport pane the way
        // native's OnButtonInvest turns off the other banishable panes
        // (hangarscreen.cpp:201-206).
        bool iKey = ActionDown(ks, "ToggleInvestmentPane");
        // P759 — TK_ConModeInvest (WinTrek.cpp:10025-10033) is gated on native
        // AllowDevelopments(): the key is a no-op when developments are disabled.
        // The same gate hides the docked hangar Invest button (HangarDevelopments).
        bool developments = _session.World.ResearchBriefing?.Settings.AllowDevelopments ?? true;
        if (Rendering.InvestmentPaneModel.TogglePermitted(developments, composing, iKey, _invIWasDown))
        {
            _investActive = !_investActive;
            if (_investActive) _teleportActive = false;
            Console.WriteLine($"[monogame] investment pane {( _investActive ? "OPEN" : "CLOSED" )}");
        }
        _invIWasDown = iKey;
        if (!developments && _investActive)
        {
            _investActive = false;
        }
        int tabDelta = _investmentTabs.Step(ks, KeyBindingStore.Instance.Map, _investActive && !composing,
            nav.LeftShoulder, nav.RightShoulder);
        lock (_session.Gate)
        {
            var funding = _investmentFunding.Step(ks, Rendering.KeyBindingStore.Instance.Map, _session.World, _investActive && !composing);
            if (funding.Gift is { } gift) _session.SendPlayerDonation(gift);
            if (funding.Auto is { } auto) _session.SendAutoDonate(auto.SidDonateTo, auto.Amount);
        }

        if (!composing && _investActive && _investDefs is not null)
        {
            // P487 — rebuild the pane model each frame so funding, the wallet
            // and drone counts stay live; cursor/toggles are persisted across
            // the model instances (fields), so navigation state survives.
            var inv = BuildInvestmentModel();
            _investModelLive = inv;   // P501 — keep the live model for touch taps
            HandleInvestmentTouch(inv);
            if (tabDelta != 0) inv.CycleGroup(tabDelta);
            // P499 — DPAD Up/Down = cursor, A = invest, B = back to hangar.
            bool up = ActionDown(ks, "MenuUp") || nav.Up;
            bool down = ActionDown(ks, "MenuDown") || nav.Down;
            bool space = ActionDown(ks, "MenuSelect") || nav.Accept;
            bool rKey = ActionDown(ks, "InvestPartial");
            bool sKey = ActionDown(ks, "InvestShowAll");
            bool hKey = ActionDown(ks, "InvestHideCompleted");
            bool bKey = ActionDown(ks, "MenuBack") || nav.Back;

            if (up && !_invUpWasDown) { inv.MoveCursor(-1); Console.WriteLine($"[monogame] invest cursor -> {inv.Cursor}"); }
            if (down && !_invDownWasDown) { inv.MoveCursor(+1); Console.WriteLine($"[monogame] invest cursor -> {inv.Cursor}"); }
            if (space && !_invSpaceWasDown)
            {
                // native OnInvest: put in min(price - invested, wallet)
                // (loadout.cpp:807-826). The server debits the wallet via
                // MONEY_CHANGE — we do not locally subtract (P442, P487).
                InvestIn(inv);
            }
            if (rKey && !_invRWasDown)
            {
                // native OnPartial (right-click, loadout.cpp:883-914): 10% of
                // the total price, never enough to complete the bucket.
                if (inv.TryPartialInvest(out var pbid, out var pamt))
                {
                    PlayerBuys();   // AC1
                    _session.SendBucketDonate(pbid, pamt);
                    Console.WriteLine($"[monogame] PARTIAL INVEST bucket {pbid} -> BUCKET_DONATE ${pamt}");
                }
                else PlayerWantsToBuy(inv, partial: true);   // AC1
            }
            if (sKey && !_invSWasDown) { inv.ToggleShowAll(); Console.WriteLine($"[monogame] invest show-all -> {inv.ShowAll}"); }
            if (hKey && !_invHWasDown) { inv.ToggleHideCompleted(); Console.WriteLine($"[monogame] invest hide-completed -> {inv.HideCompleted}"); }
            if (bKey && !_invBWasDown)
            {
                _investActive = false;
                Console.WriteLine("[monogame] investment -> back to hangar");
            }

            _invUpWasDown = up; _invDownWasDown = down; _invSpaceWasDown = space;
            _invRWasDown = rKey; _invSWasDown = sKey; _invHWasDown = hKey; _invBWasDown = bKey;

            // Persist cursor/toggles (may have been clamped by a filter change).
            _investCursor = inv.Cursor;
            _investGroup = inv.SelectedGroup ?? 0;
            _investModel = inv;
            _investShowAll = inv.ShowAll;
            _investHideCompleted = inv.HideCompleted;
        }
        return _investActive;
    }

    private void InvestIn(Rendering.InvestmentPaneModel inv)
    {
        if (inv.TryInvest(out var bid, out var amt))
        {
            PlayerBuys();   // AC1
            _session.SendBucketDonate(bid, amt);
            Console.WriteLine($"[monogame] INVEST bucket {bid} -> BUCKET_DONATE ${amt} (server MONEY_CHANGE is the debit)");
        }
        else
        {
            PlayerWantsToBuy(inv, partial: false);   // AC1
            Console.WriteLine("[monogame] INVEST blocked (not investable)");
        }
    }

    private void HandleInvestmentTouch(Rendering.InvestmentPaneModel model)
    {
        if (NativePaneShown || !TouchAvailable()) return;   // CH1 — the original's pane has its own click places
        var vp = PagesWindow;
        foreach (var (x, y) in TapsBelowBar())
        {
            if (Rendering.DockedTouchZones.InvestRect(vp.Width, vp.Height).Contains(x, y))
            { _investActive = false; return; }
            int index = Rendering.DockedTouchZones.RowIndex(vp.Width, vp.Height, model.Items.Count, x, y);
            if (index < 0) continue;
            model.MoveCursor(index - model.Cursor);
            if (model.TryInvest(out var id, out var amount)) { PlayerBuys(); _session.SendBucketDonate(id, amount); }   // AC1
            else PlayerWantsToBuy(model, partial: false);
            return;
        }
    }

    /// <summary>
    /// P501 — docked-screen touch taps: launch/undock (shop), pane toggles
    /// (teleport/invest), and row-tap to buy/select/invest on the active sub-view.
    /// Composing (chat) and a pending launch yield the frame to the keys. Called
    /// every docked frame; zones from <see cref="Rendering.DockedTouchZones"/>.
    /// </summary>
    /// <summary>P787b — SIM-0321/0327: mouse hover over the docked loadout
    /// list. Reads the pointer (the docked screen is a free-cursor screen,
    /// native's vmHangar), maps it onto the shop's row bands with the SAME
    /// geometry the touch taps use (<see cref="Rendering.DockedTouchZones.RowIndex"/>),
    /// and applies native <c>OnListHover</c>'s rule
    /// (<see cref="Rendering.ShopHover.Hover"/>, loadout.cpp:1173-1190): the
    /// cursor follows the hovered row and <c>mouseoverSound</c> cues when the
    /// hovered row changed. Runs only while the shop list is actually on
    /// screen (hangar verbs/teleport/invest panes own the pointer otherwise,
    /// and native's loadout list only exists in the loadout view).</summary>
    private void HandleShopMouseHover()
    {
        // P1015 — the V2 screen has its own hit targets; the old row bands are off.
        if (_hangarOnly || _investActive || _teleportActive || _launchSent
            || _chatActive || _qcMenuOpen || _helpVisible || _shopModel is null || LoadoutV2Shown)
        {
            RunShopHover(null);
            return;
        }
        var mouse = BelowBar(ReadProofMouse());
        var vp = PagesWindow;
        int idx = Rendering.DockedTouchZones.RowIndex(vp.Width, vp.Height, _shopModel.RowCount, mouse.X, mouse.Y);
        RunShopHover(idx < 0 ? null : idx);
    }

    /// <summary>P787b — the post-hit-test half of the shop hover, split from
    /// <see cref="HandleShopMouseHover"/> (which needs the mouse and viewport)
    /// so headless tests can pin the <c>UiSounds?.PlayMouseOver()</c> call and
    /// the cursor move at the trigger — native's
    /// <c>trekClient.PlaySoundEffect(mouseoverSound)</c>
    /// (loadout.cpp:1178) and slot <c>MouseEnter</c> (load.cpp:236).
    /// </summary>
    private void RunShopHover(int? hoveredRow)
    {
        int previousHover = _shopHoverRow;
        var (lastHover, cue) = Rendering.ShopHover.Hover(hoveredRow, _shopHoverRow);
        _shopHoverRow = lastHover;
        // Only a hover CHANGE moves the cursor (native OnListHover displays the hovered
        // row, loadout.cpp:1168-1184): a pointer resting on the list must not undo
        // keyboard navigation every frame.
        if (hoveredRow is { } row && row >= 0 && row != previousHover
            && _shopModel is { } shop && row != shop.Cursor)
        {
            shop.MoveCursor(row - shop.Cursor);
            Console.WriteLine($"[monogame] shop hover: cursor -> row {row} (page {shop.Page})");
        }
        if (cue)
            UiSounds?.PlayMouseOver();
    }

    private void HandleDockedTouch(ShipEntity mySe)
    {
        if (NativePaneShown || !TouchAvailable()) return;   // CH1
        var vp = PagesWindow;
        float w = vp.Width, h = vp.Height;
        var taps = TapsBelowBar();
        if (taps.Count == 0) return;

        bool active = !_launchSent && !_chatActive && !_qcMenuOpen;

        foreach (var (tx, ty) in taps)
        {
            // Consume the whole V2 surface before legacy pane hit bands,
            // including while a popup owns input.
            if (TryLoadoutV2Tap(tx, ty, mySe)) return;

            // Legacy pane toggles only belong to the legacy screen.
            if (active)
            {
                var telRect = Rendering.DockedTouchZones.TeleportRect(w, h);
                if (telRect.Contains(tx, ty))
                {
                    _teleportActive = !_teleportActive;
                    if (_teleportActive && _shopModel is not null)
                        _teleportModel = BuildTeleportModel(_session.World, mySe);
                    Console.WriteLine($"[monogame] docked touch: teleport pane {(_teleportActive ? "OPEN" : "CLOSED")}");
                    return;
                }
                var invRect = Rendering.DockedTouchZones.InvestRect(w, h);
                if (invRect.Contains(tx, ty))
                {
                    _investActive = !_investActive;
                    if (_investActive) _teleportActive = false;
                    Console.WriteLine($"[monogame] docked touch: investment pane {(_investActive ? "OPEN" : "CLOSED")}");
                    return;
                }
            }

            // Active sub-view row taps (move cursor onto the tapped row + act).
            if (active && _investActive && _investModelLive is { } inv)
            {
                int idx = Rendering.DockedTouchZones.RowIndex(w, h, inv.Items.Count, tx, ty);
                if (idx < 0) continue;
                inv.MoveCursor(idx - inv.Cursor);
                if (inv.TryInvest(out var bid, out var amt))
                {
                    PlayerBuys();   // AC1
                    _session.SendBucketDonate(bid, amt);
                    Console.WriteLine($"[monogame] docked touch: INVEST bucket {bid} -> BUCKET_DONATE ${amt}");
                }
                else PlayerWantsToBuy(inv, partial: false);   // AC1
                return;
            }
            if (active && _teleportActive && _teleportModel is { } tel)
            {
                int idx = Rendering.DockedTouchZones.RowIndex(w, h, tel.RowCount, tx, ty);
                if (idx < 0) continue;
                tel.MoveCursor(idx - tel.Cursor);
                ActivateTeleport(tel, mySe);
                return;
            }
            if (active && !_investActive && !_teleportActive && _shopModel is { } shop)
            {
                // P519 — tap the HULLS/PARTS tab headers to switch views.
                var hullsTabRect = Rendering.DockedTouchZones.HullsTabRect(w, h);
                var partsTabRect = Rendering.DockedTouchZones.PartsTabRect(w, h);
                if (hullsTabRect.Contains(tx, ty) && shop.Tab != ShopTab.Hulls)
                {
                    shop.SwitchTab(ShopTab.Hulls);
                    Console.WriteLine("[monogame] docked touch: HULLS tab");
                    return;
                }
                if (partsTabRect.Contains(tx, ty) && shop.Tab != ShopTab.Parts)
                {
                    shop.SwitchTab(ShopTab.Parts);
                    Console.WriteLine("[monogame] docked touch: PARTS tab");
                    return;
                }
                var launchRect = Rendering.DockedTouchZones.LaunchRect(w, h);
                if (launchRect.Contains(tx, ty))
                {
                    if (mySe.ParentId >= 0 || shop.TryLaunch())
                    {
                        LaunchFromHangar(mySe);
                        _throttle = LaunchThrottle;
                        Console.WriteLine($"[monogame] docked touch: LAUNCH -> BUY_LOADOUT(fLaunch) hull {shop.EffectiveHullId} + {shop.ChosenParts.Count} part(s)");
                    }
                    else
                    {
                        Console.WriteLine($"[monogame] docked touch: LAUNCH BLOCKED (unaffordable): {shop.BlockReason}");
                    }
                    return;
                }
                var undockRect = Rendering.DockedTouchZones.UndockRect(w, h);
                if (undockRect.Contains(tx, ty))
                {
                    _session.SendDocked();
                    _launchSent = true;
                    _throttle = LaunchThrottle;
                    Console.WriteLine("[monogame] docked touch: UNDOCK (no buy) -> FM_C_DOCKED(NA)");
                    return;
                }
                int sIdx = Rendering.DockedTouchZones.RowIndex(w, h, shop.RowCount, tx, ty);
                if (sIdx >= 0)
                {
                    shop.MoveCursor(sIdx - shop.Cursor);
                    shop.Activate();
                    Console.WriteLine($"[monogame] docked touch: buy/select row {shop.Cursor} (hull={shop.EffectiveHullId} parts={shop.ChosenParts.Count})");
                    return;
                }
            }
        }
    }

    /// <summary>
    /// P273 — build the docked teleport pane's destination list from the live
    /// world snapshot: boardable same-side docked ships with turret slots plus
    /// friendly restart-capable stations (excluding the one we're at). Hull and
    /// station-type lookups come from the shop catalogue's parsed core; a
    /// missing core degrades the list (ships need the hull's turret-slot count,
    /// so they are omitted when the core is absent, but stations still list by
    /// their wire name).
    /// </summary>
    private Rendering.TeleportPaneModel BuildTeleportModel(ClientWorld world, ShipEntity mySe)
    {
        var cat = _shopCatalog;
        var hulls = cat?.Hulls.ToDictionary(h => h.HullId) ?? new Dictionary<short, DataHullTypeIGC>();
        Func<short, DataHullTypeIGC?> hullLookup = id => hulls.TryGetValue(id, out var h) ? h : null;
        Func<short, DataStationTypeIGC?> stypeLookup =
            cat?.StationTypes is { } stypes
                ? id => stypes.TryGetValue(id, out var t) ? t : null
                : _ => null;

        short me;
        short mySide;
        var ships = new List<ShipView>();
        var stations = new List<StationView>();

        // P319 (finding H-3) — world.Ships / world.Stations are upserted by the
        // receive thread under _session.Gate (EXPORT(26), SHIP_STATUS, ExportStation /
        // StationCapture); enumerating them unlocked on dock entry threw
        // InvalidOperationException ("Collection was modified") — a crash at the
        // exact moment of docking. Same P306 precedent as elsewhere in Game1:
        // snapshot the two tables (and MyShipId/MySideId) into local lists under
        // the lock, then build the pane model outside it.
        lock (_session.Gate)
        {
            me = world.MyShipId ?? -1;
            mySide = world.MySideId ?? -1;

            foreach (var s in world.Ships.Values)
                if (s.ShipId != me && !s.IsNotVisible)
                    ships.Add(new ShipView(s.ShipId, s.SideId, s.StationId, s.HullId));
            foreach (var s in world.Stations.Values)
                stations.Add(new StationView(s.StationId, s.SideId, s.StationTypeId, s.Name));
        }

        return Rendering.TeleportPaneModel.Build(
            me, mySide, mySe.StationId, ships, stations, hullLookup, stypeLookup);
    }

    /// <summary>
    /// P487 — synthesize the local side's bucket definitions via
    /// <see cref="Allegiance.Core.Model.BucketCatalog.Describe"/> — the SAME id
    /// numbering the server baked into its list at <c>Mission.Assemble</c> (same
    /// core + same initial techs) — fed the side's initial-tech mask and GA.
    /// Returns null when the core is unavailable or the side's techs aren't
    /// observed yet, so the caller (<c>_investDefs ??= BuildInvestDefs()</c>)
    /// retries on a later dock instead of caching a wrong list.
    /// </summary>
    private IReadOnlyList<Rendering.InvestmentBucket>? BuildInvestDefs()
    {
        var core = _shopCatalog?.Core;
        if (core is null) return null;
        var world = _session.World;
        short mySide = world.MySideId ?? -1;
        if (world.InitialTechsFor(mySide) is not { } techs) return null;   // bucket seed unknown — retry later
        var ga = world.ResearchBriefing is { } briefing && core.Civilizations.TryGetValue(briefing.Plan.CivId, out var civ)
            ? Allegiance.Core.Model.GlobalAttributeSet.FromArray(civ.GasBaseAttributes) : world.GlobalAttributesFor(mySide);
        var views = Allegiance.Core.Model.BucketCatalog.Describe(core, techs, ga,
            world.MissionGoals.IsProsperityGame ? world.MissionGoals.TeamMoney : 1);
        var list = new List<Rendering.InvestmentBucket>(views.Count);
        foreach (var v in views)
        {
            int group = v.ItemType switch
            {
                Allegiance.Core.Model.BucketItemType.BitDevelopment when v.Development is { } d => d.GroupId,
                Allegiance.Core.Model.BucketItemType.BitDroneType when v.DroneType is { } d => d.GroupId,
                Allegiance.Core.Model.BucketItemType.BitStationType when v.StationType is { } st => st.GroupId,
                _ => -1 // legacy synthetic ship bucket has no native counterpart (sideigc.cpp:257-310)
            };
            if (!Rendering.InvestmentTechGates.VisibleGroup(group, world.ResearchBriefing?.Settings ?? new())) continue;
            list.Add(new Rendering.InvestmentBucket(v.Id, v.ItemType, v.Name, v.Price,
                v.TimeToBuildSec, v.HullIdDrone, v.DroneTypeId, v.DevelopmentId, v.StationTypeId, v.Description, group));
        }
        Console.WriteLine($"[monogame] invest: side {mySide} -> {list.Count} buckets " +
            $"(ids {string.Join(",", list.Take(8).Select(b => b.Id))}{(list.Count > 8 ? "..." : "")})");
        return list;
    }

    /// <summary>Build one investment snapshot with exact P703 production
    /// identities for drone caps and constructor base data. Native CanInvest:
    /// WinTrek/loadout.cpp:1095-1142; FindBuilderForStationType:227-240.</summary>
    private Rendering.InvestmentPaneModel BuildInvestmentModel()
    {
        var world = _session.World;
        short mySide = world.MySideId ?? -1;
        IReadOnlyDictionary<short, ClientWorld.BucketFunding>? funding = null;
        var droneCounts = new Dictionary<short, int>();
        var droneTypes = new Dictionary<short, int>();
        var builders = new HashSet<short>();
        var stationTypes = new List<DataStationTypeIGC>();
        var techs = world.DevelopmentTechsFor(mySide);
        // P495 — snapshots the build gates read (taken under the lock so the
        // stationCanBuild lambda below — which the pane calls later, off this
        // lock — never touches live mutable world state).
        DataAsteroidIGC[] asteroids = Array.Empty<DataAsteroidIGC>();
        lock (_session.Gate)
        {
            if (mySide >= 0)
            {
                funding = world.BucketFundingFor(mySide).ToDictionary(p => p.Key, p => p.Value);
                foreach (var station in world.Stations.Values.Where(s => s.SideId == mySide))
                    if (_shopCatalog?.StationTypes?.TryGetValue(station.StationTypeId, out var type) == true) stationTypes.Add(type);
                foreach (var unit in world.ResearchProduction.Values.Where(p => p.SideId == mySide && world.IsResearchProductionAlive(p.ShipId)))
                {
                    if (unit.StationTypeId >= 0) builders.Add(unit.StationTypeId);
                    else droneTypes[unit.DroneTypeId] = droneTypes.GetValueOrDefault(unit.DroneTypeId) + 1;
                }
                foreach (var s in world.Ships.Values)
                    if (s.SideId == mySide && s.HullId > 0)
                        droneCounts[s.HullId] = droneCounts.TryGetValue(s.HullId, out var c) ? c + 1 : 1;

            }
            asteroids = world.Asteroids.Values.ToArray();
        }
        bool inProgress = world.Mission?.Stage == (int)MissionStage.Started;
        bool hasSide = mySide >= 0;
        var catalog = _shopCatalog;
        Func<short, bool> stationCanBuild = stId =>
        {
            // P495 — the REAL native gates (loadout.cpp:1124-1131) from the
            // client's world: build-spot found + no existing builder.
            if (catalog?.StationTypes is not { } sts || !sts.TryGetValue(stId, out var st))
                return false;
            // Exact native base-data identity, now available through P703 production sync.
            // WinTrek/loadout.cpp:227-240 also counts a builder still travelling.
            return Rendering.InvestmentBuildGates.BuildSpotFound(asteroids, st.AabmBuild) && !builders.Contains(stId);
        };
        return new Rendering.InvestmentPaneModel(
            _investDefs ?? Array.Empty<Rendering.InvestmentBucket>(),
            funding, inProgress, hasSide, world.MyMoney,
            droneCounts, MaxDronesPerTeam,
            stationCanBuild,
            showAll: _investShowAll, hideCompleted: _investHideCompleted, cursor: _investCursor,
            canBuy: b => catalog?.Core is { } core && techs is { } devs
                && Rendering.InvestmentTechGates.CanBuy(core, b, devs, stationTypes),
            predecessors: catalog?.Core is { } knownCore && _investDefs is { } defs
                ? Rendering.InvestmentTechGates.Predecessors(knownCore.Developments, defs) : null,
            droneCountByTypeId: droneTypes,
            selectedGroup: _investGroup,
            groups: Enumerable.Range(0, 6).Where(g => InvestmentTechGates.VisibleGroup(g, world.ResearchBriefing?.Settings ?? new())).ToArray());
    }

    /// <summary>
    /// P495 — build (or reuse) this frame's investment model and resolve the
    /// asteroid-build-spot mask of the hovered station-type bucket. Called once
    /// per frame from the radar pre-pass so <c>DrawRadar</c> can light up the
    /// matching rocks (native <c>SetInvestAsteroid</c>, loadout.cpp:1396-1409);
    /// the pane draw then reuses <see cref="_investModel"/> so the highlight and
    /// the list always agree.
    /// </summary>
    private void RefreshInvestState()
    {
        _investModel = null;
        _investAsteroidAabm = null;
        if (!(_investActive && _investDefs is not null)) return;
        var m = BuildInvestmentModel();
        _investModel = m;
        if (m.Current is { } cur && cur.ItemType == Allegiance.Core.Model.BucketItemType.BitStationType
            && _shopCatalog?.StationTypes is { } sts && sts.TryGetValue(cur.StationTypeId, out var st))
            _investAsteroidAabm = st.AabmBuild;
    }

    /// <summary>
    /// P289 — resolve a station's real per-type Radius, the scale driver for the
    /// procedural station visual, from its StationTypeId via the shop
    /// catalogue's station-type table (loaded once at boot from the same
    /// PCore001.igc the server boots). Falls back to
    /// <see cref="StationRenderer.DefaultFallbackRadius"/> when the static core
    /// is absent or the type id is unknown, so a missing core never breaks
    /// station rendering — every real station still appears at a sensible
    /// size proportional to the same data the server uses.
    /// </summary>
    private float ResolveStationRadius(Allegiance.Core.DataStationIGC st)
    {
        if (_shopCatalog is { StationTypes: not null } cat
            && cat.StationTypes.TryGetValue(st.StationTypeId, out var type)
            && type.Radius > 0f)
            return type.Radius;
        return Rendering.StationRenderer.DefaultFallbackRadius;
    }

    /// <summary>
    /// P273 — act on the teleport pane's SELECT: translate the pure verdict into
    /// the real wire message(s), mirroring native <c>TeleportPane::OnButtonTeleport</c>
    /// (<c>teleportpane.cpp:296-361</c>):
    /// <list type="bullet">
    /// <item>board a ship — if already on a different ship, leave first (the
    /// native <c>DisembarkAndBoard</c>, :312-319) then <c>BOARD_SHIP</c>;</item>
    /// <item>teleport to a station — if on a ship, leave first (the native
    /// <c>DisembarkAndTeleport</c>, :328-338) then <c>DOCKED(stationID)</c>;</item>
    /// </list>
    /// After acting, close the pane and suppress the auto-launch fallback (the
    /// player did something intentional).
    /// </summary>
    private void ActivateTeleport(Rendering.TeleportPaneModel tel, ShipEntity mySe)
    {
        var action = tel.Activate();
        bool onboard = mySe.ParentId != -1;   // are we currently a gunner/observer on another ship?

        switch (action.Kind)
        {
            case Rendering.TeleportPaneModel.ActionKind.BoardShip:
                // P755 — native OnButtonTeleport plays personalJumpSound when the
                // destination is a ship (teleportpane.cpp:319-320); the station
                // branch plays nothing (teleportpane.cpp:325-352). P772 — the cue
                // rides the P764 IUiSoundSink seam (was _sound directly) and plays
                // AFTER the board send(s), matching native's order (board at
                // :311-319, then the sound at :319-320).
                if (onboard) { _session.SendBoardShip(Rendering.TeleportPaneModel.Na); Console.WriteLine("[monogame] teleport: leave current ship (DisembarkAndBoard)"); }
                _session.SendBoardShip(action.TargetId);
                Console.WriteLine($"[monogame] teleport: board ship {action.TargetId} as gunner -> BOARD_SHIP");
                UiSounds?.PlayPersonalJump();
                break;

            case Rendering.TeleportPaneModel.ActionKind.TeleportToStation:
                if (onboard) { _session.SendBoardShip(Rendering.TeleportPaneModel.Na); Console.WriteLine("[monogame] teleport: leave current ship (DisembarkAndTeleport)"); }
                _session.SendDocked(action.TargetId);
                Console.WriteLine($"[monogame] teleport: to station {action.TargetId} -> DOCKED(stationID)");
                break;

            default:
                Console.WriteLine("[monogame] teleport: nothing selected");
                return;
        }

        _teleportActive = false;
        _launchSent = true;   // suppress the unattended-dock auto-launch after an intentional action
        _teleportBoardFailure = _session.World.BoardFailureRevision;   // P757: a nack releases this latch
        _teleportAckSeen = _session.World.TeleportAckRevision;         // and so does the TELEPORT_ACK
    }

    /// <summary>
    /// P271 — whether the mission-briefing popup should be shown this frame and,
    /// when the countdown is known, the integer seconds remaining. The popup is
    /// visible during STAGE_STARTING once SET_BRIEFING_TEXT(9) has arrived, until it is
    /// dismissed (Enter/Esc, see <see cref="DismissBriefing"/>) or the briefing
    /// countdown expires (<c>remaining &lt;= 0</c> — the mission is going live,
    /// native MissionBriefPopup's stage-advances-and-closes behaviour,
    /// teamscreen.cpp:1668-1704). <paramref name="remainingSeconds"/> is null
    /// while the countdown hasn't begun (SET_BRIEFING_TEXT can arrive before the
    /// later SET_START_TIME countdown start).
    /// </summary>
    private bool IsBriefingVisible(out int? remainingSeconds)
    {
        remainingSeconds = null;
        var world = _session.World;
        // Native opens only during STAGE_STARTING and closes on every other
        // stage (teamscreen.cpp:1673-1704). A late join to a started game has
        // no local countdown to expire; text alone must not keep this pane up.
        if (world.Mission?.Stage != (int)MissionStage.Starting
            || string.IsNullOrEmpty(world.BriefingText) || _briefingDismissed)
            return false;
        if (world.CountdownStartLocalMs is { } cd)
        {
            int remaining = world.CountdownRemainingSeconds() ?? (int)Math.Ceiling(
                Audio.CountdownSound.BriefingCountdownSeconds - (Environment.TickCount64 - cd) / 1000.0);
            if (remaining <= 0)
                return false;      // countdown over → mission live → auto-close
            remainingSeconds = remaining;
        }
        return true;
    }

    /// <summary>P271 — latch a manual Enter/Esc dismissal of the mission-briefing
    /// popup so it does not reappear for the rest of the mission (SET_BRIEFING_TEXT
    /// is one-shot per join).</summary>
    private void DismissBriefing()
    {
        _briefingDismissed = true;
        Console.WriteLine("[monogame] briefing dismissed");
    }

    /// <summary>
    /// P272 — advance the starmap's selected cluster one step (delta +1 next,
    /// -1 prev) through the whole-mission graph's cluster-id order. First press
    /// (no selection yet) picks the player's current sector. Pure wrap-around
    /// lives in <see cref="SectorInfoPaneLayout.NextSelection"/> (unit-tested);
    /// this only pulls the ordered id list + the player's sector out of the
    /// world under the Gate lock.
    /// </summary>
    private void CycleSelectedSector(int delta)
    {
        var world = _session.World;
        lock (_session.Gate)
        {
            if (world.Graph is not { } g || g.Clusters.Count == 0)
                return;
            var ids = g.Clusters.Select(c => c.Id).ToList();
            short mySector = ids[0];
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own))
                mySector = own.SectorId;
            _selectedSectorId = SectorInfoPaneLayout.NextSelection(_selectedSectorId, ids, mySector, delta);
            Console.WriteLine($"[monogame] starmap select: {_selectedSectorId}");
            // P612 — free-cam sector switch: while the free-flight spectator
            // camera is active, selecting a sector on the starmap tells the
            // server to stream that sector (admins only effective; non-admins
            // are ignored, so there is no information leak). The rig stays put;
            // the sector's ships arrive on the next update.
            if (_freeCamActive && _selectedSectorId is { } sid)
                SpectatorRequestSector(sid);
        }
    }

    /// <summary>
    /// P403 — issue a "goto" order for the player's OWN ship toward a sector selected
    /// on the expanded starmap. This port has no wingman/squadron-selection concept
    /// (documented in P403_BUOY_GOTO_COMMAND.md), so the commanded ship is the local
    /// player's own ship. Faithful to native's map "goto": the client builds the
    /// equivalent of a <c>DataBuoyIGC</c> (<c>position = (0,0,0)</c>,
    /// <c>clusterID</c> = the clicked/selected sector, <c>type = c_buoyCluster</c> —
    /// <c>WinTrek/sectormap.cpp:1550-1565</c>; this port's keyboard-only ",/."
    /// selection stands in for the mouse click, see P249/P272) and sends it as a
    /// <c>FM_CS_CHATBUOY(108)</c> (the message <c>BaseClient::SendChat</c> uses when a
    /// chat targets a buoy, <c>clintlib.cpp:2460-2469</c>). The server — as the ship's
    /// owner/simulation authority — translates the received order into a real autopilot
    /// move (warp-pathing, cleared on arrival); the client just renders the resulting
    /// ship updates. Addressed to the sender's own ship as an individual command.
    /// </summary>
    private void IssueStarmapGoto(short clusterId)
    {
        if (TrainingActive && !_trainingSession!.Mission.CommandViewEnabled) return;
        short ownShip = (short)(_session.World.MyShipId ?? -1);
        // P1147 — the buoy id comes from the SAME per-client allocator the
        // position orders use (Game1.Commanding.cs NextProvisionalBuoyId), the
        // port stand-in for native's per-mission GenerateNewBuoyID (Igc/igc.h:1921
        // buoyID=NA default → Igc/buoyigc.cpp:58 → Igc/missionigc.h:852-855).
        // NOT a hard-coded 0: two consecutive gotos from this client must carry
        // distinct ids so each stays a distinct entry in every receiver's
        // (sender, id) buoy provenance table (ClientWorld.Orders.cs
        // _senderBuoys, P1137/P1145). No local RegisterCommandBuoy here: native
        // keeps the sender's own buoy object because the sender's own ship
        // processes its own order through the local chat echo
        // (clintlib/clintlib.cpp:2463-2470, wire self-echo skipped at
        // clintlib/appmsg.cpp:2667) — in the port the own-ship autopilot below
        // flies the CLUSTER (TargetKind.Cluster), no command slot ever names
        // this buoy, and the server's relay of the self-addressed CHATBUOY
        // (Server.Lobby.cs SelectChatTargets Individual → the addressed peer IS
        // the sender) already registers it under own provenance when it comes
        // back (ClientWorld.Callbacks.cs ReceiveChat(ChatBuoy) →
        // RegisterCommandBuoy; Orders.cs BuoySender maps MyShipId → Na). The
        // browser position path registers for the opposite reason — ITS autopilot
        // flies TargetKind.Buoy and must resolve the buoy every frame
        // (Game1.Sectors.cs FlyToWaypoint); this path has no such lookup.
        var db = Rendering.StarmapClick.BuildClusterGotoBuoy(clusterId, NextProvisionalBuoyId());
        _session.SendChatBuoy("goto", ChatTarget.Individual, ownShip, db);
        Console.WriteLine($"[monogame] goto order: own ship {ownShip} -> sector {clusterId} (CHATBUOY c_buoyCluster)");

        // P541 — the goto must actually FLY the player. The own ship is flown by
        // the CLIENT (P508 local sim), so a server-side GotoPlan would fight the
        // local sim (measured: a native-pose client pins the server's gotoing ship
        // at spawn, never reaching the target). Faithful to native — where the
        // client receives its own c_cidGoto and its own autopilot flies the ship
        // (clintlib command receipt, clintlib.cpp:3711) — this engages the CLIENT
        // autopilot (P524) toward the target cluster, with warp-path routing to
        // its sector via ClusterGraph.FindShortestPath + StarmapGotoRouter.
        // EngageAutopilotToward plays the engage sound and refreshes the HUD title.
        string name = "";
        lock (_session.Gate)
            if (_session.World.Clusters.TryGetValue(clusterId, out var dc)) name = dc.Name;
        EngageAutopilotToward(new AutopilotTarget(TargetKind.Cluster, clusterId, name), "starmap goto:");
    }

    /// <summary>
    /// P481 — the game-over screen's Back action, mirroring native
    /// <c>GameOverScreen::OnButtonBack</c> (gameoverscreen.cpp:609-625).
    /// Branches on the real mission stage (resolved headlessly by
    /// <see cref="State.GameOverBackPlanner"/>):
    /// <list type="bullet">
    /// <item>stage Over → <b>leave the mission</b>: LOG OFF (the port's only
    /// client-initiated leave) and return to the server browser. The outer
    /// mission-list lobby after leaving is out of scope (P481).</item>
    /// <item>otherwise → <b>team lobby</b>: clear <c>GameOverResult</c> and show
    /// the ready-check overlay (player re-seated on an active side after a P480
    /// rotation; ready cleared) or the side-select overlay (an eliminated P455b
    /// side, inactive sides excluded) so the player can request a still-active
    /// side.</item>
    /// </list>
    /// Reads world state under the session lock; the state-machine transition
    /// happens on the single rendering/input thread.</summary>
    private bool _rcAnotherWasDown;

    private void AskForNewMatch()
    {
        Console.WriteLine("[monogame] game-over: asks for one more match");
        _session.SendStartGame();
    }

    /// <summary>The server said that it holds after its single match, and no countdown runs yet.</summary>
    private bool NewMatchOffered()
    {
        if (_frame.Countdown is not null) return false;
        lock (_session.Gate) return _session.World.Events.Chats.Any(Allegiance.Core.Wire.SingleMatchNotice.Is);
    }

    private void HandleGameOverBack()
    {
        int? stage;
        bool ownSideActive, inTeamLobby;
        lock (_session.Gate)
        {
            var w = _session.World;
            stage = w.Mission?.Stage;
            short? mySide = w.MySideId;
            ownSideActive = w.IsSideActive(mySide ?? -1);
            // P864b — a player on no side (team lobby / not yet seated) is in the
            // team lobby and lands in the side-select picker to request a side.
            inTeamLobby = mySide is null or -2;
        }

        switch (State.GameOverBackPlanner.Plan(stage, ownSideActive, inTeamLobby))
        {
            case State.GameOverBackAction.LeaveMission:
                if (_skirmish?.Options.HostLan == true) { StopSkirmish(); break; }
                Console.WriteLine("[monogame] game-over Back: stage Over -> leave mission (LOG OFF)");
                // P789 — leaving at game over latches the recorder summary.
                CaptureSessionPerformance();
                _session.SendLogoff();
                _state = ClientState.Lobby;
                break;

            case State.GameOverBackAction.TeamLobbyReadyCheck:
                Console.WriteLine("[monogame] game-over Back: team lobby (ready-check for the next game)");
                _session.World.ClearGameOver();
                _state = ClientState.ReadyCheck;
                break;

            case State.GameOverBackAction.TeamLobbySideSelect:
                Console.WriteLine("[monogame] game-over Back: team lobby (side-select - eliminated side)");
                _session.World.ClearGameOver();
                _sideSelectFromGameOver = true;
                _sideSelectIndex = 0;
                _state = ClientState.SideSelect;
                break;
        }
    }

    /// <summary>P752 — the game-over tables' current sort states (native
    /// <c>m_nPlayerSort</c>/<c>m_bPlayerSortReverse</c> and the side twins,
    /// gameoverscreen.cpp:70-77). Native's constructor ends with the player
    /// table on Score REVERSED (descending, high scores on top — it calls
    /// <c>OnButtonBarStats(5)</c> twice) and the side table on Kills fresh
    /// (ascending, low kills on top — a single <c>OnButtonBarStatsSide(6)</c>);
    /// the port defaults to those exact states.</summary>
    private Rendering.GameOverTablesLayout.PlayerSort _gameOverPlayerSort =
        new(Rendering.GameOverTablesLayout.PlayerColumn.Score, Reverse: true);
    private Rendering.GameOverTablesLayout.SideSort _gameOverSideSort =
        new(Rendering.GameOverTablesLayout.SideColumn.Kills, Reverse: false);
    private bool _gameOverHeaderClickWasDown;

    /// <summary>P752 — column-header clicks on the game-over tables (native
    /// <c>OnButtonBarStats</c>/<c>OnButtonBarStatsSide</c>,
    /// gameoverscreen.cpp:840-874,922-956). A fresh click on a data column sorts
    /// by it ascending (low values on top); clicking the same column again
    /// reverses it to descending; clicking the position column re-applies the
    /// current sort. The hit rects come from
    /// <see cref="Rendering.GameOverScreenRenderer"/>'s last draw.</summary>
    private void HandleGameOverTableClick()
    {
        var mouse = PageMouse(ReadProofMouse());
        bool down = mouse.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed;
        bool edge = down && !_gameOverHeaderClickWasDown;
        _gameOverHeaderClickWasDown = down;
        ScrollGameOverList(mouse.ScrollWheelValue);
        if (!edge) return;

        if (_gameOverScreenRenderer.LastNewMatchButtonRect.Contains(mouse.X, mouse.Y))
        {
            AskForNewMatch();
            return;
        }
        if (_gameOverScreenRenderer.LastBackButtonRect.Contains(mouse.X, mouse.Y))
        {
            HandleGameOverBack();
            return;
        }
        foreach (var (column, rect) in _gameOverScreenRenderer.LastSideHeaderRects)
        {
            if (rect.Contains(mouse.X, mouse.Y))
            {
                _gameOverSideSort = Rendering.GameOverTablesLayout.ClickSideColumn(_gameOverSideSort, column);
                Console.WriteLine($"[monogame] game-over side table sort -> {column} (reverse={_gameOverSideSort.Reverse})");
                return;
            }
        }
        foreach (var (column, rect) in _gameOverScreenRenderer.LastPlayerHeaderRects)
        {
            if (rect.Contains(mouse.X, mouse.Y))
            {
                _gameOverPlayerSort = Rendering.GameOverTablesLayout.ClickPlayerColumn(_gameOverPlayerSort, column);
                Console.WriteLine($"[monogame] game-over player table sort -> {column} (reverse={_gameOverPlayerSort.Reverse})");
                return;
            }
        }
    }

    /// <summary>The name of this player in the result table: from the own ship, or the last one that was known.</summary>
    private string? OwnResultName()
    {
        lock (_session.Gate)
            if (_session.World.Ships.TryGetValue(_session.World.MyShipId ?? -1, out var own) && own.CharacterName is { Length: > 0 } name)
                _ownResultName = name;
        return _ownResultName;
    }
    private string? _ownResultName;

    private object? _gameOverListOf;   // the result whose list is scrolled: a new match starts at the top
    private int _gameOverWheel;
    private bool _gameOverPageUp, _gameOverPageDown;

    /// <summary>The wheel and the chat's page keys move the pilots of the result table.</summary>
    private void ScrollGameOverList(int wheel)
    {
        var list = _gameOverScreenRenderer;
        var keys = Microsoft.Xna.Framework.Input.Keyboard.GetState();
        bool up = ActionDown(keys, "ChatPageUp"), down = ActionDown(keys, "ChatPageDown");
        object? result = _session.World.GameOverResult;
        if (!ReferenceEquals(result, _gameOverListOf)) { _gameOverListOf = result; list.PlayerListFirst = 0; }
        else
        {
            list.PlayerListFirst -= Math.Sign(wheel - _gameOverWheel) * 3;
            if (up && !_gameOverPageUp) list.PlayerListFirst -= list.PlayerListVisible;
            if (down && !_gameOverPageDown) list.PlayerListFirst += list.PlayerListVisible;
        }
        _gameOverWheel = wheel; _gameOverPageUp = up; _gameOverPageDown = down;
    }

    /// <summary>Drive the post-connect side-select screen. We sit here (no ship)
    /// until the server seats us after we send FM_C_POSITIONREQ(39); the moment
    /// SET_CLUSTER assigns us a ship (<see cref="ClientWorld.MyShipId"/> is set),
    /// transition to the pre-flight ReadyCheck screen (P282) — NOT straight to
    /// Flying: the mission only starts once every occupied side is
    /// aggregate-ready, so the player must toggle ready first.
    /// <para>P481 — when entered from the game-over Back on an <b>eliminated</b>
    /// side (<see cref="_sideSelectFromGameOver"/>), the player already owns a
    /// (dead) ship, so the exit condition is not "MyShipId set" but "seated on
    /// an ACTIVE side". The picker excludes inactive sides
    /// (<see cref="Rendering.SideSelectLayout.SelectableSideIds"/>) so an
    /// eliminated side can't be re-picked.</para></summary>
    private void UpdateSideSelect(KeyboardState ks)
    {
        // P306 — headless capture auto-seats on side 0 (where all the stress
        // bots live) instead of waiting for a human to pick a side, so the video
        // starts promptly. (The server's auto-seat is opt-in/off by default, P763.)
        // P785 — the training launch auto-seats the same way: native StartTraining
        // goes straight to ScreenIDCombat (WinTrek.cpp:7401-7421); the embedded-host
        // mission is already Stage=Started, so once seated ready-check releases
        // immediately into flight.
        if (_trainingAutoJoin)
        {
            if (_session.World.MyShipId is not null) { _state = ClientState.ReadyCheck; return; }
            if (!_trainingSideRequested && _session.World.SideRoster?.Sides.Length > 0)
            {
                _trainingSideRequested = true;
                _session.SendPositionReq(0);
                Console.WriteLine("[training] auto side-select -> side 0");
            }
            return;
        }
        if (_skirmish is not null)
        {
            if (_session.World.MySideId == _skirmish.PlayerSide) { _state = ClientState.ReadyCheck; return; }
            if (!_skirmishSideRequested && _session.World.SideRoster?.Sides.Length > 0)
            {
                _skirmishSideRequested = true;
                _session.SendPositionReq(_skirmish.PlayerSide ?? 0);
            }
            if (_scoutStart is not null)   // SS2 — a start that needs no key must not end on a screen without one
            {
                if (_skirmishSeatAskedAt == 0) _skirmishSeatAskedAt = _nowSeconds;
                if (_skirmishSideRequested && _session.LastPositionRefusal is not null) GiveUpSkirmishSeat("Your side had no free place, so the match did not start for you.");
                else if (_nowSeconds - _skirmishSeatAskedAt > SkirmishSeatPatienceSeconds) GiveUpSkirmishSeat("The server gave you no place on your side in time. Try again.");
            }
            return;
        }
        if (_captureSpec is not null)
        {
            if (_session.World.MyShipId is not null)
            {
                _state = ClientState.ReadyCheck;
                return;
            }
            var rosterCap = _session.World.SideRoster;
            if (rosterCap?.Sides.Length > 0 && !_capSideRequested)
            {
                _capSideRequested = true;
                short sideCap = rosterCap.Sides[0].SideId;
                _session.SendPositionReq(sideCap);
                Console.WriteLine($"[capture] auto side-select -> side {sideCap}");
            }
            return;
        }

        var world = _session.World;

        bool admitted;
        lock (_session.Gate)
            admitted = State.LobbyScreenState.CanLeaveSideSelection(world, _sideSelectFromGameOver);
        if (admitted)
        {
            _sideSelectFromGameOver = false;
            _state = ClientState.ReadyCheck;
            return;
        }

        // P572 — --auto-side: request the side as soon as the roster is known
        // (a one-shot). No server fallback: P763 makes auto-seat opt-in and off
        // by default (native waits for POSITIONREQ).
        ApplyAutoProofSideSelect();

        // Picker over the ACTIVE (selectable) sides only (P481): an eliminated /
        // inactive side is excluded so it can't be re-picked.
        var selectable = Rendering.SideSelectLayout.SelectableSideIds(world.SideRoster, world.IsSideActive);
        int count = selectable.Length;

        // P501 — gamepad DPAD / A act as Up / Down / Confirm alongside the keys
        // (all-false on desktop without a connected pad).
        var nav = GamePadNavNow();

        bool up = ActionDown(ks, "MenuUp") || nav.Up;
        if (up && !_ssUpWasDown && count > 0)
            _sideSelectIndex = (_sideSelectIndex - 1 + count) % count;
        _ssUpWasDown = up;

        bool down = ActionDown(ks, "MenuDown") || nav.Down;
        if (down && !_ssDownWasDown && count > 0)
            _sideSelectIndex = (_sideSelectIndex + 1) % count;
        _ssDownWasDown = down;

        bool enter = ActionDown(ks, "MenuConfirm") || nav.Accept;
        bool space = ActionDown(ks, "MenuSelect") || nav.Accept;
        if (count > 0 && (enter && !_ssEnterWasDown || space && !_ssSpaceWasDown))
        {
            int sel = _sideSelectIndex % count;
            short sideId = selectable[sel];
            RequestSideSelectSide(sideId);
        }
        _ssEnterWasDown = enter;
        _ssSpaceWasDown = space;

        bool r = ActionDown(ks, "RandomizeTeams");
        if (r && !_ssRWasDown && _session.World.AmMissionOwner)
        {
            Console.WriteLine("[monogame] side-select: mission owner -> RANDOMIZE_TEAMS");
            _session.SendRandomizeTeams();
        }
        _ssRWasDown = r;

        // P501 — touch: a tap on a side row selects AND confirms it (the same
        // SendPositionReq the Enter/A key path sends), so a phone can pick a side
        // without a keyboard or pad.
        if (TouchAvailable() && count > 0)
        {
            var vp = PageViewport;
            foreach (var (tx, ty) in PageTaps())
            {
                int idx = Rendering.PreFlightTaps.SideBand(vp.Width, vp.Height, count, tx, ty);
                if (idx < 0) continue;
                _sideSelectIndex = idx;
                short sideId = selectable[idx % count];
                RequestSideSelectSide(sideId);
                return;
            }
        }
    }

    /// <summary>
    /// P764 — one team-row activation on the pre-game team screen: native's
    /// <c>OnTeamClicked</c> / <c>OnTeamDoubleClicked</c> play
    /// <c>mouseclickSound</c> when a team row is clicked, and the double-click
    /// joins the team (<c>OnButtonJoin</c>, teamscreen.cpp:2206-2222). The
    /// port's side-select row confirm is the team-row click (its join is the
    /// POSITIONREQ the screen sends), so the same cue rides the request
    /// (SIM-0334/0335).
    /// </summary>
    private void RequestSideSelectSide(short sideId)
    {
        UiSounds?.PlayMapClick();   // native mouseclickSound, teamscreen.cpp:2209/2217
        Console.WriteLine($"[monogame] side-select: requesting side {sideId}");
        // Explicit Join releases manual AFK (teamscreen.cpp:2915-2916).
        if (_playerActivity.ManualAfk && _session.Ack is { } ack)
        {
            _playerActivity.ClearManualAfk(); _ownReady = true;
            _session.SendPlayerReady(true, _session.World.MyShipId ?? _session.World.JoinedShipId ?? ack.ShipID);
        }
        _session.SendPositionReq(sideId);
    }

    /// <summary>Render the post-connect side-select overlay from the current
    /// SIDE_ROSTER snapshot and the highlighted roster index.
    /// <para>P864d — the same overlay is the port's TEAM SCREEN once the local
    /// player is in the mission: it now also lists the team lobby's members by
    /// name (native lists the lobby side as a team row plus its members in the
    /// player list, <c>WinTrek/teamscreen.cpp:1330-1335,380,470-510</c>). The
    /// names come from the normal player-info traffic
    /// (<see cref="ClientWorld.TeamLobbyMembers"/>), the count from the
    /// SIDE_ROSTER snapshot (P864b).</para></summary>
    private void DrawSideSelect()
    {
        using var page = PageScale();
        IReadOnlyList<Rendering.SideSelectLayout.Row> rows;
        lock (_session.Gate)
        {
            var world = _session.World;
            var lobby = world.TeamLobbyMembers()
                .Select(m => new Rendering.SideSelectLayout.LobbyMember(
                    m.Name, m.IsSelf, m.RequestingSideId is not null))
                .ToArray();
            string ownName = "you";
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own)
                && !string.IsNullOrWhiteSpace(own.CharacterName))
                ownName = own.CharacterName!;
            bool ownRequestPending = world.MyShipId is { } mine
                && world.PendingPositionRequests.Any(r => r.ShipId == mine);
            // P864d — per-team counts are the client's running per-side human
            // counts (native MissionInfo::SideNumPlayers), not the join-time
            // SIDE_ROSTER snapshot; a peer with no player table yet falls back to
            // the roster record's count.
            int LivePlayerCount(short side) => world.SideHumanCount(side)
                ?? world.SideRoster?.Sides.FirstOrDefault(s => s.SideId == side).PlayerCount ?? 0;
            rows = Rendering.SideSelectLayout.Build(
                world.SideRoster, _sideSelectIndex, world.AmMissionOwner,
                world.IsSideActive, SideCivName, lobby,
                world.MySideId == ClientWorld.SideTeamLobby, ownName, ownRequestPending,
                LivePlayerCount)
                .Concat(Rendering.LobbyStatusLayout.Build(world)
                .Select(text => new Rendering.SideSelectLayout.Row(Rendering.SideSelectLayout.Kind.Info, text))).ToArray();
        }
        // P1042c — the side-select panel goes through the screen-chrome boundary; the
        // frame carries the resolved panel/row boxes and every run at its own anchor.
        DrawLobbyPanel(Rendering.Screens.PanelScreenFrames.SideSelectFrame(
            rows, PageViewport, _hudSmall, _hudBig, backdrop: !DrawFactionLobby()));
    }

    /// <summary>P802 — a side's civilization name for the side-select roster
    /// (resolved from the mission core against the roster's civ id), or null
    /// before the core/roster are known.</summary>
    private string? SideCivName(short sideId)
    {
        var world = _session.World;
        if (world.SideRoster is not { } roster || world.MissionCore is not { } core) return null;
        foreach (var record in roster.Sides)
            if (record.SideId == sideId)
                return core.Civilizations.TryGetValue(record.CivId, out var civ) ? civ.Name : null;
        return null;
    }

    /// <summary>Drive the READY-CHECK screen (shown once seated, before the
    /// mission starts). The server holds the mission at NotStarted until every
    /// occupied side is aggregate-ready (P180 TryAutoStart); here the player
    /// toggles their own ready flag (Y), which sends a real PLAYER_READY(45)
    /// — the exact thing the old auto-ready hack faked. Each team commander can toggle team ready
    /// (O, FORCE_TEAM_READY(47)); remain here through the countdown until the
    /// authoritative mission stage becomes Started.</summary>
    private void UpdateReadyCheck(KeyboardState ks)
    {
        var world = _session.World;

        // P306 — headless capture: auto-ready once seated, then force the
        // ReadyCheck→Flying handoff after a short grace even if the server
        // never re-broadcasts a start countdown to a join-after-start client.
        if (_captureSpec is not null)
        {
            if (!_capReadySent && world.MyShipId is { } cpid)
            {
                _capReadySent = true;
                _capReadyWallMs = Environment.TickCount64;
                _session.SendPlayerReady(true, cpid);
                Console.WriteLine($"[capture] auto-ready PLAYER_READY ship {cpid}");
            }
            if (world.CountdownStartLocalMs is not null)
            {
                Console.WriteLine("[capture] ready-check: countdown began -> flying");
                _state = ClientState.Flying;
                return;
            }
            if (_capReadySent && !_capFlyForced &&
                Environment.TickCount64 - _capReadyWallMs >= 2000)
            {
                _capFlyForced = true;
                _state = ClientState.Flying;
                Console.WriteLine("[capture] ready-check: forced -> flying (2s grace)");
            }
            return;
        }

        // P309 — the server now reports the mission's REAL stage, including a
        // MISSION_STAGE(37) Started broadcast the moment the mission truly starts
        // (CompleteStartCountdown). A peer who joined during the pre-game hold or
        // countdown never received the countdown-began SET_START_TIME broadcast
        // (it went out to the peers present at that moment, before this peer
        // joined), so CountdownStartLocalMs stays null for them; the stage
        // reaching Started is the reliable, server-authoritative "the game is
        // live" signal that releases them into Flying. This is the client half of
        // the P309 stage fix: the local flight simulation is gated on MissionStage
        // reaching Started (the same stage the server's pre-game hold enforces),
        // closing the mid-countdown / late-join gap the old SET_START_TIME-only
        // handoff left open.
        //
        // P522 — the ONLY release is STAGE_STARTED. Previously a normal pre-game
        // peer (present when the countdown began) exited on countdown-began
        // (STAGE_STARTING) and started flying while the server's P180 gate was
        // still dropping every SHIP_UPDATE as "pregame" (mission not Started), so
        // the first accepted update after the true start was ~1.26 km off, got
        // rejected, and SHIP_RESET snapped the ship back to the start point —
        // the repeated first-dock-teleport cycle. Native holds the player through
        // the countdown (STAGE_STARTING shows the countdown, ship held) and only
        // enters the game at STAGE_STARTED (appmsg.cpp:2330-2346 → OnEnterMission
        // → screen(ScreenIDCombat)). The countdown is surfaced on the ReadyCheck
        // screen while held (DrawReadyCheck), and the hold releases here — the
        // instant the mission is Started — so the client's first SHIP_UPDATE is
        // always accepted (zero pregame drops, no first-launch SHIP_RESET).
        if (world.Mission?.Stage == (int)MissionStage.Started)
        {
            if (ScoutStartHoldsReadyScreen()) return;   // SS2
            Console.WriteLine("[monogame] ready-check: mission stage -> Started, entering flying");
            _state = ClientState.Flying;
            return;
        }

        if (world.MyShipId is not { } pid) return;   // not seated yet (shouldn't happen)

        // P572 — --auto-ready: send PLAYER_READY(true) once seated (one-shot).
        ApplyAutoProofReadyCheck();

        // Native preserves individual AFK through rotation; the server's join
        // snapshot carries it. Only the explicit proof mode re-readies itself.
        _readyConfirmedShip = pid;

        // P853b — the host-editing panes own the keyboard while open, exactly
        // like native's modal popups: the team-settings dialog is an IPopup that
        // takes focus (teamscreen.cpp:986-991) and the settings screen replaces
        // the lobby. Everything below — the ready toggle, team-ready, the lobby
        // config keys, the chat target, the civ picker — is suppressed for that
        // frame, so no host key can leak into a typed name or a changed setting.
        if (_teamNameEditing)
        {
            HandleTeamNameEditKeys(ks);
            return;
        }
        if (_settingsForm is not null)
        {
            HandleMissionSettingsKeys(ks);
            return;
        }

        // P501 — gamepad: A toggles ready (confirm), X toggles the commander's team-ready flag
        // (all-false on desktop without a connected pad).
        var nav = GamePadNavNow();

        bool y = ActionDown(ks, "ReadyToggle") || nav.Accept;
        if (y && !_rcYWasDown)
        {
            SetManualPlayerReady(!_ownReady, pid);
            Console.WriteLine($"[monogame] ready-check: toggled own ready -> {_ownReady} (PLAYER_READY ship {pid})");
        }
        _rcYWasDown = y;

        bool another = ActionDown(ks, "PlayAnotherMatch");
        if (another && !_rcAnotherWasDown && NewMatchOffered()) AskForNewMatch();
        _rcAnotherWasDown = another;

        bool o = ActionDown(ks, "ForceReady") || nav.X;
        if (o && !_rcOWasDown) ToggleTeamReady();
        _rcOWasDown = o;

        // P864d — native's TEAM SCREEN buttons for the other two privileged
        // messages (both on the team lobby, both gated on the pre-start stage):
        // the mission owner's Randomize (teamscreen.cpp:1554-1573 button row;
        // FM_C_RANDOMIZE_TEAMS, FedSrv.CPP:6964-6985) and the team leader's
        // Accept of a lobby player's pending join request
        // (teamscreen.cpp:2998-3013 -> FM_C_POSITIONACK accepted).
        bool rnd = ActionDown(ks, "RandomizeTeams");
        if (rnd && !_rcRWasDown)
        {
            bool canRandomize;
            lock (_session.Gate)
                canRandomize = world.AmMissionOwner
                    && world.Mission is { Stage: (int)MissionStage.NotStarted };
            if (canRandomize)
            {
                Console.WriteLine("[monogame] ready-check: mission owner -> RANDOMIZE_TEAMS");
                _session.SendRandomizeTeams();
            }
        }
        _rcRWasDown = rnd;

        bool acceptRequest = ActionDown(ks, "AcceptJoinRequest");
        if (acceptRequest && !_rcAWasDown)
        {
            short? requestShip = null;
            short acceptSide = -1;
            lock (_session.Gate)
            {
                if (world.IsTeamLeader && world.MySideId is { } ownSide)
                {
                    acceptSide = ownSide;
                    foreach (var request in world.PendingPositionRequests)
                        if (request.SideId == ownSide) { requestShip = request.ShipId; break; }
                }
            }
            if (requestShip is { } ship)
            {
                Console.WriteLine($"[monogame] ready-check: leader accepts lobby request ship {ship} into side {acceptSide} (POSITIONACK)");
                _session.SendPositionAck(ship, acceptSide, accepted: true);
            }
        }
        _rcAWasDown = acceptRequest;

        // P806 — the team lobby's chat pane (native TeamScreen hosts the same
        // ChatListPane, teamscreen.cpp:1214/1455): TAB steps the chat-target
        // button set (Everyone → Team → Leaders, the last one only for the side's
        // team leader — the native OnButtonBarChat cases, teamscreen.cpp:3082-3118)
        // and each step re-applies the native channel list
        // [target, Individual, IndividualNoFilter, Admin]. The pane itself is
        // drawn by DrawReadyCheckChat.
        if (!_lobbyChatChannelsApplied)
        {
            ApplyChatPaneFilter();
            _lobbyChatChannelsApplied = true;
        }
        bool rcChatTab = ActionDown(ks, "CycleChatTarget");
        if (rcChatTab && !_rcChatTabWasDown && !_civPickerOpen)
        {
            _lobbyChatTarget = Rendering.ChatTargetLogic.NextLobby(_lobbyChatTarget, IsTeamLobbyLeader());
            ApplyChatPaneFilter();
            Console.WriteLine($"[monogame] ready-check: lobby chat target -> {_lobbyChatTarget} ({ChatPaneFilterLabel()})");
        }
        _rcChatTabWasDown = rcChatTab;

        // P761 — the team lobby's configuration controls (native's button row,
        // teamscreen.cpp:1554-1573): the visibility/enable matrix in
        // LobbyScreenState.BuildTeamControls decides whether the key fires at
        // all (a hidden/disabled control does nothing, exactly like native's
        // SetHidden/SetEnabled), and the toggle sends the same message native's
        // button posts (teamscreen.cpp:2795-2815).
        var controls = State.LobbyScreenState.BuildTeamControls(world, world.MySideId);
        bool aaKey = ActionDown(ks, "AutoAcceptToggle");
        if (aaKey && !_aaKeyWasDown)
        {
            if (controls.AutoAccept.Visible && controls.AutoAccept.Enabled && world.MySideId is { } aaSide)
            {
                bool enable = !controls.AutoAccept.Checked;
                _session.SendAutoAccept(aaSide, enable);
                Console.WriteLine($"[monogame] ready-check: AUTO_ACCEPT fAutoAccept={enable} iSide={aaSide}");
            }
        }
        _aaKeyWasDown = aaKey;

        bool llKey = ActionDown(ks, "LockLobbyToggle");
        if (llKey && !_llKeyWasDown)
        {
            if (controls.LockLobby.Visible && controls.LockLobby.Enabled)
            {
                bool fLock = !world.LobbyLocked;
                _session.SendLockLobby(fLock);
                Console.WriteLine($"[monogame] ready-check: LOCK_LOBBY fLock={fLock}");
            }
        }
        _llKeyWasDown = llKey;

        bool lsKey = ActionDown(ks, "LockSidesToggle");
        if (lsKey && !_lsKeyWasDown)
        {
            if (controls.LockSides.Visible && controls.LockSides.Enabled)
            {
                bool fLock = !world.SidesLocked;
                _session.SendLockSides(fLock);
                Console.WriteLine($"[monogame] ready-check: LOCK_SIDES fLock={fLock}");
            }
        }
        _lsKeyWasDown = lsKey;

        // P802 — the side's team leader changes the side's civilization while the
        // mission has not started. Native's picker is the TEAM SETTINGS dialog's
        // civilization combo (teamscreen.cpp:860-1104) which posts
        // FM_CS_CHANGE_TEAM_CIV(51) from OnCivChosen (:3049-3065); the server
        // admits it only from the side's leader at STAGE_NOTSTARTED
        // (FedSrv.CPP:7344-7366). Everyone else sees the civ read-only.
        bool civCanPick;
        lock (_session.Gate) civCanPick = State.TeamCivPicker.CanPick(world);
        if (!civCanPick) _civPickerOpen = false;   // the game started / lost leadership
        bool civKey = ActionDown(ks, "CivPicker");
        if (civKey && !_civOpenWasDown && civCanPick)
        {
            _civPickerOpen = !_civPickerOpen;
            if (_civPickerOpen)
            {
                lock (_session.Gate) _civPickerIndex = Rendering.TeamCivPickerLayout.InitialIndex(world);
                Console.WriteLine("[monogame] ready-check: civilization picker opened (team leader, STAGE_NOTSTARTED)");
            }
        }
        _civOpenWasDown = civKey;

        if (_civPickerOpen)
        {
            IReadOnlyList<State.TeamCivPicker.Option> civOptions;
            lock (_session.Gate) civOptions = State.TeamCivPicker.Options(world.MissionCore);
            int civCount = civOptions.Count;
            bool civUp = ActionDown(ks, "MenuUp") || nav.Up;
            if (civUp && !_civUpWasDown && civCount > 0)
                _civPickerIndex = State.TeamCivPicker.Move(_civPickerIndex, -1, civCount);
            _civUpWasDown = civUp;
            bool civDown = ActionDown(ks, "MenuDown") || nav.Down;
            if (civDown && !_civDownWasDown && civCount > 0)
                _civPickerIndex = State.TeamCivPicker.Move(_civPickerIndex, 1, civCount);
            _civDownWasDown = civDown;

            bool civConfirm = ActionDown(ks, "MenuConfirm") || ActionDown(ks, "MenuSelect");
            bool civBack = ActionDown(ks, "MenuBack");
            if (civBack) _civPickerOpen = false;
            else if ((civConfirm && !_civConfirmWasDown) && civCount > 0)
            {
                var option = civOptions[((_civPickerIndex % civCount) + civCount) % civCount];
                short? currentCiv;
                short pickSide;
                lock (_session.Gate)
                {
                    currentCiv = State.TeamCivPicker.CurrentCivId(world);
                    pickSide = world.MySideId!.Value;
                }
                var (civId, random) = State.TeamCivPicker.Request(option, currentCiv);
                _session.SendChangeTeamCiv(pickSide, civId, random);
                _civPickerOpen = false;
                Console.WriteLine($"[monogame] ready-check: CHANGE_TEAM_CIV side {pickSide} civ {civId} random={random} (option '{option.Name}')");
            }
            _civConfirmWasDown = civConfirm;
        }

        // P853b — the TEAM NAME edit: a small affordance on this pane, shown only
        // to the side's own team leader while the mission has not started, team
        // settings are unlocked and the game is not a squad game (native's
        // button visibility/enable rules, teamscreen.cpp:1592-1594, plus the
        // server's own gate, FedSrv.CPP:7433-7436). TeamNameEditLayout already
        // renders the "why not" line for a leader who cannot edit, so a click can
        // never vanish silently.
        bool teamNameCanEdit;
        lock (_session.Gate) teamNameCanEdit = State.TeamNameEdit.CanEdit(world);
        bool tnKey = ActionDown(ks, "TeamNameEdit");
        if (tnKey && !_teamNameKeyWasDown && teamNameCanEdit && !_civPickerOpen)
        {
            _teamNameEditing = true;
            _teamNameError = null;
            _teamNameBuffer.Clear();
            // Prefill with the live name, exactly like native's UpdateNameAndSquad
            // (teamscreen.cpp:967-973) — the edit pane opens showing the current
            // name, not an empty box.
            lock (_session.Gate) _teamNameBuffer.Append(State.TeamNameEdit.CurrentName(world));
            Console.WriteLine($"[monogame] ready-check: TEAM NAME edit OPEN ('{_teamNameBuffer}')");
        }
        _teamNameKeyWasDown = tnKey;

        // P853b — the GAME SETTINGS form: owner-only, STAGE_NOTSTARTED (native's
        // bCanChangeSettings, teamscreen.cpp:1585-1589; FedSrv.CPP:7560).
        bool msKey = ActionDown(ks, "MissionSettings");
        if (msKey && !_settingsKeyWasDown && !_civPickerOpen)
        {
            State.MissionSettingsForm? form;
            lock (_session.Gate)
            {
                form = State.MissionSettingsForm.TryOpen(world);
                form?.CaptureSideActivity(world);
            }
            if (form is not null)
            {
                _settingsForm = form;
                _settingsError = null;
                Console.WriteLine($"[monogame] ready-check: GAME SETTINGS open (owner, STAGE_NOTSTARTED) — teams {form.Draft.NTems}/{form.MaxTeams}, lives {form.Draft.ILives}, maxPerTeam {form.Draft.NMaxPlayersPerTeam}");
            }
            else
            {
                Console.WriteLine("[monogame] ready-check: GAME SETTINGS refused — the mission owner only, before the start");
            }
        }
        _settingsKeyWasDown = msKey;

        // P501 — touch: tap the big READY/UNREADY button to toggle; the commander taps
        // FORCE READY to toggle their team-ready flag.
        if (TouchAvailable())
        {
            var vp = PageViewport;
            var toggle = Rendering.PreFlightTaps.ReadyToggleRect(vp.Width, vp.Height);
            var force = Rendering.PreFlightTaps.ForceReadyRect(vp.Width, vp.Height);
            foreach (var (tx, ty) in PageTaps())
            {
                if (toggle.Contains(tx, ty))
                {
                    SetManualPlayerReady(!_ownReady, pid);
                    Console.WriteLine($"[monogame] ready-check: tapped toggle -> {_ownReady} (PLAYER_READY ship {pid})");
                    return;
                }
                if (force.Contains(tx, ty))
                {
                    ToggleTeamReady();
                    return;
                }
            }
        }
    }

    private void ToggleTeamReady()
    {
        State.LobbyScreenState.ForceReadyAction? action;
        lock (_session.Gate)
            action = State.LobbyScreenState.ToggleTeamReady(_session.World, _ownReady);
        if (action is not { } a) return;
        _session.SendForceTeamReady(a.ForceReady, a.SideId);
        if (a.ReadySelf)
        {
            _playerActivity.ClearManualAfk();
            _ownReady = true;
            _session.SendPlayerReady(true, a.ShipId);
        }
    }

    /// <summary>P853b — one frame of the TEAM NAME edit (native's
    /// <c>TeamSettingsDialogPopup</c> keyboard behaviour, teamscreen.cpp:1012-1029):
    /// the edit control owns typed text (fed by <see cref="OnTextInput"/>),
    /// Backspace deletes, Enter is <c>OnButtonOk</c> → <c>FM_CS_SET_TEAM_INFO</c>
    /// with <c>squadID = NA</c> + the typed name (:1035-1082), Esc is
    /// <c>OnButtonCancel</c> (:1085-1093). A refused edit keeps the pane open and
    /// shows why.</summary>
    private void HandleTeamNameEditKeys(KeyboardState ks)
    {
        var world = _session.World;

        // Losing the right to edit closes the pane without sending anything —
        // native dismisses the dialog when team settings lock
        // (teamscreen.cpp:935-936) and when the local player leaves the side
        // (:940-951).
        bool canEdit;
        lock (_session.Gate) canEdit = State.TeamNameEdit.CanEdit(world);
        if (!canEdit)
        {
            _teamNameEditing = false;
            _teamNameBuffer.Clear();
            _teamNameError = null;
            Console.WriteLine("[monogame] ready-check: TEAM NAME edit closed (no longer permitted)");
            return;
        }

        bool esc = ActionDown(ks, "CancelChat");
        if (esc && !_teamNameEscWasDown)
        {
            _teamNameEditing = false;
            _teamNameBuffer.Clear();
            _teamNameError = null;
            Console.WriteLine("[monogame] ready-check: TEAM NAME edit cancelled");
        }
        _teamNameEscWasDown = esc;

        bool back = ks.IsKeyDown(XnaKeys.Back);
        if (back && !_teamNameBackWasDown && _teamNameBuffer.Length > 0)
            _teamNameBuffer.Length -= 1;
        _teamNameBackWasDown = back;

        bool enter = ActionDown(ks, "MenuConfirm");
        if (enter && !_teamNameEnterWasDown && !esc)
        {
            State.TeamNameEdit.Plan plan;
            string? error;
            bool ok;
            lock (_session.Gate)
                ok = State.TeamNameEdit.TryPlan(world, _teamNameBuffer.ToString(), out plan, out error);
            if (!ok)
            {
                // Native shows the problem and keeps the dialog up; an empty name
                // is refused here rather than sent (see State.TeamNameEdit).
                _teamNameError = error;
                Console.WriteLine($"[monogame] ready-check: TEAM NAME edit refused: {error}");
            }
            else
            {
                _session.SendSetTeamInfo(plan.SideId, plan.SquadId, plan.Name);
                Console.WriteLine($"[monogame] ready-check: SET_TEAM_INFO side {plan.SideId} squadID {plan.SquadId} name '{plan.Name}' ({plan.Name.Length} chars)");
                _teamNameEditing = false;
                _teamNameBuffer.Clear();
                _teamNameError = null;
            }
        }
        _teamNameEnterWasDown = enter;
    }

    /// <summary>P853b — one frame of the GAME SETTINGS form: UP/DOWN pick a row,
    /// LEFT/RIGHT step its value (native's combos, newgamescreen.cpp:960-1031),
    /// ENTER/SPACE toggle a checkbox or send, Esc/G close. A send runs the shared
    /// <c>MissionParamsMsg.Invalid(true)</c> first and shows its string instead of
    /// sending — the server <c>TrapHackBoot</c>s an invalid sender
    /// (<c>FedSrv.CPP:7534</c>; native's identical message box,
    /// newgamescreen.cpp:1117-1119).</summary>
    private void HandleMissionSettingsKeys(KeyboardState ks)
    {
        var world = _session.World;
        var form = _settingsForm;
        if (form is null) return;

        // Ownership / stage can lapse while the form is open (the game starts, the
        // owner changes); native closes the screen on those transitions.
        bool canEdit;
        lock (_session.Gate) canEdit = State.MissionSettingsForm.CanEdit(world);
        if (!canEdit)
        {
            _settingsForm = null;
            _settingsError = null;
            Console.WriteLine("[monogame] ready-check: GAME SETTINGS closed (no longer permitted)");
            return;
        }

        bool gKey = ActionDown(ks, "MissionSettings");
        bool esc = ActionDown(ks, "CancelChat");
        bool close = (gKey && !_settingsKeyWasDown) || (esc && !_settingsEscWasDown);
        _settingsKeyWasDown = gKey;
        _settingsEscWasDown = esc;
        if (close)
        {
            _settingsForm = null;
            _settingsError = null;
            Console.WriteLine("[monogame] ready-check: GAME SETTINGS closed");
            return;
        }

        bool up = ActionDown(ks, "MenuUp");
        if (up && !_settingsUpWasDown) form.Move(-1);
        _settingsUpWasDown = up;
        bool down = ActionDown(ks, "MenuDown");
        if (down && !_settingsDownWasDown) form.Move(1);
        _settingsDownWasDown = down;

        // native's combo/checkbox edits: arrows change the value of the row under
        // the cursor, SPACE clicks a checkbox.
        bool left = ActionDown(ks, "MenuLeft");
        if (left && !_settingsLeftWasDown) form.Adjust(form.CursorField, -1);
        _settingsLeftWasDown = left;
        bool right = ActionDown(ks, "MenuRight");
        if (right && !_settingsRightWasDown) form.Adjust(form.CursorField, +1);
        _settingsRightWasDown = right;
        bool space = ActionDown(ks, "MenuSelect");
        if (space && !_settingsSpaceWasDown && State.MissionSettingsForm.IsToggle(form.CursorField))
            form.Adjust(form.CursorField, +1);
        _settingsSpaceWasDown = space;

        bool confirm = ActionDown(ks, "MenuConfirm");
        if (confirm && !_settingsConfirmWasDown)
        {
            MissionParamsMsg plan;
            string? error;
            bool ok;
            lock (_session.Gate) ok = form.TryBuildPlan(world, out plan, out error);
            if (!ok)
            {
                _settingsError = error;
                Console.WriteLine($"[monogame] ready-check: GAME SETTINGS refused: {error} (nothing sent)");
            }
            else
            {
                _session.SendMissionParams(plan);
                _settingsError = null;
                _settingsForm = null;
                Console.WriteLine($"[monogame] ready-check: MISSIONPARAMS sent — teams {plan.NTems}, maxPerTeam {plan.NMaxPlayersPerTeam}, rank {plan.IMinRank}..{plan.IMaxRank}, lives {plan.ILives}, goals conquest {plan.IGoalConquestPercentage}% territory {plan.IGoalTerritoryPercentage}% flags {plan.NGoalFlagsCount} artifacts {plan.NGoalArtifactsCount} kills {plan.NGoalTeamKills} money {plan.FGoalTeamMoney} len {plan.DtGameLength}s, flags FF {plan[MissionParamsMsg.BitAllowFriendlyFire]} AV {plan[MissionParamsMsg.BitAllowAlliedViz]} AR {plan[MissionParamsMsg.BitAllowAlliedRip]} AET {plan[MissionParamsMsg.BitAllowEmptyTeams]} DEV {plan[MissionParamsMsg.BitAllowDevelopments]} SQUAD {plan[MissionParamsMsg.BitSquadGame]}");
            }
        }
        _settingsConfirmWasDown = confirm;
    }

    /// <summary>Render the READY-CHECK overlay from the live world ready state
    /// (own toggle + same-side roster + per-side TEAM_READY aggregate).</summary>
    private IReadOnlyList<ReadyCheckLayout.Row> _readyRows = [];
    private IReadOnlyList<string> _readyChat = [];
    private string _readyCiv = "";

    private void CaptureReadyCheck()
    {
        var world = _session.World;
        var (sideName, players, agg) = Rendering.ReadyCheckRoster.Gather(world, _session.Gate, _ownReady);
        bool forced;
        bool canForce;
        // P864d — the team lobby's player pool (native's "Not on a team" team row
        // with its member list, WinTrek/teamscreen.cpp:1330-1335,378-386,470-510)
        // and whether this viewer is a team leader who can accept one of the
        // pending requests it lists (native's Accept button, :2998-3013).
        IReadOnlyList<Rendering.ReadyCheckLayout.LobbyRow> lobby;
        bool canAcceptLobbyRequest;
        bool amOwner;
        lock (_session.Gate)
        {
            (lobby, var firstOwnSideRequest) = Rendering.ReadyCheckRoster.GatherLobby(world);
            canAcceptLobbyRequest = firstOwnSideRequest is not null;
            amOwner = world.AmMissionOwner;
            forced = world.MySideId is { } sideId
                && world.ForceReadyBySideId.TryGetValue(sideId, out var f) && f;
            canForce = State.LobbyScreenState.ToggleTeamReady(world, _ownReady) is not null;
        }

        // P522 — while the mission is STAGE_STARTING the local ship is held
        // (ReadyCheck stays up; the ReadyCheck→Flying handoff waits for
        // STAGE_STARTED), so surface the launch countdown loudly. Same
        // countdown formula as the flying-state briefing (IsBriefingVisible).
        int? launchCountdown = null;
        if (world.CountdownStartLocalMs is { } cd)
        {
            int remaining = world.CountdownRemainingSeconds() ?? (int)Math.Ceiling(
                Audio.CountdownSound.BriefingCountdownSeconds - (Environment.TickCount64 - cd) / 1000.0);
            if (remaining > 0) launchCountdown = remaining;
        }

        var rows = Rendering.ReadyCheckLayout.Build(
            sideName, _ownReady, players, agg, forced, canForce, launchCountdown,
            lobby, canAcceptLobbyRequest, amOwner, NewMatchOffered() ? KeyOf("PlayAnotherMatch").Label : null);
        string civIconStem;
        lock (_session.Gate)
        {
            // P802 — the team-civilization block: current civ (read-only for
            // everyone but the leader pre-start) + the leader's selector. While
            // the selector is OPEN it replaces the ready-check body (native's
            // modal team-settings dialog, teamscreen.cpp:860-1104), so the
            // civilization list fits even on a 720p window.
            if (_civPickerOpen && !State.TeamCivPicker.CanPick(world)) _civPickerOpen = false;
            // P853b — the owner's GAME SETTINGS form replaces the body the same
            // way (native's settings screen is a whole screen,
            // newgamescreen.cpp): 18 rows plus the ready-check roster would not
            // fit a 720p window.
            if (_settingsForm is not null && !State.MissionSettingsForm.CanEdit(world))
            {
                Console.WriteLine("[monogame] ready-check: GAME SETTINGS closed (ownership or the pre-start stage lapsed)");
                _settingsForm = null;   // ownership/stage lapsed - drop the draft
                _settingsError = null;
            }
            if (_settingsForm is not null)
            {
                rows = Rendering.MissionSettingsFormLayout.Build(world, _settingsForm, _settingsError).ToList();
            }
            else if (_civPickerOpen)
            {
                rows = Rendering.TeamCivPickerLayout.Build(world, open: true, _civPickerIndex).ToList();
            }
            else
            {
                rows = rows.Concat(Rendering.TeamCivPickerLayout.Build(world, open: false, _civPickerIndex)).ToList();
                rows = rows.Concat(Rendering.LobbyStatusLayout.Build(world)
                    .Select(text => new Rendering.ReadyCheckLayout.Row(Rendering.ReadyCheckLayout.Kind.Info, text))).ToList();
                // P761 — the team lobby's configuration controls (native's button
                // row, teamscreen.cpp:1554-1573): one line per VISIBLE control with
                // its checked/enable state (hidden controls are omitted entirely,
                // exactly like native's SetHidden).
                var controls = State.LobbyScreenState.BuildTeamControls(world, world.MySideId);
                rows = rows.Concat(controls.DisplayLines()
                    .Select(text => new Rendering.ReadyCheckLayout.Row(Rendering.ReadyCheckLayout.Kind.Info, text))).ToList();
                // P853b — the TEAM NAME row/hint (or the inline edit box) and the
                // owner's GAME SETTINGS hint. Both are already permission-gated by
                // their models, so a non-leader/non-owner sees only the name.
                rows = rows.Concat(Rendering.TeamNameEditLayout.Build(
                    world, _teamNameEditing, _teamNameBuffer.ToString(), _teamNameError)).ToList();
                if (State.MissionSettingsForm.CanEdit(world))
                    rows = rows.Concat(Rendering.MissionSettingsFormLayout.Hint()).ToList();
            }
            civIconStem = State.TeamCivPicker.IconStem(world);
        }
        _readyRows = rows;
        _readyCiv = civIconStem;
        _readyChat = BuildChatLines();
    }

    private void DrawReadyCheck()
    {
        using var page = PageScale();
        // P1042c — the ready-check panel (roster, civ picker, team-name edit, chat hint all
        // arrive as rows) goes through the boundary with its native civ icon as content.
        bool art = DrawFactionLobby();   // FA1
        // Under the result of the last match only the background: two lists over each other cannot be read.
        bool result = _frame.Result is not null && !ResultWaitsForFinalShot;
        DrawLobbyPanel(Rendering.Screens.PanelScreenFrames.ReadyCheckFrame(
            result ? [] : _readyRows, PageViewport, _hudSmall, _hudBig, result ? null : CivIconFor(_readyCiv), backdrop: !art));
        DrawReadyCheckChat(art);
    }

    /// <summary>P806 — the team lobby's chat pane (native <c>ChatListPane</c> on
    /// the TeamScreen, teamscreen.cpp:1214-1214/1455): the filtered history tail,
    /// bottom-left, with the active channel shown in its header. The history
    /// window itself is <see cref="Rendering.ChatPaneModel"/>'s (autoscroll /
    /// 10-second resume / paused-pane content, chatpane.cpp:167-283), so this
    /// draw is only the panel.</summary>
    private void DrawReadyCheckChat(bool overArt)
    {
        var lines = _readyChat;
        var vp = PageViewport;
        const int MaxLines = 8;
        int first = Math.Max(0, lines.Count - MaxLines);
        int shown = lines.Count - first;
        float lh = _hudSmall.LineSpacing;
        float bw = MathF.Min(560f, vp.Width * 0.45f);
        float bh = 24f + Math.Max(1, shown) * lh;
        float bx = 16f;
        float by = vp.Height - bh - 16f;
        _spriteBatch.BeginPage(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            _spriteBatch.Draw(_whitePixel, new Rectangle((int)bx, (int)by, (int)bw, (int)bh),
                new Color(0.01f, 0.02f, 0.03f, overArt ? 0.90f : 0.72f));
            _spriteBatch.Draw(_whitePixel, new Rectangle((int)bx, (int)by, (int)bw, 1),
                HudInk.Of(new Color(0.42f, 0.72f, 0.95f)));
            string head = "TEAM CHAT  TAB: " + _lobbyChatTarget.ToString().ToUpperInvariant()
                + "  (" + (_chatPlayerChatsOnly ? "PLAYERS" : "ALL") + ")";
            _spriteBatch.Text(_hudSmall, Rendering.TeamPaneRenderer.Fit(head, _hudSmall, bw - 16f),
                new Vector2(bx + 8f, by + 4f), HudInk.Of(new Color(0.55f, 0.85f, 0.82f)));
            if (shown == 0)
            {
                _spriteBatch.Text(_hudSmall, "(no chat yet)",
                    new Vector2(bx + 8f, by + 6f + lh), HudInk.Of(new Color(0.48f, 0.64f, 0.62f)));
            }
            else
            {
                for (int i = 0; i < shown; i++)
                {
                    string line = Rendering.TeamPaneRenderer.Fit(lines[first + i], _hudSmall, bw - 16f);
                    _spriteBatch.Text(_hudSmall, line,
                        new Vector2(bx + 8f, by + 6f + lh + i * lh), HudInk.Of(new Color(0.88f, 0.96f, 0.95f)));
                }
            }
        }
        finally
        {
            _spriteBatch.End();
        }
    }

    /// <summary>P802 — the native <c>icon&lt;civ&gt;bmp</c> art for a civilization
    /// (teamscreen.cpp:586-591), decoded once per stem and cached. Null when the
    /// artwork is absent (the picker still shows the civ's name).</summary>
    private Texture2D? CivIconFor(string stem)
    {
        if (stem.Length == 0) return null;
        if (_civIcons.TryGetValue(stem, out var cached)) return cached;
        var texture = Rendering.HudNativeTextures.LoadMissionImage(GraphicsDevice, _assets, stem);
        _civIcons[stem] = texture;
        return texture;
    }

    /// <summary>Whether the B-key scoreboard toggle may fire this frame. Gated
    /// off composing surfaces (chat, quick-chat menu) and — M-2 — the docked
    /// hangar/teleport screen, where B means "back to hangar" instead.</summary>
    internal static bool ScoreboardToggleAllowed(bool chatActive, bool qcMenuOpen, bool dockedActive)
        => !chatActive && !qcMenuOpen && !dockedActive;

    /// <summary>P996 — berthed in a lifepod, the hangar replaces the pod with a real
    /// ship, the way native's LOADOUT_CHANGE handler does whenever the own ship is a
    /// pod at a station (appmsg.cpp:2022-2023 → RestoreLoadout, clintlib.h:1876-1886):
    /// the last saved loadout, or with none native's ReplaceLoadout fallback, the
    /// first buyable hull + its default loadout (clintlib.h:1632-1633,1850-1868).
    /// Checked every docked frame, not once at dock: the hangar can open before the
    /// lifepod hull arrives. Never overrides a hull the player has picked.</summary>
    private void RestoreLifepodLoadout(ClientWorld world, ShipEntity mySe)
    {
        if (_shopModel is not { } shop || shop.ChosenHullId is not null) return;
        if (world.OwnShipDockedInLifepod && shop.EffectiveHullId == mySe.HullId)
        {
            if (world.OwnSavedLoadout is { } saved && RestoreFromSaved(shop, saved))
                Console.WriteLine($"[monogame] docked in a lifepod: restored last loadout hull {shop.EffectiveHullId} "
                    + $"+ {shop.ChosenParts.Count} part(s) (native RestoreLoadout, clintlib.h:1876-1886)");
            else if (world.OwnSavedLoadout is null && shop.RestoreDefaultLoadout())
                Console.WriteLine($"[monogame] docked in a lifepod with no saved loadout: fresh ship hull {shop.EffectiveHullId} "
                    + $"+ {shop.ChosenParts.Count} default part(s) (native ReplaceLoadout fallback, clintlib.h:1850-1868)");
            return;
        }
        // P1149 — same-hull RestoreLoadout at screen open (clintlib.h:1489-1628):
        // the cached head loadout belongs to the docked ship's own base hull.
        if (!shop.RestoredAtOpen && world.OwnSavedLoadout is { } same
            && same.HullId == shop.CurrentHullId && same.HullId == mySe.HullId
            && !world.OwnShipDockedInLifepod)
        {
            if (RestoreFromSaved(shop, same))
                Console.WriteLine($"[monogame] same-hull RestoreLoadout: hull {shop.EffectiveHullId} "
                    + $"+ {shop.ChosenParts.Count} part(s) (clintlib.h:1489-1628)");
        }
    }

    private static bool RestoreFromSaved(Rendering.ShopModel shop,
        Allegiance.ClientCore.State.ClientWorld.SavedLoadout saved)
    {
        var cached = new List<ExpandedPartData>(saved.Parts);
        cached.AddRange(saved.Cargo);
        return shop.RestoreSavedLoadout(saved.HullId, cached);
    }
}
