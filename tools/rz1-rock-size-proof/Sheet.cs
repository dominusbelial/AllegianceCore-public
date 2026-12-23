using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary>Lays pictures out in a grid and saves them as one JPEG. "name.png@2" enlarges the middle of a picture.</summary>
sealed class Sheet : Game
{
    private readonly string _output;
    private readonly string[] _pictures;
    private readonly int _cell, _columns;

    public Sheet(string output, int cell, int columns, string[] pictures)
    {
        (_output, _cell, _columns, _pictures) = (Path.GetFullPath(output), cell, columns, pictures);
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64, GraphicsProfile = GraphicsProfile.HiDef };
    }

    protected override void Initialize()
    {
        base.Initialize();
        int high = _cell * 3 / 4, rows = (_pictures.Length + _columns - 1) / _columns;
        using var target = new RenderTarget2D(GraphicsDevice, _cell * _columns, high * rows);
        using var batch = new SpriteBatch(GraphicsDevice);
        GraphicsDevice.SetRenderTarget(target);
        GraphicsDevice.Clear(Color.Black);
        for (int i = 0; i < _pictures.Length; i++)
        {
            string[] named = _pictures[i].Split('@');
            using var picture = Texture2D.FromFile(GraphicsDevice, named[0]);
            float zoom = named.Length > 1 ? float.Parse(named[1]) : 1;
            int tall = (int)(picture.Height / zoom), wide = Math.Min(picture.Width, tall * 4 / 3);
            batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.Opaque);
            batch.Draw(picture, new Rectangle(i % _columns * _cell + 2, i / _columns * high + 2, _cell - 4, high - 4),
                new Rectangle((picture.Width - wide) / 2, (picture.Height - tall) / 2, wide, tall), Color.White);
            batch.End();
        }
        GraphicsDevice.SetRenderTarget(null);
        Directory.CreateDirectory(Path.GetDirectoryName(_output)!);
        using var file = File.Create(_output);
        target.SaveAsJpeg(file, target.Width, target.Height);
    }

    protected override void Update(GameTime time) => Exit();
    protected override void Draw(GameTime time) { }
}
