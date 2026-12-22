# MA015b — Voice-over line text list

## Result

Wrote `docs/VOICE_LINES.md` with one row per shipped `vo_*.ogg` in
`src/Allegiance.ClientCore.MonoGame/Content/Sounds/`, grouped by category. Each row gives the file,
the `sounddef.mdl` sound id (with line), the spoken text when an in-repo source pairs the caption
with the sound, the caption source, and status.

| Metric | Count |
|---|---:|
| Total shipped `vo_*.ogg` files | **486** |
| Rows with text from data | **299** |
| Rows needing listening | **187** |

Breakdown: 298 files get their caption from native quick-chat (`quickchat.mdl`
`SonicChatVoice` entries resolved through `sounddef.mdl`); one additional file
(`vo_miner_report4duty.ogg`) gets its caption from the training narration pairing in
`TrainingSlideData.cs:88` and `sounddef.mdl:730`. Multiple captions for one file
(`vo_player_attack`, `vo_player_defend`, `vo_player_defendbase`, `vo_player_follow`,
`vo_player_formonmywing`, `vo_player_headback`, `vo_player_meetatjump`,
`vo_player_needrescue`) are all listed in source order with their individual lines.

## Source policy

- **Used for spoken text:** explicit caption-to-sound pairings in `quickchat.mdl`
  (`SonicChatVoice(soundIdent, "caption")`) and `TrainingSlideData.cs` (the native slide
  narration pair).
- **Not used as spoken text:** companion chat strings and comments in `Ship.cs` and
  `DroneChatterCue.cs`. They are messages sent alongside a SoundID, not transcripts of the
  recording, and one SoundID can carry several different messages (for example
  `vo_request_miner` and `vo_cover_builder`). No other exact caption pairings were found, so
  those rows remain `needs listening`.

## Data findings

- `Content/Sounds/` contains **486** shipped `vo_*.ogg` files, but
  `Content/voice-over-manifest.txt` contains only **484** `vo_*` entries (509 lines total
  including non-vo sounds): it omits `vo_ma_noImeanit.ogg` and `vo_sal_quit.ogg`.
  `voice-over-missing.txt` still lists lowercase `vo_ma_noimeanit` and `vo_ma_woopie`.
- `vo_ma_noImeanit.ogg` is covered by `sounddef.mdl:702` (`vonoImeanit`) and
  `quickchat.mdl:393` (`"I said no, and I mean it!"`).
- `vo_sal_quit.ogg` is shipped and compiled in `Content.mgcb:3757-3761`, but has no
  `sounddef.mdl` definition; native `salQuitSound` maps to `vo_sal_mia` (`sounddef.mdl:827`).
  Its row has no sound id and is marked `needs listening`.

## Verification

Command:

```text
python3 scripts/check-voice-lines.py
```

Output:

```text
VOICE_LINES.md table rows: 486 (486 unique)
Shipped vo_*.ogg in Content/Sounds: 486
Table files missing from shipped sound list: 0
Shipped files missing from table: 0
Duplicate table rows: 0
voice-over-manifest.txt vo entries: 484
Shipped files absent from manifest: 2 (vo_ma_noImeanit.ogg, vo_sal_quit.ogg)
Manifest entries absent from shipped files: 0 (none)
PASS: every table row exists in the shipped sound list and every shipped vo_*.ogg is listed.
```

Only documentation and a Python verification script changed; no runtime C# code or content assets
were modified.

## Files changed

- `docs/VOICE_LINES.md`
- `scripts/check-voice-lines.py`
- `VOICE_LINES_MA015.md`
