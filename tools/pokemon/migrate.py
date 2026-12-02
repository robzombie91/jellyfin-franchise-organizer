#!/usr/bin/env python3
"""Reversible, verified migration of Pokémon media according to mapping.csv. NOT EXECUTED until Phase 7.1 is approved.

Every command is a dry run unless it says --execute. Nothing is ever overwritten. Sources are only ever removed by `finalize`,
and only after the copy at the destination re-hashes to the manifest hash.

  manifest  mapping.csv -> a plan directory: plan.json (source manifest + destination manifest + sha256 of the plan), CSV copies for reading.
            --hash records the sha256 of every file (needed before execute; reads all data once). --group limits it (e.g. a pilot film).
  dry-run   checks the plan against the disk right now: sources unchanged, destinations free (also case-insensitively), roots, free space,
            symlinks, name rules, same-filesystem vs copy. Writes nothing. Exit code 1 on any error.
  execute   --execute --confirm <plan sha256>: archives the sidecars (NFO, thumbs, subtitles) into the plan directory, then per file:
            same filesystem -> atomic rename; other filesystem -> copy to <name>.part, fsync, re-read, compare sha256, then link into place.
            Sources of copies stay where they are. Every step is appended to journal.jsonl.
  preflight run right before execute: re-hashes every source and sidecar against the manifest and checks mapping.csv, the plan and the source tree agree (read-only).
  verify    re-hashes every destination against the manifest (read-only).
  finalize  --execute --confirm <sha>: removes the SOURCE of each verified copy (re-checks both hashes first). Do this only after Jellyfin
            shows the new items correctly and the playback state was restored.
  rollback  --execute: puts everything back from the disk state (idempotent): renamed files are renamed back, unfinalized copies are deleted
            after their hash check, finalized copies are copied back and verified. Refuses to overwrite anything.

Sidecars are archived, not moved: the existing NFOs and thumbnails carry the wrong identities (POKEMON_AUDIT.md) and Jellyfin writes new ones.
"""
import argparse, csv, errno, hashlib, json, os, shutil, subprocess, sys, time

CHUNK = 8 << 20
BAD = set('<>:"|?*\\')


def sha256(path, progress=False):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while chunk := f.read(CHUNK):
            h.update(chunk)
    return h.hexdigest()


def nearest_dev(path):
    while not os.path.exists(path):
        path = os.path.dirname(path)
    return os.stat(path).st_dev


def canon(rows):
    return hashlib.sha256(json.dumps(rows, sort_keys=True, ensure_ascii=False).encode()).hexdigest()


VIDEO_EXT = {".mkv", ".mp4", ".m4v", ".avi", ".ts", ".mov", ".wmv", ".webm"}


def sidecars_of(src):
    """Files that belong to the video: NAME.nfo, NAME-thumb.jpg / -poster / -fanart, NAME[.lang[.forced]].srt/.ass/.sub/..., chapter or other
    side files. A file belongs to the video with the LONGEST matching name stem, so 'A.mkv' never claims the files of 'A-B.mkv'."""
    d = os.path.dirname(src)
    names = os.listdir(d)
    stems = [os.path.splitext(n)[0] for n in names if os.path.splitext(n)[1].lower() in VIDEO_EXT]
    mine = os.path.splitext(os.path.basename(src))[0]
    out = []
    for n in sorted(names):
        full = os.path.join(d, n)
        if not os.path.isfile(full) or os.path.splitext(n)[1].lower() in VIDEO_EXT or not n.startswith(mine) or n[len(mine):len(mine) + 1] not in (".", "-"):
            continue
        owner = max((st for st in stems if n.startswith(st) and n[len(st):len(st) + 1] in (".", "-")), key=len)
        if owner == mine:
            out.append(full)
    return out


def media_info(path):
    """Stream/subtitle/chapter fingerprint via ffprobe (None if ffprobe is missing or the file is not media)."""
    if not shutil.which("ffprobe"):
        return None
    try:
        r = subprocess.run(["ffprobe", "-v", "error", "-print_format", "json", "-show_streams", "-show_chapters", "-show_format", path], capture_output=True, text=True, timeout=120)
        j = json.loads(r.stdout)
    except Exception:
        return None
    if not j.get("streams"):
        return None
    st = j["streams"]
    return {"video": sum(x["codec_type"] == "video" for x in st), "audio": sum(x["codec_type"] == "audio" for x in st), "subtitle": sum(x["codec_type"] == "subtitle" for x in st),
            "chapters": len(j.get("chapters", [])), "codecs": [x.get("codec_name") for x in st], "duration": round(float(j.get("format", {}).get("duration", 0)), 2)}


def load_plan(d):
    plan = json.load(open(os.path.join(d, "plan.json"), encoding="utf-8"))
    if canon(plan["rows"]) != plan["plan_sha256"]:
        sys.exit("plan.json was modified after it was created (hash mismatch): regenerate it")
    return plan


def journal(d, **entry):
    with open(os.path.join(d, "journal.jsonl"), "a", encoding="utf-8") as f:
        f.write(json.dumps({"t": time.strftime("%Y-%m-%dT%H:%M:%S"), **entry}, ensure_ascii=False) + "\n"); f.flush(); os.fsync(f.fileno())


# ---------------------------------------------------------------- manifest
def cmd_manifest(a):
    rows = []
    old = {}
    if a.reuse:                                    # reuse hashes of an earlier plan for files whose size, mtime and inode are unchanged (preflight re-hashes everything before execute anyway)
        old = {r["source"]: r for r in load_plan(a.reuse)["rows"] if r["sha256"]}
    for r in csv.DictReader(open(a.mapping, encoding="utf-8")):
        if r["action"] == "hold" or not r["dest"] or (a.group and not r["group"].startswith(a.group)):
            continue
        src = os.path.join(a.source_root, r["source"])
        if not os.path.isfile(src) or os.path.islink(src):
            sys.exit(f"source missing or not a regular file: {src}")
        st = os.stat(src)
        row = {"source": src, "dest": r["dest"], "group": r["group"], "title": r["title"], "tmdb_type": r["tmdb_type"], "tmdb_id": r["tmdb_id"], "status": r["status"],
               "size": st.st_size, "mtime_ns": st.st_mtime_ns, "inode": st.st_ino, "dev": st.st_dev, "sha256": None, "media": media_info(src) if not a.no_probe else None,
               "sidecars": [{"path": s, "size": os.path.getsize(s), "sha256": sha256(s)} for s in sidecars_of(src)]}
        prev = old.get(src)
        if a.hash and prev and (prev["size"], prev["mtime_ns"], prev["inode"]) == (row["size"], row["mtime_ns"], row["inode"]):
            row["sha256"] = prev["sha256"]
        elif a.hash:
            print("hashing", os.path.basename(src), flush=True)
            row["sha256"] = sha256(src)
        rows.append(row)
    os.makedirs(a.out, exist_ok=True)
    plan = {"created": time.strftime("%Y-%m-%dT%H:%M:%S"), "source_root": a.source_root, "dest_roots": a.dest_root, "hashed": bool(a.hash), "rows": rows, "plan_sha256": canon(rows)}
    json.dump(plan, open(os.path.join(a.out, "plan.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    with open(os.path.join(a.out, "source_manifest.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f); w.writerow(["source", "size", "sha256", "sidecars"]); [w.writerow([r["source"], r["size"], r["sha256"], len(r["sidecars"])]) for r in rows]
    with open(os.path.join(a.out, "destination_manifest.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f); w.writerow(["destination", "size", "sha256", "group"]); [w.writerow([r["dest"], r["size"], r["sha256"], r["group"]]) for r in rows]
    print(f"{len(rows)} files, {sum(r['size'] for r in rows) / 1e9:.1f} GB, hashed={bool(a.hash)}\nplan sha256: {plan['plan_sha256']}")


# ---------------------------------------------------------------- checks
def method(row):
    return "rename" if os.stat(row["source"]).st_dev == nearest_dev(os.path.dirname(row["dest"])) else "copy"


def check(plan, rows=None):
    errors, warns, need = [], [], {}
    for root in plan["dest_roots"]:
        if not os.path.isdir(root) or not os.access(root, os.W_OK | os.X_OK): errors.append(f"destination root missing or not writable by this user: {root}")
    dests, lower = set(), set()
    for r in (plan["rows"] if rows is None else rows):
        s, d = r["source"], r["dest"]
        if not s.startswith(plan["source_root"].rstrip("/") + "/"): errors.append(f"source outside the source root: {s}")
        if not any(d.startswith(root.rstrip("/") + "/") for root in plan["dest_roots"]): errors.append(f"destination outside the allowed roots: {d}")
        if ".." in d.split("/") or ".." in s.split("/"): errors.append(f"'..' in a path: {d}")
        if os.path.islink(s) or not os.path.isfile(s):
            errors.append(f"source missing or not a regular file: {s}"); continue
        st = os.stat(s)
        if (st.st_size, st.st_mtime_ns, st.st_ino) != (r["size"], r["mtime_ns"], r["inode"]): errors.append(f"source changed since the manifest (size/mtime/inode): {s}")
        for sc in r["sidecars"]:
            if not os.path.isfile(sc["path"]) or os.path.getsize(sc["path"]) != sc["size"]: errors.append(f"sidecar changed or missing: {sc['path']}")
        name = os.path.basename(d)
        if any(c in BAD for c in d) or len(name.encode()) > 250 or len(d.encode()) > 4000: errors.append(f"name not allowed (characters or length): {d}")
        if d in dests or d.lower() in lower: errors.append(f"two files map to the same destination (case-insensitively): {d}")
        dests.add(d); lower.add(d.lower())
        if os.path.lexists(d): errors.append(f"DESTINATION EXISTS (nothing is overwritten): {d}")
        if os.path.lexists(d + ".part"): errors.append(f"leftover partial copy: {d}.part")
        par = os.path.dirname(d)
        if os.path.isdir(par):
            clash = [n for n in os.listdir(par) if n.lower() == name.lower() and n != name]
            if clash: errors.append(f"case-variant of the destination already exists: {clash}")
        m = method(r)
        if m == "copy": need[nearest_dev(par)] = need.get(nearest_dev(par), 0) + r["size"]
        if not r["sha256"]: warns.append(f"no sha256 in the manifest (execute needs `manifest --hash`): {os.path.basename(s)}")
    for dev, size in need.items():
        path = next(os.path.dirname(r["dest"]) for r in (plan["rows"] if rows is None else rows) if nearest_dev(os.path.dirname(r["dest"])) == dev)
        while not os.path.exists(path): path = os.path.dirname(path)
        free = shutil.disk_usage(path).free
        if free < size * 1.05 + (5 << 30): errors.append(f"not enough free space on the destination filesystem of {path}: need {size/1e9:.1f} GB, free {free/1e9:.1f} GB")
    return errors, warns


def cmd_dry_run(a):
    plan = load_plan(a.plan)
    errors, warns = check(plan)
    for r in plan["rows"][:400]:
        print(f"{method(r):6} {os.path.relpath(r['source'], plan['source_root'])}\n    -> {r['dest']}   (+{len(r['sidecars'])} sidecars archived, not moved)")
    for w in warns[:5]: print("WARN ", w)
    for e in errors: print("ERROR", e)
    print(f"{len(plan['rows'])} files; copies: {sum(method(r) == 'copy' for r in plan['rows'])}, renames: {sum(method(r) == 'rename' for r in plan['rows'])}; {len(errors)} errors, {len(warns)} warnings; plan sha256 {plan['plan_sha256']}")
    return 1 if errors else 0


# ---------------------------------------------------------------- execute / finalize / rollback
def safe_link_into_place(part, dst):
    try:
        os.link(part, dst)   # fails if dst exists: never overwrites
    except OSError as e:
        if e.errno == errno.EEXIST or os.path.lexists(dst):
            raise
        os.rename(part, dst)  # filesystem without hard links: rename (dst was checked absent a moment ago)
        return
    os.unlink(part)


def copy_verified(src, dst, want_sha, want_size, jdir=None):
    part = dst + ".part"
    if jdir: journal(jdir, op="begin-copy", source=src, part=part)   # lets rollback tell our partial files from foreign ones
    h = hashlib.sha256()
    try:
        with open(src, "rb") as i, open(part, "xb") as o:
            while chunk := i.read(CHUNK):
                h.update(chunk); o.write(chunk)
            o.flush(); os.fsync(o.fileno())
        if h.hexdigest() != want_sha or os.path.getsize(part) != want_size or sha256(part) != want_sha:
            raise RuntimeError(f"checksum mismatch for {os.path.basename(src)} (source changed since the manifest, or a read/write error): partial copy removed")
        shutil.copystat(src, part)
        safe_link_into_place(part, dst)
    except BaseException:                      # disk full, checksum mismatch, Ctrl-C, ...: never leave a partial file behind
        if os.path.exists(part): os.unlink(part)
        raise
    if jdir: journal(jdir, op="end-copy", dest=dst)


def need_confirm(a, plan):
    if not a.execute: sys.exit("dry run only: add --execute")
    if a.confirm != plan["plan_sha256"]: sys.exit("--confirm must be the plan sha256 printed by dry-run/manifest (it ties the run to the reviewed plan)")


def is_done(r):
    s, d = r["source"], r["dest"]
    return os.path.isfile(d) and os.path.getsize(d) == r["size"] and sha256(d) == r["sha256"] and (not os.path.exists(s) or sha256(s) == r["sha256"])


def cmd_execute(a):
    plan = load_plan(a.plan); need_confirm(a, plan)
    um = os.umask(0); os.umask(um)
    if um & 0o044: sys.exit(f"umask {um:04o} would make the new files unreadable for the Jellyfin service: run `umask 022` first (nothing was touched)")
    if not plan["hashed"] or any(not r["sha256"] for r in plan["rows"]): sys.exit("the plan has no sha256 values: rebuild with `manifest --hash`")
    rows = plan["rows"]
    if a.resume:                                   # continue after an interruption: skip rows already finished and hash-identical
        done = [r for r in rows if is_done(r)]
        rows = [r for r in rows if r not in done]
        print(f"resume: {len(done)} rows already complete and verified, {len(rows)} to do")
    errors, _ = check(plan, rows)
    if errors: [print("ERROR", e) for e in errors]; sys.exit("dry-run checks failed: nothing was touched")
    arch = os.path.join(a.plan, "sidecars"); os.makedirs(arch, exist_ok=True)
    for i, r in enumerate(plan["rows"]):          # 1. archive every sidecar first
        for sc in r["sidecars"]:
            to = os.path.join(arch, f"{i:03d}", os.path.basename(sc["path"])); os.makedirs(os.path.dirname(to), exist_ok=True)
            if not os.path.exists(to): shutil.copy2(sc["path"], to)
            if sha256(to) != sc["sha256"]: sys.exit(f"sidecar archive verification failed: {to}")
        if r["sidecars"]: journal(a.plan, op="sidecars-archived", source=r["source"], n=len(r["sidecars"]))
    for r in rows:                                 # 2. move
        s, d = r["source"], r["dest"]
        par = os.path.dirname(d); missing = []
        p = par
        while not os.path.isdir(p): missing.append(p); p = os.path.dirname(p)
        os.makedirs(par, exist_ok=True)
        for m in reversed(missing): journal(a.plan, op="mkdir", path=m)
        if method(r) == "rename":
            if os.path.lexists(d): sys.exit(f"destination appeared: {d}")
            os.rename(s, d); journal(a.plan, op="rename", source=s, dest=d)
        else:
            copy_verified(s, d, r["sha256"], r["size"], a.plan); journal(a.plan, op="copy", source=s, dest=d, sha256=r["sha256"])
        print("done", os.path.basename(d), flush=True)
    print("executed. Sources of copies are still in place; run verify, check Jellyfin, then finalize.")


def cmd_preflight(a):
    """Run immediately before execute: does the reviewed manifest still describe the filesystem exactly? Read-only, re-reads every source byte."""
    plan = load_plan(a.plan); bad = 0
    errors, _ = check(plan)
    for e in errors: print("ERROR", e); bad += 1
    if not (plan["hashed"] and all(r["sha256"] for r in plan["rows"])): print("ERROR plan has no sha256 values"); bad += 1
    # 1. mapping.csv still equals the plan, and no video appeared or vanished under the source tree
    want = {(os.path.join(plan["source_root"], r["source"]), r["dest"]) for r in csv.DictReader(open(a.mapping, encoding="utf-8")) if r["action"] != "hold" and r["dest"]}
    have = {(r["source"], r["dest"]) for r in plan["rows"]}
    for x in sorted(want ^ have): print("ERROR mapping.csv and plan differ:", x); bad += 1
    held = {os.path.join(plan["source_root"], r["source"]) for r in csv.DictReader(open(a.mapping, encoding="utf-8")) if r["action"] == "hold"}
    known = {r["source"] for r in plan["rows"]} | held
    for d, _, fs in os.walk(os.path.join(plan["source_root"], "Season 0")):
        for f in fs:
            p = os.path.join(d, f)
            if os.path.splitext(f)[1].lower() in VIDEO_EXT and p not in known: print("ERROR video file not in the plan or the hold list:", p); bad += 1
    for p in sorted(known - {os.path.join(d, f) for d, _, fs in os.walk(os.path.join(plan["source_root"], "Season 0")) for f in fs}): print("ERROR planned/held file is gone:", p); bad += 1
    # 2. every source and sidecar re-read and compared to the manifest hash
    for i, r in enumerate(plan["rows"], 1):
        if not a.skip_hash:
            print(f"[{i}/{len(plan['rows'])}] hashing {os.path.basename(r['source'])}", flush=True)
            if os.path.isfile(r["source"]) and sha256(r["source"]) != r["sha256"]: print("ERROR source content differs from the manifest:", r["source"]); bad += 1
        for sc in r["sidecars"]:
            if os.path.isfile(sc["path"]) and sha256(sc["path"]) != sc["sha256"]: print("ERROR sidecar content differs:", sc["path"]); bad += 1
    print(("MANIFEST MATCHES THE FILESYSTEM" if not bad else f"MANIFEST DOES NOT MATCH ({bad} problem(s)): do not execute") + f"; plan sha256 {plan['plan_sha256']}" + ("; (source content hashing skipped)" if a.skip_hash else ""))
    return 1 if bad else 0


def cmd_verify(a):
    plan = load_plan(a.plan); bad = 0
    for i, r in enumerate(plan["rows"]):
        d = r["dest"]
        if not os.path.isfile(d): print("MISSING ", d); bad += 1; continue
        ok = os.path.getsize(d) == r["size"] and r["sha256"] and sha256(d) == r["sha256"]
        if ok and r.get("media") and media_info(d) != r["media"]: ok = False; print("MEDIA STREAMS/CHAPTERS DIFFER", d)
        print("ok      " if ok else "MISMATCH", d); bad += (not ok)
        for sc in r["sidecars"]:                   # the recoverable archive of NFOs / artwork / subtitle files
            arch = os.path.join(a.plan, "sidecars", f"{i:03d}", os.path.basename(sc["path"]))
            if os.path.isdir(os.path.join(a.plan, "sidecars")) and (not os.path.isfile(arch) or sha256(arch) != sc["sha256"]):
                print("ARCHIVE MISSING/CORRUPT", arch); bad += 1
    return 1 if bad else 0


def cmd_finalize(a):
    plan = load_plan(a.plan); need_confirm(a, plan)
    for r in plan["rows"]:
        s, d = r["source"], r["dest"]
        if not os.path.exists(s): continue         # renamed, or already finalized
        if not os.path.isfile(d) or sha256(d) != r["sha256"]: sys.exit(f"destination missing or different, source kept: {d}")
        if os.path.getsize(s) != r["size"] or sha256(s) != r["sha256"]: sys.exit(f"source differs from the manifest, kept: {s}")
        os.unlink(s); journal(a.plan, op="finalize", source=s, dest=d); print("removed source", os.path.basename(s))


def cmd_rollback(a):
    plan = load_plan(a.plan)
    if not a.execute: print("dry run: add --execute")
    failed = []                                     # one problem file must not stop the rest of the rollback; it is reported at the end
    for r in reversed(plan["rows"]):
        s, d = r["source"], r["dest"]; se, de = os.path.exists(s), os.path.exists(d)
        if de and not se:
            action = "move back (rename or verified copy-back)"
        elif de and se:
            action = "delete the unfinalized copy (after its hash check)"
        else:
            action = None
        if not action: continue
        print(action + ":", d, "->" if de and not se else "(source intact)", s if de and not se else "")
        if not a.execute: continue
        if de and se:
            if sha256(d) != r["sha256"]: print(f"SKIPPED (destination differs from the manifest, left alone): {d}"); failed.append(d); continue
            os.unlink(d); journal(a.plan, op="rollback-delete-copy", dest=d)
        else:
            os.makedirs(os.path.dirname(s), exist_ok=True)
            if os.stat(d).st_dev == nearest_dev(os.path.dirname(s)):
                os.rename(d, s); journal(a.plan, op="rollback-rename", source=s, dest=d)
            else:
                copy_verified(d, s, r["sha256"], r["size"], a.plan); os.unlink(d); journal(a.plan, op="rollback-copy-back", source=s, dest=d)
    jpath = os.path.join(a.plan, "journal.jsonl")
    begun = {j["part"] for j in (json.loads(x) for x in open(jpath)) if j["op"] == "begin-copy"} if os.path.exists(jpath) else set()
    for part in sorted(begun):                      # partial copies left by a killed run: only those this plan started
        if os.path.exists(part):
            print("remove our partial copy:", part)
            if a.execute: os.unlink(part); journal(a.plan, op="rollback-delete-part", part=part)
    if a.execute:
        for line in reversed([json.loads(x) for x in open(os.path.join(a.plan, "journal.jsonl"))] if os.path.exists(os.path.join(a.plan, "journal.jsonl")) else []):
            if line["op"] == "mkdir":
                try: os.rmdir(line["path"])
                except OSError: pass
    if failed: print(f"{len(failed)} file(s) were NOT rolled back (see SKIPPED lines)"); return 1


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    m = sub.add_parser("manifest"); m.add_argument("--mapping", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "mapping.csv")); m.add_argument("--out", required=True)
    m.add_argument("--source-root", default="/mnt/disk1/Anime/Pokemon"); m.add_argument("--dest-root", action="append", default=None); m.add_argument("--hash", action="store_true"); m.add_argument("--no-probe", action="store_true"); m.add_argument("--reuse"); m.add_argument("--group")
    for n in ("dry-run", "preflight", "execute", "verify", "finalize", "rollback"):
        p = sub.add_parser(n); p.add_argument("--plan", required=True)
        if n in ("execute", "finalize", "rollback"): p.add_argument("--execute", action="store_true")
        if n in ("execute", "finalize"): p.add_argument("--confirm")
        if n == "execute": p.add_argument("--resume", action="store_true")
        if n == "preflight": p.add_argument("--mapping", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "mapping.csv")); p.add_argument("--skip-hash", action="store_true")
    a = ap.parse_args()
    if a.cmd == "manifest" and not a.dest_root: a.dest_root = ["/mnt/media/Movies", "/mnt/disk1/Anime"]
    code = {"manifest": cmd_manifest, "dry-run": cmd_dry_run, "preflight": cmd_preflight, "execute": cmd_execute, "verify": cmd_verify, "finalize": cmd_finalize, "rollback": cmd_rollback}[a.cmd](a)
    sys.exit(code or 0)


if __name__ == "__main__":
    main()
