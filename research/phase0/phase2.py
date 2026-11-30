"""Phase 2 acceptance (PoC-1..8, SG-1..5, SG-8) against the isolated test instance only.

Needs a freshly reset instance with synthetic media: see run_phase2.sh. It adds, renames and removes
files under .data/media (synthetic fixtures); it never touches real media.
"""
import concurrent.futures, glob, hashlib, json, os, shutil, subprocess, sys, time, urllib.parse, urllib.request, urllib.error

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("JF", "http://" + subprocess.run([HERE + "/harness.sh", "ip"], check=True, capture_output=True, text=True).stdout.strip() + ":8096")
import jf

DATA = HERE + "/.data"
MEDIA = DATA + "/media"
STORE = DATA + "/config/plugins/configurations/FranchiseOrganizer"
API = "/FranchiseOrganizer"
ADMIN = API + "/Admin/Franchises"
results = []


def check(tag, name, ok, detail=""):
    results.append((tag, name, bool(ok)))
    print("PASS" if ok else "FAIL", tag, name, "" if ok else str(detail)[:600], flush=True)


def req(method, path, token="admin", body=None, headers=None):
    """Returns (status, parsed body, raw text, headers)."""
    tok = {"admin": jf.token(), None: None}.get(token, token)
    hdr = {"Authorization": jf.AUTH + (f', Token="{tok}"' if tok else ""), "Content-Type": "application/json", **(headers or {})}
    r = urllib.request.Request(jf.BASE + path, method=method, headers=hdr, data=None if body is None else json.dumps(body).encode())
    try:
        with urllib.request.urlopen(r, timeout=120) as res:
            raw, code, h = res.read().decode(), res.status, res.headers
    except urllib.error.HTTPError as e:
        raw, code, h = e.read().decode(errors="replace"), e.code, e.headers
    try:
        return code, json.loads(raw) if raw else None, raw, h
    except ValueError:
        return code, None, raw, h


def get(path, token="admin"):
    code, body, raw, _ = req("GET", path, token)
    if code != 200:
        raise SystemExit(f"GET {path} -> {code} {raw[:400]}")
    return body


def n(guid):
    return guid.replace("-", "").lower() if guid else guid


def items(query, token="admin", user=None):
    return get("/Items?Recursive=true&" + query + (f"&userId={user}" if user else ""), token)["Items"]


def series_ids():
    return {s["Name"] + ("" if "/tv/" in s["Path"] else " @tv2"): s["Id"] for s in items("IncludeItemTypes=Series&Fields=Path")}


def members(cid):
    return sorted((i["Type"], i["Id"]) for i in get(f"/Items?ParentId={cid}")["Items"])


def box(cid):
    return get(f"/Items?Ids={cid}&Fields=ProviderIds,Path")["Items"]


def scan():
    jf.call("POST", "/Library/Refresh")
    jf.wait_scan()
    time.sleep(5)


def restart():
    subprocess.run(["docker", "restart", "jf-test"], check=True, capture_output=True)
    jf.wait_up()
    time.sleep(5)


def compose_up(plugin_dir=None):
    env = {**os.environ, "JF_UID": str(os.getuid()), "JF_GID": str(os.getgid())}
    if plugin_dir:
        env["FO_PLUGIN_DIR"] = plugin_dir
    subprocess.run(["docker", "compose", "up", "-d", "--force-recreate"], cwd=HERE, env=env, check=True, capture_output=True)
    jf.BASE = "http://" + subprocess.run([HERE + "/harness.sh", "ip"], check=True, capture_output=True, text=True).stdout.strip() + ":8096"
    jf.wait_up()
    time.sleep(5)


def media_snapshot():
    snap = {}
    for root, dirs, files in os.walk(MEDIA):
        for d in dirs:
            snap[os.path.relpath(os.path.join(root, d), MEDIA) + "/"] = ""
        for f in files:
            p = os.path.join(root, f)
            snap[os.path.relpath(p, MEDIA)] = hashlib.sha256(open(p, "rb").read()).hexdigest()
    return snap


def create(name, ids):
    return req("POST", ADMIN, body={"Name": name, "SeriesIds": ids})


def detail(fid):
    code, body, raw, h = req("GET", f"{ADMIN}/{fid}")
    if code != 200:
        raise SystemExit(f"detail {fid} -> {code} {raw[:400]}")
    return body, h.get("ETag")


def sync(fid):
    code, body, raw, _ = req("POST", f"{ADMIN}/{fid}/Sync")
    return body["Projection"]["Status"] if code == 200 else f"{code} {raw[:200]}"


def keep(d):
    return [{"SourceId": s["SourceId"]} for s in d["Sources"]]


def make_user(name, folders):
    users = get("/Users")
    user = next((u for u in users if u["Name"] == name), None)
    if not user:
        _, user, _, _ = req("POST", "/Users/New", body={"Name": name, "Password": name})
    policy = {**user["Policy"], "EnableAllFolders": False, "EnabledFolders": folders}
    code, _, raw, _ = req("POST", f"/Users/{user['Id']}/Policy", body=policy)
    assert code == 204, raw
    _, auth, _, _ = req("POST", "/Users/AuthenticateByName", None, {"Username": name, "Pw": name})
    return auth["User"]["Id"], auth["AccessToken"]


# ---------------------------------------------------------------- setup
ids = series_ids()
kai, sup, saga1, saga2 = (ids[k] for k in ("Dragon Ball Kai", "Dragon Ball Super", "Saga One", "Saga Two"))
vault, mirror = ids["Vault Show @tv2"], ids["Saga Two Mirror @tv2"]
libraries = {v["Name"]: v["ItemId"] for v in get("/Library/VirtualFolders")}
viewer_id, viewer = make_user("viewer", [libraries["Shows"], libraries["Movies"]])
_, nobody = make_user("nobody", [libraries["Movies"]])
check("env", "viewer cannot see tv2 natively", not items("IncludeItemTypes=Series&SearchTerm=Vault", viewer, viewer_id))

# A user's own collection with the same name as the franchise-to-be.
_, mine, _, _ = req("POST", "/Collections?" + urllib.parse.urlencode({"name": "Dragon Ball"}))
# Creating the first-ever collection starts a scan that can drop a concurrent add (C6): wait, add, verify.
jf.wait_scan()
for _ in range(3):
    req("POST", f"/Collections/{mine['Id']}/Items?ids={saga1}")
    time.sleep(5)
    if members(mine["Id"]):
        break
mine_before = (members(mine["Id"]), box(mine["Id"])[0]["ProviderIds"], box(mine["Id"])[0]["Path"])
check("env", "user collection prepared", mine_before[0] == [("Series", saga1)], mine_before)
media_before = media_snapshot()

# ---------------------------------------------------------------- create and project
code, res, raw, h = create("Dragon Ball", [kai, sup])
check("PoC-1", "create returns 201 with ETag", code == 201 and res["Franchise"]["ETag"], f"{code} {raw}")
fid = res["Franchise"]["Id"]
cid = n(res["Franchise"]["CollectionId"])
check("PoC-5", "projection in sync", res["Projection"]["Status"] == "InSync", res["Projection"])
time.sleep(5)
check("PoC-5", "BoxSet contains exactly the two series", members(cid) == sorted([("Series", kai), ("Series", sup)]), members(cid))
listed = [b["Id"] for b in items("IncludeItemTypes=BoxSet")]
check("PoC-5", "BoxSet appears among collections", cid in listed, listed)
b = box(cid)[0]
check("PoC-5", "BoxSet carries the franchise name", b["Name"] == "Dragon Ball", b["Name"])
check("SG-4", "marker on BoxSet", b["ProviderIds"].get("FranchiseOrganizer") == n(fid), b["ProviderIds"])
check("SG-4", "same-named user collection is a different item and unchanged",
      cid != mine["Id"] and (members(mine["Id"]), box(mine["Id"])[0]["ProviderIds"], box(mine["Id"])[0]["Path"]) == mine_before,
      (cid, mine["Id"], members(mine["Id"]), box(mine["Id"])))
check("PoC-1", "stored as one JSON file", os.path.exists(f"{STORE}/franchises/{n(fid)}.json"))
sync(fid), sync(fid)
check("SG-8", "repeated sync keeps exactly one marked BoxSet",
      [x["Id"] for x in items("IncludeItemTypes=BoxSet&Fields=ProviderIds") if x["ProviderIds"].get("FranchiseOrganizer") == n(fid)] == [cid])

# ---------------------------------------------------------------- browse
src = get(f"{API}/Franchises/{fid}/Sources")
check("PoC-2", "both series listed in order", [s["Item"]["Id"] for s in src["Items"]] == [kai, sup] and src["TotalRecordCount"] == 2, src)
total = 0
for entry, series in zip(src["Items"], (kai, sup)):
    base = f"{API}/Franchises/{fid}/Sources/{entry['SourceId']}/Seasons"
    seasons = get(base + "?limit=200")["Items"]
    native = get(f"/Shows/{series}/Seasons")["Items"]
    check("PoC-2", f"seasons match native ({entry['Item']['Name']})",
          [(s["Id"], s["Name"]) for s in seasons] == [(s["Id"], s["Name"]) for s in native],
          ([s["Name"] for s in seasons], [s["Name"] for s in native]))
    for season in seasons:
        paged, start = [], 0
        while True:
            page = get(f"{base}/{season['Id']}/Episodes?startIndex={start}&limit=20")
            paged += page["Items"]
            start += 20
            if start >= page["TotalRecordCount"]:
                break
        native = get(f"/Shows/{series}/Episodes?seasonId={season['Id']}&Fields=Overview&isMissing=false")["Items"]
        same = [e["Id"] for e in paged] == [e["Id"] for e in native] and len(paged) == page["TotalRecordCount"]
        meta = all(a.get(k) == b_.get(k) for a, b_ in zip(paged, native) for k in ("Name", "Overview", "PremiereDate", "IndexNumber", "ParentIndexNumber", "ImageTags"))
        if not (same and meta):
            check("PoC-2", f"episodes of {entry['Item']['Name']} {season['Name']}", False, (same, meta, len(paged), len(native)))
        total += len(paged)
check("PoC-2", "all episodes paged, equal to native ids and metadata", total == 290 and all(r[2] for r in results if r[0] == "PoC-2"), total)
bad = [req("GET", f"{API}/Franchises?{q}")[0] for q in ("limit=0", "limit=201", "startIndex=-1")]
check("S-2", "unbounded paging rejected", bad == [400, 400, 400], bad)
e = get(f"{API}/Franchises/{fid}/Sources/{src['Items'][0]['SourceId']}/Seasons")["Items"][0]
code = req("GET", f"{API}/Franchises/{fid}/Sources/{src['Items'][1]['SourceId']}/Seasons/{e['Id']}/Episodes")[0]
check("SG-3", "season of another series is not found", code == 404, code)

# ---------------------------------------------------------------- playback state
first_season = get(f"/Shows/{kai}/Seasons")["Items"][0]["Id"]
eps = get(f"/Shows/{kai}/Episodes?seasonId={first_season}")["Items"]
req("POST", f"/UserPlayedItems/{eps[0]['Id']}")
code, _, raw, _ = req("POST", f"/UserItems/{eps[1]['Id']}/UserData", body={"PlaybackPositionTicks": 10_000_000})
next_before = [x["Id"] for x in get(f"/Shows/NextUp?seriesId={kai}")["Items"]]
via_plugin = get(f"{API}/Franchises/{fid}/Sources/{src['Items'][0]['SourceId']}/Seasons/{first_season}/Episodes")["Items"]
check("PoC-4", "plugin returns original IDs with identical user data",
      [(x["Id"], x["UserData"]["Played"], x["UserData"]["PlaybackPositionTicks"]) for x in via_plugin[:2]]
      == [(eps[0]["Id"], True, 0), (eps[1]["Id"], False, 10_000_000)], (code, raw, via_plugin[:2]))
check("PoC-4", "Next Up unaffected and uses original item", next_before and next_before == [x["Id"] for x in get(f"/Shows/NextUp?seriesId={kai}")["Items"]], next_before)

# ---------------------------------------------------------------- access control
_, res, _, _ = create("Vault", [vault])
secret = res["Franchise"]["Id"]
_, res, _, _ = create("Mixed", [saga1, vault])
mixed = res["Franchise"]["Id"]
zero = "0" * 32
routes = [("GET", API + "/Health"), ("GET", API + "/Franchises"), ("GET", f"{API}/Franchises/{fid}"), ("GET", f"{API}/Franchises/{fid}/Sources"),
          ("GET", f"{API}/Franchises/{fid}/Sources/{zero}/Seasons"), ("GET", f"{API}/Franchises/{fid}/Sources/{zero}/Seasons/{zero}/Episodes"),
          ("GET", ADMIN), ("GET", f"{ADMIN}/{fid}"), ("POST", ADMIN), ("PUT", f"{ADMIN}/{fid}"), ("DELETE", f"{ADMIN}/{fid}"), ("POST", f"{ADMIN}/{fid}/Sync")]
anon = [(m, p, c) for m, p in routes for c in [req(m, p, None, body={} if m != "GET" else None)[0]] if c != 401]
check("SG-3", "every route rejects anonymous calls", not anon, anon)
forbidden = [(m, p, c) for m, p in routes if "/Admin/" in p for c in [req(m, p, viewer, body={"Name": "x", "SeriesIds": [kai]} if m != "GET" else None)[0]] if c != 403]
check("SG-3", "non-admin is refused every admin route", not forbidden, forbidden)
_, listing, raw, _ = req("GET", API + "/Franchises", viewer)
check("SG-3", "list hides franchise with nothing visible", sorted(f["Name"] for f in listing["Items"]) == ["Dragon Ball", "Mixed"] and listing["TotalRecordCount"] == 2, raw)
a = req("GET", f"{API}/Franchises/{secret}", viewer)
b_ = req("GET", f"{API}/Franchises/{zero}", viewer)
check("SG-3", "hidden franchise looks absent", a[0] == b_[0] == 404 and a[1].get("detail") == b_[1].get("detail"), (a[:3], b_[:3]))
_, vsrc, raw, _ = req("GET", f"{API}/Franchises/{mixed}/Sources", viewer)
check("SG-3", "mixed franchise exposes only the visible source",
      vsrc["TotalRecordCount"] == 1 and vsrc["Items"][0]["Item"]["Id"] == saga1 and vault not in raw and "Vault" not in raw, raw)
hidden_source = detail(mixed)[0]["Sources"][1]["SourceId"]
code, _, raw, _ = req("GET", f"{API}/Franchises/{mixed}/Sources/{hidden_source}/Seasons", viewer)
check("SG-3", "hidden source's seasons are not found", code == 404 and "Vault" not in raw, (code, raw))
vault_season = get(f"/Shows/{vault}/Seasons")["Items"][0]["Id"]
visible_source = vsrc["Items"][0]["SourceId"]
code, _, raw, _ = req("GET", f"{API}/Franchises/{mixed}/Sources/{visible_source}/Seasons/{vault_season}/Episodes", viewer)
check("SG-3", "hidden season through a visible source is not found", code == 404, (code, raw))
_, none, _, _ = req("GET", API + "/Franchises", nobody)
check("SG-3", "user without TV access sees no franchise", none["TotalRecordCount"] == 0, none)
code = req("POST", "/Auth/Keys?app=phase2")[0]
key = get("/Auth/Keys")["Items"][0]["AccessToken"]
codes = (req("GET", ADMIN, key)[0], req("GET", API + "/Franchises", key)[0])
check("SG-3", "API key may administer but not browse", codes == (200, 403), codes)

# ---------------------------------------------------------------- concurrency
d, etag = detail(mixed)
body = {"Name": "Mixed", "Sources": keep(d)}
codes = (req("PUT", f"{ADMIN}/{mixed}", body=body)[0], req("PUT", f"{ADMIN}/{mixed}", body=body, headers={"If-Match": '"r1-0"'})[0],
         req("DELETE", f"{ADMIN}/{mixed}")[0], req("DELETE", f"{ADMIN}/{mixed}", headers={"If-Match": '"r1-0"'})[0])
check("SG-5", "missing If-Match 428, stale 412", codes == (428, 412, 428, 412), codes)
with concurrent.futures.ThreadPoolExecutor(8) as pool:
    codes = sorted(pool.map(lambda i: req("PUT", f"{ADMIN}/{mixed}", body={**body, "Name": f"Mixed {i}"}, headers={"If-Match": etag})[0], range(8)))
check("SG-5", "parallel writers produce exactly one success", codes == [200] + [412] * 7, codes)
time.sleep(5)
d, etag = detail(mixed)
check("SG-5", "winner's name reached its collection", box(d["CollectionId"])[0]["Name"] == d["Name"], (d["Name"], box(d["CollectionId"])))
code, res, raw, _ = req("PUT", f"{ADMIN}/{mixed}", body={"Name": d["Name"], "Sources": [keep(d)[0]]}, headers={"If-Match": etag})
time.sleep(3)
check("PoC-5", "removing a source updates the collection", code == 200 and members(d["CollectionId"]) == [("Series", saga1)], (code, raw))

# ---------------------------------------------------------------- marker persistence (D-013)
expected = members(cid)
xml = glob.glob(f"{DATA}/config/data/collections/*{n(fid)}*/collection.xml")
check("D-013", "collection.xml stores the marker", xml and f"<FranchiseOrganizerId>{n(fid)}</FranchiseOrganizerId>" in open(xml[0]).read(), xml)


def intact(label):
    b = box(cid)
    check("D-013", f"marker, name and members survive {label}",
          b and b[0]["ProviderIds"].get("FranchiseOrganizer") == n(fid) and b[0]["Name"] == "Dragon Ball" and members(cid) == expected and sync(fid) == "InSync",
          (b, members(cid)))


scan(); intact("a library scan")
req("POST", f"/Items/{cid}/Refresh?metadataRefreshMode=FullRefresh&imageRefreshMode=FullRefresh&replaceAllMetadata=true")
time.sleep(20); intact("a replace-all metadata refresh")
before = {f: detail(f)[1] for f in (fid, secret, mixed)}
restart(); intact("a server restart")
check("PoC-1", "franchises survive a restart unchanged", {f: detail(f)[1] for f in before} == before)

# ---------------------------------------------------------------- ownership tampering
item = get(f"/Items/{cid}?userId={get('/Users/Me')['Id']}")
code, _, raw, _ = req("POST", f"/Items/{cid}", body={**item, "ProviderIds": {}})
time.sleep(5)
req("POST", f"/Collections/{cid}/Items?ids={saga1}")
time.sleep(3)
tampered = members(cid)
check("SG-4", "marker removed through the item API", code == 204 and "FranchiseOrganizer" not in box(cid)[0]["ProviderIds"], (code, raw, box(cid)))
d, etag = detail(fid)
status = sync(fid)
code = req("DELETE", f"{ADMIN}/{fid}?deleteCollection=true", headers={"If-Match": etag})[0]
check("SG-4", "unmarked collection is not synced or deleted",
      status == "Conflict" and code == 409 and members(cid) == tampered and box(cid) and detail(fid), (status, code, members(cid)))
req("POST", f"/Items/{cid}", body={**item, "ProviderIds": {"FranchiseOrganizer": n(fid)}})
time.sleep(5)
status = sync(fid)
time.sleep(3)
check("SG-4", "restoring the marker lets sync remove the foreign member", status == "InSync" and members(cid) == expected, (status, members(cid)))

# ---------------------------------------------------------------- corruption
good = detail(fid)[1]
open(f"{STORE}/franchises/{n(fid)}.json", "w").write("{ corrupt")
restart()
names = sorted(f["Name"] for f in get(ADMIN)["Items"])
check("PoC-8", "corrupt file restored, others still load", len(names) == 3 and detail(fid)[1] == good, names)
check("PoC-8", "corrupt copy quarantined", len(glob.glob(f"{STORE}/quarantine/{n(fid)}.*.json")) == 1)
log = subprocess.run(["docker", "logs", "jf-test"], capture_output=True, text=True).stdout
check("PoC-8", "corruption logged", "is corrupt" in log and "restored from backup" in log)

check("PoC-6", "media listing and checksums identical after all operations so far", media_snapshot() == media_before)

# ---------------------------------------------------------------- new media appears
season_dir = f"{MEDIA}/tv/Saga One/Season 01"
shutil.copy(f"{MEDIA}/.clip.mkv", f"{season_dir}/Saga One - S01E006.mkv")
open(f"{season_dir}/Saga One - S01E006.nfo", "w").write('<?xml version="1.0"?>\n<episodedetails><title>New Episode</title><season>1</season><episode>6</episode><tag>blockme</tag></episodedetails>\n')
mixed_etag = detail(mixed)[1]
scan()
s1 = detail(mixed)[0]["Sources"][0]["SourceId"]
season = get(f"{API}/Franchises/{mixed}/Sources/{s1}/Seasons")["Items"][0]["Id"]
names = [x["Name"] for x in get(f"{API}/Franchises/{mixed}/Sources/{s1}/Seasons/{season}/Episodes")["Items"]]
check("PoC-2", "added episode appears with no configuration change", "New Episode" in names and detail(mixed)[1] == mixed_etag, names)

# A per-item restriction inside a visible series.
policy = next(u for u in get("/Users") if u["Id"] == viewer_id)["Policy"]
req("POST", f"/Users/{viewer_id}/Policy", body={**policy, "BlockedTags": ["blockme"]})
path = f"{API}/Franchises/{mixed}/Sources/{s1}/Seasons/{season}/Episodes"
_, restricted, raw, _ = req("GET", path, viewer)
series1 = detail(mixed)[0]["Sources"][0]["ItemId"]
native = get(f"/Shows/{series1}/Episodes?seasonId={season}&userId={viewer_id}&isMissing=false", viewer)["Items"]
check("SG-3", "blocked-tag episode is hidden exactly as natively",
      "New Episode" not in raw and restricted["TotalRecordCount"] == 5 and [x["Id"] for x in restricted["Items"]] == [x["Id"] for x in native],
      (raw[:300], len(native)))

# ---------------------------------------------------------------- references: duplicates and renames
_, res, _, _ = create("Saga", [saga1, saga2])
saga = res["Franchise"]["Id"]
saga_cid = n(res["Franchise"]["CollectionId"])
check("SG-1", "verified cached ID resolves despite a duplicate", res["Projection"]["Status"] == "InSync" and n(res["Franchise"]["Sources"][1]["ItemId"]) == saga2, res)
os.rename(f"{MEDIA}/tv/Saga Two", f"{MEDIA}/tv/Saga Two Renamed")
scan()
d = detail(saga)[0]
s = d["Sources"][1]
check("SG-2", "renamed series with a duplicate is Ambiguous with both candidates", s["Status"] == "Ambiguous" and s.get("ItemId") is None and len(s["Candidates"]) == 2, s)
status = sync(saga)
check("SG-2", "sync selects nothing", status == "Partial" and mirror not in [m[1] for m in members(saga_cid)], (status, members(saga_cid)))
view = get(f"{API}/Franchises/{saga}/Sources")
check("SG-2", "ambiguous source hidden from browsing", [x["Item"]["Id"] for x in view["Items"]] == [saga1], view)
shutil.rmtree(f"{MEDIA}/tv2/Saga Two Mirror")
scan()
new_id = series_ids()["Saga Two"]
s = detail(saga)[0]["Sources"][1]
check("SG-1", "renamed series resolves through provider IDs", new_id != saga2 and s["Status"] == "Resolved" and n(s["ItemId"]) == new_id, (new_id, s))
status = sync(saga)
time.sleep(3)
check("SG-1", "sync restores BoxSet membership under the new ID", status == "InSync" and members(saga_cid) == sorted([("Series", saga1), ("Series", new_id)]), (status, members(saga_cid)))
shutil.rmtree(f"{MEDIA}/tv/Saga Two Renamed")
scan()
s = detail(saga)[0]["Sources"][1]
status = sync(saga)
check("SG-1", "deleted series is Missing and its reference is kept", s["Status"] == "Missing" and s["Reference"]["ProviderIds"]["Tvdb"] == "900002" and status == "Partial", (s, status))

# ---------------------------------------------------------------- removal and cleanup
media_before = media_snapshot()
episodes_before = sorted(x["Id"] for x in items("IncludeItemTypes=Episode"))
os.makedirs(DATA + "/noplugin", exist_ok=True)
compose_up(DATA + "/noplugin")
code = req("GET", API + "/Health")[0]
plugins = [p["Name"] for p in get("/Plugins")]
check("PoC-7", "plugin removed", code == 404 and "Franchise Organizer" not in plugins, (code, plugins))
scan()
log = subprocess.run(["docker", "logs", "jf-test"], capture_output=True, text=True).stdout
unknown = [l for l in log.splitlines() if "unknown" in l.lower() and "type" in l.lower()]
check("PoC-7", "library intact, no unknown-type warnings", sorted(x["Id"] for x in items("IncludeItemTypes=Episode")) == episodes_before and not unknown, unknown)
check("PoC-7", "BoxSet remains as an ordinary collection", members(cid) == expected, members(cid))
compose_up()
intact("plugin removal and reinstall")
for f in (fid, secret, mixed, saga):
    code, _, raw, _ = req("DELETE", f"{ADMIN}/{f}?deleteCollection=true", headers={"If-Match": detail(f)[1]})
    check("PoC-7", "cleanup deletes franchise and its collection", code == 204, (code, raw))
time.sleep(5)
left = [(x["Id"], x["Name"]) for x in items("IncludeItemTypes=BoxSet")]
check("PoC-7", "only the user's own collection remains, unchanged", [x[0] for x in left] == [mine["Id"]] and members(mine["Id"]) == mine_before[0], left)
check("PoC-7", "cleanup removed no media item", sorted(x["Id"] for x in items("IncludeItemTypes=Episode")) == episodes_before)
check("PoC-6", "media identical across removal and cleanup", media_snapshot() == media_before)

failed = [r for r in results if not r[2]]
print(f"\n{len(results) - len(failed)} passed, {len(failed)} failed")
sys.exit(1 if failed else 0)
