# Sound design: vision, roadmap and pipeline

Status: plan, 2026-12-30. Nothing here is built yet, except where it says "today". The visual counterpart is the
[remodel pipeline](https://github.com/dominusbelial/AllegianceCore-remodels/blob/main/PIPELINE.md).

## Vision

- **It should feel like a film, and still play like Allegiance.** You know by ear what shoots at you, from where, and how close it is.
- **A weapon keeps its character.** Players know the rhythm and the pitch of these guns. New sounds have more weight and detail, not another identity.
- **The original stays.** The Original look keeps the original sounds, one key away. The radio voices are not touched.
- **Every sound can be replaced** by anyone, for themselves, without waiting for us.

## Where we are

- The game has 676 sound files: 493 voices and 183 effects.
- 83 of the 183 effects are sampled at 22 kHz or lower, so they hold nothing above 11 kHz.
- All ordinary explosions share three recordings: one for small, one for medium and one for large.
- The mix is in good shape: priorities, a distant battle that grows with the fight, distance filter, Doppler and a limiter.
  See [sound for battles of 200 ships](reports/SOUND_LARGE_BATTLES_SD1.md). So the sounds are the work, not the engine.

## Roadmap

Each step is finished and listened to before the next one starts.

| Step | What | Done when |
| --- | --- | --- |
| 1. Listening page | Every sound alone and inside the same recorded battle, old against new, equally loud | We can compare any two sounds in a minute |
| 2. Explosions | Crack, body, boom, debris and tail for each size; stations break up in stages. Built together with the new explosion visuals | Picture and sound end together |
| 3. Weapons | Six families first: minigun and machine gun, plasma, cannon, sniper laser, turret, missiles. Three alternatives each | One is chosen for each family |
| 4. Ships | Engines that follow the throttle, booster, ships passing by, ripcord, alephs, launch and landing | You can tell a scout from a bomber with closed eyes |
| 5. Places and final mix | Cockpit, hangar, space, alephs; quiet before the final shot | Quiet flight and the largest battle both sound right |
| 6. Music | Songs for a bomb run, a base under attack, winning and losing, all on the shared melody | Songs change on the beat |

## Pipeline

```mermaid
flowchart TD
    B[Brief<br/>what the sound tells the player, length, loudness, reference] --> M
    M[Make<br/>record, synthesise or layer; at least two alternatives] --> C
    C{Check<br/>length, loudness, clicks, loop, licence}
    C -->|not yet| M
    C -->|ok| G[In game<br/>as a look pack, in a real battle]
    G --> P[Choose<br/>blind comparison, the original among them;<br/>a community vote is planned]
    P -->|none is better| M
    P -->|chosen| S[Ship<br/>in the New look, with credits]
```

## Rules for a sound

| | |
| --- | --- |
| Format | WAV, 16-bit, 48 kHz. Mono for everything that has a place in space, stereo only for backgrounds and the cockpit |
| Name | The name of the file it replaces, for example `minigun1.wav` |
| Length | Near the original's. A weapon that fires fast needs a short sound |
| Start and end | It starts at once, ends in silence and has no click. A loop has no seam |
| Level | Leave some room at the top. The game sets loudness and distance |
| Variants | Three or four versions of a sound that is heard often |
| Room | No echo baked into guns and hits |
| Licence | Your own work under MIT, or CC0 with its source. Nothing from other games, films or paid libraries |

## Try your sounds in the game today

Sounds can be replaced now, with a [look pack](LOOK_PACKS.md):

1. Make the folder `look-packs/my-sounds` beside your `player.json`.
2. Put `pack.json` in it: `{ "name": "My sounds", "version": "0.1", "author": "Me", "licence": "MIT" }`
3. Add a sound with the name of the one it replaces. All names are in
   [Content/Sounds](../src/Allegiance.ClientCore.MonoGame/Content/Sounds).
4. Start a skirmish, press **Ctrl+F6** and turn the pack on and off while you play.

Good ones to start with: `minigun1`, `plasmarifle1`, `cannon1`, `sniperlaser1`, `mmissile`, `hitmearmor1`, `hitmeshield1` and the explosions `ef120` (small), `ef24` (medium) and `explosionshockwave` (large).

## Help

- **Make a sound:** share the pack folder as a zip, and say how you made it and which licence it has. You get a credit.
- **Listen:** tell us which sound bothers you most, and in which moment.
- **Record:** metal, engines, switches, doors, thunder. Raw recordings help too.
