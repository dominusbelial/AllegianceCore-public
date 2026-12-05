using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Native WinTrek/cmdview.cpp:17-115,117-257,263-304;
/// WinTrek.cpp:76,3099,7293. Circular XY grid plus height drop lines/feet.</summary>
public sealed class CommandGridRenderer : IDisposable
{
    public const float Radius = 7500;
    public const int Segments = 40;
    private readonly GraphicsDevice _device;
    private readonly BasicEffect _effect;
    public CommandGridRenderer(GraphicsDevice device)
    {
        _device = device;
        _effect = new BasicEffect(device) { VertexColorEnabled = true };
    }

    /// <summary>Native visibility (WinTrek.cpp:7293-7294): the ShowGrid toggle shows the grid
    /// and drop lines in ANY camera, and the command camera always shows them —
    /// <c>m_bCommandGrid || CommandCamera(m_cm) || (bAnimating &amp;&amp; CommandCamera(m_cmOld))</c>.
    /// The port's camera switches modes without native's transition animation, so the
    /// animating term has no port state to read.</summary>
    public static bool IsVisible(bool showGrid, bool commandCamera) => showGrid || commandCamera;

    public static VertexPositionColor[] Geometry(IEnumerable<Vector3> objects, Vector3 eye)
    {
        var positions = objects as IReadOnlyList<Vector3> ?? objects.ToArray();
        var vertices = new VertexPositionColor[4 * (Segments + 1) + positions.Count * 6];
        FillGeometry(positions, eye, ref vertices);
        return vertices;
    }

    private VertexPositionColor[] _vertices = new VertexPositionColor[512];
    private DynamicVertexBuffer? _vertexBuffer;
    // Retained storage: identical line order/colors to Geometry, without warm-frame garbage.
    public static int FillGeometry(IReadOnlyList<Vector3> objects, Vector3 eye, ref VertexPositionColor[] vertices)
    {
        int needed = 4 * (Segments + 1) + objects.Count * 6;
        if (vertices.Length < needed) Array.Resize(ref vertices, Math.Max(needed, vertices.Length * 2));
        int count = 0;
        var buffer = vertices;
        void Line(Vector3 from, Vector3 to, Color color)
        {
            buffer[count++] = new VertexPositionColor(from - eye, color);
            buffer[count++] = new VertexPositionColor(to - eye, color);
        }
        for (int segment = 0; segment <= Segments; segment++)
        {
            float x = (segment / (float)Segments - .5f) * 2 * Radius;
            float edge = MathF.Sqrt(MathF.Max(0, Radius * Radius - x * x));
            var color = segment % 5 == 0 ? new Color(0, 0, 128) : new Color(0, 0, 64);
            Line(new Vector3(x, -edge, 0), new Vector3(x, edge, 0), color);
            Line(new Vector3(-edge, x, 0), new Vector3(edge, x, 0), color);
        }
        for (int index = 0; index < objects.Count; index++)
        {
            var position = objects[index];
            var foot = new Vector3(position.X, position.Y, 0);
            Line(position, foot, position.Z > 0 ? new Color(200, 180, 20) : new Color(150, 100, 0));
            Line(foot + new Vector3(15, 0, 0), foot - new Vector3(15, 0, 0), new Color(0, 0, 128));
            Line(foot + new Vector3(0, 15, 0), foot - new Vector3(0, 15, 0), new Color(0, 0, 128));
        }
        return count;
    }

    public void DrawBuffered(IReadOnlyList<Vector3> objects, Matrix view, Matrix projection, Vector3 eye)
    {
        int count = FillGeometry(objects, eye, ref _vertices);
        // KNI DrawUserPrimitives creates/disposes a WebGLBuffer wrapper per draw.
        // Keep the browser buffer resident; desktop Draw retains its original path.
        if (_vertexBuffer is null || _vertexBuffer.VertexCount < _vertices.Length)
        {
            _vertexBuffer?.Dispose();
            _vertexBuffer = new DynamicVertexBuffer(_device, VertexPositionColor.VertexDeclaration,
                _vertices.Length, BufferUsage.WriteOnly);
        }
        _vertexBuffer.SetData(_vertices, 0, count, SetDataOptions.Discard);
        DrawVertices(_vertices, count, view, projection, _vertexBuffer);
    }

    public void Draw(IEnumerable<Vector3> objects, Matrix view, Matrix projection, Vector3 eye)
    {
        var vertices = Geometry(objects, eye);
        DrawVertices(vertices, vertices.Length, view, projection);
    }
    private void DrawVertices(VertexPositionColor[] vertices, int count, Matrix view, Matrix projection, DynamicVertexBuffer? vertexBuffer = null)
    {
        var blend = _device.BlendState;
        var depth = _device.DepthStencilState;
        var rasterizer = _device.RasterizerState;
        try
        {
            _device.BlendState = BlendState.AlphaBlend;
            _device.DepthStencilState = DepthStencilState.DepthRead;
            _device.RasterizerState = RasterizerState.CullNone;
            _effect.World = Matrix.Identity;
            _effect.View = view;
            _effect.Projection = projection;
            if (vertexBuffer is not null) _device.SetVertexBuffer(vertexBuffer);
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                if (vertexBuffer is null) _device.DrawUserPrimitives(PrimitiveType.LineList, vertices, 0, count / 2);
                else _device.DrawPrimitives(PrimitiveType.LineList, 0, count / 2);
            }
        }
        finally
        {
            if (vertexBuffer is not null) _device.SetVertexBuffer(null);
            _device.BlendState = blend;
            _device.DepthStencilState = depth;
            _device.RasterizerState = rasterizer;
        }
    }
    public void Dispose() { _vertexBuffer?.Dispose(); _effect.Dispose(); }
}
