using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

/// <summary>Puts pictures side by side with their names on them.</summary>
sealed class Sheet : Game
{
    private readonly string[] _args;
    private Sheet(string[] args) { _args = args; _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 320, PreferredBackBufferHeight = 180, GraphicsProfile = GraphicsProfile.HiDef }; }
    public static int Run(string[] args) { using var game = new Sheet(args); game.Run(); return 0; }

    protected override void Draw(GameTime gameTime)
    {
        int columns = int.Parse(_args[2]);
        var tile = _args[3].Split('x').Select(int.Parse).ToArray();
        int crop = _args.FirstOrDefault(a => a.StartsWith("crop=")) is { } c ? int.Parse(c[5..]) : 0;
        var files = _args.Skip(4).Where(a => !a.StartsWith("crop=")).Select(a => a.Split('=', 2)).ToArray();
        int tw = tile[0], th = tile[1], w = tw * columns, h = th * ((files.Length + columns - 1) / columns);
        string content = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/Content"));
        using var manager = new ContentManager(Services, content);
        var font = manager.Load<SpriteFont>("HUD");
        using var target = new RenderTarget2D(GraphicsDevice, w, h);
        using var batch = new SpriteBatch(GraphicsDevice);
        GraphicsDevice.SetRenderTarget(target); GraphicsDevice.Clear(Color.Black);
        batch.Begin(blendState: BlendState.AlphaBlend);
        var drawn = new List<Texture2D>();
        for (int i = 0; i < files.Length; i++)
        {
            using var picture = Texture2D.FromFile(GraphicsDevice, files[i][1]);
            var pixels = new Color[picture.Width * picture.Height]; picture.GetData(pixels);
            var small = new Texture2D(GraphicsDevice, tw, th); small.SetData(Shrink(picture.Width, picture.Height, pixels, tw, th, crop)); drawn.Add(small);
            var at = new Vector2(i % columns * tw, i / columns * th);
            batch.Draw(small, at, Color.White);
            batch.DrawString(font, files[i][0].Replace('_', ' '), at + new Vector2(5, 3), Color.White, 0f, Vector2.Zero, tw < 300 ? 0.55f : 0.7f, SpriteEffects.None, 0f);
        }
        batch.End(); GraphicsDevice.SetRenderTarget(null);
        var all = new Color[w * h]; target.GetData(all);
        for (int i = 0; i < all.Length; i++) all[i].A = 255;
        using var texture = new Texture2D(GraphicsDevice, w, h); texture.SetData(all);
        using var file = File.Create(_args[1]);
        if (_args[1].EndsWith(".jpg")) texture.SaveAsJpeg(file, w, h); else texture.SaveAsPng(file, w, h);
        foreach (var t in drawn) t.Dispose();
        Exit();
    }

    // Cut around the middle first, with the tile's shape.
    private static Color[] Shrink(int w, int h, Color[] p, int tw, int th, int crop)
    {
        int cw = crop > 0 ? Math.Min(crop, w) : w, ch = crop > 0 ? Math.Min(h, cw * th / tw) : h, cx = (w - cw) / 2, cy = (h - ch) / 2;
        var o = new Color[tw * th];
        for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
            {
                int x0 = cx + x * cw / tw, x1 = Math.Max(x0 + 1, cx + (x + 1) * cw / tw), y0 = cy + y * ch / th, y1 = Math.Max(y0 + 1, cy + (y + 1) * ch / th);
                int r = 0, g = 0, b = 0, n = 0;
                for (int j = y0; j < y1; j++) for (int i = x0; i < x1; i++) { var c = p[j * w + i]; r += c.R; g += c.G; b += c.B; n++; }
                o[y * tw + x] = new Color(r / n, g / n, b / n);
            }
        return o;
    }
}
