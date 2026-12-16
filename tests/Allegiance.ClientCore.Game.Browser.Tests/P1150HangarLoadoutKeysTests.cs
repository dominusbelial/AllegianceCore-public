using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Platform;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.Browser.Tests;

/// <summary>
/// P1150 — the browser hangar's native custom-loadout digit keys (native
/// <c>LoadoutImpl::OnKey</c>, <c>WinTrek/load.cpp:2219-2250</c>): Ctrl+top-row digit
/// saves the pending loadout into slot N, writes the per-core slot file through
/// <c>ResidentProfileStorage</c>, posts <c>"Saved &lt;hull&gt; loadout N"</c> and cues
/// <c>positiveButtonClickSound</c> only when the file save succeeds; a plain digit
/// (no Shift, no Alt) restores slot N, posts <c>"Loaded &lt;hull&gt; loadout N"</c> and
/// cues <c>mountSound</c> unconditionally. Shift/Alt digits do nothing, a digit typed
/// in the chat composer never fires, and outside the hangar nothing happens. The
/// browser keeps the native chords — the reserved-chord decision is pinned against
/// <see cref="BrowserKeyboardBindings.ReservedDefaults"/> in both layouts.
/// </summary>
public sealed class P1150HangarLoadoutKeysTests
{
    private const short Scout = 7;
    private const short Fighter = 8;
    private const short Gun = 10;
    private const short OwnShip = 1;
    private const short Station = 42;

    // ── fixtures (the P1070 browser hangar fixture: the server's catalogue) ────

    private static DataHullTypeIGC Hull(short id, string name, int price) => new()
    {
        HullId = id, SuccessorHullId = -1, Name = name, Price = price,
        Hardpoints = [new DataHullTypeIGC.Hardpoint(0, 0, "", "", 0x00FF, true)],
        PmEquipment = [], PreferredPartsTypes = [Gun],   // native BuyDefaultLoadout's default weapon
        TtbmRequired = new byte[TechTreeBitMask.ByteCount],
        TtbmEffects = new byte[TechTreeBitMask.ByteCount],
        MaxWeapons = 1, MaxFixedWeapons = 1, Length = 20, Mass = 1,
        MaxTurnRates = [1, 1, 1], TurnTorques = [1, 1, 1],
    };

    private static DataPartTypeIGC Part(short id, string name, int price) =>
        new(price, 0, "", "", name, "", 0, new byte[TechTreeBitMask.ByteCount],
            new byte[TechTreeBitMask.ByteCount], 0, 0, id, -1, 0x00FF, "",
            new DataPartTypeIGC.Weapon(0, 0, 0, 0, 0, 0, 0, 0, 0));

    private static ShopCatalog Catalog() => new(
        [Hull(Scout, "Scout", 500), Hull(Fighter, "Fighter", 900)],
        [Part(Gun, "Gun", 100)],
        StationTypes: new Dictionary<short, DataStationTypeIGC>
        {
            [1] = new() { StationTypeId = 1, Name = "Garrison",
                TtbmLocal = new byte[TechTreeBitMask.ByteCount],
                TtbmEffects = new byte[TechTreeBitMask.ByteCount] },
        });

    private static (ConnectionSession Session, BrowserHangarModel Hangar) Docked(short hull = Scout, bool gunner = false,
        IProfileStorage? storage = null)
    {
        var session = new ConnectionSession();
        var world = session.World;
        world.Apply(new SetCluster
        {
            SectorId = 1,
            Ship = ServerShipUpdate.FromValues(OwnShip, 0, default, 0,
                Allegiance.Core.Collision.Vector3.Zero, Orientation.Identity,
                Allegiance.Core.Collision.Vector3.Zero, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1),
        });
        world.Apply(new ExportShip { ShipId = OwnShip, HullId = hull, SideId = 0, CharacterName = "P1150 pilot" });
        world.Apply(new PlayerInfo { ShipId = OwnShip, ISide = 0, CharacterName = "P1150 pilot" });
        world.Apply(new ShipStatusMessage
        {
            ShipId = OwnShip, SectorId = 1, StationId = Station,
            ParentId = gunner ? (short)9 : (short)-1, HullId = hull,
            State = gunner ? ShipStatusMessage.StateTurret : ShipStatusMessage.StateDocked,
        });
        world.Apply(new ExportStation
        {
            Station = new DataStationIGC([0f, 0f, 0f], [0f, 1f, 0f], [0f, 0f, 1f], [0f, 0f, 0f, 1f],
                ClusterId: 1, SideId: 0, StationId: Station, StationTypeId: 1, BpHull: 240, BpShield: 240, Name: "Garrison"),
        });
        world.Apply(new SetMoney { Money = 5_000, ShipId = OwnShip });
        var hangar = new BrowserHangarModel { Catalog = Catalog(), CustomLoadoutStorage = storage };
        return (session, hangar);
    }

    private static ShipEntity Own(ConnectionSession session) => session.World.Ships[OwnShip];

    private static bool Start(ConnectionSession session, BrowserHangarModel hangar)
    {
        // Native's docked frame (Game1.Panes.cs:88-222 -> BrowserHangarModel.Update).
        bool docked = hangar.Update(session.World, Own(session),
            HangarLaunch.Evaluate(true, false, OwnShip, null, true), missionStarted: true);
        if (docked) hangar.Activate(HangarAction.Loadout, session.World, Own(session),
            HangarLaunch.Evaluate(true, false, OwnShip, null, true), true);
        return docked;
    }

    /// <summary>A sink recording the two cues the digits cue (native
    /// positiveButtonClickSound / mountSound).</summary>
    private sealed class RecordingUiSink : IUiSoundSink
    {
        public List<string> Cues { get; } = [];
        public void PlayMouseOver() => Cues.Add("mouseover");
        public void PlayMapClick() => Cues.Add("mouseclick");
        public void PlayError() => Cues.Add("error");
        public void PlayPositiveClick() => Cues.Add("positive");
        public void PlayMountPart() => Cues.Add("mount");
        public void PlayVoice(string assetStem) => Cues.Add("voice:" + assetStem);
        public void PlayPersonalJump() => Cues.Add("jump");
    }

    /// <summary>A profile store whose atomic slot-file write fails, so the native
    /// "cue only when SaveCustomLoadoutFile() succeeds" branch can be observed.</summary>
    private sealed class RefusingStorage : IProfileStorage
    {
        public bool Exists(string path) => false;
        public string ReadAllText(string path) => throw new FileNotFoundException(path);
        public void CreateDirectory(string path) { }
        public void WriteAllText(string path, string text) => throw new IOException("profile storage refused");
        public void Move(string source, string destination, bool overwrite) => throw new IOException("profile storage refused");
    }

    private static string[] ChatLines(ConnectionSession session)
        => session.World.Events.Chats.Select(c => c.Message ?? "").ToArray();

    private static KeyboardState Held(params Keys[] keys) => new(keys);

    private static KeyboardState CtrlDigit(int slot)
        => new(Microsoft.Xna.Framework.Input.Keys.D0 + slot, Microsoft.Xna.Framework.Input.Keys.LeftControl);

    private static KeyboardState PlainDigit(int slot) => Held(Microsoft.Xna.Framework.Input.Keys.D0 + slot);

    private static void Edit(ConnectionSession session, BrowserHangarModel hangar)
        => Assert.True(hangar.ViewModel!.ChooseOffer(hangar.Shop!.Slots[0], Gun));

    // ── item 1/2: Ctrl+digit saves, persists and cues on success only ──────────

    [Fact]
    public void Ctrl_digit_saves_the_pending_loadout_writes_the_core_file_and_cues_the_positive_click()
    {
        var resident = new ResidentProfileStorage();
        resident.WriteAllText("player.json", "{\"Pilot\":\"pilot\"}");
        var (session, hangar) = Docked(storage: resident);
        Assert.True(Start(session, hangar));
        var sink = new RecordingUiSink();
        hangar.UiSounds = sink;
        Edit(session, hangar);
        var saved = hangar.Shop!.ChosenParts.ToArray();
        Assert.Contains(saved, p => p.PartId == Gun);

        hangar.HandleDigitKeys(CtrlDigit(3), session.World);

        // Native SaveCustomLoadout(m_pship, 3) — the slot holds the pending loadout.
        Assert.True(hangar.CustomLoadouts.Has(Scout, 3));
        // The per-core file (loadouts_<IGCStaticFile>, clintlib.h:1903-1975,1956-1957)
        // is written through the browser's resident profile storage and does not
        // touch any other profile file.
        var snapshot = resident.Snapshot();
        Assert.Contains("loadouts_pcore001.json", snapshot.Keys);
        Assert.Equal("{\"Pilot\":\"pilot\"}", resident.ReadAllText("player.json"));
        Assert.Contains("\"slot\": 3", snapshot["loadouts_pcore001.json"]);
        // Native's chat line + positiveButtonClickSound on a successful file save.
        Assert.Contains($"Saved Scout loadout 3", ChatLines(session));
        Assert.Equal(["positive"], sink.Cues);

        // A held digit fires once (native's ks.bDown edge): no second cue, no new line.
        hangar.HandleDigitKeys(CtrlDigit(3), session.World);
        Assert.Equal(["positive"], sink.Cues);
        Assert.Single(ChatLines(session), line => line == "Saved Scout loadout 3");

        // Release, then a fresh press works again.
        hangar.HandleDigitKeys(Held(), session.World);
        hangar.HandleDigitKeys(CtrlDigit(3), session.World);
        Assert.Equal(["positive", "positive"], sink.Cues);
    }

    [Fact]
    public void A_refused_slot_file_save_posts_the_line_but_not_the_positive_click()
    {
        var refusing = new RefusingStorage();
        var (session, hangar) = Docked(storage: refusing);
        Assert.True(Start(session, hangar));
        var sink = new RecordingUiSink();
        hangar.UiSounds = sink;
        Edit(session, hangar);

        hangar.HandleDigitKeys(CtrlDigit(1), session.World);

        // Native load.cpp:2233-2235: the line is posted first, the cue is gated on
        // the file save's success.
        Assert.Contains("Saved Scout loadout 1", ChatLines(session));
        Assert.Empty(sink.Cues);
        Assert.Contains("file saved=False", hangar.LastAction);
        Assert.True(hangar.CustomLoadouts.Has(Scout, 1));
    }

    // ── item 2: plain digit restores, unconditionally cues mountSound ─────────

    [Fact]
    public void Plain_digit_restores_the_slot_posts_the_line_and_cues_the_mount_sound()
    {
        var resident = new ResidentProfileStorage();
        var (session, hangar) = Docked(storage: resident);
        Assert.True(Start(session, hangar));
        var sink = new RecordingUiSink();
        hangar.UiSounds = sink;
        Edit(session, hangar);
        hangar.Shop!.SaveCustomLoadoutToSlot(2);
        var saved = hangar.Shop.ChosenParts.ToArray();

        // Change the pending loadout so the restore is observable.
        hangar.Shop.RevertToCurrentLoadout();
        Assert.DoesNotContain(saved, p => hangar.Shop.ChosenParts.Contains(p));

        hangar.HandleDigitKeys(PlainDigit(2), session.World);

        Assert.Contains(saved, p => hangar.Shop.ChosenParts.Contains(p));
        Assert.Contains("Loaded Scout loadout 2", ChatLines(session));
        // mountSound plays unconditionally (load.cpp:2247).
        Assert.Equal(["mount"], sink.Cues);
    }

    [Fact]
    public void Restoring_an_untouched_slot_gives_the_hull_default_and_a_saved_empty_slot_stays_empty()
    {
        var resident = new ResidentProfileStorage();
        var (session, hangar) = Docked(storage: resident);
        Assert.True(Start(session, hangar));
        var sink = new RecordingUiSink();
        hangar.UiSounds = sink;
        Edit(session, hangar);

        // Native RefreshLoadout -> ReplaceLoadout with no cached link buys the
        // hull's default (clintlib.h:1796-1800): an untouched slot is NOT empty.
        hangar.HandleDigitKeys(PlainDigit(8), session.World);
        Assert.NotEmpty(hangar.Shop!.ChosenParts);
        Assert.Contains("Loaded Scout loadout 8", ChatLines(session));
        Assert.Equal(["mount"], sink.Cues);

        // Only a slot the player saved EMPTY restores empty (a found, empty link).
        hangar.HandleDigitKeys(Held(), session.World);   // release slot 8
        hangar.Shop.RevertToCurrentLoadout();
        hangar.Shop.SaveCustomLoadoutToSlot(9);
        hangar.HandleDigitKeys(CtrlDigit(9), session.World);   // save the empty loadout, slot 9
        hangar.HandleDigitKeys(Held(), session.World);   // release slot 9
        hangar.Shop.ApplyDefaultLoadout();
        Assert.NotEmpty(hangar.Shop.ChosenParts);
        hangar.HandleDigitKeys(PlainDigit(9), session.World);
        Assert.Empty(hangar.Shop.ChosenParts);
    }

    // ── item 2/3: the guards ───────────────────────────────────────────────────

    [Fact]
    public void Shift_and_alt_digits_do_nothing()
    {
        var resident = new ResidentProfileStorage();
        var (session, hangar) = Docked(storage: resident);
        Assert.True(Start(session, hangar));
        var sink = new RecordingUiSink();
        hangar.UiSounds = sink;
        Edit(session, hangar);
        var pending = hangar.Shop!.ChosenParts.ToArray();
        int chats = session.World.Events.Chats.Count;

        hangar.HandleDigitKeys(Held(Microsoft.Xna.Framework.Input.Keys.D4, Microsoft.Xna.Framework.Input.Keys.LeftShift), session.World);
        hangar.HandleDigitKeys(Held(Microsoft.Xna.Framework.Input.Keys.D5, Microsoft.Xna.Framework.Input.Keys.LeftAlt), session.World);
        hangar.HandleDigitKeys(Held(Microsoft.Xna.Framework.Input.Keys.D6, Microsoft.Xna.Framework.Input.Keys.LeftShift,
            Microsoft.Xna.Framework.Input.Keys.RightAlt), session.World);

        Assert.Equal(chats, session.World.Events.Chats.Count);
        Assert.Empty(sink.Cues);
        Assert.Equal(pending, hangar.Shop.ChosenParts);
        Assert.False(hangar.CustomLoadouts.Has(Scout, 4));
        Assert.False(hangar.CustomLoadouts.Has(Scout, 5));
        Assert.False(hangar.CustomLoadouts.Has(Scout, 6));
    }

    [Fact]
    public void A_digit_typed_in_the_chat_composer_neither_saves_nor_restores()
    {
        var resident = new ResidentProfileStorage();
        var (session, hangar) = Docked(storage: resident);
        Assert.True(Start(session, hangar));
        var sink = new RecordingUiSink();
        hangar.UiSounds = sink;
        Edit(session, hangar);
        var pending = hangar.Shop!.ChosenParts.ToArray();
        int chats = session.World.Events.Chats.Count;

        // Native load.cpp:2221: !GetConsoleData()->IsTakingKeystrokes().
        hangar.HandleDigitKeys(CtrlDigit(1), session.World, consoleTakesKeystrokes: true);
        hangar.HandleDigitKeys(PlainDigit(1), session.World, consoleTakesKeystrokes: true);
        Assert.Equal(chats, session.World.Events.Chats.Count);
        Assert.Empty(sink.Cues);
        Assert.False(hangar.CustomLoadouts.Has(Scout, 1));
        Assert.Equal(pending, hangar.Shop.ChosenParts);

        // The same keys with the composer closed do fire, so the guard is the cause.
        hangar.HandleDigitKeys(CtrlDigit(1), session.World);
        Assert.Contains("Saved Scout loadout 1", ChatLines(session));
    }

    [Fact]
    public void Outside_the_hangar_the_digits_do_nothing()
    {
        var hangar = new BrowserHangarModel { Catalog = Catalog() };
        var sink = new RecordingUiSink();
        hangar.UiSounds = sink;
        var session = new ConnectionSession();

        hangar.HandleDigitKeys(CtrlDigit(1), session.World);
        hangar.HandleDigitKeys(PlainDigit(1), session.World);

        Assert.False(hangar.Active);
        Assert.Empty(sink.Cues);
        Assert.Empty(session.World.Events.Chats);
    }

    [Fact]
    public void A_berthed_gunner_or_observer_never_reads_the_digits()
    {
        var resident = new ResidentProfileStorage();
        var (session, hangar) = Docked(gunner: true);
        Assert.True(Start(session, hangar));
        // Native guard m_pship->GetParentShip() == NULL (load.cpp:2221): a
        // parented ship (turret gunner = 2, observer = 1) owns no hangar digits.
        Assert.Equal(2, hangar.BoardState);
        var sink = new RecordingUiSink();
        hangar.UiSounds = sink;
        int chats = session.World.Events.Chats.Count;

        hangar.HandleDigitKeys(CtrlDigit(1), session.World);
        hangar.HandleDigitKeys(PlainDigit(1), session.World);

        Assert.Equal(chats, session.World.Events.Chats.Count);
        Assert.Empty(sink.Cues);
        Assert.False(hangar.CustomLoadouts.Has(Scout, 1));
    }

    // ── item 3: the Loadout V2 focus-digit rule (P1015) ───────────────────────

    [Fact]
    public void On_the_loadout_screen_a_digit_bound_to_a_focus_verb_stays_that_verb()
    {
        var resident = new ResidentProfileStorage();
        var (session, hangar) = Docked(storage: resident);
        // The production predicate is the shared rule over the live key map
        // (CustomLoadoutDigits.IsFocusDigit); the harness injects "1 is a focus verb".
        hangar.FocusDigit = key => key == Keys.D1;
        Assert.True(hangar.FocusDigit(Keys.D1));

        Assert.True(Start(session, hangar));
        var sink = new RecordingUiSink();
        hangar.UiSounds = sink;
        Edit(session, hangar);
        var pending = hangar.Shop!.ChosenParts.ToArray();
        int chats = session.World.Events.Chats.Count;
        Assert.Equal(BrowserHangarScreen.Loadout, hangar.Screen);

        // The digit is the focus verb: no restore, no line, no cue.
        hangar.HandleDigitKeys(PlainDigit(1), session.World);
        Assert.Equal(chats, session.World.Events.Chats.Count);
        Assert.Empty(sink.Cues);
        Assert.Equal(pending, hangar.Shop.ChosenParts);

        // The verb itself still runs on the same key (LoadoutV2Input.Keys).
        var keys = LoadoutV2Input.Keys(action => ActionDown(action), control: false);
        Assert.True(keys.FocusHulls);

        // Ctrl+digit is the save and wins over the focus binding (native tests
        // bControl first, load.cpp:2228).
        hangar.HandleDigitKeys(Held(), session.World);   // release slot 1
        hangar.HandleDigitKeys(CtrlDigit(1), session.World);
        Assert.True(hangar.CustomLoadouts.Has(Scout, 1));
        Assert.Contains("Saved Scout loadout 1", ChatLines(session));

        static bool ActionDown(string action) => action == LoadoutV2Input.FocusHullsAction;
    }

    // ── item 2: the reserved-chord decision, pinned in both layouts ──────────

    /// <summary>The docked screens' verbs (Game1.Panes.cs:305-357, Game1.LoadoutV2Input.cs
    /// Keys) — none of them may claim a digit chord, or a Ctrl+digit would fire a verb
    /// instead of the native slot.</summary>
    private static readonly string[] HangarActions =
    [
        "MenuUp", "MenuDown", "MenuLeft", "MenuRight", "MenuSelect", "MenuConfirm", "MenuBack",
        "ShopTabSwitch", "ShopLaunch", "ShopUndock", "ShopCycleHullPrev", "ShopCycleHullNext", "MainMenu",
        "LoadoutDefault",
    ];

    [Theory]
    [InlineData(InputLayout.Port)]
    [InlineData(InputLayout.Native)]
    public void Hangar_custom_loadout_digits_keep_the_native_chords_which_no_reserved_default_claims(InputLayout layout)
    {
        var map = new ActionMap(InputActionCatalog.Definitions, layout);
        foreach (var decision in BrowserHangarChords.Decisions)
        {
            // The finding is recorded with its reason and sources, and nothing in the
            // browser's adaptation table replaces it.
            Assert.False(decision.Replaced);
            Assert.False(string.IsNullOrWhiteSpace(decision.Reason));
            Assert.False(string.IsNullOrWhiteSpace(decision.Source));
            Assert.Null(BrowserKeyboardBindings.ReservedReason(decision.Binding));
            Assert.DoesNotContain(BrowserKeyboardBindings.ReservedDefaults, rule => rule.Replacement == decision.Binding);
            // No docked verb in this layout owns the chord.
            foreach (var action in HangarActions)
                Assert.NotEqual(decision.Binding, map.BindingOf(action));
        }

        // Every top-row slot keeps the native chords free in both layouts:
        // Ctrl+digit (save), Ctrl+Shift+digit (also a save — native tests only
        // bControl) and plain digit (restore, unless the user binds a focus verb).
        for (int slot = 0; slot < CustomLoadoutDigits.SlotCount; slot++)
        {
            var key = Keys.D0 + slot;
            foreach (var chord in new[]
                     {
                         new KeyBinding(key, InputModifiers.Control),
                         new KeyBinding(key, InputModifiers.Control | InputModifiers.Shift),
                         new KeyBinding(key, InputModifiers.None),
                     })
            {
                Assert.Null(BrowserKeyboardBindings.ReservedReason(chord));
                Assert.DoesNotContain(BrowserKeyboardBindings.ReservedDefaults, rule => rule.Replacement == chord);
                foreach (var action in HangarActions)
                    Assert.NotEqual(chord, map.BindingOf(action));
            }
        }
        // The two chords the digits actually read are exactly native's.
        Assert.Equal(new KeyBinding(Keys.D0, InputModifiers.Control), BrowserHangarChords.Decisions[0].Binding);
        Assert.Equal(new KeyBinding(Keys.D0, InputModifiers.None), BrowserHangarChords.Decisions[1].Binding);
    }
}
