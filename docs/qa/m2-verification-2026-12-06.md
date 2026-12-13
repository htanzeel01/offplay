# OffPlay — M2 verification: three real series (build 0.5.0)

> December 6, 2026. Milestone M2 of the [roadmap](../roadmap.md#road-to-10), "Proven on real libraries". Evidence: evidence-2026-12-06-m2/. Earlier documents: [QA report](qa-report-2026-12-06.md) (`v0.3.0`), [fix verification](fix-verification-2026-12-06.md) (0.4.0).

## Result

**The M2 gate is met.** Each clause, and what it rests on:

| Gate clause | Result | Evidence |
| --- | --- | --- |
| Three real series | Dragon Ball Z (six folders, MKV and MP4, four naming styles), Dragon Ball (two MP4 folders named `001 Title`), Dr. Stone (MKV with chapters, a scene before every opening) — 186 files in nine folders | [Detection per folder](#detection-per-folder) |
| Right playback order in every folder | All nine folders, 186 files, in episode order | `OffPlay.Worker order <folder>` on each |
| No wrong auto-skip in any episode | No marker in the final run sits over story. Folders whose files have no opening get no marker at all | [Accuracy](#accuracy), [What the libraries shook out](#what-the-libraries-shook-out) |
| Intro found in at least 80% of episodes of at least two of the three | Dragon Ball Z: 125 of 125 in the four folders that have an opening. Dr. Stone: 6 of 6. Dragon Ball: its files have no opening, so there is nothing to find and nothing was offered | [Detection per folder](#detection-per-folder) |
| A 24-episode binge completes untouched | Season 4, episodes 116 to 139: 24 episodes in order, 23 *Up next* hand-overs, nothing pressed | season4/chain-24.log |

What that does and does not prove is in [Not covered](#not-covered). The two things to keep in mind: the binge starts each episode a few seconds before its end (it is the 23 hand-overs that are exercised, not nine hours of video), and only two of the nine folders have opening and credits times measured independently of the detector.

## Detection per folder

Final detector (version 4), each folder analysed from nothing into its own scratch store with `OffPlay.Worker analyze <folder> --fresh --db <file>`. "Trusted" means two neighbouring episodes agree where the section is, which is what auto-skip requires.

| Folder | Files | Container | Has an opening | Intros found | Credits found | Trusted | Time |
| --- | --- | --- | --- | --- | --- | --- | --- |
| DBZ · 01 Saiyan Saga | 35 | MKV | yes, at 0:00 | 35 | 35 | all | 81 s |
| DBZ · 02 Namek Saga | 32 | MKV | yes, at 0:00 | 32 | 32 | all | 80 s |
| DBZ · Season 4 | 32 | MKV, another release | yes, at 0:00 | 32 | 32 | all | 105 s |
| DBZ · Season 5 | 26 | MKV, a third release | yes, at 0:00 | 26 | 26 | all | 60 s |
| DBZ · Android Saga | 14 | MP4 | no (cut from the files) | 0 | 0 | — | 38 s |
| DBZ · Imperfect Cell Saga | 13 | MP4 | no (cut from the files) | 0 | 0 | — | 34 s |
| Dragon Ball · 01 Emperor Pilaf Saga | 13 | MP4 | no (cut from the files) | 0 | 0 | — | 47 s |
| Dragon Ball · 02 Tournament Saga | 15 | MP4 | no (cut from the files) | 0 | 0 | — | 53 s |
| Dr. Stone S1 (episodes 19–24) | 6 | MKV with chapters | yes, 18 s to 369 s in | 6 | 6 | all | 25 s |

"No" in the fourth column was checked by eye: contact sheets of the first and last minutes of several files in each of those folders show story from the first frame to the last. For those folders the right answer is no marker, and that is what the final detector gives.

## Accuracy

**Saiyan Saga, against times measured by hand** (all 35 episodes; unchanged from build 0.4.0): the intro's end is within 1.4 s on 31 episodes and 3.5 to 5.1 s early on four (their own opening differs in its last seconds); never more than 0.45 s late. Credits start within 0.65 s on all 35.

**Dr. Stone, against the chapters in the files** (`OP` and `ED`):

| Episode | Opening (chapters) | Detected | Start | End | Credits start |
| --- | --- | --- | --- | --- | --- |
| S01E19 | 369.0 – 459.0 | 369.4 – 460.8 | +0.4 s | +1.8 s | +0.8 s |
| S01E20 | 199.0 – 289.0 | 199.4 – 292.7 | +0.4 s | +3.7 s | +1.0 s |
| S01E21 | 98.0 – 188.0 | 98.5 – 191.2 | +0.5 s | +3.2 s | +0.8 s |
| S01E22 | 118.0 – 208.0 | 118.4 – 211.3 | +0.4 s | +3.3 s | +0.8 s |
| S01E23 | 111.0 – 201.0 | 111.5 – 204.2 | +0.5 s | +3.2 s | +0.8 s |
| S01E24 | 18.0 – 108.0 | 18.5 – 107.7 | +0.5 s | −0.3 s | +0.4 s |

The three seconds past the `OP` chapter are the episode title card, which every episode shares with the same music (frames checked); no story is skipped. The detected credits run to the end of the file, so they take in the 16-second preview of the next episode that follows the `ED` chapter.

In the player this series does not depend on the detector at all: chapters outrank fingerprints. On screen, *Skip Intro* in S01E22 went to the end of the `OP` chapter (3:28; the position read two seconds later was 3:30), not to the detector's 3:31, and *Skip Credits* went to the preview, then *Up next*.

**Namek, Season 4, Season 5** have no independently measured times. What supports them: every episode's opening is placed at 0:00 to 105–110 s and its credits at about 1354 s to the end, the same place as in the hand-measured folder, with two neighbours agreeing on every one; and frames around the detected end of the opening were looked at for episodes 108 and 150.

## What the libraries shook out

Found only because real folders were run, and fixed in this build:

| Found on | Problem | Fix |
| --- | --- | --- |
| Dr. Stone S01E19 | Its opening starts at 369 s, past the first 25% of the episode, which was all the detector listened to. 5 of 6 intros found | The opening is looked for in the first 40% (at most 10 minutes). 6 of 6 |
| DBZ Imperfect Cell Saga | Two episodes got a *Skip Intro* button over story: one episode recaps the other, so the two share a minute of audio. Button only, never an auto-skip, but wrong | In a folder with more than one neighbour to compare against, a section that only one neighbour confirms is not offered. A folder of two episodes still gets its button |
| Dragon Ball (`001 Title.mp4`) | Names that start with the episode number, with numbers in some titles | Names of a folder are read together; a number most names share is the title's, not the episode's |
| Saiyan Saga, on screen | With the data file damaged, the "Watch history is off" notice never appeared: it was cleared when the first video loaded | Shown once the first video has loaded |
| Dr. Stone, on screen | *Skip Credits* blinked off for a quarter of a second whenever detection updated the markers; a click in that moment would miss | The button is re-evaluated at once instead of on the next tick |
| Saiyan Saga, on screen | *Skip Intro* covered the bottom of the longer settings card | The card ends above the button while the button is up |

## What is new in 0.5.0

| Item | Roadmap | How it was checked |
| --- | --- | --- |
| Settings for one series, and for one session, from the ⚙ card (*Changes apply to*: All series / This series / This session) | Phase 2's last item | On screen: 7 checks |
| A series is recognised by its files, so its settings, marked sections and track choice follow a renamed or moved folder | D-15 | On screen (renamed folder, episode never played) + 4 store tests |
| Ordering: `E01E02`, `v2`, number-first names, numbers in titles, two shows in one folder | D-29 | Unit tests + all nine real folders |
| File identity samples the whole file, so an unfinished download is a different file; data stored by 0.4.0 moves across when the file is next opened | D-30 | Unit tests |
| A data file that cannot be opened is said on screen and on the ⚙ card | D-31 | On screen: 4 checks |
| *Undo* on a key: U or Ctrl+Z | M2 | On screen |
| `OffPlay.Worker order <folder>` | Tooling | Used for the order check |

"Skip recap" was on the M2 list and is **not built**. A recap is not audio that neighbouring episodes share at the same place, which is all this detector can see; it needs a different method and has moved to M4.

## On-screen runs

`tools\qa\controls_cases.ps1`, real player, its own data folder. Logs and screenshots are in the evidence folder.

| Run | Folder | Sections | Result | Log |
| --- | --- | --- | --- | --- |
| Whole regression on the **packaged** 0.5.0 player | Saiyan Saga | all eleven | 82 of 82: 81 in the whole run, and the one miss after the check itself was corrected (below) | regression.log, chain-rerun.log |
| Skip intro and credits where the opening is two minutes in | Dr. Stone | `skip -IntroStart 118 -AfterCredits 17` | 10 of 10 | skip.log |
| Controls, keyboard, five-episode chain on MP4 files | Dragon Ball · Pilaf Saga | `firstkey, buttons, keys, chain` | 35 of 35 | controls-chain.log |
| 24-episode binge | DBZ · Season 4 | `chain -Chain 24` | 5 of 5 | chain-24.log |

The whole regression includes the two new sections: `series` (10 checks: the Undo key, settings for one series and for one session, a renamed folder) and `store` (4 checks: a damaged data file).

Runs that failed on the way, and why, so the numbers above are not read as first-time passes:

- `series`, first run, 9 of 10: the test script misread a one-row answer from the store. The player was right.
- `store`, first three runs, 3 of 4: the notice bug in the table above. Two attempted fixes did not work; the third did.
- Dr. Stone `skip`, 9 of 10 once: the *Skip Credits* blink in the table above. Before that, one run failed two checks because the script tried to seek before the control bar was on screen.
- Whole regression, 81 of 82: the new episode-order check read the `01` of `S01 E031` as the episode number. The player had played 31 to 35 in order; the check was corrected and the section run again.

The Dr. Stone, Dragon Ball and Season 4 runs used the build from the source tree, made from the same code as the package minutes earlier; only the Saiyan Saga runs used the packaged player.

Unit and pipeline tests: **230 green** (Core 156 · Store 25 · Detection 49); build with 0 warnings.

## Not covered

- **The binge is 24 hand-overs, not 24 whole episodes.** Each episode is started a few seconds before its end. Nine hours of continuous playback have not been watched.
- **Per-episode truth exists for two folders** (Saiyan by hand, Dr. Stone by chapters). The other three folders with openings rest on consistency and two spot checks.
- **Dr. Stone is six episodes**, all from the end of a season. A full season, and a series whose opening changes mid-season, have not been run.
- **Upgrading a real 0.4.0 store** was tested on stores built by the tests, not on a store a viewer has used for weeks. A file that was only ever opened by `v0.3.0`, or that has moved since 0.4.0 last saw it, starts fresh under the new file identity.
- **Editing a file's container** (remuxing, adding subtitles) still makes it a new file to the store. That is inherent in identifying files by content.
- **Session-only settings** cover auto-next and the two auto-skips, not the countdown or the first-episode rule.
- Not re-run on a second machine, a second display scale, or with a library on a network drive.
