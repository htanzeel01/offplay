# OffPlay — 1.0 release verification

> Dec 7, 2026. Build 1.0.0 on branch `release/1.0`, installed on the owner's Windows account with the real setup (`OffPlay-win-Setup.exe`, pack id `OffPlay`). Evidence in evidence-2026-12-07-release/.

## Result

**Gate (roadmap, 1.0):** no new features; the whole [QA checklist](qa-checklist.md) run on 3–5 real series with the installed build; every blocker and major defect closed; the quick start, licences and third-party notices current; the commit tagged `v1.0.0`.

| Gate clause | Result |
| --- | --- |
| No new features | ✅ Only fixes, tests and documents since `v0.9.0` (listed [below](#defects-found-and-fixed)) |
| The whole checklist, installed build, 3–5 real series | ✅ Every row run or accounted for, [row by row](#the-checklist-row-by-row), on the program the setup installed in `%LOCALAPPDATA%\OffPlay\current`. Three series: Dragon Ball Z (Saiyan Saga for the whole regression, Season 4 for the 24-episode binge, six folders for order and detection), Dragon Ball (MP4) and Dr. Stone (chapters, a scene before the opening). Rows that need what this machine cannot give are named in [Not covered](#not-covered) |
| Every blocker and major defect closed | ✅ The run and two independent code audits found one blocker and four majors; all five are fixed and checked. Minor findings left open are listed with the reason |
| Quick start, licences, third-party notices current | ✅ Quick start describes 1.0; the notices now list every bundled component (five were missing) |
| Tagged `v1.0.0` | ✅ Committed and tagged Dec 7 at the owner's yes ("Yes, commit and tag") |

Two decisions by the owner shape this run (Dec 7): the repository stays on this PC in local git, with no remote ("keep it on my pc and local git for now"), and the clean-Windows-account run of M5 stays open. The owner chose to have the real OffPlay installed on this account, so it is: Start menu, desktop, *Open with*, Default apps, uninstall entry. Every test ran it with a data folder of its own; the owner's history in `%APPDATA%\OffPlay` was backed up first and never used by a test.

## The installed build

| Step | Result |
| --- | --- |
| `tools\package.ps1 -Version 1.0.0` | Setup, full package, a 212 KB delta from 0.9.0, the portable zip |
| `OffPlay-win-Setup.exe --silent`, from a shell without elevation | Installed in 9 s into `%LOCALAPPDATA%\OffPlay`; Start-menu entry and desktop shortcut; uninstall entry *OffPlay 1.0.0*; `OffPlay.Video` file type, *Open with* entries, Default apps registration, all pointing at the installed program. It did not start, so nothing touched the owner's data |
| Re-install after each fix (same version) | Exit 0 in 7 s; the installed files are byte for byte the new build |
| The owner's old *Open with* entry (`Applications\OffPlay.Shell.exe`, pointing at an old `dist` folder) | Saved to `offplay-data-backup-2026-12-07\` next to the repository, then replaced by the installed program's, as a real install should |

## Defects found and fixed

| # | Found by | Severity | Defect | Fix | Checked by |
| --- | --- | --- | --- | --- | --- |
| 1 | Detection and store audit (RB-04), confirmed on the owner's own store | **Blocker** | A store written by `v0.3.0` keeps its files under the old identity and no paths. 1.0 never matched them, so every resume point and watched mark of such a store was lost on first start. The owner's store is one of these (schema 3: 6 resume points, 7 watched) | A file with no remembered path is looked up under its old identity too, but only where a file of exactly its size was stored that way, so the extra read is rare | Two store tests; a copy of the owner's store opened in the installed 1.0: Saiyan E001 resumed at its old 0:23 |
| 2 | Playback audit (RB-03) | Major | Leaving an episode inside its credits (Next, H, closing) left it "in progress" with a resume point in the credits; only 95% counted as watched, and the Saiyan credits start at 93% | Inside trusted credits that run to the end of the file also counts as watched, as *Up next* at the credits already did | `rows`: Next from inside the credits → watched, no resume point |
| 3 | Detection audit | Major | Detected credits ending up to 30 s before the end of the file were stretched to the end. A next-episode preview after them was taken for credits, so *Up next* at the credits (on by default) cut it off. Measured: Dr. Stone has an 18 s preview after two of its endings; the four DBZ releases have at most 4.9 s of copyright card and black | Stretched over the last 10 s only. Detector version 5, so stores look again | Unit test; detection on all nine folders again (same counts; Dr. Stone E19 and E24's credits now stop before their preview) |
| 4 | Detection audit | Major | A chapter named *Opening* with no length (a template left in an episode without one), or an opening as the last chapter, became a trusted intro running to the end of the file: the whole episode would be skipped | Chapters with no length are ignored; only a final *credits* chapter runs to the end | Two unit tests |
| 5 | QA run | Major (documents) | The third-party notices missed five bundled components: HarfBuzz, ANGLE (`av_libglesv2.dll`), SQLitePCLRaw, Tmds.DBus.Protocol, MicroCom. Also a note that the GPL asks for the exact source to go with the binaries when OffPlay is handed to anyone else | Added | Compared with every file in the installed program |
| 6 | Detection audit | Minor | Chapter titles were matched with the language of Windows (Turkish *İ*) | Matched the same everywhere | Unit test |
| 7 | Playback audit | Minor | *Start here* for a hand mark carried into the next episode | Forgotten when another episode loads | Code |
| 8 | Playback audit | Minor | **Restart now** (an update) did not save a volume change | Saved first | Code |

Test faults found by the run, fixed in the script and not in the player: the version checks expected `0.9`; the drop check was spoiled by another window (an Explorer that opened maximised, then this chat's window) lying over the player; the new credits check pressed Next while the control bar was hidden; nothing pressed **Play now** (AN-03 had no scripted check; one is added).

## Detection and order on every real folder

The installed worker, each folder analysed from nothing into a scratch store (`OffPlay.Worker analyze <folder> --fresh --db <file>`, then `order`). Same as build 0.5.0 in every count.

| Folder | Files | In episode order | Intros | Credits | Trusted (auto-skip) | Time |
| --- | --- | --- | --- | --- | --- | --- |
| DBZ · 01 Saiyan Saga | 35 | ✅ | 35 | 35 | all | 85 s |
| DBZ · 02 Namek Saga | 32 | ✅ | 32 | 32 | all | 86 s |
| DBZ · Season 4 | 32 | ✅ | 32 | 32 | all | 116 s |
| DBZ · Season 5 | 26 | ✅ | 26 | 26 | all | 59 s |
| DBZ · Android Saga (no opening in the files) | 14 | ✅ | 0 | 0 | — | 37 s |
| DBZ · Imperfect Cell Saga (no opening) | 13 | ✅ | 0 | 0 | — | 34 s |
| Dragon Ball · 01 Emperor Pilaf Saga (no opening) | 13 | ✅ | 0 | 0 | — | 46 s |
| Dragon Ball · 02 Tournament Saga (no opening) | 15 | ✅ | 0 | 0 | — | 52 s |
| Dr. Stone S1 | 6 | ✅ | 6 | 6 | all | 23 s |

**Against the times measured by hand** (Saiyan Saga, all 35): credits start within 0.65 s on all 35; the intro's end within 1.5 s on 31, and 3.5–5.1 s early on four, whose own opening differs in its last seconds (as in every build since 0.4.0: the skip lands a few seconds before the opening's last frame, never in the story). **Dr. Stone against its chapters:** the opening's start within 0.5 s, as in 0.5.0.

Run twice: on the first 1.0 candidate, and on the final build with detector version 5. Both gave the counts above; the only difference is Dr. Stone E19 and E24, whose credits now end at 1423.0 and 1423.5 s, before their 18-second preview, instead of at the end of the file.

## On-screen runs

`tools\qa\controls_cases.ps1` on the installed `OffPlay.Shell.exe`, each run with its own data folder.

**On the final build** (with every fix):

| Run | Folder | Sections | Result |
| --- | --- | --- | --- |
| The whole regression | DBZ · Saiyan Saga | all 16: skip 11, series 10, chain 5, keys 15, firstkey 3, buttons 14, mouse 7, menus 12, hide 3, store 4, cancel 5, library 45, polish 40, app 12, drop 1, **rows 19** (new) | **206 of 206** |
| Opening after a scene, preview after the credits | Dr. Stone | `skip -IntroStart 118 -AfterCredits 17` | 10 of 10 |
| Controls and a chain on MP4 files | Dragon Ball · Emperor Pilaf Saga | `firstkey, buttons, keys, chain` | 37 of 37 |
| 24-episode binge | DBZ · Season 4 | `chain -Chain 24` | 5 of 5 |
| A copy of the owner's `v0.3.0` store | Saiyan E001 | opened once | Resumed at its old 0:23 (before the fix: from 0:00, its history left behind) |

**On the first 1.0 candidate** (before the fixes): the whole Saiyan regression 182 of 185; the three misses were the test's (version text, a window over the player), each fixed and passed on a re-run. Dr. Stone 10 of 10, Dragon Ball 37 of 37, Season 4 5 of 5.

`rows` is new in 1.0. It covers the rows of the checklist that had been checked only on the v0.3.0 preview with the old harness, or never by script: closing during analysis, detection load and caching, a switch flipped mid-episode, the first-episode rule, a hand-marked intro, auto-next off, the countdown's length, *Still watching?*, every setting across a restart, and the credits fix. Its first run was 18 of 19, and the miss was the check's own (Next pressed while the control bar was hidden). `cancel` gained **Play now** and auto-skip credits.

Unit tests: **318 green** (Core 209 · Detection 60 · Store 49), six more than 0.9.0, all for the fixes; build with 0 warnings.

## The checklist, row by row

Every row of [qa-checklist.md](qa-checklist.md), with what checked it in this run. ✅ passed in 1.0 · 🟡 passed with a remark · ⬜ not run in 1.0, with the reason. Section names refer to `controls_cases.ps1`; "Unit" is the 318-test suite.

**PL — Folder playlist**

| Row | Result | How |
| --- | --- | --- |
| PL-01 | ✅ | `order`: all 35 in episode order; `chain` played E031–E035 in order to the end |
| PL-02 | ✅ | Every on-screen section opens E018 ("opens the file that was chosen"); Next goes to E019 (`buttons`) |
| PL-03 | ✅ | `order` on all nine folders: 186 files, each folder strictly ascending |
| PL-04 | ✅ | Code (the scanner keeps video extensions only); unchanged since 0.4.0 |
| PL-05 | ✅ | `order` on the two Dragon Ball folders (`001 Title`, 28 files) + unit |
| PL-06 | ✅ | Unit |

**AN — Auto-next**

| Row | Result | How |
| --- | --- | --- |
| AN-01, AN-02 | ✅ | `chain` (5 untouched on Saiyan, 5 on Dragon Ball), `cancel` |
| AN-03 | ✅ | `cancel`: **Play now** starts the next episode at once (check added for 1.0; before, nothing pressed it) |
| AN-04 | ✅ | `cancel`: after **Cancel** nothing plays; the idle card offers Next, and N plays it |
| AN-05 | 🟡 | As the 24-episode binge below (AN-13) and E031–E035 on Saiyan. All 35 Saiyan episodes back to back, untouched, were not run: each binge episode starts 8 s before its end, so it is the hand-overs that are tested |
| AN-06 | ✅ | `rows`: the prompt after two automatic episodes; **Continue** goes on; **Stop** ends there |
| AN-07 | ✅ | `chain`: with the switch off, no prompt in 23 automatic episodes; the switch survives a restart (`rows`, ST-01) |
| AN-08 | ✅ | `chain`: after the last episode, Play again and Previous, no Next; Play again starts at 0:00 |
| AN-09 | ✅ | `rows`: auto-next off, the episode ends and nothing follows |
| AN-10 | ✅ | `polish`: *Up next* when the credits start; `skip`: *Skip Credits* goes straight to *Up next* |
| AN-11 | ✅ | `app`: a file of random bytes says *Can't play* and the next episode follows |
| AN-12 | ✅ | `library`: *Next season* offered; with the setting on, it follows by itself |
| AN-13 | ✅ | DBZ Season 4, `chain -Chain 24`: 116 to 139 in order, 23 *Up next* hand-overs, nothing pressed |

**RW — Resume and watched**

| Row | Result | How |
| --- | --- | --- |
| RW-01 | ✅ | `buttons` (back to a left episode resumes there), `library` (one click resumes), `rows` (closed at 0:18, stored 18.0) |
| RW-02 | ✅ | `polish` (left at the credits: watched, no resume point); `rows` (Next from inside the credits; the 1.0 fix) |
| RW-03 | ✅ | `library`: a cold start shows *Continue watching*; one click resumes |
| RW-04 | ✅ | Unit; `series` (a renamed folder keeps its settings) |
| RW-05 | ✅ | `library`: the episode list and rows mark watched episodes |
| RW-06, RW-07 | ✅ | Unit |
| RW-08 | ✅ | Unit; a copy of the owner's own `v0.3.0` store (the 1.0 blocker) |
| RW-09 | ✅ | `rows` |

**SK — Skips**

| Row | Result | How |
| --- | --- | --- |
| SK-01 | ✅ | `skip`: *Skip Intro* on a first open, long before the folder is analysed (Saiyan and Dr. Stone) |
| SK-02 | ✅ | `skip`: lands at the opening's end |
| SK-03 | ✅ | `skip`: auto-skip, *Undo* back to the start, not skipped again |
| SK-04 | ✅ | `rows`: E001 offers the button and is not skipped; with the rule on it is |
| SK-05 | ✅ | `skip`: Saiyan straight to *Up next*; Dr. Stone to its preview, then *Up next* |
| SK-06 | ✅ | `cancel`: auto-skip credits reaches *Up next* (check added for 1.0) |
| SK-07 | 🟡 | CLI against the hand-measured times: credits within 0.65 s on 35 of 35; the intro's end within 1.5 s on 31, 3.5–5.1 s early on four (the row asks ±2 s). Unchanged since 0.4.0 and judged minor: the skip lands inside the opening's last seconds, never in the story |
| SK-08 | ✅ | Confidence 1.00 on every trusted section in the four DBZ folders and Dr. Stone |
| SK-09 | ✅ | `rows`: an intro marked by hand in E002 is offered in E003 and lands at its end; **Clear** removes it |
| SK-10 | ✅ | `rows`: auto-skip switched on inside the opening skips it at once |
| SK-11 | ✅ | Dr. Stone `skip -IntroStart 118 -AfterCredits 17`: 10 of 10 |
| SK-12 | ✅ | CLI: nothing in the four folders without an opening |
| SK-13 | ✅ | Unit |
| SK-14 | ✅ | `series`: U takes the skip back |
| SK-15, SK-16 | ✅ | Unit (new for 1.0); SK-16 also on Dr. Stone by CLI |

**DT — Detection**

| Row | Result | How |
| --- | --- | --- |
| DT-01 | ✅ | `rows`: while 33 episodes were analysed, 15 s of video played in 15 s. All cores were 84% busy on average (22% with the analysis done), at below-normal priority, so the picture kept up |
| DT-02 | ✅ | `rows`: closed 14 s in; what was done was kept and not done again |
| DT-03 | ✅ | `rows`: a third open analyses nothing |
| DT-04 | ✅ | The 20 sections the player found during the runs (all six Dr. Stone episodes, four Saiyan) are identical to the command-line worker's: same start, end and confidence |

**ST — Settings**

| Row | Result | How |
| --- | --- | --- |
| ST-01 | ✅ | `rows`: six switches and two numbers changed on the card, the same after a restart |
| ST-02 | ✅ | `rows`: a 6-second countdown started the next episode after 6.5 s |
| ST-03, ST-04, ST-05 | ✅ | `series` |

**UX — Against the streaming benchmark**

| Row | Result | How |
| --- | --- | --- |
| UX-01 … UX-05, UX-09, UX-10 | ✅ | `buttons`, `mouse`, `keys`, `firstkey` (Saiyan and Dragon Ball) |
| UX-06, UX-07, UX-08 | ✅ | `buttons` (next / previous), `menus` (episode list, audio and subtitle tracks) |
| UX-11 | ✅ | The title strip read in every section ("18 of 35 · …") |
| UX-12 | ✅ | `hide` |
| UX-13, UX-16 | ✅ | `app` |
| UX-14 | ✅ | `drop` (a real drag from Explorer), `library` (recent files); *Open with* registered by the real install (opening through it was run on the M5 test copy) |
| UX-15 | ✅ | `polish` |

**LB — Library**

| Row | Result | How |
| --- | --- | --- |
| LB-01 … LB-13 | ✅ | `library`, 45 checks |
| LB-14 | ✅ | Seen in this run's log: playing a Saiyan episode added *Dragon Ball Z* to the library by itself |
| LB-15, LB-16 | ✅ | Code, unchanged since 0.6.0 |
| LB-17 | ✅ | Unit |
| LB-18 | ✅ | The same log line: *Dragon Ball Z*, 291 episodes, as one series; scans of 0.0–0.1 s |

**PO — Polish**

| Row | Result | How |
| --- | --- | --- |
| PO-01 … PO-12, PO-14, PO-16 … PO-21 | ✅ | `polish` (40 checks) and `library` |
| PO-13, PO-15, PO-22 | ✅ | Code / unit |

**IN — Installer, updates, the app**

| Row | Result | How |
| --- | --- | --- |
| IN-01 | ✅ | The real setup, this account: no elevation, 9 s, Installed apps, Start menu, desktop |
| IN-02 | ⬜ | The real install's first start from the Start menu is left to the owner: it opens the owner's own data. Run on the M5 test copy |
| IN-03, IN-04 | 🟡 | Registration checked on the real install (file type, *Open with*, Default apps, all pointing at it); opening through it was run on the M5 test copy |
| IN-05 | ✅ | `app`: a second file goes to the running window |
| IN-06, IN-07 | 🟡 | Run in M5 (0.9.0 → 0.9.1 on the test copy). Not repeated: the real install would have to update itself, which means a 1.0.1 |
| IN-08 … IN-10 | ⬜ | Uninstalling the real install was not done: the owner keeps it. Run in M5 on the test copy, both answers |
| IN-11 | ⬜ | The clean Windows account: left open by the owner's choice |
| IN-12 … IN-15 | ✅ | `app`, 12 checks (version *1.0.0, installed*; *OffPlay is up to date*) |
| IN-16 | ✅ | `library`: split, join, merge, separate |
| IN-17 | ✅ | Unit; and a copy of the owner's schema-3 store upgraded to 8 by the installed 1.0 |

**RB — Robustness**

| Row | Result | How |
| --- | --- | --- |
| RB-01 | ✅ | `rows`: the place kept; no worker, ffmpeg or fpcalc left; `polish`: no timeline pictures left |
| RB-02 | ⬜ | Display scaling at 125% would change a Windows setting; not done. Last run on v0.3.0 (the overlay fix of that day is in every build since) |
| RB-03 | ✅ | Independent audit of the playback flow: no blocker, one major (fixed, #2 above), seven minor ([below](#minor-findings-left-open)) |
| RB-04 | ✅ | Independent audit of detection and store: three majors (the blocker #1, #3, #4, fixed), four minor |
| RB-05 | ✅ | 318 unit tests green (Core 209 · Detection 60 · Store 49); build with 0 warnings |
| RB-06 | ✅ | `store` |

## Minor findings left open

From the two audits, judged minor and left for after 1.0. None loses data or skips story under the default settings:

| Finding | Where | Why it can wait |
| --- | --- | --- |
| A file that ends early (a truncated download, a drive that drops) is marked watched | Player: end of file | mpv reports an end of file, not an error; rare, and the file is broken anyway |
| An automatic credits skip to the very end shows its *Undo* for a moment only | Player | *Up next* follows, and Previous brings the episode back |
| A late resume can be overtaken by auto-skip intro when a file's path is new to the store (moved folder) and hashing is slow | Player | Needs auto-skip on, a moved folder and a slow disk at once; not reproduced |
| Engine events carry no file identity: an episode's end posted just before a switch could act on the next | Player | A window of a few milliseconds |
| A second start during the few seconds of shutdown is dropped | Single instance | Start it again |
| **Restart now** (an update) ends the program without the rest of the normal close: timeline pictures stay until the next start, helpers are not cancelled | Updates | The place and now the volume are saved first; the leftovers are cleared at the next start |
| One file seen in another folder first can move a folder's series (marks, settings) to that one | Store | Needs a file played from one folder, then moved into another series |
| The worker's file list is written on the window's thread: a folder of hundreds of episodes and a worker slow to start could stall the window briefly | Player | Not seen with folders of up to 35 |
| In a series of shorts (under 5 minutes) whose opening is longer than its ending, the opening can be taken for credits | Detection | No such series in the test library |

## Not covered

- **A clean Windows account** (M5's gate): left open by the owner's choice. The real install ran on the owner's account; the full install, update and uninstall cycle ran in M5 on a test copy.
- **The real install's own update, uninstall and first start**: update needs a 1.0.1; uninstalling would take the owner's install away; the first start opens the owner's data, which no test touches. All three ran on the M5 test copy.
- **Explorer's own double-click**: Windows keeps the default-app choice for the user. OffPlay is in *Open with* and Default apps.
- **Display scaling at 125%** (RB-02): would change a Windows setting.
- **The binge is hand-overs, not hours**: each episode of the 24 starts 8 s before its end.
- **Per-episode truth** exists for two folders (Saiyan by hand, Dr. Stone by chapters); the others rest on agreement between neighbours and on the counts.
- **No backup**: the repository has no remote. The owner's decision for now; a lost disk loses the history (the installed program and its data are not affected).
