# BR3: connect screen, nothing on the buttons and no rows under the text

Follows `CONNECT_SCREEN_BR2.md`. Two faults were left in the real pictures.

| Fault | Now |
|---|---|
| 1920x1080: the orange "missing pack" sentence lay on the button row and the password line touched the key hints. BR2 had left this size out on purpose; that was a mistake in its brief. | At every size the password block, the requirement line, the sentence, the details panel and the list stack above the buttons. Buttons and key hints did not move. |
| 800x480: list rows ran on behind the sentence | The list ends above the text. When it is longer than its place, the last row carries a note, "3-6 of 9". The list moves only as far as the selected row needs. |

- A tap now reads the same rows that were drawn (`ConnectScreenLayout.ListWindow`), so it cannot hit another one. It also no longer selects a row through the details panel.
- The desktop's server browser uses the same list. It has no mouse selection, so nothing else changes there; with few servers it looks as before.
- If the sentence would leave no room for even one row, it is cut with "...". That does not happen with the real font at 800x480.
- Pure functions: `ConnectScreenLayout.Window`, `LobbyBandLayout.FitTermsLines`. Tests: `BR3ServerListTests` (800x480 to 2400x1080, 1 to 40 servers, with and without password, sentence and details), and BR2's overlap test without its exceptions.
- Real client pictures were looked at for 800x480, 1280x720, 1920x1080 and 2400x1080 (`tools/ma042-terms-proof`, new pages `connect_many` and `connect_many_details`). They are not in the repository. No real phone was used.
