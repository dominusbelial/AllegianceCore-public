using Allegiance.ClientCore.MonoGame.Flight;
using Microsoft.Xna.Framework.Input;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// MA-013 — the joystick page of the F6 Controls screen: opening it, its keys, and putting a
/// saved file to use at once. The page itself is <see cref="JoystickBindingPage"/>.
/// </summary>
public partial class Game1
{
    private JoystickBindingPage? _joystickPage;

    private bool JoystickPageOpen => _keyBindVisible && _joystickPage is not null;

    /// <summary>The Controls screen's line about joysticks.</summary>
    private string JoystickLine => _joystickSamples.Count == 0 ? JoystickBindingPage.NoDevices
        : $"J = joystick page ({_joystickSamples.Count} connected)";

    private void OpenJoystickPage()
    {
        _joystickPage = new JoystickBindingPage(new JoystickBindingStore(JoystickBindingStore.DefaultPath),
            () => JoystickBindings, UseJoystickProfiles);
        _joystickPage.Update(_joystickSamples, 0d);
    }

    /// <summary>Fly with new profiles from the next frame on. What is held now counts only after
    /// it is released, and a throttle lever only after it moves.</summary>
    private void UseJoystickProfiles(IReadOnlyList<JoystickDeviceProfile> profiles)
    {
        _joystickBindings = JoystickBindings.WithProfiles(profiles);
        _joystickFlight.Reset();
        DisarmJoystick();
        _joystickDevicesLogged = "";
        Console.WriteLine($"[monogame] {JoystickBindingFile.FileName} saved: {profiles.Count} device profile(s)");
    }

    private void UpdateJoystickPage(KeyboardState ks, double seconds)
    {
        var page = _joystickPage!;
        page.Update(_joystickSamples, seconds);
        if (Pressed(ks, XnaKeys.Escape)) page.Escape();
        else if (page.Phase == JoystickPagePhase.Browse)
        {
            if (Pressed(ks, XnaKeys.Up)) page.Move(-1);
            else if (Pressed(ks, XnaKeys.Down)) page.Move(1);
            else if (Pressed(ks, XnaKeys.PageUp)) page.Move(-10);
            else if (Pressed(ks, XnaKeys.PageDown)) page.Move(10);
            else if (Pressed(ks, XnaKeys.Enter)) page.Bind();
            else if (Pressed(ks, XnaKeys.A)) page.Bind(add: true);
            else if (Pressed(ks, XnaKeys.Delete)) page.Clear();
            else if (Pressed(ks, XnaKeys.I)) page.ToggleInvert();
            else if (Pressed(ks, XnaKeys.Left)) page.ChangeDeadZone(-1);
            else if (Pressed(ks, XnaKeys.Right)) page.ChangeDeadZone(1);
            else if (Pressed(ks, XnaKeys.R)) page.RequestReset();
            else if (Pressed(ks, XnaKeys.Space)) page.Save();
        }
        else if (Pressed(ks, XnaKeys.Y)) page.Answer(true);
        else if (Pressed(ks, XnaKeys.N)) page.Answer(false);
        else if (Pressed(ks, XnaKeys.B)) page.KeepBoth();

        if (page.Phase != JoystickPagePhase.Closed) return;
        _joystickPage = null;
        if (_state == ClientState.Intro && _introView == IntroView.Start) (_keyBindVisible, _iEsc) = (false, true);   // LA1 — back to the launcher, which must not take the same ESC
        DisarmJoystick();   // a button pressed on the page must not fire on the way out
    }
}
