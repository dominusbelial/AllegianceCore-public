using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>On a web page the menu opens first and the files of a flight arrive behind it. The first join waits for
/// them and shows how far they are. Elsewhere everything is loaded before the first frame, and nothing here waits.</summary>
public sealed partial class Game1
{
    /// <summary>A battle would be lost with the window or page.</summary>
    internal bool InBattle => _state == ClientState.Flying;

    private IEnumerator<string>? _flightContent;   // null = all loaded
    private string _flightContentStep = "ships";
    private Task<bool>? _flightPack, _soundPack;
    private Action? _afterFlightContent;
    private bool _flightContentDrawn;

    private bool AdvanceFlightContent()
    {
        if (_flightContent is null) return false;
        if (_flightContent.MoveNext()) { _flightContentStep = _flightContent.Current; return true; }
        _flightContent = null;
        return false;
    }

    /// <summary>True when <paramref name="then"/> has to wait for the flight's files; it runs once they are loaded.</summary>
    private bool WaitForFlightContent(Action then)
    {
        if (_flightContent is null) return false;
        _afterFlightContent = then;
        return true;
    }

    /// <summary>True while the loading screen owns the frame. ESC goes back to the menu; what is loaded stays.</summary>
    private bool UpdateFlightContent()
    {
        if (_flightContent is null) return false;
        _flightPack ??= ContentFiles.Stage!("flight");   // behind the menu
        if (_graphicsSettingsVisible) _afterFlightContent ??= () => { };   // the panel switches parts that only a flight loads
        if (_afterFlightContent is not { } then) return false;
        if (Keyboard.GetState().IsKeyDown(Keys.Escape)) { _afterFlightContent = null; _graphicsSettingsVisible = false; _iEsc = true; return true; }
        if (!_flightPack.IsCompleted || !_flightContentDrawn) return true;
        _flightContentDrawn = false;
        // Without the pack every file still comes one by one, when it is opened.
        if (_flightPack.Exception is { } error) { Console.WriteLine($"[content] flight pack: {error.GetBaseException().Message}"); _flightPack = Task.FromResult(false); }
        _soundPack ??= ContentFiles.Stage!("sounds");
        if (AdvanceFlightContent()) return true;
        if (_soundPack.IsCompleted) LoadSounds(); else _ = LoadSoundsLater();
        _afterFlightContent = null;
        _ = FetchSmallFiles();
        then();
        return true;
    }

    /// <summary>Ships, weapons and parts that the first minute did not need. A single file that is opened before it has come stops the
    /// game for a round trip; the large ones are asked for with <see cref="ContentFiles.Here"/>.</summary>
    private async Task FetchSmallFiles()
    {
        try { await _soundPack!; await ContentFiles.Stage!("beds"); await ContentFiles.Stage("small"); await ContentFiles.Stage("voices"); }
        catch (Exception e) { Console.WriteLine($"[content] small files: {e.Message}"); }
    }

    /// <summary>On a slow line the first seconds of the first flight are silent instead of late.</summary>
    private async Task LoadSoundsLater()
    {
        try { await _soundPack!; } catch (Exception e) { Console.WriteLine($"[content] sound pack: {e.Message}"); }
        LoadSounds();
    }

    private void LoadSounds()
    {
        _sound?.Load();
        ApplySoundPreferences(IntroPreferences.Load());   // the new mix needs the sounds
    }

    private string FlightContentLine => _flightPack is { IsCompleted: true } ? $"Loading {_flightContentStep}..." : "Downloading the game...";

    private double? _firstFlightAt;

    /// <summary>For the page's start picture: what a visitor waits for. Empty when there is something to see or to decide: a menu, a failed
    /// join, the battle. A watcher's battle begins with the director's picture, not with the cockpit before it.</summary>
    internal string LoadingLine
    {
        get
        {
            if (_afterFlightContent is not null) return FlightContentLine;
            if (_quickPlay is { State: QuickPlayRun.Outcome.Running } run) return run.StepText;
            if (_state != ClientState.Flying || !_watchBattle || AiPilotFlies) return "";
            _firstFlightAt ??= _nowSeconds;
            return _nowSeconds - _firstFlightAt < 3 ? "Joining the battle..." : "";
        }
    }

    private bool DrawFlightContent()
    {
        if (_afterFlightContent is null) return false;
        var view = GraphicsDevice.Viewport;
        string text = FlightContentLine;
        GraphicsDevice.Clear(Color.Black);
        _spriteBatch.Begin();
        _spriteBatch.DrawString(_hudBig, text, new Vector2((view.Width - _hudBig.MeasureString(text).X) / 2f, view.Height * .45f), Color.White);
        _spriteBatch.DrawString(_hudSmall, "ESC cancel", new Vector2((view.Width - _hudSmall.MeasureString("ESC cancel").X) / 2f, view.Height - 40f), Color.Gray);
        _spriteBatch.End();
        return _flightContentDrawn = true;
    }
}
