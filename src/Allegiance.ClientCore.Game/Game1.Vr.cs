using System.Reflection;
using Allegiance.ClientCore.MonoGame.Vr;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    private VrFrameSinkHost? _vrHost;

    // VR milestone 2: the headset's views for the frame being drawn (null when
    // the frame is flat only), the two eye images, the eye pass being drawn (-1
    // outside the eye passes) and whether both eyes were drawn this frame.
    private VrStereoFrame? _vrFrame;
    private RenderTarget2D? _vrLeftEye;
    private RenderTarget2D? _vrRightEye;
    private int _vrPass = -1;
    private bool _vrEyesDrawn;

    // Pinned to the DesktopGL package, as HdCompressedUpload's TextureId is.
    private static readonly FieldInfo? VrGlTexture =
        typeof(Texture2D).BaseType?.GetField("glTexture", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>Called by the head before <c>Run()</c> when VR was requested.
    /// <see cref="VrFrameSinkHost"/> says what changes while the sink is attached.</summary>
    public void AttachVrFrameSink(IVrFrameSink sink)
    {
        _vrHost ??= new VrFrameSinkHost(new VrPacing(this), Console.WriteLine) { Stopped = OnVrStopped };
        _vrHost.Attach(sink);
    }

    private void KeepVrPacing() => _vrHost?.KeepPacing();

    /// <summary>Recentres the seated VR view on the head (the joystick's
    /// ViewRecenter button). Does nothing without a headset.</summary>
    private void RecenterVr()
    {
        _vrSnap.Reset();
        _vrHost?.Recenter();
    }

    /// <summary>True while the scene is being drawn into an eye image.</summary>
    private bool VrEyePass => _vrPass >= 0;

    /// <summary>True for the second eye: the scene's per-frame work (particle
    /// emission, clocks, telemetry) already ran for the first eye and must not
    /// run again; only the drawing repeats.</summary>
    private bool VrRepeatPass => _vrPass > 0 || _vrRepeat;

    // A flat pass that stands in for eyes that already advanced the scene (LeaveVrFrame).
    private bool _vrRepeat;

    /// <summary>How many times <c>Draw</c> runs its 3-D scene this frame: once
    /// flat, or once per eye when the headset is showing the app.</summary>
    private int VrScenePassCount => _vrFrame is null ? 1 : 2;

    /// <summary>Start of <c>Draw</c>: waits for the headset's frame and takes its
    /// eye views. A flat frame leaves every VR field as it was before VR.</summary>
    private void BeginVrFrame(GameTime gameTime)
    {
        _vrPass = -1;
        _vrRepeat = false;
        _vrEyesDrawn = false;
        _vrFrameSeconds = (float)gameTime.ElapsedGameTime.TotalSeconds;
        _vrFrame = _vrHost is { Attached: true } ? _vrHost.BeginFrame() : null;
        // Only these states draw a scene; the other screens never need the images.
        if (_vrFrame is { } frame && _state is ClientState.Flying or ClientState.ReadyCheck && !PrepareVrImages(frame))
            _vrFrame = null;
        TurnVrFrame();
        // A dropped sink leaves the game flat until the player tries again; the eye
        // targets (hundreds of MB at headset sizes) go with it.
        if (_vrHost is not { Attached: true }) ReleaseVrEyeTargets();
    }

    /// <summary>Start of one pass of the 3-D scene. On a flat frame it changes
    /// nothing. For an eye it replaces the camera with the eye's and binds the
    /// eye's image, which the scene then draws into exactly as it draws into the
    /// back buffer.</summary>
    private void BeginVrScenePass(int pass, (Matrix View, Matrix Projection, Vector3 Eye) centre,
        ref Matrix view, ref Matrix proj, ref Vector3 cameraEye)
    {
        if (_vrFrame is not { } frame) return;
        _vrPass = pass;
        (view, proj, cameraEye) = VrEyeCamera.ForEye(centre.View, centre.Projection, centre.Eye,
            pass == 0 ? frame.Left : frame.Right);
        _vrEyeCameras[pass] = (view, proj, cameraEye);
        CheckVrImages();
        GraphicsDevice.SetRenderTarget(VrEyeTarget(pass, frame.EyeWidth, frame.EyeHeight));
    }

    /// <summary>After the scene passes: the camera goes back to the game's own,
    /// for the radar and HUD drawn after the scene. After eye passes the HUD
    /// image is bound and cleared to transparent, so the HUD and 2-D screens
    /// drawn after the scene land there; <see cref="ComposeVrHud"/> then draws it
    /// into both eyes.</summary>
    private void EndVrScenePasses((Matrix View, Matrix Projection, Vector3 Eye) centre,
        ref Matrix view, ref Matrix proj, ref Vector3 cameraEye)
    {
        if (_vrPass < 0) return;
        _vrPass = -1;
        _vrEyesDrawn = true;
        (view, proj, cameraEye) = centre;
        CheckVrImages();
        GraphicsDevice.SetRenderTarget(VrHudImage(VrHudZones.ImageWidth, VrHudZones.ImageHeight));
        GraphicsDevice.Clear(Color.Transparent);
    }

    private static readonly Viewport VrHudImageViewport = new(0, 0, VrHudZones.ImageWidth, VrHudZones.ImageHeight);

    /// <summary>The pixels the last frame's HUD and 2-D screens were laid out in:
    /// the HUD image's after a stereo frame, the window's after a flat one. While
    /// the HUD is drawn the device's own viewport says the same; between frames it
    /// is the window's again, so whatever hit-tests a drawn screen reads this.</summary>
    private Viewport HudViewport => _vrEyesDrawn ? VrHudImageViewport : GraphicsDevice.Viewport;

    /// <summary>The same for the frame being prepared: its camera and the symbols
    /// projected through it are made before the HUD image is bound.</summary>
    private Viewport SnapshotHudViewport => _vrFrame is not null ? VrHudImageViewport : GraphicsDevice.Viewport;

    /// <summary>Where the scene finishes: the flat choice (the back buffer or the
    /// capture target), or the eye image during an eye pass.</summary>
    private RenderTarget2D? VrSceneDestination(RenderTarget2D? flat) => _vrPass switch
    {
        0 => _vrLeftEye,
        1 => _vrRightEye,
        _ => flat,
    };

    private RenderTarget2D VrEyeTarget(int pass, int width, int height)
    {
        ref RenderTarget2D? target = ref pass == 0 ? ref _vrLeftEye : ref _vrRightEye;
        if (target is null || target.Width != width || target.Height != height)
        {
            target?.Dispose();
            // Preserve: the scene binds this target once per pass, but a model
            // preview or other excursion that comes back to it must not see it
            // cleared (MonoGame clears a DiscardContents target on every bind).
            target = new RenderTarget2D(GraphicsDevice, width, height, false, SurfaceFormat.Color,
                DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);
        }
        return target;
    }

    private void SubmitVrFrame()
    {
        if (_vrHost is not { Attached: true }) return;
        var pp = GraphicsDevice.PresentationParameters;
        var eyes = default(VrEyeImages);
        if (_vrEyesDrawn && _vrLeftEye is { } left && _vrRightEye is { } right)
        {
            if (GlTextureName(left) is not { } leftName || GlTextureName(right) is not { } rightName)
            {
                GraphicsDevice.SetRenderTarget(null);
                if (VrImagesLost()) _vrHost.Abandon("the eye images were lost after the scene", VrStop.ImagesLost);
                else _vrHost.Abandon("the eye images have no OpenGL texture name (MonoGame internals changed)", VrStop.ImagesNotCreated);
                DrawVrLastFrame(left, right);
                return;
            }
            try
            {
                ComposeVrHud();
            }
            catch (Exception ex)
            {
                // Drawing the HUD into the eyes is the game's side of the seam, so a
                // failure there runs the game flat rather than ending it.
                GraphicsDevice.SetRenderTarget(null);
                _vrHost.Abandon($"the HUD could not be drawn into the eye images: {ex.GetType().Name}: {ex.Message}",
                    VrImagesLost() ? VrStop.ImagesLost : VrStop.ImagesNotCreated);
                DrawVrLastFrame(left, right);
                return;
            }
            eyes = new VrEyeImages(leftName, rightName, left.Width, left.Height);
        }
        _vrHost.Submit(pp.BackBufferWidth, pp.BackBufferHeight, eyes);
    }

    private static uint? GlTextureName(Texture2D texture) =>
        VrGlTexture?.GetValue(texture) is int name && name > 0 ? (uint)name : null;

    private void DisposeVrSink()
    {
        _vrHost?.Dispose();
        ReleaseVrEyeTargets();
    }

    private void ReleaseVrEyeTargets()
    {
        _vrLeftEye?.Dispose();
        _vrRightEye?.Dispose();
        _vrLeftEye = null;
        _vrRightEye = null;
        ReleaseVrHud();
        ReleaseVrComfort();
    }

    private sealed class VrPacing(Game1 game) : IVrPacingTarget
    {
        public bool FixedTimeStep
        {
            get => game.IsFixedTimeStep;
            set => game.IsFixedTimeStep = value;
        }

        public TimeSpan InactiveSleep
        {
            get => game.InactiveSleepTime;
            set => game.InactiveSleepTime = value;
        }

        public void DisableVsync() => game._graphics.SynchronizeWithVerticalRetrace = false;
    }
}
