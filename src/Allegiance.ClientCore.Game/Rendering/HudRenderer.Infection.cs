using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>P1170 — draws the shared <see cref="HudInfection"/> beside the hull gauge, in Classic, Modern
/// and compact Modern. It takes its place in the layout before anything that can move, so labels, status
/// texts, voice captions and the cockpit interior keep clear of it.</summary>
public partial class HudRenderer
{
    /// <summary>Where the gauge is this frame; empty while the pilot is not infected.</summary>
    public Rectangle InfectionBox { get; private set; }
    /// <summary>Tests: keep the place free but draw nothing there.</summary>
    internal bool InfectionPlaceOnly { get; set; }

    /// <summary>The free strip left of the hull gauge: its right edge, the hull gauge's middle, and what bounds
    /// it below: the thrust gauge or the target pane, shown or not, so picking a target does not move it.</summary>
    protected virtual (float Right, float Middle, float Floor) InfectionRoom(Viewport viewport)
    {
        // The zones PrepareLayout reserves around each gauge.
        float spread = Math.Clamp(viewport.Height / 680f, 1.15f, 2.1f);
        return (viewport.Width / 2f - 65.5f * spread - 55f, viewport.Height / 2f + 35.5f * spread,
            MathF.Min(viewport.Height / 2f + 93.5f * spread - 50f, TargetPaneLayout.ReserveRect(viewport.Width, viewport.Height).Y));
    }

    private (SpriteFont Font, float Scale, float Line, float Bar, float Pad) InfectionText()
    {
        var font = NativeFontAt(NativeFont.MedVerdana);
        return (font, TextScale, font.LineSpacing * TextScale, MathF.Max(6f, 7f * TextScale), MathF.Max(4f, 5f * TextScale));
    }

    protected void PlaceInfection(HudModel model, Viewport viewport)
    {
        InfectionBox = Rectangle.Empty;
        if (model.Infection is null) return;
        var (font, scale, line, bar, pad) = InfectionText();
        // As wide as its widest words, so it does not jump while the number changes.
        float text = MathF.Max(font.MeasureString(HudInfection.Labels[100]).X,
            MathF.Max(font.MeasureString(HudInfection.CriticalAdvice).X, font.MeasureString(HudInfection.FadesAdvice).X)) * scale;
        int width = (int)MathF.Ceiling(text + 2 * pad), height = (int)MathF.Ceiling(2 * line + bar + 2 * pad);
        var room = InfectionRoom(viewport);
        float top = MathF.Min(room.Middle - height / 2f, room.Floor - height - 3f);
        InfectionBox = Layout.PlacePanel(new((int)(room.Right - width - 3f), (int)top, width, height),
            [new(0, 0, width, height)]);
        Layout.ReserveInstrument(InfectionBox);
    }

    private void DrawInfection(HudModel model)
    {
        if (model.Infection is not { } infection || InfectionBox.IsEmpty || InfectionPlaceOnly) return;
        var box = InfectionBox;
        var (font, scale, line, bar, pad) = InfectionText();
        var color = infection.Holding || infection.Critical ? Warning : TextMain;
        _sb.Draw(_white, box, Color.Black * 0.62f);
        OutlineRect(box.X, box.Y, box.Width, box.Height, color);
        if (infection.Critical) OutlineRect(box.X + 2, box.Y + 2, box.Width - 4, box.Height - 4, color);
        void Centred(string text, float y) => RenderText(font, text,
            new Vector2(MathF.Round(box.Center.X - font.MeasureString(text).X * scale / 2f), MathF.Round(y)), color, scale);
        Centred(infection.Label, box.Y + pad);
        float x = box.X + pad, room = box.Width - 2 * pad, barTop = MathF.Round(box.Y + pad + line);
        FillRect(x, barTop, room, bar, Color.White * 0.16f);
        FillRect(x, barTop, room * infection.Percent / 100f, bar, color);
        if (infection.HoldPercent is > 0 and < 100)
            FillRect(MathF.Round(x + room * infection.HoldPercent / 100f) - 1f, barTop - 2f, 2f, bar + 4f, Color.White);
        Centred(infection.Advice, barTop + bar);
        ElementDrawn("Infection gauge");
    }
}
