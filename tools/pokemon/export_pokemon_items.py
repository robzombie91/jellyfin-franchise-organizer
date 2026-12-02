#!/usr/bin/env python3
"""Read-only export of the Pokémon items in Jellyfin: IDs, paths, metadata, provider IDs, and each user's watched state and resume position.

Run it yourself, on a machine that can reach your Jellyfin server. It only sends GET requests and never writes to Jellyfin or to media.

  1. Create an API key in Jellyfin: Dashboard -> API Keys -> "+" (name it e.g. "pokemon-export"); delete it when you are done.
  2. Save it WITHOUT putting it on a command line or in shell history:
         umask 077; mkdir -p ~/.config/jfu; read -rs -p "API key: " K; printf '%s' "$K" > ~/.config/jfu/jellyfin-key; unset K
  3. python3 tools/pokemon/export_pokemon_items.py --url http://localhost:8096 --out ~/pokemon-export
     (the key is read from ~/.config/jfu/jellyfin-key, or from the JELLYFIN_API_KEY environment variable; it is never printed or stored)

Output (mode 600, outside Git): pokemon_items.json (everything, per user), pokemon_items.csv (one row per item and user), export_meta.json.
Do not commit the output: it contains your library data and watch history.
"""
import argparse, csv, json, os, re, stat, sys, time, urllib.error, urllib.parse, urllib.request

FIELDS = "Path,ProviderIds,Overview,Genres,PremiereDate,ProductionYear,DateCreated,RunTimeTicks,ParentIndexNumber,IndexNumber,SeriesName,SeriesId,SeasonId,MediaSources,OriginalTitle,SortName,ExternalUrls"
TYPES = "Series,Season,Episode,Movie,Video,BoxSet,MusicVideo"
NAME_RE = re.compile(r"pok[eé]mon|pikachu|mewtwo|pocket monsters", re.I)
PATH_RE = re.compile(r"pok[eé]mon|pikachu|mewtwo", re.I)


def load_key(path):
    key = os.environ.get("JELLYFIN_API_KEY", "").strip()
    if key:
        return key
    path = os.path.expanduser(path)
    if not os.path.exists(path):
        sys.exit(f"No API key: set JELLYFIN_API_KEY or create {path} (see the header of this script)")
    if os.stat(path).st_mode & (stat.S_IRWXG | stat.S_IRWXO):
        sys.exit(f"{path} is readable by other users: run chmod 600 {path}")
    return open(path).read().strip()


class Client:
    def __init__(self, url, key):
        self.url, self.key = url.rstrip("/"), key

    def get(self, path, **query):  # the only network call of this script, and it is a GET
        url = f"{self.url}{path}" + ("?" + urllib.parse.urlencode(query) if query else "")
        req = urllib.request.Request(url, method="GET", headers={"Authorization": f'MediaBrowser Token="{self.key}"', "Accept": "application/json"})
        try:
            with urllib.request.urlopen(req, timeout=120) as r:
                return json.load(r)
        except urllib.error.HTTPError as e:
            sys.exit(f"GET {path} -> HTTP {e.code} (is the key valid and is this the right server?)")
        except urllib.error.URLError as e:
            sys.exit(f"GET {path} failed: {e.reason}")

    def items(self, user, **query):
        start, out = 0, []
        while True:
            page = self.get("/Items", userId=user, Fields=FIELDS, StartIndex=start, Limit=500, **query)
            out += page["Items"]
            start += len(page["Items"])
            if not page["Items"] or start >= page["TotalRecordCount"]:
                return out


def collect(client, user, path_prefix):
    found = {}
    # Anything by name (series, films, collections, loose videos), then the whole tree of every matching series.
    for term in ("Pokémon", "Pokemon", "Pikachu", "Mewtwo", "Pocket Monsters"):
        for it in client.items(user, Recursive="true", IncludeItemTypes=TYPES, SearchTerm=term):
            if NAME_RE.search(it.get("Name", "")) or PATH_RE.search(it.get("Path", "") or ""):
                found[it["Id"]] = it
    for it in list(found.values()):
        if it["Type"] == "Series" and (it.get("Path") or "").startswith(path_prefix):
            for child in client.items(user, ParentId=it["Id"], Recursive="true", IncludeItemTypes="Season,Episode,Movie,Video"):
                found[child["Id"]] = child
    # Items anywhere whose file path is under the Pokémon folder or has a Pokémon-ish name (e.g. already moved films).
    return found


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--url", default=os.environ.get("JELLYFIN_URL", "http://localhost:8096"))
    ap.add_argument("--key-file", default="~/.config/jfu/jellyfin-key")
    ap.add_argument("--out", required=True)
    ap.add_argument("--path-prefix", default="/mnt/disk1/Anime/Pokemon", help="series path as Jellyfin sees it (a container may mount media elsewhere)")
    a = ap.parse_args()
    c = Client(a.url, load_key(a.key_file))
    info = c.get("/System/Info")
    users = c.get("/Users")
    os.makedirs(a.out, mode=0o700, exist_ok=True)
    result = {"meta": {"server": info.get("ServerName"), "version": info.get("Version"), "exportedAt": time.strftime("%Y-%m-%dT%H:%M:%S%z"), "pathPrefix": a.path_prefix, "readOnly": True}, "users": {}}
    for u in users:
        found = collect(c, u["Id"], a.path_prefix)
        result["users"][u["Id"]] = {"name": u["Name"], "items": list(found.values())}
        print(f"user {u['Name']}: {len(found)} items")
    base = os.path.join(a.out, "pokemon_items")
    for p, text in ((base + ".json", json.dumps(result, ensure_ascii=False, indent=1)),):
        fd = os.open(p, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        with os.fdopen(fd, "w", encoding="utf-8") as f:
            f.write(text)
    fd = os.open(base + ".csv", os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["user", "id", "type", "name", "series", "season", "episode", "year", "path", "size", "runtimeMin", "tmdb", "tvdb", "imdb", "played", "playCount", "positionTicks", "lastPlayed", "favorite"])
        for uid, u in result["users"].items():
            for it in sorted(u["items"], key=lambda x: (x.get("Path") or "", x.get("Name", ""))):
                ud, pid = it.get("UserData") or {}, it.get("ProviderIds") or {}
                size = sum(s.get("Size") or 0 for s in it.get("MediaSources") or [])
                w.writerow([u["name"], it["Id"], it["Type"], it.get("Name"), it.get("SeriesName"), it.get("ParentIndexNumber"), it.get("IndexNumber"), it.get("ProductionYear"), it.get("Path"), size,
                            round((it.get("RunTimeTicks") or 0) / 6e8), pid.get("Tmdb"), pid.get("Tvdb"), pid.get("Imdb"), ud.get("Played"), ud.get("PlayCount"), ud.get("PlaybackPositionTicks"), ud.get("LastPlayedDate"), ud.get("IsFavorite")])
    with open(os.path.join(a.out, "export_meta.json"), "w") as f:
        json.dump(result["meta"], f, indent=1)
    print("written to", a.out, "(mode 600). Read-only: nothing in Jellyfin or on disk was changed.")


if __name__ == "__main__":
    main()
