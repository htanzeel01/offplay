"""QA: first-open experience on a real folder.

Launches the player on one episode and records, with elapsed seconds, when background
detection produces markers: for the opened file, and for the whole folder. The player is
left running when the monitor exits. Read-only on the store.

    python firstrun_monitor.py --exe <OffPlay.Shell.exe> --file <episode> --out <result.json>
"""
import argparse
import json
import os
import sqlite3
import subprocess
import sys
import time
from pathlib import Path


def ro(db_path):
    return sqlite3.connect(f"file:{Path(db_path).as_posix()}?mode=ro", uri=True, timeout=5)


def snapshot(db_path):
    """Per-tier sets of hashes whose analysis is finished (a marker or a cache stamp exists)."""
    with ro(db_path) as db:
        done = {"audio_fingerprint": set(), "black_frame": set()}
        for h, s in db.execute("select file_hash, source from analysis_done"):
            done.setdefault(s, set()).add(h)
        for h, s in db.execute("select distinct file_hash, source from markers"):
            done.setdefault(s, set()).add(h)
        return done


def file_state(db_path, display_name):
    with ro(db_path) as db:
        row = db.execute("select file_hash from files where display_name = ?", (display_name,)).fetchone()
        if not row:
            return None, [], None
        h = row[0]
        markers = db.execute(
            "select kind, source, round(start_seconds,1), round(end_seconds,1), round(confidence,3) "
            "from markers where file_hash = ? order by kind, source", (h,)).fetchall()
        pos = db.execute("select position_seconds from resume_positions where file_hash = ?", (h,)).fetchone()
        return h, markers, (pos[0] if pos else None)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--exe", required=True)
    ap.add_argument("--file", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--expect-files", type=int, default=35)
    ap.add_argument("--max-seconds", type=int, default=1800)
    data_dir = Path(os.environ["APPDATA"]) / "OffPlay"
    ap.add_argument("--db", default=str(data_dir / "offplay.db"))
    ap.add_argument("--log", default=str(data_dir / "offplay.log"))
    args = ap.parse_args()

    name = Path(args.file).name
    base = snapshot(args.db)
    log_start = len(Path(args.log).read_text(encoding="utf-8", errors="replace").splitlines())

    events = []
    t0 = time.time()

    def note(kind, **extra):
        e = {"t": round(time.time() - t0, 1), "event": kind, **extra}
        events.append(e)
        print(json.dumps(e), flush=True)

    proc = subprocess.Popen([args.exe, args.file])
    note("launched", pid=proc.pid, file=name)

    seen_log = log_start
    first_marker_for_file = None
    last = (0, 0)
    finished = False
    while time.time() - t0 < args.max_seconds:
        time.sleep(2)
        if proc.poll() is not None:
            note("player_exited", code=proc.returncode)
            break

        lines = Path(args.log).read_text(encoding="utf-8", errors="replace").splitlines()
        for line in lines[seen_log:]:
            note("log", line=line[29:] if len(line) > 29 else line)
        seen_log = len(lines)

        try:
            now = snapshot(args.db)
            h, markers, pos = file_state(args.db, name)
        except sqlite3.Error as ex:
            note("db_busy", error=str(ex))
            continue

        new_fp = len(now["audio_fingerprint"] - base["audio_fingerprint"])
        new_bf = len(now["black_frame"] - base["black_frame"])
        if (new_fp, new_bf) != last:
            note("progress", fingerprint_done=new_fp, tail_done=new_bf, position=pos)
            last = (new_fp, new_bf)
        if markers and first_marker_for_file is None:
            first_marker_for_file = round(time.time() - t0, 1)
            note("first_marker_for_opened_file", markers=markers, position=pos)
        if new_fp >= args.expect_files and new_bf >= args.expect_files:
            finished = True
            note("folder_analysis_complete", position=pos)
            break

    h, markers, pos = file_state(args.db, name)
    result = {
        "file": name,
        "hash": h,
        "seconds_to_first_marker_for_opened_file": first_marker_for_file,
        "folder_analysis_complete": finished,
        "seconds_total": round(time.time() - t0, 1),
        "fingerprint_done": last[0],
        "tail_done": last[1],
        "markers_for_opened_file": markers,
        "playhead_at_end": pos,
        "player_pid": proc.pid,
        "player_still_running": proc.poll() is None,
        "events": events,
    }
    Path(args.out).write_text(json.dumps(result, indent=2), encoding="utf-8")
    print("RESULT " + json.dumps({k: v for k, v in result.items() if k != "events"}), flush=True)


if __name__ == "__main__":
    sys.exit(main())
