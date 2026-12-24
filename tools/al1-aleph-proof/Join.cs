using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// AL2 — puts the middle of saved pictures on one sheet, so that two builds can stand side by side:
//   al1-aleph-proof join <out.jpg> <columns> <crop WxH> <tile WxH> <picture.png> ...
sealed class Join : Game
{
    private readonly string[] _args;
    private Join(string[] args) { _args = args; _ = new GraphicsDeviceManager(this) { GraphicsProfile = GraphicsProfile.HiDef, PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64 }; }

    public static int Run(string[] args) { using var game = new Join(args); game.Run(); return 0; }

    protected override void Draw(GameTime gameTime)
    {
        int columns = int.Parse(_args[2]);
        var crop = _args[3].Split('x').Select(int.Parse).ToArray(); var tile = _args[4].Split('x').Select(int.Parse).ToArray();
        string[] files = _args[5..];
        int gap = 4, w = columns * (tile[0] + gap) - gap, h = (files.Length + columns - 1) / columns * (tile[1] + gap) - gap;
        using var target = new RenderTarget2D(GraphicsDevice, w, h);
        using var batch = new SpriteBatch(GraphicsDevice);
        GraphicsDevice.SetRenderTarget(target); GraphicsDevice.Clear(Color.White);
        for (int i = 0; i < files.Length; i++)
        {
            using var file = File.OpenRead(files[i]);
            using var picture = Texture2D.FromStream(GraphicsDevice, file);
            batch.Begin(blendState: BlendState.Opaque, samplerState: SamplerState.LinearClamp);
            batch.Draw(picture, new Rectangle(i % columns * (tile[0] + gap), i / columns * (tile[1] + gap), tile[0], tile[1]),
                new Rectangle((picture.Width - crop[0]) / 2, (picture.Height - crop[1]) / 2, crop[0], crop[1]), Color.White);
            batch.End();
        }
        GraphicsDevice.SetRenderTarget(null);
        using var output = File.Create(_args[1]);
        target.SaveAsJpeg(output, w, h);
        Exit();
    }
}
