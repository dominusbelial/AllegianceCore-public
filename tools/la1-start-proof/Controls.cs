using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Screens;
using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using static Check;

/// <summary>The Controls tab, and what a key changed there does in the game.</summary>
internal static class Controls
{
    private const string Mine = "Help", Pages = "OpenKeyBindings";
    private static ActionMap Map => KeyBindingStore.Instance.Map;
    private static string File_ => Environment.GetEnvironmentVariable("ALLEGIANCE_KEYMAP")!;

    /// <summary>What the next start would read.</summary>
    private static ActionMap Saved()
    {
        var map = new ActionMap(InputActionCatalog.Definitions);
        if (File.Exists(File_)) map.ApplyJson(File.ReadAllText(File_));
        return map;
    }

    private static Keys Free(params Keys[] not)
    {
        var used = Map.Definitions.SelectMany(d => Map.AlternatesOf(d.Name).Append(Map.BindingOf(d.Name))).Select(k => k.Key).ToHashSet();
        return Enumerable.Range((int)Keys.F1, 24).Concat(Enumerable.Range((int)Keys.NumPad0, 10)).Select(k => (Keys)k).First(k => !used.Contains(k) && !not.Contains(k));
    }

    private static void Type(Client client, string text) { foreach (char c in text) client.Call("TypeInStartWindow", c); client.Frames(2); }

    public static void Launcher(Client client)
    {
        client.Model.Show(StartPage.Controls);
        client.Frames(2);
        // The same actions, once each, with the keys of the game's own page.
        var controller = client.Get<KeyBindingController>("_keyBindController");
        var seen = new List<StartRow>();
        var groups = client.Content.Sections.Select(s => s.Label).ToArray();
        for (int i = 0; i < groups.Length - 1; i++) { client.Model.ShowSection(i); seen.AddRange(client.Content.Groups[0].Rows); }
        Is(ReferenceEquals(controller.Map, Map) && seen.Select(r => r.Key!).SequenceEqual(controller.Actions), "every action of F6 in its order");
        Is(seen.All(r => r.Value == Map.LabelOf(r.Key!) && r.Label == controller.TitleOf(r.Key!)), "with its name and its key");
        Is(groups[^1] == ControlsPage.OtherSection, "layout and mouse come last");
        var paint = client.Get<LauncherPainter?>("_launcherPainter")!;
        var place = client.Layout.Items.First(item => item.Kind == ItemKind.Key);
        float room = LauncherLayout.Control(place).X - place.Place.X - 16;
        foreach (var row in seen)
        {
            Is(paint.Fit(paint.Text, row.Label, room) == row.Label, $"{row.Key}: \"{row.Label}\" is not cut off in {room:F0}");
            Is(row.Detail!.EndsWith("nternal name: " + row.Key), "the line below has the internal name of " + row.Key);
            Is(paint.Fit(paint.Text, row.Value!, 158) == row.Value, $"{row.Label}: the key {row.Value} is not cut off");
        }
        var question = StartWindowModel.QuestionPlaces(1280, 720).Item1;
        foreach (var row in seen)
        {
            foreach (string line in new[] { $"\"{row.Label}\" gets Ctrl + PageDown,", $"Ctrl + PageDown is used by \"{row.Label}\"." })
                Is(paint.Fit(paint.Text, line, question.Width - 48) == line, "the question has room for " + line);
            string press = $"Press the new key for \"{row.Label}\", alone or together with Ctrl, Alt or Shift. ESC or a click cancels.";
            Is(paint.Fit(paint.Text, press, client.Layout.Note.Width) == press, "the line below has room for " + press);
        }
        foreach (string group in groups) Is(paint.Fit(paint.Text, group, 150) == group, group + " has room on the side");

        // The list follows the keys to the end of the longest group.
        int longest = Array.IndexOf(groups, "Targeting / autopilot");
        client.Click("Section:" + groups[longest]);
        client.Set("_quickPlayMouse", null);
        var rows = client.Content.Groups[0].Rows;
        client.Choose("Key:" + rows[0].Key);
        for (int i = 1; i < rows.Count; i++) client.Press(Keys.Down);
        Is(client.Model.Selected == "Key:" + rows[^1].Key && client.Item(client.Model.Selected).Row.Label == rows[^1].Label, "DOWN reaches the last action, not " + client.Model.Selected);

        // A search by name, by words and by key.
        Type(client, "help");
        Is(client.Model.Search == "help" && client.Content.Groups[0].Rows.Any(r => r.Key == Mine), "typing finds Help");
        client.Press(Keys.Escape);
        Is(client.Model.Search == "" && client.Model.Page == StartPage.Controls, "ESC empties the search first");
        Type(client, Map.LabelOf(Pages));
        Is(client.Content.Groups[0].Rows[0].Key == Pages, "a key's name finds what is on it, not " + client.Content.Groups[0].Rows.FirstOrDefault()?.Label);
        Type(client, "\b\b\b\b\b\b\b\b\b\b\b\b");
        Is(client.Model.Search == "", "Backspace erases");
        Type(client, "qqq");
        Is(client.Content.Groups[0] is { Title: "Nothing found", Rows.Count: 0 }, "nothing found is said");
        client.Click("Clear:Clear");
        client.Set("_quickPlayMouse", null);
        Is(client.Model.Search == "" && client.Content.Clear is null, "the small button empties it");

        // A free key, by the keyboard alone.
        var free = Free();
        string first = Map.LabelOf(Mine);
        Type(client, "help");
        client.Press(Keys.Enter);
        client.Choose("Key:" + Mine);
        client.Press(Keys.Enter);
        Is((bool)client.Call("get_StartTakesKey")!, "ENTER waits for a key");
        client.Press(Keys.LeftControl);
        Is((bool)client.Call("get_StartTakesKey")! && client.Get<string?>("_startKeyNote")!.Contains("cannot be chosen alone"), "Ctrl alone is refused, with the reason");
        client.Press(Keys.Escape);
        Is(!(bool)client.Call("get_StartTakesKey")! && Map.LabelOf(Mine) == first && client.Model.Page == StartPage.Controls && client.Model.Search == "help", "ESC changes nothing and leaves nothing");
        client.Press(Keys.Enter); client.Press(Keys.Tab, Keys.LeftControl, Keys.LeftAlt);
        Is(Map.LabelOf(Mine) == "Ctrl + Alt + Tab" || Map.BindingOf(Mine) == new KeyBinding(Keys.Tab, InputModifiers.Control | InputModifiers.Alt), "a chord is taken, not " + Map.LabelOf(Mine));
        Is(client.Model.Page == StartPage.Controls, "TAB went to the action, not to the tabs");
        client.Press(Keys.Enter); client.Press(free);
        Is(Map.BindingOf(Mine).Key == free && Saved().BindingOf(Mine).Key == free, $"{free} is taken and saved at once");
        Is(client.Model.Search == "help", "the pressed key is not typed into the search: " + client.Model.Search);
        // Alt+L switches the look everywhere else.
        string look = (string)client.Call("StartSummary")!;
        client.Press(Keys.Enter); client.Press(Keys.LeftAlt, Keys.L); client.Frames(2);
        Is((string)client.Call("StartSummary")! == look, "a key that is being taken does nothing else");
        if (client.Model.Question != StartQuestion.None) client.Press(Keys.Escape);
        Is(Map.BindingOf(Mine).Key == free || Map.BindingOf(Mine).Key == Keys.L, "Alt+L asks or is taken, " + Map.LabelOf(Mine));
        if (Map.BindingOf(Mine).Key != free) { client.Press(Keys.Enter); client.Press(free); }

        // A taken key: the question names the other one, No changes nothing, Yes swaps both.
        client.Press(Keys.Escape);
        var other = Map.BindingOf(Pages);
        void Ask() { client.Model.ShowSection(Array.FindIndex(groups, g => g == ControlsPage.Short(controller.DefinitionOf(Mine).Category))); Show(client, Mine); client.Press(Keys.Enter); client.Press(other.Key); }
        Ask();
        Is(client.Model.Question == StartQuestion.SwapKeys && !client.Model.YesChosen, "a taken key is asked about, " + client.Model.Question);
        var text = ((string Title, string What, string Then, string Yes, string No))client.Call("QuestionText")!;
        Is(text.What == $"{other.Label} is used by \"{controller.TitleOf(Pages)}\"." && text.Then == $"\"{controller.TitleOf(Mine)}\" gets {other.Label},\n\"{controller.TitleOf(Pages)}\" gets {Map.LabelOf(Mine)}.", "it names both: " + text.What + " " + text.Then);
        client.Press(Keys.Enter);
        Is(Map.BindingOf(Mine).Key == free && Map.BindingOf(Pages) == other && Saved().BindingOf(Pages) == other, "Cancel comes first and changes nothing");
        Ask(); client.Press(Keys.Left); client.Press(Keys.Enter);
        Is(Map.BindingOf(Mine) == other && Map.BindingOf(Pages).Key == free && Saved().BindingOf(Mine) == other && Saved().BindingOf(Pages).Key == free, "Swap changes both and saves them");

        // Back to the standard keys.
        client.Click("Button:Back to the standard keys"); client.Set("_quickPlayMouse", null);
        Is(client.Model.Question == StartQuestion.StandardKeys, "it asks first");
        client.Press(Keys.Escape);
        Is(Map.HasOwnKeys && client.Model.Page == StartPage.Controls, "Cancel keeps them");
        client.Choose("Button:Back to the standard keys"); client.Press(Keys.Enter); client.Press(Keys.Left); client.Press(Keys.Enter);
        Is(!Map.HasOwnKeys && !Saved().HasOwnKeys && Map.BindingOf(Pages) == other, "every key is back");

        // The other set of standard keys: asked about only when own keys would be lost.
        client.Model.ShowSection(groups.Length - 1);
        client.Frames(2);
        Is(paintsAll(client.Content.Groups[0].Rows), "the values of the last section have room");
        Is(client.Content.Groups[0].Rows.Select(r => r.Label).Take(4).SequenceEqual(new[] { "Standard keys", "Mouse sensitivity", "Invert mouse up and down" }.Concat(client.Content.Groups[0].Rows.Skip(3).Take(1).Select(r => r.Label))), "layout, sensitivity and invert");
        client.Choose("Stepper:Standard keys"); client.Press(Keys.Right);
        Is(Map.Layout == InputLayout.Native && Saved().Layout == InputLayout.Native && client.Model.Question == StartQuestion.None, "Classic keys, saved, without a question");
        client.Press(Keys.Left);
        Is(Map.Layout == InputLayout.Port, "and back");
        bool invert = Check.Saved.InvertMouseY;
        client.Choose("Switch:Invert mouse up and down"); client.Press(Keys.Enter);
        Is(Check.Saved.InvertMouseY != invert, "the mouse rows work here too"); client.Press(Keys.Enter);

        // A joystick that is plugged in now: the game's own page for it, and back.
        Is(client.Content.Groups[0].Rows.All(r => r.Label != "Joystick"), "no joystick, no row");
        Plug(client, true);
        client.Choose("Button:Joystick"); client.Press(Keys.Enter);
        Is(client.Get<bool>("_keyBindVisible") && client.Get<object?>("_joystickPage") is not null, "the row opens the joystick page");
        client.Press(Keys.Down); client.Press(Keys.Escape);
        Is(!client.Get<bool>("_keyBindVisible") && client.View == "Start" && client.Model.Page == StartPage.Controls, "ESC comes back to this tab, not further");
        Plug(client, false);
        Is(client.Content.Groups[0].Rows.All(r => r.Label != "Joystick"), "unplugged, the row is gone");

        // Two keys stay changed: F6's own and Help.
        Take(client, Pages, Free()); Take(client, Mine, Free());
        client.Model.ShowSection(groups.Length - 1);
        client.Choose("Stepper:Standard keys"); client.Press(Keys.Right);
        Is(client.Model.Question == StartQuestion.OtherLayout, "own keys would be lost: it asks");
        client.Press(Keys.Escape);
        Is(Map.HasOwnKeys && Map.Layout == InputLayout.Port, "Cancel keeps them");
        bool paintsAll(IEnumerable<StartRow> all) => all.All(r => r.Value is null || paint.Fit(paint.Text, r.Value, 162) == r.Value);
    }

    private static void Plug(Client client, bool there)
    {
        JoystickDeviceSample[] sticks = there ? [new(0, "Proof stick", new int[4], new bool[12], [JoystickHatDirection.Centered])] : [];
        typeof(Game1).GetProperty("JoystickSource", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(client.Game, (Func<IReadOnlyList<JoystickDeviceSample>>)(() => sticks));
        double from = client.Get<double>("_nowSeconds");
        while (client.Get<double>("_nowSeconds") < from + 1.1) client.Frames(1);
    }

    /// <summary>The row of an action, wherever the list stands.</summary>
    private static void Show(Client client, string action)
    {
        for (int i = 0; client.Layout.Items.All(item => item.Id != "Key:" + action); i++)
        {
            if (i > 80) throw new InvalidOperationException("no row for " + action);
            client.Model.First += 3;
        }
        client.Choose("Key:" + action);
    }

    private static void Take(Client client, string action, Keys key)
    {
        client.Model.Show(StartPage.Controls); client.Frames(2);
        Type(client, action);
        Show(client, action); client.Press(Keys.Enter); client.Press(key);
        Is(Map.BindingOf(action).Key == key && Saved().BindingOf(action).Key == key, $"{action} is on {key}");
        client.Press(Keys.Escape);
    }

    public static void AfterDefaults(Client client) => Is(Map.HasOwnKeys && Saved().HasOwnKeys, "Back to default settings leaves the keys alone");

    /// <summary>After Play: the key page itself opens on its new key, shows the same, and opens a second time.</summary>
    public static void InTheMenu(Client client)
    {
        Is(client.View == "Main", "the main menu is there");
        var key = Map.BindingOf(Pages).Key;
        client.Press(Keys.F6);
        Is(!client.Get<bool>("_keyBindVisible"), "F6 does nothing any more");
        for (int i = 0; i < 2; i++)
        {
            client.Press(key);
            Is(client.Get<bool>("_keyBindVisible"), $"{key} opens the key page");
            var page = client.Get<KeyBindingController>("_keyBindController");
            int at = page.SelectedIndex;
            client.Press(Keys.Down);
            Is(page.Phase == KeyBindPhase.Browse && page.SelectedIndex == at + 1, $"it takes keys, opened {i + 1} times");
            client.Press(Keys.Escape);
            Is(!client.Get<bool>("_keyBindVisible"), "ESC closes it");
        }
        Is(Map.BindingOf(Pages).Key == key, "its Cancel keeps what the launcher saved");
    }

    public static void InFlight(Client client)
    {
        client.Call("BeginSkirmish", new SkirmishOptions { Size = SkirmishSize.Small, Start = SkirmishStart.Hangar, StartCountdownSeconds = 1 }, "Pilot");
        client.UntilState("Flying");
        client.Frames(30);
        client.Press(Map.BindingOf(Mine).Key);
        Is(client.Get<bool>("_helpVisible"), "in the match Help opens on the key chosen in the launcher");
        client.Press(Map.BindingOf(Mine).Key);
        Is(!client.Get<bool>("_helpVisible"), "and closes");
        client.Press(new ActionMap(InputActionCatalog.Definitions).BindingOf(Mine).Key);
        Is(!client.Get<bool>("_helpVisible"), "its old key does nothing");
    }

    /// <summary>The key page of the game: no line leaves its panel.</summary>
    public static void PageInside(Client client, float width, float height)
    {
        var controller = client.Get<KeyBindingController>("_keyBindController");
        var frame = PanelScreenFrames.KeyBindFrame(controller, new Viewport(0, 0, (int)width, (int)height), client.Get<SpriteFont>("_hudSmall"), (string?)client.Call("get_JoystickLine"));
        foreach (var row in frame.Rows)
            Is(row.Rect.X >= frame.Panel.X && row.Rect.X + row.Rect.Width <= frame.Panel.X + frame.Panel.Width, $"the key page at {width}x{height}: '{row.Text}' stays in its panel");
        var small = client.Get<SpriteFont>("_hudSmall");
        foreach (var line in frame.Rows.GroupBy(row => row.Position.Y))
        {
            float end = 0;
            foreach (var row in line.OrderBy(row => row.Position.X))
            {
                Is(row.Position.X >= end, $"the key page at {width}x{height}: '{row.Text}' is on nothing else");
                end = row.Position.X + small.MeasureString(row.Text).X * row.Scale;
            }
        }
    }

    public static void Pictures(Client client, Action<string> both)
    {
        client.Model.Show(StartPage.Controls); client.Frames(3);
        client.Click("Section:Weapons"); Show(client, "FireWeapon"); client.Hover("Key:FireWeapon");
        both("1-list");
        client.Set("_quickPlayMouse", null);
        client.Choose("Key:FireWeapon"); client.Press(Keys.Enter);
        both("2-press-a-key");
        client.Press(Map.BindingOf("DropMine").Key);
        both("3-taken");
        client.Press(Keys.Escape);
        Type(client, "camera");
        both("4-search");
        client.Press(Keys.Escape);
        client.Click("Section:" + ControlsPage.OtherSection); client.Hover("Slider:Mouse sensitivity");
        both("5-layout-and-mouse");
        client.Set("_quickPlayMouse", null);
        Plug(client, true);
        client.Choose("Button:Joystick"); client.Press(Keys.Enter);
        both("8-joystick-page");
        client.Press(Keys.Escape);
        client.Model.Show(StartPage.Normal);
        client.Frames(20);
        client.Hover("Switch:VR headset");
        both("6-vr-off");
        client.Click("Switch:VR headset"); client.Hover("Switch:VR headset");
        both("7-vr-on");
    }
}
