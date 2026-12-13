# OffPlay — fix verification, Dec 6, 2026

> What was changed after [qa-report-2026-12-06.md](qa-report-2026-12-06.md), and how each change was checked. This is build **0.4.0**: branch `fix/qa-blockers`, uncommitted, packaged as `dist\OffPlay-v0.4.0-win-x64.zip`.

## Result

All seven blockers from the QA report are fixed and checked in the real player on the real series. Open an episode anywhere in a folder: it plays from there to the end of the folder with nothing to press, *Skip Intro* shows up about six seconds into an episode the player has never seen, and auto-skip lands where the opening ends.

| Check | Result |
| --- | --- |
| Unit and pipeline tests | 188 of 188 green (Core 123, Detection 47, Store 18); 0 build warnings |
| Detection, Saiyan Saga (35 episodes, hand-measured times) | 35 of 35 intros and 35 of 35 credits found, all trusted for auto-skip; whole folder in 73 s |
| Detection, Namek Saga (32 episodes, no hand-measured times) | 32 of 32 and 32 of 32, all trusted; 78 s |
| Regression script, whole run, source build | 65 of 67; the two failures were one real bug, fixed (below) |
| Regression script, mouse and keyboard sections, after that fix | 21 of 21 |
| Regression script, open and skip sections, **packaged 0.4.0** | 14 of 14 |
| Still open | D-15, D-29, D-30, D-31 — planned in milestone M2 of the [roadmap](../roadmap.md#road-to-10) |

## Blockers

| ID | Was | Now | Checked |
| --- | --- | --- | --- |
| D-01 | No playback controls | Control bar: play/pause, timeline, −10 / +10, previous, next, mute, volume, speed, audio track, subtitles, episode list, fullscreen. Title strip with "18 of 35". Click pauses, double-click toggles fullscreen, wheel changes volume. Bar and pointer hide after 3 s without movement. Keyboard map below | Seen: buttons, mouse, keys, menus, hide sections |
| D-02 | A mid-folder open played file 1 | Plays the file that was opened | Seen: every run opens E018 as "18 of 35" |
| D-03 | Skip markers at about three times their real position | Markers within 1.4 s of the hand-measured opening end on 31 of 35 episodes, never more than 0.45 s late | Measured (table below); seen: *Skip Intro* lands at 111 s, opening ends at 110.5 s |
| D-04 | No *Skip Intro* until the whole folder was analysed (13–15 min) | The episode on screen and its neighbours are analysed first | Seen: button 7 s after launch, at 0:04–0:05 of the episode, on an empty store |
| D-05 | Black window after *Cancel*, *Stop* or the last file | A card with *Previous episode*, *Play again*, *Next episode*, *Open a video…* | Seen: chain and cancel sections |
| D-06 | *Still watching?* could not be switched off | A switch on the settings card, off by default | Seen: five episodes, no prompt |
| D-07 | `Show - 23.mkv` sorted after `Show - 35.mkv` | A number after a dash is the episode even when it looks like a resolution or frame rate | Unit tests |

## Detection, rebuilt

The old detector had one bug that explained the wrong times (D-03) and several design limits. What changed:

| Was | Now |
| --- | --- |
| `fpcalc` read only the first 120 s of each window; its frames were then spread over the whole window, stretching every time about 3.09× | The window length is passed to `fpcalc`; frame times use chromaprint's fixed step of 0.1238 s |
| Alignment was searched within ±10 s; a shared run longer than the limit was thrown away; "confidence" mostly measured length (D-14) | Every offset is searched. A section is a dense stretch of near-identical frames (6 bits of 32 or fewer apart), with edges trimmed to where the match is solid. A run over the limit is kept, button-only |
| One neighbour decided | Each episode is compared with up to four neighbours (+1, −1, +2, −2). Two that agree within 3 s make the section trusted for auto-skip; one alone gives a button and never an auto-skip |
| First audio track only | Where the first track gives no section two neighbours agree on, the second is tried (found on the Namek Saga, below) |
| The folder was analysed first file to last, markers written at the end (D-04) | Work starts at the episode being watched and moves outward; markers are written and shown per episode |
| Whole CPU for 13–15 min (D-09) | 73 s for 35 episodes at below-normal priority. The black/silence tier runs last, only where no credits were found, on key frames, one thread |
| Black/silence tier read four interleaved audio tracks and put *Skip Credits* up to 141 s early (D-08) | One audio track; a silence with no end is dropped. On both folders it wrote nothing, because credits were already found |
| A miss was remembered for good (D-10) | Stamps carry a detector version (now 3). Markers and stamps from other versions are discarded at start; manual marks and chapter markers are kept |
| Files added later were never analysed (D-13) | Each unstamped file is compared with its neighbours whether or not they are stamped |
| Every open re-hashed the folder (D-26) | Hashes are cached by path, size and modified time |
| Credits marker stopped at the end of the shared audio | Credits that end within 30 s of the end of the file run to the end, so *Skip Credits* goes straight to *Up next* |

### Accuracy on the Saiyan Saga

Compared with the hand-measured times in ground-truth-dbz-saiyan-saga.md (opening ends at 110.5 s, credits start at 1354.75 s).

| Measure | Result |
| --- | --- |
| Intro found | 35 of 35, all starting at 0:00, all trusted for auto-skip |
| Intro end, 31 episodes | Within 1.4 s of the measured end |
| Intro end, E004, E013, E015, E016 | 3.5 to 5.1 s early: these four openings differ from their neighbours' in the last seconds, so the shared audio really ends there |
| Intro end, latest | 0.45 s late: no story is skipped |
| Credits found | 35 of 35, all trusted |
| Credits start | Within 0.65 s on every episode |
| Wrong sections | None |

### Namek Saga

A second folder of the same series, run through the worker only; nobody has measured its times by hand, so this shows consistency, not accuracy. First pass: 32 intros and 31 credits, with **E048** getting only a 28-second, button-only intro and no credits. Its first audio track (English stereo) is a different mix from its neighbours': about 40% of frames match, against 99% for E047 and E049 with each other, while its second track (Japanese) matches fully. That led to the second-track rule above. After it: 32 of 32 and 32 of 32, all trusted, intro ends between 105.2 and 110.7 s, credits starts between 1354.1 and 1354.8 s. The Saiyan results did not move.

The fourteen other season folders on the test drive hold empty placeholder files. The worker reported each as unreadable, stamped none of them, and exited with code 2.

## Also fixed

| ID | Change | Checked |
| --- | --- | --- |
| D-11 | Skip button and Undo toast are cleared when an episode ends | Seen: skip section |
| D-12 | A file that fails to load shows a message and offers the next episode | Code only |
| D-16 | `hwdec=auto-safe`; the log names the decoder per file | Seen: `decoder: d3d11va` |
| D-17 | Settings card relaid; number boxes show their values; scrolls if the window is too short | Seen: settings-fullscreen.png |
| D-18 | Undo toast moved to the top centre, clear of subtitles | Seen: intro-skipped.png |
| D-19 | *Up next* and the title strip show a cleaned title | Seen: up-next.png |
| D-20 | Pressing *Play now* or *Next* resets the *Still watching?* streak | Code only; the streak rule itself is unit-tested |
| D-21 | Auto-skip toggles apply to the file that is playing; switching auto-next off cancels a running countdown | Code only |
| D-22 | First-episode rule treats names without a season as season 1 | Code only |
| D-23 | Late markers no longer hide a showing Undo toast or skip the same section twice | Seen: after Undo the intro is not skipped again |
| D-24 | Skip logic waits until the new file has loaded | Code only |
| D-27 | Closing the player waits for detection to stop; abandoned temp folders are cleared at start | Unit test (cancel leaves no temp folder) |
| D-28 | Worker: playback order, Ctrl+C, exit codes 0 / 1 / 2 / 3, `--db <file>` | Seen: both worker runs, and exit 2 on the placeholder folders |
| D-31 (half) | The store waits up to 5 s for a lock instead of failing at once | Unit test. The visible message for a store that cannot be opened is still open |
| D-32 | Tests for the detection pipeline, tool output parsing, long windows, multi-track files and mid-folder starts | 89 new tests since the QA report |
| new | Audio and subtitle choice remembered per series folder; volume and mute remembered | Audio switch seen; memory across restarts not re-tested |
| new | App icon on the window, the taskbar and the exe | Seen on the packaged exe |
| new | `OFFPLAY_DATA_DIR` moves the store and log; the regression script uses it, so a test run never touches the viewer's own data | Seen: every run below |

## Defects found while verifying, all fixed

| Found | Fix |
| --- | --- |
| **Pressing *Previous* closed the player.** The content hash now arrives before the file has loaded, and the resume seek was sent to the engine too early. Found by the regression script's first whole run | The seek waits for the file to load; engine commands sent from the UI log a failure instead of throwing; an unhandled error on the UI thread is logged and the window stays open |
| **A double-click went fullscreen and left the video paused.** The second click undid the pause twice. Found by the second whole run (the two failures above) | One toggle per click |
| One episode's first audio track shared too little with its neighbours (Namek E048) | Second audio track tried |
| The window could open with its control bar under the taskbar | Opens centred, clamped to the screen's working area |
| Speed, audio, subtitle and episode menus opened but drew nothing over the transparent overlay | Menus are drawn inside the overlay |
| In fullscreen the overlay's dark backgrounds washed out | The overlay stops one pixel short of the screen edge |
| The bar could stay up for good after a menu had been opened | Visibility is worked out from the pointer position and the open menu |
| Audio tracks titled "Stereo" read "English · Stereo · Stereo · AAC" | The layout is said once |

## Regression script

`tools\qa\controls_cases.ps1` drives the real player with Windows UI Automation and real mouse and keyboard input, in its own data folder, and prints PASS or FAIL per check. Logs: controls-cases.log, controls-cases-mouse-keys-rerun.log, packaged-0.4.0-skip.log.

| Section | Checks | Whole run (source build) |
| --- | --- | --- |
| Open | Opens E018 as "18 of 35"; Space pauses and resumes before any click | 3 of 3 |
| Bar buttons | Play/pause; +10; −10; timeline; volume; mute and unmute; next from 0:00; previous near the start goes back one and resumes where that episode was left | 13 of 13 |
| Mouse | Click pauses and resumes; wheel changes volume; double-click goes fullscreen and keeps playing; Esc leaves fullscreen | 5 of 6, then 6 of 6 after the fix |
| Keyboard | K, ← / →, Shift+→, ↑ / ↓, M, 5, ], F twice, N, P a few seconds in (restarts), P at the start (previous) | 13 of 14, then 14 of 14 after the fix (the failure was the paused state left by the double-click) |
| Menus | Speed, audio (4 tracks), subtitles, episode list (35 entries, jump), Esc and click-outside close, settings card | 11 of 11 |
| Auto-hide | Bar and pointer hide when idle | 2 of 2 |
| Skip | On an empty store: *Skip Intro* within 30 s of launch; lands at the opening's end; goes away; no *Skip Credits* before the credits; offered inside them; goes straight to *Up next*; nothing left on screen after the end; next episode starts by itself; auto-skip with Undo; Undo returns to the start; not skipped a second time | 11 of 11 |
| Folder to its end | Opened E031, touched nothing: E031 → E035 with four *Up next* cards, no *Still watching?*, then the idle card; *Play again* restarts E035 | 4 of 4 |
| Cancel | *Cancel* on *Up next*: nothing plays, *Next episode* is offered; N plays it | 3 of 3 |

The folder run starts each episode 8 s before its end with a 3 s countdown, as in the QA report.

## Keyboard map

| Key | Action |
| --- | --- |
| Space, K | Play / pause |
| ← / →, J / L | Back / forward 10 s (with Shift: 60 s) |
| ↑ / ↓ | Volume |
| M | Mute |
| F, F11 | Fullscreen |
| Esc | Close a menu or the settings card, dismiss an end card, leave fullscreen |
| N / P | Next episode / previous episode (P restarts the episode when more than a few seconds in) |
| S, Enter | Press the Skip button when it is showing; Enter also answers an end card |
| [ / ], Backspace | Slower / faster, normal speed |
| A / C | Next audio track / next subtitle track |
| 0–9, Home | Jump to that tenth of the episode, or its start |
| Ctrl+O | Open a video |

## Not covered

- **One series.** Both folders are Dragon Ball Z with the same opening. A series with a cold open before the intro, MKV chapters, or MP4/AVI files has not been run; that is milestone M2.
- **No full-length binge.** Five episodes ran to the end of the folder, each started 8 s before its end. The plan's 24-episode gate has not been run.
- After the last two changes (the double-click fix and the second-track rule), only the mouse, keyboard, open and skip sections were run again. The bar, menus, auto-hide, folder and cancel sections last ran on the build before them.
- The packaged build was checked on the open and skip sections only.
- Drag-and-drop, Ctrl+O and the *Open a video…* button were not exercised. Nor were the load-failure message (D-12) in the player, track and volume memory across a restart, or D-21, D-22 and D-24.
- An upgrade from a real `v0.3.0` store was not exercised in the player; the purge of old markers is unit-tested.
- One display (1920×1080 at 125%), one machine.

## Evidence

| File | What it shows |
| --- | --- |
| skip-intro.png | *Skip Intro* a few seconds into a never-seen episode |
| skip-credits.png | *Skip Credits* inside the credits |
| intro-skipped.png | The Undo toast after an automatic skip |
| control-bar-audio-menu.png | Control bar, title strip, audio menu, raised subtitles |
| episode-list.png | Episode list opened at the episode that is playing |
| settings-fullscreen.png | Settings card with the *Still watching?* switch, in fullscreen |
| up-next.png | *Up next* with the cleaned episode title |
| idle-after-last-episode.png | The card at the end of the folder |
| idle-after-cancel.png | The card after *Cancel* |
