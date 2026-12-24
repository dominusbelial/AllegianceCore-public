using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary>Lays pictures out in a grid and saves one JPEG. "name.png@x,y,w,h" takes a part of a picture.</summary>
internal sealed class Grid : Game
{
    private readonly string _output;
    private readonly string[] _pictures;
    private readonly int _cell, _columns;

    public Grid(string output, int cell, int columns, string[] pictures)
    {
        (_output, _cell, _columns, _pictures) = (Path.GetFullPath(output), cell, columns, pictures);
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64, GraphicsProfile = GraphicsProfile.HiDef };
    }

    protected override void Initialize()
    {
        base.Initialize();
        var parts = _pictures.Select(p => p.Split('@')).ToArray();
        int high = 0;
        RenderTarget2D? target = null;
        using var batch = new SpriteBatch(GraphicsDevice);
        for (int i = 0; i < parts.Length; i++)
        {
            using var picture = Texture2D.FromFile(GraphicsDevice, parts[i][0]);
            int[] r = parts[i].Length > 1 ? [.. parts[i][1].Split(',').Select(int.Parse)] : [0, 0, picture.Width, picture.Height];
            if (target is null)
            {
                high = _cell * r[3] / r[2];
                target = new RenderTarget2D(GraphicsDevice, _cell * _columns, high * ((parts.Length + _columns - 1) / _columns), false,
                    SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
                GraphicsDevice.SetRenderTarget(target);
                GraphicsDevice.Clear(Color.DimGray);
            }
            // Halve first where the picture is much larger, or the small stars would vanish between samples.
            var from = new Rectangle(r[0], r[1], r[2], r[3]);
            Texture2D source = picture;
            while (from.Width >= 2 * _cell)
            {
                var half = new RenderTarget2D(GraphicsDevice, from.Width / 2, from.Height / 2);
                Put(half, source, from, half.Bounds);
                if (source != picture) source.Dispose();
                source = half; from = half.Bounds;
            }
            Put(target, source, from, new Rectangle(i % _columns * _cell + 1, i / _columns * high + 1, _cell - 2, high - 2));
            if (source != picture) source.Dispose();
        }
        GraphicsDevice.SetRenderTarget(null);
        Directory.CreateDirectory(Path.GetDirectoryName(_output)!);
        using var file = File.Create(_output);
        if (_output.EndsWith(".png")) target!.SaveAsPng(file, target.Width, target.Height);
        else target!.SaveAsJpeg(file, target.Width, target.Height);

        void Put(RenderTarget2D to, Texture2D what, Rectangle part, Rectangle where)
        {
            GraphicsDevice.SetRenderTarget(to);
            batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.Opaque);
            batch.Draw(what, where, part, Color.White);
            batch.End();
        }
    }

    protected override void Update(GameTime time) => Exit();
    protected override void Draw(GameTime time) { }
}
