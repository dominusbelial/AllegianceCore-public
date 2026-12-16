using Allegiance.ClientCore.MonoGame.Audio;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// P1150 — the browser's hangar UI one-shots for the native custom-loadout digits:
/// <c>positiveButtonClickSound</c> (wave <c>accept</c>, sounddef.mdl:313) on a
/// successful slot-file save and <c>mountSound</c> (wave <c>mount</c>,
/// sounddef.mdl:286) on a restore (<c>WinTrek/load.cpp:2235,2247</c>).
///
/// <para>The desktop's <c>SoundManager</c> owns the full native mix; a WASM head has no
/// mixer, so this seam carries just the two cues the digits need, the same way
/// <c>Game1.Flight.cs</c> loads the flight cues it uses. Both waves must be resident in
/// the browser generation (the join pack's cue list,
/// <c>tools/p1051-browser-packs.py</c>); a generation built before P1150 has no
/// <c>Sounds/mount.xnb</c>, so a missing file degrades to silence instead of breaking
/// the hangar.</para>
/// </summary>
internal sealed class HangarCues : IUiSoundSink, IDisposable
{
    private readonly SoundEffect? _positiveClick;
    private readonly SoundEffect? _mount;

    public HangarCues(ContentManager content)
    {
        _positiveClick = Load(content, "Sounds/accept");   // positiveButtonClickSound, sounddef.mdl:313
        _mount = Load(content, "Sounds/mount");            // mountSound, sounddef.mdl:286
    }

    private static SoundEffect? Load(ContentManager content, string asset)
    {
        try { return content.Load<SoundEffect>(asset); }
        catch (Exception e)
        {
            // Optional cue: an older/partial browser generation (or a headless image)
            // stays playable and the verb still fires, only the cue is skipped.
            Console.WriteLine($"[browser] hangar cue {asset} is not resident: {e.Message}");
            return null;
        }
    }

    public void PlayPositiveClick() => _positiveClick?.Play();
    public void PlayMountPart() => _mount?.Play();

    // The digits use only the two cues above; the rest of the shared UI seam is not
    // wired in the browser hangar.
    public void PlayMouseOver() { }
    public void PlayMapClick() { }
    public void PlayError() { }
    public void PlayVoice(string assetStem) { }
    public void PlayPersonalJump() { }

    public void Dispose()
    {
        _positiveClick?.Dispose();
        _mount?.Dispose();
    }
}
