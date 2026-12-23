using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Vr;

/// <summary>MA-031 — looking around the cockpit in steps. It turns the headset's two eye
/// poses about the seat's vertical axis before the game draws them; nothing else in the
/// game reads it but the menu pointer, which must point where the player now sees it. The
/// ship, its aim and the HUD, which are fixed to the seat, stay where they are.</summary>
public sealed class VrSnapTurn
{
    public const float StepDegrees = 30f;
    private const int StepsPerTurn = 12;

    private Quaternion _turn = Quaternion.Identity;
    private Vector3 _offset;

    /// <summary>Steps to the right of straight ahead, -5 to 6.</summary>
    public int Steps { get; private set; }

    public bool Active => Steps != 0 || _offset != Vector3.Zero;

    /// <summary>Turns the view one step: 1 is right, -1 left. The head stays where it is
    /// in the cockpit (<paramref name="headset"/> is the headset's own frame), and leaning
    /// afterwards moves the view the way the player leans.</summary>
    public void Turn(int direction, in VrStereoFrame headset)
    {
        var head = (headset.Left.Position + headset.Right.Position) / 2f;
        var at = Place(head);
        int steps = ((Steps + direction) % StepsPerTurn + StepsPerTurn) % StepsPerTurn;
        Steps = steps > StepsPerTurn / 2 ? steps - StepsPerTurn : steps;
        _turn = Steps == 0 ? Quaternion.Identity
            : Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathHelper.ToRadians(-StepDegrees * Steps));
        _offset = at - Vector3.Transform(head, _turn);
        // Back ahead without having moved: exactly the headset's own view again.
        if (Steps == 0 && _offset.LengthSquared() < 1e-6f) _offset = Vector3.Zero;
    }

    public void Reset()
    {
        Steps = 0;
        _turn = Quaternion.Identity;
        _offset = Vector3.Zero;
    }

    /// <summary>A point of the headset's space, in the seat.</summary>
    public Vector3 Place(Vector3 point) => Active ? Vector3.Transform(point, _turn) + _offset : point;

    /// <summary>A direction of the headset's space, in the seat.</summary>
    public Vector3 Point(Vector3 direction) => Steps != 0 ? Vector3.Transform(direction, _turn) : direction;

    /// <summary>The headset's frame as the seat sees it; the same frame when not turned.</summary>
    public VrStereoFrame Apply(in VrStereoFrame headset) =>
        Active ? headset with { Left = Apply(headset.Left), Right = Apply(headset.Right) } : headset;

    private VrEyeView Apply(in VrEyeView eye) =>
        eye with { Orientation = Quaternion.Concatenate(eye.Orientation, _turn), Position = Place(eye.Position) };
}
