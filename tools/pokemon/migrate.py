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
  verify    re-hashes every destination against the manifest (read-only).
  finalize  --execute --confirm <sha>: removes the SOURCE of each verified copy (re-checks both hashes first). Do this only after Jellyfin
            shows the new items correctly and the playback state was restored.
  rollback  --execute: puts everything back from the disk state (idempotent): renamed files are renamed back, unfinalized copies are deleted
            after their hash check, finalized copies are copied back and verified. Refuses to overwrite anything.

Sidecars are archived, not moved: the existing NFOs and thumbnails carry the wrong identities (POKEMON_AUDIT.md) and Jellyfin writes new ones.
"""
import argparse, csv, hashlib, json, os, re, shutil, sys, time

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


SIDECAR_RE = re.compile(r"^(\.nfo|-thumb\.jpg|(\.[A-Za-z-]+)*\.(srt|ass|ssa|sub|idx|vtt))$")


def sidecars_of(src):
    """Files next to the video that belong to it: NAME.nfo, NAME-thumb.jpg, NAME[.lang].srt/.ass/.ssa/.sub/.idx/.vtt."""
    d, stem = os.path.dirname(src), os.path.splitext(os.path.basename(src))[0]
    return [os.path.join(d, n) for n in sorted(os.listdir(d)) if n.startswith(stem) and os.path.isfile(os.path.join(d, n)) and SIDECAR_RE.match(n[len(stem):])]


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
    for r in csv.DictReader(open(a.mapping, encoding="utf-8")):
        if r["action"] == "hold" or not r["dest"] or (a.group and not r["group"].startswith(a.group)):
            continue
        src = os.path.join(a.source_root, r["source"])
        if not os.path.isfile(src) or os.path.islink(src):
            sys.exit(f"source missing or not a regular file: {src}")
        st = os.stat(src)
        row = {"source": src, "dest": r["dest"], "group": r["group"], "title": r["title"], "tmdb_type": r["tmdb_type"], "tmdb_id": r["tmdb_id"], "status": r["status"],
               "size": st.st_size, "mtime_ns": st.st_mtime_ns, "inode": st.st_ino, "dev": st.st_dev, "sha256": None,
               "sidecars": [{"path": s, "size": os.path.getsize(s), "sha256": sha256(s)} for s in sidecars_of(src)]}
        if a.hash:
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


def check(plan):
    errors, warns, need = [], [], {}
    dests, lower = set(), set()
    for r in plan["rows"]:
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
        path = next(os.path.dirname(r["dest"]) for r in plan["rows"] if nearest_dev(os.path.dirname(r["dest"])) == dev)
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
    os.link(part, dst)       # fails if dst exists: never overwrites
    os.unlink(part)


def copy_verified(src, dst, want_sha, want_size):
    part = dst + ".part"
    h = hashlib.sha256()
    with open(src, "rb") as i, open(part, "xb") as o:
        while chunk := i.read(CHUNK):
            h.update(chunk); o.write(chunk)
        o.flush(); os.fsync(o.fileno())
    if h.hexdigest() != want_sha or os.path.getsize(part) != want_size or sha256(part) != want_sha:
        os.unlink(part); raise RuntimeError(f"verification failed for {os.path.basename(src)}: partial copy removed")
    shutil.copystat(src, part)
    safe_link_into_place(part, dst)


def need_confirm(a, plan):
    if not a.execute: sys.exit("dry run only: add --execute")
    if a.confirm != plan["plan_sha256"]: sys.exit("--confirm must be the plan sha256 printed by dry-run/manifest (it ties the run to the reviewed plan)")


def cmd_execute(a):
    plan = load_plan(a.plan); need_confirm(a, plan)
    if not plan["hashed"] or any(not r["sha256"] for r in plan["rows"]): sys.exit("the plan has no sha256 values: rebuild with `manifest --hash`")
    errors, _ = check(plan)
    if errors: [print("ERROR", e) for e in errors]; sys.exit("dry-run checks failed: nothing was touched")
    arch = os.path.join(a.plan, "sidecars"); os.makedirs(arch, exist_ok=True)
    for i, r in enumerate(plan["rows"]):          # 1. archive every sidecar first
        for sc in r["sidecars"]:
            to = os.path.join(arch, f"{i:03d}", os.path.basename(sc["path"])); os.makedirs(os.path.dirname(to), exist_ok=True)
            if not os.path.exists(to): shutil.copy2(sc["path"], to)
            if sha256(to) != sc["sha256"]: sys.exit(f"sidecar archive verification failed: {to}")
        if r["sidecars"]: journal(a.plan, op="sidecars-archived", source=r["source"], n=len(r["sidecars"]))
    for r in plan["rows"]:                         # 2. move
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
            copy_verified(s, d, r["sha256"], r["size"]); journal(a.plan, op="copy", source=s, dest=d, sha256=r["sha256"])
        print("done", os.path.basename(d), flush=True)
    print("executed. Sources of copies are still in place; run verify, check Jellyfin, then finalize.")


def cmd_verify(a):
    plan = load_plan(a.plan); bad = 0
    for r in plan["rows"]:
        d = r["dest"]
        if not os.path.isfile(d): print("MISSING ", d); bad += 1; continue
        ok = os.path.getsize(d) == r["size"] and r["sha256"] and sha256(d) == r["sha256"]
        print("ok      " if ok else "MISMATCH", d); bad += (not ok)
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
            if sha256(d) != r["sha256"]: sys.exit(f"destination differs from the manifest, left alone: {d}")
            os.unlink(d); journal(a.plan, op="rollback-delete-copy", dest=d)
        else:
            os.makedirs(os.path.dirname(s), exist_ok=True)
            if os.stat(d).st_dev == nearest_dev(os.path.dirname(s)):
                os.rename(d, s); journal(a.plan, op="rollback-rename", source=s, dest=d)
            else:
                copy_verified(d, s, r["sha256"], r["size"]); os.unlink(d); journal(a.plan, op="rollback-copy-back", source=s, dest=d)
    if a.execute:
        for line in reversed([json.loads(x) for x in open(os.path.join(a.plan, "journal.jsonl"))] if os.path.exists(os.path.join(a.plan, "journal.jsonl")) else []):
            if line["op"] == "mkdir":
                try: os.rmdir(line["path"])
                except OSError: pass


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    m = sub.add_parser("manifest"); m.add_argument("--mapping", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "mapping.csv")); m.add_argument("--out", required=True)
    m.add_argument("--source-root", default="/mnt/disk1/Anime/Pokemon"); m.add_argument("--dest-root", action="append", default=None); m.add_argument("--hash", action="store_true"); m.add_argument("--group")
    for n in ("dry-run", "execute", "verify", "finalize", "rollback"):
        p = sub.add_parser(n); p.add_argument("--plan", required=True)
        if n in ("execute", "finalize", "rollback"): p.add_argument("--execute", action="store_true")
        if n in ("execute", "finalize"): p.add_argument("--confirm")
    a = ap.parse_args()
    if a.cmd == "manifest" and not a.dest_root: a.dest_root = ["/mnt/media/Movies", "/mnt/disk1/Anime"]
    code = {"manifest": cmd_manifest, "dry-run": cmd_dry_run, "execute": cmd_execute, "verify": cmd_verify, "finalize": cmd_finalize, "rollback": cmd_rollback}[a.cmd](a)
    sys.exit(code or 0)


if __name__ == "__main__":
    main()
