using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
using NumericsVec2 = System.Numerics.Vector2;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private AutopilotTarget? _commandee;
    private LeaderBotCommand? _leaderBotCommand;
    private bool _pageDownKeyWasDown, _insertKeyWasDown, _xKeyWasDown;
    private readonly Audio.RipcordCountdownSound _ripcordCountdownSound = new();
    private static int CommandRecipientColumn => -1;
    private static int CommandWing => 0;
    private static short CommandVerb => 0;
    private static void ClearWingRecipient() { }
    private Microsoft.Xna.Framework.Audio.SoundEffect? _commandAcceptedSound, _commandIssuedSound;
    private void PlayCommandAccepted() { if (_menuAudio is not null) _commandAcceptedSound?.Play(); }
    private void PlayOrderIssued() { if (_menuAudio is not null) _commandIssuedSound?.Play(); }
    private static bool CommandOrdersPaused => false;
    private int _flightPointerX = -1, _flightPointerY = -1;
    public void FlightPointer(int x, int y) { _flightPointerX = x; _flightPointerY = y; }
    private void HandleBrowserCommandPointer(bool suppressed)
    {
        bool left = (_mouseButtons & 1) != 0, right = (_mouseButtons & 2) != 0;
        if (_pointerLocked || suppressed || _flightPointerX < 0)
        {
            _ptrLeftDown = _ptrRightDown = false;
            _ptrLeftWasDown = left; _ptrRightWasDown = right;
            return;
        }
        var pointer = new MouseState(_flightPointerX, _flightPointerY, 0,
            left ? ButtonState.Pressed : ButtonState.Released,
            ButtonState.Released, right ? ButtonState.Pressed : ButtonState.Released,
            ButtonState.Released, ButtonState.Released);
        HandlePointerPickClick(pointer, left, right);
    }
    private bool PointerOverStarmap(MouseState mouse)
    {
        if (StarmapOpen) return true;
        if (Watching) return false;
        var (x,y,w,h) = MinimapGeometry.CornerPanel(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        return mouse.X >= x && mouse.X <= x+w && mouse.Y >= y && mouse.Y <= y+h;
    }
    private bool TryPointerProjection(SimVec position, Orientation orientation, out Func<SimVec,(float Sx,float Sy)?> project)
    {
        var (view,projection,eye) = TargetingCamera(position,orientation);
        var viewProj = view * projection;
        project = p =>
        {
            var rel = PoseConverter.ToXna(p) - eye;
            var clip = Vector4.Transform(new Vector4(rel.X,rel.Y,rel.Z,1),viewProj);
            if (clip.W <= 1e-6f) return null;
            float x=clip.X/clip.W,y=clip.Y/clip.W;
            return MathF.Abs(x)>1 || MathF.Abs(y)>1 ? null : (x,y);
        };
        return _targetHudViewport.Width > 0;
    }
}
