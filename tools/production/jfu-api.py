#!/usr/bin/env python3
"""API-side steps of the supervised installation. See PRODUCTION_INSTALL.md.

  jfu-api.py check                      GET only: version, libraries, savers, collections, plugins
  jfu-api.py baseline <dir> <dir>       GET only: records the two series (by folder), watch states, collections
  jfu-api.py create                     exports the configuration, then creates the one franchise
  jfu-api.py verify [--edited]          runs one reconciliation, then compares the server with the baseline
  jfu-api.py verify-upgrade <version>   after an upgrade or rollback: expected plugin version, same franchise and collection, hiding off, browser data
  jfu-api.py config-baseline            GET only: records EVERY existing franchise as it is now (documents, presentation settings, collections),
                                        the media and watch state of all their sources; nothing is assumed about how many there are
  jfu-api.py config-baseline --focused  the cheap variant (seconds, not 15 minutes) for frontend-only releases; see RELEASE_0.3.2.1.md
  jfu-api.py config-verify <version> [--display-set] [--focused]   after an upgrade or rollback: the live configuration equals config-baseline (any number of
                                        franchises), plugin version, client files, reconciliation; --display-set allows DisplayLibraryIds to differ
  jfu-api.py cleanup                    removes the plugin's collections (rollback; media untouched)
  jfu-api.py export                     saves the franchise configuration

Needs an administrator API key in the file $JFU_KEY_FILE (default ~/jellyfin-unified-prod/api-key).
Output goes to $JFU_OUT (default ~/jellyfin-unified-prod), readable by the owner only.
The key is never printed. Nothing here marks items played or changes any server setting.
"""
import hashlib, json, os, sys, time, urllib.parse, urllib.request, urllib.error

URL = os.environ.get("JFU_URL", "http://127.0.0.1:8096")
OUT = os.environ.get("JFU_OUT", os.path.expanduser("~/jellyfin-unified-prod"))
KEY_FILE = os.environ.get("JFU_KEY_FILE", os.path.join(OUT, "api-key"))
NAME = "Dragon Ball — Unified"
ADMIN = "/FranchiseOrganizer/Admin"
TYPES = ("Series", "Season", "Episode", "Movie", "Video", "BoxSet")


def request(method, path, body=None, expect=(200, 201, 204)):
    with open(KEY_FILE) as f:
        key = f.read().strip()
    headers = {"Authorization": f'MediaBrowser Token="{key}"', "Content-Type": "application/json"}
    data = None if body is None else json.dumps(body).encode()
    try:
        with urllib.request.urlopen(urllib.request.Request(URL + path, data=data, method=method, headers=headers), timeout=300) as r:
            code, raw = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, raw = e.code, e.read()
    if code not in expect:
        raise SystemExit(f"{method} {path.split('?')[0]} -> {code} {raw[:300]!r}")
    return json.loads(raw) if raw else None


def get(path):
    return request("GET", path)


def viewer():
    """An administrator who can see every library, used for all listings.

    A listing without a user (as an API key sends it) makes Jellyfin show collections in place of their member
    series and movies, so every listing here names a user.
    """
    admins = [u for u in get("/Users") if u["Policy"]["IsAdministrator"]]
    admins.sort(key=lambda u: (not u["Policy"].get("EnableAllFolders"), u["Name"]))
    if not admins:
        raise SystemExit("STOP: no administrator user")
    return admins[0]["Id"]


def items(**query):
    query.setdefault("userId", viewer())
    return get("/Items?" + urllib.parse.urlencode(query))["Items"]


def count(kind, user):
    query = {"IncludeItemTypes": kind, "Recursive": "true", "Limit": 0, "EnableTotalRecordCount": "true", "userId": user}
    return get("/Items?" + urllib.parse.urlencode(query))["TotalRecordCount"]


def save(name, value):
    os.makedirs(OUT, mode=0o700, exist_ok=True)
    path = os.path.join(OUT, name)
    with open(os.open(path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600), "w") as f:
        json.dump(value, f, indent=1, ensure_ascii=False)
    return path


def load(name):
    with open(os.path.join(OUT, name)) as f:
        return json.load(f)


def libraries():
    return get("/Library/VirtualFolders")


def saver_summary(folder):
    options = folder.get("LibraryOptions") or {}
    savers = options.get("MetadataSavers")
    return {"savers": "unset (server default applies)" if savers is None else savers,
            "saveLocalMetadata": options.get("SaveLocalMetadata")}


def plugins():
    return sorted((p["Name"], p["Version"], p["Status"]) for p in get("/Plugins"))


def check():
    info = get("/System/Info/Public")
    print("server", info["Version"])
    if not info["Version"].startswith("12.4."):
        raise SystemExit("STOP: not a 12.4 server")
    for folder in libraries():
        print(f"library {folder['Name']!r} type={folder.get('CollectionType')} registered={bool(folder.get('ItemId'))} "
              f"{saver_summary(folder)} locations={folder['Locations']}")
    boxsets = [f for f in libraries() if f.get("CollectionType") == "boxsets"]
    print("Collections library:", "present and registered" if any(f.get("ItemId") for f in boxsets) else "present, NOT registered" if boxsets else "absent")
    config = get("/System/Configuration")
    print("grouping into collections:", {k: v for k, v in config.items() if k.startswith("EnableGrouping")})
    nfo = get("/System/Configuration/xbmcmetadata")
    print("NFO saver writes a user's watched state:", bool(nfo.get("UserId")), "| saves image paths:", nfo.get("SaveImagePathsInNfo"))
    for name, version, state in plugins():
        print(f"plugin {name} {version} {state}")
    print("existing collections:", len(items(IncludeItemTypes="BoxSet", Recursive="true")))
    if any(p[0] == "Franchise Organizer" for p in plugins()):
        print("franchises:", get(ADMIN + "/Franchises")["TotalRecordCount"])


ITEM_FIELDS = "Path,Overview,ProviderIds,MediaSources,Genres,Tags,Studios,People"


def describe(item):
    keep = ("Id", "Type", "Name", "OriginalTitle", "Path", "ProviderIds", "IndexNumber", "ParentIndexNumber", "PremiereDate",
            "ProductionYear", "OfficialRating", "CommunityRating", "ImageTags", "BackdropImageTags", "ParentId", "SeriesId", "SeasonId")
    result = {k: item.get(k) for k in keep}
    rest = {k: item.get(k) for k in ("Overview", "Genres", "Tags", "Studios", "People")}
    result["textHash"] = hashlib.sha256(json.dumps(rest, sort_keys=True).encode()).hexdigest()
    result["mediaSources"] = [(m.get("Id"), m.get("Path"), m.get("Size")) for m in item.get("MediaSources") or []]
    return result


def snapshot(series_ids):
    media, user_data, playback = {}, {}, {}
    for sid in series_ids:
        found = items(Ids=sid, Fields=ITEM_FIELDS) + items(ParentId=sid, Recursive="true", Fields=ITEM_FIELDS)
        media.update({i["Id"]: describe(i) for i in found})
    users = get("/Users")
    for user in users:
        states = {}
        for sid in series_ids:
            for query in ({"Ids": sid}, {"ParentId": sid, "Recursive": "true"}):
                for i in items(userId=user["Id"], **query):
                    data = i.get("UserData") or {}
                    states[i["Id"]] = {k: data.get(k) for k in ("Played", "PlaybackPositionTicks", "PlayCount", "LastPlayedDate", "IsFavorite", "UnplayedItemCount")}
        user_data[user["Id"]] = states
    for sid in series_ids:
        for episode in items(ParentId=sid, Recursive="true", IncludeItemTypes="Episode", SortBy="ParentIndexNumber,IndexNumber", Limit="3"):
            info = get(f"/Items/{episode['Id']}/PlaybackInfo?userId={viewer()}")
            playback[episode["Id"]] = [(m.get("Id"), m.get("Path"), m.get("Size"), m.get("Container")) for m in info["MediaSources"]]
    collections = {}
    for box in items(IncludeItemTypes="BoxSet", Recursive="true", Fields="ProviderIds,Path"):
        collections[box["Id"]] = {"name": box["Name"], "path": box.get("Path"), "providerIds": box.get("ProviderIds"),
                                  "members": sorted(i["Id"] for i in items(ParentId=box["Id"]))}
    admin = viewer()
    counts = {t: count(t, admin) for t in TYPES}
    # What each user finds in the libraries: unchanged lists mean nothing was hidden or duplicated.
    visible = {u["Id"]: {"series": sorted(i["Id"] for i in items(userId=u["Id"], IncludeItemTypes="Series", Recursive="true")),
                         "movies": sorted(i["Id"] for i in items(userId=u["Id"], IncludeItemTypes="Movie", Recursive="true")),
                         "episodes": count("Episode", u["Id"])} for u in users}
    return {"media": media, "userData": user_data, "playback": playback, "collections": collections, "counts": counts, "visible": visible}


def find_series(folder):
    matches = [s for s in items(IncludeItemTypes="Series", Recursive="true", Fields="Path") if s.get("Path") == folder.rstrip("/")]
    if len(matches) != 1:
        raise SystemExit(f"STOP: expected exactly one series at {folder}, found {len(matches)}")
    return matches[0]["Id"]


def baseline(folders):
    if len(folders) != 2:
        raise SystemExit("give the two series folders, first series first")
    ids = [find_series(f) for f in folders]
    state = {"takenAt": time.time(), "folders": folders, "seriesIds": ids,
             "libraries": {f["Name"]: saver_summary(f) for f in libraries()}, "plugins": plugins(), **snapshot(ids)}
    path = save("baseline.json", state)
    played = sum(v["Played"] is True for u in state["userData"].values() for v in u.values())
    resume = sum(bool(v["PlaybackPositionTicks"]) for u in state["userData"].values() for v in u.values())
    print(f"series {ids}\nitems {len(state['media'])}, users {len(state['userData'])}, played states {played}, resume positions {resume}")
    print("counts", state["counts"], "\ncollections", len(state["collections"]), "\nsaved", path)


def export():
    path = save(time.strftime("export-%Y%m%d-%H%M%S.json"), get(ADMIN + "/Export"))
    print("exported to", path)


def create(args):
    base = load("baseline.json")
    if time.time() - base["takenAt"] > 6 * 3600:
        raise SystemExit("STOP: the baseline is older than 6 hours; take it again")
    if get(ADMIN + "/Franchises")["TotalRecordCount"]:
        raise SystemExit("STOP: a franchise already exists")
    saving = {n: s for n, s in {f["Name"]: saver_summary(f) for f in libraries()}.items() if s["savers"] != []}
    if saving and "--nfo-savers-reviewed" not in args:
        raise SystemExit(f"STOP: metadata savers may be active: {saving}. Review PRODUCTION_INSTALL.md, then pass --nfo-savers-reviewed")
    export()
    result = request("POST", ADMIN + "/Franchises", {"Name": NAME, "SeriesIds": base["seriesIds"]})
    save("created.json", result)
    projection = result["Projection"]
    print("franchise", result["Franchise"]["Id"], "collection", result["Franchise"].get("CollectionId"))
    print("projection", projection["Status"], projection.get("Detail") or "")
    if projection["Status"] != "InSync":
        sys.exit(1)


def differences(label, old, new):
    old, new = json.loads(json.dumps(old)), json.loads(json.dumps(new))
    found = [f"{label}: removed {k}" for k in old.keys() - new.keys()] + [f"{label}: added {k}" for k in new.keys() - old.keys()]
    for key in old.keys() & new.keys():
        if old[key] != new[key]:
            a, b = old[key], new[key]
            fields = sorted(f for f in set(a) | set(b) if a.get(f) != b.get(f)) if isinstance(a, dict) and isinstance(b, dict) else []
            found.append(f"{label}: {key} differs {fields}")
    return found


def post_install(base, cid):
    """True if the baseline was taken after the franchise existed (procedure step 4 re-takes it), so it already holds the
    franchise's collection. Then the server must match it exactly; with a pre-install baseline the collection is the one addition."""
    return cid is not None and cid in base["collections"]


def verify(args=()):
    edited = "--edited" in args   # after franchise edits that add entries: the two series must still be there, extra members are expected
    base = load("baseline.json")
    created = load("created.json")["Franchise"]
    fid, ids = created["Id"], base["seriesIds"]
    ok = True

    def result(name, passed, detail=""):
        nonlocal ok
        ok &= bool(passed)
        print("PASS" if passed else "FAIL", name, "" if passed else detail)

    all_franchises = get(ADMIN + "/Franchises")
    result("exactly one franchise", all_franchises["TotalRecordCount"] == 1, all_franchises)
    detail = get(f"{ADMIN}/Franchises/{fid}")
    cid = detail.get("CollectionId")
    found_sources = [(s["Status"], s.get("ItemId")) for s in detail["Sources"]]
    expected_sources = [("Resolved", i) for i in ids]
    result("both sources resolve to the original items",
           found_sources[:2] == expected_sources and (edited or found_sources == expected_sources) and all(x[0] == "Resolved" for x in found_sources), detail["Sources"])
    # Idempotent: on a healthy franchise it writes nothing.
    status = request("POST", ADMIN + "/Reconciliation")
    mine = [f for f in status["Report"]["Franchises"] if f["Id"] == fid]
    result("reconciliation reports InSync with no writes", mine and mine[0]["Status"] == "InSync" and mine[0]["Writes"] == 0, mine)
    now = snapshot(ids)
    box = now["collections"].get(cid)
    result("collection is listed", box is not None, (cid, list(now["collections"])))
    if box:
        result("collection name", box["name"] == NAME, box["name"])
        result("ownership marker", (box["providerIds"] or {}).get("FranchiseOrganizer") == fid, box["providerIds"])
        result("collection folder is plugin-specific", f"[fo-{fid}]" in (box["path"] or ""), box["path"])
        result("members are exactly the two series" if not edited else "members include both series (franchise was edited)",
               set(ids) <= set(box["members"]) if edited else box["members"] == sorted(ids), box["members"])
    for label in ("media", "playback"):
        found = differences(label, base[label], now[label])
        result(f"{label} identical to baseline", not found, found[:20])
    for user, states in base["userData"].items():
        found = differences("watch state", states, now["userData"].get(user, {}))
        result(f"watch states and resume positions identical (user {user[:6]})", not found, found[:20])
    for user, seen in base["visible"].items():
        found = differences("library listing", seen, now["visible"].get(user, {}))
        result(f"series, movies and episode count each user finds are unchanged (user {user[:6]})", not found, found)
    others = {k: v for k, v in now["collections"].items() if k != cid}
    before = {k: v for k, v in base["collections"].items() if k != cid}
    found = differences("collection", before, others)
    result("other collections unchanged", not found, found[:20])
    after_install = post_install(base, cid)
    expected = base["counts"] if after_install else {**base["counts"], "BoxSet": base["counts"]["BoxSet"] + 1}
    result("item counts " + ("identical to the post-install baseline" if after_install else "unchanged except one collection") + " (no duplicate playable items)", now["counts"] == expected, (base["counts"], now["counts"]))
    after = {f["Name"]: saver_summary(f) for f in libraries()}
    result("saver settings of the existing libraries unchanged", {k: after.get(k) for k in base["libraries"]} == base["libraries"])
    print("INFO libraries added since the baseline:", sorted(set(after) - set(base["libraries"])) or "none")
    save("verify.json", {"passed": ok, "at": time.time(), "franchise": detail})
    sys.exit(0 if ok else 1)


def verify_upgrade(args):
    """GET-only checks (plus one reconciliation) that an upgrade or a rollback kept the franchise and its collection."""
    expected = args[0] if args else sys.exit("give the expected plugin version, e.g. 0.3.0.0")
    created = load("created.json")["Franchise"]
    fid = created["Id"]
    ok = True

    def result(name, passed, detail=""):
        nonlocal ok
        ok &= bool(passed)
        print("PASS" if passed else "FAIL", name, "" if passed else detail)

    mine = [p for p in plugins() if p[0] == "Franchise Organizer"]
    result(f"exactly one Franchise Organizer {expected}, Active", mine == [("Franchise Organizer", expected, "Active")], mine)
    franchises = get(ADMIN + "/Franchises")
    result("the same single franchise", franchises["TotalRecordCount"] == 1 and franchises["Items"][0]["Id"] == fid, franchises)
    detail = get(f"{ADMIN}/Franchises/{fid}")
    result("native collection ID unchanged", detail.get("CollectionId") == created.get("CollectionId") or created.get("CollectionId") is None,
           (detail.get("CollectionId"), created.get("CollectionId")))
    boxes = items(IncludeItemTypes="BoxSet", Recursive="true")
    base = load("baseline.json")
    wanted = len(base["collections"]) + (0 if post_install(base, detail.get("CollectionId")) else 1)
    result("exactly one collection of the franchise (no duplicate)", sum(1 for b in boxes if b["Id"] == detail.get("CollectionId")) == 1 and len(boxes) == wanted, [b["Name"] for b in boxes])
    if tuple(int(x) for x in expected.split(".")) >= (0, 3, 0, 0):
        try:
            result("original-item hiding is off by default", get(f"{ADMIN}/Franchises/{fid}/Hiding") == {"Enabled": False}, get(f"{ADMIN}/Franchises/{fid}/Hiding"))
        except SystemExit as e:
            result("hiding setting readable", False, e)
        if tuple(int(x) for x in expected.split(".")) >= (0, 3, 1, 0):
            pres = get(f"{ADMIN}/Franchises/{fid}/Presentation")
            result("library card on, hiding off by default", pres.get("ShowInLibrary") is True and pres.get("HideOriginals") is False, pres)
        # The browse routes need a user session, so sections and timelines are checked in the browser (rehearsal and manual checklist).
        views = detail.get("Views") or []
        result("the franchise has a default view over both series", bool(views) and len(detail["Sources"]) >= 2 and all(x["Status"] == "Resolved" for x in detail["Sources"]), detail.get("Views"))
        client = ("main.js", "browser.js", "editor.js", "library.js", "dom.js", "order.js", "routes.js", "franchise.css") if tuple(int(x) for x in expected.split(".")) >= (0, 3, 1, 1) \
            else ("main.js", "browser.js", "editor.js", "library.js", "dom.js", "franchise.css") if tuple(int(x) for x in expected.split(".")) >= (0, 3, 1, 0) \
            else ("main.js", "browser.js", "editor.js", "hiding.js", "franchise.css")
        for name in client:
            code = urllib.request.urlopen(f"{URL}/FranchiseOrganizer/Client/{name}", timeout=20).status
            result(f"client file {name} is served", code == 200, code)
        index = urllib.request.urlopen(f"{URL}/web/index.html", timeout=20).read().decode()
        result("File Transformation injects the client into index.html", "FranchiseOrganizer/Client/main.js" in index)
        others = [p for p in plugins() if p[0] in ("File Transformation", "Home Screen Sections")]
        result("File Transformation and Home Screen Sections Active (when installed)", all(p[2] == "Active" for p in others), others)
    status = request("POST", ADMIN + "/Reconciliation")
    rep = [f for f in status["Report"]["Franchises"] if f["Id"] == fid]
    result("reconciliation InSync with no writes", rep and rep[0]["Status"] == "InSync" and rep[0]["Writes"] == 0, rep)
    sys.exit(0 if ok else 1)


PRESENTATION_FIELDS = ("ShowInLibrary", "HideOriginals", "Description")
VOLATILE = ("Projection",)


def presentation_of(fid):
    """Presentation settings with the fields every version has; DisplayLibraryIds (0.3.2.0+) is [] (automatic) where the version has none."""
    p = get(f"{ADMIN}/Franchises/{fid}/Presentation")
    out = {k: p.get(k) for k in PRESENTATION_FIELDS}
    out["DisplayLibraryIds"] = sorted(i.replace("-", "").lower() for i in (p.get("DisplayLibraryIds") or []))
    return out


def franchise_states():
    """Everything the plugin holds per franchise, derived from the live server (any number of franchises)."""
    out = {}
    for f in get(ADMIN + "/Franchises")["Items"]:
        detail = get(f"{ADMIN}/Franchises/{f['Id']}")
        out[f["Id"]] = {"document": {k: v for k, v in detail.items() if k not in VOLATILE}, "presentation": presentation_of(f["Id"])}
    return out


def focused_state(franchises):
    """The cheap part of the state, enough for a frontend-only release: every collection (IDs and members), what each user finds (series and movie
    IDs), and per franchise a sample (its first two sources and the first three episodes of a series source): watch state per user and the playback
    media sources. No library-wide item scan (that is the 15-minute step of the full verification)."""
    collections = {b["Id"]: sorted(i["Id"] for i in items(ParentId=b["Id"])) for b in items(IncludeItemTypes="BoxSet", Recursive="true")}
    users = get("/Users")
    visible = {u["Id"]: {"series": sorted(i["Id"] for i in items(userId=u["Id"], IncludeItemTypes="Series", Recursive="true")),
                         "movies": sorted(i["Id"] for i in items(userId=u["Id"], IncludeItemTypes="Movie", Recursive="true"))} for u in users}
    sample, userdata, playback = {}, {u["Id"]: {} for u in users}, {}
    for fid, f in franchises.items():
        ids = [s["ItemId"] for s in f["document"].get("Sources", []) if s.get("ItemId")][:2]
        ids = ids + [e["Id"] for sid in ids for e in items(ParentId=sid, Recursive="true", IncludeItemTypes="Episode", SortBy="ParentIndexNumber,IndexNumber", Limit="3")]
        sample[fid] = ids
        for u in users:
            for i in items(userId=u["Id"], Ids=",".join(ids)):
                data = i.get("UserData") or {}
                userdata[u["Id"]][i["Id"]] = {k: data.get(k) for k in ("Played", "PlaybackPositionTicks", "PlayCount", "LastPlayedDate", "IsFavorite")}
        for i in items(Ids=",".join(ids)):
            if i["Type"] in ("Episode", "Movie"):
                info = get(f"/Items/{i['Id']}/PlaybackInfo?userId={viewer()}")
                playback[i["Id"]] = [(m.get("Id"), m.get("Path"), m.get("Size"), m.get("Container")) for m in info["MediaSources"]]
    return {"collections": collections, "visible": visible, "sample": sample, "userData": userdata, "playback": playback}


def config_baseline(args=()):
    franchises = franchise_states()
    if not franchises:
        raise SystemExit("STOP: no franchise exists; nothing to protect (use baseline/create for the first one)")
    if "--focused" in args:
        state = {"takenAt": time.time(), "plugins": plugins(), "franchises": franchises, "libraries": {f["Name"]: saver_summary(f) for f in libraries()}, **focused_state(franchises)}
        path = save("config-baseline-focused.json", state)
        print(f"focused baseline: franchises {len(franchises)}: " + ", ".join(f"{f['document'].get('Name')} ({len(f['document'].get('Sources', []))})" for f in franchises.values())
              + f"\ncollections {len(state['collections'])}, sampled items {sum(len(v) for v in state['sample'].values())}\nsaved", path)
        return
    ids = sorted({s["ItemId"] for f in franchises.values() for s in f["document"].get("Sources", []) if s.get("ItemId")})
    state = {"takenAt": time.time(), "plugins": plugins(), "franchises": franchises, "seriesIds": ids,
             "libraries": {f["Name"]: saver_summary(f) for f in libraries()}, **snapshot(ids)}
    path = save("config-baseline.json", state)
    print(f"franchises {len(franchises)}: " + ", ".join(f"{f['document'].get('Name')} ({len(f['document'].get('Sources', []))} sources)" for f in franchises.values()))
    print(f"items {len(state['media'])}, users {len(state['userData'])}, collections {len(state['collections'])}\nsaved", path)


def version_tuple(v):
    return tuple(int(x) for x in v.split("."))


def config_verify(args):
    expected = next((a for a in args if not a.startswith("--")), None) or sys.exit("give the expected plugin version, e.g. 0.3.2.0")
    display_set = "--display-set" in args
    focused = "--focused" in args
    base = load("config-baseline-focused.json" if focused else "config-baseline.json")
    ok = True

    def result(name, passed, detail=""):
        nonlocal ok
        ok &= bool(passed)
        print("PASS" if passed else "FAIL", name, "" if passed else detail)

    mine = [p for p in plugins() if p[0] == "Franchise Organizer"]
    result(f"exactly one Franchise Organizer {expected}, Active", mine == [("Franchise Organizer", expected, "Active")], mine)
    now = franchise_states()
    result(f"the same {len(base['franchises'])} franchise(s): " + ", ".join(sorted(f["document"].get("Name") or "?" for f in base["franchises"].values())),
           sorted(now) == sorted(base["franchises"]), (sorted(base["franchises"]), sorted(now)))
    for fid, was in base["franchises"].items():
        name, cur = was["document"].get("Name"), now.get(fid)
        if cur is None:
            continue
        result(f"{name}: franchise document identical (sources, views, overrides, ETag, collection ID)", cur["document"] == was["document"],
               differences("document", was["document"], cur["document"]))
        want, have = dict(was["presentation"]), dict(cur["presentation"])
        if display_set:
            want.pop("DisplayLibraryIds"); have.pop("DisplayLibraryIds")
        result(f"{name}: presentation settings identical (card, hiding, description" + ("" if display_set else ", display libraries") + ")", have == want, (want, have))
        if not was["presentation"]["DisplayLibraryIds"] and not display_set:
            result(f"{name}: automatic placement (no display libraries chosen)", cur["presentation"]["DisplayLibraryIds"] == [], cur["presentation"])
        result(f"{name}: every source still resolves", all(s.get("Status") == "Resolved" for s in (cur["document"].get("Sources") or [])), cur["document"].get("Sources"))
    if focused:
        snap = focused_state(now)
        result("every collection (IDs and members, franchise collections included) identical", snap["collections"] == base["collections"], differences("collection", base["collections"], snap["collections"])[:20])
        found = differences("library listing", base["visible"], {u: v for u, v in snap["visible"].items() if u in base["visible"]})
        result("series and movies each baseline user finds (permissions) are unchanged", not found, found[:20])
        found = differences("sample", base["sample"], snap["sample"])
        result("the sampled items of every franchise are the same", not found, found[:20])
        for user, states in base["userData"].items():
            found = differences("watch state", states, snap["userData"].get(user, {}))
            result(f"sampled watch states and resume positions identical (user {user[:6]})", not found, found[:20])
        found = differences("playback", base["playback"], snap["playback"])
        result("representative playback: original item IDs with the same media sources (path, size, container)", not found and all(snap["playback"].values()), found[:20])
    else:
        snap = snapshot(base["seriesIds"])
        for label in ("media", "playback", "collections", "counts"):
            found = differences(label, base[label], snap[label])
            result(f"{label} identical to the baseline", not found, found[:20])
        # Per user: the users of the baseline must see exactly what they saw; users created since are not a regression.
        found = differences("library listing", base["visible"], {u: v for u, v in snap["visible"].items() if u in base["visible"]})
        result("series, movies and episode count each baseline user finds are unchanged", not found, found[:20])
        for user, states in base["userData"].items():
            found = differences("watch state", states, snap["userData"].get(user, {}))
            result(f"watch states and resume positions identical (user {user[:6]})", not found, found[:20])
    result("saver settings of the existing libraries unchanged", {k: {f["Name"]: saver_summary(f) for f in libraries()}.get(k) for k in base["libraries"]} == base["libraries"])
    if version_tuple(expected) >= (0, 3, 0, 0):
        client = ["main.js", "browser.js", "editor.js", "library.js", "dom.js", "franchise.css"] + (["order.js", "routes.js"] if version_tuple(expected) >= (0, 3, 1, 1) else []) + (["workspace.js"] if version_tuple(expected) >= (0, 4, 0, 0) else []) + (["seasons.js", "episodes.js"] if version_tuple(expected) >= (0, 5, 0, 0) else []) + (["anchors.js", "dnd.js", "draft.js", "orders.js", "picker.js", "prefs.js"] if version_tuple(expected) >= (0, 6, 0, 0) else [])
        served = {}
        for name in client:
            resp = urllib.request.urlopen(f"{URL}/FranchiseOrganizer/Client/{name}", timeout=20)
            served[name] = resp.read().decode("utf-8", "replace")
            result(f"client file {name} is served", resp.status == 200, resp.status)
        # The scripts of a build carry markers of what it changed, so a stale or cached older script is noticed.
        if version_tuple(expected) >= (0, 6, 0, 0):
            for name, marker in (("seasons.js", "hostEntry"), ("episodes.js", "createEpisodeBrowser"), ("browser.js", "refreshNext"), ("browser.js", "prefsClient"), ("dom.js", "formatDay"), ("draft.js", "moveOps"), ("draft.js", "dissolveOps"), ("orders.js", "entryOverrideOp"), ("orders.js", "removalEffects"), ("prefs.js", "IfRev"), ("picker.js", "PAGE"), ("anchors.js", "seasonLabel"), ("dnd.js", "insertIndex"), ("workspace.js", "Staging"), ("library.js", "artworkImage"), ("editor.js", "search_")):
                result(f"served {name} is the 0.6.0.0 script ({marker})", marker in served.get(name, ""))
            css = urllib.request.urlopen(f"{URL}/FranchiseOrganizer/Client/franchise.css", timeout=20).read().decode("utf-8", "replace")
            result("served franchise.css carries the 9.2 editor styles (foOrders) and the 9.3 page styles (foScrollBar)", "foOrders" in css and "foScrollBar" in css)
        elif version_tuple(expected) >= (0, 5, 0, 0):
            for name, marker in (("seasons.js", "hostEntry"), ("seasons.js", "queueFrom"), ("episodes.js", "createEpisodeBrowser"), ("episodes.js", "foRowNote"), ("browser.js", "refreshNext"), ("browser.js", "restoreTop"), ("library.js", "artworkImage"), ("workspace.js", "Staging"), ("editor.js", "search_")):
                result(f"served {name} is the 0.5.0.0 script ({marker})", marker in served.get(name, ""))
            result("served franchise.css carries the 9.3 page styles (foScrollBar)", "foScrollBar" in urllib.request.urlopen(f"{URL}/FranchiseOrganizer/Client/franchise.css", timeout=20).read().decode("utf-8", "replace"))
        elif version_tuple(expected) >= (0, 4, 1, 0):
            for name, marker in (("library.js", "artworkImage"), ("dom.js", "artworkImage"), ("workspace.js", "Staging"), ("workspace.js", "SettingsProblem"), ("browser.js", "artworkImage"), ("editor.js", "search_")):
                result(f"served {name} is the 0.4.1.0 script ({marker})", marker in served.get(name, ""))
        elif version_tuple(expected) >= (0, 4, 0, 0):
            for name, marker in (("library.js", "placementByKey"), ("order.js", "placementByKey"), ("workspace.js", "SettingsProblem"), ("editor.js", "search_")):
                result(f"served {name} is the 0.4.0.0 script ({marker})", marker in served.get(name, ""))
        elif version_tuple(expected) >= (0, 3, 2, 2):
            for name, marker in (("library.js", "requestSortNames"), ("order.js", "sortKeyOf"), ("editor.js", "search_")):
                result(f"served {name} is the 0.3.2.2 script ({marker})", marker in served.get(name, ""))
        elif version_tuple(expected) >= (0, 3, 2, 1):
            for name, marker in (("library.js", "NavigateNextIcon"), ("order.js", "export function placement"), ("editor.js", "search_")):
                result(f"served {name} is the 0.3.2.1 script ({marker})", marker in served.get(name, ""))
            result("served library.js is not the 0.3.2.2 script (rolled back)", "requestSortNames" not in served.get("library.js", ""))
        elif version_tuple(expected) >= (0, 3, 2, 0):
            result("served library.js is the 0.3.2.0 script (rolled back from 0.3.2.1)", "LibraryEntries" in served.get("library.js", "") and "NavigateNextIcon" not in served.get("library.js", ""))
        index = urllib.request.urlopen(f"{URL}/web/index.html", timeout=20).read().decode()
        result("File Transformation injects the client into index.html", "FranchiseOrganizer/Client/main.js" in index)
    status = request("POST", ADMIN + "/Reconciliation")
    reps = {f["Id"]: f for f in status["Report"]["Franchises"]}
    result("reconciliation: every franchise InSync with no writes", all(fid in reps and reps[fid]["Status"] == "InSync" and reps[fid]["Writes"] == 0 for fid in base["franchises"]),
           {k: (v["Status"], v["Writes"]) for k, v in reps.items()})
    sys.exit(0 if ok else 1)


def state():
    """Prints what an upgrade or rollback must keep, as stable JSON: plugin version, franchise, collection ID, presentation settings."""
    fid = load("created.json")["Franchise"]["Id"]
    detail = get(f"{ADMIN}/Franchises/{fid}")
    mine = [p for p in plugins() if p[0] == "Franchise Organizer"]
    out = {"plugin": mine, "franchise": fid, "name": detail.get("Name"), "collection": detail.get("CollectionId"),
           "sources": sorted(x.get("ItemId") or x.get("Id") or "" for x in detail.get("Sources", [])),
           "presentation": get(f"{ADMIN}/Franchises/{fid}/Presentation"), "hiding": get(f"{ADMIN}/Franchises/{fid}/Hiding")}
    print(json.dumps(out, sort_keys=True, indent=1))


def presentation_set(args):
    """Sets presentation settings of the created franchise (a plugin setting; no media or franchise file is touched)."""
    fid = load("created.json")["Franchise"]["Id"]
    request("PUT", f"{ADMIN}/Franchises/{fid}/Presentation", json.loads(args[0]))


def cleanup():
    print(request("POST", ADMIN + "/Cleanup", {"Confirm": True}))


if __name__ == "__main__":
    command, rest = (sys.argv[1] if len(sys.argv) > 1 else ""), sys.argv[2:]
    actions = {"check": check, "export": export, "cleanup": cleanup}
    if command == "verify":
        verify(rest)
    elif command in actions:
        actions[command]()
    elif command == "baseline":
        baseline(rest)
    elif command == "config-baseline":
        config_baseline(rest)
    elif command == "config-verify":
        config_verify(rest)
    elif command == "verify-upgrade":
        verify_upgrade(rest)
    elif command == "create":
        create(rest)
    elif command == "state":
        state()
    elif command == "presentation-set":
        presentation_set(rest)
    else:
        raise SystemExit(__doc__)
