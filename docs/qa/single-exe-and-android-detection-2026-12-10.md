# One-file Windows program, and intro detection on Android: verification

> Dec 10, 2026. Branch `android/player`, on top of `a6f3aa7`. Two requests from the owner, after installing the Android APK on their phone: "the auto-skip functions are not working even if i select them", and "make the offline player in desktop as 1 simple application that can just be run".

## 1. Android: auto-skip did nothing

**Cause.** Auto-skip worked as built; it had nothing to skip.

The phone app ("player first", Dec 8) knew where an intro or credits were from two sources only:
- the file's chapters;
- a hand mark.

On Windows, a third source finds them: comparing the audio of neighbouring episodes (ffmpeg and fpcalc). That was left out of the phone app. The owner's library has no usable chapters except Dr. Stone; this was checked on every folder on `<library>`, and none of the Dragon Ball folders has any. So on the phone, *Skip intros automatically* had nothing to act on, and no *Skip Intro* button appeared either.

**Fix: the phone now finds intros and credits itself, the same way Windows does.**

| Piece | What it is |
| --- | --- |
| `OffPlay.Detection/AnalysisTools.cs` | Detection asks an `IAnalysisTools` for a file's length and the fingerprint of a stretch of one audio track. Windows keeps its programs (`ProcessAnalysisTools`: ffprobe, ffmpeg, fpcalc); nothing else in detection changed. |
| `OffPlay.Detection/Chromaprint.cs` | A C# port of chromaprint's default fingerprint (the one `fpcalc -raw` prints). A phone cannot start programs such as fpcalc. |
| `OffPlay.Engine/MpvAnalysisTools.cs` | A second, windowless libmpv decodes the stretch asked for, as fast as it can, into a mono 11025 Hz WAV (its PCM output). It checks the audio track it got is the one asked for; the port fingerprints it. |
| `OffPlay.Android/PlayerActivity.Detection.cs` | When a folder opens, its analysis starts at the episode on screen and moves outward. It runs on background-priority threads; the engine's decoding threads inherit that priority. What it finds goes into the store, and the episode on screen picks it up at once. It restarts from the new episode when the viewer moves on, and stops when the player closes. |

The end-of-file black/silence hint (a credits *button* only, never an auto-skip) still needs ffmpeg's filters, so the phone does without it.

**Evidence, on Windows** (`tests/OffPlay.Detection.Tests`):

| Check | Result |
| --- | --- |
| The port against `fpcalc -raw`, same WAV: 5 minutes of a real DBZ episode (E005) | 2402 of 2402 frames, **100.000% of bits the same** |
| The same, on 90 s of synthetic music | 705 of 705 frames, 100.000% |
| The engine's decode against ffmpeg's, both fingerprinted (AAC, 48 kHz stereo; from 0 s and from 37.5 s) | 100.00% and 99.99% of bits; same frame count; no offset |
| Both ways over five real Saiyan Saga episodes | **The same intro and credits in every file, to the tenth of a second**: intro 0.0–107.5/109.6/109.7 s, credits from 1355.1–1355.6 s, every one trusted for auto-skip. Windows took 19 s, the engine's way 41 s. |

The five episodes are reduced copies: the real audio tracks with a 320-pixel picture, made in the session's scratch folder. `<library>` is only read.

**Evidence, on the Android 16 emulator** (new section `detect` in `tools/qa/android_cases.ps1`):

The run starts from a fresh install with auto-skip on and opens episode 2 of the five. Results:
- Detection starts at episode 2 of 5.
- It finds the intro **0.0–109.7 s**, trusted. The opening was measured by hand to end at 110.5 s.
- The episode is **auto-skipped to 109.7 s**, with *Skipped intro* and Undo.
- The credits are found at **1355.1 s**; measured by hand, they start at 1354.75 s. They are auto-skipped, and episode 3 follows.
- The folder is done in about a minute: "analysed 5, failed 0".
- Episode 1, the season's first, offers *Skip Intro* and does not skip by itself (the first-episode rule, as on Windows).

The whole Android regression ran again on the final APK: 75 of 77 checks passed. The two that failed were the intro auto-skip and its Undo. The app had skipped the intro: its log shows `Auto-skip intro: 0.0 -> 109.7 s`. Detection finished while the script was still opening the episode, and the script's last log clearing erased that line. The script now opens that episode without clearing the log afterwards. It also no longer waits 20 s for a load count from a process that has been stopped. The `install` and `detect` sections, run again: **13 of 13 passed**, including the intro auto-skip with *Skipped intro* and Undo, and the next episode after the credits.

The real-episode section still plays 1080p DBZ and Dr. Stone in real time with the processor decoder while detection runs: 0.95× and 1.05×.

Note for the owner: in a season's first episode the intro is only offered, not skipped by itself, unless *Skip the intro in a season's first episode too* is on. This is the same rule as on Windows.

## 2. Windows: one file to run

`tools\package-single.ps1` → `dist\OffPlay-v1.0.0-single\OffPlay.exe`, about 224 MB. It holds:
- the player;
- the .NET runtime;
- libmpv;
- ffmpeg, ffprobe and fpcalc.

There was a separate worker program for detection (`worker\OffPlay.Worker.exe`). It is now a second copy of the same file, started with `--offplay-analysis-worker session --db …`: windowless, low priority, as before. `SessionCommand.cs` is shared by both builds. It sets UTF-8 on its pipes rather than on a console, because a windowless program has none. The installer build (`tools\package.ps1`) is unchanged.

| Check | Result |
| --- | --- |
| Only one file in its folder | `OffPlay.exe`, nothing else |
| First start (unpacks once into `%TEMP%\.net\OffPlay`, 542 MB) | window after 9.6 s |
| Later starts | window after 1.5 s |
| Rebuilt after the detection changes (12:56): first start, its own data folder | window after 6.9 s; libmpv, the library and the detection tools ready; closes with exit code 0 |
| Its own data folder honoured (`OFFPLAY_DATA_DIR`), libmpv starts, analysis tools found | yes (log) |
| On-screen regression `controls_cases.ps1`, sections buttons, skip, chain, app, rows, on the Saiyan Saga | 33 passed, 27 not run properly (below) |

Of the on-screen run, these passed:
- playback;
- *Skip Intro* landing at the end of the opening (111 s; it ends at 110.5);
- *Skip Credits* to *Up next*;
- five episodes to the end of the folder, untouched and in order;
- a second file going to the same window;
- detection as a second copy of `OffPlay.exe` at low priority, leaving nothing behind when the player closes;
- the crash offer;
- an unplayable file;
- the analysis kept and not repeated;
- the first-episode rule;
- a hand-marked intro;
- auto-next off;
- *Still watching?*;
- every setting across a restart.

The 27 that failed read the control bar, which shows only while the pointer is over the picture. The screenshots show another program's window in front of the player for the whole run. The script never clicks or types into a window that is not the player's, so it sent no clicks (0 clicks sent), and those checks read nothing (position −1, empty texts). They test the same code as the 1.0 build, which passed them all; they are to be run again with the machine left alone.

The regression script now recognises the one-file build: its process name, its worker (a windowless copy of the same file), and helpers unpacked under `%TEMP%\.net`.

## Unit tests

Core 209, Store 50, Detection 65 (5 new: chromaprint and engine detection): **324 passed**.

A SQLite package mismatch stopped the Store tests from compiling. The Store project asks for "any 10.x", a new patch appeared on NuGet, and the test project still held the older one. A forced restore (`dotnet restore --force-evaluate`) settled every project on the same version; no file changed.

## Not covered

- A real phone. The owner installs the APK.
- Detection on other phones' speeds: the emulator did five episodes in about a minute.
- The 27 desktop checks above, until a run with the machine left alone.
