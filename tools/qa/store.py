"""QA helper for the OffPlay store: offplay.db in OFFPLAY_DATA_DIR when that is set (as the
player does), otherwise %APPDATA%\\OffPlay\\offplay.db.

    python store.py hashes  <folder>                 name -> content hash (same rule as FileHasher)
    python store.py markers <folder>                 markers per episode, in playlist order
    python store.py state   <folder>                 resume / watched per episode
    python store.py seed-tail <folder> --before-end 8
        Writes a resume row for every episode a few seconds before its end, so an end-to-end
        run reaches each episode's natural end quickly. The stored duration is inflated so the
        player's "resume only below 95%" rule accepts the position.
    python store.py clear-progress <folder>          removes resume + watched rows for the folder
    python store.py setting <key> [<value>]          read or write one global setting
    python store.py sql "<statement>" [params...]    run one statement, print its rows

Close the player before any command that writes.
"""
import argparse
import hashlib
import json
import os
import sqlite3
import struct
import subprocess
import sys
from pathlib import Path

DATA_DIR = Path(os.environ.get("OFFPLAY_DATA_DIR") or Path(os.environ["APPDATA"]) / "OffPlay")
DB = DATA_DIR / "offplay.db"

# The tables this helper writes, as the player creates them. A store made here first is picked
# up by the player, which adds the rest.
SCHEMA = """
CREATE TABLE IF NOT EXISTS resume_positions (
    file_hash TEXT PRIMARY KEY, position_seconds REAL NOT NULL, duration_seconds REAL NOT NULL,
    updated_utc TEXT NOT NULL DEFAULT (datetime('now')));
CREATE TABLE IF NOT EXISTS watched (file_hash TEXT PRIMARY KEY, watched_utc TEXT NOT NULL DEFAULT (datetime('now')));
CREATE TABLE IF NOT EXISTS global_settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
"""
EDGE = 4 * 1024 * 1024
SAMPLES = 32
SAMPLE = 64 * 1024
VIDEO = {".mp4", ".m4v", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".mpg", ".mpeg",
         ".m2ts", ".mts", ".ts", ".ogv", ".3gp", ".divx", ".vob", ".rmvb"}
FFPROBE = Path(__file__).resolve().parents[2] / "lib" / "ffmpeg" / "bin" / "ffprobe.exe"


def content_hash(path: Path) -> str:
    """The player's FileHasher, version 2: length, first 4 MiB, 32 samples of 64 KiB, last 4 MiB."""
    size = path.stat().st_size
    h = hashlib.sha256(struct.pack("<q", size))
    middle = size - 2 * EDGE
    with path.open("rb") as f:
        if middle <= SAMPLES * SAMPLE:
            h.update(f.read())
        else:
            h.update(f.read(EDGE))
            for i in range(SAMPLES):
                f.seek(EDGE + (middle - SAMPLE) * i // (SAMPLES - 1))
                h.update(f.read(SAMPLE))
            f.seek(-EDGE, os.SEEK_END)
            h.update(f.read(EDGE))
    return "v2-" + h.hexdigest()


def episodes(folder: Path):
    """[(name, hash, duration)] sorted by name; cached next to the system temp dir."""
    cache = Path(os.environ.get("TEMP", ".")) / ("offplay-qa-hashes-v2-" + hashlib.md5(str(folder).encode()).hexdigest() + ".json")
    files = sorted(p for p in folder.iterdir() if p.suffix.lower() in VIDEO)
    if cache.exists():
        data = json.loads(cache.read_text(encoding="utf-8"))
        if [d[0] for d in data] == [p.name for p in files]:
            return [tuple(d) for d in data]
    data = []
    for p in files:
        out = subprocess.run([str(FFPROBE), "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", str(p)],
                             capture_output=True, text=True).stdout.strip()
        data.append((p.name, content_hash(p), float(out)))
    cache.write_text(json.dumps(data), encoding="utf-8")
    return data


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("command")
    ap.add_argument("args", nargs="*")
    ap.add_argument("--before-end", type=float, default=8)
    a = ap.parse_args()
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    db = sqlite3.connect(DB, timeout=10)
    db.executescript(SCHEMA)

    if a.command == "setting":
        if len(a.args) == 2:
            db.execute("insert into global_settings(key, value) values(?, ?) on conflict(key) do update set value = excluded.value", a.args)
            db.commit()
        print(db.execute("select key, value from global_settings order by key").fetchall())
        return

    if a.command == "sql":
        rows = db.execute(a.args[0], a.args[1:]).fetchall()
        db.commit()
        for r in rows:
            print(" | ".join("" if v is None else str(v) for v in r))
        return

    eps = episodes(Path(a.args[0]))
    if a.command == "hashes":
        for name, h, dur in eps:
            print(h[:16], f"{dur:8.1f}", name)
    elif a.command == "markers":
        for name, h, dur in eps:
            try:
                rows = db.execute("select kind, source, start_seconds, end_seconds, confidence from markers where file_hash = ? order by start_seconds", (h,)).fetchall()
                stamps = [r[0] for r in db.execute("select source from analysis_done where file_hash = ?", (h,))]
            except sqlite3.OperationalError:
                rows, stamps = [], []  # the player has not opened this store yet
            text = "; ".join(f"{k}/{'fp' if s == 'audio_fingerprint' else 'tail'} {st:.1f}-{en:.1f}" + (f" @{c:.2f}" if c is not None else "") for k, s, st, en, c in rows)
            print(name[:44], "|", text or "(no markers)", "| analysed:", ",".join(sorted(x[:5] for x in stamps)) or "-")
    elif a.command == "state":
        for name, h, dur in eps:
            r = db.execute("select round(position_seconds,1), updated_utc from resume_positions where file_hash = ?", (h,)).fetchone()
            w = db.execute("select watched_utc from watched where file_hash = ?", (h,)).fetchone()
            if r or w:
                print(name[:44], "| resume:", r, "| watched:", w[0] if w else None)
    elif a.command == "seed-tail":
        for name, h, dur in eps:
            db.execute("delete from watched where file_hash = ?", (h,))
            db.execute("insert into resume_positions(file_hash, position_seconds, duration_seconds, updated_utc) values(?, ?, ?, datetime('now')) "
                       "on conflict(file_hash) do update set position_seconds = excluded.position_seconds, duration_seconds = excluded.duration_seconds",
                       (h, dur - a.before_end, 1e7))
        db.commit()
        print(f"seeded {len(eps)} episodes at {a.before_end:g} s before their end")
    elif a.command == "clear-progress":
        for name, h, dur in eps:
            db.execute("delete from watched where file_hash = ?", (h,))
            db.execute("delete from resume_positions where file_hash = ?", (h,))
        db.commit()
        print(f"cleared resume and watched rows for {len(eps)} episodes")
    else:
        sys.exit("unknown command " + a.command)


if __name__ == "__main__":
    main()
