// MA-010 — "what is this for?" in the shop of the real client, docked at a real server as the Iron Coalition.
//
//   ma010-shop-text-proof OUT_DIR WIDTHxHEIGHT classic|modern
//       Points the mouse at a gun, a missile, a ship and the item with the longest sentence that this shop can show, and
//       saves each picture with the flag on, and the first one also with the flag off. Prints which lines of the picture
//       the flag changes, and whether the longest sentence of all fits.
//
// Reads ALLEGIANCE_ARTWORK_PATH. Run from the repository root, on a display: xvfb-run -a -s "-screen 0 3840x2160x24",
// ALSOFT_DRIVERS=null.
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Kind = Allegiance.ClientCore.MonoGame.Rendering.LoadoutV2Layout.Kind;

internal static class Program
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static HangarClient _client = null!;

    private static LoadoutV2Layout Layout => _client.Field<LoadoutV2Layout>("_loadoutV2Layout");
    private static LoadoutV2Presentation Frame => _client.Field<LoadoutV2Presentation>("_loadoutV2Frame");
    private static ShopModel Shop => _client.Field<ShopModel>("_shopModel");
    private static VisualOptions Visuals => _client.Field<VisualOptions>("_visuals");

    private static int Main(string[] args)
    {
        if (args.Length != 3) { Console.Error.WriteLine("Use: ma010-shop-text-proof OUT_DIR WIDTHxHEIGHT classic|modern"); return 2; }
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string work = Path.Combine(Path.GetTempPath(), "ma010-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        const int ironCoalition = 25;
        int[] window = [.. args[1].Split('x').Select(int.Parse)];
        using var client = _client = new HangarClient(work, window, args[2], ironCoalition);
        client.OpenLoadout();
        Visuals.SetToggle(VisualFlags.ItemPurposeKey, true);

        string Name(string what) => Path.Combine(args[0], $"{what}-{args[1]}-{args[2]}");
        PointAt(Kind.Hull, Frame.Hulls, "Scout");
        Click(Kind.Hull, Frame.Hulls.ToList().FindIndex(r => r.Main.Text.StartsWith("Scout", StringComparison.Ordinal)));
        Click(Kind.Slot, 0);
        PointAt(Kind.Offer, Frame.Offers, "PW Gat Gun 1");
        Save(Name("gun"));
        var on = client.Still(.8f);
        Visuals.SetToggle(VisualFlags.ItemPurposeKey, false);
        Frames(3);
        Save(Name("gun-flag-off"));
        var off = client.Still(.8f);
        int[] changed = [.. Enumerable.Range(0, window[1]).Where(y => !on.AsSpan(y * window[0], window[0]).SequenceEqual(off.AsSpan(y * window[0], window[0])))];
        var line = LoadoutV2Renderer.PurposeBounds(Layout);
        True(changed.Length > 0 && changed[0] >= line.Y && changed[^1] < line.Bottom, "the flag changes only its own line");
        Console.WriteLine($"MA010 {args[1]} {args[2]}: the flag changes picture lines {changed[0]}-{changed[^1]}; its line is {line.Y}-{line.Bottom}");
        Visuals.SetToggle(VisualFlags.ItemPurposeKey, true);
        Click(Kind.Slot, 0);

        Click(Kind.Slot, client.Field<LoadoutV2Model>("_loadoutV2Model").SlotRows.ToList().FindIndex(s => s.Slot.Type == Allegiance.Core.EquipmentType.Magazine));
        PointAt(Kind.Offer, Frame.Offers, "MRM Seeker 1");
        Save(Name("missile"));
        Click(Kind.Slot, Frame.OpenSlot);

        PointAt(Kind.Hull, Frame.Hulls, "Lt Interceptor");
        Save(Name("ship"));
        var longest = Frame.Hulls.MaxBy(r => r.Purpose?.Length ?? 0)!;
        PointAt(Kind.Hull, Frame.Hulls, longest.Main.Text);
        Save(Name("longest-in-shop"));

        // The longest sentence of all belongs to a drone's hull, which no shop lists: measured with the font that draws it.
        string text = ShopTexts.Lines.Select(l => l.Sentence).MaxBy(l => l.Length)!;
        var font = client.Field<SpriteFont>("_hudSmall");
        line = LoadoutV2Renderer.PurposeBounds(Layout);
        float scale = MathF.Min(LoadoutV2Renderer.PurposeScale * Layout.Scale, line.Height / font.LineSpacing), width = font.MeasureString(text).X * scale;
        True(width <= line.Width, $"{text.Length} characters fit");
        Console.WriteLine($"MA010 {args[1]} {args[2]}: {text.Length} characters are {width:F0} of {line.Width:F0} pixels wide at scale {scale:F2}; a character is {font.MeasureString("M").X:F2} by {font.LineSpacing}");
        return 0;
    }

    private static int _wheel;

    private static void Mouse(float x, float y, bool pressed = false) => _client.Set("_hangarScriptMouse", new MouseState((int)x, (int)y, _wheel,
        pressed ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released));

    private static void Frames(int count) { for (int i = 0; i < count; i++) _client.Frame(); }

    /// <summary>Scroll the row into view with the wheel, as a player does, and rest the mouse on it.</summary>
    private static void PointAt(Kind kind, IReadOnlyList<LoadoutV2DisplayRow> rows, string name)
    {
        int index = rows.ToList().FindIndex(r => r.Main.Text.StartsWith(name, StringComparison.Ordinal));
        True(index >= 0, $"the shop lists {name}: {string.Join(", ", rows.Select(r => r.Main.Text))}");
        for (int i = 0; i <= rows.Count; i++)
        {
            var visible = Layout.Elements.Where(e => e.Kind == kind).ToArray();
            var found = visible.Where(e => e.Index == index).Select(e => (LoadoutV2Layout.Element?)e).FirstOrDefault();
            var at = (found ?? visible[0]).Bounds;
            if (found is null) _wheel += visible[0].Index > index ? 120 : -120;
            Mouse(at.CenterX, at.CenterY);
            Frames(2);
            if (found is not null) return;
        }
        True(false, $"{name} scrolls into view");
    }

    private static void Click(Kind kind, int index)
    {
        var at = Layout.Elements.First(e => e.Kind == kind && e.Index == index).Bounds;
        foreach (bool pressed in new[] { false, true, false }) { Mouse(at.CenterX, at.CenterY, pressed); Frames(1); }
    }

    /// <summary>The whole client frame as the player sees it, with the ship at a fixed angle.</summary>
    private static Color[] Save(string file)
    {
        _client.Set("_hullPreviewSpin", .8f);
        _client.Frame();
        var view = _client.Game.GraphicsDevice.PresentationParameters;
        var pixels = new Color[view.BackBufferWidth * view.BackBufferHeight];
        _client.Game.GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        _client.Save(pixels, file);
        return pixels;
    }

    private static void True(bool ok, string what) { if (!ok) throw new InvalidOperationException("not true: " + what); }

    /// <summary>For <see cref="HangarClient"/>: the built client content, linked.</summary>
    internal static void CopyContent(string to)
    {
        string config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string from = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", config, "net10.0/Content"));
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.CreateSymbolicLink(target, file);
        }
    }
}
