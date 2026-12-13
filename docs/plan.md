# Offline Video Player — Project Plan

> Source: `Documents/hobby/Offline Video Player — Project Plan.docx.pdf` (Nov 30, 2026 · Tanzeel Rehman).
> Raw text extraction: [plan-source-extract.txt](plan-source-extract.txt).
> Executing copy for the **OffPlay** repository. Decisions taken during the build are marked inline.

## Vision and problem

A free, open-source desktop video player for people with large offline libraries: it plays a folder of episodes like a streaming service, with skip intro, skip credits and auto-next — and no server or subscription.

The old Windows Movies & TV app played the next file in a folder automatically; its replacement does this worse. Streaming apps trained people to expect skip-intro and up-next, but owners of DRM-free files, disc rips and personal recordings rarely get those features without running a media server.

- **What it is:** a fast local player built on a proven playback engine, with smart folder playback on top.
- **What it is not:** a streaming client, a media server, a downloader, or a tool to play or remove DRM-protected store purchases.
- **Target user:** someone with hundreds of episodes and films in folders on a local or network drive, who wants to open a folder and binge it without setup.
- **Reality check:** existing tools cover parts of this (mpv with scripts, MPC-HC folder playback, Jellyfin's Intro Skipper plugin). Our edge is doing all of it in one simple app with no server.

## Core features

Six features define v1.0; everything else is secondary.

| Feature | What the user gets | Phase |
| --- | --- | --- |
| Folder playlist | Open one file and every video in its folder is queued in the right episode order | 1 |
| Auto-next | When an episode ends, an "Up next" card counts down and plays the next file | 1 |
| Resume | Each file reopens where you stopped; watched episodes are marked | 1 |
| Skip intro/credits button | A button appears during a known intro or credits section | 2 |
| Auto-skip | Intros and credits are skipped automatically, with an Undo toast | 2 |
| Automatic detection | Intros found by comparing audio across episodes, no manual work | 3 |

## Architecture

A thin native shell around **libmpv**, with our own logic for playlists, markers and settings, and a background worker for intro detection. **shell · core · engine · store · worker** — the shell only draws the UI; the core decides what plays and what to skip, libmpv plays it, and the worker writes markers to the store in the background.

- **Playback engine:** libmpv — mpv embedded as a library, with FFmpeg underneath. Chosen over libVLC for its clean embedding API, strong hardware decoding and scripting model. libVLC remains a viable fallback.
- **App shell:** ✅ **Decided Dec 1, 2026 — C# with Avalonia** (cross-platform .NET XAML UI). WinUI 3 was the Windows-first alternative; Qt/QML in C++ the other cross-platform option. Electron is ruled out as a poor fit for native video rendering.
- **Local data store:** SQLite. Holds resume positions, watched state, intro/credits markers and per-series settings. Keyed by a **file hash, not the path**, so data survives renaming or moving files.
- **Detection worker:** a background process that analyses a folder's episodes with FFmpeg and Chromaprint, writes markers to the store, and never blocks playback.

Architecture diagram (transcribed from the PDF, Dec 6, 2026) — *A thin shell over libmpv, with intro detection in the background*:

| Layer | Box | Contents |
| --- | --- | --- |
| App shell | C# or Qt (decision open at the time) | Player window, controls, Up next card, skip button, Undo toast |
| Player core (our code) | Playlist builder | Folder scan, natural sort, episode parsing, auto-next |
| Player core (our code) | Skip logic | Markers, confidence check, auto-skip with Undo |
| Player core (our code) | Settings resolver | Session, series, global; resume and watched state |
| Below the core | libmpv | Playback, hardware decoding, FFmpeg decoders |
| Below the core | SQLite store | Resume, watched, markers; keyed by file hash |
| Below the core | Detection worker | FFmpeg + Chromaprint; background, never blocks; writes to the store |
| Bottom | Your video files | Local or network folders, DRM-free |

## Feature: folder playlist and auto-next

Opening any video builds a playlist of its folder; when an episode ends, an *Up next* card counts down and plays the next one unless the user cancels.

Building the playlist:
1. Scan the opened file's folder for video files.
2. Sort with **natural sort**, so Ep 2 comes before Ep 10.
3. Parse episode patterns (`S01E02`, `1x02`, `- 02 -`) to fix order when names are messy.
4. Start at the opened file, not the first file.

Guardrails:
- Countdown length is configurable, with *Play now* and *Cancel* buttons.
- A *Still watching?* prompt appears after a set number of auto-plays, so a sleeping viewer does not lose their place.
- Playback stops cleanly at the last file. Continuing into the next season folder is optional and off by default.
- If auto-skip credits is on, Up next starts when credits begin; otherwise at the true end, which protects post-credit scenes.

## Feature: skip intro, skip credits, auto-skip

Markers come from four sources, cheapest and most reliable first; only trusted markers are auto-skipped, the rest get a manual button.

| Tier | Source | How it works | Auto-skip allowed |
| --- | --- | --- | --- |
| 1 | Embedded chapters | MKV chapters named Opening, OP, ED or Credits | Yes |
| 2 | Manual marking | User marks intro once per series; applies to every episode in the folder, with per-episode offset | Yes |
| 3 | Audio fingerprint | Shared audio across episodes found with Chromaprint, as Jellyfin's Intro Skipper does | Only above a confidence threshold |
| 4 | Black frames / silence | Credits found near the end of the file | Button only |

Starting heuristics for tier 3 (from Intro Skipper's defaults): the intro sits within the first 25% or 10 minutes of an episode (whichever is smaller) and runs 15 seconds to 2 minutes; credits run under 4 minutes.

Auto-skip guardrails:
- Every auto-skip shows an *Intro skipped* toast with **Undo** (and a hotkey) that jumps back.
- Optional rule: do not auto-skip in the first episode of a season or session.
- If the user seeks back into the intro deliberately, it is not skipped again.

Playback flow diagram (transcribed from the PDF, Dec 6, 2026) — *Every automatic step has an off switch or an undo*:

1. Episode plays.
2. Trusted intro and auto-skip on? **Yes:** skip, show Undo toast. **No:** show Skip intro button.
3. Credits or end reached.
4. Auto-next on? **No:** stop, keep position.
5. Auto-play limit reached? **Yes:** ask *Still watching?* and continue only when the user confirms.
6. Up next countdown, then play the next file (back to step 1).

Auto-skip only acts on trusted markers and always offers Undo; auto-next only continues past the auto-play limit after the user confirms.

## Settings model

Settings resolve at three levels, and the most specific wins: **session toggle → series/folder override → global default**.

| Setting | Global default | Per series | Per session |
| --- | --- | --- | --- |
| Auto-skip intro | Off | Yes | Yes |
| Auto-skip credits | Off | Yes | Yes |
| Auto-next | On | Yes | Yes |
| Up next countdown (seconds) | 10 | Yes | No |
| Still watching? after N auto-plays | 3 | No | No |
| Skip intro in first episode of season | No | Yes | No |
| Continue into next season folder | Off | Yes | No |

Defaults are proposals: auto-skip ships **off** so first-time users see the feature before trusting it. Per-series overrides live in the SQLite store next to the markers.

## Roadmap

Four phases, each ending in a usable release; no dates are set yet because team size and hours per week are still open. Each phase has an exit gate: the release is not cut until every criterion in the plan's roadmap diagram is met. Phase 1 alone already beats the current Windows Media Player for folder binge-watching; each later phase adds one layer on top.

Roadmap diagram (transcribed from the PDF, Dec 6, 2026) — *Four phases, each ending in a usable release*:

| Phase | Name | Scope | Exit gate |
| --- | --- | --- | --- |
| 1 | MVP | libmpv in the shell · Folder playlist · Auto-next + countdown · Resume, watched state · Still watching? prompt | Binges a 24-episode folder in right order |
| 2 | Skip markers | Chapter-based markers · Manual intro marking · Skip button · Auto-skip + Undo · Per-series settings | No wrong skips on the test library |
| 3 | Auto-detection | Detection worker · Chromaprint matching · Confidence threshold · Credits detection · Background caching | Detects intros in most test series |
| 4 | Library and polish | Series library view · Posters, badges · Subtitle/audio memory · Next-season continue · Installer, updates | 1.0 release with installer and updates |

*(The PDF's three diagrams are images that the text extraction could not read. Until Dec 6, 2026 they were missing from this file, and Phase 4 was wrongly reconstructed as "tier-4 detection, cache, settings, packaging". They are transcribed above and in the Architecture and auto-skip sections. Live status against this table is in [roadmap.md](roadmap.md).)*

## Risks, legal and security

The biggest risk is user expectation: much "bought" digital video is DRM-protected and this player will not play it.

| Risk | Impact | Mitigation |
| --- | --- | --- |
| DRM-protected purchases (iTunes, Movies Anywhere, Google Play) | Users expect their store purchases to play | Support DRM-free files only; never circumvent DRM (illegal in many places, e.g. DMCA §1201 in the US); say so plainly on the project page |
| Licensing | Distributing a GPL build forces GPL on the whole app | Decide license early. mpv is GPLv2+ by default and LGPLv2.1+ with `-Dgpl=false`; FFmpeg must also be built without GPL parts for an LGPL build. **→ Decision: GPL-2.0-or-later (Dec 1, 2026).** |
| Codec patents (HEVC and others) | Legal exposure for distributed binaries, mainly if commercial | Get advice before any commercial release; confidence on specifics is moderate |
| Malicious media files | Parser bugs in FFmpeg can be exploited by crafted files | Track FFmpeg/libmpv security releases, ship updates fast, consider sandboxing the detection worker |
| Wrong auto-skip | Skipping story content breaks trust | Confidence threshold, Undo toast, auto-skip off by default |
| Network drives | Slow folder scans and fingerprinting over SMB | Scan asynchronously, cache results, analyse only when idle |

## Open decisions and next steps

The app shell choice blocked Phase 1; decided first.

- [x] **Choose app shell** — Dec 1, 2026: **C# + Avalonia** (WinUI 3 and Qt/QML rejected; Electron was already ruled out)
- [x] **Choose license** — Dec 1, 2026: **GPL-2.0-or-later** (the plan's "simplest" path; revisit LGPL only if distribution strategy demands it)
- [x] **Pick a project name** — Dec 1, 2026: **OffPlay** (working title, offline player)
- [x] **Create the repository** — Dec 1, 2026: repo initialized (git) with the .NET 10 / Avalonia 12.2 solution scaffold
- [x] Build a spike: libmpv playing one file inside the chosen shell — Dec 1, 2026: libmpv (20261108 build) embedded via "wid", UTF-8 command marshaling, event thread observing time-pos/duration/pause + END_FILE; smoke-tested (engine init, 5s alive). Visual playback check pending a real run with a video.
- [x] Collect a test library: 3–5 series with messy file names, chapters and no chapters — Dec 5, 2026: synthetic generator committed (`tools/make-test-library.ps1`, gitignored output) — *Signal S01* (shared-intro positives for tier 3), *Chaptered S01* (MKV `Opening`/`Story`/`Ending` chapters for tier 1), *Quiet Show* (negative control), *Fade Show* (tier-4 trailing black/silence with a mid-file blackout decoy). Episodes run 6 minutes so the intro and credits analysis windows stay disjoint. Real-media cases remain pending.
- [x] Tier-4 black-frame/silence credits detection (plan marker tier 4) — Dec 5, 2026: `blackdetect`+`silencedetect` tail analysis, button-only by rule, plus the schema-v3 analysis cache so folders are analysed once.
- [x] Package a portable preview build — Dec 5, 2026: `tools\package.ps1` builds a self-contained UI+worker with bundled libmpv/FFmpeg/Chromaprint, licenses and quickstart into `dist\OffPlay-v0.3.0-win-x64.zip`; code-review and visual QA passes completed with all findings remediated. *Corrected Dec 6, 2026: this was recorded as "Ship v1.0", but it is not the plan's 1.0 — the Phase 4 exit gate is a release with installer and updates, and Phase 4 is not started. The tag and zip were renamed from `v1.0.0` to `v0.3.0` the same day.*
- [x] Write the episode-ordering parser with unit tests — Dec 1, 2026: EpisodeParser + natural sort + PlaylistBuilder, 47 tests green (real-media cases pending)
- [x] Define the SQLite schema for resume, watched, markers and settings — Dec 1, 2026: schema v1 + repositories, 8 tests green

Still open (added Dec 6, 2026 from the roadmap diagram; detail in [roadmap.md](roadmap.md)):

- [x] Phase 1 gate: binge a 24-episode folder in the right order — build 0.5.0
- [x] Phase 2: per-series settings UI — build 0.5.0 (all series / this series / this session)
- [x] Phases 2–3 gates on real media: 3–5 real series, no wrong skips, intros detected in most — build 0.5.0, three series
- [x] Player controls in the shell (timeline, play/pause, volume, fullscreen, keys) — build 0.4.0
- [x] Phase 4: series library view — build 0.6.0
- [x] Phase 4: posters and watched/in-progress badges — build 0.6.0
- [x] Phase 4: subtitle/audio memory — build 0.4.0
- [x] Phase 4: next-season continue — build 0.6.0
- [x] Phase 4: polish that beats streaming (timeline pictures, Up next at the credits, skip recap, mini player, media keys, sleep timer) — build 0.7.0
- [ ] Phase 4: installer and updates — the 1.0 exit gate

