# MA-054: a chat channel hears about a game night

2026-12-24. When an operator publishes an event, the lobby can send one short message to a chat channel. It is off until the
operator sets an address. Nothing was sent to a real chat service in this task: every test uses a receiver on the same machine.

## Turn it on in three steps

1. Create an incoming webhook in your chat service and copy its `https` address.
2. Put `ALLEGIANCE_LOBBY_EVENT_MESSAGE_URL=<address>` in the private `.env` file beside the compose file. Outside Compose, set
   `Lobby__EventMessage__Url`.
3. Recreate the lobby: `docker compose up -d lobby`. Its log says `Event messages are on.`

The link in the message uses the lobby's public address, so `ALLEGIANCE_LOBBY_PUBLIC_URL` must be set too (`PUBLIC_HOST` on the
public host). The full operator text is in `docker/README.md`, "Event messages to a chat channel".

## An example message

```json
{
  "status": "published",
  "name": "Season opener",
  "start": "2026-11-05T19:00:00Z",
  "url": "https://lobby.example/events.html#event-4f0c…",
  "text": "New event: Season opener — 2026-11-05 19:00 UTC — https://lobby.example/events.html#event-4f0c…",
  "content": "(the same line as text)"
}
```

A cancelled event has `"status": "cancelled"`, a link to the event list, and the line
`Event cancelled: Season opener — 2026-11-05 19:00 UTC`.

## What was there before

- **There is no separate publishing step, and none was added.** `POST /api/events` stores the event and everyone can see it at once, so
  creating is publishing. `PUT` edits and `DELETE` cancels. All three need an operator account, as before.
- There is no page for managing events. Operators use the HTTP calls.
- An event's date and time are free text, as in native's event list (`Allegiance/src/WinTrek/zoneeventsscreen.cpp:26-55`: five strings
  and a list of files). The lobby has never stated a time zone.

## Choices

- **Times are read as UTC.** `2026-11-05` with `19:00`, `19:00 UTC` or `19:00 +02:00` works. Anything else (`20:00 CET`, `Friday`) is
  repeated as typed and `start` is `null`; the lobby does not guess.
- **Two names for the same line.** Slack and Mattermost read `text`, Discord reads `content`.
- **Little leaves the lobby.** Description, sign-up address, file list and account are not sent. The event's name is sent as typed, so
  an operator should not put a player's name in it. The readable line cannot call a whole channel (`@everyone`, `<!channel>`).
- **Deleting an event that has already started sends nothing.** That is tidying up, not a cancellation.
- **The queue is in memory.** A restart cannot repeat a message, but it can lose one that was still waiting. The log then says how many.
  At most 64 messages wait; more are dropped with a log line.
- **Three tries**, 5 s each, with pauses of 2 s and 10 s, then one log line with a reason such as `it answered 500`.
- **An unusable address turns the messages off** with one error line. The lobby still starts.
- **The address stays secret.** The lobby logs neither the address nor an exception text, because those name the host. Redirects are not
  followed, cookies and `HTTPS_PROXY` are not used, and the answer's body is not read.
- **Private receivers are refused** unless `ALLEGIANCE_LOBBY_EVENT_MESSAGE_ALLOW_PRIVATE=true`. The lobby connects to exactly the address
  it checked, so a changed DNS answer cannot get around this. Plain `http` works only for loopback and only with that setting.
- **The link opens the event list at the right row.** `events.js` marks the row and scrolls to it.

## Proof

`tests/Allegiance.Lobby.Tests/MA054EventMessageTests.cs`, 41 cases: publish, edit, cancel, restart, a receiver that hangs, one that
answers 500, one that redirects, a dead address, unusable addresses, private addresses, and the lobby's own start-up code.

- With a hanging receiver, the median publishing request must be within 0.5 s of one with messages off, while a single try hangs for 1 s.
- Every run with a receiver searches all log output, from Trace up, for the address. As a check, the address was logged on purpose once:
  8 tests failed. That change was taken back.

Gate: the solution builds with 0 warnings and 0 errors, all 269 tool projects build, the new tests pass 3 of 3 alone, and the config check
is clean without `--write`. One fast suite of 20,603 cases took 873 s on a machine shared with other sessions. All 373 lobby tests passed.
The suite as a whole reports FAIL:

- 2 tests failed: `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` at 1920, Classic and Modern. Both are known in
  `docs/TEST_FLAKES.md` with the same picture hashes. They were not rerun.
- 19 tests took longer than the suite's time limit. None is from this task, and they were not rerun.

## What is not covered

- **No real chat service has been tried.** The names `text` and `content` are the documented ones, but I found no document that says each
  service ignores the extra fields. Services that need another shape (for example Teams cards) need a small relay. Try it in a test
  channel first.
- **A message can arrive twice** if a receiver accepts it but answers too late, because the lobby then tries again.
- An event published while messages were off still gets a cancellation message if it is deleted after they are turned on.
- `docker compose config` and `docker inspect` print the address, like every other environment variable.
- .NET's built-in connection counters carry the receiver's host name (never the path with the key). The lobby does not publish any
  metrics, so this matters only if somebody attaches a tool to the process.
- `docker compose config` was not run: Docker is not installed on this machine. Both files were parsed by `tools/p1061-deploy-check.py`,
  which passes.
- The marked row was not looked at in a browser, as there is none on this machine. `events.js` was run against a small stand-in page:
  only the linked row is marked and scrolled to.
- Seen and left alone: the event table has five headings but six columns, because the sign-up column has no heading.
- `docs/plans/rust-server/ledger/config.csv` has no new rows. It lists the game server's options; the lobby's settings are not in it.
