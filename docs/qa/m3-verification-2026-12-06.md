# OffPlay — M3 verification: the library (build 0.6.0)

> December 6, 2026. Milestone M3 of the [roadmap](../roadmap.md#road-to-10), "Library". Evidence: evidence-2026-12-06-m3/. Earlier documents: [QA report](qa-report-2026-12-06.md) (`v0.3.0`), [fix verification](fix-verification-2026-12-06.md) (0.4.0), [M2 verification](m2-verification-2026-12-06.md) (0.5.0).

## Result

**The M3 gate is met.** Each clause, and what it rests on:

| Gate clause | Result | Evidence |
| --- | --- | --- |
| Start the player with no file | It opens on the library. Empty the first time, with *Add a folder…* and *Open a video…*; afterwards with *Continue watching*, *Your series* and *Recent files* | library-empty.png, library-continue.jpg |
| The last-watched episode is one click away and resumes at the right second | Player closed 15 s into an episode and started again with no file: the episode is the first *Continue watching* card; one click, and four seconds later it is playing at 19 s | check "one click resumes it where it was left" in library-final-package.log |
| A second series is two clicks away | Click the series, click *Play*: its first episode plays | checks "the series page offers Play", "the second click plays its first episode" |
| Finishing a season's last episode offers the next season's first | The card says *That was the last episode of this season. Next: Season 2* with a **Next season** button, which plays S02E01. With *After a season, go on to the next one* switched on, *Up next* names S02E01 and it follows by itself | library-next-season.png, checks under "seasons, and what follows a season" |

The gate was checked on a library cut for the purpose (two series, six 45-second clips). What was and was not tried on real folders is in [Real folders](#real-folders) and [Not covered](#not-covered).

## What is new in 0.6.0

| Roadmap item | Built |
| --- | --- |
| Home screen: the series you have added, as a grid | The player starts on it and returns to it with the house button or **H**. Folders are added with *Add a folder…*, by dropping a folder on the window, or as a command-line argument. A series also joins by itself the first time one of its episodes is played. Nothing is copied or moved |
| *Continue watching* row | Up to eight series, most recent first: the episode stopped in (with a bar and the time left), or the next one if the last was finished. One click plays it from that second |
| Posters, offline | `poster` / `folder` / `cover` / `fanart` / `backdrop` / `thumb` as `.jpg`, `.jpeg`, `.png` or `.webp` in the series folder or its first season folder; otherwise a frame taken from an early episode, kept in `posters\` in the data folder. No internet |
| Watched and in-progress badges | On series cards (*✓ Watched*, *In progress*, a progress bar), on every episode row of a series page (✓, or the time left), and in the player's episode list (✓, or "N min left") |
| Season list; next-season continue | A series page lists its seasons, each folding open to its episodes. After a season's last episode the next season is offered; the setting, which was stored but did nothing until now, makes it automatic. `Specials`, `OVA`, `Extras` and the like are listed last and never continued into |
| Recent files; search | Videos that belong to no series are listed under *Recent files* (newest first, 40 kept) and resume like episodes. The search box filters series by name |
| Scan in the background | On its own thread at below-normal priority: when the player starts, when a folder is added, and each time the viewer returns to the library. A folder whose drive is not connected is left as it was |

How a folder is read: a folder of videos is a series; a folder whose subfolders are named like seasons (`Season 1`, `S02`, `Show S1`, `01. The Saiyan Saga`, `Specials`) is one series with those seasons; anything else is looked into, and each folder of videos found is a series of its own. The name comes from the files where they agree on one, otherwise from the folder.

Store: schema v6 adds `library_folders`, `library_series`, `library_episodes` and `recent_files`. Watched state and resume positions are not copied into them; the library reads the same rows the player writes, so the two cannot disagree. A 0.5.0 store upgrades in place and keeps its data (unit-tested); its library starts empty and fills as folders are added or episodes played.

## Checks

**Unit tests: 284 green** (Core 199 · Detection 49 · Store 36), 54 more than build 0.5.0: how folders are read into series and seasons, season-name recognition, what "continue" means for a series, extras, the library tables and the upgrade from a 0.5.0 store.

**On screen, the packaged player** (`dist\OffPlay-v0.6.0-win-x64`, its own data folder):

| Run | Result | Log |
| --- | --- | --- |
| Whole regression, all twelve sections, on the Saiyan Saga folder | 107 passed, 0 failed | regression-packaged.log |
| Library section again, on the final package | 25 passed, 0 failed | library-final-package.log |

The whole regression is the 82 checks of build 0.5.0 plus the 25 of the new `library` section. Between the two runs the package changed in two small ways: an episode named only by its number is listed as "Episode 1" (one function of the home screen), and the test's stand-alone video became a clip of its own instead of a copy of an episode. The second run covers both; the other 82 checks were not repeated on the final package.

One line of the first log needs explaining: `the player is no longer running` at the start of the library section. The section before it had closed the player, and the script's "is the player still up" note fired before the library section started its own. The script no longer says it there; the line is left in the log as it was written.

The `library` section's 25 checks, in the order they run: the test library is cut · an empty library on a first start · a folder becomes two series, by name · nothing to continue yet · `poster.jpg` used, and a frame taken where there is none · a series page offers *Play* · the second click plays · **H** returns to the series page, which now offers *Resume* · the episode waits under *Continue watching* · a cold start shows it · one click resumes at the right second · seasons are listed · an episode row plays that episode · next season offered · *Next season* plays it · with the setting on it follows by itself · the player's episode list marks the watched episode · the Library button returns · search narrows · a search with no match shows none · *Remove from library* hides the series and says the files are untouched · the files are still there · *Undo* brings it back · a single video is listed under *Recent files* · and resumes.

## Real folders

A look at the library with the real series, read-only, in a data folder of its own (real-folders.log):

| Folder given | What the library made of it | Scan |
| --- | --- | --- |
| `<library>\Dragon Ball Z Complete` | **Dragon Ball Z**: 291 episodes in 16 seasons (`01. The SAIYAN Saga` … `16. The KID BUU Saga`), *Play* offering S01 E001; and **Dragon Ball - PSA** from the `5. PSAs (1988)` folder. real-1-grid.png, real-2-dbz-page.png | 0.2 s |
| `<library>\dbz` | Seven series: *01 Emperor Pilaf Saga*, *02 Tournament Saga*, *Android Saga*, *Imperfect Cell Saga*, *Dr. Stone*, *Dragonball Z · Season 4*, *Dragonball Z · Season 5*. real-3-grid.jpg | 0.2 s |

All nine series got a picture from a frame of an early episode. Two things in that table are the library reading the folders as they are, not as a person would:

- `<library>\dbz` holds two Dragon Ball folders, four Dragon Ball Z folders and Dr. Stone side by side. They are seven series because nothing in the folder names says which belong together. `Season 4` and `Season 5` are not joined either, since their neighbours are not seasons; they carry the show's name from their files so the two can be told apart. Merging series by hand is not built.
- Seasons 03 to 16 of the first folder are the empty placeholder files noted in M2. The library lists them as episodes; they cannot play.

## What the work shook out

Found on screen or on the real folders while building, and fixed in this build:

| Found | Fix |
| --- | --- |
| Two real series both came out as "Dragonball Z" | A lone folder that is purely a season name adds it: *Dragonball Z · Season 4* |
| An episode opened for a few seconds was stepped over by *Continue watching* (positions under 5 s are not kept as resume points) | It stays the episode to continue, from its start |
| Episode rows repeated the series name on every line | Rows drop it: under *Dragon Ball Z*, "S01 E001 - The New Threat"; a name that is only a number reads "Episode 1" |
| The card after a season's last episode wrapped its buttons onto two lines | Wider card |
| Series-page lists were centred under a left-aligned header | One left edge |
| The first test's stand-alone video was a copy of an episode, so it shared that episode's progress | The store is right to treat equal files as one; the test now cuts a clip of its own |

One check failed for a reason that was the check's, not the player's: after **H** the script expected the home grid, and the player had correctly returned to the series page the viewer came from. The check now expects that.

## Not covered

- **Playing from the library on the real series.** The real folders were scanned, named, given pictures and their pages opened; no episode was started from there. Playing goes through the same path as opening a file, which the rest of the regression exercises on the Saiyan Saga.
- **Next season on a real series.** Checked on a two-season test series and in unit tests (including "extras are skipped"). The 16-season folder could not be used: its later seasons are placeholders.
- **A drive that is not connected.** The scan skips such a folder and keeps what it knew; an episode on it says "Can't find … is its drive connected?". Neither was tried on screen.
- **Large libraries, slow disks, network shares.** The largest scan was 291 files in 16 folders on a local disk (0.2 s).
- **The viewer's own store.** Every run used its own data folder; `%APPDATA%\OffPlay` has never been opened by 0.6.0. The upgrade from a 0.5.0 store is covered by a unit test only.
- **Keyboard on the home screen.** Enter, **/** or Ctrl+F, Esc and Backspace work; moving between cards with the arrow keys is not built.

## Known limits of the library

- A series read wrongly cannot be corrected in the player: no merge, split, rename or poster choice. `poster.jpg` in the folder is the way to choose a picture.
- *Remove from library* hides a series; it comes back with *Undo*, or by adding its folder again.
- Settings and marked sections chosen under *This series* still belong to one season folder, as in 0.5.0. A setting for all series carries across seasons; one for a single season does not.
- A folder with one video, inside a folder that was added, shows as a series of one episode.
- Two copies of the same file share their progress, wherever they are.
