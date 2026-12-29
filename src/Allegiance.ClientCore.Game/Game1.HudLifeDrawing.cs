using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    /// <summary>
    /// P578 — draw the eject/death feedback overlays straight onto the HUD,
    /// called from <see cref="DrawHud"/> after the fight widgets: the critical +
    /// non-critical tip lines (native <c>PostText</c> →
    /// <c>SetCriticalTipText</c>/<c>SetTipText</c>, trekigc.cpp:3067-3083; the
    /// critical <c>CriticalTipText0</c> centred red, the tips in the accent
    /// colour, both expiring after native's 7.5 s, console.cpp:913), the
    /// eject-pod panel with the endurance gauge (native <c>EjectPodImage</c>,
    /// dialog.mdl:1926-1960 — real <c>conejectpoddisplaybmp.mdl</c> when the
    /// artwork is present), and the death banner when the local ship is a ghost
    /// (native <c>DeathBannerPane = SwitchPane(IsGhost, deathbannerbmp)</c>,
    /// dialog.mdl:5438-5439). Text-only ASCII, so it renders in the spritefont.
    /// </summary>
    private void DrawEjectDeathOverlays(HudModel model)
    {
        var vp = GraphicsDevice.Viewport;

        if (!model.Visible) return;
        bool inPod = model.PodVisible, ghost = model.DeathVisible;
        float oxyFraction = model.Telemetry?.FuelFraction ?? 0f;
        int oxySec = model.Telemetry?.OxygenSecondsRemaining ?? 0;
        if (!inPod && !ghost) return;

        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            // ── 1. Eject-pod identity panel + oxygen endurance bar ─────────
            // Native DefaultEjectPodDisplayOn: conejectpoddisplaybmp (172x44)
            // with softgaugebmp (52x4) at (66,10), EjectPodImage at
            // SideCenter(-86,-87) (dialog.mdl:1922-1996,5436). The art is drawn
            // at its natural size, not scaled to the viewport.
            if (inPod)
            {
                var (px, py) = LifepodPanelLayout.PanelTopLeft(vp.Width, vp.Height);
                var panelTex = _feedbackTextures?.EjectPodPanel;
                if (panelTex is not null)
                    _spriteBatch.Draw(panelTex, new Rectangle(px, py,
                        LifepodPanelLayout.PanelWidth, LifepodPanelLayout.PanelHeight), Color.White);
                else
                {
                    FillP578Rect(px, py, LifepodPanelLayout.PanelWidth, LifepodPanelLayout.PanelHeight,
                        HudInk.Of(new Color(0.020f, 0.055f, 0.060f, 0.72f)));
                    FillP578Rect(px, py, LifepodPanelLayout.PanelWidth, 1f, HudInk.Of(new Color(0.14f, 0.34f, 0.32f)));
                    _spriteBatch.DrawString(_hudSmall, "YOU HAVE EJECTED.",
                        new Vector2(px + 6f, py + 6f), HudInk.Of(new Color(0.88f, 0.96f, 0.95f)));
                    _spriteBatch.DrawString(_hudSmall, $"O : {P578Countdown(oxySec)}",
                        new Vector2(px + 6f, py + LifepodPanelLayout.PanelHeight - _hudSmall.LineSpacing),
                        new Color(0.6f, 0.6f, 0.6f));
                }

                // Native GaugeImage(JustifyLeft, softgaugebmp, GetEndurance):
                // an integer-width left-to-right fill of the 52x4 bar
                // (dialog.mdl:1927-1935; engine/image.cpp:492-529).
                var (gx, gy) = LifepodPanelLayout.GaugeTopLeft(vp.Width, vp.Height);
                var gaugeTex = _hudNativeTextures?.SoftGauge;
                if (gaugeTex is not null)
                {
                    int fill = (int)(LifepodPanelLayout.GaugeWidth * Math.Clamp(oxyFraction, 0f, 1f));
                    if (fill > 0)
                        _spriteBatch.Draw(gaugeTex,
                            new Rectangle(gx, gy, fill, LifepodPanelLayout.GaugeHeight),
                            new Rectangle(0, 0, fill, LifepodPanelLayout.GaugeHeight), Color.White);
                }
                else
                {
                    FillP578Rect(gx, gy, LifepodPanelLayout.GaugeWidth, LifepodPanelLayout.GaugeHeight,
                        HudInk.Of(new Color(0.08f, 0.20f, 0.18f)));
                    FillP578Rect(gx, gy, LifepodPanelLayout.GaugeWidth * Math.Clamp(oxyFraction, 0f, 1f),
                        LifepodPanelLayout.GaugeHeight, HudInk.Of(new Color(0.07f, 0.95f, 0.84f)));
                }
            }

            // ── 3. Death banner (ghost) ────────────────────────────────────
            // Native DeathBannerPane = unscaled deathbannerbmp at
            // SideCenter(-105,15) (dialog.mdl:1998-2003,5439).
            if (ghost)
            {
                var (bx, by) = DeathBannerLayout.TopLeft(vp.Width, vp.Height);
                var bannerTex = _feedbackTextures?.DeathBanner;
                if (bannerTex is not null)
                    _spriteBatch.Draw(bannerTex, new Rectangle(bx, by,
                        DeathBannerLayout.Width, DeathBannerLayout.Height), Color.White);
                else
                {
                    string b = "YOU WERE KILLED";
                    _spriteBatch.DrawString(_hudSmall, b, new Vector2(bx, by), new Color(0.95f, 0.30f, 0.22f));
                }
            }
        }
        finally
        {
            _spriteBatch.End();
        }
    }

    /// <summary>P578 — mm:ss countdown string for the pod's endurance readout.</summary>
    private static string P578Countdown(int seconds)
    {
        seconds = Math.Max(0, seconds);
        int m = seconds / 60, s = seconds % 60;
        return $"{m:D2}:{s:D2}";
    }

    /// <summary>P578 — a filled rectangle for the procedural pod-panel fallback
    /// (same white-pixel trick the HUD renderer uses).</summary>
    private void FillP578Rect(float x, float y, float w, float h, Color c)
    {
        _spriteBatch.Draw(_whitePixel, new Rectangle((int)x, (int)y, (int)w, (int)h), c);
    }

}
