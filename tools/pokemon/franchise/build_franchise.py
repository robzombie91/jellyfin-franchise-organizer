#!/usr/bin/env python3
"""Builds the proposed Pokémon franchise through the plugin's admin API. DRY RUN unless --apply.

  isolated test instance:  build_franchise.py --url http://<ip>:8096 --token-file research/phase0/.token --user-name test --apply
  production (later, after approval):  build_franchise.py --url http://localhost:8096 --key-file ~/.config/jfu/jellyfin-key [--apply]

Finds every item by TMDb id (never by Jellyfin id), prints what it found and what it would write, refuses to run if a franchise with the
same name already exists, and writes only through the plugin's own API (a franchise document and its collection); it never touches media,
NFOs or other franchises. The narrative view anchors each original-continuity film after the episode of the main series that preceded its release date."""
import argparse, json, os, sys, urllib.error, urllib.parse, urllib.request
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pokemon_franchise as spec

AUTH = 'MediaBrowser Client="franchise-builder", Device="cli", DeviceId="franchise-builder", Version="1"'


class Api:
    def __init__(self, url, token):
        self.url, self.token = url.rstrip("/"), token

    def call(self, method, path, body=None, headers=None):
        req = urllib.request.Request(self.url + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                     headers={"Authorization": f'{AUTH}, Token="{self.token}"', "Content-Type": "application/json", **(headers or {})})
        try:
            with urllib.request.urlopen(req, timeout=300) as r:
                raw = r.read()
                return (json.loads(raw) if raw else None), r.headers
        except urllib.error.HTTPError as e:
            sys.exit(f"{method} {path.split('?')[0]} -> HTTP {e.code}: {e.read().decode(errors='replace')[:300]}")


def find(api, uid, kind, tmdb):
    r, _ = api.call("GET", f"/Items?userId={uid}&Recursive=true&IncludeItemTypes={kind}&AnyProviderIdEquals=Tmdb.{tmdb}&Fields=ProviderIds,PremiereDate,Path")
    hits = [i for i in r["Items"] if (i.get("ProviderIds") or {}).get("Tmdb") == str(tmdb)]
    if len(hits) != 1: sys.exit(f"{kind} TMDb {tmdb}: {len(hits)} matches (need exactly 1): {[h['Name'] for h in hits]}")
    return hits[0]


def episodes(api, uid, series_id):
    out, start = [], 0
    while True:
        p, _ = api.call("GET", f"/Items?userId={uid}&ParentId={series_id}&Recursive=true&IncludeItemTypes=Episode&Fields=PremiereDate&SortBy=ParentIndexNumber,IndexNumber&StartIndex={start}&Limit=500&EnableImages=false")
        out += p["Items"]; start += len(p["Items"])
        if not p["Items"] or start >= p["TotalRecordCount"]: return [e for e in out if e.get("ParentIndexNumber") and e.get("IndexNumber") and e.get("ParentIndexNumber") > 0]


def anchor_for(eps, date):
    """(season, episode) of the last main-series episode released on or before `date`, by season blocks; None = before the first episode."""
    best = None
    seasons = sorted({e["ParentIndexNumber"] for e in eps})
    chosen = None
    for s in seasons:
        first = min((e["PremiereDate"][:10] for e in eps if e["ParentIndexNumber"] == s and e.get("PremiereDate")), default=None)
        if first and first <= date: chosen = s
    if chosen is None: return None
    inside = [e for e in eps if e["ParentIndexNumber"] == chosen and e.get("PremiereDate") and e["PremiereDate"][:10] <= date]
    last = max(inside, key=lambda e: e["IndexNumber"])
    return (chosen, last["IndexNumber"])


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--url", required=True); ap.add_argument("--apply", action="store_true"); ap.add_argument("--name", default="Pokémon")
    ap.add_argument("--key-file"); ap.add_argument("--token-file"); ap.add_argument("--user-name", help="user whose library view is used for lookups (default: first user)")
    a = ap.parse_args()
    token = open(os.path.expanduser(a.token_file or a.key_file)).read().strip() if (a.token_file or a.key_file) else sys.exit("need --key-file or --token-file")
    api = Api(a.url, token)
    users, _ = api.call("GET", "/Users")
    uid = next((u["Id"] for u in users if not a.user_name or u["Name"] == a.user_name), users[0]["Id"])
    series = {k: find(api, uid, "Series", t) for k, t in spec.SERIES.items()}
    movies = {t: find(api, uid, "Movie", t) for t in spec.MOVIES}
    print("series:", {k: v["Name"] for k, v in series.items()}); print(len(movies), "movies found")
    existing, _ = api.call("GET", "/FranchiseOrganizer/Admin/Franchises")
    names = [f.get("Name") for f in (existing if isinstance(existing, list) else existing.get("Franchises", existing.get("Items", [])))]
    if a.name in names: sys.exit(f'a franchise named "{a.name}" already exists: nothing written')
    eps = episodes(api, uid, series["main"]["Id"])
    print(len(eps), "numbered main-series episodes (season 1-25)")
    orig = sorted((t, movies[t]) for t, (c, _) in spec.MOVIES.items() if c == "original")
    plan = {t: anchor_for(eps, (m.get("PremiereDate") or "")[:10]) for t, m in orig}
    print("narrative anchors (original continuity):")
    for t, m in sorted(orig, key=lambda x: x[1].get("PremiereDate") or ""):
        print(f"  {(m.get('PremiereDate') or '')[:10]}  after S{plan[t][0] if plan[t] else '-'}E{plan[t][1] if plan[t] else '-'}  {m['Name']}  [{spec.MOVIES[t][1]}]")
    if not a.apply: print("DRY RUN: nothing written (add --apply)"); return

    A = "/FranchiseOrganizer/Admin/Franchises"
    res, _ = api.call("POST", A, {"Name": a.name, "SeriesIds": [series[k]["Id"] for k in spec.SERIES]})
    fid = res["Franchise"]["Id"]; print("franchise", fid, "collection", res["Franchise"]["CollectionId"])

    def edit(method, path, body=None):
        d, h = api.call("GET", f"{A}/{fid}")
        _, h2 = (api.call(method, f"{A}/{fid}{path}", body, {"If-Match": h["ETag"]}))
        return _

    def doc():
        d, _ = api.call("GET", f"{A}/{fid}"); return d

    view = doc()["Views"][0]["Id"]
    node_of = {n["SourceId"]: n["Id"] for n in doc()["Views"][0]["Nodes"]}
    src_of = {s["ItemId"].replace("-", ""): s["SourceId"] for s in doc()["Sources"]}
    main_node = node_of[src_of[series["main"]["Id"].replace("-", "")]]
    # --- view 1: release order (flat, by date)
    edit("PUT", f"/Views/{view}", {"Name": spec.RELEASE_VIEW, "Presentation": "Flat", "Ordering": "Chronological"})
    for t, (cont, cat) in spec.MOVIES.items():
        edit("POST", f"/Views/{view}/Nodes", {"Type": "item", "ItemId": movies[t]["Id"], "Category": cat})
    edit("PUT", f"/Views/{view}/Overrides", {"NodeId": main_node, "SeasonNumber": 0, "Hidden": True})
    for k, nm in spec.SECTION_NAMES.items():
        edit("PUT", f"/Views/{view}/Overrides", {"NodeId": node_of[src_of[series[k]["Id"].replace("-", "")]], "SeasonNumber": 1, "DisplayName": nm})
    # --- view 2: Ash's story, manual order, films anchored
    r, _ = api.call("POST", f"{A}/{fid}/Views", {"Name": spec.NARRATIVE_VIEW, "Presentation": "Flat", "Ordering": "Manual"}, {"If-Match": api.call("GET", f"{A}/{fid}")[1]["ETag"]})
    v2 = next(v["Id"] for v in doc()["Views"] if v["Name"] == spec.NARRATIVE_VIEW)
    add = lambda body: edit("POST", f"/Views/{v2}/Nodes", body)
    add({"Type": "series", "ItemId": series["main"]["Id"]})
    for t, m in sorted(orig, key=lambda x: x[1].get("PremiereDate") or ""):
        body = {"Type": "item", "ItemId": m["Id"], "Category": spec.MOVIES[t][1]}
        if plan[t]: body.update({"AnchorSeriesItemId": series["main"]["Id"], "AnchorSeason": plan[t][0], "AnchorEpisode": plan[t][1], "AnchorPlacement": "After"})
        add(body)
    add({"Type": "series", "ItemId": series["chronicles"]["Id"]})
    add({"Type": "group", "Name": spec.GROUP_ALTERNATE, "GroupKind": "Category"})
    g1 = next(n["Id"] for n in next(v for v in doc()["Views"] if v["Id"] == v2)["Nodes"] if n.get("Name") == spec.GROUP_ALTERNATE)
    for t, (cont, cat) in spec.MOVIES.items():
        if cont == "alternate": add({"Type": "item", "ItemId": movies[t]["Id"], "Category": cat, "ParentGroupId": g1})
    for k in ("origins", "generations", "concierge"): add({"Type": "series", "ItemId": series[k]["Id"]})
    add({"Type": "group", "Name": spec.GROUP_STANDALONE, "GroupKind": "Category"})
    g2 = next(n["Id"] for n in next(v for v in doc()["Views"] if v["Id"] == v2)["Nodes"] if n.get("Name") == spec.GROUP_STANDALONE)
    for t, (cont, cat) in spec.MOVIES.items():
        if cont == "standalone": add({"Type": "item", "ItemId": movies[t]["Id"], "Category": cat, "ParentGroupId": g2})
    node2 = {n["SourceId"]: n["Id"] for n in next(v for v in doc()["Views"] if v["Id"] == v2)["Nodes"] if n.get("SourceId") and n["type"] == "series"}
    edit("PUT", f"/Views/{v2}/Overrides", {"NodeId": node2[src_of[series["main"]["Id"].replace("-", "")]], "SeasonNumber": 0, "Hidden": True})
    for k, nm in spec.SECTION_NAMES.items():
        edit("PUT", f"/Views/{v2}/Overrides", {"NodeId": node2[src_of[series[k]["Id"].replace("-", "")]], "SeasonNumber": 1, "DisplayName": nm})
    out, _ = api.call("POST", f"{A}/{fid}/Sync")
    print("done", json.dumps({"franchise": fid, "views": {v["Name"]: v["Id"] for v in doc()["Views"]}, "projection": out["Projection"]["Status"]}))


if __name__ == "__main__":
    main()
