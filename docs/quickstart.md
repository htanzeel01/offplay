# OffPlay — Quick start

OffPlay turns a folder of episodes into a streaming-style binge experience: open one
episode anywhere and its whole folder becomes the playlist.

## Install it

1. Run **OffPlay-win-Setup.exe**. It installs for you alone, into
   `%LOCALAPPDATA%\OffPlay`, with no administrator prompt, and puts OffPlay in the Start menu
   and on the desktop. No .NET runtime is needed: everything is bundled.
   The installer is not signed yet, so Windows SmartScreen may say it does not know it:
   **More info → Run anyway**.
2. Start OffPlay. It opens on your library, which is empty the first time. Click **Add a folder…** and
   pick the folder your series are in, or click **Open a video…** (or press Ctrl+O, or drop a
   file or a folder on the window).
3. To have a double-click on a video play in OffPlay: right-click a video → **Open with** →
   **Choose another app** → **OffPlay** → **Always**. Or ⚙ → *Make OffPlay the default player…*,
   which opens Windows' Default apps on OffPlay's page. Windows lets only you make that choice;
   no program can make it for you. Until then OffPlay is in every video's **Open with** list.

Opening a second video while OffPlay is running plays it in the window you have, not in a
second player.

**Without installing:** unzip `OffPlay-v1.0.0-win-x64.zip` anywhere and start
**OffPlay.Shell.exe**. That copy does not update itself and is not in Open with. A path on the
command line works with either: a video plays at once
(`OffPlay.Shell.exe "D:\Shows\Some Show\S01E01.mkv"`), a folder is added to the library
(`OffPlay.Shell.exe "D:\Shows"`).

> This describes OffPlay 1.0. The older `v0.3.0` zip (once called 1.0.0) has no controls and
> places skip markers wrongly; do not use it.

## Updates

An installed OffPlay looks for a newer build a few seconds after it starts, fetches it in the
background, and says so: **OffPlay 1.0.1 is ready — Restart now**. Ignore it and the update is
put in place the next time OffPlay starts; nothing is ever changed while you watch. Your
history, library and settings carry over. ⚙ → *Look for updates when OffPlay starts* switches
this off; **Look now** looks at once.

Builds come from a folder for now: the one named in `update-source.txt` beside the program
(on this machine, the project's `releases` folder). A folder on another PC or a share works the
same way. OffPlay makes no other connection.

## Uninstall

**Settings → Apps → Installed apps → OffPlay → Uninstall.** OffPlay asks whether to keep your
watch history: **Yes** keeps the data folder (where you stopped, what you watched, your library
and settings) for a later install; **No** deletes it. With no answer in 25 seconds it is kept.
The program, its Start-menu and desktop entries and its Open with entries are removed either way.

## The library

- **Your series** is a grid of what the player found in the folders you added. A folder of
  episodes is a series. A folder whose subfolders are named like seasons (`Season 1`, `S02`,
  `01. The Saiyan Saga`, `Show S1`, `Specials`) is one series with those seasons. Anything
  else that holds videos, however deep, is a series of its own. Nothing is copied, moved or
  renamed: the library is only a reading of your folders.
- You do not have to add anything: the first time you play an episode, its series joins the
  library by itself. A single video in a folder is not a series; it is listed under
  **Recent files**.
- **Continue watching** is the top row: the episode you stopped in, with a bar for how far you
  were, or the next one if you finished it. One click and it plays from that second.
- Click a series for its page: **Play / Resume / Continue**, its seasons, and every episode
  with a tick when watched and the time left when part-way. Any row plays that episode.
- Each series gets a picture. A `poster.jpg`, `folder.jpg`, `cover.jpg`, `fanart.jpg`,
  `backdrop.jpg` or `thumb.jpg` (or `.png`) in the series folder is used; without one the
  player takes a frame from an early episode. Nothing is looked up on the internet.
- The search box filters the series by name. **Remove from library** on a series page hides
  it (with Undo); the files and your history are untouched, and adding its folder again
  brings it back.
- **Rename** on a series page gives the series a name of your own; an empty name brings the
  folder's name back. **Choose poster** takes any picture (a copy is kept with the player's
  data); **Automatic poster** goes back. Neither touches the folder or its files, and both
  outlive a rescan.
- The arrow keys move an orange frame over the cards, rows and buttons; Enter does what a
  click on the framed one would.
- **Split into one series per season** (on the page of a series with season folders) lists each
  season as a series of its own; **Join the seasons again** on any of them undoes it.
  **Add a series to this one…** makes another series of the same added folder part of this one:
  its episodes follow as seasons, in the order you add them, and a story told across folders
  plays on through them. **Separate the merged series** undoes it. Nothing on disk changes,
  and both outlive a rescan. Only series found under the same added folder can be merged.
- From a video, the house button on the control bar or **H** goes back to the library, and
  keeps your place. The library looks through its folders again when the player starts and
  each time you return to it, so new episodes show up.
- When a season's last episode ends, the card offers **Next season**. Switch on *After a
  season, go on to the next one* on the ⚙ card and the next season follows by itself, with the
  usual **Up next** countdown. Folders like `Specials`, `OVA` and `Extras` are listed with
  the series but never continued into.

## What to expect

- Opening a file queues every video in its folder in natural episode order (S01E02 before S01E10).
  Names are read together, so `001 Title`, `Show - 05v2`, `S01E01E02` and `91 Days 04` all sort
  where they belong; two shows in one folder each play through before the other starts.
- When an episode ends, an **Up next** card counts down; use **Play now** / **Cancel**.
  The folder plays to its last file without asking. A **Still watching?** prompt after N
  episodes in a row is available on the ⚙ card and is off by default.
- Where the credits are known and run to the end of the file, **Up next** appears when they
  start, while they play: the countdown runs, **Play now** goes on at once, **Watch credits**
  takes the card away. The episode counts as watched either way. Pausing also stops the
  countdown. *Show Up next when the credits start* on the ⚙ card turns this off.
- Point at the timeline (or drag along it) for a small picture of that moment and its time.
  The pictures are made in the background during an episode's first seconds. Coloured strips
  under the timeline show the opening (orange), a recap (pink) and the credits (violet).
- **Skip Recap** appears over the part of an episode that shows the previous one again (where
  an episode repeats the previous one's last scene after its title card, that is skipped
  too). It is found by comparing the pictures of the two episodes, both after the opening
  ("last time on …") and, where the opening comes later, before it ("Previously on …"). The
  episode on screen and the next one are searched as they play; once the folder's openings and
  credits are known, the rest of the folder's recaps are worked out in the background too
  (a minute or two per episode), so from then on every episode has its button from the start.
  On a first sitting the search waits for the openings and credits to be found (up to two
  minutes), so the first episode can get its button late, or not at all if its recap is
  short. *Auto-skip recap* on the ⚙ card (off at first) skips a found recap by itself, once
  per episode, with **Undo**.
- Move the mouse for the control bar: play/pause, timeline, ±10 s, previous / next, volume,
  speed, audio track, subtitles, the episode list, **More** (⋯) and fullscreen. Previous goes
  to the episode before in one press; left in the middle, the episode keeps its place and an
  **Undo** (or U) takes you back to it. Home starts the episode on screen over. Click the
  picture to pause, double-click for fullscreen, scroll for volume. Audio and subtitle choices
  are remembered per series.
- The Subtitles menu also sets the subtitles' **delay**, **size** and **height**, and the Audio
  menu the **audio delay**, in steps; all four are remembered for the series.
- **More** (⋯) holds the **mini player** (a small window that stays on top of the others, in
  the corner of the screen; **I** or Esc to leave), **Take a screenshot** (the frame as a PNG in
  `Pictures\OffPlay`) and the **sleep timer**: stop after this episode, after one, two or three
  more, or in 30, 60 or 90 minutes. The title strip says when the player will stop.
- The keyboard's and a headset's media keys (play/pause, next, previous, stop) work while
  another window is in front, and the player appears in Windows' own media overlay (beside the
  volume flyout, on the lock screen) with the episode's name and the same buttons.
- The window reopens where you left it, at the size it had, maximised or fullscreen if it was.
- Keys: Space pause · ← → 10 s (Shift: 60 s) · ↑ ↓ volume · M mute · F fullscreen ·
  N / P next / previous episode · Home start over · S or Enter skip · U or Ctrl+Z undo · [ ] speed ·
  A audio · C subtitles · 0–9 jump · H library · Ctrl+O open · Esc back ·
  **.** and **,** one frame forward / back · Z / X subtitles 0.1 s earlier / later (with Shift:
  the sound) · Ctrl+S screenshot · I mini player.
  In the library: the arrow keys move over the cards and Enter opens the framed one; with
  nothing framed, Enter plays the first *Continue watching* card (or the open series);
  Ctrl+F or / goes to the search box, Esc or Backspace leaves a series page.
- The episode list on the control bar shows a tick beside episodes you have watched and the
  time left beside one you stopped in.
- **Skip Intro / Skip Credits** buttons appear during the opening and the credits. Auto-skip
  (⚙ top-right) is off by default; every automatic skip shows an **Undo** toast; intros are
  never skipped in a season's first episode unless you opt in.
- The ⚙ card's **Changes apply to** line chooses where a change goes: *All series* (the general
  settings), *This series* (the series you are watching, in all its seasons, remembered), or *This session*
  (auto-next and the two auto-skips, until you open another folder or close the player). A
  series with its own settings says so, with a button to go back to the general ones.
- A series is recognised by its files, not by where they are: rename or move the folder and its
  settings, the sections you marked and its audio and subtitle choice are still there.
- Detection is automatic and quiet. The first time you open a folder, the episode on screen
  and its neighbours are compared first, so *Skip Intro* shows up a few seconds in; the rest of
  the folder follows in the background (about two seconds per episode) and is never analysed
  again. It works by finding the audio that neighbouring episodes share, so it needs at least
  two episodes of a series in the folder, and three for auto-skip: a section is skipped
  automatically only when two neighbours agree where it is. In a folder of just two episodes you
  get the button; in a bigger one, something only two episodes share (one recapping the other)
  is not offered at all. The opening is looked for in the first 40% of each episode, so one
  that follows a long opening scene is found too.
- *Skip Credits* jumps to the next episode's *Up next* card when nothing follows the credits.
- Pause and close freely — each file resumes where you stopped; finished episodes are marked.
- A file that cannot be played (damaged, half-downloaded, not a video) says **Can't play …**
  and the next episode is offered as if it had ended, so one bad file does not end the evening.
- Chapters named Opening / Credits in MKVs work instantly, with no analysis at all.

## Where your data lives

⚙ → **Open data folder** shows it: `%APPDATA%\OffPlay\` — `offplay.db` (resume positions, watched marks, markers, settings, the
library), `posters\` (the frames taken for series without a picture, and the posters you
chose), `window.json` (where the window was) and `offplay.log` (startup + detection
diagnostics). The timeline's pictures live in `thumbs\` only while an episode plays.
Delete the folder to reset everything. Screenshots are not there: they go to `Pictures\OffPlay`.
Set the environment variable `OFFPLAY_DATA_DIR` to keep the data somewhere else.

**Something went wrong?** ⚙ → **Save an error report** writes a text file into `reports\` in
the data folder: the version, Windows, and the log's errors and last lines. It names the
files the player opened and nothing else of yours; attach it to a message. If OffPlay closed
without being closed (a crash, or Windows shutting it down), it offers this when it next starts.

If the data file cannot be opened (damaged, or locked by something else), the player says so
when it starts and on the ⚙ card, and plays without saving anything until that is put right.

Upgrading from `v0.3.0` or `v0.4.0`: your watch history, settings and marked sections are kept.
Detected skip markers from an older build are discarded on first start and each folder is
analysed again when you next open it. Build 0.5.0 also identifies files more strictly; a file
keeps its history if it was opened in 0.4.0 from where it is now. Coming from 0.5.0, the
library starts empty: add your folders, or just play — each series appears the first time one
of its episodes is opened, with the history it already had. Coming from 0.6.0, everything is
kept; a setting stored for one season folder still holds there, and what you set from now on
under *This series* holds in every season. Coming from 0.7.0 (the zip), the installed OffPlay
uses the same data folder, so everything is there. Coming from 0.9.0, 1.0 is the same data
format: nothing changes.

## Good to know

- Merging follows the library, not the playlist: opening an episode still plays its own
  folder to its end, and the next folder follows through *After a season, go on to the next
  one* only where the folders are seasons of one series on disk.
- The sections you mark by hand (intro, credits) still belong to one season folder: seasons
  often have different openings.

- **DRM-free files only.** Store purchases (iTunes, Google Play, Movies Anywhere) are
  protected and will not play — that is by design, not a bug.
- Everything is offline: no telemetry, no network calls, no accounts. The only thing OffPlay
  looks at outside your folders is its update folder.
- Analysis runs in a process of its own (`worker\OffPlay.Worker.exe`), at low priority: a
  file that hangs or crashes a decoder cannot take the player down with it.
- Offline analysis CLI: `worker\OffPlay.Worker.exe analyze <folder>` runs the same detection
  without the UI; append `--fresh` to re-analyze everything, `--db <file>` to write to another
  store. Ctrl+C stops it cleanly. `worker\OffPlay.Worker.exe order <folder>` prints the order the
  player would play the folder in.
- Third-party components and licenses: `THIRD-PARTY-NOTICES.md`. OffPlay itself is GPL-2.0-or-later.
