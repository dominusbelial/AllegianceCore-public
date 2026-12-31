using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>F2H — in the director's view (F2) while the AI pilot flies, the mouse and the keys that steer belong to the camera. The mouse and
/// those keys move it round the ship (Q and E tilt the picture), the wheel nearer or farther; the middle button takes the next of four shots, the wheel with the right
/// button down is the lens, and a click with it gives the camera back to the director. None of that reaches the ship or takes it back; the
/// weapons, the booster, the throttle and Alt+P do. Port addition.</summary>
public sealed partial class Game1
{
    private const double FilmLineSeconds = 2.5;

    private (int X, int Y)? _filmPointer;
    private bool _filmMiddle, _filmRight, _filmLens;
    private double _filmSaid;
    private HashSet<Keys>? _filmKeys;

    /// <summary>The keys that steer the ship, and where they take the camera: round to the right, higher, nearer, tilted to the right.</summary>
    internal static readonly (string Action, int Around, int Higher, int Nearer, int Tilt)[] FilmActions =
    [
        ("ThrustForward", 0, 0, 1, 0), ("ThrustBackward", 0, 0, -1, 0),
        ("ThrustLeft", 0, 0, 0, -1), ("ThrustRight", 0, 0, 0, 1), ("RollLeft", -1, 0, 0, 0), ("RollRight", 1, 0, 0, 0), ("YawLeft", -1, 0, 0, 0), ("YawRight", 1, 0, 0, 0),
        ("ThrustUp", 0, 1, 0, 0), ("ThrustDown", 0, -1, 0, 0), ("PitchUp", 0, 1, 0, 0), ("PitchDown", 0, -1, 0, 0),
    ];

    /// <summary>Nothing else on the screen wants the mouse.</summary>
    private bool MouseFilms => AiPilotFilmed && !_dockedActive && !_minimapExpanded && !SpectatorCameraActive && !CommandCameraActive && !VrRequested;

    private Director FilmDirector => _aiDirector ??= new Director(MakeSeed());

    /// <summary>The keys that steer go to the camera. One that is still down when the camera is no longer the player's stays without
    /// effect until it is let go, so that leaving the view does not take the ship back.</summary>
    /// <returns>The keys for everything else.</returns>
    private KeyboardState WithoutFilmKeys(KeyboardState keys, bool busy)
    {
        var film = _filmKeys ??= [];
        film.RemoveWhere(k => !keys.IsKeyDown(k));
        if (MouseFilms)
        {
            var map = KeyBindingStore.Instance.Map;
            int around = 0, higher = 0, nearer = 0, tilt = 0;
            if (!busy && keys.GetPressedKeyCount() > 0)
                foreach (var (action, a, h, n, t) in FilmActions)
                {
                    if (!map.IsDownMostSpecific(keys, action)) continue;
                    (around, higher, nearer, tilt) = (around + a, higher + h, nearer + n, tilt + t);
                    foreach (var chord in map.AlternatesOf(action).Prepend(map.BindingOf(action)))
                        if (chord.Matches(keys)) film.Add(chord.Key);
                }
            Film(() => FilmDirector.Fly(Math.Sign(around), Math.Sign(higher), Math.Sign(nearer), Math.Sign(tilt)));
        }
        return film.Count == 0 ? keys : new KeyboardState(keys.GetPressedKeys().Where(k => !film.Contains(k)).ToArray());
    }

    /// <summary>A button that turned the camera means nothing else until it is let go: the view can end while it is down (the pod is home, the
    /// new ship leaves the base), and it would take the ship back and fire.</summary>
    private FilmButtons _filmButtons;

    [Flags] internal enum FilmButtons { None = 0, Left = 1, Middle = 2, Right = 4 }

    internal static FilmButtons HeldButtons(in MouseState mouse) => (mouse.LeftButton == ButtonState.Pressed ? FilmButtons.Left : 0)
        | (mouse.MiddleButton == ButtonState.Pressed ? FilmButtons.Middle : 0) | (mouse.RightButton == ButtonState.Pressed ? FilmButtons.Right : 0);

    /// <returns>The mouse for everything but the camera.</returns>
    private MouseState WithoutFilmButtons(in MouseState mouse) => WithoutFilmButtons(mouse, MouseFilms, ref _filmButtons);

    internal static MouseState WithoutFilmButtons(in MouseState mouse, bool films, ref FilmButtons kept)
    {
        var held = HeldButtons(mouse);
        kept = films ? held : kept & held;
        if (kept == FilmButtons.None) return mouse;
        var camera = kept;
        ButtonState Free(ButtonState state, FilmButtons button) => (camera & button) != 0 ? ButtonState.Released : state;
        return new(mouse.X, mouse.Y, mouse.ScrollWheelValue, Free(mouse.LeftButton, FilmButtons.Left), Free(mouse.MiddleButton, FilmButtons.Middle),
            Free(mouse.RightButton, FilmButtons.Right), mouse.XButton1, mouse.XButton2, mouse.HorizontalScrollWheelValue);
    }

    /// <summary>Once per frame, with the wheel turned since the last. A captured mouse reports its motion to <see cref="TurnFilmCamera"/>; a free
    /// pointer turns the camera while the left button is down.</summary>
    private void StepFilmCamera(MouseState mouse, int wheel, bool busy)
    {
        bool middle = mouse.MiddleButton == ButtonState.Pressed, right = mouse.RightButton == ButtonState.Pressed;
        if (!MouseFilms || busy) { (_filmPointer, _filmMiddle, _filmRight, _filmLens) = (null, middle, false, false); return; }
        float notches = (float)wheel / FlightInput.WheelNotch;
        if (right) { _filmLens |= notches != 0f; Film(() => FilmDirector.TurnLens(notches)); }
        else
        {
            if (_filmRight && !_filmLens) { FilmDirector.LetGo(); _filmSaid = 0; }
            _filmLens = false;
            Film(() => FilmDirector.Zoom(notches));
        }
        if (middle && !_filmMiddle) { FilmDirector.NextShot(); _filmSaid = _nowSeconds; }
        (_filmMiddle, _filmRight) = (middle, right);
        if (mouse.LeftButton != ButtonState.Pressed || _relativeMouse.Owner == MouseCaptureOwner.Flight) { _filmPointer = null; return; }
        // On a page the same drag across the window turns as far on every screen.
        float share = HostPlatform.HoldsMouse ? 1f : Math.Min(1f, 1920f / Math.Max(1, GraphicsDevice.Viewport.Width));
        var at = ((int)(mouse.X * share), (int)(mouse.Y * share));
        if (_filmPointer is { } last) Film(() => FilmDirector.Turn(at.Item1 - last.X, at.Item2 - last.Y));
        _filmPointer = at;
    }

    /// <returns>True when the motion was the camera's.</returns>
    private bool TurnFilmCamera(int dx, int dy)
    {
        if (!MouseFilms) return false;
        Film(() => FilmDirector.Turn(dx, dy));
        return true;
    }

    /// <summary>When this puts the camera into the player's hand, the line says so.</summary>
    private void Film(Action move)
    {
        bool held = FilmDirector.Held;
        move();
        if (!held && FilmDirector.Held) _filmSaid = _nowSeconds;
    }

    /// <summary>The line while the camera may be the player's. Held, it names the shot and then goes, so that the picture is clean.
    /// Null: the usual line. Empty: none.</summary>
    private string? FilmLine() => !MouseFilms ? null
        : FilmDirector.Held ? _nowSeconds - _filmSaid < FilmLineSeconds ? FilmLine(FilmDirector.Shot) : ""
        : _nowSeconds - _aiSince < AiPilotHintSeconds ? HostPlatform.HoldsMouse ? FilmHint : FilmHintDrag : null;

    internal const string FilmHint = "AI PILOT - keys and mouse move the camera";
    internal const string FilmHintDrag = "AI PILOT - keys or a drag move the camera";

    internal static string FilmLine(HandShot shot) => "CAMERA: " + shot switch
    {
        HandShot.Ride => "rides along",
        HandShot.Stay => "stays in its place",
        HandShot.Both => "ship and target",
        _ => "circles slowly",
    } + " (middle button)";
}
