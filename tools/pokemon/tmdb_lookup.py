#!/usr/bin/env python3
"""Confirms the proposed TMDb identifiers in mapping.csv and finds the missing ones. Sends only public titles and IDs to TMDb (no library
paths, no file names, no watch data); never changes mapping.csv, writes review files you read first.

Supplying a TMDb key (free account at themoviedb.org -> Settings -> API) without exposing it:
  umask 077; mkdir -p ~/.config/jfu; read -rs -p "TMDb key or read-access token: " K; printf '%s' "$K" > ~/.config/jfu/tmdb-key; unset K
or export it in the current shell only:   read -rs TMDB_API_KEY; export TMDB_API_KEY
The key is never printed, logged, passed on a command line, written to the output files or committed (errors are redacted). Delete it afterwards.

  verify   tmdb_lookup.py verify  --mapping mapping.csv --out review_verify.csv    GET /movie/{id} or /tv/{id} for every row that has an ID; shows TMDb's title and date next to ours
  search   tmdb_lookup.py search  --mapping mapping.csv --out review_candidates.csv  for rows without an ID: top candidates from /search/movie and /search/tv
  episodes tmdb_lookup.py episodes --mapping mapping.csv --out review_episodes.csv   TMDb's season/episode list for the four miniseries beside the numbers taken from file names
"""
import argparse, csv, json, os, re, stat, sys, time, urllib.error, urllib.parse, urllib.request

API = "https://api.themoviedb.org/3"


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
    time.sleep(0.3)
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


def verify(a, key):
    seen, out = {}, []
    for r in rows(a.mapping):
        if not r["tmdb_id"]:
            continue
        k = (r["tmdb_type"], r["tmdb_id"])
        if k not in seen:
            seen[k] = get(key, f"/{k[0]}/{k[1]}")
        d = seen[k]
        if d is None:
            out.append([r["group"], r["title"], r["year"], k[0], k[1], "NOT FOUND", "", "", "FAIL"]); continue
        title, date = d.get("title") or d.get("name"), (d.get("release_date") or d.get("first_air_date") or "")
        norm = lambda s: re.sub(r"[^a-z0-9]+", "", s.lower().replace("é", "e"))
        close = norm(r["title"].split(" - ")[-1])[:12] in norm(title) or norm(title)[:12] in norm(r["title"])
        out.append([r["group"], r["title"], r["year"], k[0], k[1], title, date, d.get("original_title") or d.get("original_name"), "ok" if close else "CHECK"])
    write(a.out, ["group", "our title", "our year", "type", "tmdb id", "TMDb title", "TMDb date", "TMDb original title", "match"], out)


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
    out, done = [], set()
    for r in rows(a.mapping):
        if not r["group"].startswith("miniseries:") or r["tmdb_id"] in done:
            continue
        done.add(r["tmdb_id"])
        show = get(key, f"/tv/{r['tmdb_id']}") or {}
        for s in show.get("seasons", []):
            season = get(key, f"/tv/{r['tmdb_id']}/season/{s['season_number']}") or {}
            for e in season.get("episodes", []):
                out.append([r["group"], show.get("name"), e["season_number"], e["episode_number"], e["name"], e.get("air_date")])
        for m in (x for x in rows(a.mapping) if x["tmdb_id"] == r["tmdb_id"]):
            out.append([m["group"], "OURS", "", re.search(r"S01E([\d-]+E?\d*)", m["dest"]).group(1) if re.search(r"S01E", m["dest"]) else "", m["title"], ""])
    write(a.out, ["group", "series", "season", "episode", "title", "air date"], out)


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("command", choices=("verify", "search", "episodes")); ap.add_argument("--mapping", default=os.path.join(os.path.dirname(__file__), "mapping.csv")); ap.add_argument("--out", required=True)
    a = ap.parse_args()
    {"verify": verify, "search": search, "episodes": episodes}[a.command](a, load_key())


if __name__ == "__main__":
    main()
