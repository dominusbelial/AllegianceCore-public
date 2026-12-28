using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>The same mouse somewhere else or with another left button. The frameworks order the constructor's values differently.</summary>
internal static class MouseCopy
{
    public static MouseState With(MouseState mouse, int x, int y, ButtonState left) =>
#if KNI
        new(x, y, mouse.ScrollWheelValue, mouse.HorizontalScrollWheelValue, mouse.RawX, mouse.RawY,
            left, mouse.MiddleButton, mouse.RightButton, mouse.XButton1, mouse.XButton2);
#else
        new(x, y, mouse.ScrollWheelValue, left, mouse.MiddleButton, mouse.RightButton, mouse.XButton1, mouse.XButton2,
            mouse.HorizontalScrollWheelValue);
#endif
}
