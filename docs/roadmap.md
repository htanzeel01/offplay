# OffPlay — Status & Delivery Plan

> Execution companion to [plan.md](plan.md). Answers three questions at a glance: **what is done, what remains, and how the rest will be delivered.** Session-level detail lives in `OFFPLAY_MEMORY.md` (one folder up).
>
> Last updated: **December 7, 2026** · Test suite: **318 green** (Core 209 · Detection 60 · Store 49)

![OffPlay icon](offplay-icon.png)

## Headline

**The player does what it was imagined to do, and that now holds on three real series:** open any episode, and the folder plays to its end with full controls, *Skip Intro* and *Skip Credits* in the right places. Build **0.4.0** is committed and tagged `v0.4.0`. Build **0.5.0**, tagged `v0.5.0`, is the proof on real libraries, plus what running them shook out. Build **0.6.0**, tagged `v0.6.0`, gives the player a front door: it starts on a library of your series, and the episode you were in is one click away. Build **0.7.0** is where it passes the streaming players it was measured against: a picture under the pointer on the timeline, *Up next* as the credits start, *Skip Recap*, and the things a browser tab cannot do. It is tagged `v0.7.0`. Build **0.9.0** installs without admin rights, is in every video's *Open with*, keeps one window, updates itself from a folder, and asks at uninstall whether to keep your history. Build **1.0.0** is the release run: the whole QA checklist on three real series with the installed program, one blocker and four major defects found and fixed, no new features.

**1.0 is released: built, verified and tagged `v1.0.0`.** All four phases are built and their exit gates hold on the test library. 1.0 is installed on the owner's Windows account with the real setup. The clean-account run of M5 stays open by the owner's choice. Evidence: [qa/release-1.0-verification-2026-12-07.md](qa/release-1.0-verification-2026-12-07.md).

| Build | What it is |
| --- | --- |
| `v0.3.0` (tagged) | First preview. No controls, wrong skip markers. Do not use |
| `v0.4.0` (tagged) | Controls, keyboard, menus, correct detection, app icon. See [qa/fix-verification-2026-12-06.md](qa/fix-verification-2026-12-06.md) |
| `v0.5.0` (tagged) | Run on three real series (186 files); settings per series and per session; a series survives a renamed folder; ordering and file-identity fixes; a visible message when the data file cannot be opened. See [qa/m2-verification-2026-12-06.md](qa/m2-verification-2026-12-06.md) |
| `v0.6.0` (tagged) | The library: home screen with a series grid, *Continue watching*, offline posters, watched and in-progress badges, seasons and next-season continue, recent files, search. See [qa/m3-verification-2026-12-06.md](qa/m3-verification-2026-12-06.md) |
| `v0.9.0` (tagged) | Installer and updates: per-user setup, *Open with*, one window, updates from a folder, uninstall that asks about history, detection in its own process, an error report and a crash offer, merge and split in the library. See [qa/m5-verification-2026-12-07.md](qa/m5-verification-2026-12-07.md) |
| `v1.0.0` (tagged) | The release: the whole checklist on the installed program; a `v0.3.0` store keeps its history; credits that end early or a preview after them no longer stretch to the end (detector 5); a chapter with no length is not an intro; leaving inside the credits counts as watched; complete third-party notices. See [qa/release-1.0-verification-2026-12-07.md](qa/release-1.0-verification-2026-12-07.md) |
| `v0.7.0` (tagged) | Better than streaming: timeline pictures and section strips, *Up next* at the credits, *Skip Recap*, subtitle and audio adjustments per series, mini player, media keys and the Windows media overlay, screenshot, frame step, sleep timer, the window remembered; in the library, arrow keys, a name and a poster of your own, settings for a whole series. See [qa/m4-verification-2026-12-07.md](qa/m4-verification-2026-12-07.md) |

> **Correction, Dec 6, 2026.** Until this date this document said all four phases were complete and v1.0 had shipped. That was wrong: the roadmap in the source PDF is a diagram, the text extraction could not read it, and Phase 4 was reconstructed by guesswork. The diagram is now transcribed in [plan.md](plan.md#roadmap). Its Phase 4 is **Library and polish**, and none of it is built. The first build was tagged `v1.0.0`, then renamed `v0.3.0`, leaving `v1.0.0` free for the real 1.0.

Engineering note that holds the project together: the libmpv event pipeline was silently dead from the first spike until Dec 5 (this mpv build renumbers its event enum and reverses the `mpv_node` field order versus upstream). Everything below is verified against the **vendored** `client.h`, with the diagnostics log as a deterministic oracle.

## Phase scorecard

Scope and exit gates are quoted from the PDF's roadmap diagram.

| Phase | Scope (PDF diagram) | Exit gate (PDF diagram) | Status |
| --- | --- | --- | --- |
| 1 — MVP | libmpv in the shell · Folder playlist · Auto-next + countdown · Resume, watched state · *Still watching?* prompt | Binges a 24-episode folder in right order | ✅ Built · gate met: the last 24 episodes of a 32-episode folder, in order, untouched (each started near its end) |
| 2 — Skip markers | Chapter-based markers · Manual intro marking · Skip button · Auto-skip + Undo · Per-series settings | No wrong skips on the test library | ✅ Built · gate holds on three real series, nine folders |
| 3 — Auto-detection | Detection worker · Chromaprint matching · Confidence threshold · Credits detection · Background caching | Detects intros in most test series | ✅ Built · gate met: every opening found in the five folders that have one (131 of 131), nothing offered in the four that have none |
| 4 — Library and polish | Series library view · Posters, badges · Subtitle/audio memory · Next-season continue · Installer, updates | 1.0 release with installer and updates | ✅ Built: library view, posters, badges, subtitle/audio memory, next-season continue (0.6.0); the polish (0.7.0); installer and updates (0.9.0) · gate met by 1.0.0, installed with its setup and verified on three series, tagged `v1.0.0` |

"Test library" in the gates means the plan's 3–5 real series with messy file names. Three have been run: Dragon Ball Z (six folders, four naming styles, MKV and MP4), Dragon Ball (two MP4 folders named `001 Title`) and Dr. Stone (MKV with chapters, a scene before every opening) — 186 files in nine folders — plus the generated synthetic library. Results: [qa/m2-verification-2026-12-06.md](qa/m2-verification-2026-12-06.md).

## Road to 1.0

Five milestones, in order. Each ends in a build that is better to live with than the one before, and each has a gate that can be checked on the machine, not argued about. Sizes are working sessions like the Dec 6 one: **S** one, **M** two to three, **L** four or more.

| # | Build | Milestone | Gate | Size | Status |
| --- | --- | --- | --- | --- | --- |
| M1 | 0.4 | Trustworthy player | Every check of the regression script passes; markers match the hand-measured series | — | ✅ Done Dec 6 · tagged `v0.4.0` |
| M2 | 0.5 | Proven on real libraries | The PDF's gates for Phases 1–3 hold on three real series | M | ✅ Done Dec 6 · tagged `v0.5.0` |
| M3 | 0.6 | Library | From a cold start, resume any series in two clicks without opening Explorer | L | ✅ Done Dec 6 · tagged `v0.6.0` |
| M4 | 0.7 | Better than streaming | Every row of the streaming benchmark is met, plus the extras streaming cannot do | M | ✅ Done Dec 7 · tagged `v0.7.0` |
| M5 | 0.9 | Installer and updates | On a clean Windows account: install, double-click a video, it plays; 0.9.0 updates itself to 0.9.1 | M | 🟡 Built Dec 7 · gate met on this account; the clean-account run is open |
| — | 1.0 | Release | The full QA checklist passes on 3–5 series with no blocker or major defect open | S | ✅ Done Dec 7 · tagged `v1.0.0` |

### M1 · 0.4 — Trustworthy player (done)

What a viewer needs before anything else: it plays what was opened, keeps going, can be controlled, and never skips the wrong thing.

- Control bar, mouse, keyboard, speed / audio / subtitle / episode menus; a card with previous / replay / next / open wherever playback stops.
- Opens at the chosen file; plays to the end of the folder; *Still watching?* is a switch, off by default.
- Detection rebuilt and measured: *Skip Intro* arrives about 6 s after a never-seen episode starts; all 35 openings and credits found, never late by more than half a second. A second folder of the same series (32 episodes) came out complete as well.
- App icon; one data folder override (`OFFPLAY_DATA_DIR`) so tests never touch the viewer's store.
- Packaged as `dist\OffPlay-v0.4.0-win-x64.zip`; the packaged player passes the open and skip sections of the regression.

Gate evidence: all 67 checks of the regression script have passed — 65 in one whole run, and the other two (one bug: a double-click left the video paused) after the fix. What was and was not re-run after the last changes is listed in [qa/fix-verification-2026-12-06.md](qa/fix-verification-2026-12-06.md#not-covered).

Closed Dec 6: committed as `e009359` and tagged `v0.4.0`.

### M2 · 0.5 — Proven on real libraries (done)

One series is a demonstration, not proof. This milestone ran the player against the plan's "3–5 real series with messy file names" and fixed what that shook out.

| Work | Outcome |
| --- | --- |
| Run two more series through the worker and the regression script: one with a cold open before the intro, one with MKV chapters or MP4 files | ✅ Dr. Stone (chapters, openings 18 s to 369 s in) and Dragon Ball (MP4), plus four more Dragon Ball Z folders from other releases. Truth for Dr. Stone comes from its chapters rather than a stopwatch. Three things no test had: an opening later than the detector listened for; two episodes sharing a recap; names that start with the episode number |
| A 24-episode binge, untouched, on one of them | ✅ Season 4, episodes 116 to 139, 23 hand-overs. Each episode is started near its end |
| Per-series settings on the ⚙ card, and session-only toggles | ✅ *Changes apply to*: All series / This series / This session |
| A series identity that survives renaming or moving the folder (D-15) | ✅ A series is recognised by the files in it; settings, marked sections and track choice follow |
| Ordering edge cases: `E01E02`, `v2`, two shows in one folder, titles that start with a number (D-29) | ✅ A folder's names are read together |
| A visible message when the store cannot be opened (D-31) | ✅ On screen at the first video and on the ⚙ card |
| Stronger file identity (D-30) | ✅ 32 samples across the file join its two ends; 0.4.0's data moves over when a file is next opened |
| Undo on a key while the toast is up | ✅ U or Ctrl+Z |
| "Skip recap" where neighbours share a recap after the opening | ➡ Moved to M4. A recap is not audio that neighbours share at the same place, so this detector cannot find it; the one time it tried (two episodes, one recapping the other) it offered a wrong *Skip Intro*, now suppressed |

**Gate:** on three real series — right playback order in every folder; no wrong auto-skip in any episode; intro found in at least 80% of episodes of at least two of the three; a 24-episode binge completes untouched.

**Gate evidence** ([qa/m2-verification-2026-12-06.md](qa/m2-verification-2026-12-06.md)): all 186 files in nine folders in episode order; no marker over story in any of them, and none at all in the four folders whose files have no opening; 125 of 125 openings in Dragon Ball Z and 6 of 6 in Dr. Stone; the 24-episode run passed. Limits, stated there in full: the binge exercises hand-overs, not nine hours of video, and only two of the nine folders have per-episode times measured independently of the detector.

Closed Dec 6: committed and tagged `v0.5.0`.

### M3 · 0.6 — Library (done)

Phase 4's first half. Until this build the player started empty and needed a file from Explorer. This milestone gave it a front door.

| Work | Outcome |
| --- | --- |
| Home screen: the series you have added, as a grid | ✅ The player starts on it; the house button or **H** returns to it. A series is a folder, or a folder of season folders; folders are added by a button, by dropping one on the window, or on the command line, and a series also joins the first time one of its episodes is played. Nothing is copied or moved |
| *Continue watching* row: the episode you were on, with a progress bar; one click resumes | ✅ The episode stopped in, or the next one if it was finished; most recent series first |
| Posters | ✅ Offline: `poster.jpg` / `folder.jpg` (and `cover`, `fanart`, `backdrop`, `thumb`) if present, otherwise a frame from an early episode. No internet lookups |
| Watched and in-progress badges on series and on the in-player episode list | ✅ Also on every episode row of a series page, with the time left |
| Season list inside a series; *next-season continue* when a season folder ends | ✅ The next season is offered on the card after a season's last episode; with the setting on it follows by itself through *Up next*. Extras folders are never continued into |
| Recent files, and search across series names | ✅ Videos that belong to no series are listed and resume like episodes |
| Library scan in the background, at low priority, like detection | ✅ At start, when a folder is added, and on each return to the library |

**Gate:** start the player with no file; the last-watched episode is one click away and resumes at the right second; a second series is two clicks away; finishing a season's last episode offers the next season's first.

**Gate evidence** ([qa/m3-verification-2026-12-06.md](qa/m3-verification-2026-12-06.md)): on the packaged player, started with no file, an episode left at 15 s was the first *Continue watching* card and one click had it playing at 19 s; a second series played on the second click; after a season's last episode *Next season* was offered, and with the setting on it followed unasked. The whole regression passed on the package (107 checks, 25 of them new). The real folders were read correctly: `<library>\Dragon Ball Z Complete` as one series of 16 seasons and 291 episodes. Limits, stated there in full: the gate was checked on a library cut for the test; on the real series the library was scanned and looked at, not played from.

Left for later, and listed under M4: moving around the library with the arrow keys; correcting how a folder was read (merge, split, rename, choose a poster); settings that hold for a whole series across its seasons.

Closed Dec 7: committed and tagged `v0.6.0`.

### M4 · 0.7 — Better than streaming (done)

The owner's bar is "better than Netflix and the best anime sites". The controls matched them after M1; this milestone is where a local player beats them.

| Work | Streaming sites | Outcome |
| --- | --- | --- |
| Thumbnail preview while hovering or dragging the timeline | Have it. It was the one benchmark row still missing (UX-15) | ✅ A picture and the time under the pointer; about 290 pictures for a 24-minute episode, made in 10 to 19 s in the background and thrown away when the episode closes |
| Intro and credits drawn as segments on the timeline | Rare | ✅ Strips under the track: orange opening, pink recap, violet credits; the preview names the section |
| *Up next* appears when the credits start, with the countdown, instead of after the last frame | Netflix does this | ✅ Where the credits are trusted and run to the file's end; **Watch credits** keeps them. A setting, on by default |
| Subtitle delay, size and position; audio delay; all remembered per series | Rare or absent | ✅ Steppers in the Subtitles and Audio menus, and keys Z / X |
| Remember window size, position and fullscreen | n/a | ✅ |
| Mini player: small, always on top | Browser picture-in-picture | ✅ **I**: 480×270 in the corner of the screen, with its own small control bar |
| Media keys and the Windows media overlay (play/pause/next from the keyboard or headset) | Partial | ✅ Both, in the background too: the keys Windows passes on, and a place in Windows' media overlay with title, state and working buttons. No new package: written against Windows' own interfaces |
| Screenshot to file; frame step | Absent | ✅ Ctrl+S into `Pictures\OffPlay`; **.** and **,** |
| Sleep timer ("stop after this episode", "stop after 3 more") | Absent. Replaces the blunt *Still watching?* for people who want it | ✅ After this episode, after one to three more, or in 30, 60 or 90 minutes |
| Library, carried from M3: arrow keys on the home screen; merge, split or rename a series and choose its poster; *This series* settings that hold across its seasons | n/a | 🟡 Arrow keys, rename, own poster and series-wide settings are built. **Merge and split are not**: the library still reads folders as they are. Carried to M5 |
| "Skip recap" (moved from M2) | Netflix has it. Needs its own method. Button only, never automatic | ✅ By picture, not sound: frames in an episode's first minutes that were all shown in the episode before. Found in six of six sampled episodes of the Saiyan Saga: on the title card in three, 20 s early in one, and past the card in two (4.5 s and 33 s), where the episode repeats the close of the one before. One series measured |

**Gate:** every row of the benchmark table in the [QA report](qa/qa-report-2026-12-06.md) reads "present", and each extra above is checked in the regression script.

**Gate evidence** ([qa/m4-verification-2026-12-07.md](qa/m4-verification-2026-12-07.md)): all sixteen benchmark rows are built, the last being the timeline picture. Every extra that was built has checks in the regression script's new `polish` section (39 checks) or in `library` (10 more), and all 156 checks of the regression have passed on the packaged 0.7.0 (one needed a second run after a fault in the check itself was corrected). Limits, stated there in full: merge and split were not built; a real media key was not pressed, because it would also have reached the other players running on the machine (the two roads a key travels were checked instead); two of the sleep timer's choices were read in the code, not run; three benchmark rows built in 0.4.0 (the remembered track choice, dropping a file, the message when a file cannot play) have never had a check in the script; skip recap has met one series.

Closed Dec 7: committed and tagged `v0.7.0`.

### M5 · 0.9 — Installer and updates (built; clean-account run open)

Phase 4's second half, and its exit gate.

| Work | Outcome |
| --- | --- |
| Installer | ✅ Velopack (MIT): per user, into `%LOCALAPPDATA%\OffPlay`, no admin prompt; Start menu and desktop entries; `tools\package.ps1` makes the setup, full and delta packages next to the portable zip |
| File associations and *Open with* for video files | ✅ OffPlay is in every video's *Open with* and has a Default apps page; ⚙ opens it. Windows keeps the final choice (**Always**) for the user: no program may set itself as default |
| Single instance | ✅ A second file goes to the running window, which comes to the front |
| Updates | ✅ Looked for after start, fetched in the background, put in place at the next start (or **Restart now**); a switch on the ⚙ card. From a folder, the owner's choice for now; a share or a web address later is a one-line change |
| Detection as its own low-priority process | ✅ `OffPlay.Worker session`, below normal priority, cancelled and if need be ended with its helpers; in the player only if the worker is missing. Timeline pictures and the recap search still run in the player |
| Crash and error log the user can send; a "data folder" link in settings | ✅ ⚙ → OffPlay: version, updates, **Open data folder**, **Save an error report**; after a run that did not close, the next start offers the report |
| Uninstall that asks whether to keep watch history | ✅ Yes keeps the data folder, No deletes it; no answer keeps it |
| Code signing | **Decided: unsigned for now.** SmartScreen warns on the first run (the quick start says how to go on). Revisit when OffPlay goes to people other than the owner |
| Library, carried from M4: merge two folders into one series, or split one | ✅ Split into seasons and join again; add a series to another and separate again. Kept in the store (schema v8), nothing on disk changes |
| Regression checks for the three benchmark rows that have none | ✅ `app` (track choice kept, *Can't play*) and `drop` (a real drag from Explorer) |
| Write a screenshot off the window's thread | ✅ Checked: the controls answer while a picture is written |

**Gate:** on a clean Windows account — install without admin rights, double-click a video in Explorer, it plays in OffPlay with history intact after an update from 0.9.0 to 0.9.1, and uninstall leaves nothing behind unless asked.

**Gate evidence** ([qa/m5-verification-2026-12-07.md](qa/m5-verification-2026-12-07.md)): on this account, with a test copy that has its own id, folder and data, the whole cycle passed. It installed in 7 s without elevation. Windows listed it under *Open with*. The registered video type opened an episode in 3 s, and a second opened in the same window. 0.9.0 found and fetched 0.9.1 in the background and put it in place at the next start, with both resume points unchanged. Uninstall asked, kept the history on **Yes** and deleted it on **No**, and left no file, shortcut or registry entry either way. The whole on-screen regression, now 180 checks with the new `app` and `drop` sections and merge and split in `library`, passed on the packaged 0.9.0. Open, and stated there: the clean account (the owner chose this account for now), Explorer's own double-click (Windows keeps the default-app choice for the user), and installing the real `OffPlay` setup on this account.

### 1.0 — Release

No new features. The whole [QA checklist](qa/qa-checklist.md) is run on 3–5 real series with the installed build; every blocker and major defect is closed; the quick-start, licences and third-party notices are current; the commit is tagged `v1.0.0`.

**Gate (PDF, Phase 4):** *1.0 release with installer and updates.*

**Gate evidence** ([qa/release-1.0-verification-2026-12-07.md](qa/release-1.0-verification-2026-12-07.md)): the setup installed 1.0.0 on the owner's account in 9 s without elevation, and every test ran that installed program with a data folder of its own. The whole on-screen regression passed on the final build: 206 checks on Dragon Ball Z's Saiyan Saga, including a new `rows` section (19 checks) for checklist rows that had none, plus Dr. Stone, Dragon Ball and the 24-episode binge. Detection on all nine folders gave the counts of 0.5.0. Two code audits and the run found one blocker (a store from `v0.3.0` lost every resume point and watched mark, the owner's own among them) and four majors (leaving inside the credits kept an episode in progress; a preview after the credits was taken for credits; a chapter with no length could skip a whole episode; five components missing from the notices). All five are fixed and checked; three minors were fixed too, and nine are left open with the reason. Not covered, and stated there: the clean account, the real install's own update and uninstall, Explorer's double-click, 125% scaling.

Closed Dec 7: committed and tagged `v1.0.0`.

### Android — player first (built Dec 8, on branch `android/player`)

**Scope:** an APK with the Windows player's rules, chosen by the owner as "player first":
- folders in episode order;
- resume and watched;
- *Skip Intro* / *Skip Credits* from chapters and hand marks, auto-skip with Undo;
- *Up next*;
- touch controls;
- audio and subtitle choice per series.

The library and automatic detection come later. It is built from the same core, store and engine projects; the engine is libmpv for Android (mpv 0.42, FFmpeg 9.0).

**Evidence** ([qa/android-verification-2026-12-08.md](qa/android-verification-2026-12-08.md)): a script taps the real app on an Android 16 emulator and reads its log, its state line, the screen tree and screenshots. It runs 67 checks over 15 sections, including two real series from the owner's disk, and all 67 passed in the final run. Running it found five defects, all fixed:
- the app stopped responding, because the screen's thread waited on disk reads;
- *Back to folders* closed the app when the video came from the gallery;
- subtitles were never drawn;
- there was no track choice;
- there was no escape from a bad video chip.

Open: a real phone (the owner installs it), Android versions below 16, and merging into `master` at the owner's word.

**Dec 10: detection on the phone** ([qa/single-exe-and-android-detection-2026-12-10.md](qa/single-exe-and-android-detection-2026-12-10.md)). On the owner's phone, auto-skip did nothing. The reason was that their series have no chapters, and the phone had no detection. Detection now takes its audio and lengths through an `IAnalysisTools`:
- Windows keeps ffmpeg, ffprobe and fpcalc.
- The phone decodes with a second, windowless libmpv and fingerprints with a C# port of chromaprint. The port matches `fpcalc -raw` bit for bit on a real episode.

On the emulator the phone found the Saiyan Saga intro (0.0–109.7 s) and credits (from 1355.1 s), auto-skipped both, and analysed five episodes in about a minute with none failed. The end-of-file black/silence hint stays Windows only.

**Dec 10: one file to run on Windows.** `tools\package-single.ps1` makes `dist\OffPlay-v1.0.0-single\OffPlay.exe`: one self-extracting file, with detection as a second, windowless copy of itself. The installer build is unchanged.

## Phases 1–3 in detail

### Phase 1 — MVP

| Item | State |
| --- | --- |
| libmpv in the shell | ✅ Embedded via `wid`, hardware decoding, own control bar and keyboard |
| Folder playlist | ✅ Natural sort + episode parsing, a folder's names read together (number-first names, numbers in titles, double episodes, `v2`, two shows in one folder); starts at the opened file |
| Auto-next + countdown | ✅ *Up next* card with *Play now* / *Cancel*, countdown configurable. A file that will not play no longer ends the chain: the next one is offered |
| Resume, watched state | ✅ Stored per file hash. Shown since 0.6.0: on the library's cards and series pages and in the player's episode list |
| *Still watching?* prompt | ✅ A switch, off by default, so a folder plays to its end unasked |

Gate evidence: episode ordering is unit-tested and checked on all nine real folders (186 files); 24 episodes of Season 4 played in order to the end of the folder untouched, each started near its end.

### Phase 2 — Skip markers

| Item | State |
| --- | --- |
| Chapter-based markers | ✅ Tier 1: MKV chapters named Opening / OP / ED / Credits and variants. Exercised on Dr. Stone (`OP` / `ED` chapters): the skip lands at the chapter's end, and chapters outrank detection |
| Manual intro marking | ✅ Tier 2: mark once per series from the ⚙ card; the marks follow the series when its folder is renamed or moved. No per-episode offset |
| Skip button | ✅ Checked on real media: appears inside the section, lands at its end, gone afterwards |
| Auto-skip + Undo | ✅ Checked on real media: skips once, Undo returns to the start, and it is not skipped a second time. Undo is also on U and Ctrl+Z |
| Per-series settings | ✅ The ⚙ card writes to all series, to this series, or to this session only; a series with its own settings says so and can drop them |

### Phase 3 — Auto-detection

| Item | State |
| --- | --- |
| Detection worker | 🟡 `OffPlay.Worker analyze <folder> [--fresh] [--db <file>]`, plus an in-shell background task that starts at the episode on screen and works outward. Helper processes run at low priority. Still inside the player process (M5) |
| Chromaprint matching | ✅ Tier 3, rebuilt Dec 6: whole-window fingerprints with real frame times, every offset searched, each episode compared with up to four neighbours; the second audio track is tried where the first gives nothing two neighbours agree on. The opening is looked for in the first 40% of the episode (at most 10 minutes) |
| Confidence threshold | ✅ A section two neighbours place at the same spot is trusted for auto-skip (0.9 and up); one neighbour alone gets a button only (0.8 at most), and only in a folder of two: where more neighbours could be asked, a section just one of them confirms is not offered |
| Credits detection | ✅ Shared-audio credits (tier 3), running to the end of the file when nothing follows; trailing black/silence (tier 4, button only) where tier 3 finds none |
| Background caching | ✅ Schema v4: stamps carry the detector's version, so a build with a better detector looks again; a path-to-hash cache spares re-reading every file on each open |

Measured on the real series: the whole 35-episode folder in 73 s (was 13 to 15 min); intro end within 1.4 s on 31 episodes and 3.5 to 5.1 s early on four, never more than 0.45 s late; credits start within 0.65 s on all 35. A second folder of the same series (32 episodes, times not hand-measured): 32 of 32 openings and credits in 78 s. Table in [qa/fix-verification-2026-12-06.md](qa/fix-verification-2026-12-06.md). Seven more folders, and Dr. Stone against its chapters, are in [qa/m2-verification-2026-12-06.md](qa/m2-verification-2026-12-06.md).

## Open defects

None of the 32 defects of the [Dec 6 QA report](qa/qa-report-2026-12-06.md) is open. The four left for M2 are closed in build 0.5.0; what each still leaves is in the last column.

| ID | Defect | Closed by | Still true |
| --- | --- | --- | --- |
| D-15 | Manual marks, per-series settings and track memory were keyed by the folder path | A series is recognised by its files (schema v5) | A folder that is renamed *and* has every file replaced is a new series |
| D-29 | Ordering edge cases: `E01E02`, `v2`, two shows in one folder, titles with leading numbers | Folder-wide name reading | Names with no number at all fall back to natural sort |
| D-30 | An unfinished download could hash like the finished file | Samples across the whole file | A remuxed or re-tagged file is a new file; data from a file last opened by `v0.3.0`, or moved since 0.4.0 saw it, does not carry over |
| D-31 | A store that cannot be opened silently disabled resume, markers and settings | A notice on screen and on the ⚙ card | The player does not repair or replace the file; the viewer has to |

## How "done" is proven (verification standard)

1. **Unit and pipeline tests** — 318 green: pure logic (parsers, coordinators, store, matcher, consensus, track labels, library reading and progress, the recap finder) and the detection pipeline end to end on generated media with the real tools.
2. **Regression script** — `tools\qa\controls_cases.ps1` drives the real player through UI Automation and real input, in its own data folder, and prints PASS or FAIL per check.
3. **Log oracle** — the `offplay.log` `Skip markers` and `Detection` lines prove marker sources and analysis runs without pixels.
4. **Real-media accuracy** — detected markers against hand-measured times, per episode.
5. **Exit gates** — a build is cut only when 1–4 hold and the milestone's gate above is met.

## Dec 5, 2026 delivery record

This session was recorded at the time as "Phase 4". It is real work, but it belongs to Phases 2 and 3 plus a first step toward packaging.

| Delivered | Belongs to |
| --- | --- |
| Tier-4 detection: `blackdetect` + `silencedetect` tail analysis → `black_frame` credits markers, button only, lowest precedence | Phase 3, Credits detection |
| Per-tier analysis cache (schema v3 `analysis_done`) | Phase 3, Background caching |
| ⚙ card completed: auto-skip ×2, auto-next, first-episode rule, up-next countdown, still-watching N | Phase 2, settings (global values only) |
| Portable self-contained zip with bundled natives, licenses and quickstart | Step toward Phase 4, Installer |

## Dec 6, 2026 delivery record

| Delivered | Belongs to |
| --- | --- |
| First real-media QA run: 32 defects, 7 blockers ([report](qa/qa-report-2026-12-06.md)) | Verification |
| Control bar, mouse, keyboard, menus, idle card, track and volume memory, dark theme | Phase 1 (and Phase 4, subtitle/audio memory) |
| Folder flow: opens the chosen file, bare-number ordering, *Still watching?* as a switch | Phase 1 |
| Detection rebuilt: real frame times, all-offset matching, neighbour agreement, second-audio-track fallback, priority order, versioned stamps (schema v4), hash cache, low-priority helpers, worker `--db` / cancel / exit codes | Phase 3 |
| Skip flow: Undo survives marker rebuilds, no stale position on file change, a failed file offers the next one | Phase 2 |
| App icon; `OFFPLAY_DATA_DIR`; regression script with a skip section; two defects found by it and fixed (*Previous* closed the player; a double-click left the video paused) | M1 |
| Portable package `OffPlay-v0.4.0-win-x64.zip` | Step toward Phase 4, Installer |
| Build 0.4.0 committed and tagged `v0.4.0` | M1 closed |
| Seven more real folders through the detector and the order check; Dr. Stone measured against its chapters ([M2 verification](qa/m2-verification-2026-12-06.md)) | M2 gate |
| Detector version 4: opening searched in the first 40%; a section only one neighbour confirms is dropped when others could be asked | Phase 3 |
| Settings per series and per session on the ⚙ card; series identity by content (schema v5); Undo on U / Ctrl+Z | Phase 2 |
| Folder-wide episode parsing; file identity v2 with migration of 0.4.0's data; store-failure notice | Phase 1 |
| Regression script: `series` and `store` sections, `-Chain`, `-IntroStart`, `-AfterCredits`; worker `order` command. Three defects found on screen and fixed (store notice never shown; Skip button blinked on marker updates; Skip button over the settings card) | M2 |
| 24-episode binge passed; portable package `OffPlay-v0.5.0-win-x64.zip` | Phase 1 gate · step toward Installer |
| Build 0.5.0 committed and tagged `v0.5.0` | M2 closed |
| Library: folders read into series and seasons; store schema v6 (library folders, series, episodes, recent files) with progress read live from the player's own rows; background scan; posters from the folder or a grabbed frame | Phase 4, Series library view · Posters |
| Home screen, series pages, *Continue watching*, badges there and in the episode list, search, recent files, *Remove from library* with Undo; **H** and a Library button | Phase 4, Series library view · badges |
| Next season offered after a season's last episode, automatic with the setting on | Phase 4, Next-season continue |
| Regression script: `library` section (25 checks). The whole regression, 107 checks, passed on the packaged 0.6.0 ([M3 verification](qa/m3-verification-2026-12-06.md)); portable package `OffPlay-v0.6.0-win-x64.zip` | M3 gate · step toward Installer |
| Build 0.6.0 committed and tagged `v0.6.0` (Dec 7) | M3 closed |

## Dec 7, 2026 delivery record

| Delivered | Belongs to |
| --- | --- |
| Timeline pictures (one background pass over key frames), section strips, the preview under the pointer | M4 · benchmark row UX-15 |
| *Up next* at the start of trusted credits, with **Watch credits**; the sleep timer; the More menu | M4 |
| Subtitle delay, size and height and audio delay, per series; window position and size remembered; mini player; screenshot; frame step | M4 |
| Media keys in the background, and the player in Windows' media overlay (System Media Transport Controls, through the interfaces Windows ships) | M4 |
| *Skip Recap*: a recap finder that matches pictures against the previous episode, searched one episode ahead; store schema v7 (`recaps`, `series_looks`) | M4 · moved from M2 |
| Library: arrow keys, rename, a poster of one's own, settings stored for the series' root folder | M4 · carried from M3 |
| Regression script: `polish` section (39 checks) and ten more in `library`. All 156 checks of the regression have passed on the packaged 0.7.0 ([M4 verification](qa/m4-verification-2026-12-07.md)); portable package `OffPlay-v0.7.0-win-x64.zip` | M4 gate · step toward Installer |
| Build 0.7.0 committed and tagged `v0.7.0` | M4 closed |
| Velopack installer and update packages from `tools\package.ps1`; *Open with* and Default apps registration; single instance; updates from a folder with a switch; uninstall that asks about history | M5 · Phase 4, Installer, updates |
| Detection in its own process (`OffPlay.Worker session`); the worker's helpers no longer inherit its input | M5 · plan's worker design |
| ⚙ → OffPlay: version, updates, data folder, error report, default player; crash offer at the next start | M5 |
| Merge and split of series (store schema v8) | M5 · carried from M4 |
| Regression script: `app` and `drop` sections, merge/split in `library`, a screenshot timing check; install test on a test copy ([M5 verification](qa/m5-verification-2026-12-07.md)) | M5 gate |
| Build 0.9.0 committed and tagged `v0.9.0` | M5 built |
| 1.0 release run: the real setup installed on the owner's account; the whole checklist on the installed program; regression `rows` section (19 checks) and two more checks in `cancel` ([1.0 verification](qa/release-1.0-verification-2026-12-07.md)) | 1.0 gate |
| A `v0.3.0` store keeps its history (blocker); leaving inside trusted credits counts as watched; credits stretched over the last 10 s only (detector 5); chapters with no length ignored, titles matched the same in every language; hand mark and volume fixes; third-party notices complete | 1.0 |
| Build 1.0.0 committed and tagged `v1.0.0` | 1.0 released |

## Risk register (live)

| Risk | Mitigation in place / planned |
| --- | --- |
| Detection has met three series, not every series | Per-episode truth exists for two folders of nine. Each series a viewer adds is a new test: auto-skip stays off by default; every skip has Undo, on a button and a key; a section only one neighbour confirms is not offered |
| Skip recap has met one series | A button only, with no setting that skips a recap unasked; everything it skipped in the six episodes measured had been shown in the previous episode, but in two of them that reached past the title card (by 4.5 s and 33 s) |
| Wrong auto-skip erodes trust | Only sections two neighbours agree on may auto-skip; tier 4 is button-only forever; the first-episode rule is on by default |
| One copy | Everything through `v0.9.0` is committed and tagged, but the repository has no remote: this machine holds the only copy. **Decided Dec 7 by the owner: kept on this PC and in local git for now.** Accepted risk: a lost or broken disk loses the history; the installed program and its data are not affected |
| Native-binary licensing / CVE exposure | GPL-2.0-or-later alignment decided Dec 1; dependency notices shipped; keep `lib\` current with upstream security releases |
| Engine/API drift (the Dec 5 lesson) | Constants verified against the vendored `client.h`; any libmpv bump re-verifies the header |
| Plan drift (the Dec 6 lesson) | The PDF's diagrams are transcribed in plan.md; scope questions are settled against the PDF, not against earlier status notes |
| Updates need a place to publish | Decided for now: a folder (the project's `releases\`). Copies on other machines need a share or a web address; `update-source.txt` names it |
| Unsigned installer | SmartScreen warns until the build has a reputation; the quick start says how to go on. A certificate when OffPlay is handed to others |
| Installed only on this account | The gate's clean-account run is open; the owner makes the account, the run is the install test as written |
| Minor findings left open at 1.0 | Nine, from the two audits, listed with the reason in the [1.0 verification](qa/release-1.0-verification-2026-12-07.md#minor-findings-left-open). None loses data or skips story under the default settings |

## Key commits (audit trail)

`d093294` core scaffold · `fd2ac96` store schema v1 · `0c21283` libmpv spike · `3767261` auto-next + resume · `0286f06` chapter skips + Undo · `ab8bad3` settings card + manual marks · `7104063` tier-3 detection · `91beebc` fingerprint calibration + test library · `4828e6c` engine header fix · `df2624d` shell tier-3 wiring · `f085534` tier-4 detection · `5ca0398` portable packaging · `ed63a90` QA remediation · `b182192` overlay DPI fix (tag `v0.3.0`, first named `v1.0.0`) · `e009359` build 0.4.0 (tag `v0.4.0`) · `b9dc981` build 0.5.0 (tag `v0.5.0`) · `28f29dc` build 0.6.0 (tag `v0.6.0`) · `0bb8cbf` build 0.7.0 (tag `v0.7.0`) · `ea8e046` build 0.9.0 (tag `v0.9.0`)
