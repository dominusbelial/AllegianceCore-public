using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>Members that MonoGame has and KNI does not, under the names the shared game uses.</summary>
internal static class KniExtensions
{
    extension(GraphicsDevice device)
    {
        public int RenderTargetCount => device.GetRenderTargets().Length;
    }

    extension(GameWindow window)
    {
        /// <summary>The page decides where the picture is.</summary>
        public Point Position { get => Point.Zero; set { } }
    }

    extension(SoundEffect)
    {
        /// <summary>KNI makes its audio service on first use, and reading the master volume is a use. It throws where there is none.</summary>
        public static void Initialize() => _ = SoundEffect.MasterVolume;
    }
}
