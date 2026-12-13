# OffPlay — M5 verification: installer and updates (build 0.9.0)

> Dec 7, 2026. Build 0.9.0 on branch `m5/installer`. Evidence in evidence-2026-12-07-m5/.

## Result

**Gate:** on a clean Windows account, install without admin rights, double-click a video in Explorer, and it plays in OffPlay with its history intact after an update from 0.9.0 to 0.9.1. Uninstall leaves nothing behind unless asked.

| Gate clause | Result | Evidence |
| --- | --- | --- |
| On a clean Windows account | **Not run.** By the owner's choice everything ran on this account, with a test copy that has its own name, install folder and data folder, so the owner's OffPlay data was never touched. A second Windows account is still to be made and tried | [Not covered](#not-covered) |
| Install without admin rights | ✅ Setup ran from a shell that is not elevated, finished in 7 s, and installed into `%LOCALAPPDATA%\OffPlayQA`. It is listed in Installed apps and has a Start-menu entry | [Install test](#the-install-test) |
| Double-click a video in Explorer, it plays in OffPlay | ✅ with one step Windows keeps for the user. After installing, OffPlay is in every video's **Open with** list. The command a double-click runs once OffPlay is the chosen app opened Saiyan Saga E001, and it played in 3 s. No program may make itself the default for a file type: Windows asks the user once (**Open with → Always**, or Default apps). Explorer's own double-click was not clicked by the script | [Install test](#the-install-test), [Not covered](#not-covered) |
| History intact after 0.9.0 → 0.9.1 | ✅ 0.9.0 found 0.9.1 in the update folder 15 s after start and downloaded it (a 210 KB delta). It said *OffPlay 0.9.1 is ready*, and the program on disk stayed 0.9.0 while it ran. The next start put 0.9.1 in place and was playing 13 s later. Both resume points (E001 at 55.1 s, E002 at 20.7 s) were unchanged | update-ready-toast.png |
| Uninstall leaves nothing behind unless asked | ✅ Uninstall asks whether to keep the watch history. With **Yes**, the install folder, Start-menu entry, uninstall entry and every Open with registration were gone, and the data folder was kept. A reinstall found that history. With **No**, the data folder went too | uninstall-question-No.png |

## What is new in 0.9.0

| Roadmap item | Built | Checked |
| --- | --- | --- |
| Installer | **Velopack** 1.2.161 (MIT), chosen at the start of the milestone over Inno Setup. It installs per user without elevation and has updates and delta packages built in. `tools\package.ps1` now makes the portable zip and, with Velopack's `vpk` (a local dotnet tool, `dotnet-tools.json`), `OffPlay-win-Setup.exe`, the full and delta packages and `releases.win.json`. A test copy gets its own id, title, install folder and data folder: `-PackId OffPlayQA -DataDir …` | Install test, 13 + 4 + 8 + 6 checks |
| *Open with*, file associations | At install and at each update: a file type `OffPlay.Video` with OffPlay's icon, OffPlay under every video extension's *Open with*, an `Applications\OffPlay.Shell.exe` entry, and OffPlay listed among Windows' registered applications (so Default apps has a page for it). It is all under the user's own registry hive, and all of it is taken away at uninstall. ⚙ → *Make OffPlay the default player…* opens Default apps on that page | Install test: registered, listed by Windows' own Open with list, opened through it, all gone after uninstall |
| Single instance | One player per data folder. A second start hands its file to the running window over a named pipe that only this user can open, brings the window forward, and exits. It falls back to starting normally if the first player does not answer | Install test (two opens, one player); `app` section |
| Updates | Looked for 15 s after start (installed copies only), downloaded in the background, announced with **Restart now**, otherwise applied at the next start, before the window opens. Never while a video plays. ⚙ → OffPlay: *Look for updates when OffPlay starts* (on by default), **Look now**. Updates come from a folder, the owner's choice for now (`update-source.txt` beside the program; the real build points at the project's `releases\`). A share or, later, a web address works the same way | Install test; `app` section (a copy that was not installed says it does not update) |
| Detection in its own process | `OffPlay.Worker session`: the player starts the worker below normal priority and feeds it the folder. Markers come back line by line and are shown as they arrive. A change of folder or episode cancels it, and if it does not stop within 3 s it is ended with its helper processes. If the worker is missing, detection runs in the player as before. A worker that crashes or hangs leaves the player playing | `app` section; install test (BelowNormal, none left after closing); by hand: four episodes in 10.2 s, cancelled in 4.1 s |
| Crash and error log; data folder | ⚙ → OffPlay: version, the data folder with **Open data folder**, **Save an error report** (a text file in `reports\`: version, Windows, the log's error lines and its last 300 lines). A file marks a running player. Found at start, it means the last run did not close, and the player offers to save a report | `app` section: five checks |
| Uninstall that asks about watch history | Before Velopack removes the program, OffPlay takes away its registrations and asks. **Yes** keeps the data folder, **No** deletes it, and no answer in 25 s keeps it. It only ever deletes a folder that holds OffPlay's own `offplay.db` or `offplay.log` and is not the user's profile | Install test, both answers |
| Code signing | **Decision: not signed for now.** An unsigned installer shows SmartScreen's *Windows protected your PC* until it has a reputation (**More info → Run anyway**, said in the quick start). A certificate costs money every year, and an OV certificate no longer skips the warning at once. Worth it when OffPlay is handed to people who are not the owner. The owner can overrule this | — |
| Library: merge and split (carried from M4) | On a series page: **Split into one series per season** and **Join the seasons again**; **Add a series to this one…** (series of the same added folder) and **Separate the merged series**. Kept in the store (schema v8, `series_arrangement`) and applied to every scan before it is stored. Nothing on disk changes | `library`: ten new checks; seven unit tests on the arrangement, five on the store |
| Regression checks for UX-13, UX-14, UX-16 | Track choice kept for the next episode; a video dragged from an Explorer window with the real pointer and button; a file of random bytes says *Can't play* and the next episode follows | `app`, `drop` |
| Screenshot off the window's thread | The picture is written on a worker thread; the note follows when it is done | `polish`: the controls answered in 82 ms while a picture was written (the check allows 400 ms) |

## The install test

`install_test.ps1` (with its helper `OpenWith.cs`; the paths in it are this session's scratch folders; log: install-test.log) installs a test copy: pack id `OffPlayQA`, data in `%TEMP%\offplay-qa-install`, updates from a scratch folder. It drives it step by step. Explorer's *Open with* is replaced by the command Windows runs for the registered file type (`ShellExecuteEx` with the class `OffPlayQA.Video`), and the list Windows shows under *Open with* is read through `SHAssocEnumHandlers`. Uninstall runs the `UninstallString` from the uninstall entry, as Installed apps does, and answers OffPlay's question and Velopack's closing *Uninstall Complete* box.

| Step | Checks | Result |
| --- | --- | --- |
| Install 0.9.0 | Nothing of the test copy before; setup ends with exit 0 in 7 s from a shell that is not elevated; installed under the user's folder; version 0.9.0; in Installed apps; a Start-menu entry; the video type registered; Windows lists *OffPlay (OffPlayQA)* under Open with for `.mkv` | 9 / 9 |
| First start from the Start menu | Starts; keeps its data in its own folder; *Updates: none newer than 0.9.0*; closes cleanly | 4 / 4 |
| Open as the registered type | E001 opens in 3.2 s and plays; detection runs in a below-normal process; E002 opened the same way goes to the running window (one player, *Opened from outside*); both resume points stored; no detection process left after closing | 8 / 9 (see below) |
| Update to 0.9.1 | Found and downloaded; still 0.9.0 while running; applied at the next start; 0.9.1 running 13 s after the start; history unchanged; Open with still points at the installed program | 6 / 6 |
| Reinstall, uninstall **Yes**, reinstall, uninstall **No** | Installs again (0.9.1); history there; asked; *Uninstall Complete*; nothing left; data kept and logged; installs again; asked; nothing left; data folder gone | 13 / 13 |

The one failure, "it plays the chosen episode", was the check's own fault. It searched the log for the file name with its extension, but the log names the title without it. The log line `Playing 'Dragon Ball Z - S01 E001 - The New Threat'` is there and the check is corrected. Earlier attempts in the same session failed for reasons of the test, each fixed before the runs above:

- The silent setup does not start the program. The first start now comes from the Start-menu entry.
- Invoking a handler from *Open with* through `IAssocHandler` from a script opened Windows' app picker instead of OffPlay, twice. Both pickers were closed without choosing anything, and `.mkv`'s default app was left as it was.
- The question's buttons are answered by their dialog ids, not through UI Automation, which gave them no Invoke.
- Velopack shows *Uninstall Complete* and keeps its folder until OK is pressed.

The owner's earlier *Open with* entry for an old `dist` copy (`Applications\OffPlay.Shell.exe`) was overwritten by the test copy, so it was saved before the test and put back after. Uninstall now removes that shared entry only while it points at the copy being removed.

## Checks

**Unit tests: 312 green** (Core 206 · Detection 59 · Store 47), 12 more than build 0.7.0: merging and splitting series (seven), the new store table, its upgrade from a 0.7.0 store and the repository's corrections (five).

**On screen, the packaged player** (`dist\OffPlay-v0.9.0-win-x64`, its own data folder, the Saiyan Saga folder):

| Run | Result | Log |
| --- | --- | --- |
| `skip` 11, `series` 10, `chain` 5 | **26 passed, 0 failed** | regression-packaged.log |
| `keys` in that same run | 13 passed, **2 failed**: "Up raises the volume", "Down lowers the volume". An earlier `drop` run had left the player a half-screen window, which the player remembered. At that width the volume slider is not on the bar, so the check had nothing to read. A fault of the test: `drop` now forgets the window it set. The run was stopped and the saved window removed | — |
| `keys` 15, `firstkey` 3, `buttons` 14, `mouse` 7, `menus` 12, `hide` 3, `store` 4, `cancel` 3, `library` 45, `polish` 40, `app` 12, `drop` 1 | **159 passed, 0 failed** | same log |

The script now holds 180 checks: the 156 of build 0.7.0, ten more in `library` (merge and split), one in `polish` (the controls answered in 82 ms while a screenshot was written), and the new `app` (12) and `drop` (1) sections. Run one section per call, the check that the chosen file opened repeats in five sections, which is why the rows add up to 185. Every check passed on this package in the runs above. The package was made once more afterwards so that it carries the finished quick start and third-party notices; no code changed in between. The install test is counted separately ([above](#the-install-test)).

Pictures: library-split.jpg, library-merged.jpg, settings-offplay.jpg, crash-offer.jpg, cannot-play.jpg, track-remembered.jpg, dropped.jpg.

## Found on the way and fixed

| What | Fix |
| --- | --- |
| The worker hung for minutes: ffmpeg and fpcalc, started by the worker, inherited its input pipe and waited on it | The helper processes get their own input, closed at once |
| Opening a file while detection ran started the detection process twice and cancelled the first at once | The old folder's detection is stopped before the new file loads, and nothing is left for the refocus to restart |
| *Can't play …* vanished after about three seconds, when the next episode started | The message stays its full eight seconds across the switch |
| Uninstalling a test copy would also have removed the real copy's `Applications\OffPlay.Shell.exe` entry | Removed only while it points at the copy being removed |

## Not covered

- **A clean Windows account.** The owner chose to test on this account. The test copy kept everything apart (its own id, folder, data and registry names), but this account already had .NET, VLC and an older OffPlay entry. A fresh account would show the first-run SmartScreen warning and Windows' *new app* prompt as a new user meets them. Making that account is the owner's step.
- **Explorer's double-click itself.** Windows lets only the user choose the default app. The command a double-click runs after that choice was run, and Windows' own *Open with* list was read, but Explorer was not clicked. The `drop` section did drag a file from a real Explorer window.
- **The real installer** (`releases\OffPlay-win-Setup.exe`, pack id `OffPlay`) was built, not installed. Installing it would put OffPlay on this account for real, and that is the owner's to do. The test copy is the same program built with another id and data folder.
- **The desktop shortcut** is made by the real installer only. The test copy makes a Start-menu entry, which was checked; Velopack removes the desktop one the same way.
- **Updates over the network.** The update source is a folder. A web address is a one-line change in `update-source.txt` and was not tried.
- **Detection outside the player:** the timeline pictures and the recap search still run inside the player (their decoders are helper processes).
- **Merging** joins only series found under the same added folder. Playback still follows folders: an opened episode plays its own folder, and *After a season, go on to the next one* follows season folders on disk, not merges.
