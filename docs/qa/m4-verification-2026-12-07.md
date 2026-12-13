# OffPlay — M4 verification: better than streaming (build 0.7.0)

> December 7, 2026. Milestone M4 of the [roadmap](../roadmap.md#road-to-10), "Better than streaming". Evidence: evidence-2026-12-07-m4/. Earlier documents: [QA report](qa-report-2026-12-06.md) (`v0.3.0`), [fix verification](fix-verification-2026-12-06.md) (0.4.0), [M2 verification](m2-verification-2026-12-06.md) (0.5.0), [M3 verification](m3-verification-2026-12-06.md) (0.6.0).

## Result

**The M4 gate is met, with one item of the milestone's list not built: merging and splitting series.** The gate has two clauses.

| Gate clause | Result | Evidence |
| --- | --- | --- |
| Every row of the benchmark table in the QA report reads "present" | 16 of 16. The last missing row, UX-15 (a picture while seeking), is built | [The benchmark, re-scored](#the-benchmark-re-scored) |
| Each extra of the milestone is checked in the regression script | Every extra that was built has checks in the `polish` or `library` section, and all of them pass on the packaged build. Two sleep-timer choices are covered by reading the code only, and merge / split was not built | [What is new](#what-is-new-in-070), [Not covered](#not-covered) |

## The benchmark, re-scored

The table of what streaming players give a viewer, from the first [QA report](qa-report-2026-12-06.md), where build `v0.3.0` had one row of sixteen.

| ID | Streaming players have | Build 0.7.0 | On-screen checks |
| --- | --- | --- | --- |
| UX-01 | Play / pause | Present | `firstkey`, `buttons`, `mouse`, `keys` |
| UX-02 | Timeline, position, duration, seek | Present | `buttons`, `keys`, `polish` |
| UX-03 | Skip back / forward 10 s | Present | `buttons`, `keys` |
| UX-04 | Volume and mute | Present | `buttons`, `mouse`, `keys` |
| UX-05 | Fullscreen | Present | `mouse`, `keys` |
| UX-06 | Next / previous episode | Present | `buttons`, `keys` |
| UX-07 | Episode list in the player | Present, with watched and in-progress marks | `menus`, `library` |
| UX-08 | Audio track and subtitle selection | Present | `menus` |
| UX-09 | Playback speed | Present | `menus`, `keys` |
| UX-10 | Keyboard shortcuts | Present | `firstkey`, `keys` |
| UX-11 | Title and episode name | Present | read by nearly every check |
| UX-12 | Controls and cursor hide | Present | `hide` |
| UX-13 | Remembers audio / subtitle choice | Present, per series | None: built in 0.4.0, unit-tested, never run through the script |
| UX-14 | Drag and drop, recent files | Present. Associating file types comes with the installer (M5) | `library` for recent files; dropping a file has not been run through the script |
| UX-15 | **Thumbnail preview while seeking** | **Present since this build** | `polish` |
| UX-16 | Message when a file cannot play | Present | None: built in 0.4.0, not run through the script |

All sixteen are built. Thirteen are exercised by the regression script on every run; UX-13, the drop half of UX-14 and UX-16 are not, and that has been true since build 0.4.0. They are listed under [Not covered](#not-covered).

## What is new in 0.7.0

| Roadmap item | Built | Checked |
| --- | --- | --- |
| Thumbnail preview on the timeline | Pointing at the timeline, or dragging along it, shows a picture of that moment and its time. The pictures are made in one background pass that starts five seconds into an episode and reads key frames only: 291 pictures for a 24-minute episode in 10 to 19 s, 2.2 MB, kept in `thumbs\` in the data folder and removed when the episode or the player closes | `polish`: a picture and the right time under the real pointer; pointing does not seek; nothing left behind. polish-seek-preview.jpg |
| Intro and credits on the timeline | Strips under the track: orange for the opening, pink for a recap, violet for the credits. The preview names the section the pointer is over ("0:52 · Intro") | `polish` |
| *Up next* when the credits start | Where the credits are known, trusted and run to within five seconds of the file's end, the card appears as they start, while they play, with the countdown, **Play now** and **Watch credits**. The episode left counts as watched and keeps no resume point. Pausing, or **Watch credits**, takes the card away; the usual *Up next* then follows the last frame. A setting, on by default; *Skip Credits* steps aside while the card is up | `polish`: seven checks. polish-up-next-at-credits.jpg |
| Subtitle delay, size, position; audio delay; per series | Steppers at the foot of the Subtitles and Audio menus (0.1 s; size in steps of 10%; height in steps of 5%), keys Z / X and Shift+Z / X, a note on each change; stored with the series and applied to every episode of it | `polish`: steppers, keys, the stored values, another episode opening with them. polish-subtitle-menu.jpg |
| Remember the window | Position, size and whether it was maximised or fullscreen, in `window.json`, read before the window is shown | `polish`: closed at 140,90 1000×640, reopened there |
| Mini player | **I**, or More → Mini player: 480×270, always on top, lower right corner of the screen, with play, next, the timeline and More; **I**, Esc or fullscreen leaves it and puts the window back | `polish`: four checks. polish-mini-player.jpg |
| Media keys and the Windows media overlay | Two roads. The player registers for the media keys Windows passes on when the window in front does not use them, so play/pause, next, previous and stop work in the background. And it joins Windows' media overlay (System Media Transport Controls) with the episode's title, "18 of 35 · folder", playing or paused, and working buttons. One press that arrives by both roads counts once. Written against the interfaces Windows ships, so no new package | `polish`: the passed-on message pauses and plays; the player is listed among Windows' media sessions with the right title and state; Pause and Play pressed through that session reach it |
| Screenshot; frame step | Ctrl+S or More → Take a screenshot writes the frame, without subtitles or controls, as a PNG into `Pictures\OffPlay`. **.** and **,** step one frame and leave the picture paused | `polish` |
| Sleep timer | More → Stop playing: never, after this episode, after one, two or three more, in 30, 60 or 90 minutes. The title strip says when. With a timer due at this episode's end, *Up next* is not offered at the credits, and after the last frame the player stops and says why | `polish`: the menu, the title strip, no early card, the stop and its note. polish-more-menu.jpg |
| "Skip recap" | See [Skip recap](#skip-recap) | `polish`: three checks; ten unit tests. polish-skip-recap.jpg |
| Library: arrow keys | Left, right, up and down move an orange frame over the cards, rows and buttons as they lie on the screen; Enter does what a click on the framed one would | `library`: three checks. library-arrow-keys.jpg |
| Library: rename a series, choose its poster | On a series page. A name of the viewer's own (an empty one brings the folder's back) and any picture as the poster (a copy is kept in `posters\`; *Automatic poster* takes it back). Kept in a table of their own, so a rescan does not undo them; the folder and its files are not touched | `library`: five checks, with a restart between; three unit tests. library-own-name-and-poster.png |
| Library: *This series* settings across seasons | Settings, track memory and the subtitle and audio adjustments are now stored for the series' root folder and hold in every season. What an older build stored for one season still holds there until changed. Sections marked by hand stay with their season: seasons often have different openings | `library`: set in Season 1, found in Season 2; one unit test |
| Library: merge or split a series | **Not built.** The library reads folders as they are; a name and a poster are the corrections it offers. Left on the roadmap | — |

Store: schema v7 adds `recaps` and `series_looks`. A 0.6.0 store upgrades in place and keeps its data (unit-tested).

## Skip recap

The roadmap gave this item its own line because the existing detector cannot do it: intros and credits are found by the sound neighbouring episodes share, and a recap's sound is new (a narrator, other music). Its pictures are not: they were all shown in the episode before.

**Method.** Two frames a second, each shrunk to 9×8 grey pixels and reduced to 64 bits (is each pixel brighter than its left neighbour), are read from the first five minutes after the intro of an episode and from the whole of the episode before it, without its intro and credits. A frame of the head is "seen before" when some frame of the previous episode differs from it in at most 9 bits and does not lie at the same place (which would make it part of the series' own furniture). Lone hits are dropped as chance; hits no more than 12 s apart form a stretch; the largest stretch is the recap if it has at least 12 hits over 15 s, starts in the first three minutes and is shorter than four. It ends where the frames stop being familiar.

**Measured** on the Saiyan Saga folder, six episodes spread over the season. The opening ends at 110.5 s in all of them. "By eye" is where the episode's title card comes up on a contact sheet of one frame a second; the card stays for eight or nine seconds. Sheets: E002, E010 before and after the card, E026, E031 (one frame every four seconds).

| Episode | Title card, by eye | Recap found | Frames seen before | Against the title card |
| --- | --- | --- | --- | --- |
| E002 | 189 s | 110.5 – 189.0 s | 74 | On it |
| E003 | 165 s | 110.5 – 144.5 s | 25 | 20 s before it: the last third of the recap is left to watch |
| E010 | 168 s | 110.5 – 181.5 s | 59 | 4.5 s past the card's end: the first shot after the card is one the previous episode also has |
| E019 | 179 s | 110.5 – 179.0 s | 87 | On it |
| E026 | 184 s | 110.5 – 184.5 s | 76 | On it |
| E031 | 166 s | 110.5 – 207.5 s | 141 | 33 s past the card's end: after the card this episode plays the close of the previous one again, and the finder takes that with it |

The five rows other than E019 come from the same rule run outside the player on stored frame data; E019 is also what the player itself found on screen (110.1 – 179.1 s), and its button and landing place are checked by `polish`.

What this says: a recap was found in six of six; on three the end is the title card to within a second; on one it stops early; **on two it runs past the title card**, because the finder asks "was this picture in the previous episode", and these episodes show more of the previous one after the card. Everything skipped was shown before, the title card apart, so no new picture is lost; whether new words are spoken over repeated pictures was not checked. The method cannot tell a recap before the title card from a repeat after it: gaps as long as a title card also occur inside recaps (E002, E003). Outside the found stretch, about one frame in a hundred of the next minutes was a chance hit; none formed a stretch.

**Cost.** Reading the previous episode takes 45 to 80 s of a helper process at below-normal priority (1080p; much of it is the disk). So the search runs one episode ahead: while episode *k* plays, the recap of *k + 1* is worked out on two threads and stored, and is there from that episode's first second. The episode a sitting starts with is searched at once, and its button appears about a minute in. Each pair of files is searched once; the answer, including "none", is kept in the store.

**Limits.** One series, six episodes. The button can land up to half a minute after the title card where an episode repeats the previous one's close (above). A recap made of newly drawn pictures, or cut from episodes further back, will not be found. A flashback to the previous episode in an episode's first three minutes, 15 s or longer, would be offered as a recap. For these reasons it is a button and nothing more: no setting skips a recap by itself.

## Checks

**Unit tests: 300 green** (Core 199 · Detection 59 · Store 42), 16 more than build 0.6.0: the recap finder (ten), the recap store and the upgrade from a 0.6.0 store (three), names and posters of the viewer's own and the series-root id (three).

**On screen, the packaged player** (`dist\OffPlay-v0.7.0-win-x64`, its own data folder, the Saiyan Saga folder):

| Run | Result | Log |
| --- | --- | --- |
| Twelve sections, one after another: `skip` 11, `series` 10, `chain` 5, `keys` 15, `firstkey` 3, `buttons` 14, `mouse` 7, `menus` 12, `hide` 3, `store` 4, `cancel` 3, `library` 35 | **122 passed, 0 failed** | regression-packaged.log |
| `polish`, in the same run | 38 passed, **1 failed**: "Ctrl+S saves the frame as a picture". The check listed the folder one second after the key and found the file still empty; the picture on disk was whole (5.0 MB). A fault of the check, which now waits for the file | same log, at its end |
| `polish` again, with the corrected check | **39 passed, 0 failed** | same log |

The script holds 156 checks: the 107 of build 0.6.0, ten more in `library` and the 39 of the new `polish` section. Run one section per call, as here, the check that the chosen file opened repeats in six sections, which is why the first row counts 122 and not 117. Every check has passed on this package; they did not all pass in one go. The older sections run with *Show Up next when the credits start* switched off, so that they test what they tested before; `polish` tests it switched on.

## Found on the way and fixed

| What | Fix |
| --- | --- |
| *Skip Intro* arrived about 11 s into a first open instead of 6 s, because the timeline's picture pass was reading the same file | The pass starts five seconds in |
| On the first open of a folder the recap search began before the intro had been found and stored a recap that started late | The search waits up to 20 s for the intro |
| One media key could reach the player twice (as a key and through the overlay) and toggle pause back | One press of a kind counts once within 0.4 s |

Faults of the test script, not of the player, that cost reruns: reading the timeline's length while the control bar was still hidden; looking for the Windows file dialog at the top of the automation tree, when Windows lists it under the window that owns it; giving the screenshot one second to be written. That last one says something about the player too: the picture is written on the window's own thread, so while a full-size one is written the controls do not answer, for a second or more on a busy machine (read from the code and from that failed check's timing, not measured). Not fixed in this build.

## Not covered

- **Merge and split** of series: not built.
- **Three benchmark rows the script does not exercise** (and never has): the remembered audio and subtitle choice (UX-13), dropping a file on the window (UX-14), the message when a file cannot play (UX-16).
- **A real media key** was not pressed. On this machine it would also reach the other programs in Windows' media overlay (a music player and a browser were running). The two roads a key travels were checked instead: the message Windows passes to registered windows, and the overlay's own buttons through Windows' media-session interface.
- **Sleep timer:** "after N more episodes" and "in N minutes" were read in the code, not run on screen. "After this episode" was run.
- **Skip recap** on any series but Dragon Ball Z, and on series whose recaps are redrawn. On two of the six episodes measured the found end is past the title card (4.5 s and 33 s), over scenes repeated from the previous episode; whether that is what a viewer wants from the button is the owner's call.
- **Up next at the credits** needs credits that are trusted (two neighbours agree, a chapter, or marked by hand) and that run to the file's end. A preview after the credits, or credits found only by the black-frame hint, keep the old behaviour.
- **Timeline pictures** are key frames, so a picture can be a few seconds from the pointer's time; the time shown is exact.
- **More than one screen**, and a window last left on a screen that is no longer connected.
- The arrow keys do not reach the library's top row (*Add a folder…*, *Open a video…*, the search box, ⚙); those keep their own keys.
- The poster check used a generated picture and the Windows file dialog driven by typed keys.
