using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame;

// Native console text lifetime/slot behavior shared by desktop and browser.
public sealed partial class Game1
{
    /// <summary>P578/HUD-9 — the three ordinary tip slots, newest first,
    /// retained until overwritten (native <c>TipText/TipText1/TipText2</c> are
    /// not cleared by the expiry path, console.cpp:913-931; dialog.mdl:5347-5349).</summary>
    private readonly string[] _ordinaryTips = new string[Rendering.HudConsoleFormat.OrdinaryTipSlots];

    /// <summary>P578/HUD-9 — the up-to-four critical tip slots, oldest first
    /// (the renderer draws the newest at the bottom, matching native slot 0),
    /// each expiring after the native lifetime (<see cref="HudConsoleFormat"/>
    /// <c>CriticalTipLifetime</c>: 7.5 s, or 30 s during training — native
    /// <c>CriticalTipText0..3</c>, console.cpp:726-730, 913-931).</summary>
    private readonly List<(string Text, double SetAt)> _criticalTips = new();


    /// <summary>P578/HUD-9 — route one feedback line into its native slot: the
    /// three retained ordinary slots or the four expiring critical slots.</summary>
    private void PushTip(string text, bool critical)
    {
        // HUD-15 — the HUD fonts carry printable ASCII only, and the ordinary
        // tip slots are measured/drawn without the Printable pass the other
        // console rows go through, so a server tip with a non-ASCII glyph (the
        // queued-order announcement's em dash) made SpriteFont.MeasureString
        // throw mid-frame. Sanitise once at the slot write.
        text = Rendering.HudFormat.Printable(text);
        if (critical)
        {
            // Native stamps each slot's set time (m_timeLastCriticalTipSetN) and
            // evaluates the lifetime per frame (console.cpp:914-931), so a tip pushed
            // before a training mission ends keeps the 30 s lifetime while training
            // lasts. The port stores the set time and prunes the same way.
            // WinTrek/console.cpp:1047-1060: training overwrites slot 0;
            // slots 1..3 keep their values and timestamps.
            if (HudInfoTraining && _criticalTips.Count > 0)
                _criticalTips[^1] = (text, _nowSeconds);
            else
                _criticalTips.Add((text, _nowSeconds));
            if (_criticalTips.Count > Rendering.HudConsoleFormat.CriticalTipSlots)
                _criticalTips.RemoveAt(0);
        }
        else
        {
            PushOrdinaryTip(text);
        }
    }

    /// <summary>P578/HUD-9 — push an ordinary tip into the newest-first three
    /// slots, shifting older lines down (native PostText(false) → TipText
    /// newest-first shift, console.cpp:723-725).</summary>
    private void PushOrdinaryTip(string text)
    {
        // HUD-15 — see PushTip: the announcement strings below use an em dash,
        // which the HUD font cannot measure.
        text = Rendering.HudFormat.Printable(text);
        for (int i = Rendering.HudConsoleFormat.OrdinaryTipSlots - 1; i > 0; i--)
            _ordinaryTips[i] = _ordinaryTips[i - 1];
        _ordinaryTips[0] = text;
    }




    private void PruneHudTips()
    {
        double lifetime = HudConsoleFormat.CriticalTipLifetime(HudInfoTraining);
        for (int i = _criticalTips.Count - 1; i >= 0; i--)
            if (_nowSeconds - _criticalTips[i].SetAt >= lifetime
                // P1170 — "dock to cure" must not outlive the infection, nor crowd the urgent warning.
                || _session.World.Infection.IsOutdated(_criticalTips[i].Text))
                _criticalTips.RemoveAt(i);
    }

    private bool AnnounceQueuedHudOrder()
    {
        short qid;
        lock (_session.Gate)
            qid = _session.World.MyQueuedCommand?.CommandId ?? Allegiance.Core.Wire.OrderChange.CidNone;
        if (qid != Allegiance.Core.Wire.OrderChange.CidNone && qid != _queuedCmdAnnouncedId)
        {
            _queuedCmdAnnouncedId = qid;
            Console.WriteLine($"[monogame] queued order announced: commandID={qid} — press [Home] to accept");
            PushOrdinaryTip(qid == Allegiance.Core.Wire.OrderChange.CidPickup
                ? "NEW ORDER: pick up a teammate - [Home] to accept"
                : "NEW COMMAND RECEIVED - [Home] to accept");
            return true;
        }
        if (qid == Allegiance.Core.Wire.OrderChange.CidNone) _queuedCmdAnnouncedId = -1;
        return false;
    }
}
