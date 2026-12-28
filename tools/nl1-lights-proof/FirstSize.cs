using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

/// <summary>The size MonoGame gives every new window before it uses the one asked for.</summary>
internal static class FirstSize
{
    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "DefaultBackBufferWidth")]
    internal static extern ref int Width(GraphicsDeviceManager type);
    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "DefaultBackBufferHeight")]
    internal static extern ref int Height(GraphicsDeviceManager type);
}
