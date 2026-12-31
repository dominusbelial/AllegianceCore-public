using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Vr;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA-031 — VR comfort (the vignette and snap turn, both off by default) and the
/// way back from a headset that failed. Without a stereo frame none of the comfort code
/// runs, and with both options off the eyes are drawn as before.</summary>
public sealed partial class Game1
{
    private VrVignetteLevel _vrVignette;
    private bool _vrSnapTurn;
    private readonly VrVignetteMotion _vrVignetteMotion = new();
    private readonly VrSnapTurn _vrSnap = new();
    // The headset's own frame, before snap turn moved it.
    private VrStereoFrame? _vrHeadsetFrame;
    private float _vrFrameSeconds;
    private bool _vrSnapLeftWasDown, _vrSnapRightWasDown;

    private VertexBuffer? _vrVignetteVertices;
    private IndexBuffer? _vrVignetteIndices;
    private VrVignetteLevel _vrVignetteMesh;
    private BasicEffect? _vrVignetteEffect;

    private string? _vrNotice;
    private long _vrNoticeUntil;
    private bool _vrRetryWasDown;

    /// <summary>Set by the head: makes a new sink for the player's retry. Null where
    /// trying again is not offered.</summary>
    public Func<IVrFrameSink>? VrSinkAgain { get; set; }

    /// <summary>VR was asked for in this run, whether or not a headset is running now.
    /// Its settings rows show only then.</summary>
    private bool VrRequested => _vrHost is not null;

    private bool VrCanRetry => _vrHost is { Attached: false } && VrSinkAgain is not null;

    private void ApplyVrComfort(VrVignetteLevel vignette, bool snapTurn)
    {
        _vrVignette = vignette;
        if (vignette == VrVignetteLevel.Off) _vrVignetteMotion.Reset();
        _vrSnapTurn = snapTurn;
        if (!snapTurn) _vrSnap.Reset();
        _vrHost?.UseStickClicksForSnapTurn(snapTurn);
    }

    private void SaveVrComfort(VrVignetteLevel vignette, bool snapTurn)
    {
        ApplyVrComfort(vignette, snapTurn);
        EnsureOptionsPrefs(_playerPrefsPath);
        _optionsPrefs.VrVignette = vignette;
        _optionsPrefs.VrSnapTurn = snapTurn;
        _optionsPrefs.Save(_playerPrefsPath);
        Console.WriteLine($"[vr] comfort: vignette {vignette}, snap turn {(snapTurn ? "on" : "off")} (saved)");
    }

    // ── the settings panel (Ctrl+F6), after its fixed rows ───────────────────

    /// <summary>VR's rows: the two options, and the retry while the headset is off.</summary>
    private int VrSettingsRowCount => !VrRequested ? 0 : VrCanRetry ? 3 : 2;

    private void AddVrSettingsRows(List<string> rows)
    {
        if (!VrRequested) return;
        rows.Add($"VR: darken the edges in hard turns: {_vrVignette}");
        rows.Add($"VR: snap turn ({KeyOf("VrSnapLeft").Label} / {KeyOf("VrSnapRight").Label}): {(_vrSnapTurn ? "On" : "Off")}");
        if (VrCanRetry) rows.Add("VR is off: press Right to try the headset again");
    }

    private void StepVrSettingsRow(int row, int direction)
    {
        switch (row)
        {
            case 0: SaveVrComfort(VrVignette.Step(_vrVignette, direction), _vrSnapTurn); break;
            case 1: SaveVrComfort(_vrVignette, !_vrSnapTurn); break;
            case 2: if (direction > 0) RetryVr(); break;
        }
    }

    // ── snap turn ────────────────────────────────────────────────────────────

    /// <summary>The seat of a flying ship: the only place the view may be turned.</summary>
    private bool VrInFlightSeat() => _state == ClientState.Flying && !_dockedActive && OwnShipInFlight();

    /// <summary>The snap turn keys, joystick buttons and thumbstick clicks, one step per
    /// press. Nothing here reaches the flight command.</summary>
    private void UpdateVrSnapTurn(KeyboardState ks, bool composing)
    {
        if (!_vrSnapTurn) return;
        var sticks = _vrHost?.Controllers ?? VrControllerState.None;
        bool Down(string action, JoystickCommand command, bool stick) => stick
            || (!JoystickPageOpen && _targetJoystickFrame.Holds(command)) || (!composing && ActionDown(ks, action));
        bool left = Down("VrSnapLeft", JoystickCommand.VrSnapLeft, sticks.SnapLeft);
        bool right = Down("VrSnapRight", JoystickCommand.VrSnapRight, sticks.SnapRight);
        int direction = (right && !_vrSnapRightWasDown ? 1 : 0) - (left && !_vrSnapLeftWasDown ? 1 : 0);
        _vrSnapLeftWasDown = left;
        _vrSnapRightWasDown = right;
        if (direction != 0 && _vrEyesDrawn && _vrHeadsetFrame is { } headset && VrInFlightSeat())
            _vrSnap.Turn(direction, headset);
    }

    /// <summary>The headset's views as the player has turned them. Back to straight ahead
    /// after a recentre, and whenever the player is not in the seat of a flying ship.</summary>
    private void TurnVrFrame()
    {
        _vrHeadsetFrame = _vrFrame;
        if (!_vrSnap.Active) return;
        if (_vrFrame is not { } frame || _vrHost!.Controllers.Recenter || !VrInFlightSeat()) _vrSnap.Reset();
        else _vrFrame = _vrSnap.Apply(frame);
    }

    // ── the vignette ─────────────────────────────────────────────────────────

    /// <summary>Follows the ship once per stereo frame.</summary>
    private void StepVrVignette()
    {
        if (_vrVignette == VrVignetteLevel.Off) return;
        if (_cameraMode is CameraMode.Cockpit or CameraMode.Chase && VrInFlightSeat() && TrySceneReference(out short ship, out var pose))
            _vrVignetteMotion.Step(ship, PoseConverter.ToXnaRotation(pose.Orientation), PoseConverter.ToXna(_ownSim.Velocity), _vrFrameSeconds);
        else
            _vrVignetteMotion.Rest(_vrFrameSeconds);
    }

    /// <summary>Darkens one eye's finished scene. Everything of the HUD is drawn after it.</summary>
    private void DrawVrVignette(in VrStereoFrame frame, in VrEyeView eye, Matrix seatProjection)
    {
        float amount = _vrVignetteMotion.Amount;
        if (_vrVignette == VrVignetteLevel.Off || amount <= 0f) return;
        var gd = GraphicsDevice;
        if (_vrVignetteVertices is null || _vrVignetteMesh != _vrVignette)
        {
            var (vertices, indices) = VrVignette.Mesh(VrVignette.For(_vrVignette));
            if (_vrVignetteVertices is null)
            {
                _vrVignetteIndices = new IndexBuffer(gd, IndexElementSize.SixteenBits, indices.Length, BufferUsage.WriteOnly);
                _vrVignetteIndices.SetData(indices);
                _vrVignetteEffect = new BasicEffect(gd) { VertexColorEnabled = true, LightingEnabled = false, TextureEnabled = false };
                _vrVignetteVertices = new VertexBuffer(gd, VertexPositionColor.VertexDeclaration, vertices.Length, BufferUsage.WriteOnly);
            }
            _vrVignetteVertices.SetData(vertices);
            _vrVignetteMesh = _vrVignette;
        }
        gd.BlendState = BlendState.AlphaBlend;
        gd.DepthStencilState = DepthStencilState.None;
        gd.RasterizerState = RasterizerState.CullNone;
        gd.SetVertexBuffer(_vrVignetteVertices);
        gd.Indices = _vrVignetteIndices;
        var effect = _vrVignetteEffect!;
        // Directions only: the eye's place in the head is left out, so both eyes agree.
        effect.World = Matrix.CreateFromQuaternion(VrVignette.Centre(frame));
        effect.View = Matrix.Transpose(Matrix.CreateFromQuaternion(Quaternion.Normalize(eye.Orientation)));
        effect.Projection = seatProjection;
        effect.Alpha = amount;
        effect.CurrentTechnique.Passes[0].Apply();
        gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, VrVignette.TriangleCount);
    }

    private void ReleaseVrComfort()
    {
        _vrVignetteVertices?.Dispose();
        _vrVignetteVertices = null;
        _vrVignetteIndices?.Dispose();
        _vrVignetteIndices = null;
        _vrVignetteEffect?.Dispose();
        _vrVignetteEffect = null;
        _vrVignetteMotion.Reset();
        _vrSnap.Reset();
        _vrHeadsetFrame = null;
    }

    // ── falling back to the flat screen, and trying again ────────────────────

    private void OnVrStopped(VrStop why) => ShowVrNotice(
        VrFallbackNotice.Text(why, VrSinkAgain is null ? null : KeyOf("VrRecenter").Label), VrFallbackNotice.Seconds);

    private void ShowVrNotice(string text, double seconds)
    {
        _vrNotice = text;
        _vrNoticeUntil = Environment.TickCount64 + (long)(seconds * 1000);
    }

    /// <summary>Makes the images a stereo frame needs before anything of it is drawn, so a
    /// frame is either all stereo or all flat. False when the headset was dropped.</summary>
    private bool PrepareVrImages(in VrStereoFrame frame)
    {
        if (VrImagesLost())
        {
            _vrHost!.Abandon("the eye images were lost", VrStop.ImagesLost);
            return false;
        }
        try
        {
            var (hadLeft, hadRight, hadHud) = (_vrLeftEye, _vrRightEye, _vrHudImage);
            TryNewImage(hadLeft, VrEyeTarget(0, frame.EyeWidth, frame.EyeHeight));
            TryNewImage(hadRight, VrEyeTarget(1, frame.EyeWidth, frame.EyeHeight));
            TryNewImage(hadHud, VrHudImage(VrHudZones.ImageWidth, VrHudZones.ImageHeight));
            return true;
        }
        catch (Exception ex)
        {
            GraphicsDevice.SetRenderTarget(null);
            _vrHost!.Abandon($"no {frame.EyeWidth}x{frame.EyeHeight} eye images: {ex.GetType().Name}: {ex.Message}", VrStop.ImagesNotCreated);
            return false;
        }
    }

    /// <summary>MonoGame does not say when OpenGL could not make an image (its checks are
    /// in debug builds only) and drawing into one only gives black. So a new image is
    /// cleared to a colour, and the colour must come back.</summary>
    private void TryNewImage(RenderTarget2D? had, RenderTarget2D now)
    {
        if (ReferenceEquals(had, now)) return;
        var colour = new Color(17, 34, 51, 255);
        GraphicsDevice.SetRenderTarget(now);
        GraphicsDevice.Clear(colour);
        // Reads the bound image, counted from the window's last row, the image's own first.
        GraphicsDevice.GetBackBufferData(new Rectangle(0, GraphicsDevice.PresentationParameters.BackBufferHeight - 1, 1, 1), _vrImageProbe, 0, 1);
        bool made = _vrImageProbe[0] == colour;
        _vrImageProbe[0] = default;
        GraphicsDevice.Clear(Color.Transparent);
        GraphicsDevice.SetRenderTarget(null);
        if (!made) throw new InvalidOperationException($"OpenGL could not make a {now.Width}x{now.Height} image");
    }

    private readonly Color[] _vrImageProbe = new Color[1];

    private bool VrImagesLost() => Lost(_vrLeftEye) || Lost(_vrRightEye) || Lost(_vrHudImage);

    // MonoGame never reports lost contents on OpenGL; an image that is gone is a disposed one.
    private static bool Lost(RenderTarget2D? image) => image is { IsDisposed: true };

    /// <summary>After a stereo frame's drawing. MonoGame draws into an image that is gone
    /// without a word, so this asks.</summary>
    private void CheckVrImages()
    {
        if (_vrFrame is not null && VrImagesLost()) throw new ObjectDisposedException("the headset's images");
    }

    /// <summary>A stereo frame that threw because its images went away while it was drawn.
    /// Any other error is the game's own, and stays one.</summary>
    private bool VrFrameBroken() => _vrFrame is not null && VrImagesLost();

    /// <summary>Lets the headset go in the middle of a frame, ready to draw that frame
    /// again on the flat screen.</summary>
    private void LeaveVrFrame(Exception ex, RenderTarget2D? flat)
    {
        try { _spriteBatch.End(); } catch (InvalidOperationException) { }   // begun or not when it threw
        GraphicsDevice.SetRenderTarget(null);
        _vrHost!.Abandon($"the eye images were lost while drawing: {ex.GetType().Name}: {ex.Message}", VrStop.ImagesLost);
        // The second eye never advances the scene, and neither may its flat stand-in.
        _vrRepeat = _vrPass > 0 || _vrEyesDrawn;
        _vrPass = -1;
        _vrFrame = null;
        _vrEyesDrawn = false;
        ReleaseVrEyeTargets();
        _drawRadarContacts.Clear();
        _drawShipTags.Clear();
        GraphicsDevice.SetRenderTarget(flat);
        GraphicsDevice.Clear(Color.Black);
    }

    /// <summary>The recentre key and joystick button have nothing to recentre while the
    /// headset is off; they try it again instead, on every screen.</summary>
    private void UpdateVrRetry(KeyboardState ks, GameTime gameTime)
    {
        if (!VrCanRetry) { _vrRetryWasDown = true; return; }   // a key held from before does not count
        bool down = (!JoystickPageOpen && CurrentJoystickFrame(gameTime).Holds(JoystickCommand.ViewRecenter))
            || (!_chatActive && !_keyBindVisible && ActionDown(ks, "VrRecenter"));
        if (down && !_vrRetryWasDown && IsActive) RetryVr();
        _vrRetryWasDown = down;
    }

    private void RetryVr()
    {
        if (!VrCanRetry) return;
        Console.WriteLine("[vr] trying the headset again");
        if (AttachVrNow()) ShowVrNotice(VrFallbackNotice.Trying, 6);
    }

    /// <summary>While the game runs. False: the player was told that it goes on flat.</summary>
    private bool AttachVrNow()
    {
        try
        {
            var sink = VrSinkAgain!();
            bool vsync = _graphics.SynchronizeWithVerticalRetrace;
            AttachVrFrameSink(sink);
            _vrHost!.UseStickClicksForSnapTurn(_vrSnapTurn);
            // The window's vsync would hold the headset to the window's rate.
            if (vsync) _graphics.ApplyChanges();
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[vr] the headset could not be attached: {ex.GetType().Name}: {ex.Message}");
            if (_vrHost is { Attached: true } host) host.Abandon("it could not be attached");
            else OnVrStopped(VrStop.Headset);
            return false;
        }
    }

    /// <summary>The message, over whatever the flat screen shows, in either HUD style.</summary>
    private void DrawVrNotice()
    {
        if (_vrNotice is not { } text) return;
        if (_vrEyesDrawn || Environment.TickCount64 >= _vrNoticeUntil) { _vrNotice = null; return; }
        var vp = GraphicsDevice.Viewport;
        var lines = WrapText(text, MathF.Min(vp.Width - 72f, 760f));
        float width = 0f;
        foreach (string line in lines) width = MathF.Max(width, _hudSmall.MeasureString(FontText.Safe(_hudSmall, line)).X);
        int height = lines.Count * 22 + 16;
        // Under the chat list and the warnings, clear of the reticle.
        int top = Math.Max((int)(vp.Height * 0.24f), ChatPaneLayout.BottomFromTop + 40);
        if (!_infectionNoticeBox.IsEmpty) top = _infectionNoticeBox.Bottom + 6;
        top = Math.Max(8, Math.Min(top, vp.Height / 2 - 44 - height));
        var box = new Rectangle((int)(vp.Width - width) / 2 - 16, top, (int)width + 32, height);
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        _spriteBatch.Draw(_whitePixel, box, new Color(12, 10, 16, 235));
        _spriteBatch.Draw(_whitePixel, new Rectangle(box.X, box.Y, box.Width, 2), Color.Orange);
        _spriteBatch.Draw(_whitePixel, new Rectangle(box.X, box.Bottom - 2, box.Width, 2), Color.Orange);
        float y = top + 8;
        foreach (string line in lines)
        {
            string safe = FontText.Safe(_hudSmall, line);
            _spriteBatch.DrawString(_hudSmall, safe, new Vector2((int)((vp.Width - _hudSmall.MeasureString(safe).X) / 2f), y), Color.White);
            y += 22f;
        }
        _spriteBatch.End();
    }
}
