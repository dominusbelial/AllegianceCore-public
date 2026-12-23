using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Training;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using static Allegiance.ClientCore.Training.TrainingMissionIds;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// MA-008 — the client side of First Flight, the port-made first lesson: the live key names its prompts
/// use, the marked target, the instruction over the hangar, and the hand-off into an Easy skirmish.
/// </summary>
public sealed partial class Game1
{
    private readonly TrainingHandoffModel _handoff = new();
    private bool _handoffMouseDown;
    private Point _handoffMouse;
    /// <summary>The running (or starting) skirmish came from the hand-off, so its options are not the
    /// player's own choice and must not replace the remembered ones.</summary>
    private bool _skirmishFromLesson;

    /// <summary>The match the hand-off starts: the standard skirmish, 5 against 5, on Easy.</summary>
    internal static SkirmishOptions HandoffSkirmish => new()
    {
        Size = SkirmishSize.Small,
        Difficulty = SkirmishDifficulty.Easy,
    };

    private bool FirstFlightActive => TrainingActive && _trainingMissionId == PortFirstFlight;

    /// <summary>The throttle after a launch: full, except in First Flight, whose second step asks the
    /// player to set it.</summary>
    private float LaunchThrottle => FirstFlightActive ? -1f : Flight.FlightInput.DefaultThrottle;

    /// <summary>The player's controls at this moment, as First Flight's prompts name them.</summary>
    private FirstFlightControls CurrentFirstFlightControls()
        => FirstFlightControlsFor(KeyBindingStore.Instance.Map, _mouseFlightEnabled, _joystickFrame);

    internal static FirstFlightControls FirstFlightControlsFor(ActionMap map, bool mouseFlight, Flight.JoystickBindingFrame stick) => new()
    {
        Launch = map.LabelOf("ShopLaunch"),
        FullThrottle = map.LabelOf("ThrottleFull"),
        ZeroThrottle = map.LabelOf("ThrottleZero"),
        ThrottleUp = map.LabelOf("ThrottleUp"),
        ThrottleDown = map.LabelOf("ThrottleDown"),
        TurnUp = map.LabelOf("PitchUp"),
        TurnDown = map.LabelOf("PitchDown"),
        TurnLeft = map.LabelOf("YawLeft"),
        TurnRight = map.LabelOf("YawRight"),
        Fire = map.LabelOf("FireWeapon"),
        Autopilot = map.LabelOf("ToggleAutopilot"),
        MouseFlightToggle = map.LabelOf("ToggleMouse"),
        MouseFlight = mouseFlight,
        StickSteers = stick.SteeringBound,
        StickThrottle = stick.ThrottleBound,
        StickFires = stick.FireBound,
    };

    /// <summary>Select the lesson's marked object like a player pick, so the target box, the radar and
    /// the autopilot key all agree with the instruction.</summary>
    private void MarkFirstFlightTarget(TargetRef target)
    {
        if (!FirstFlightActive) return;
        TargetKind? kind = target.Type switch
        {
            ObjectType.Ship => TargetKind.Ship,
            ObjectType.Station => TargetKind.Station,
            _ => null,
        };
        if (kind is not { } k || _autoTarget is { } now && now.Kind == k && now.Id == target.Id) return;
        string name = k == TargetKind.Ship ? "Practice Target"
            : _session.World.Stations.TryGetValue((short)target.Id, out var station) ? station.Name : "Station";
        _autoTarget = new AutopilotTarget(k, (short)target.Id, name, (short)CmdGoto, UseDefault: false);
        RefreshTargetTitle();
    }

    /// <summary>Where the in-flight instruction goes: the top-left corner, left of the chat pane, which
    /// both HUD styles keep free. Height is left to the wrapped text.</summary>
    internal static Rectangle FirstFlightPromptArea(int viewportWidth)
        => new(12, 12, Math.Clamp(ChatPaneLayout.Left(viewportWidth) - 24, 160, 460), 0);

    /// <summary>The current instruction in full, shared by every HUD style. Chat has it too, but the chat
    /// pane shortens a long line and the hangar covers it.</summary>
    private void DrawFirstFlightPrompt()
    {
        if (!FirstFlightActive || _trainingQuitConfirm || _helpVisible || _directorActive
            || !_dockedActive && (_hideHud || _hudHidden)
            || _trainingSession?.Mission is not FirstFlight { CurrentPrompt.Length: > 0 } lesson) return;
        string text = HudFormat.Printable(lesson.CurrentPrompt);
        var vp = GraphicsDevice.Viewport;
        SpriteFont font;
        List<string> lines;
        float scale;
        Rectangle box;
        if (_dockedActive)
        {
            font = _hudBig;
            lines = [text];
            var size = font.MeasureString(text);
            scale = MathF.Min(1f, (vp.Width - 48f) / size.X);
            int width = (int)(size.X * scale) + 32;
            box = new Rectangle((vp.Width - width) / 2, (int)(vp.Height * 0.14f), width, (int)(size.Y * scale) + 16);
        }
        else
        {
            font = _hudSmall;
            var area = FirstFlightPromptArea(vp.Width);
            scale = area.Width < 300 ? 0.75f : 1f;
            lines = WrapText(text, (area.Width - 20) / scale);
            box = area with { Height = (int)(lines.Count * font.LineSpacing * scale) + 14 };
        }
        int inset = _dockedActive ? 16 : 10;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        _spriteBatch.Draw(_whitePixel, box, new Color(4, 14, 20, 225));
        for (int i = 0; i < lines.Count; i++)
            _spriteBatch.DrawString(font, lines[i],
                new Vector2(box.X + inset, box.Y + (_dockedActive ? 8 : 7) + i * font.LineSpacing * scale),
                Color.LightCyan, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        _spriteBatch.End();
    }

    /// <summary>A lesson was flown to its end (not quit), so the training list no longer opens on First Flight.</summary>
    private static void RememberFinishedTraining()
    {
        var prefs = IntroPreferences.Load();
        if (prefs.FinishedTraining) return;
        prefs.FinishedTraining = true;
        prefs.Save();
    }

    // ── the hand-off ────────────────────────────────────────────────────────

    /// <summary>First Flight is over. The caller has already disposed the training host.</summary>
    private void BeginTrainingHandoff()
    {
        _handoff.Selected = TrainingHandoffModel.SkirmishRow;
        _skirmishError = "";
        _handoffMouseDown = true;            // a held button or key from the lesson is not a choice
        _iEnter = _iEsc = _iUp = _iDown = true;
        _handoffMouse = PointerMouse.Position;
        IsMouseVisible = true;
        _introView = IntroView.TrainingHandoff;
        _state = ClientState.Intro;
        Console.WriteLine("[training] First Flight complete -> hand-off");
    }

    private void UpdateTrainingHandoff(KeyboardState ks, bool up, bool down, bool enter, bool esc)
    {
        var mouse = _proofEnabled && _proofMouse is { } scripted ? scripted : PointerMouse;
        bool pressed = mouse.LeftButton == ButtonState.Pressed;
        bool click = pressed && !_handoffMouseDown && (IsActive || _proofEnabled);
        _handoffMouseDown = pressed;
        if (_skirmishStart is not null)
        {
            if (esc && !_iEsc) _skirmishCancel?.Cancel();
            return;
        }
        if (up && !_iUp) _handoff.Move(-1);
        if (down && !_iDown) _handoff.Move(1);
        var vp = GraphicsDevice.Viewport;
        int hit = IntroScreenModel.HitRow(
            IntroLayout.Compute(vp.Width, vp.Height, TrainingHandoffModel.RowCount).Rows, mouse.X, mouse.Y);
        if (hit >= 0 && (click || mouse.Position != _handoffMouse)) _handoff.Selected = hit;
        _handoffMouse = mouse.Position;
        if (esc && !_iEsc)
        {
            _handoff.Selected = TrainingHandoffModel.BackRow;
            ActivateTrainingHandoff();
        }
        else if (enter && !_iEnter || click && hit >= 0) ActivateTrainingHandoff();
    }

    private void ActivateTrainingHandoff()
    {
        if (_skirmishStart is not null) return;
        if (_handoff.Selected == TrainingHandoffModel.BackRow)
        {
            Console.WriteLine("[training] hand-off -> back to training");
            ReturnToTrainingScreen();
            return;
        }
        Console.WriteLine($"[training] hand-off -> Easy skirmish (training host released: {_embeddedHost is null})");
        _skirmishError = "";
        _skirmishFromLesson = true;
        BeginSkirmish(HandoffSkirmish, _pilotBuf.Length > 0 ? _pilotBuf.ToString() : _playerName);
    }

    private void DrawTrainingHandoff(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        var layout = IntroLayout.Compute(w, h, TrainingHandoffModel.RowCount);
        var rows = new List<ScreenRow>();
        for (int i = 0; i < TrainingHandoffModel.RowCount; i++)
            rows.Add(CenteredListRow(w, TrainingHandoffModel.Rows[i], i == _handoff.Selected, layout, i, 1f, titleCol, textCol));
        bool starting = _skirmishStart is not null;
        string status = _skirmishError.Length > 0 ? HudFormat.Printable(_skirmishError)
            : starting ? "Starting the skirmish..."
            : "Well done! You can fly, shoot and dock. Ready for a real fight?";
        string hint = starting ? "ESC cancel" : "UP/DOWN or mouse select   ENTER choose   ESC back";
        var lines = new List<ScreenTextRun>();
        void Center(string text, float y, ScreenInkRole role, Color ink)
        {
            float width = _hudSmall.MeasureString(text).X;
            float scale = MathF.Min(1f, (w - 24f) / width);
            lines.Add(new(text, new Vector2((w - width * scale) / 2f, y), scale, role, ink));
        }
        Center(status, layout.PilotY, ScreenInkRole.Warning, Color.Orange);
        Center(hint, layout.FooterY, ScreenInkRole.Dim, dimCol);
        DrawIntroSubView(BuildViewFrame("trainingHandoff", "First Flight", "Lesson complete",
            rows, lines, new List<ScreenPlate>(), titleCol, dimCol, textCol));
    }
}
