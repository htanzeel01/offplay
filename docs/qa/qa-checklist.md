# OffPlay — QA checklist

> Test cases for a release candidate. Written Dec 6, 2026 for the `v0.3.0` preview build; extended the same day for builds 0.4.0 and 0.5.0. Results of each run go in a dated report next to this file: [qa-report-2026-12-06.md](qa-report-2026-12-06.md) (first run, `v0.3.0`), [fix-verification-2026-12-06.md](fix-verification-2026-12-06.md) (0.4.0), [m2-verification-2026-12-06.md](m2-verification-2026-12-06.md) (0.5.0, three real series), [m3-verification-2026-12-06.md](m3-verification-2026-12-06.md) (0.6.0, the library), [m4-verification-2026-12-07.md](m4-verification-2026-12-07.md) (0.7.0, polish), [m5-verification-2026-12-07.md](m5-verification-2026-12-07.md) (0.9.0, installer and updates), [release-1.0-verification-2026-12-07.md](release-1.0-verification-2026-12-07.md) (1.0, the whole list on the installed build).

## Acceptance bar

1. **Headline requirement (owner, Dec 6, 2026):** when a video is opened from a folder, the viewer never has to go back and pick the next one. Episodes play one after another until the folder has nothing left, or the viewer chooses to turn that off.
2. **Benchmark:** the playing experience must be at least as good as the best streaming players (Netflix, and the players on the leading anime streaming sites). Section UX lists what those players give a viewer; every row OffPlay lacks is a gap against the bar.
3. **The plan's exit gates** ([plan.md](../plan.md#roadmap)): binges a 24-episode folder in the right order; no wrong skips on the test library; detects intros in most test series.

## Test environment

| Item | Value |
| --- | --- |
| Build under test | From 1.0: the installed program, `%LOCALAPPDATA%\OffPlay\current\` (player and worker as the setup put them there), always run with its own data folder. Earlier runs: the packaged `dist\` folder of each build |
| Real-media library | Dragon Ball Z, Saiyan Saga: 35 MKV episodes, 1080p h264, 24:13 each, no chapters, 4 audio tracks, 1 subtitle track, local NTFS disk. From 0.5.0 also: Namek Saga (32), DBZ Season 4 (32) and Season 5 (26) from two other releases, Android Saga (14) and Imperfect Cell Saga (13) as MP4 without openings; Dragon Ball, two MP4 folders (13 + 15) named `001 Title`; Dr. Stone, 6 MKV episodes with chapters and a scene before every opening |
| Synthetic library | `tools\make-test-library.ps1` (Signal, Chaptered, Quiet, Fade) |
| Harness | `tools\qa\OffPlayQa.psm1` (drives the overlay through UI Automation, captures the window) · `watch_session.ps1` (records a whole viewing session) · `player_cases.ps1` (the short cases, written for v0.3.0) · `controls_cases.ps1` (the regression for builds after v0.3.0, run in its own data folder; sections `firstkey, buttons, mouse, keys, menus, hide, skip, series, store, chain, cancel, library, polish, app, drop`, chosen with `-Only`; the `library` section cuts its own small library of two series from the folder's first video; `-Chain 24` for the 24-episode gate; `-IntroStart` and `-AfterCredits` for a series whose opening is not at 0:00; from 1.0 a `rows` section for the rows below that no other section covers) · `OffPlay.Worker order <folder>` (prints the order a folder would play in) · `OffPlay.Worker analyze <folder> --fresh --db <scratch file>` (detection without the player) · `store.py` (reads and seeds the store) · `firstrun_monitor.py` (times detection) |
| Oracles | `%APPDATA%\OffPlay\offplay.log` (one `Skip markers` line per file load) · the SQLite store (resume, watched, markers) · screenshots · hand-measured intro/credits timings |

Method codes: **E2E** = run in the packaged player on real media · **CLI** = worker or script · **Code** = verified by reading the code · **Unit** = covered by the unit suite.

## PL — Folder playlist

| ID | Test | Expected | Method |
| --- | --- | --- | --- |
| PL-01 | Open episode 1 of the 35-episode folder | All 35 queued in episode order, starting at episode 1 | E2E + CLI |
| PL-02 | Open an episode in the middle (E018) | Playback starts at E018; next is E019 | E2E |
| PL-03 | Run the playlist builder over every folder of the real library (`OffPlay.Worker order`) | Every folder in strictly ascending episode order | CLI |
| PL-04 | Folder also holds non-video files | Ignored | Code |
| PL-05 | Names that start with the episode number (`001 Title`), or whose title holds a number (`91 Days 04`) | Ordered by episode, not by the title's number | CLI + Unit |
| PL-06 | Double episodes (`S01E01E02`), re-releases (`05v2`), two shows in one folder | Each sorts where it belongs; the two shows play one after the other | Unit |

## AN — Auto-next (headline requirement)

| ID | Test | Expected | Method |
| --- | --- | --- | --- |
| AN-01 | Episode plays to its end | *Up next* card names the next file and counts down | E2E |
| AN-02 | Let the countdown run out | Next episode starts with no interaction | E2E |
| AN-03 | Press *Play now* | Next episode starts at once | E2E |
| AN-04 | Press *Cancel* on *Up next* | Nothing plays, and the viewer can still start the next episode from inside the player | E2E + Code |
| AN-05 | Binge the whole folder, E001 → E035, never selecting a file | 34 automatic advances; count every interruption that needs a click | E2E |
| AN-06 | *Still watching?* after N auto-plays | Prompt appears; *Continue* resumes the chain; *Stop* halts it | E2E |
| AN-07 | Turn *Still watching?* off entirely | Possible, so the folder can play to its end untouched | E2E + Code |
| AN-08 | Last episode (E035) ends | Playback stops cleanly: no card, no error, no loop | E2E |
| AN-09 | Auto-next switched off | Episode ends and nothing advances | E2E |
| AN-10 | Auto-skip credits on | *Up next* starts when credits begin, not after them | E2E |
| AN-11 | A file in the middle of the folder cannot be played | Chain does not stall; viewer is told | Code |
| AN-12 | Folder finished; a next season folder exists | The card offers *Next season*; with the setting on, *Up next* leads into it. Extras folders are not continued into | E2E + Unit |
| AN-13 | 24 episodes to the end of a folder, untouched (`-Only chain -Chain 24`) | 24 play in order, 23 *Up next* cards, no prompt, the idle card after the last | E2E |

## RW — Resume and watched state

| ID | Test | Expected | Method |
| --- | --- | --- | --- |
| RW-01 | Close mid-episode, reopen the same file | Resumes within 5 s of where it stopped | E2E |
| RW-02 | Episode finishes | Marked watched; resume position cleared | E2E |
| RW-03 | Come back to a series later | Player offers to continue at the episode and position last watched | E2E + Code |
| RW-04 | Rename or move a file | Resume, watched and markers follow it | Unit |
| RW-05 | Watched state visible to the viewer | A tick in the player's episode list and on the library's episode rows; *✓ Watched* on a finished series | E2E |
| RW-06 | A file that differs only in its middle (an unfinished download) | Is a different file to the store | Unit |
| RW-07 | A store written by 0.4.0, opened by 0.5.0 | Resume, watched state and markers move to the file's new identity when it is next opened | Unit |
| RW-08 | A store written by `v0.3.0` (no paths stored), opened by 1.0 | The same: each file's place and watched mark move to its new identity when it is next opened | Unit + E2E (a copy of a real 0.3.0 store) |
| RW-09 | Leave an episode inside credits that run to its end (Next, H, close) | It counts as watched, with no place to resume | E2E (`rows`) |

## SK — Skip intro, skip credits, auto-skip

| ID | Test | Expected | Method |
| --- | --- | --- | --- |
| SK-01 | **First open** of a never-analysed folder, episode starting with its intro | *Skip Intro* is offered while that first intro is still playing | E2E |
| SK-02 | Analysed folder, episode 1 from 0:00 | *Skip Intro* appears at the intro; pressing it lands at the intro's end (± 2 s of measured truth) | E2E |
| SK-03 | Auto-skip intro on, episode 2 | Intro skipped automatically; toast with *Undo*; *Undo* returns and it is not skipped again | E2E |
| SK-04 | First-episode rule | Episode 1 of a season is not auto-skipped unless the rule is switched on | E2E |
| SK-05 | Reach the credits | *Skip Credits* appears; note exactly where it lands (before or after the next-episode preview) | E2E |
| SK-06 | Auto-skip credits on | Credits skipped and the flow reaches *Up next* | E2E |
| SK-07 | Detection accuracy, all 35 episodes | Intro and credits boundaries within ± 2 s of measured truth; no marker over story content | CLI + ground truth |
| SK-08 | Confidence of real intros | High enough (≥ 0.9) that auto-skip actually fires | CLI |
| SK-09 | Mark an intro manually once | Applies to the next episode in the folder | E2E |
| SK-10 | Flip an auto-skip toggle while a file plays | Takes effect on the file playing | E2E |
| SK-11 | A series whose opening follows a scene (`-IntroStart`) | *Skip Intro* is offered inside the opening and nowhere before it; auto-skip and *Undo* work there | E2E |
| SK-12 | Folders whose files have no opening or credits | Nothing is offered | CLI |
| SK-13 | Something only two episodes of a larger folder share (a recap) | Not offered as an opening | CLI + Unit |
| SK-14 | *Undo* from the keyboard (U or Ctrl+Z) while the toast is up | Goes back to where the skip started | E2E |
| SK-15 | Chapters: an `Opening` with no length, an `OP` as the last chapter, titles on a Turkish Windows | No intro from the first two; titles still recognised | Unit |
| SK-16 | A short preview (under 20 s) after the credits | Not counted as credits: *Up next* at the credits does not cut it off | Unit + CLI |

## DT — Detection engine

| ID | Test | Expected | Method |
| --- | --- | --- | --- |
| DT-01 | Analyse the 35-episode folder while episode 1 plays | Total time and CPU load recorded; playback stays smooth | E2E |
| DT-02 | Close the player part-way through analysis | Work done so far is kept | E2E + Code |
| DT-03 | Open the folder a second time | No re-analysis; markers available immediately | E2E |
| DT-04 | Worker CLI on the same folder | Same markers as the in-player run | CLI |

## ST — Settings

| ID | Test | Expected | Method |
| --- | --- | --- | --- |
| ST-01 | Change every ⚙ setting, restart | All values persist | E2E |
| ST-02 | *Up next* countdown value | Countdown runs for that many seconds | E2E |
| ST-03 | Different settings for one series (⚙ → *This series*) | Stored for that series only; the card says the series has its own settings; *Use the general ones* removes them | E2E |
| ST-04 | A change for this session only (⚙ → *This session*) | Applies at once, is not stored, and is gone the next time the player starts | E2E |
| ST-05 | Rename the series folder, open an episode never played | The series' own settings are still in force | E2E |

## UX — Player basics against the streaming benchmark

Each row is something a Netflix-class player gives the viewer. **Has** = discoverable on screen; **Hidden** = works only through an unlabelled key; **Missing** = not there.

| ID | Capability | Method |
| --- | --- | --- |
| UX-01 | Play / pause control on screen, and by clicking the video | E2E + Code |
| UX-02 | Timeline: position, duration, drag to seek | E2E + Code |
| UX-03 | Skip back / forward 10 s | E2E + Code |
| UX-04 | Volume and mute | E2E + Code |
| UX-05 | Fullscreen (button and double-click) | E2E + Code |
| UX-06 | Next / previous episode buttons | Code |
| UX-07 | Episode list inside the player | Code |
| UX-08 | Audio track and subtitle selection (the test files have 4 audio tracks) | E2E + Code |
| UX-09 | Playback speed | E2E + Code |
| UX-10 | Keyboard shortcuts (space, arrows, F, M) | E2E |
| UX-11 | Title and episode name shown | E2E + Code |
| UX-12 | Controls and cursor hide while watching | Code |
| UX-13 | Remembers audio / subtitle choice per series | E2E (`app`) |
| UX-14 | Opening media: drag and drop, file association, recent files | E2E (`drop`, `library`, install test) |
| UX-15 | Thumbnail preview while seeking | E2E (`polish`) |
| UX-16 | Clear message when a file cannot be played | E2E (`app`) |

## LB — Library (from build 0.6.0)

| ID | Test | Expected | Method |
| --- | --- | --- | --- |
| LB-01 | Start the player with no file, nothing ever added | The library, saying it is empty, with *Add a folder…* and *Open a video…* | E2E |
| LB-02 | Give it a folder that holds two series (button, drop, or argument) | Both appear in *Your series*, named after the show; the folder's files are untouched | E2E |
| LB-03 | A folder of season folders (`Season 1`, `S02`, `01. Name`, `Specials`) | One series; seasons in order, extras last | Unit + E2E |
| LB-04 | Folders side by side that are not seasons | Each its own series; two that would share a name are told apart | Unit + real folders |
| LB-05 | A series with `poster.jpg`; a series without | The file is used; the other gets a frame from an early episode | E2E |
| LB-06 | Click a series, click *Play* | Its first episode plays: a second series is two clicks from a cold start | E2E |
| LB-07 | Leave an episode part-way, close the player, start it with no file | The episode is the first *Continue watching* card, with a progress bar; one click resumes within 5 s of where it stopped | E2E |
| LB-08 | Finish an episode, return to the library | *Continue watching* offers the next episode from its start; an episode opened for a few seconds is not stepped over | Unit |
| LB-09 | Series page after watching | *Resume* / *Continue* names the right episode; rows show a tick or the time left | E2E |
| LB-10 | **H** or the Library button while a video plays | Back to the library (the series page it was started from); the position is kept | E2E |
| LB-11 | Search | Narrows *Your series* by name; no match shows none | E2E |
| LB-12 | *Remove from library*, then *Undo* | The series leaves the home screen, its files stay; *Undo* brings it back | E2E |
| LB-13 | Play a video that belongs to no series | Listed under *Recent files*, not as a series; resumes from there | E2E |
| LB-14 | Play an episode of a series never added | The series joins the library by itself | Code |
| LB-15 | Add an episode to a folder while the player is open; return to the library | The new episode is listed | Code |
| LB-16 | A library folder on a drive that is not connected | Its series stay listed; playing one says the file cannot be found | Code |
| LB-17 | A store written by 0.5.0, opened by 0.6.0 | Upgrades in place and keeps its data; the library starts empty | Unit |
| LB-18 | The real library (`<library>\Dragon Ball Z Complete`) | One series, 16 seasons, 291 episodes, a picture; scan well under a second | Real folders |

## PO — Polish (build 0.7.0)

Numbered PL-01 … PL-22 until 1.0, which clashed with the playlist rows; the M4 verification describes them without the numbers.

| ID | Test | Expected | Method |
| --- | --- | --- | --- |
| PO-01 | Point at the timeline, and drag along it | A picture of that moment with its time (benchmark row UX-15); pointing does not seek | E2E |
| PO-02 | An episode whose intro and credits are known | Strips under the timeline at those places; the preview over one names it | E2E |
| PO-03 | Play into credits that run to the file's end | *Up next* appears while they play, with the countdown and **Watch credits**; *Skip Credits* steps aside | E2E |
| PO-04 | Let that countdown run out | The next episode starts; the one left counts as watched, with no resume point | E2E |
| PO-05 | **Watch credits** | The card goes, the credits play on, the usual *Up next* follows the last frame | E2E |
| PO-06 | Subtitles menu: delay, size, height; Audio menu: delay; keys Z / X, Shift+Z / X | Change in steps, say so, and are stored with the series; another episode opens with them | E2E |
| PO-07 | **.** and **,** | One frame forward / back; the picture stays paused | E2E |
| PO-08 | Ctrl+S, or More → Take a screenshot | The frame as a PNG in the screenshots folder, and a note saying so | E2E |
| PO-09 | **I**, or More → Mini player; again to leave | A small window, on top, in the screen's corner, with play, next, timeline and More; then the window as it was | E2E |
| PO-10 | A media key while another window is in front | The player pauses / plays / goes on. Checked with the message Windows passes on, not a real key (a real key would also reach other players on the machine) | E2E |
| PO-11 | Windows' media overlay | Lists the player with the episode's name, playing or paused; Pause and Play pressed there reach the player | E2E |
| PO-12 | Sleep timer: After this episode | The title strip says so; no *Up next* at the credits; after the last frame the player stops and says why | E2E |
| PO-13 | Sleep timer: after N more episodes; in N minutes | Counts episodes started; pauses at the minute | Code |
| PO-14 | An episode that opens with a recap, played after the one before it | **Skip Recap** over the recap, a pink strip on the timeline; the button lands at the recap's end; never skipped by itself | E2E + Unit |
| PO-15 | An episode with nothing from the previous one; a few familiar frames; the same intro in both | No recap offered | Unit |
| PO-16 | Close the player and start it again | The window is where it was, at the size it had | E2E |
| PO-17 | Close the player during an episode | No timeline pictures left in the data folder | E2E |
| PO-18 | Library: arrow keys, Enter | A frame moves over cards, rows and buttons as they lie; Enter opens the framed one | E2E |
| PO-19 | Library: Rename, then an empty name | The series shows and sorts under the new name, after a restart too; empty brings the folder's name back | E2E + Unit |
| PO-20 | Library: Choose poster, then Automatic poster | The picture is used and a copy kept with the player's data; taking it back removes the copy | E2E + Unit |
| PO-21 | A setting or adjustment made under *This series* in Season 1 | Holds in Season 2 | E2E + Unit |
| PO-22 | A store written by 0.6.0, opened by 0.7.0 | Upgrades in place and keeps its data | Unit |

## IN — Installer, updates and the app (build 0.9.0)

The install cases run a test copy with its own name and data folder (`tools\package.ps1 -PackId OffPlayQA -DataDir …`), so the viewer's own install and history are never touched; the script that drives them is described in the M5 verification.

| ID | Test | Expected | Method |
| --- | --- | --- | --- |
| IN-01 | Run the setup as a user who is not an administrator | Installs into `%LOCALAPPDATA%\<id>` with no elevation prompt; listed in Installed apps; a Start-menu entry | E2E |
| IN-02 | Start it from the Start menu | Starts, keeps its data in its data folder, looks for updates and finds none | E2E |
| IN-03 | A video's **Open with** list | Lists OffPlay | E2E |
| IN-04 | Open a video as the registered video type (what a double-click runs once OffPlay is chosen) | It plays in OffPlay | E2E |
| IN-05 | Open a second video while one plays (Explorer, or the command line) | The running window plays it; no second player | E2E |
| IN-06 | Put 0.9.1 in the update folder; start 0.9.0 | 0.9.1 is downloaded in the background and announced; the program is unchanged while it runs | E2E |
| IN-07 | Start it again | 0.9.1 is put in place first; watch history unchanged | E2E |
| IN-08 | Uninstall, answer **Yes** | Program, shortcuts, Open with entries and uninstall entry gone; the data folder kept | E2E |
| IN-09 | Install again | The kept history is there | E2E |
| IN-10 | Uninstall, answer **No** | All of the above gone, and the data folder too | E2E |
| IN-11 | All of IN-01 … IN-10 on a clean Windows account | As above | Not yet run |
| IN-12 | ⚙ → OffPlay: version, update status, *Look for updates* switch, data folder, error report, default player | Shown; the switch is stored; a copy that was not installed says it does not update | E2E |
| IN-13 | **Save an error report** | A text file in `reports\` with the version, Windows and the log | E2E |
| IN-14 | End the player by force, start it again | It says it closed unexpectedly and offers a report; a normal close leaves no mark | E2E |
| IN-15 | Detection | Runs in `worker\OffPlay.Worker.exe` at below-normal priority; cancelled when the folder changes; none left after the player closes | E2E |
| IN-16 | Library: split a series of season folders; join; add one series to another; separate | Each shows at once and survives a rescan; nothing on disk changes | E2E + Unit |
| IN-17 | A store written by 0.7.0, opened by 0.9.0 | Upgrades in place (schema 8) and keeps its data | Unit |

## RB — Robustness

| ID | Test | Expected | Method |
| --- | --- | --- | --- |
| RB-01 | Close the window during playback | Clean exit; position saved; no helper process left behind | E2E |
| RB-02 | Display scaling 125% | Overlay cards aligned and unclipped | E2E |
| RB-03 | Independent code audit, playback flow | Defects listed with severity | Code |
| RB-04 | Independent code audit, detection and store | Defects listed with severity | Code |
| RB-05 | Unit suite | All green | Unit |
| RB-06 | The data file cannot be opened (damaged or locked) | The viewer is told, on screen and on the ⚙ card; the video plays; *This series* cannot be chosen | E2E |
