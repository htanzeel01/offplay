# OffPlay 🎬

<img src="docs/offplay-icon.png" alt="OffPlay icon" width="96" />

> **Working title.** A free, open-source desktop video player that plays a folder of episodes like a streaming service — auto-next, skip intro, skip credits — with no server and no subscription.

**Not** a streaming client, media server, or downloader — and it will never play or circumvent DRM-protected store purchases. DRM-free files only. (See the plan's risk table for the legal reasoning.)

## Download (Windows)

Get **`OffPlay.exe`** from the [latest release](../../releases/latest) and double-click it. It is one file with everything inside: nothing to install, no admin rights, no internet needed. The first start takes a few seconds while it unpacks itself; later starts take about two.

- Windows 10 or 11, 64-bit.
- The file is not signed yet, so Windows SmartScreen may warn on the first start: choose *More info* → *Run anyway*.
- Your watch history and settings are kept in `%APPDATA%\OffPlay`.

## Download (Android)

Get **`OffPlay-android.apk`** from the same release and open it on your phone or tablet.

- Android 8.0 or later; phones and tablets with a 64-bit ARM processor (almost all from the last years).
- It is not in the Play Store, so Android asks you to allow installing apps from your browser or file manager once.
- Plays what is on the device's own storage or memory card, finds openings, credits and recaps by itself, offline.
- Installing a newer release over it keeps your watch history.

## v1.0 feature set

| Feature | Phase |
| --- | --- |
| Folder playlist — open one file, every video in its folder queues in episode order | 1 |
| Auto-next — "Up next" card counts down, plays the next episode | 1 |
| Resume & watched state — files reopen where you stopped, watched episodes marked | 1 |
| Skip intro / skip credits button | 2 |
| Auto-skip with Undo toast | 2 |
| Automatic intro detection (audio fingerprinting, à la Jellyfin Intro Skipper) | 3 |

The plan's 1.0 also requires Phase 4, **Library and polish**: series library view, posters and badges, subtitle/audio memory, next-season continue, installer and updates.

## Architecture

A thin native shell around **libmpv**:

```
shell (Avalonia UI)
  └─ core (playlists · markers · settings)
       ├─ engine (libmpv → FFmpeg)
       ├─ store (SQLite, keyed by file hash)
       └─ worker (FFmpeg + Chromaprint · background intro detection)
```

- **Shell:** C# + Avalonia *(decided Dec 1, 2026)*
- **Engine:** libmpv (libVLC as viable fallback)
- **Store:** SQLite — keyed by file **hash**, not path, so data survives renames and moves
- **Worker:** background detection process that never blocks playback

## Status

✅ **Build 1.0.0 — Phases 1–4 built: the player, skip markers, detection, the library and polish, an installer with updates.** The whole QA checklist has passed on three real series with the installed program, with no blocker or major defect open; see [docs/qa/release-1.0-verification-2026-12-07.md](docs/qa/release-1.0-verification-2026-12-07.md). Tagged `v1.0.0`. The route to 1.0 was five milestones and a release run, in [docs/roadmap.md](docs/roadmap.md#road-to-10); M5's run on a clean Windows account stays open by the owner's choice. An earlier version of this file called the build "v1.0 feature-complete"; that was a misreading of the plan's roadmap, corrected Dec 6, 2026.

- **Phase 1 (MVP), built:** folder playlists that start at the opened file, a full control bar with mouse and keyboard, auto-next with an **Up next** card, an optional **Still watching?** prompt (off by default), resume & watched persistence.
- **Phase 2 (Skip markers), built:** *Skip Intro / Skip Credits* buttons from embedded chapter markers **and** tier-2 manual marking (mark once per series), auto-skip with an **Undo** toast (or U / Ctrl+Z) behind all plan guardrails, ⚙ settings card that writes to all series, to one series, or to the session only. A series is recognised by its files, so its settings and marks survive a renamed folder.
- **Phase 3 (Auto-detection), built:** chromaprint fingerprints of each episode compared with up to four neighbours (quiet in-shell background task that starts at the episode on screen, plus a standalone worker CLI); a section two neighbours agree on may auto-skip; in a folder of two, one neighbour gives a button; trailing black-frame/silence credits hints (button only); versioned analysis stamps so a folder is analysed once per detector version.
- **Phase 4 (Library and polish), built:** the player starts on a library — a grid of your series read from the folders you add (nothing copied or moved), a *Continue watching* row that resumes in one click, offline posters (`poster.jpg` or a frame from an episode), watched and in-progress badges, seasons with next-season continue, recent files, search. Audio and subtitle memory is built.
- **Build 0.7.0, "better than streaming":** a picture of the moment under the pointer on the timeline, with the opening, recap and credits drawn on it; *Up next* when the credits start; **Skip Recap** (found by comparing an episode's pictures with the one before; button only); subtitle delay, size and height and audio delay, remembered per series; a mini player that stays on top; media keys in the background and a place in Windows' media overlay; screenshot and frame step; a sleep timer; the window remembers where it was; in the library, arrow keys, a name and a poster of your own, and *This series* settings that hold in every season.
- **Build 0.9.0, installer and updates:** a per-user setup with no admin prompt (Velopack), OffPlay in every video's *Open with* and in Windows' Default apps, one window for every file opened, updates fetched in the background and put in place at the next start (from a folder for now), an uninstall that asks whether to keep your history; detection in a low-priority process of its own; an error report and a crash offer on the ⚙ card; merge and split of series in the library. `tools\package.ps1` → `releases\OffPlay-win-Setup.exe` and `dist\OffPlay-v1.0.0-win-x64.zip`.
- **Build 1.0.0, the release:** no new features. A store from `v0.3.0` keeps its resume points and watched marks; leaving an episode inside its credits counts as watched; a preview after the credits is no longer taken for credits; a chapter with no length can no longer skip a whole episode; the third-party notices list every bundled component.

Known limits: the installer is not signed (SmartScreen warns on the first run) and has been tried on this Windows account only, see [docs/qa/m5-verification-2026-12-07.md](docs/qa/m5-verification-2026-12-07.md); nine minor findings are left open after 1.0, listed in the 1.0 verification; *Skip Recap* arrives late on the first episode of a sitting, has been measured on one series, and where an episode repeats scenes of the previous one after its title card it skips those too; see [docs/qa/m4-verification-2026-12-07.md](docs/qa/m4-verification-2026-12-07.md). Detection has met three real series, not every series: every opening was found in the five folders that have one (131 of 131) and nothing was offered in the four that have none, but only two of those folders have times measured independently of the detector (see [docs/qa/m2-verification-2026-12-06.md](docs/qa/m2-verification-2026-12-06.md)). 324 tests green. See [docs/roadmap.md](docs/roadmap.md) for the full status and [docs/quickstart.md](docs/quickstart.md) to run it.

- **One file to run:** `powershell -ExecutionPolicy Bypass -File tools\package-single.ps1` → `dist\OffPlay-v1.0.0-single\OffPlay.exe` (about 224 MB). Everything is inside it: the player, .NET, libmpv, ffmpeg and fpcalc; its background analysis is a second, windowless copy of the same file. Its first start unpacks it once into `%TEMP%\.net\OffPlay` (about 10 s); later starts take under 2 s. It keeps its data where the installed copy does and does not update itself.
- Run: `src\OffPlay.Shell\bin\Debug\net10.0\OffPlay.Shell.exe [path\to\video.mkv | path\to\folder]` (no argument opens the library; a file plays with its folder as the playlist; a folder is added to the library)
- Detect offline: `src\OffPlay.Worker\bin\Debug\net10.0\OffPlay.Worker.exe analyze <folder>` (intro/credits analysis into the store); `... order <folder>` prints the order a folder would play in
- Test library: `powershell -ExecutionPolicy Bypass -File tools\make-test-library.ps1` (four synthetic series: shared intro, MKV chapters, control, fade-to-black endings)
- Store + diagnostics: `%APPDATA%\OffPlay\` (`offplay.db`, `offplay.log`), or the folder named by `OFFPLAY_DATA_DIR`
- Regression on a real folder: `tools\qa\controls_cases.ps1 -Folder <series folder> -Out <evidence folder>` (drives the real player in its own data folder)
- Icon: `python tools\make-icon.py` redraws `src\OffPlay.Shell\Assets\offplay.ico`

See [docs/plan.md](docs/plan.md) for the full project plan, [docs/roadmap.md](docs/roadmap.md) for live delivery status, and [docs/quickstart.md](docs/quickstart.md) for the end-user guide.

## Android (player first)

An Android app, `app.offplay.player`, built from the same core, store and engine (libmpv for Android). It works like the Windows player:
- **Folders:** pick a folder on the phone or a memory card. The folder plays in episode order from the video you open, and it also opens from the gallery or a file manager (*Open with*).
- **Resume and watched:** each episode resumes where you left it, and watched episodes are marked.
- **Skips:** *Skip Intro* / *Skip Credits* from chapters, hand marks, and (since Dec 10) intros and credits the phone finds by itself, the same way as on Windows: while a folder plays, each episode's opening and closing minutes are decoded by the engine at low priority, fingerprinted (a managed port of chromaprint that matches fpcalc bit for bit) and compared with its neighbours. Auto-skip and Undo.
- **Up next:** shown at the credits or at the end.
- **Touch controls:** tap shows the controls; a double tap on a side jumps 10 s; drag the timeline.
- **Tracks:** audio and subtitle choice, remembered per series.

The library is not in it yet, nor the end-of-file black/silence credits hint (a button only on Windows).

- Build: `dotnet build src\OffPlay.Android\OffPlay.Android.csproj -c Release -p:AndroidSdkDirectory=<sdk> -p:JavaSdkDirectory=<jdk17>` → `src\OffPlay.Android\bin\Release\net10.0-android\app.offplay.player-Signed.apk`. It needs the `android` workload and the libmpv AAR in `lib\android\` (see [lib/README.md](lib/README.md)).
- Install on a phone:
  1. Copy the APK over and open it, allowing installs from that app when asked.
  2. Start OffPlay, tap **Allow access**, and switch on *All files access*: the app reads your folders where they are, and has no internet permission.
- Tested on an Android 16 emulator by a scripted run that taps the real app and reads its log and screen: `tools\qa\android_cases.ps1`. See [docs/qa/android-verification-2026-12-08.md](docs/qa/android-verification-2026-12-08.md), and for detection on the phone and the one-file Windows program [docs/qa/single-exe-and-android-detection-2026-12-10.md](docs/qa/single-exe-and-android-detection-2026-12-10.md).

## Security & privacy

OffPlay is fully offline — no telemetry, no network calls, no accounts. It plays **DRM-free files only**; store purchases (iTunes, Google Play, Movies Anywhere) are protected and will not play — that is by design, not a limitation to work around (circumventing DRM is illegal in many places). Crafted media files can exploit native decoder bugs, so keep the binaries in `lib\` current with upstream mpv/FFmpeg/Chromaprint security releases. A portable Windows build (UI + worker + all native tools) is produced by `tools\package.ps1` into `dist\`; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for component licenses.

## License

[GPL-2.0-or-later](LICENSE) — the path the plan recommends ("GPL (simplest)"); mpv/libmpv is GPLv2+, so the combined app is GPL.
