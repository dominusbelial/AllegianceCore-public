using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.ClientCore.MonoGame.Vr;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>LA1 — the start window's VR switch. The launcher itself is always on the monitor; the headset is attached when Play leaves it.</summary>
public sealed partial class Game1
{
    public sealed partial class LaunchOptions
    {
        /// <summary>VR was asked for by <c>--vr</c> or <c>ALLEGIANCE_VR</c>: it wins for this run and is not saved.</summary>
        public bool VrAsked;
        /// <summary>Looks for VR software without starting it. Null where the game has no VR: then there is no switch.</summary>
        public Func<VrSoftware>? VrSoftware;
    }

    private bool _vrAsked;
    private Func<VrSoftware>? _vrLook;
    private Task<VrSoftware>? _vrLooking;
    private bool _vrLooked;

    private bool VrWanted => _vrLook is not null && (_vrAsked || _optionsPrefs is { VrHeadset: true });

    /// <summary>Each time the Normal tab is opened, away from the drawing thread.</summary>
    private void LookForVr()
    {
        if (_start.Page != StartPage.Normal) { _vrLooked = false; return; }
        if (_vrLooked || _vrLook is not { } look) return;
        _vrLooked = true;
        _vrLooking = Task.Run(look);
    }

    private IEnumerable<StartRow> VrRows()
    {
        if (_vrLook is null) yield break;
        string found = _vrLooking is not { IsCompleted: true } looking ? "looking for VR software..." : looking.IsCompletedSuccessfully ? looking.Result.Describe() : "VR software could not be looked for";
        yield return _vrAsked
            ? new("VR headset", "on (this start)", $"on for this start only, because of {VrStartNames.Asked}; {found}", _ => { })
            : new("VR headset", OptionsMenuModel.OnOff(_optionsPrefs.VrHeadset), found, _ => ChangeSoundPreferences(p => p.VrHeadset = !p.VrHeadset));
        if (!VrWanted) yield break;
        yield return new("Edge darkening", _vrVignette.ToString(), "in the headset, in hard turns; helps against feeling sick", d => StepVrSettingsRow(0, d == 0 ? 1 : d), Choice: true);
        yield return new("Snap turn", OptionsMenuModel.OnOff(_vrSnapTurn), $"in the headset: {KeyOf("VrSnapLeft").Label} and {KeyOf("VrSnapRight").Label} or a thumbstick click turn the view in steps", _ => StepVrSettingsRow(1, 1));
    }

    private void SwitchVrOff()
    {
        _vrAsked = false;
        ChangeSoundPreferences(p => p.VrHeadset = false);
    }

    private void StartVrForPlay()
    {
        if (!VrWanted || _vrHost is not null || VrSinkAgain is null) return;
        Console.WriteLine("[vr] VR is on; OpenXR starts on the next frame and falls back to flat if it cannot");
        AttachVrNow();
    }
}
