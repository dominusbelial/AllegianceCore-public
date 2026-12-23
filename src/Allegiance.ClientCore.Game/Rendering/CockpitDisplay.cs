using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MA028 — the image on the cockpit display: one target made once, drawn again only when a shown value has changed and at
/// most <see cref="UpdatesPerSecond"/> times a second. <see cref="Update"/> belongs before the scene, because it changes
/// the render target; it leaves target, viewport, scissor and state as they were.
/// <para>If anything here fails there is no <see cref="Screen"/>, and the cabin draws a plain dark panel.</para>
/// </summary>
public sealed class CockpitDisplay : IDisposable
{
    public const double UpdatesPerSecond = 15;

    private const float Margin = 9f, RowPitch = 31f, FirstRow = 4f;
    private static readonly Color Background = new(9, 15, 18);
    private static readonly Color BarBack = new(34, 48, 52);

    private readonly GraphicsDevice _gd;
    private readonly SpriteFont _font;
    private readonly float _fontScale, _fontDrop;
    private readonly RenderTargetBinding[] _previous = new RenderTargetBinding[1];
    private readonly CockpitDisplayContent _drawn = new();
    private SpriteBatch? _batch;
    private Texture2D? _white;
    private RenderTarget2D? _target;
    private bool _current, _failed;
    /// <summary>The fifteenth of a second of the last update, counted from the start of the clock.</summary>
    private long _lastSlot = long.MinValue;
    private string _weapon = "", _weaponFit = "", _note = "", _noteFit = "";

    public CockpitDisplay(GraphicsDevice device, SpriteFont font)
    {
        _gd = device;
        _font = font;
        // The size that makes a capital GlyphTexels high, whatever size the font was baked at.
        var capital = font.GetGlyphs()['H'];
        _fontScale = CockpitDisplayPanel.GlyphTexels / capital.BoundsInTexture.Height;
        _fontDrop = capital.Cropping.Y * _fontScale;
    }

    /// <summary>The image, or null when there is none to show.</summary>
    public Texture2D? Screen => _current && !_failed && Usable(_target) ? _target : null;
    /// <summary>How often the image was drawn, and how often its target was made.</summary>
    public int Updates { get; private set; }
    public int TargetsMade { get; private set; }

    /// <summary>What it says belongs to a flight that is over: show nothing until the next update.</summary>
    public void Forget() => _current = false;

    // OpenGL keeps its targets through a lost window; MonoGame disposes them if the device itself goes.
    private static bool Usable(RenderTarget2D? target) => target is { IsDisposed: false };

    public void Update(CockpitDisplayContent content, double seconds)
    {
        if (_failed) return;
        if (!Usable(_target)) _current = false;
        if (_current && content.SameAs(_drawn)) return;
        // One update in each slot. Measuring from the last update instead would lose a frame to rounding now and then.
        long slot = (long)Math.Floor(seconds * UpdatesPerSecond);
        if (slot == _lastSlot) return;
        int targets = _gd.RenderTargetCount;
        if (targets > 1) return;

        if (targets == 1) _gd.GetRenderTargets(_previous);
        var viewport = _gd.Viewport;
        var scissor = _gd.ScissorRectangle;
        var blend = _gd.BlendState;
        var factor = _gd.BlendFactor;
        var depth = _gd.DepthStencilState;
        var raster = _gd.RasterizerState;
        var sampler = _gd.SamplerStates[0];
        var texture = _gd.Textures[0];
        try
        {
            if (!Usable(_target))
            {
                _target?.Dispose();
                _target = new RenderTarget2D(_gd, CockpitDisplayPanel.TargetWidth, CockpitDisplayPanel.TargetHeight, false,
                    SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
                TargetsMade++;
            }
            _batch ??= new SpriteBatch(_gd);
            if (_white is null)
            {
                _white = new Texture2D(_gd, 1, 1);
                _white.SetData(new[] { Color.White });
            }
            _gd.SetRenderTarget(_target);
            _gd.Clear(Background);
            Draw(content);
            _drawn.CopyFrom(content);
            _lastSlot = slot;
            _current = true;
            Updates++;
        }
        catch (Exception ex)
        {
            // An ornament must not end the game. It stays dark from here on.
            _failed = true;
            Console.WriteLine("[monogame] cockpit display off: " + ex.Message);
        }
        finally
        {
            if (targets == 1) _gd.SetRenderTargets(_previous);
            else _gd.SetRenderTarget(null);
            _previous[0] = default;
            _gd.Viewport = viewport;
            _gd.ScissorRectangle = scissor;
            _gd.BlendState = blend;
            _gd.BlendFactor = factor;
            _gd.DepthStencilState = depth;
            _gd.RasterizerState = raster;
            _gd.SamplerStates[0] = sampler;
            _gd.Textures[0] = texture;
        }
    }

    private void Draw(CockpitDisplayContent content)
    {
        const float right = CockpitDisplayPanel.UsedWidth - Margin;
        _batch!.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
        float y = FirstRow;
        foreach (ref readonly var row in content.Rows)
        {
            Write(row.Label, Margin, y, CockpitDisplayContent.LabelColor);
            Write(row.Value, right - Wide(row.Value), y, row.Color);
            const int bar = (int)(right - Margin);
            int top = (int)(y + 25f);
            _batch.Draw(_white, new Rectangle((int)Margin, top, bar, 3), BarBack);
            if (row.Percent > 0) _batch.Draw(_white, new Rectangle((int)Margin, top, bar * row.Percent / 100, 3), row.Color);
            y += RowPitch;
        }
        Write(Fit(content.Weapon, ref _weapon, ref _weaponFit), Margin, y + 4f, CockpitDisplayContent.TextColor);
        Write(Fit(content.WeaponNote, ref _note, ref _noteFit), Margin, y + 4f + 28f, content.WeaponNoteColor);
        _batch.End();
    }

    private float Wide(string text) => _font.MeasureString(text).X * _fontScale;

    /// <summary>The top of the capitals is at <paramref name="y"/>.</summary>
    private void Write(string text, float x, float y, Color color)
    {
        if (text.Length > 0)
            _batch!.DrawString(_font, text, new Vector2(x, y - _fontDrop), color, 0f, Vector2.Zero, _fontScale, SpriteEffects.None, 0f);
    }

    /// <summary>A long name ends in dots; the HUD has all of it. Worked out once for each name.</summary>
    private string Fit(string text, ref string known, ref string fitted)
    {
        if (known == text) return fitted;
        known = text;
        return fitted = HudFormat.FitToWidth(text, Wide, CockpitDisplayPanel.UsedWidth - 2f * Margin);
    }

    public void Dispose()
    {
        _target?.Dispose();
        _white?.Dispose();
        _batch?.Dispose();
    }
}
