# OffPlay for Android: verification

> Dec 8, 2026. APK `app.offplay.player` 1.0.0 (Release, arm64 and x86_64, Android 8.0 and later), branch `android/player`. It was tested on an Android 16 emulator: a Pixel 7 profile, x86_64, Google APIs image, run headless and muted.

## Scope

The owner chose **player first**:
- pick a folder;
- play it in episode order;
- resume and watched marks;
- *Skip Intro* / *Skip Credits* from chapters and hand marks;
- touch controls.

The library and automatic intro detection are not in this app yet. The owner asked that the app be shown to *work*, not only to build. So every check below taps the real installed app on the emulator and reads one of these:
- the app's log;
- its once-every-half-second state line (`OffPlayState`);
- Android's screen tree;
- screenshots compared by their pixels.

The script is [`tools/qa/android_cases.ps1`](../../tools/qa/android_cases.ps1).

## Result

**67 of 67 checks passed** in the final full run (15 sections, about 12 minutes, freshly started emulator). Android's records show no *not responding* for OffPlay in that run: its exit records list only the script's own force-stops.

The runs before it each stopped on something; the cause was found and dealt with before the next run.

| Run | Result | What stopped it | What was done |
| --- | --- | --- | --- |
| 7 | 48 passed, 18 failed | Android closed the app as *not responding*, twice | Defect 1, below |
| 8 | 63 passed, 3 failed | The decoding switch was never reached: in landscape it is below the fold of the settings list | The script scrolls the list, as a person would |
| 9 | 63 passed, 3 failed | Checks too tight for the emulator: <ul><li>a position check expected 2 s of video in 3 s while the video ran at 0.63×;</li><li>a flat-sky frame of DBZ fell under a "not flat" limit;</li><li>a subtitle screenshot was taken before the paused picture was redrawn (and the next try began with the series' remembered subtitle already on)</li></ul> | <ul><li>Position: "advances" now means more than 1 s;</li><li>picture: the limit fits an empty screen, not a sky;</li><li>subtitle: the check starts from *off* and re-reads the screen for up to 6 s, giving the wait (1.4–2.1 s)</li></ul> |
| 10 | stopped | The emulator's own Android froze at 12:31: its screen compositor (SurfaceFlinger) hung while taking a task snapshot, the system watchdog restarted Android, and storage was gone. No OffPlay code was on the blocked path (the stall report is kept, see below) | The emulator was shut down and started again |
| 11 | stopped | Just after the start, listing the phone's storage took 10 s. The browser now reads folders in the background, but the script read the screen before the list was up | The browser clears the old list at once, so no stale row can be tapped. The script waits for the browser's "shown" log line, up to 20 s per folder |
| 12 | **67 passed, 0 failed** | | |

| Section | What is checked |
| --- | --- |
| install | The APK installs; the sample episodes are on the device |
| browser | The first screen lists phone storage; a folder lists its episodes in playing order; tapping the second one opens it as 2 of 4 |
| playback | The episode starts with its length and chapters; the video chip decodes it, through the GPU output and AudioTrack; the picture is drawn and moves; the position advances |
| controls | The controls hide by themselves and come back with a tap; Pause and Play; ±10 s buttons; a double tap on the right or left side; dragging the timeline |
| skip | *Skip Intro* shows inside the opening and lands at its end |
| upnext | *Up next* appears when the credits start, with *Watch credits*; *Play now*; an episode left in its credits counts as watched |
| autonext | The countdown at the end of the file; the next episode plays by itself |
| resume | The episode resumes where it was left, with a notice and *Start over* |
| autoskip | The setting is saved; in a season's first episode the intro is only offered (as on Windows); in the next episode it is skipped, with Undo, and not skipped again |
| subtitles | The track list; on and off; the subtitle is drawn (the bottom of the picture changes) and goes again; after the app is closed, the next episode of the series starts with that choice |
| endfolder | No *Up next* in the last episode; the end-of-folder message; *Back to folders* works even when the video was opened from outside |
| marks | Hand-marked intro → saved for the series → *Skip Intro* in the next episode |
| real | Real episodes from the owner's disk: Dragon Ball Z E001 (1080p H.264, four audio tracks, English subtitles) and Dr. Stone E19 (1080p HEVC, Opus, 12 subtitle tracks, chapters → intro 369–459 s, credits 1335–1425 s). The picture is drawn and moves; real time with the processor decoder; the decoding switch saves and switches back |
| lifecycle | Home lets the picture go; coming back gives it back, paused with the controls up, and it plays |
| openwith | A video opened from the gallery plays as 3 of 4 of its folder |

The Windows build is unchanged apart from one store addition, below: 319 tests green (Core 209, Store 50, Detection 60), 0 warnings.

## Defects found by running it, and fixed

| # | Defect | Fix | Checked by |
| --- | --- | --- | --- |
| 1 | **The app stopped responding.** Android reported *not responding* twice in one run (`am_anr`, *Input dispatching timed out … Waited 5002ms*). The screen's thread was waiting on work that can take seconds: <ul><li>reading about 10 MiB of an episode for its fingerprint, inside the store's lock that the screen also takes to save the position;</li><li>opening the store and starting the engine;</li><li>reading the folder, on the player's start and in the browser.</li></ul> | <ul><li>The fingerprint is read outside the lock (new `FilesRepository.TryGetKnownHash` and `GetOrComputeHash(path, precomputedHash)`, with a store test).</li><li>The player opens the store, the engine and the folder in the background and attaches the picture when the engine is ready.</li><li>The browser reads folders in the background.</li></ul> | Full runs after the fix: no *not responding* in Android's exit records or event log |
| 2 | *Back to folders* closed the player when the video came from the gallery, leaving the user outside the app | It opens the folder browser on that folder | `endfolder` |
| 3 | Subtitles were never drawn: Android has no font lookup for the engine, and no track was chosen | The phone's own font is copied for the engine; subtitles in the phone's language come on when the audio is in another one | `subtitles`; Dr. Stone's English track on by itself |
| 4 | There was no way to choose the audio or subtitles | *Audio and subtitles* in the settings, remembered per series as on Windows | `subtitles` (across an app restart) |
| 5 | No way out if a phone's video chip plays a file badly | Setting *Decode video in hardware* (on by default) | `real` |

Found by these runs and left as it is (minor): in landscape the settings list is taller than the screen, so its last item (*Decode video in hardware*) is reached by scrolling.

## About the emulator

The emulator's "video chip" is a software stand-in that runs on the PC, on one thread. When the PC was busy (Task Manager open, 53–66% load) 1080p H.264 played through it at about 0.5–0.66× real time. On a freshly started emulator it reached 0.96×. That limit belongs to the emulator, and the script only notes that rate. It then switches the app to its own processor decoder, which has to keep up: 0.99–1.00× for DBZ and 1.00–1.03× for Dr. Stone.

The PC's load also froze the emulator's own Android once (run 10, above). The stall report shows the window manager waiting on the screen compositor; it is kept in the session's scratch folder, not in the repository. Dr. Stone's HEVC is decoded by the processor anyway, because the emulator offers no HEVC chip.

## Not covered

- **A real phone.** Its real video chip, its battery use and a real memory card have not been tested. The owner installs the APK on their phone.
- **Android versions below 16.** The app is built for Android 8.0 and later; the paths for older versions (storage permission, full screen, Back) are in the code but were not run.
- **Hand gestures beyond taps.** Not tested: swipe-from-edge system gestures and the predictive back animation.

## Rerunning it

```powershell
powershell -ExecutionPolicy Bypass -File tools\qa\android_cases.ps1 -Apk <apk> -Media <folder of sample episodes> -Real "<series folder>;<series folder>" [-Only "real,subtitles"]
```

The script needs:
- a running emulator or a phone with USB debugging;
- the `adb` from the Android SDK;
- Python with Pillow, for the picture checks.

Evidence (screenshots, the screen tree) goes to `%TEMP%\offplay-android-qa`.
