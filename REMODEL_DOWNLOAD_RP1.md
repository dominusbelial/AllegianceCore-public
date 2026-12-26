# RP1: the remodelled ships from the game's menu

The game can now download, check and install a remodel pack by itself. Nothing is published, committed or pushed, and the player installers are unchanged.

**Two things the owner has to do before any player sees a pack:**

1. **Publish a pack** (steps below). Until then the game says "not published yet".
2. **Put the public key into the installers.** No release has it today, and without it the game cannot check a pack: it says "not in this version" and
   downloads nothing. The same key also switches on the automatic game update for lobbies that advertise a feed, so this is one decision about two things.
   I left it open, because the brief says not to change the installers.

## What the player sees and does

- **Main menu.** When a pack is published and none is installed, two small buttons stand at the right: "Remodelled ships" and "Don't show again".
  The second one hides the offer for good; the options keep it. During a download the button shows the progress ("Remodels: 40 %").
- **Options → Remodelled Ships** (key R), directly under "Graphics Options". The row shows the state; ENTER or a click opens the screen.
- **The screen** offers the standard pack and the full pack, each with its download size and the free disk space it needs. During the download it shows
  MB, percent, time left and the part, with Pause and Cancel. Afterwards it shows the installed version, a newer one if there is one, the change to the
  other pack, and Remove. Cancel and Remove ask first, with "No" highlighted. Mouse, keys and gamepad work.
- **In a match** the download waits. A line says so for ten seconds: "Ctrl + F6, last row: go on now." The next match asks again.
- **After the install** the game asks for a restart. The first pack a player ever installs also turns the remodelled look on, once; Alt+L switches back.
- **If something breaks** the ships stay as they were, or classic, with one clear line. Closing the game keeps what has come; it goes on at the next start,
  or stays paused if it was paused.

Nothing is downloaded without a choice. To know what is published, the game reads the two small description files at the release address when it starts.

## The format on one page

A pack has three kinds of files, all beside each other on one release page:

| File | What it is |
| --- | --- |
| `remodel-pack-<kind>.json` | the signed manifest: name, version, kind, unpacked size, number of files, then the file list and the parts in order, each with size and SHA-256 |
| `remodel-pack-<kind>-<version>.files.txt` | one line per file: SHA-256, size, path. The installed result is checked against it |
| `remodel-pack-<kind>-<version>.partNN` | whole files in a tar, packed with Brotli; always below 2 GiB |

**Why tar and Brotli.** Both are part of .NET 10, so there is no new package and no new licence. Both unpack as a stream. Every part is complete in itself:
the game fetches one, checks it, unpacks it, deletes it and takes the next, so the disk never holds the pack twice. On a real 52 MB set of rock models
and `.dds` textures:

| Packer | Size | Note |
| --- | --- | --- |
| gzip -6 | 27.7 MB | |
| Brotli 5 | 25.0 MB | 0.7 s |
| **Brotli 9 (used)** | **24.3 MB** | 3.9 s |
| zstd -19 | 23.8 MB | not in .NET 10; would need a package |

**Signature.** The updater's own code (`UpdateSignature`, ECDSA P-256) and its key. The signed text starts with its own marker, because otherwise a pack's
manifest would also pass as a game update without files. The same input gives the same parts and file list; only the signature itself differs each time.

**On the disk:** `packs/remodel` beside `player.json`. `current.json` names the pack in use; replacing this small file is the switch.

## Safety rules

| Rule | How it is kept |
| --- | --- |
| Only signed packs | the signature is checked before anything inside is read; no key means no download |
| The address never comes from a server or lobby | the player's own `ALLEGIANCE_UPDATE_FEED` / `--update-feed`, otherwise the fixed official release |
| HTTPS, few hosts | at most five redirects, each checked: the same host, or GitHub's two download hosts |
| Nothing about the player is sent | no name, id, settings, cookies or program name in a request |
| No way out of the folder | plain names only, no links, no Windows device names, only file kinds the pack readers know |
| Limits | under 2 GiB a part, 100 parts, 100,000 files, 64 GiB unpacked; and never more than the signed manifest says |
| Free disk space | checked before the start, with the amount in the message; a disk that fills up leaves the old state |
| Install in one step | new folder, every file read again and checked, then the switch |
| The previous pack | deleted only after the new one was opened once; if the new one cannot be opened, the old one comes back |
| A folder named by hand | `ALLEGIANCE_REMODEL_PACK_PATH` always wins and is never written to or deleted |
| Little load | one thread that works at most half of the time; it never blocks a frame |
| Two copies of the game | only one of them writes |

## Proof

- **Tests:** 41 for the download (local server only) and 9 methods for the menu and the paths. They cover every case the brief lists.
  Three runs alone, all passed.
- **Large pack:** 300 MB in 600 files, 153 MB packed, 2 parts, from a server in its own process. Installed in 2.0 s with 1.3 s of processor time.
  Memory went from 75 MB to at most 105 MB. The packed parts never took more than 149 MB of disk. So it streams.
- **A run with real clicks** in the real game, two starts: offer, download, pause, go on, match with waiting line, go on inside the match, restart;
  the second start used the pack and showed the remodelled look. All checks passed.
- **Pictures** of every state, Classic and Modern, at 1280x720 and 3840x2160, with the main states in the Jet skin too: `/tmp/rp1-shots`
  (`<state>_<style>_<size>.jpg`; `sheet-*.jpg` show several together). The run with clicks: `/tmp/rp1-play-shots`. I looked at every state in both sizes
  and fixed what I found: in the Jet skin the offer's text touched its frame at 3840x2160, so it is shorter now.
- **The GitHub path** was checked once by hand with a public file of another project: the redirect goes to an allowed host, and part of a file can be asked for.
- **Tool:** `tools/remodel-pack` was run twice on one folder; only the signed `.json` differed. Without a key it refuses.

**Gate**

| Check | Result |
| --- | --- |
| Whole solution, with the browser projects | 0 warnings, 0 errors |
| Both new tools and `p1042-screen-proof` | build, 0 warnings, 0 errors |
| New tests three times alone | passed each time |
| One fast suite, 22,707 cases | **7 failed, none in RP1's tests.** All seven are known in `docs/TEST_FLAKES.md`. 37 tests were over the time limit, none of them new |
| Glossary links, list of port additions | both checks pass |
| Secrets, emails and home paths in the changed files | none found by a search; the publish guard itself reads only commits, so it was not run |
| **Android client** | **not built:** the Android workload is not installed here. It uses the same game library, which builds; the download is started only by the desktop program |

Five of the seven failures are picture checksums that differ on this machine in every sweep, with the same values as before. The asteroid test passed 6 of 6
alone. The shield test (`LiveShieldRegenBroadcastTests`) fails now and then: 1 of 15 with RP1 and 1 of 15 on the untouched base.

## How to publish a pack

The full text with commands is in `packaging/README.md`, "Publishing a remodel pack (RP1)".

1. Once: ship the public key with the game (see the top).
2. `remodel-pack build` turns the pack folder into parts, file list and signed manifest.
3. `remodel-pack check` unpacks everything and compares it, as the game does.
4. Once: make the release `remodel-packs` and mark it as a **pre-release**. Otherwise it becomes "latest" and hides the game's own release.
5. Upload the parts and the file list first and the `.json` **last**. From that moment players see the pack.
6. Start the workflow `remodel-pack-check` by hand. It downloads what is published and checks it; it cannot publish. It needs the repository variable
   `REMODEL_PACK_PUBLIC_KEY`. It has never run, because there is nothing to check yet.

## What a person has to try

- A real download from GitHub with a real pack, on Windows, macOS and Linux. Here only a local server with made-up packs was used.
- Pull the network cable, let the computer sleep, and quit in the middle of a download.
- Play a match after "go on now" on a slow line: is the game still smooth and the connection good?
- The change from the standard to the full pack and back with the real sizes, and the time the last check takes on a slow disk.
- Whether the words are clear, and whether the offer is in the right place.

## Claims in the brief that are not right

- "The feed address the updater already uses" is not the client's own setting. By default it comes from the **lobby**; only `ALLEGIANCE_UPDATE_FEED` and
  `--update-feed` are the player's. The packs use those two or the fixed official release, never the lobby.

## Seen on the way, not changed

- The release workflow's feed address ends in `feed-<system>-`, but the updater asks for `<address>/latest.json`; these do not fit together.
- A pack cannot hold a licence or readme text, because only models and pictures are allowed. If the real packs need one, the rule has to be widened.
- In the Ctrl+F6 panel the title and one older row run slightly over the right edge.
- In the Jet skin the progress bar is very dim, like that skin's volume bars. The numbers beside it are easy to read.
- `RP1_BRIEF.md` lies in the tree without being tracked; the publish guard refuses briefs, so leave it out of a commit.
