using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P577 — the in-game <b>Credits / Licences</b> screen (F12 toggle), the
/// mandatory visible-attribution surface for the CC BY 4.0 ESA/Hubble/Webb and
/// public-domain NASA imagery that powers the HD sky tier (scope item 4).
/// Mirrors <see cref="HelpOverlayRenderer"/>'s panel conventions: own
/// <see cref="SpriteBatch"/> session, translucent panel + teal border, pure
/// ASCII, drawn top-most so it is fully legible, and toggleable independently
/// of every other overlay.
/// <para>
/// The credit text mirrors <c>docs/reports/P577_assets/sky-hd.json</c> and
/// <c>licenses/</c>. It is scrollable (Wheel / PageUp / PageDown) when the
/// table overflows the panel height.
/// </para>
/// </summary>
public sealed class CreditsOverlayRenderer
{
    private readonly SpriteBatch _sb;
    private readonly Texture2D _white;
    private readonly SpriteFont _smallPort;
    private SpriteFont _small => HudInk.Font(_smallPort);   // CH1

    private static readonly HudInk PanelBg = new(0.015f, 0.026f, 0.052f, 0.95f);
    private static readonly HudInk PanelBorder = new(0.30f, 0.50f, 0.88f);
    private static readonly HudInk HeaderColor = new(0.62f, 0.82f, 1.00f);
    private static readonly HudInk BodyColor = new(0.86f, 0.92f, 0.97f);
    private static readonly HudInk AccentColor = new(1.00f, 0.85f, 0.45f);
    private static readonly HudInk NoteColor = new(0.58f, 0.68f, 0.80f);

    private const float LineHeight = 20f;
    private float _scroll = 0f;

    /// <summary>P588 — whether the active sky tier actually uses the HD
    /// telescope data (i.e. the tier is <c>hd</c>). When false, the HD
    /// attribution table is replaced by a note that no external sky assets are
    /// in use (black/native sky).</summary>
    public bool ShowHdCredits { get; set; } = true;

    public CreditsOverlayRenderer(SpriteBatch spriteBatch, Texture2D whitePixel,
        SpriteFont small)
    {
        _sb = spriteBatch;
        _white = whitePixel;
        _smallPort = small;
    }
    private static readonly string[] Body =
    [
        "CREDITS / LICENCES  (F12 TOGGLE)",
        "",
        "--- MAIN MENU PICTURE ---",
        "Rendered for this project with a remodelled ship.",
        "Sky: NGC 6357 / Pismis 24 - NASA, ESA and Jesus Maiz Apellaniz",
        "  (Instituto de Astrofisica de Andalucia, Spain).",
        "  Acknowledgement: Davide De Martin (ESA/Hubble). CC BY 4.0, modified.",
        "  https://esahubble.org/images/heic0619a/",
        "",
        "The HD sky tier (P577) is built from real telescope public data.",
        "Derived assets are credited per source; CC BY requires this visible",
        "attribution and no implied endorsement. Full mapping and texts:",
        "docs/reports/P577_assets/sky-hd.json and licenses/.",
        "",
        "--- STARS ---",
        "NASA / Goddard Space Flight Center Scientific Visualization Studio,",
        "  Deep Star Maps 2020 (dataset 4851)  -  Public Domain (NASA)",
        "  https://svs.gsfc.nasa.gov/4851/  (Hipparcos-2, Tycho-2, Gaia DR2)",
        "",
        "--- NEBULAE (ESA/Hubble, CC BY 4.0; https://esahubble.org/copyright/) ---",
        "env1 Veil Nebula (NGC 6960) - NASA, ESA, Hubble Heritage; J. Hester",
        "env2 Bubble Nebula NGC 7635 -  NASA, ESA, Hubble Heritage Team",
        "env3 Soul Nebula (Westerhout 5) - ESA/Hubble & NASA, R. Sahai",
        "env4 Pillars of Creation    -  NASA, ESA/Hubble and the Hubble Heritage Team",
        "env5 NGC 6357 / Pismis 24   -  NASA, ESA and Jesus Maiz Apellaniz",
        "env6 Supernova remnant N103B-  ESA/Hubble, NASA",
        "env7 Tapestry of Starbirth  -  NASA, ESA, and STScI",
        "env8 Mystic Mountain        -  NASA, ESA, M. Livio, Hubble 20th Anniv Team",
        "env9 Horsehead Nebula (IR)  -  NASA, ESA, Hubble Heritage Team (AURA/STScI)",
        "env10 Westerlund 2          -  NASA, ESA, Hubble Heritage; A. Nota; W2 Sci Team",
        "",
        "--- PLANETS (native game art) ---",
        "HD planets keep the NATIVE Alien art (nebplntNNbmp / nebplntNN.png);",
        "no external imagery, so no external credit applies (P577b).",
        "",
        "Credits are maintained in docs/reports/P577_assets/licenses/ and",
        "sky-hd.json. ESA/Hubble/Webb images: CC BY 4.0. NASA images: public",
        "domain (US Government works).",
    ];

    /// <summary>P588/P592 — shown when the active sky is NOT the HD tier (black
    /// or native): no HD telescope dome data is in use, so no HD-sky attribution
    /// applies; the native/black sky uses Allegiance's own art PLUS — when the
    /// P592 giant sky object is active — the externally-sourced galaxy imagery
    /// (Milky Way / Andromeda), credited here (CC BY / public domain).</summary>
    private static readonly string[] NonHdBody =
    [
        "CREDITS / LICENCES  (F12 TOGGLE)",
        "",
        "--- MAIN MENU PICTURE ---",
        "Rendered for this project with a remodelled ship.",
        "Sky: NGC 6357 / Pismis 24 - NASA, ESA and Jesus Maiz Apellaniz",
        "  (Instituto de Astrofisica de Andalucia, Spain).",
        "  Acknowledgement: Davide De Martin (ESA/Hubble). CC BY 4.0, modified.",
        "  https://esahubble.org/images/heic0619a/",
        "",
        "The current sky tier (black/native) uses ONLY Allegiance's own native",
        "game art — the seeded point stars, the planet posters (nebplntNNbmp.mdl",
        "and the environment domes (globeN.mdl / environmentNbmp.mdl) when the",
        "native dome is on (--sky native) — plus the P592 GIANT sky object,",
        "which IS external astronomy imagery and is credited below.",
        "",
        "--- GIANT SKY OBJECTS (P592) ---",
        "Milky Way (face-on) over Terra - NASA/JPL-Caltech/R. Hurt (SSC/Caltech)",
        "  artist's concept (Spitzer); US Government work, public domain.",
        "  https://www.spitzer.caltech.edu/image/ssc2008-10a1-the-milky-way-galaxy",
        "",
        "The HD sky tier (--sky hd) is built from real telescope public data and",
        "carries its own visible CC BY / public-domain attribution; switch to it",
        "and reopen this screen (F12) to see those credits.",
        "",
        "Credits are maintained in docs/reports/P577_assets/licenses/ and",
        "sky-hd.json (HD tier) and docs/reports/P592_assets/ (giant objects).",
        "ESA/Hubble/Webb images: CC BY 4.0. NASA/JPL/Caltech: public domain.",
    ];

    /// <summary>CH1 — the text and how far the keys moved it, for the original's own pane.</summary>
    internal IReadOnlyList<string> Text => ShowHdCredits ? Body : NonHdBody;
    internal float Scrolled => _scroll;

    /// <summary>Feed keyboard input so the text can be scrolled when long.</summary>
    public void Scroll(float delta)
        => _scroll = Math.Max(0f, _scroll + delta);

    public void Draw(Viewport viewport)
    {
        float w = viewport.Width;
        float h = viewport.Height;
        float panelW = w * 0.965f;
        float panelH = h * 0.90f;
        float panelX = (w - panelW) / 2f;
        float panelY = (h - panelH) / 2f;
        const float pad = 18f;

        // P588 — pick the body: the HD telescope attribution table only when the
        // HD tier is actually in use; otherwise the native/black note.
        string[] body = ShowHdCredits ? Body : NonHdBody;

        // total body height at font line spacing
        float lineH = _small.LineSpacing + 3f;
        float top = panelY + pad + 8f;
        float bodyTop = top;
        float avail = panelH - 2f * pad - 40f;
        float totalBody = body.Length * lineH;
        float maxScroll = Math.Max(0f, totalBody - avail);
        if (_scroll > maxScroll) _scroll = maxScroll;

        _sb.BeginPage(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            FillRect(panelX, panelY, panelW, panelH, PanelBg);
            OutlineRect(panelX, panelY, panelW, panelH, PanelBorder);
            FillRect(panelX, panelY, panelW, 2f, PanelBorder);

            // Header
            string header = "CREDITS / LICENCES  (F12 TOGGLE)";
            var hs = _small.MeasureString(header);
            _sb.Text(_small, header,
                new Vector2((w - hs.X) / 2f, panelY + 8f), HeaderColor);

            // Body (scrolled)
            float y = bodyTop - _scroll;
            for (int i = 0; i < body.Length; i++)
            {
                string line = body[i];
                if (y + lineH > panelY && y < panelY + panelH - 6f)
                {
                    var c = line.StartsWith("---") || line.StartsWith("CREDITS")
                        ? AccentColor
                        : line.StartsWith("--") ? HeaderColor : BodyColor;
                    if (y + lineH > panelY + 8f)
                        _sb.Text(_small, FontSafe(_small, line), new Vector2(panelX + pad, y), c);
                }
                y += lineH;
            }

            // Footer note
            string note = maxScroll > 0f
                ? "Wheel / PageUp / PageDown to scroll. Esc or F12 to close."
                : "Esc or F12 to close.";
            var nsz = _small.MeasureString(note);
            _sb.Text(_small, note,
                new Vector2((w - nsz.X) / 2f, panelY + panelH - 24f), NoteColor);
        }
        finally
        {
            _sb.End();
        }
    }

    /// <summary>See <see cref="FontText.Safe"/> (kept for the existing call sites and tests).</summary>
    internal static string FontSafe(SpriteFont font, string text) => FontText.Safe(font, text);

    private void FillRect(float x, float y, float w, float h, Color color) =>
        _sb.Draw(_white, new Rectangle((int)System.MathF.Round(x),
            (int)System.MathF.Round(y), (int)System.MathF.Round(w),
            (int)System.MathF.Round(h)), color);

    private void OutlineRect(float x, float y, float w, float h, Color color)
    {
        FillRect(x, y, w, 1f, color);
        FillRect(x, y + h - 1f, w, 1f, color);
        FillRect(x, y, 1f, h, color);
        FillRect(x + w - 1f, y, 1f, h, color);
    }
}
