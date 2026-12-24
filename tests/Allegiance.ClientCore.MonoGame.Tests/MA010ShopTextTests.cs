using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.TestInfra;
using Allegiance.Tools.ShopTexts;
using Kind = Allegiance.ClientCore.MonoGame.Rendering.LoadoutV2Layout.Kind;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-010, MA-011 — "what is this for?": the sentences, the numbers they rest on, and the line in the shop.</summary>
public class MA010ShopTextTests
{
    private static StaticCore Core(string file = ShopCatalog.CoreFileName)
        => StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), file)));

    private static string CheckTable()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, ShopTextsCli.TablePath)).Replace("\r\n", "\n");
    }

    private static ShopTextItem Item(StaticCore core, ShopTextKind kind, string name)
        => ShopTexts.OwnedItems(core, ShopTexts.Faction).Single(i => i.Kind == kind && i.Name == name);

    /// <summary>The same core with one ship changed, as a core edit would do it.</summary>
    private static void Edit(StaticCore core, string ship, Func<DataHullTypeIGC, DataHullTypeIGC> change)
    {
        short id = Item(core, ShopTextKind.Ship, ship).Id;
        var hulls = Assert.IsAssignableFrom<IDictionary<short, DataHullTypeIGC>>(core.HullTypes);
        hulls[id] = change(hulls[id]);
    }

    // ── the sentences ───────────────────────────────────────────────────────

    [Fact]
    public void Sentences_are_short_and_use_only_letters_the_fonts_have()
    {
        Assert.NotEmpty(ShopTexts.Lines);
        Assert.Equal(ShopTexts.Lines.Count, ShopTexts.Lines.Select(l => (l.Kind, l.Name)).Distinct().Count());
        foreach (var line in ShopTexts.Lines)
        {
            Assert.True(line.Sentence.Length <= ShopTexts.MaxLength, $"{line.Name}: {line.Sentence.Length} characters");
            Assert.All(line.Sentence, c => Assert.InRange(c, ' ', '~'));   // HUD.spritefont and HUDModern.spritefont: 32-126
            Assert.Equal(line.Sentence.Trim(), line.Sentence);
            if (line.Sentence.Length > 0) Assert.True(line.Basis.Length > 0, $"{line.Name} rests on nothing");
            else Assert.True(line.Doubt.Length > 0, $"{line.Name} is missing and does not say why");
        }
    }

    [SkippableFact]
    public void Every_item_the_Iron_Coalition_can_own_has_a_sentence_or_is_listed_as_missing_and_every_claim_holds()
    {
        Require.Artwork();
        var core = Core();
        Assert.Empty(ShopTextsCli.Problems(core));
        Assert.Equal(["Weedcore 03"], ShopTexts.Lines.Where(l => l.Sentence.Length == 0).Select(l => l.Name));
        // A line taken away is named.
        var without = ShopTexts.Lines.Where(l => l.Name != "PW Gat Gun 1").ToArray();
        Assert.Contains("Part \"PW Gat Gun 1\" has no sentence and is not listed as missing", ShopTextsCli.Problems(core, without));
    }

    [SkippableFact]
    public void No_sentence_repeats_the_original_description()
    {
        Require.Artwork();
        var core = Core();
        var originals = core.HullTypes.Values.Select(h => h.Description)
            .Concat(new ResearchTree(core, core.Civilizations.Values.First(c => c.Name == ShopTexts.Faction).CivilizationId).Parts.Select(p => p.Description))
            .Where(d => d is { Length: > 0 }).SelectMany(d => d.Split('.')).Select(d => d.Trim()).Where(d => d.Length > 20).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(originals);
        Assert.DoesNotContain(ShopTexts.Lines, l => originals.Any(o => l.Sentence.Contains(o, StringComparison.OrdinalIgnoreCase)));
    }

    [SkippableFact]
    public void The_check_table_has_the_numbers_of_the_core_and_a_changed_core_names_the_sentence()
    {
        Require.Artwork();
        var core = Core();
        Assert.Empty(ShopTextsCli.Changes(CheckTable(), ShopTextsCli.Table(core)));

        // Still true, but the number is another one: look again.
        Edit(core, "Adv Scout", h => h with { Speed = h.Speed + 1 });
        var changes = ShopTextsCli.Changes(CheckTable(), ShopTextsCli.Table(core));
        Assert.Contains(changes, c => c.StartsWith("look again at Ship \"Adv Scout\"", StringComparison.Ordinal) && c.Contains("speed 181 >"));
        Assert.Empty(ShopTextsCli.Problems(core));

        // No longer true.
        Edit(core, "Adv Scout", h => h with { Speed = 10 });
        Assert.Contains(ShopTextsCli.Problems(core), p => p.StartsWith("Ship \"Adv Scout\"", StringComparison.Ordinal) && p.Contains("is not supported"));
    }

    // ── which items get one ─────────────────────────────────────────────────

    [SkippableFact]
    public void Another_faction_another_core_and_an_untrue_sentence_show_nothing()
    {
        Require.Artwork();
        Assert.Null(ShopTexts.For(null));
        var core = Core();
        var texts = ShopTexts.For(core)!;
        Assert.Same(texts, ShopTexts.For(core));
        short scout = Item(core, ShopTextKind.Ship, "Scout").Id;
        Assert.StartsWith("For exploring", texts.Ship(scout));
        var others = core.HullTypes.Values.Where(h => h.Name == "Scout" && h.HullId != scout).ToArray();
        Assert.NotEmpty(others);
        Assert.All(others, h => Assert.Null(texts.Ship(h.HullId)));
        Assert.Null(texts.Part(null));

        var edited = Core();
        Edit(edited, "Adv Scout", h => h with { Speed = 10 });
        Assert.Null(ShopTexts.For(edited)!.Ship(Item(edited, ShopTextKind.Ship, "Adv Scout").Id));
        Assert.NotNull(ShopTexts.For(edited)!.Ship(scout));

        // The training core's Troop Transport has guns, so "It has no guns" must not appear there.
        var training = Core("PCore014.igc");
        Assert.Null(ShopTexts.For(training)!.Ship(Item(training, ShopTextKind.Ship, "Troop Transport").Id));
        Assert.NotNull(ShopTexts.For(training)!.Ship(Item(training, ShopTextKind.Ship, "Scout").Id));

        var stranger = Core();
        var civs = Assert.IsAssignableFrom<IDictionary<short, DataCivilizationIGC>>(stranger.Civilizations);
        foreach (var (id, civ) in civs.Where(c => c.Value.Name == ShopTexts.Faction).ToArray()) civs[id] = civ with { Name = "Somebody else" };
        Assert.Null(ShopTexts.For(stranger)!.Ship(scout));
    }

    // ── the line in the shop ────────────────────────────────────────────────

    [Fact]
    public void The_flag_is_off_by_default_and_belongs_to_the_loadout_screen()
    {
        var flag = VisualFlags.Find(VisualFlags.ItemPurposeKey)!;
        Assert.False(flag.DefaultOn);
        Assert.Equal(VisualFlags.LoadoutV2Key, flag.RequiresKey);
    }

    [SkippableTheory]
    [InlineData(640, 480)]
    [InlineData(800, 600)]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    public void The_longest_sentence_fits_and_moves_nothing(int width, int height)
    {
        Require.Artwork();
        var rig = new Rig(width, height);
        var with = rig.Layout;
        var without = LoadoutV2Presentation.Build(rig.Model, null, rig.Sheet(), rig.Input).Layout(width, height, 1f, rig.Input);
        Assert.Equal(without.Elements, with.Elements);
        Assert.Equal(without.Regions, with.Regions);

        // Classic and Modern draw this screen with the same font: 11 x 22 pixels a character (measured by ma010-shop-text-proof).
        var line = LoadoutV2Renderer.PurposeBounds(with);
        float scale = MathF.Min(LoadoutV2Renderer.PurposeScale * with.Scale, line.Height / 22f);
        Assert.True(ShopTexts.MaxLength * 11f * scale <= line.Width, $"{ShopTexts.MaxLength * 11f * scale} > {line.Width}");
        Assert.True(line.Y >= with.Footer.Y + 28 + 22 && line.Bottom <= with.Footer.Bottom && line.Right <= width);
        Assert.All(with.Elements, e => Assert.True(e.Bounds.Bottom <= line.Y));
    }

    [SkippableFact]
    public void Mouse_keyboard_pad_and_touch_all_show_the_item_they_are_on()
    {
        Require.Artwork();
        var rig = new Rig(1280, 720);
        string? Hull(int i) => rig.Texts.Ship(rig.Model.HullRows[i].HullId);
        string? Slot(int i) => rig.Texts.Part(rig.Model.SlotRows[i].ChosenPartId);
        Assert.NotNull(Hull(0)); Assert.NotNull(Hull(1)); Assert.NotNull(Slot(0));
        Assert.NotEqual(Hull(0), Hull(1));

        // Mouse over a ship, then over a mounted part.
        rig.Step(at: rig.Center(Kind.Hull, 1));
        Assert.Equal(Hull(1), rig.Purpose);
        rig.Step(at: rig.Center(Kind.Slot, 0));
        Assert.Equal(Slot(0), rig.Purpose);

        // The mouse stays there while the keyboard moves the focus: the focus wins, until the mouse moves again.
        var rest = rig.Center(Kind.Slot, 0);
        rig.Step(new LoadoutV2Keys(FocusHulls: true), rest); rig.Step(at: rest);
        int start = rig.Input.HullFocus, step = start == 0 ? 1 : -1;
        Assert.Equal(Hull(start), rig.Purpose);
        rig.Step(step > 0 ? new LoadoutV2Keys(Down: true) : new LoadoutV2Keys(Up: true), rest); rig.Step(at: rest);
        Assert.Equal(Hull(start + step), rig.Purpose);
        rig.Step(at: (rest.X + 1, rest.Y));
        Assert.Equal(Slot(0), rig.Purpose);

        // Gamepad: X steps to the slots, A opens the first one, the D-pad walks its parts. Row 0 is "empty": nothing to say.
        void Pad(LoadoutV2Pad pad) { rig.Step(LoadoutV2Input.Keys(_ => false, false, pad)); rig.Step(); }
        Pad(new LoadoutV2Pad(X: true));
        Assert.Equal(LoadoutV2Column.Slots, rig.Input.Column);
        Assert.Equal(Slot(rig.Input.SlotFocus), rig.Purpose);
        Pad(new LoadoutV2Pad(A: true));
        while (rig.Input.OfferFocus > 0) Pad(new LoadoutV2Pad(Up: true));
        Assert.Null(rig.Purpose);
        Pad(new LoadoutV2Pad(Down: true));
        string? offer = rig.Texts.Part(rig.Model.Offers[0].PartId);
        Assert.NotNull(offer);
        Assert.Equal(offer, rig.Purpose);
        rig.Input.ClosePicker(rig.Model); rig.Draw();

        // Touch: a tap on a ship shows that ship.
        var tap = rig.Center(Kind.Hull, 1);
        rig.Input.Tap(rig.Model, rig.Layout, tap.X, tap.Y); rig.Draw();
        Assert.Equal(rig.Texts.Ship(rig.Shop.EffectiveHullId), rig.Purpose);
        Assert.Equal(Hull(1), rig.Purpose);
    }

    [SkippableFact]
    public void Without_the_flag_no_row_has_a_sentence()
    {
        Require.Artwork();
        var rig = new Rig(1280, 720);
        var frame = LoadoutV2Presentation.Build(rig.Model, null, rig.Sheet(), rig.Input);
        Assert.All(frame.Hulls.Concat(frame.Slots).Concat(frame.Offers), r => Assert.Null(r.Purpose));
        Assert.Null(frame.PurposeFor(rig.Layout.Elements.First(e => e.Kind == Kind.Hull)));
    }

    /// <summary>The Iron Coalition's first station with everything researched, driven as Game1 drives it.</summary>
    private sealed class Rig
    {
        public readonly ShopModel Shop;
        public readonly LoadoutV2Model Model;
        public readonly LoadoutV2Input Input = new();
        public readonly ShopTexts Texts;
        public LoadoutV2Layout Layout = null!;
        private LoadoutV2Presentation _frame = null!;
        private readonly ShopCatalog _catalog;
        private readonly int _width, _height;

        public Rig(int width, int height)
        {
            (_width, _height) = (width, height);
            var core = Core();
            Texts = ShopTexts.For(core)!;
            _catalog = ShopCatalog.FromCore(core)!;
            var civ = core.Civilizations.Values.First(c => c.Name == ShopTexts.Faction);
            var station = core.StationTypes[civ.InitialStationTypeId];
            var techs = BucketCatalog.ReachableTechs(core, TechTreeBitMask.FromBytes(civ.TtbmBaseTechs));
            var offered = _catalog.FilteredFor(station.TtbmLocal, techs);
            var first = new ShopModel(offered, offered.Hulls.First(h => Texts.Ship(h.HullId) is not null).HullId, [], 10000);
            first.ApplyDefaultLoadout();
            Shop = new ShopModel(offered, first.EffectiveHullId, first.ChosenParts.ToArray(), 10000);
            Model = new LoadoutV2Model(Shop, offered.Hulls, techs, station.TtbmLocal, techs);
            Draw();
            Step();
        }

        public string? Purpose => _frame.PurposeFor(Input.HoverIn(Layout));

        public ShipStatSheet Sheet() => ShipStatSheet.Build(_catalog.Hulls.First(h => h.HullId == Shop.EffectiveHullId),
            Shop.ChosenParts.Where(p => p.MountId < 0x80).Select(p => new MountedStatPart(Shop.PartById(p.PartId)!.Value, p.MountId)).ToArray(),
            lookup: new StaticCoreShipStatLookup(_catalog.Core!));

        public void Draw()
        {
            _frame = LoadoutV2Presentation.Build(Model, null, Sheet(), Input, texts: Texts);
            Layout = _frame.Layout(_width, _height, 1f, Input);
        }

        public void Step(LoadoutV2Keys keys = default, (float X, float Y)? at = null)
        {
            Input.Step(Model, Layout, true, keys, at is { } p ? new LoadoutV2Pointer(p.X, p.Y, false, 0) : null);
            Draw();
        }

        public (float X, float Y) Center(Kind kind, int index)
        {
            var bounds = Layout.Elements.First(e => e.Kind == kind && e.Index == index).Bounds;
            return (bounds.CenterX, bounds.CenterY);
        }
    }
}
