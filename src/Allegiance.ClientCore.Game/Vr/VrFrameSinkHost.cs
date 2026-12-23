namespace Allegiance.ClientCore.MonoGame.Vr;

/// <summary>The loop settings a VR frame sink takes over. Game1 maps them onto
/// its GraphicsDeviceManager and Game properties; tests supply a fake.</summary>
internal interface IVrPacingTarget
{
    bool FixedTimeStep { get; set; }
    TimeSpan InactiveSleep { get; set; }
    void DisableVsync();
}

/// <summary>Why the headset was dropped, for the message the player gets.</summary>
internal enum VrStop
{
    /// <summary>The headset or its session failed, ended or never started.</summary>
    Headset,
    /// <summary>The game could not create the images it draws for the headset.</summary>
    ImagesNotCreated,
    /// <summary>Images the game was already using are gone.</summary>
    ImagesLost,
}

/// <summary>The game's side of the VR seam: attaching a sink, handing it each
/// frame, and dropping it to run flat. While a sink is attached the headset's
/// frame wait paces the loop, so vsync, the fixed time step and the
/// inactive-window sleep are off (the headset keeps its rate when another window
/// has focus). When the sink fails or throws the game keeps running flat: the
/// fixed time step and the sleep come back; vsync stays off until restart,
/// because turning it on needs a device reset in the middle of a frame.</summary>
internal sealed class VrFrameSinkHost(IVrPacingTarget pacing, Action<string> log)
{
    private IVrFrameSink? _sink;
    private bool _flatFixedTimeStep;
    private TimeSpan _flatInactiveSleep;

    public bool Attached => _sink is not null;

    /// <summary>Told once each time a sink is dropped, after the flat pacing is back.</summary>
    public Action<VrStop>? Stopped { get; set; }

    /// <summary>The controller state of the frame the sink last began; none when
    /// nothing is attached (or the sink carries no controller input).</summary>
    public VrControllerState Controllers => _sink is null ? VrControllerState.None : _sink.Controllers;

    public void Attach(IVrFrameSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (_sink is not null) throw new InvalidOperationException("A VR frame sink is already attached.");
        _sink = sink;
        _flatFixedTimeStep = pacing.FixedTimeStep;
        _flatInactiveSleep = pacing.InactiveSleep;
        TakeOverPacing();
    }

    /// <summary>Called after the game sets its own vsync or frame cap (saved
    /// benchmark settings are applied at startup). The flat choice is kept for a
    /// fallback; while a sink is attached the headset still paces the loop.</summary>
    public void KeepPacing()
    {
        if (_sink is null) return;
        _flatFixedTimeStep = pacing.FixedTimeStep;
        TakeOverPacing();
    }

    /// <summary>The eye views to draw this frame, or null to draw flat only. A
    /// sink that fails or throws here is dropped and the frame is drawn flat.</summary>
    public VrStereoFrame? BeginFrame()
    {
        if (_sink is null) return null;
        VrStereoFrame? frame;
        try
        {
            frame = _sink.BeginFrame();
        }
        catch (Exception ex)
        {
            log($"[vr] frame sink threw, running flat: {ex.GetType().Name}: {ex.Message}");
            Drop();
            return null;
        }
        if (!_sink.Failed) return frame;
        Drop();
        return null;
    }

    public void Submit(int backBufferWidth, int backBufferHeight, VrEyeImages eyes)
    {
        if (_sink is null) return;
        try
        {
            _sink.SubmitFrame(backBufferWidth, backBufferHeight, eyes);
        }
        catch (Exception ex)
        {
            log($"[vr] frame sink threw, running flat: {ex.GetType().Name}: {ex.Message}");
            Drop();
            return;
        }
        if (_sink.Failed) Drop();
    }

    /// <summary>Passes a recenter request to the attached sink. A sink that throws
    /// is dropped, as for a frame.</summary>
    public void Recenter()
    {
        if (_sink is null) return;
        try
        {
            _sink.Recenter();
        }
        catch (Exception ex)
        {
            log($"[vr] recenter failed: {ex.Message}");
            Drop();
        }
    }

    /// <summary>The game cannot hand the sink its frame; run flat from now on.</summary>
    public void Abandon(string reason, VrStop why = VrStop.Headset)
    {
        if (_sink is null) return;
        log($"[vr] running flat: {reason}");
        Drop(why);
    }

    /// <summary>Tells the attached sink what a thumbstick click means. A sink that
    /// throws is dropped, as for a frame.</summary>
    public void UseStickClicksForSnapTurn(bool on)
    {
        if (_sink is null) return;
        try
        {
            _sink.UseStickClicksForSnapTurn(on);
        }
        catch (Exception ex)
        {
            log($"[vr] frame sink threw, running flat: {ex.GetType().Name}: {ex.Message}");
            Drop();
        }
    }

    public void Dispose()
    {
        var sink = _sink;
        _sink = null;
        sink?.Dispose();
    }

    private void TakeOverPacing()
    {
        pacing.DisableVsync();
        pacing.FixedTimeStep = false;
        pacing.InactiveSleep = TimeSpan.Zero;
    }

    private void Drop(VrStop why = VrStop.Headset)
    {
        var sink = _sink;
        _sink = null;
        pacing.FixedTimeStep = _flatFixedTimeStep;
        pacing.InactiveSleep = _flatInactiveSleep;
        try { sink?.Dispose(); }
        catch (Exception ex) { log($"[vr] frame sink dispose failed: {ex.GetType().Name}: {ex.Message}"); }
        Stopped?.Invoke(why);
    }
}
