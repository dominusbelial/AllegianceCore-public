using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Allegiance.ClientCore.MonoGame.Assets;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FA1 — draws the faction's picture behind the loadout and the team lobby. The pictures are read and prepared beside the game
/// (<see cref="FactionArtPictures"/>) and handed to the graphics card a slice a frame; until one is there, the screen keeps
/// showing what it showed. Drawing allocates nothing.</summary>
public sealed class FactionArtRenderer : IDisposable
{
    /// <summary>How many bytes of a picture go to the graphics card in one frame.</summary>
    public const int UploadBytesPerFrame = 2 << 20;

    /// <summary>The change from one team's picture to the next in looks A and B. Classic changes at once, as native does.</summary>
    public const float ChangeSeconds = 0.7f;

    /// <summary>Pictures kept for factions that are no longer asked for.</summary>
    private const int Spare = 4;

    private enum Part { Lobby, Loadout, Emblem, Glow }

    private sealed class Faction
    {
        public Task<FactionPicture?[][]>? Reading;
        public FactionPicture?[][]? Waiting;           // per part, its levels
        public readonly Texture2D?[] Textures = new Texture2D?[4];
        public int PartAt, LevelAt, RowAt;
        public bool Ready;
        public long Asked;
    }

    /// <summary>What one screen shows, and what it is changing from.</summary>
    private struct Stage
    {
        public string? Icon, Before;
        public Vector3 Team, TeamBefore;
        public double Since;
    }

    private readonly SpriteBatch _batch;
    private readonly GraphicsDevice _gd;
    private readonly Texture2D _white;
    private readonly IAssetSource _assets;
    private readonly Dictionary<string, Faction> _factions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Texture2D _round, _ramp;
    private const int BeamParts = 64;
    private readonly VertexPositionColorTexture[] _strip = new VertexPositionColorTexture[2 * (BeamParts + 1)];
    private readonly BasicEffect _light;
    private Task<FactionPicture?>? _wallReading;
    private Texture2D? _wall;
    private Stage _lobby, _loadout;
    private FactionArtLook _look;
    private long _frame;
    private bool _disposed;

    public FactionArtRenderer(SpriteBatch batch, Texture2D white, IAssetSource assets)
    {
        (_batch, _gd, _white, _assets) = (batch, batch.GraphicsDevice, white, assets);
        // Black that comes up softly: from the middle outwards, and from left to right.
        const int size = 256;
        var round = new Color[size * size]; var ramp = new Color[size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                round[y * size + x] = new Color(0, 0, 0, (int)(255f * MathHelper.SmoothStep(0f, 1f, Math.Clamp((MathF.Sqrt(dx * dx + dy * dy) - 0.25f) / 1.05f, 0f, 1f)) + 0.5f));
            }
        for (int x = 0; x < size; x++) ramp[x] = new Color(0, 0, 0, (int)(255f * MathHelper.SmoothStep(0f, 1f, x / (size - 1f)) + 0.5f));
        _round = new Texture2D(_gd, size, size); _round.SetData(round);
        _ramp = new Texture2D(_gd, size, 1); _ramp.SetData(ramp);
        _light = new BasicEffect(_gd) { TextureEnabled = true, VertexColorEnabled = true };
    }

    /// <summary>Bytes handed to the graphics card by the last <see cref="Pump"/>, and how many factions are ready (for proofs).</summary>
    public (int Bytes, int Ready) Last { get; private set; }

    public bool IsReady(string icon) => _factions.TryGetValue(icon, out var faction) && faction.Ready;

    /// <summary>Starts reading a faction's pictures if nobody has; call it as soon as a team's faction is known.</summary>
    public void Prepare(FactionArtLook look, string icon)
    {
        if (look != _look) { Forget(); _look = look; }
        if (look == FactionArtLook.Off || _disposed) return;
        if (look != FactionArtLook.Classic && _wallReading is null && _wall is null)
            _wallReading = Task.Run(() => Read(FactionArt.DefaultPicture) is { } wall ? FactionArtPictures.WallPicture(wall) : null);
        if (!_factions.TryGetValue(icon, out var faction))
            _factions[icon] = faction = new Faction { Reading = Start(look, icon) };
        faction.Asked = _frame;
    }

    // On its own: a lambda in Prepare would allocate in every call.
    private Task<FactionPicture?[][]> Start(FactionArtLook look, string icon) => Task.Run(() => look == FactionArtLook.Classic ? ReadClassic(icon) : ReadEmblem(icon));

    /// <summary>A missing or unreadable picture is told once, here: the result, nothing, is kept.</summary>
    private FactionPicture? Read(string name)
    {
        try
        {
            if (FactionArtPictures.Load(_assets, name) is { } picture) return picture;
            Console.WriteLine($"[faction-art] '{name}' is not in the artwork; no picture there");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[faction-art] '{name}' cannot be read ({e.Message}); no picture there");
        }
        return null;
    }

    private FactionPicture?[][] ReadClassic(string icon)
        => [[Read(FactionArt.LobbyPicture(icon))], [FactionArt.LoadoutPicture(icon) is { } loadout ? Read(loadout) : null], [], []];

    private FactionPicture?[][] ReadEmblem(string icon)
    {
        if (icon.Length == 0 || Read(FactionArt.LobbyPicture(icon)) is not { } picture || Read(FactionArt.DefaultPicture) is not { } wall) return [[], [], [], []];
        var emblem = FactionArtPictures.Emblem(picture, wall);
        var fine = FactionArtPictures.EmblemPicture(emblem, picture.Width, picture.Height);
        var levels = new List<FactionPicture?> { fine };
        while (levels[^1] is { Width: > 1 } or { Height: > 1 }) levels.Add(FactionArtPictures.Half(levels[^1]!));
        return [[], [], [.. levels], [FactionArtPictures.GlowPicture(emblem, picture.Width, picture.Height)]];
    }

    /// <summary>Once a frame: hands over the next slice, and lets go of factions nobody asks for any more.</summary>
    public void Pump()
    {
        _frame++;
        int left = UploadBytesPerFrame, ready = 0;
        if (_wallReading is { IsCompleted: true } wall)
        {
            _wallReading = null;
            if (wall.IsCompletedSuccessfully && wall.Result is { } picture)
            {
                _wall = new Texture2D(_gd, picture.Width, picture.Height);
                _wall.SetData(picture.Rgba);
                left -= picture.Rgba.Length;
            }
        }
        foreach (var faction in _factions.Values)
        {
            if (faction.Ready) { ready++; continue; }
            if (faction.Reading is { IsCompleted: true } reading)
            {
                faction.Waiting = reading.IsCompletedSuccessfully ? reading.Result : [[], [], [], []];
                faction.Reading = null;
            }
            if (faction.Waiting is null) continue;
            while (left > 0 && !faction.Ready) left -= Upload(faction, left);
        }
        Last = (UploadBytesPerFrame - left, ready);
        if (_factions.Count > Spare) DropOldest();
    }

    private int Upload(Faction faction, int budget)
    {
        if (faction.PartAt == faction.Waiting!.Length) { faction.Ready = true; faction.Waiting = null; return 0; }
        var levels = faction.Waiting[faction.PartAt];
        if (faction.LevelAt == levels.Length || levels[faction.LevelAt] is not { } picture)
        {
            faction.PartAt++; faction.LevelAt = faction.RowAt = 0;
            return 0;
        }
        var texture = faction.Textures[faction.PartAt] ??= new Texture2D(_gd, picture.Width, picture.Height, levels.Length > 1, SurfaceFormat.Color);
        int stride = picture.Width * 4, rows = Math.Min(picture.Height - faction.RowAt, Math.Max(1, budget / stride));
        texture.SetData(faction.LevelAt, new Rectangle(0, faction.RowAt, picture.Width, rows), picture.Rgba, faction.RowAt * stride, rows * stride);
        faction.RowAt += rows;
        if (faction.RowAt == picture.Height) { faction.RowAt = 0; faction.LevelAt++; }
        return rows * stride;
    }

    private void DropOldest()
    {
        string? oldest = null; long asked = _frame - 600;
        foreach (var (icon, faction) in _factions)
            if (faction.Ready && faction.Asked < asked && !Shown(icon)) (oldest, asked) = (icon, faction.Asked);
        if (oldest is null) return;
        Drop(_factions[oldest]);
        _factions.Remove(oldest);
    }

    private bool Shown(string icon) => icon == _lobby.Icon || icon == _lobby.Before || icon == _loadout.Icon || icon == _loadout.Before;

    private static void Drop(Faction faction) { foreach (var texture in faction.Textures) texture?.Dispose(); }

    private void Forget()
    {
        foreach (var faction in _factions.Values) Drop(faction);
        _factions.Clear();
        _lobby = _loadout = default;
    }

    private Texture2D? TextureOf(string? icon, Part part)
        => icon is not null && _factions.TryGetValue(icon, out var faction) && faction.Ready ? faction.Textures[(int)part] : null;

    /// <summary>Moves a screen to the wanted picture once that is ready. Returns how far the change is, 0 to 1.</summary>
    private float Step(ref Stage stage, FactionArtLook look, string icon, Vector3 team, double now)
    {
        if ((stage.Icon != icon || stage.Team != team) && IsReady(icon))
        {
            (stage.Before, stage.TeamBefore) = (stage.Icon, stage.Icon is null ? team : stage.Team);
            (stage.Icon, stage.Team, stage.Since) = (icon, team, now);
        }
        float done = look == FactionArtLook.Classic ? 1f : Math.Clamp((float)(now - stage.Since) / ChangeSeconds, 0f, 1f);
        if (done >= 1f) stage.Before = null;
        return done * done * (3f - 2f * done);
    }

    // ── the pictures on the screen ──────────────────────────────────────

    /// <summary>The whole window behind the team lobby. False: nothing to draw, the caller keeps its dark backdrop.</summary>
    /// <param name="team">The selected team's colour; black for the team lobby itself, as in native.</param>
    public bool DrawLobby(FactionArtLook look, Viewport view, string icon, Vector3 team, double now)
    {
        if (look == FactionArtLook.Off || look != _look) return false;
        float done = Step(ref _lobby, look, icon, team, now);
        if (_lobby.Icon is null) return false;
        _batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        try
        {
            if (look == FactionArtLook.Classic)
            {
                Fill(view, Color.Black);
                // Native blends the picture half and half with half the team's colour (Artwork/teamscreen.mdl:43,63-64;
                // WinTrek/teamscreen.cpp:2538-2550; effect/efimage.cpp:245-250).
                if (TextureOf(_lobby.Icon, Part.Lobby) is { } picture) Whole(view, picture, new Color(0.5f, 0.5f, 0.5f, 1f), new Color(_lobby.Team * 0.5f), 0.12f);
                return true;
            }
            var at = LobbyEmblem(look, view.Width, view.Height);
            Scene(look, view, _lobby, done, at, now, lobby: true);
        }
        finally { _batch.End(); }
        return true;
    }

    /// <summary>The whole window behind the loadout; the ship turns in front of it.</summary>
    public bool DrawLoadout(FactionArtLook look, Viewport view, Rectangle ship, string icon, Vector3 team, double now)
    {
        if (look == FactionArtLook.Off || look != _look) return false;
        float done = Step(ref _loadout, look, icon, team, now);
        if (_loadout.Icon is null) return false;
        _batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
        try
        {
            if (look == FactionArtLook.Classic)
            {
                if (TextureOf(_loadout.Icon, Part.Loadout) is { } picture) Middle(ship, picture);
                return true;
            }
            Scene(look, view, _loadout, done, LoadoutEmblem(look, ship), now, lobby: false);
        }
        finally { _batch.End(); }
        return true;
    }

    /// <summary>Centre and height of the emblem's picture in the lobby: beside the roster in the middle, clear of the chat on the
    /// left. It depends on the window only, so it stays when the roster grows.</summary>
    public static Vector3 LobbyEmblem(FactionArtLook look, float width, float height) => look == FactionArtLook.Banner
        ? new(width * 0.5f + height * 0.55f, height * 0.49f, height * 0.46f)
        : new(width * 0.5f + height * 0.55f, height * 0.49f, height * 0.445f);

    /// <summary>The same in the loadout: behind the ship.</summary>
    public static Vector3 LoadoutEmblem(FactionArtLook look, Rectangle ship)
        => new(ship.X + ship.Width * 0.5f, ship.Y + ship.Height * 0.5f, MathF.Min(ship.Width * 0.70f, ship.Height * 0.88f) * (look == FactionArtLook.Banner ? 1f : 0.94f));

    private static float Wave(double now, float seconds, float phase = 0f) => MathF.Sin((float)(now % seconds) / seconds * MathHelper.TwoPi + phase);

    /// <summary>A team's colour as light: as bright for a dark team as for a light one, and never a pure colour.</summary>
    public static Vector3 Light(Vector3 team, float white)
    {
        float most = MathF.Max(team.X, MathF.Max(team.Y, team.Z));
        var hue = most < 0.05f ? new Vector3(0.62f, 0.72f, 0.80f) : team / most;
        return Vector3.Lerp(hue, Vector3.One, white);
    }

    private void Scene(FactionArtLook look, Viewport view, in Stage stage, float done, Vector3 at, double now, bool lobby)
    {
        bool banner = look == FactionArtLook.Banner;
        var team = Vector3.Lerp(Light(stage.TeamBefore, 0.35f), Light(stage.Team, 0.35f), done);
        Fill(view, new Color(3, 5, 8));
        if (_wall is { } wall)
        {
            // The wall covers the window with a little to spare, and drifts inside that.
            float scale = MathF.Max(view.Width / (float)wall.Width, view.Height / (float)wall.Height) * 1.08f;
            var spare = new Vector2(wall.Width * scale - view.Width, wall.Height * scale - view.Height);
            var from = new Vector2(-spare.X * 0.5f + 0.03f * view.Width * Wave(now, 47f), -spare.Y * 0.5f + 0.03f * view.Height * Wave(now, 61f, 1f));
            float light = lobby ? banner ? 0.24f : 0.27f : banner ? 0.17f : 0.18f;
            var tint = Vector3.Lerp(new Vector3(0.80f, 0.92f, 1.05f), team, banner ? 0.55f : 0.30f) * light;
            _batch.Draw(wall, from, null, new Color(tint), 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }
        float drift = 0.006f * at.Z;
        at.X += drift * Wave(now, 29f); at.Y += drift * Wave(now, 37f, 2f);
        if (banner && lobby)
        {
            // The same emblem once more, far larger than the window and faint, on the other side; it drifts against the small one.
            var far = new Vector3(view.Width * 0.5f - view.Height * 0.52f - 2.5f * drift * Wave(now, 29f), view.Height * 0.66f, view.Height * 1.55f);
            Ghost(stage.Before, stage.TeamBefore, 1f - done, far);
            Ghost(stage.Icon, stage.Team, done, far);
        }
        Emblem(banner, stage.Before, stage.TeamBefore, 1f - done, at, now, lobby);
        Emblem(banner, stage.Icon, stage.Team, done, at, now, lobby);
        _batch.Draw(_round, new Rectangle(0, 0, view.Width, view.Height), Color.White * (banner ? 0.60f : 0.65f));
    }

    private void Ghost(string? icon, Vector3 teamColour, float strength, Vector3 at)
    {
        if (strength <= 0f || TextureOf(icon, Part.Emblem) is not { } emblem) return;
        _batch.Draw(emblem, new Vector2(at.X, at.Y), null, new Color(new Vector4(Light(teamColour, 0.25f) * 0.055f * strength, 0f)), 0f,
            new Vector2(emblem.Width, emblem.Height) * 0.5f, at.Z / emblem.Height, SpriteEffects.None, 0f);
    }

    private void Emblem(bool banner, string? icon, Vector3 teamColour, float strength, Vector3 at, double now, bool lobby)
    {
        if (strength <= 0f || TextureOf(icon, Part.Emblem) is not { } emblem || TextureOf(icon, Part.Glow) is not { } glow) return;
        float scale = at.Z / emblem.Height, wide = emblem.Width * scale;
        var middle = new Vector2(at.X, at.Y);
        float breath = 1f + 0.12f * Wave(now, 9f);
        var hue = Light(teamColour, 0.25f);
        float glowing = (banner ? lobby ? 0.34f : 0.26f : lobby ? 0.13f : 0.10f) * breath * strength;
        // Alpha 0: light is added.
        _batch.Draw(glow, middle, null, new Color(new Vector4(hue * glowing, 0f)), 0f, new Vector2(glow.Width, glow.Height) * 0.5f, scale * FactionArtPictures.Fine, SpriteEffects.None, 0f);
        var ink = Light(teamColour, banner ? 0.45f : 0.60f);
        float level = (banner ? lobby ? 0.40f : 0.24f : lobby ? 0.27f : 0.16f) * strength;
        if (!banner)
        {
            _batch.Draw(emblem, middle, null, new Color(new Vector4(ink * level, 0f)), 0f, new Vector2(emblem.Width, emblem.Height) * 0.5f, scale, SpriteEffects.None, 0f);
            return;
        }
        // A slow light passes over the emblem from left to right. One strip of triangles, its colours laid between the corners: separate
        // slices left a hairline between two of them.
        const float seconds = 11f;
        float beam = (float)(now % seconds) / seconds * 2.4f - 0.7f;
        for (int i = 0; i <= BeamParts; i++)
        {
            float x = i / (float)BeamParts, off = (x - beam) / 0.16f;
            var colour = new Color(new Vector4(Vector3.Min(Vector3.One, ink * level * (1f + 1.1f * MathF.Exp(-off * off))), 0f));
            float at1 = middle.X + (x - 0.5f) * wide;
            _strip[2 * i] = new(new Vector3(at1, middle.Y - at.Z * 0.5f, 0f), colour, new Vector2(x, 0f));
            _strip[2 * i + 1] = new(new Vector3(at1, middle.Y + at.Z * 0.5f, 0f), colour, new Vector2(x, 1f));
        }
        _batch.End();
        _light.Texture = emblem;
        _light.Projection = Matrix.CreateOrthographicOffCenter(0f, _gd.Viewport.Width, _gd.Viewport.Height, 0f, 0f, 1f);
        _gd.RasterizerState = RasterizerState.CullNone;
        _light.CurrentTechnique.Passes[0].Apply();
        _gd.SamplerStates[0] = SamplerState.LinearClamp;
        _gd.DrawUserPrimitives(PrimitiveType.TriangleStrip, _strip, 0, 2 * BeamParts);
        _batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
    }

    /// <summary>A whole picture in its own proportions, as high as the window and in its middle; its sides fade out.</summary>
    private void Whole(Viewport view, Texture2D picture, Color tint, Color over, float fade)
    {
        float scale = MathF.Min(view.Width / (float)picture.Width, view.Height / (float)picture.Height);
        int width = (int)MathF.Round(picture.Width * scale), height = (int)MathF.Round(picture.Height * scale);
        var box = new Rectangle((view.Width - width) / 2, (view.Height - height) / 2, width, height);
        _batch.Draw(picture, box, tint);
        if (over != default) _batch.Draw(_white, box, new Color(over.R, over.G, over.B, (byte)0));
        if (box.X <= 0) return;   // the picture fills the window
        int soft = (int)(width * fade);
        _batch.Draw(_ramp, new Rectangle(box.X, box.Y, soft, height), null, Color.White, 0f, Vector2.Zero, SpriteEffects.FlipHorizontally, 0f);
        _batch.Draw(_ramp, new Rectangle(box.Right - soft, box.Y, soft, height), Color.White);
    }

    /// <summary>Native's loadout picture is 800 x 600 with the frames and captions of native's own lists painted on it. The port's panels
    /// take their place, so only the free middle, where native's ship turns (<c>WinTrek/load.cpp:887-894</c>), is shown behind the port's
    /// ship: in proportion, and cut where the pane ends.</summary>
    private void Middle(Rectangle pane, Texture2D picture)
    {
        var part = MiddlePart(pane.Width, pane.Height, picture.Width, picture.Height);
        _batch.Draw(picture, pane, part, Color.White);
    }

    /// <summary>The largest part of the free middle with the pane's own proportions. It lies between native's side lists (x 174 to 628
    /// of 800) and above its item line (y 478 of 600).</summary>
    public static Rectangle MiddlePart(float paneWidth, float paneHeight, int width, int height)
    {
        float left = 174f / 800f * width, right = 628f / 800f * width, bottom = 478f / 600f * height;
        float scale = MathF.Max(paneWidth / (right - left), paneHeight / bottom);
        int w = (int)(paneWidth / scale), h = (int)(paneHeight / scale);
        return new Rectangle((int)((left + right - w) / 2f), (int)((bottom - h) / 2f), w, h);
    }

    private void Fill(Viewport view, Color colour) => _batch.Draw(_white, new Rectangle(0, 0, view.Width, view.Height), colour);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Forget();
        _wall?.Dispose(); _round.Dispose(); _ramp.Dispose(); _light.Dispose();
    }
}
