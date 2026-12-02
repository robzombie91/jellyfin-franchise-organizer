#!/usr/bin/env python3
"""Confirms the proposed TMDb identifiers in mapping.csv and finds the missing ones. Sends only public titles and IDs to TMDb (no library
paths, no file names, no watch data); never changes mapping.csv, writes review files you read first.

Supplying a TMDb key (free account at themoviedb.org -> Settings -> API) without exposing it:
  umask 077; mkdir -p ~/.config/jfu; read -rs -p "TMDb key or read-access token: " K; printf '%s' "$K" > ~/.config/jfu/tmdb-key; unset K
or export it in the current shell only:   read -rs TMDB_API_KEY; export TMDB_API_KEY
The key is never printed, logged, passed on a command line, written to the output files or committed (errors are redacted). Delete it afterwards.

  verify   tmdb_lookup.py verify  --mapping mapping.csv --out review_verify.csv    every id: Wikidata vs TMDb on title, year, IMDb id; prints conflicts (exit 2 if any)
  search   tmdb_lookup.py search  --mapping mapping.csv --out review_candidates.csv  for rows without an ID: top candidates from /search/movie and /search/tv
  episodes tmdb_lookup.py episodes --mapping mapping.csv --out review_episodes.csv   TMDb's season/episode list for the four miniseries beside the numbers taken from file names
"""
import argparse, csv, difflib, json, os, re, stat, sys, time, urllib.error, urllib.parse, urllib.request

API = os.environ.get("TMDB_API_BASE", "https://api.themoviedb.org/3")  # the override exists for the offline tests


def load_key(path="~/.config/jfu/tmdb-key"):
    key = (os.environ.get("TMDB_API_KEY") or os.environ.get("TMDB_READ_TOKEN") or "").strip()
    if not key:
        p = os.path.expanduser(path)
        if not os.path.exists(p):
            sys.exit(f"No TMDb key: set TMDB_API_KEY or create {p} (see the header of this script)")
        if os.stat(p).st_mode & (stat.S_IRWXG | stat.S_IRWXO):
            sys.exit(f"{p} is readable by other users: run chmod 600 {p}")
        key = open(p).read().strip()
    return key


def get(key, path, **q):
    headers = {"Accept": "application/json", "User-Agent": "jellyfin-franchise-organizer-audit"}
    if key.startswith("eyJ"):
        headers["Authorization"] = "Bearer " + key
    else:
        q["api_key"] = key
    time.sleep(float(os.environ.get("TMDB_DELAY", "0.3")))
    try:
        with urllib.request.urlopen(urllib.request.Request(API + path + "?" + urllib.parse.urlencode(q), headers=headers), timeout=30) as r:
            return json.load(r)
    except urllib.error.HTTPError as e:
        if e.code == 404:
            return None
        sys.exit(f"TMDb GET {path} -> HTTP {e.code}")  # the URL (which may carry the key) is not printed
    except urllib.error.URLError as e:
        sys.exit(f"TMDb GET {path} failed: {e.reason}")


def rows(path):
    return list(csv.DictReader(open(path, encoding="utf-8")))


def write(path, header, data):
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f); w.writerow(header); w.writerows(data)
    print("wrote", path)


def norm(t):
    return re.sub(r"[^a-z0-9]+", " ", (t or "").lower().replace("é", "e").replace("’", "'")).strip()


def similar(a, b):
    a, b = norm(a), norm(b)
    return difflib.SequenceMatcher(None, a, b).ratio() if a and b else 0.0


def verify(a, key):
    """Compares Wikidata's answer (mapping.csv) with TMDb's for every id: title, year, IMDb id, type. Prints a conflict summary."""
    seen, out, conflicts = {}, [], 0
    done = set()
    for r in rows(a.mapping):
        if not r["tmdb_id"] or r["action"] == "hold":
            continue
        k = (r["tmdb_type"], r["tmdb_id"])
        if r["group"].startswith("miniseries:"):   # rows are episodes: check the series once, by its name
            if k in done: continue
            r = dict(r, title=r["group"].split(":", 1)[1])
        done.add(k)
        if k not in seen:
            seen[k] = get(key, f"/{k[0]}/{k[1]}", append_to_response="external_ids")
        d, problems = seen[k], []
        if d is None:
            problems.append("TMDb has no such id (404)")
            out.append([r["group"], r["title"], r["year"], r["imdb"], k[0], k[1], "", "", "", "CONFLICT", "; ".join(problems)]); conflicts += 1; continue
        title, date = d.get("title") or d.get("name"), (d.get("release_date") or d.get("first_air_date") or "")
        imdb = d.get("imdb_id") or (d.get("external_ids") or {}).get("imdb_id") or ""
        names = [title, d.get("original_title") or d.get("original_name")]
        ours = re.sub(r"^Pok[eé]mon\s*-\s*", "", r["title"])
        if max(similar(ours, n) for n in names if n) < 0.55 and not any(norm(ours) in norm(n) or norm(n) in norm(ours) for n in names if n):
            problems.append(f"title differs: ours '{r['title']}' vs TMDb '{title}'")
        if r["imdb"] and imdb and r["imdb"] != imdb:
            problems.append(f"IMDb differs: Wikidata {r['imdb']} vs TMDb {imdb}")
        elif r["imdb"] and not imdb:
            problems.append("TMDb has no IMDb id to compare (weaker confirmation)")
        if r["year"] and date[:4].isdigit() and abs(int(date[:4]) - int(r["year"])) > 1:
            problems.append(f"year differs: ours {r['year']} vs TMDb {date[:4]}")
        hard = [p for p in problems if not p.startswith("TMDb has no IMDb")]
        conflicts += bool(hard)
        out.append([r["group"], r["title"], r["year"], r["imdb"], k[0], k[1], title, date, imdb, "CONFLICT" if hard else ("ok (weak)" if problems else "ok"), "; ".join(problems)])
    write(a.out, ["group", "our title", "our year", "wikidata imdb", "type", "tmdb id", "TMDb title", "TMDb date", "TMDb imdb", "result", "details"], out)
    print(f"{len(out)} rows checked, {conflicts} conflict(s) between Wikidata and TMDb." + ("  Review them before approving the mapping." if conflicts else "  No conflicts."))
    for row in out:
        if row[9] == "CONFLICT": print("  CONFLICT:", row[1], "->", row[10])
    if conflicts: sys.exit(2)


def search(a, key):
    out = []
    for r in rows(a.mapping):
        if r["tmdb_id"]:
            continue
        q = re.sub(r"^Pokemon\s*-?\s*|^Mystery Dungeo?n? - ", "", r["title"]).strip()
        for kind in ("movie", "tv"):
            res = (get(key, f"/search/{kind}", query=q, include_adult="false") or {}).get("results", [])[:3]
            for c in res:
                out.append([r["source"], r["title"], kind, c["id"], c.get("title") or c.get("name"), c.get("release_date") or c.get("first_air_date"), (c.get("overview") or "")[:100]])
    write(a.out, ["source file", "our title", "type", "candidate id", "candidate title", "date", "overview"], out)


def episodes(a, key):
    """For each miniseries: our file-name numbering against TMDb's season/episode list; flags renumbering and missing episodes. Changes nothing."""
    out, problems, done = [], 0, set()
    allrows = rows(a.mapping)
    for r in allrows:
        if not r["group"].startswith("miniseries:") or r["tmdb_id"] in done:
            continue
        done.add(r["tmdb_id"])
        show = get(key, f"/tv/{r['tmdb_id']}") or {}
        tm = {}
        for s in show.get("seasons", []):
            season = get(key, f"/tv/{r['tmdb_id']}/season/{s['season_number']}") or {}
            for e in season.get("episodes", []):
                tm[(e["season_number"], e["episode_number"])] = e["name"]
        used = set()
        for m in (x for x in allrows if x["tmdb_id"] == r["tmdb_id"] and x["dest"] and x["group"].startswith("miniseries:")):
            mm = re.search(r"S(\d+)E(\d+)(?:-E(\d+))?", m["dest"])
            season, ep = int(mm.group(1)), int(mm.group(2)); last = int(mm.group(3) or ep)
            same = tm.get((season, ep))
            best = max(tm.items(), key=lambda kv: similar(m["title"], kv[1]), default=(None, None))
            ratio = similar(m["title"], same) if same else 0
            if last != ep:   # multi-episode file: every covered number must exist
                same_ok = all((season, n) in tm for n in range(ep, last + 1)); verdict = "ok (range)" if same_ok else "CHECK range"
            elif ratio >= 0.6 or (same and norm(m["title"]) in norm(same)): verdict = "ok"
            elif best[0] and similar(m["title"], best[1]) >= 0.6: verdict = f"RENUMBER to S{best[0][0]:02d}E{best[0][1]:02d}"
            elif not tm: verdict = "TMDb has no episode list"
            else: verdict = "UNMATCHED"
            for n in range(ep, last + 1): used.add((season, n))
            problems += not verdict.startswith("ok")
            out.append([m["group"], f"S{season:02d}E{ep:02d}" + (f"-E{last:02d}" if last != ep else ""), m["title"], same or "", f"{similar(m['title'], same):.2f}" if same else "", verdict])
        for (sn, en), name in sorted(tm.items()):
            if (sn, en) not in used: out.append([r["group"], f"S{sn:02d}E{en:02d}", "(no file)", name, "", "TMDb episode we have no file for (informational)"])
    write(a.out, ["group", "our number", "our title", "TMDb title at that number", "similarity", "verdict"], out)
    print(f"{problems} file(s) need a decision (RENUMBER / UNMATCHED / CHECK / no TMDb list)." if problems else "All file numbers agree with TMDb.")
    for row in out:
        if row[5] and not row[5].startswith(("ok", "TMDb episode")): print("  ", row[0], row[1], "|", row[2], "|", row[5])


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("command", choices=("verify", "search", "episodes")); ap.add_argument("--mapping", default=os.path.join(os.path.dirname(__file__), "mapping.csv")); ap.add_argument("--out", required=True)
    a = ap.parse_args()
    {"verify": verify, "search": search, "episodes": episodes}[a.command](a, load_key())


if __name__ == "__main__":
    main()
