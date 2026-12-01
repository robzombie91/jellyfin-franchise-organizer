#!/usr/bin/env python3
"""Read-only manifest of media folders, to prove nothing in them changed.

  jfu-media.py record <manifest.json> <folder>...
  jfu-media.py compare <manifest.json>

Non-video files (NFO, artwork, subtitles) are hashed. Video files are compared by size and timestamps only.
Opens files for reading and writes nothing but the manifest, which must be outside the folders.
"""
import hashlib, json, os, sys

VIDEO = {".mkv", ".mp4", ".avi", ".m4v", ".ts", ".mov", ".wmv", ".webm", ".iso", ".m2ts"}


def scan(folders):
    out = {}
    for folder in folders:
        if not os.path.isdir(folder):
            raise SystemExit(f"not a directory: {folder}")
        for root, dirs, files in os.walk(folder):
            for name in dirs:
                out[os.path.join(root, name) + "/"] = {}
            for name in files:
                path = os.path.join(root, name)
                st = os.lstat(path)
                entry = {"size": st.st_size, "mtime": st.st_mtime_ns, "ctime": st.st_ctime_ns, "mode": st.st_mode, "uid": st.st_uid}
                if os.path.splitext(name)[1].lower() not in VIDEO:
                    with open(path, "rb") as f:
                        entry["sha256"] = hashlib.file_digest(f, "sha256").hexdigest()
                out[path] = entry
    return out


def main():
    command, manifest, folders = sys.argv[1], os.path.abspath(sys.argv[2]), [os.path.abspath(p) for p in sys.argv[3:]]
    if command == "record" and folders:
        if any(manifest.startswith(f + os.sep) for f in folders):
            raise SystemExit("the manifest must be outside the recorded folders")
        files = scan(folders)
        with open(manifest, "x") as f:
            json.dump({"folders": folders, "files": files}, f)
        nfo = sum(p.lower().endswith(".nfo") for p in files)
        print(f"recorded {len(files)} entries ({nfo} NFO files) in {manifest}")
    elif command == "compare":
        with open(manifest) as f:
            before = json.load(f)
        old, new = before["files"], scan(before["folders"])
        changes = [("removed", p) for p in old.keys() - new.keys()] + [("added", p) for p in new.keys() - old.keys()]
        for path in old.keys() & new.keys():
            different = sorted(k for k in old[path] if old[path][k] != new[path].get(k))
            if different:
                changes.append(("changed " + ",".join(different), path))
        for what, path in sorted(changes, key=lambda c: c[1]):
            print(what, path)
        print(f"{len(new)} entries compared, {len(changes)} differences")
        sys.exit(1 if changes else 0)
    else:
        raise SystemExit(__doc__)


main()
