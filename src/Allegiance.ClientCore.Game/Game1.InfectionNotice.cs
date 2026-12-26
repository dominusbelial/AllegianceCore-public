using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

public partial class Game1
{
    // P1170 — "You are now with the hive" and "Infection cured". Both happen as the pilot arrives in a hangar,
    // which has no flight HUD, so this line is drawn over whichever screen is up, for every HUD style.
    internal const double InfectionNoticeSeconds = 8;
    private string? _infectionNotice;
    private double _infectionNoticeUntil;
    private Rectangle _infectionNoticeBox;

    private void UpdateInfectionNotice()
    {
        string? next;
        lock (_session.Gate)
        {
            var world = _session.World;
            next = world.Infection.TakeNotice(world.MySideId, world.Mission?.Stage == MissionStageMessage.StageStarted);
        }
        if (next is not null)
        {
            _infectionNotice = next;
            _infectionNoticeUntil = _nowSeconds + InfectionNoticeSeconds;
            Console.WriteLine($"[infection] {next}");
        }
        else if (_nowSeconds >= _infectionNoticeUntil || _state != ClientState.Flying) _infectionNotice = null;
    }

    private void DrawInfectionNotice()
    {
        _infectionNoticeBox = Rectangle.Empty;
        if ((LastBaseNotice ?? _infectionNotice) is not { } text || _state != ClientState.Flying || _directorActive || _frame.Result is not null) return;
        var vp = GraphicsDevice.Viewport;
        text = HudFormat.Printable(text);
        var size = _hudBig.MeasureString(text);
        float scale = MathF.Min(1f, (vp.Width - 64f) / size.X);
        int width = (int)(size.X * scale) + 40, height = (int)(size.Y * scale) + 20;
        // Below the chat list and the warnings under it.
        int top = Math.Max((int)(vp.Height * 0.24f), ChatPaneLayout.BottomFromTop + 40);
        _infectionNoticeBox = new Rectangle((vp.Width - width) / 2, top, width, height);
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        _spriteBatch.Draw(_whitePixel, _infectionNoticeBox, new Color(12, 10, 16, 235));
        _spriteBatch.Draw(_whitePixel, new Rectangle(_infectionNoticeBox.X, top, width, 2), Color.Orange);
        _spriteBatch.Draw(_whitePixel, new Rectangle(_infectionNoticeBox.X, top + height - 2, width, 2), Color.Orange);
        _spriteBatch.DrawString(_hudBig, text, new Vector2(_infectionNoticeBox.X + 20, top + 10), Color.White, 0f,
            Vector2.Zero, scale, SpriteEffects.None, 0f);
        _spriteBatch.End();
    }
}
