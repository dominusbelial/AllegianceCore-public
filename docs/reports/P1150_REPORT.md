# P1150 — browser hangar: Ctrl+digit saves and digit restores custom loadout slots (native load.cpp OnKey)

Status: implemented and gated on the lane's light gate. Browser client only; desktop behaviour is unchanged
(it now steps one shared helper, covered by its existing tests). No commits, no pushes, no server or Rust changes.

## Brief items

| # | Brief item | Status | Evidence |
|---|---|---|---|
| 1 | Wire the native custom-loadout digit keys in the browser hangar (Ctrl+digit save, plain-digit restore) with native guards, chat lines and sounds; share the decision logic with the desktop as one pure helper | Done | `src/Allegiance.ClientCore.Game/Rendering/CustomLoadoutDigits.cs` (new, shared rule) · `src/Allegiance.ClientCore.Game/Game1.Panes.cs:410` `HandleCustomLoadoutKeys` (desktop, now applies the shared rule) · `src/Allegiance.ClientCore.Game.Browser/HangarLoadout.cs:162` `BrowserHangarModel.HandleDigitKeys` · call site `src/Allegiance.ClientCore.Game.Browser/Game1.Hangar.cs:290` · browser cues `src/Allegiance.ClientCore.Game.Browser/Platform/HangarCues.cs` (`Sounds/accept` = positiveButtonClickSound, `Sounds/mount` = mountSound, the latter added to the join pack cue list `tools/p1051-browser-packs.py:119`) |
| 2 | Browser-reserved chords: find out whether Ctrl+digit can be delivered and `preventDefault()`ed (Chromium table + Firefox behaviour, normal tab and fullscreen), cite sources, and only add a replacement chord if it cannot | Done — **no replacement needed**: Ctrl+digit is not a reserved chord in either browser and the page's `preventDefault()` suppresses the tab switch in a normal tab and in fullscreen, so the native chord is kept (Ctrl+Shift+digit saves through the same native branch, which tests only `bControl`) | Finding + citations: `src/Allegiance.ClientCore.Game.Browser/BrowserKeyboard.cs:109-163` `BrowserHangarChords.Decisions` (recorded with reason and source), this report's "Reserved-chord finding" section; test `Hangar_custom_loadout_digits_keep_the_native_chords_which_no_reserved_default_claims` runs against `BrowserKeyboardBindings.ReservedDefaults` in **both** layouts. No replacement chord was added, so the in-game key help keeps its current content (nothing new to advertise; the digits are native, not a browser rebinding) |
| 3 | Chat composer, help overlay and non-hangar states keep their behaviour; digits typed in chat never save or restore | Done | Guard `consoleTakesKeystrokes: ChatOwnsKeyboard \| KeyHelpOpen` at `Game1.Hangar.cs:290` (native `!IsTakingKeystrokes()`, load.cpp:2221); `HangarKeys()` already zeroes the key stream while the help overlay owns it (`Game1.Hangar.cs:189`); the browser's compose path never routes docked keys to the composer (`Game1.ChatState.cs:61` returns false while the hangar is visible) |
| 4 | Update parity rows (row 533 custom slots, SIM-0325 / SIM-0326, the native OnKey row) with browser status, port + native file:line and tests | Done | `docs/parity/parity-matrix.csv` row "Loadout panel (shop) / Custom loadout slots are saved to and loaded from disk"; `docs/parity/sim-rules-matrix.csv` SIM-0325 / SIM-0326; `docs/parity/p1015-loadout-input.csv` P1015-CUSTOMDIGITS; `python3 scripts/parity-scorecard.py` exit 0 (723 / 863 rows validated) |

## Native sources read

All read from the read-only corpus (`/srv/corpus/Allegiance/src`, `local.env` → `ALLEGIANCE_NATIVE_SRC_PATH`).

`WinTrek/load.cpp:2219-2255` — `LoadoutImpl::IKeyboardInput::OnKey`, the whole rule:

```cpp
bool OnKey(IInputProvider* pprovider, const KeyState& ks, bool& fForceTranslate)
{
    if (ks.bDown && m_pship->GetParentShip() == NULL && !GetWindow()->GetConsoleImage()->GetConsoleData()->IsTakingKeystrokes()) //imago #118
    {
        int num = (ks.vk - 48);

        if (num >= 0 && num < trekClient.MAX_CUSTOM_LOADOUTS)
        {
            if (ks.bControl)
            {
                // Save the current loadout of this ship into the Custom Loadout array
                trekClient.SaveCustomLoadout(m_pship, num);

                trekClient.PostText(false, "Saved %s loadout %d", m_pship->GetBaseHullType()->GetName(), num);

                if (trekClient.SaveCustomLoadoutFile())
                    trekClient.PlaySoundEffect(positiveButtonClickSound);
            }
            else if (!ks.bShift && !ks.bAlt)
            {
                // Restore the current loadout from the Custom Loadout array
                RefreshLoadout(trekClient.m_customLoadouts[num], m_pship->GetBaseHullType());

                UpdateHullType();

                trekClient.PostText(false, "Loaded %s loadout %d", m_pship->GetBaseHullType()->GetName(), num);

                trekClient.PlaySoundEffect(mountSound);
            }
        }
    }

    return false;
}
```

- **Top-row digits only**, slots `0 .. MAX_CUSTOM_LOADOUTS-1`: `int num = ks.vk - 48` (load.cpp:2223) reads
  virtual-key 48..57 = the top row; numpad digits are different VKs, so they are not slots.
  `MAX_CUSTOM_LOADOUTS = 10` — `clintlib/clintlib.h:825`; the slots themselves are
  `CachedLoadoutList m_customLoadouts[MAX_CUSTOM_LOADOUTS]` — `clintlib.h:826`, allocated at
  `clintlib.cpp:1155`.
- **Ctrl** = save (`ks.bControl`, load.cpp:2228): `SaveCustomLoadout(m_pship, num)` (load.cpp:2232,
  `clintlib.h:1425-1429`), then `PostText(false, "Saved %s loadout %d", GetBaseHullType()->GetName(), num)`
  (load.cpp:2233), then `positiveButtonClickSound` **only if** `SaveCustomLoadoutFile()` succeeds
  (load.cpp:2235). Shift/Alt are irrelevant on this branch.
- **Plain digit** = restore (`!ks.bShift && !ks.bAlt`, load.cpp:2236): `RefreshLoadout(m_customLoadouts[num],
  GetBaseHullType())` (load.cpp:2241) + `UpdateHullType()` (load.cpp:2243), then
  `PostText(false, "Loaded %s loadout %d", …)` (load.cpp:2245) and `mountSound` **unconditionally**
  (load.cpp:2247).
- **Guards**: `ks.bDown` (a real press), `m_pship->GetParentShip() == NULL` (not berthed on another ship —
  a turret gunner/observer) and `!GetConsoleData()->IsTakingKeystrokes()` (the chat composer owns the keys)
  — load.cpp:2221.
- **Empty slot semantics** — `RefreshLoadout` terminates every current part and hands the cached list to
  `ReplaceLoadout` (load.cpp:1453-1474); `ReplaceLoadout` buys the hull's default when there is no cached
  loadout link for that hull (`clintlib.h:1796-1800`), so a never-saved slot restores the **hull default** and
  only a slot the player saved **empty** restores empty. The brief's "empty slot → empty pending loadout" is
  therefore implemented as native actually behaves (and as P764b/SIM-0326 already pinned for the desktop).
- File persistence, per core: `LoadCustomLoadoutFile`/`SaveCustomLoadoutFile` use
  `"loadouts_" + GetIGCStaticFile() + ".dat"` — `clintlib.h:1901-1941,1944-1975` (the port's P1149 JSON form,
  `ShopCustomLoadouts.LoadCore/SaveCustomLoadoutFile`).

Desktop reference read first (the brief's instruction): `src/Allegiance.ClientCore.Game/Game1.Panes.cs`
`HandleCustomLoadoutKeys` and `src/Allegiance.ClientCore.Game/Game1.LoadoutV2Input.cs`
`LoadoutV2FocusDigit` — the P1015 rule that on the Loadout V2 screen a plain digit bound to a column-focus
verb is that verb, not a restore. The browser mirrors it through the same shared predicate.

## Reserved-chord finding (browser item 2)

**Question:** can the game canvas receive and `preventDefault()` Ctrl+1..Ctrl+9 while the page has focus — in a
normal tab and in fullscreen?

**Answer: yes, in both named browsers.** Ctrl+digit is a browser *default*, not a *reserved* shortcut, so the
key event reaches the renderer/content first and `preventDefault()` cancels the tab switch. The page already
cancels deliverable game chords while the game owns the keyboard
(`src/Allegiance.ClientCore.Browser/wwwroot/flight-input.js`: `event.preventDefault()` in the game keydown
handler for both the flight and the docked states). No browser-only replacement chord is therefore needed:
native Ctrl+digit stays the save chord, and Ctrl+Shift+digit also saves because native's save branch tests only
`bControl`.

Chromium (read at `chromium/chromium@main`):

- Tab selection is an ordinary accelerator, `{ui::VKEY_1, ui::EF_PLATFORM_ACCELERATOR, IDC_SELECT_TAB_0}` …
  `{ui::VKEY_8, …, IDC_SELECT_TAB_7}` and `{ui::VKEY_9, …, IDC_SELECT_LAST_TAB}` —
  `chrome/browser/ui/accelerator_table.cc`, `kAcceleratorMap` (lines 76-100 upstream).
- The **reserved** set is a short list that does *not* contain tab selection:
  `kReservedCommandIds` = `IDC_CLOSE_TAB, IDC_CLOSE_WINDOW, IDC_NEW_INCOGNITO_WINDOW, IDC_NEW_ISOLATED_WINDOW,
  IDC_NEW_TAB, IDC_NEW_WINDOW, IDC_RESTORE_TAB, IDC_SELECT_NEXT_TAB, IDC_SELECT_PREVIOUS_TAB,
  IDC_CYCLE_TO_NEXT_TAB, IDC_CYCLE_TO_PREV_TAB, IDC_EXIT` — `chrome/browser/ui/accelerator_table.cc`
  (`kReservedCommandIds`, `IsReservedCommand`).
- Delivery model: `BrowserView::PreHandleKeyboardEvent` returns
  `KeyboardEventProcessingResult::NOT_HANDLED_IS_SHORTCUT` for a browser command that is **not** reserved — the
  upstream comment states "If the |browser_| is not for an app, and the |accelerator| is associated with the
  browser, and it is not a reserved one, do nothing" — so the web contents process the key first and a
  `preventDefault()` stops the command (`chrome/browser/ui/views/frame/browser_view.cc`,
  `BrowserView::PreHandleKeyboardEvent`). Reserved commands instead run in the browser before the page sees
  them ("and it is a reserved one (e.g. Ctrl+w), process it").
- **Fullscreen:** in fullscreen, `BrowserCommandController::IsReservedCommandOrKey` reserves only
  `IDC_EXIT`/`IDC_FULLSCREEN` ("In fullscreen, all commands except for IDC_FULLSCREEN and IDC_EXIT should be
  delivered to the web page") — `chrome/browser/ui/browser_command_controller.cc`. So Ctrl+digit is delivered to
  the page in fullscreen too.

Firefox (read at `mozilla-firefox/firefox@main`):

- The tab-selection keys carry **no** `reserved` attribute:
  `<key id="key_selectTab1" key="1" modifiers="__NUM_SELECT_TAB_MODIFIER__"/>` … `key_selectTab8`,
  `<key id="key_selectLastTab" key="9" …/>` — `browser/base/content/browser-sets.inc.xhtml` (compare
  `key_newNavigatorTab`/`key_close`/`key_closeWindow`, which are `reserved="true"`).
- A `<key>` without the attribute defaults to `reserved="pref"` (`dom/events/GlobalKeyListener.cpp`,
  `KeyEventHandler` construction), and `GlobalKeyListener::IsReservedKey` then returns false unless the site's
  `shortcuts` permission is denied (`nsContentUtils::ShouldBlockReservedKeys`,
  `dom/base/nsContentUtils.cpp`). "A reserved key is not sent to a content process or single-process
  equivalent" (`dom/events/GlobalKeyListener.h:100-102`), so an unreserved Ctrl+digit reaches the page as
  `keydown`, and cancelling it suppresses the chrome default action. Non-reserved keys are unaffected by
  fullscreen; Firefox 151's keyboard-lock change only forwards *reserved* keys while the lock is active, with
  the fullscreen-exit shortcut still reserved (bug 2032306).
- Observed behaviour report: "Firefox handles Ctrl+number shortcut before keypress fired — … `keydown` still
  works though" (Mozilla Discourse, Feb 2019) — content does receive Ctrl+digit `keydown`; the tab switch comes
  from the chrome key handler, which a cancelled `keydown` (no `keypress`) never reaches.

Consequences recorded in code (`BrowserHangarChords.Decisions`, cited above):
`customLoadoutSave` = Ctrl+digit, `Replaced: false`; `customLoadoutRestore` = plain digit, `Replaced: false`;
each with its reason and source list. Because native's digits are hard-coded keys, not catalog actions, they
cannot take a `ReservedDefaults` action row; the decision record sits beside it and the test checks every
digit chord against `ReservedDefaults` and against the docked verbs in **both** layouts
(`InputLayout.Port` and `InputLayout.Native`).

Residual risk (noted, not hidden): a user's extension, an OS-level custom shortcut or a Firefox site permission
"Block websites from overriding keyboard shortcuts" can still swallow the chord. Ctrl+Shift+digit (same native
branch) remains as a fallback in those environments; no new binding was created.

## Native intent

Native's loadout screen is mouse-driven; its one keyboard handler is this digit block. The player saves the
pending loadout into one of ten slots per hull with Ctrl+digit (chat feedback, click cue only when the per-core
slot file really persisted) and reloads a slot with a plain digit (chat feedback and the mount cue). The block is
dead while the player is berthed on another ship or while the console takes keystrokes, so typing in chat can
never rewrite a slot. The digits are top-row only and map to slots 0..9.

## Modern approach

- **One rule, two clients.** `CustomLoadoutDigits` (pure: `KeyboardState` in, `Digit(Slot, Verb)` list out) owns
  the press edge, native branch order, top-row-only reading, the P1015 focus-digit exception and the two chat
  lines. The desktop's `HandleCustomLoadoutKeys` and the browser's `BrowserHangarModel.HandleDigitKeys` both step
  it, so the two cannot drift; the guards stay where each client knows them (desktop: docked shop block + the
  composer gate upstream; browser: `BoardState` for the native parent guard, `ChatOwnsKeyboard || KeyHelpOpen`
  for `IsTakingKeystrokes`).
- **Browser surfaces reused, not invented.** Chat goes through `ClientWorld.PostSystemLine` (the browser's own
  system-line surface, the same one the port's hints use); cues go through the shared `IUiSoundSink` seam with a
  browser-only `HangarCues` that plays the native waves `accept` (positiveButtonClickSound) and `mount`
  (mountSound) from the resident content set. `mount.xnb` is added to the join pack's cue list so a rebuilt
  browser generation ships it; a generation without it degrades to silence (logged) instead of breaking the
  hangar.
- **No desktop behaviour change.** The desktop's observable behaviour is identical (same verbs, same lines, same
  cues, same edge latches — now in the helper); its P764 / P1015 suites pass unchanged apart from installing the
  new helper in their headless `Game1` image (the `GetUninitializedObject` field-initializer discipline).
- **No replacement chord, evidence first.** The reserved-chord question is answered from the two browsers'
  accelerator/reserved tables instead of a guess, which keeps native's Ctrl+digit and avoids a second chord a
  player would have to learn.

## What changed

Production:

- `src/Allegiance.ClientCore.Game/Rendering/CustomLoadoutDigits.cs` — new shared rule (verb classification,
  press edges, chat lines, P1015 focus-digit predicate).
- `src/Allegiance.ClientCore.Game/Game1.Panes.cs:410` — `HandleCustomLoadoutKeys` now applies the shared rule
  (behaviour unchanged; console lines kept).
- `src/Allegiance.ClientCore.Game/Game1.Panes.cs:408`, `src/Allegiance.ClientCore.Game/Game1.cs` — per-digit
  latch field replaced by the helper (lazy, so a headless `Game1` image without field initializers is safe).
- `src/Allegiance.ClientCore.Game/Game1.LoadoutV2Input.cs:139` — `LoadoutV2FocusDigit` delegates to the shared
  predicate.
- `src/Allegiance.ClientCore.Game.Browser/HangarLoadout.cs:115-190` — `UiSounds`, `CustomLoadoutStorage`
  (the per-core slot-file store, so a harness never swaps the process-wide default),
  `FocusDigit` (the P1015 predicate, default = the shared rule over the live key map), `HandleDigitKeys`;
  `EnterDock` loads the core store through `CustomLoadoutStorage ?? ProfileStorage.Default`
  (`HangarLoadout.cs:330`).
- `src/Allegiance.ClientCore.Game.Browser/Game1.Hangar.cs:45,288-290` — per-docked-frame digit dispatch on both
  docked screens with the native guards; lazy cue object.
- `src/Allegiance.ClientCore.Game.Browser/Platform/HangarCues.cs` — new `IUiSoundSink` with the two native cues.
- `src/Allegiance.ClientCore.Game.Browser/BrowserKeyboard.cs:109-163` — `BrowserHangarChords` decision record
  (Ctrl+digit kept, plain digit kept, sources).
- `tools/p1051-browser-packs.py:118-119` — `mount` added to the join pack cue list.
- `GLOSSARY.md` — "Custom-loadout digit keys (P1150)" entry.

Tests:

- `tests/Allegiance.ClientCore.Game.Browser.Tests/P1150HangarLoadoutKeysTests.cs` — 11 cases (browser model).
- `tests/Allegiance.ClientCore.MonoGame.Tests/P1150CustomLoadoutDigitsTests.cs` — 6 cases (shared rule).
- `tests/Allegiance.ClientCore.MonoGame.Tests/P764UiSoundSeamTests.cs`,
  `P1015LoadoutScreenRoutingTests.cs` — headless helper installation (`_customLoadoutDigits` replaces the
  removed `_loadoutDigitWasDown` latch array).

Docs: `docs/parity/parity-matrix.csv`, `docs/parity/sim-rules-matrix.csv`,
`docs/parity/p1015-loadout-input.csv`, this report.

Nothing in `src/Allegiance.Server*`, `tools/rs-*`, `docs/plans/rust-server` was touched.

## Tests

Browser (`tests/Allegiance.ClientCore.Game.Browser.Tests/P1150HangarLoadoutKeysTests.cs`):

1. `Ctrl_digit_saves_the_pending_loadout_writes_the_core_file_and_cues_the_positive_click` — pending loadout →
   slot 3, `loadouts_pcore001.json` in the `ResidentProfileStorage` snapshot (player.json untouched), chat line
   `Saved Scout loadout 3`, cue `positive`; the held digit fires once, a re-press after release fires again.
2. `A_refused_slot_file_save_posts_the_line_but_not_the_positive_click` — a refusing `IProfileStorage`: the line
   is posted, **no** cue, `LastAction` says `file saved=False`.
3. `Plain_digit_restores_the_slot_posts_the_line_and_cues_the_mount_sound` — restore brings the saved parts
   back, `Loaded Scout loadout 2`, cue `mount`.
4. `Restoring_an_untouched_slot_gives_the_hull_default_and_a_saved_empty_slot_stays_empty` — native
   `ReplaceLoadout` semantics (clintlib.h:1796-1800).
5. `Shift_and_alt_digits_do_nothing`.
6. `A_digit_typed_in_the_chat_composer_neither_saves_nor_restores` (and the same keys fire once the composer is
   closed, so the guard is the cause).
7. `Outside_the_hangar_the_digits_do_nothing`.
8. `A_berthed_gunner_or_observer_never_reads_the_digits` — a parented turret-state ship (`BoardState == 2`).
9. `On_the_loadout_screen_a_digit_bound_to_a_focus_verb_stays_that_verb` — focus verb bound to plain 1: no
   restore/line/cue, `LoadoutV2Input.Keys` still reports the verb, Ctrl+1 still saves.
10. `Hangar_custom_loadout_digits_keep_the_native_chords_which_no_reserved_default_claims` (Port and Native
    layouts): every digit chord is free of `ReservedDefaults`/`ReservedReason` and of every docked verb binding;
    the recorded decision is "kept".

Shared rule (`tests/Allegiance.ClientCore.MonoGame.Tests/P1150CustomLoadoutDigitsTests.cs`): branch order
(Ctrl wins, Shift/Alt no restore, focus digit no restore, Ctrl+focus saves), top-row-only reading, press edge,
native chat wording, focus-digit predicate over both layouts (unbound by default, plain binding focuses, a
modified binding is not the plain digit).

The browser fixture injects `BrowserHangarModel.CustomLoadoutStorage` and `.FocusDigit` instead of swapping
`ProfileStorage.Default` or binding on the process-wide `KeyBindingStore.Instance.Map`: xUnit runs test classes in
parallel on the shared host, and a first draft that mutated the singletons made `P1074KeyboardTests.
Engaged_browser_autopilot_reads_new_shared_selections` fail once in three runs (headless `Game1` reading the
mutated map). With injection the whole browser project is green 3/3 (578/578 each run).

Red run (old browser code — the digit dispatch replaced with "no digits", everything else unchanged):

```
Failed Allegiance.ClientCore.Browser.Tests.P1150HangarLoadoutKeysTests.A_refused_slot_file_save_posts_the_line_but_not_the_positive_click [37 ms]
  Error Message:
   Assert.Contains() Failure: Item not found in collection
Collection: []
Not found:  "Saved Scout loadout 1"
Failed ...Ctrl_digit_saves_the_pending_loadout_writes_the_core_file_and_cues_the_positive_click [3 ms]
  Error Message:
   Assert.True() Failure
Expected: True
Actual:   False
Failed ...Restoring_an_untouched_slot_gives_the_hull_default_and_a_saved_empty_slot_stays_empty
  Error Message:
   Assert.Contains() Failure: Item not found in collection
Collection: []
Not found:  "Loaded Scout loadout 8"
Failed ...Plain_digit_restores_the_slot_posts_the_line_and_cues_the_mount_sound
  Error Message:
   Assert.Contains() Failure: Filter not matched in collection
Collection: [ExpandedPartData { PartId = 10, Amount = 20, MountId = 0, FractionMounted = 240 }]
Failed ...On_the_loadout_screen_a_digit_bound_to_a_focus_verb_stays_that_verb
Failed ...A_digit_typed_in_the_chat_composer_neither_saves_nor_restores
Failed!  - Failed:     6, Passed:     5, Skipped:     0, Total:    11
```

The five that pass in that probe are the pure "nothing happens" cases (outside the hangar, gunner, Shift/Alt,
and the two `ReservedDefaults` theory cases), which assert absence and therefore cannot fail without digits.

Full log: `~/allegiance-evidence/P1150/red-browser-digits.log`.

## Verification

| Check | Result |
|---|---|
| Solution build — `dotnet build AllegianceCore.slnx` with `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` on the final tree | **0 warnings / 0 errors** (`~/allegiance-evidence/P1150/solution-build.log`; `-p:NuGetAudit=false` because this host has no package feed and restore's audit fails as NU1900 under `TreatWarningsAsErrors`) |
| `tools/build-tools.sh` (every `tools/*/*.csproj`, as ci.yml) | **all 220 tool projects built, 0 warnings / 0 errors** (`~/allegiance-evidence/P1150/build-tools.log`) |
| Red run (old browser behaviour: the digit dispatch replaced with "no digits") | **6 failed / 5 passed of 11** — the six digit-behaviour cases fail with their chat-line/cue/slot assertions (`~/allegiance-evidence/P1150/red-browser-digits.log`) |
| New/affected browser tests 3× alone | **53/53 ×3** (P1150 + P1070 hangar + P1074 keyboard; `browser-targeted-final-run1..3.log`); whole browser project **578/578 ×3** (`browser-full-run1..3.log`) |
| New shared rule + affected desktop tests 3× alone | **140/140 ×3** (P1150 shared rule, P1015 input/routing, P764 seam + slots, P1149 loadout client parity; `desktop-targeted-final-run1..3.log`) |
| ONE Fast sweep (`tools/run-tests.sh --tier fast --no-build`), final tree | **17,992 passed / 3 failed / 7 not executed, 657.7 s**, all 9 infrastructure checks passed, calibrated limit 13.215 s (`~/allegiance-evidence/P1150/fast-tier-final.log`, `fast-results/summary.json`). Failures are non-task and ledgered: `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920/default Classic+Modern — the recorded software-GL hashes `C100F69A43C7A4E8` / `1093B39B5B9BA161`, **fail 3/3 isolated**, existing host renderer characterization; `ChaffTests.Live_firing_mounted_probe_launcher_creates_probe_decrements_ammo_and_broadcasts` — **pass 3/3 isolated** (~0.44 s), ledgered load-sensitive receipt family. Seven timing offenders, all ledgered heavy-fixture families (P814b 20.98, P796 civ 35 17.91, SC2 civ 25 15.60/13.36, P999 civ 5 22.48, P750 asteroid 15.51, P1000 civ 3 16.42 s). No threshold, filter, tier or quarantine changed. |
| Showcase never-parks 5× (`P700ShowcaseLiveTests.Local_…` + `P924_swapped_…`, client-only change) | **3 batches green + 2 failed**; both failures are the objective gate `Most showcase ships must reach their objectives` (run 2 `reached=20/30`, run 5 `reached=23/30`, 480 s window) while the park rule held every run (`longest speed<1 with target` 1.902 s / 1.710 s vs the 5 s bound) (`showcase-run1..5.log`). **3× isolated: pass / pass / pass** (2m16s / 3m02s / 3m59s, `showcase-iso-run1..3.log`) — the ledgered load-sensitive arrival-window family; the test drives the server sim + `BotManager` only and never constructs `Game1`. Recorded in `docs/TEST_FLAKES.md` (P1150 section). |
| Parity matrix | `python3 scripts/parity-scorecard.py` exit 0 — parity-matrix 723 rows, sim-rules 863, training 241, lobby 36 validated (`~/allegiance-evidence/P1150/parity-scorecard.log`) |
| CSV line endings | 0 CR in `docs/parity/parity-matrix.csv`, `sim-rules-matrix.csv`, `p1015-loadout-input.csv` |
| Glossary links | `python3 tools/check-glossary-links.py` OK — 2,012 distinct paths |
| `git diff --check` | clean |
| AOT publish | not run — no `src/Allegiance.Server` or `src/Allegiance.Core` change (client + docs only) |

The Fast sweep ran on the final behaviour. The only source edits after it were two doc-comment clarifications
(the Firefox citation in `BrowserKeyboard.cs` and the empty-slot wording in `Game1.Panes.cs`) — no executable
change; the solution was rebuilt afterwards (0/0, `solution-build.log`) and the browser suites re-ran green
(53/53 ×3, `browser-targeted-postedit-run1..3.log`) together with the shared rule, the P625b guard (7/7) and the
affected desktop suites (70/70).

## Unfinished / notes

- **No browser was run in this lane** (no Chromium/Firefox in the container; P1074 recorded the same
  restriction). The digit rule, the model, the guards and the reserved-chord decision are unit-tested; the
  browser `Game1` call site and the two `Content.Load` cues compile and are reviewed, and the real-browser
  keyboard pass stays a workstation item (rebuild the generation so `mount.xnb` is in the join pack; then a
  Ctrl+digit save / plain-digit restore check in the hangar).
- **Browser generation rebuild needed for the mount cue:** `tools/p1051-browser-packs.py` now packs
  `Content/Sounds/mount.xnb`; an existing generation (published before P1150) lacks it, and `HangarCues`
  degrades that cue to silence with a log line instead of failing.
- The native "empty slot → empty pending loadout" wording in the brief is implemented as native actually
  behaves (never-saved slot → hull default, saved-empty slot → empty; `clintlib.h:1796-1800`), matching P764b
  and SIM-0326; the test pins both cases.
