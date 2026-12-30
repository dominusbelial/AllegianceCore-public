using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Tests.Skins;

/// <summary>MA-048 — a player's own skins from a folder. Every test uses its own temporary folder.</summary>
public sealed class HudSkinFolderMa048Tests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ma048-").FullName;
    private string Skins => Path.Combine(_dir, "skins");
    public void Dispose() => Directory.Delete(_dir, true);

    private static string Skin(string id = "mine", string name = "Mine", string @base = "modern", Action<JsonObject>? change = null)
    {
        var json = new JsonObject
        {
            ["Schema"] = "hud-skin-1", ["Id"] = id, ["Name"] = name, ["Version"] = "1.0.0", ["Base"] = @base,
            ["Palette"] = new JsonObject
            { ["Primary"] = "#102030", ["Dim"] = "#405060", ["Hot"] = "#708090", ["Plate"] = "#0A0B0C", ["Keyline"] = "#0D0E0F" },
        };
        change?.Invoke(json);
        return json.ToJsonString();
    }

    private void Put(string file, string text)
    {
        Directory.CreateDirectory(Skins);
        File.WriteAllText(Path.Combine(Skins, file), text);
    }

    private HudSkinCatalog Load() => HudSkinFolder.LoadCatalog(Skins);

    [Fact]
    public void Folder_is_beside_the_player_settings()
        => Assert.Equal(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(IntroPreferences.FilePath))!, "skins"), HudSkinFolder.DefaultPath);

    [Fact]
    public void Valid_file_is_offered_after_the_built_in_skins()
    {
        Put("mine.skin.json", Skin());
        var catalog = Load();
        Assert.Empty(catalog.Problems);
        var skin = Assert.Single(catalog.PlayerSkins);
        Assert.Equal(("mine", "Mine", "modern"), (skin.Id, skin.Name, skin.Base));
        Assert.False(skin.Defaults.SelectionBracket);
        Assert.True(skin.Defaults.RadarDeclutter);
        Assert.Equal(4, catalog.Installed.Count);
    }

    [Fact]
    public void Byte_order_mark_is_accepted()
    {
        Directory.CreateDirectory(Skins);
        File.WriteAllText(Path.Combine(Skins, "a.json"), Skin(), new UTF8Encoding(true));
        Assert.Single(Load().PlayerSkins);
    }

    [Fact]
    public void Broken_files_are_refused_with_a_reason_and_the_others_still_load()
    {
        Put("1-broken.json", "{\n \"Schema\": \"hud-skin-1\",\n oops }");
        Put("2-empty.json", "");
        Put("3-good.json", Skin());
        Put("4-list.json", "[]");
        var catalog = Load();
        Assert.Equal("mine", Assert.Single(catalog.PlayerSkins).Id);
        Assert.Equal(["1-broken.json: not valid JSON (line 3).", "2-empty.json: the file is empty.",
            "4-list.json: the file must be a { } block."], catalog.Problems);
    }

    public static TheoryData<string, string, string> BadFields => new()
    {
        { "Schema", "\"hud-skin-2\"", "Schema must be" },
        { "Id", "\"Mine\"", "Id must be" },
        { "Id", "\"../mine\"", "Id must be" },
        { "Id", "\"\"", "Id must be" },
        { "Id", "7", "Id must be a text" },
        { "Name", "\" Mine\"", "Name must be" },
        { "Name", "\"M\\u00efne\"", "Name must be" },
        { "Name", "\"123456789012345678901234567890123\"", "Name must be" },
        { "Name", "\"\\ud800\"", "broken" },
        { "Version", "\"1 0\"", "Version must be" },
        { "Base", "\"jet\"", "Base must be" },
        { "Base", "null", "Base must be a text" },
        { "Variant", "\"amber\"", "unknown field 'Variant'" },
        { "File", "\"/etc/passwd\"", "unknown field 'File'" },
        { "Defaults", "true", "Defaults must be a { } block" },
        { "Defaults", "{\"SelectionBracket\":true}", "cannot turn on the box around the target" },
        { "Defaults", "{\"RadarDeclutter\":1}", "must be true or false" },
        { "Defaults", "{\"Level\":99}", "player's own option" },
        { "Defaults", "{\"Level\":\"Full\"}", "player's own option" },
        { "Defaults", "{\"GaugePercentage\":true}", "unknown field 'Defaults.GaugePercentage'" },
        { "Palette", "{\"Primary\":\"#102030\"}", "Palette.Dim is missing" },
        { "Palette", "{\"Primary\":\"#1020300\",\"Dim\":\"#405060\",\"Hot\":\"#708090\",\"Plate\":\"#0A0B0C\",\"Keyline\":\"#0D0E0F\"}", "not a #RRGGBB colour" },
        { "Palette", "{\"Primary\":300,\"Dim\":\"#405060\",\"Hot\":\"#708090\",\"Plate\":\"#0A0B0C\",\"Keyline\":\"#0D0E0F\"}", "Palette.Primary must be a text" },
    };

    [Theory]
    [MemberData(nameof(BadFields))]
    public void Every_field_is_checked(string field, string value, string reason)
    {
        string json = Skin(change: o => o.Remove(field));
        json = json[..^1] + $",\"{field}\":{value}}}";
        Put("a.json", json);
        var catalog = Load();
        Assert.Empty(catalog.PlayerSkins);
        Assert.Contains(reason, Assert.Single(catalog.Problems));
    }

    [Theory]
    [InlineData("Schema")]
    [InlineData("Id")]
    [InlineData("Name")]
    [InlineData("Version")]
    [InlineData("Base")]
    public void A_missing_field_is_named(string field)
    {
        Put("a.json", Skin(change: o => o.Remove(field)));
        Assert.Equal($"a.json: {field} is missing.", Assert.Single(Load().Problems));
    }

    [Fact]
    public void A_repeated_field_and_a_broken_field_name_are_refused()
    {
        Put("a.json", Skin()[..^1] + ",\"Base\":\"classic\"}");
        Put("b.json", Skin()[..^1] + ",\"\\ud800\":1}");
        Assert.Equal(["a.json: field 'Base' is there twice.", "b.json: the file has a broken \\u character."], Load().Problems);
    }

    [Fact]
    public void Radar_declutter_is_refused_where_it_does_nothing()
    {
        Put("a.json", Skin(@base: "classic", change: o => o["Defaults"] = new JsonObject { ["RadarDeclutter"] = true }));
        Assert.Contains("only with Base", Assert.Single(Load().Problems));
    }

    [Fact]
    public void Size_limit_counts_bytes_to_the_last_one()
    {
        string skin = Skin();
        Put("fits.json", skin + new string(' ', HudSkinFolder.MaxBytes - skin.Length));
        Put("over.json", Skin("other", "Other") + new string(' ', HudSkinFolder.MaxBytes));
        var catalog = Load();
        Assert.Single(catalog.PlayerSkins);
        Assert.Equal("over.json: the file is larger than 16 KB.", Assert.Single(catalog.Problems));
    }

    [Fact]
    public void Only_the_first_files_are_read()
    {
        for (int i = 0; i < HudSkinFolder.MaxFiles + 2; i++) Put($"{i:00}.json", Skin($"s{i}", $"S{i}"));
        var catalog = Load();
        Assert.Equal(HudSkinFolder.MaxFiles, catalog.PlayerSkins.Count);
        Assert.Equal("s0", catalog.PlayerSkins[0].Id);
        Assert.Equal("2 more file(s) not read: the limit is 32.", Assert.Single(catalog.Problems));
    }

    [Fact]
    public void Duplicate_ids_and_names_keep_the_first()
    {
        Put("a.json", Skin("one", "One"));
        Put("b.json", Skin("one", "Two"));
        Put("c.json", Skin("three", "ONE"));
        var catalog = Load();
        Assert.Equal("One", Assert.Single(catalog.PlayerSkins).Name);
        Assert.Equal(["b.json: Id 'one' is already used by another skin.", "c.json: Name 'ONE' is already used by another skin."], catalog.Problems);
    }

    [Theory]
    [InlineData("classic", "Mine", "Id 'classic'")]
    [InlineData("modern", "Mine", "Id 'modern'")]
    [InlineData("jet", "Mine", "Id 'jet'")]
    [InlineData("mine", "Classic", "Name 'Classic'")]
    [InlineData("mine", "MODERN", "Name 'MODERN'")]
    [InlineData("mine", "Jet amber", "Name 'Jet amber'")]
    public void Built_in_skins_cannot_be_replaced_or_copied_by_name(string id, string name, string reason)
    {
        Put("a.json", Skin(id, name));
        var catalog = Load();
        Assert.Empty(catalog.PlayerSkins);
        Assert.Equal($"a.json: {reason} belongs to a built-in skin.", Assert.Single(catalog.Problems));
        var builtIn = new HudSkinCatalog();
        foreach (string own in new[] { HudSkinIds.Classic, HudSkinIds.Modern, HudSkinIds.Jet })
            Assert.Equal(builtIn.TryGet(own), catalog.TryGet(own));
    }

    [Fact]
    public void Links_and_sub_folders_are_not_followed()
    {
        string outside = Path.Combine(_dir, "outside.json");
        File.WriteAllText(outside, Skin());
        Directory.CreateDirectory(Path.Combine(Skins, "sub"));
        Directory.CreateDirectory(Path.Combine(Skins, "folder.json"));
        File.WriteAllText(Path.Combine(Skins, "sub", "deep.json"), Skin());
        Assert.Empty(Load().Problems);
        try { File.CreateSymbolicLink(Path.Combine(Skins, "link.json"), outside); }
        catch (Exception e) when (OperatingSystem.IsWindows() && e is IOException or UnauthorizedAccessException) { return; }   // needs a right there
        var catalog = Load();
        Assert.Empty(catalog.PlayerSkins);
        Assert.Contains("links are not followed", Assert.Single(catalog.Problems));
    }

    [Fact]
    public void Problems_are_plain_text_whatever_the_file_is_called()
    {
        if (OperatingSystem.IsWindows()) return;   // such a name is not possible there
        Put("a\u001b[31m\n\u00e9.json", "x");
        Assert.All(Assert.Single(Load().Problems), c => Assert.InRange(c, ' ', '~'));
    }

    // ── no folder: nothing changes ────────────────────────────────────────
    [Theory]
    [InlineData(HudSkinIds.Classic, false)]
    [InlineData(HudSkinIds.Modern, true)]
    public void Without_a_folder_both_styles_are_as_before(string id, bool modern)
    {
        var catalog = Load();
        Assert.False(Directory.Exists(Skins));   // reading never creates it
        Assert.Empty(catalog.Problems);
        Assert.Equal(new HudSkinCatalog().Installed, catalog.Installed);
        var settings = Settings(id, catalog);
        Assert.Equal((modern ? HudStyle.Modern : HudStyle.Classic, modern, modern),
            (settings.Style, settings.SelectionBracketOn, settings.RadarDeclutterOn));
        Assert.Null(settings.MissingSkin);
        Assert.Null(HudSkinInk.For(catalog.TryGet(id)!));
        Assert.Empty(Game1.SkinProblemLines(catalog.Problems, true, 10, _ => true));
        var switcher = Switcher(settings);   // not disposed: its Modern renderer has no graphics to release
        Assert.Equal([HudSkinIds.Classic, HudSkinIds.Modern], switcher.Installed.Select(s => s.Definition.Id));
    }

    // ── choosing one ──────────────────────────────────────────────────────
    private HudSettings Settings(string skin, HudSkinCatalog catalog, string extra = "")
    {
        string path = Path.Combine(_dir, "hud.json");
        File.WriteAllText(path, $"{{\"Skin\":\"{skin}\"{extra}}}");
        return HudSettings.Load(path, true, null, catalog);
    }

    private static HudSkinSwitcher Switcher(HudSettings settings)
    {
        var classic = Adapter(new Hud()); var modern = Adapter(Uninitialized());
        return new(settings, classic, modern, null, settings.Catalog, null, settings.Catalog.PlayerSkins.Select(s =>
            new ResolvedHudSkin(s, new HudSkinRenderer(s.Base == HudSkinIds.Classic ? classic : modern, HudSkinInk.For(s)!))).ToArray());
    }

    [Theory]
    [InlineData("classic", HudStyle.Classic)]
    [InlineData("modern", HudStyle.Modern)]
    public void Chosen_skin_draws_with_its_base_and_survives_a_restart(string @base, HudStyle style)
    {
        Put("a.json", Skin(@base: @base));
        var settings = Settings(HudSkinIds.Classic, Load());
        var switcher = Switcher(settings);
        switcher.Cycle(-1);
        Assert.True(switcher.ApplyPending());
        Assert.Equal(("mine", @base), (switcher.Active.Definition.Id, switcher.Active.Renderer.Id));
        Assert.Equal((style, false), (settings.Style, settings.SelectionBracketOn));
        string path = Path.Combine(_dir, "hud.json");
        settings.Save(path);
        Assert.Equal("mine", HudSettings.Load(path, true, null, Load()).Skin);
        switcher.Cycle();
        switcher.ApplyPending();
        Assert.Equal(HudSkinIds.Classic, settings.Skin);
    }

    [Fact]
    public void Players_own_options_win_over_the_skin()
    {
        Put("a.json", Skin(change: o => o["Defaults"] = new JsonObject { ["RadarDeclutter"] = false }));
        var catalog = Load();
        Assert.False(Settings("mine", catalog).RadarDeclutterOn);
        var settings = Settings("mine", catalog, ",\"RadarDeclutter\":true,\"SelectionBracket\":true");
        Assert.True(settings.RadarDeclutterOn);
        Assert.True(settings.SelectionBracketOn);
    }

    [Fact]
    public void Missing_skin_falls_back_to_modern_with_a_message()
    {
        var settings = Settings("gone", Load());
        Assert.Equal((HudSkinIds.Modern, "gone"), (settings.Skin, settings.MissingSkin));
        var loaded = Game1.LoadHudSettings(Skins, Path.Combine(_dir, "hud.json"));
        Assert.Equal(HudSkinIds.Modern, loaded.Skin);
        Assert.Equal("HUD skin 'gone' was not found; using Modern.", Assert.Single(loaded.Catalog.Problems));
    }

    // ── what it changes ───────────────────────────────────────────────────
    private sealed class Hud() : HudRenderer(null!, null!, null!, null!)
    {
        public override void Draw(HudModel model, Viewport viewport) { }
    }
    private static ModernHudRenderer Uninitialized()
    {
        var modern = (ModernHudRenderer)RuntimeHelpers.GetUninitializedObject(typeof(ModernHudRenderer));
        GC.SuppressFinalize(modern);
        return modern;
    }
    private static HudSkinRenderer Adapter(HudRenderer drawing) => new(drawing,
        new HudSkinResources(_ => { }, (_, _) => { }, _ => { }, (_, _) => { }, _ => { }, _ => { }, _ => { }));

    [Fact]
    public void Built_in_skin_gets_its_own_colours_back_after_a_players_skin()
    {
        Put("a.json", Skin(@base: "classic"));
        var hud = new Hud();
        var classic = Adapter(hud);
        var mine = new HudSkinRenderer(classic, HudSkinInk.For(Load().PlayerSkins[0])!);
        var model = HudModelAdapter.Create(null, CameraMode.Command);
        var frame = new HudDrawFrame(new(0, 0, 800, 480), null, false);
        mine.Draw(model, frame);
        Assert.Equal(new Color(0x10, 0x20, 0x30), hud.SkinInk!.Primary);
        classic.Draw(model, frame);
        Assert.Null(hud.SkinInk);
    }

    [Fact]
    public void Options_text_is_one_line_until_selected_and_never_overflows()
    {
        string[] problems = ["a.json: " + string.Join(' ', Enumerable.Repeat("word", 20)), "b.json: x", "c.json: y"];
        static bool Fits(string s) => s.Length <= 40;
        Assert.Equal("3 skin problem(s): select this row to read them", Assert.Single(Game1.SkinProblemLines(problems, false, 9, Fits)));
        for (int room = 1; room < 12; room++)
        {
            var lines = Game1.SkinProblemLines(problems, true, room, Fits);
            Assert.InRange(lines.Count, 1, room);
            Assert.All(lines, l => Assert.True(Fits(l), l));
            if (room < 5) Assert.Contains("log", lines[^1]);
        }
        Assert.Equal("c.json: y", Game1.SkinProblemLines(problems, true, 11, Fits)[^1]);
    }

    [Fact]
    public void Shipped_example_is_valid()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AllegianceCore.slnx"))) root = Path.GetDirectoryName(root)!;
        Put("ember.skin.json", File.ReadAllText(Path.Combine(root, "docs", "skins", "ember.skin.json")));
        var catalog = Load();
        Assert.Empty(catalog.Problems);
        Assert.Equal("Ember", Assert.Single(catalog.PlayerSkins).Name);
    }

    /// <summary>The launch scripts write a player.json before the first start, so it does not tell an old player from a new one.</summary>
    [Theory]
    [InlineData(null, "modern")]
    [InlineData("""{"Server":"","Port":6073,"Pilot":"pilot","Lobby":"http://127.0.0.1:5000"}""", "modern")]
    [InlineData("""{"Pilot":"vet","ClassicEffects":true}""", "classic")]
    public void Without_saved_hud_settings_the_hud_is_modern_unless_the_player_chose_the_original_look(string? player, string skin)
    {
        string prefs = Path.Combine(_dir, "player.json");
        if (player is not null) File.WriteAllText(prefs, player);
        Assert.Equal(skin, Game1.LoadHudSettings(Skins, Path.Combine(_dir, "hud.json"), prefs).Skin);
    }
}
