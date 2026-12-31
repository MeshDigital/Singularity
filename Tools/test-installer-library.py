"""Fills the library an older Singularity made, and checks after an update that nothing is lost. For test-installer.ps1.

test-installer-library.py fill|check <library.db> <work folder>
"""
import json
import sqlite3
import sys
import uuid
from pathlib import Path

SONGS = 300
KEPT = ["LibraryEntries", "Projects", "PlaylistTracks", "Tracks", "PeerReliability"]
# The app may refresh other columns (such as when it last looked at a file); these are the user's.
OWN = {"Id", "GlobalId", "UniqueHash", "TrackUniqueHash", "PlaylistId", "Username", "Artist", "Title", "Album", "SourceTitle",
       "FilePath", "ResolvedFilePath", "AddedAt", "CreatedAt", "Rating", "IsLiked", "PlayCount", "DownloadCompletions"}

step, path, work = sys.argv[1], sys.argv[2], Path(sys.argv[3])
db = sqlite3.connect(path)
db.row_factory = sqlite3.Row


def add(table, **values):
    """Adds a row with the values that fit the table, and something valid in the other required columns."""
    row = {}
    for _, name, kind, required, default, key in db.execute(f'PRAGMA table_info("{table}")'):
        if name in values:
            row[name] = values[name]
        elif key and "INT" in kind.upper():
            continue
        elif name == "AvailabilityState" and required:
            row[name] = 0 if "INT" in kind.upper() else "LocalUnanalyzed"
        elif key or (required and default is None):
            row[name] = (str(uuid.uuid4()).upper() if name == "Id" else 0 if any(k in kind.upper() for k in ("INT", "REAL"))
                         else "2026-01-01 00:00:00" if name.endswith(("At", "Updated", "Date")) else "")
    names = ",".join(f'"{n}"' for n in row)
    db.execute(f'INSERT INTO "{table}" ({names}) VALUES ({",".join("?" * len(row))})', list(row.values()))


def rows(table):
    found = [dict(r) for r in db.execute(f'SELECT * FROM "{table}"')]
    return [{k: v for k, v in r.items() if not isinstance(v, bytes)} for r in found]


if step == "fill":
    work.mkdir(parents=True, exist_ok=True)
    playlist = str(uuid.uuid4()).upper()
    add("Projects", Id=playlist, SourceTitle="Upgrade party", SourceType="Test", CreatedAt="2026-01-01 00:00:00", TotalTracks=SONGS)
    for i in range(SONGS):
        song = work / f"Søng {i}.mp3"
        song.write_bytes(b"ID3" + bytes(200))
        about = dict(Artist=f"Upgrade Ärtist {i % 40}", Title=f"Song's {i}", Album="Upgrade", AddedAt="2026-01-02 03:04:05",
                     Rating=i % 6, IsLiked=i % 2, PlayCount=i, Format="mp3")
        add("LibraryEntries", UniqueHash=f"upgrade-{i}", FilePath=str(song), **about)
        add("Tracks", GlobalId=f"upgrade-{i}", State="Completed", Filename=song.name, **about)
        add("PlaylistTracks", PlaylistId=playlist, TrackUniqueHash=f"upgrade-{i}", ResolvedFilePath=str(song), Status="Downloaded",
            TrackNumber=i + 1, **about)
    for i in range(20):
        add("PeerReliability", Username=f"upgrade-peer-{i}", DownloadStarts=9, DownloadCompletions=5, LastSeenTicks=639000000000000000)
    db.commit()
    (work / "before.json").write_text(json.dumps({t: rows(t) for t in KEPT}), encoding="utf-8")
    print("Filled:", {t: len(rows(t)) for t in KEPT})
else:
    assert db.execute("PRAGMA integrity_check").fetchone()[0] == "ok", "the library is damaged"
    assert not db.execute("PRAGMA foreign_key_check").fetchall(), "broken links between tables"
    before = json.loads((work / "before.json").read_text(encoding="utf-8"))
    problems, refreshed = [], set()
    for table, old in before.items():
        key = db.execute(f'SELECT name FROM pragma_table_info("{table}") WHERE pk = 1').fetchone()[0]
        now = {r[key]: r for r in rows(table)}
        for row in old:
            new = now.get(row[key])
            if new is None:
                problems.append(f"{table}: {row[key]} is gone")
                continue
            for column in (c for c in row if c not in new or new[c] != row[c]):
                if column in OWN:
                    problems.append(f"{table}.{column} of {row[key]}: {row[column]!r} became {new.get(column)!r}")
                else:
                    refreshed.add(f"{table}.{column}")
        print(f"{table}: {len(old)} before, {len(now)} after")
    missing = [i for i in range(SONGS) if not (work / f"Søng {i}.mp3").exists()]
    if missing:
        problems.append(f"{len(missing)} song files are gone")
    print("Columns the app refreshed:", sorted(refreshed) or "none")
    assert not problems, "\n".join(problems[:20])
    print("The library is intact")
