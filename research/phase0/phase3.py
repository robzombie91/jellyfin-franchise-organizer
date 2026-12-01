"""Phase 3 acceptance: reconciliation, recovery, backup and cleanup, in the isolated test instance only.

Needs a freshly reset instance with the fixtures made by run_phase3.sh. Everything it renames or deletes
is synthetic media under .data/media.
"""
import concurrent.futures, glob, hashlib, json, os, shutil, subprocess, sys, threading, time, urllib.parse

from testlib import (ADMIN, API, DATA, HERE, MEDIA, STORE, box, check, compose_up, create, detail, get, items, jf, keep,
                     make_user, media_snapshot, members, n, req, restart, results, scan, series_ids, sync)

MAINT = API + "/Admin"
PLUGIN = "c0f4c2a75d0e4a539a631f6b7a9d2e48"
COLLECTIONS = DATA + "/config/data/collections"


def status():
    return get(MAINT + "/Reconciliation")


def reconcile():
    code, body, raw, _ = req("POST", MAINT + "/Reconciliation")
    if code != 200:
        raise SystemExit(f"reconcile -> {code} {raw[:400]}")
    return body


def state(fid, report=None):
    report = report or status()
    return next(f for f in report["Report"]["Franchises"] if n(f["Id"]) == n(fid))


def reasons(fid):
    return [u["Reason"] for u in state(fid)["Unresolved"]]


def wait_for(predicate, timeout=60):
    end = time.time() + timeout
    while True:
        try:
            value = predicate()
        except Exception as e:  # server restarting or item briefly absent
            value = False
            last = e
        if value or time.time() > end:
            return value
        time.sleep(1)


def settle():
    """Waits until no scan runs and delayed verification has had time to finish."""
    jf.wait_scan()
    time.sleep(8)


def sid(name):
    return series_ids().get(name)


def cid_of(fid):
    return n(detail(fid)[0].get("CollectionId"))


def series_members(*names):
    ids = series_ids()
    return sorted(("Series", ids[x]) for x in names)


def has(fid, *names):
    return wait_for(lambda: members(cid_of(fid)) == series_members(*names), 30)


def marked():
    out = {}
    for b in items("IncludeItemTypes=BoxSet&Fields=ProviderIds"):
        if "FranchiseOrganizer" in b["ProviderIds"]:
            out.setdefault(b["ProviderIds"]["FranchiseOrganizer"], []).append(b["Id"])
    return out


def franchise_file(fid):
    return f"{STORE}/franchises/{n(fid)}.json"


def read(path):
    with open(path, "rb") as f:
        return f.read()


def new(name, *series):
    code, res, raw, _ = create(name, [sid(s) for s in series])
    if code != 201:
        raise SystemExit(f"create {name} -> {code} {raw[:400]}")
    return res["Franchise"]["Id"]


def listing(fid, token="admin"):
    """{series name: [episode items]} as served by the plugin."""
    out = {}
    code, sources, raw, _ = req("GET", f"{API}/Franchises/{fid}/Sources", token)
    if code != 200:
        return code
    for s in sources["Items"]:
        base = f"{API}/Franchises/{fid}/Sources/{s['SourceId']}/Seasons"
        eps = []
        for season in get(base, token)["Items"]:
            eps += get(f"{base}/{season['Id']}/Episodes?limit=200", token)["Items"]
        out[s["Item"]["Name"]] = eps
    return out


def play(item_id):
    req("POST", f"/UserPlayedItems/{item_id}")


def nth_source(fid, index):
    return detail(fid)[0]["Sources"][index]


def approve(fid, index, item_id, etag=None):
    """Explicit approval of a replacement: a version-checked edit that re-points one source."""
    d, current = detail(fid)
    sources = keep(d)
    sources[index] = {"SourceId": d["Sources"][index]["SourceId"], "ItemId": item_id}
    return req("PUT", f"{ADMIN}/{fid}", body={"Name": d["Name"], "Sources": sources}, headers={"If-Match": etag or current})[0]


def offered(fid, item_id):
    """The second source awaits approval of exactly this item, which is neither used nor projected."""
    s = nth_source(fid, 1)
    reconcile()
    return (reasons(fid) == ["ReplacementCandidate"] and s.get("ItemId") is None and [n(c["ItemId"]) for c in s["Candidates"]] == [item_id]
            and item_id not in [m[1] for m in members(cid_of(fid))])


def log_text():
    return "".join(open(p, errors="replace").read() for p in sorted(glob.glob(DATA + "/config/log/*.log")))


# ---------------------------------------------------------------- setup
code = req("POST", f"/Plugins/{PLUGIN}/Configuration", body={"ReconcileDelaySeconds": 3})[0]
check("env", "short reconcile delay configured", code == 204, code)
tasks = [t for t in get("/ScheduledTasks") if t.get("Key") == "FranchiseOrganizerReconcile"]
check("startup", "scheduled task registered with a startup trigger", tasks and "StartupTrigger" in [t["Type"] for t in tasks[0]["Triggers"]], tasks)
_, mine, _, _ = req("POST", "/Collections?" + urllib.parse.urlencode({"name": "Saga"}))
jf.wait_scan()
for _ in range(3):
    req("POST", f"/Collections/{mine['Id']}/Items?ids={sid('Rated Show')}")
    time.sleep(5)
    if members(mine["Id"]):
        break
mine_before = (members(mine["Id"]), box(mine["Id"])[0]["ProviderIds"])

saga = new("Saga", "Saga One", "Saga Two")
drive = new("Drive", "Drive Show @ext", "Saga One")
noids = new("No Ids", "No Ids Show", "Saga One")
settle()
check("env", "planned collection ID matched the real one (two writes: create, record)", detail(saga)[0]["Revision"] == 2, detail(saga)[0])
check("env", "three franchises in sync", all(f["Status"] == "InSync" for f in reconcile()["Report"]["Franchises"]), status())


def snapshot_writes():
    files = glob.glob(COLLECTIONS + "/*/collection.xml") + glob.glob(STORE + "/franchises/*.json") + glob.glob(STORE + "/backups/*/*.json")
    return {p: (os.stat(p).st_mtime_ns, hashlib.sha256(read(p)).hexdigest()) for p in files}


# ---------------------------------------------------------------- idempotence
before = snapshot_writes()
saved = {b["Id"]: b.get("DateLastSaved") for b in items("IncludeItemTypes=BoxSet&Fields=DateLastSaved")}
reports = [reconcile() for _ in range(5)]
check("idempotent", "five runs attempt no collection write", all(f["Writes"] == 0 and f["Status"] == "InSync" for r in reports for f in r["Report"]["Franchises"]), reports[-1])
check("idempotent", "franchise files, backups and collection files untouched", snapshot_writes() == before)
check("idempotent", "collections not saved again", {b["Id"]: b.get("DateLastSaved") for b in items("IncludeItemTypes=BoxSet&Fields=DateLastSaved")} == saved)

# ---------------------------------------------------------------- startup
req("DELETE", f"/Collections/{cid_of(saga)}/Items?ids={sid('Saga Two')}")
time.sleep(3)
check("startup", "membership removed by hand", members(cid_of(saga)) == series_members("Saga One"))
restart()
check("startup", "server start restores managed membership without any request", has(saga, "Saga One", "Saga Two"), members(cid_of(saga)))

# ---------------------------------------------------------------- scan completion without item events
req("DELETE", f"/Collections/{cid_of(saga)}/Items?ids={sid('Saga One')}")
time.sleep(8)
check("scan", "no spontaneous repair before a trigger", members(cid_of(saga)) == series_members("Saga Two"), members(cid_of(saga)))
scan()
check("scan", "a completed library scan repairs the collection", has(saga, "Saga One", "Saga Two"), members(cid_of(saga)))

# ---------------------------------------------------------------- events
old = cid_of(saga)
code = req("DELETE", f"/Items/{old}")[0]
check("events", "deleted managed collection is recreated automatically",
      code == 204 and wait_for(lambda: box(old) and members(old) == series_members("Saga One", "Saga Two"), 45), (code, marked()))
settle()
check("events", "exactly one marked collection per franchise", sorted(len(v) for v in marked().values()) == [1, 1, 1], marked())

# ---------------------------------------------------------------- new episodes and seasons
etag = detail(saga)[1]
one = f"{MEDIA}/tv/Saga One"
for season, episode in ((2, 6), (3, 1)):
    d = f"{one}/Season {season:02}"
    os.makedirs(d, exist_ok=True)
    base = f"{d}/Saga One - S{season:02}E{episode:03}"
    shutil.copy(f"{MEDIA}/.clip.mkv", base + ".mkv")
    open(base + ".nfo", "w").write(f'<?xml version="1.0"?>\n<episodedetails><title>Added S{season}E{episode}</title><season>{season}</season><episode>{episode}</episode></episodedetails>\n')
scan()
names = [e["Name"] for e in listing(saga)["Saga One"]]
check("new media", "added episode and added season are listed", "Added S2E6" in names and "Added S3E1" in names, names)
check("new media", "no configuration change or collection write", detail(saga)[1] == etag and state(saga, reconcile())["Writes"] == 0)

# ---------------------------------------------------------------- R-1 renamed episode file
target = listing(saga)["Saga One"][0]
play(target["Id"])
stem = f"{one}/Season 01/Saga One - S01E001"
for ext in (".mkv", ".nfo"):
    os.rename(stem + ext, stem + " renamed" + ext)
scan()
renamed = next(e for e in listing(saga)["Saga One"] if e["Name"] == target["Name"])
check("R-1", "renamed episode has a new ID and keeps watched state", renamed["Id"] != target["Id"] and renamed["UserData"]["Played"], (target["Id"], renamed["Id"], renamed["UserData"]))
check("R-1", "collection and franchise unaffected", has(saga, "Saga One", "Saga Two") and detail(saga)[1] == etag)

# ---------------------------------------------------------------- R-2 deleted and restored episode and series
away = DATA + "/away"
os.makedirs(away, exist_ok=True)
stem = f"{one}/Season 01/Saga One - S01E002"
victim = next(e for e in listing(saga)["Saga One"] if e["IndexNumber"] == 2 and e["ParentIndexNumber"] == 1)
play(victim["Id"])
for ext in (".mkv", ".nfo"):
    shutil.move(stem + ext, away)
scan()
check("R-2", "deleted episode is no longer listed", victim["Id"] not in [e["Id"] for e in listing(saga)["Saga One"]])
for ext in (".mkv", ".nfo"):
    shutil.move(f"{away}/Saga One - S01E002{ext}", stem + ext)
scan()
back = next(e for e in listing(saga)["Saga One"] if e["Id"] == victim["Id"])
check("R-2", "restored episode returns with its watched state", back["UserData"]["Played"], back["UserData"])

stored = read(franchise_file(saga))
shutil.move(f"{MEDIA}/tv/Saga Two", away)
scan()
s = state(saga)
check("R-2", "removed series reported Missing", s["Status"] == "Partial" and reasons(saga) == ["Missing"], s)
check("R-2", "reference kept and hidden from browsing", read(franchise_file(saga)) == stored and list(listing(saga)) == ["Saga One"])
check("R-2", "the other member is preserved", has(saga, "Saga One"), members(cid_of(saga)))
first_seen = s["Unresolved"][0]["Since"]
restart()
check("R-2", "unresolved-since survives a restart", wait_for(lambda: state(saga, reconcile())["Unresolved"][0]["Since"] == first_seen), status())
shutil.move(f"{away}/Saga Two", f"{MEDIA}/tv/Saga Two")
scan()
check("R-2", "restored series rejoins automatically", has(saga, "Saga One", "Saga Two") and wait_for(lambda: state(saga)["Status"] == "InSync"), status())

# ---------------------------------------------------------------- renamed and relocated series
two = sid("Saga Two")
episode = listing(saga)["Saga Two"][0]
play(episode["Id"])
os.rename(f"{MEDIA}/tv/Saga Two", f"{MEDIA}/tv/Saga Two Moved")
scan()
two_new = sid("Saga Two")
check("rename", "renamed series directory is offered for approval, not substituted", two_new != two and offered(saga, two_new), (two, two_new, status(), members(cid_of(saga))))
check("rename", "reference kept and healthy member preserved", read(franchise_file(saga)) == stored and has(saga, "Saga One") and list(listing(saga)) == ["Saga One"])
os.rename(f"{MEDIA}/tv/Saga Two Moved", f"{MEDIA}/tv/Saga Two")
scan()
check("rename", "the returning original recovers without approval", sid("Saga Two") == two and has(saga, "Saga One", "Saga Two") and read(franchise_file(saga)) == stored, status())
os.rename(f"{MEDIA}/tv/Saga Two", f"{MEDIA}/ext/Saga Two Relocated")
scan()
two_ext = sid("Saga Two @ext")
check("relocate", "series moved to another library is offered for approval", offered(saga, two_ext), (two_ext, status()))
code = approve(saga, 1, two_ext, etag='"r1-0"')
check("approve", "stale approval is refused", code == 412 and read(franchise_file(saga)) == stored, code)
code = approve(saga, 1, two_ext)
check("approve", "approval projects the replacement",
      code == 200 and wait_for(lambda: members(cid_of(saga)) == sorted([("Series", sid("Saga One")), ("Series", two_ext)]), 30) and reconcile() and state(saga)["Status"] == "InSync", (code, status()))
check("approve", "watched state follows the media", next(e for e in listing(saga)["Saga Two"] if e["Name"] == episode["Name"])["UserData"]["Played"])
os.rename(f"{MEDIA}/ext/Saga Two Relocated", f"{MEDIA}/tv/Saga Two")
scan()
check("approve", "moving away from an approved path needs approval again", offered(saga, two), status())
code = approve(saga, 1, two)
check("approve", "approved back to the original", code == 200 and has(saga, "Saga One", "Saga Two"), code)

# ---------------------------------------------------------------- SG-9 an independent copy (D-028)
shutil.copytree(f"{MEDIA}/tv/Saga Two", f"{MEDIA}/tv2/Saga Two Independent")
scan()
independent = sid("Saga Two Independent @tv2") or sid("Saga Two @tv2")
check("SG-9", "copy exists beside the selected original", independent and has(saga, "Saga One", "Saga Two"), series_ids())
stored = read(franchise_file(saga))
shutil.move(f"{MEDIA}/tv/Saga Two", f"{away}/Saga Two")
scan()
check("SG-9", "losing the original does not substitute the copy", offered(saga, independent), (status(), members(cid_of(saga))))
for _ in range(3):
    reconcile()
restart(); scan()
check("SG-9", "still not substituted after repeated runs, restart and scan", offered(saga, independent), (status(), members(cid_of(saga))))
check("SG-9", "reference retained and copy not browsable", read(franchise_file(saga)) == stored and list(listing(saga)) == ["Saga One"])
shutil.move(f"{away}/Saga Two", f"{MEDIA}/tv/Saga Two")
scan()
check("SG-9", "original returns and recovers automatically", has(saga, "Saga One", "Saga Two") and read(franchise_file(saga)) == stored and wait_for(lambda: state(saga)["Status"] == "InSync"), status())
shutil.move(f"{MEDIA}/tv/Saga Two", f"{away}/Saga Two")
scan()
code = approve(saga, 1, independent)
shutil.move(f"{away}/Saga Two", f"{MEDIA}/tv/Saga Two")
scan(); reconcile()
check("SG-9", "an approved copy stays selected when the old original returns",
      code == 200 and wait_for(lambda: members(cid_of(saga)) == sorted([("Series", sid("Saga One")), ("Series", independent)]), 30), (code, members(cid_of(saga)), status()))
code = approve(saga, 1, sid("Saga Two"))
shutil.rmtree(f"{MEDIA}/tv2/Saga Two Independent")
scan()
check("SG-9", "original approved again", code == 200 and has(saga, "Saga One", "Saga Two"), code)
stored = read(franchise_file(saga))

# ---------------------------------------------------------------- R-3 re-encoded files
one_id = sid("Saga One")
count = len(listing(saga)["Saga One"])
for i, path in enumerate(sorted(glob.glob(f"{one}/Season */*.mkv"))):
    stem = path[:-4]
    os.remove(path)
    shutil.copy(f"{MEDIA}/.clip.mp4", stem + " [re-encode].mp4")
    os.rename(stem + ".nfo", stem + " [re-encode].nfo")
scan()
eps = listing(saga)["Saga One"]
check("R-3", "replaced files are listed under the same series", sid("Saga One") == one_id and len(eps) == count and all(e["Id"] for e in eps), (count, len(eps)))
check("R-3", "franchise stays in sync", wait_for(lambda: state(saga)["Status"] == "InSync") and has(saga, "Saga One", "Saga Two"))

# ---------------------------------------------------------------- R-4 replace-all metadata refresh
files = {f: read(franchise_file(f)) for f in (saga, drive, noids)}
for i in (sid("Saga One"), sid("Saga Two"), cid_of(saga)):
    req("POST", f"/Items/{i}/Refresh?Recursive=true&metadataRefreshMode=FullRefresh&imageRefreshMode=FullRefresh&replaceAllMetadata=true")
time.sleep(25)
reconcile()
check("R-4", "franchise data unchanged by a replace-all refresh", {f: read(franchise_file(f)) for f in files} == files and state(saga)["Status"] == "InSync", status())

# ---------------------------------------------------------------- temporarily unavailable library
kept = members(cid_of(drive))
os.rename(f"{MEDIA}/ext", f"{MEDIA}/ext.offline")
scan()
s = state(drive, reconcile())
print("INFO unavailable library:", s["Status"], reasons(drive), "Jellyfin kept the items" if sid("Drive Show @ext") else "Jellyfin removed the items")
check("unavailable", "reference kept and healthy member preserved",
      read(franchise_file(drive)) == files[drive] and ("Series", sid("Saga One")) in members(cid_of(drive)), (s, members(cid_of(drive))))
check("unavailable", "absence is not reported as permanent removal", s["Status"] == "InSync" or reasons(drive) == ["LocationUnavailable"], s)
os.rename(f"{MEDIA}/ext.offline", f"{MEDIA}/ext")
scan()
check("unavailable", "back to full membership when the directory returns",
      wait_for(lambda: len(members(cid_of(drive))) == 2 and state(drive, reconcile())["Status"] == "InSync", 40), (kept, members(cid_of(drive)), status()))
# Same, with the location present but empty (an unmounted mount point).
os.rename(f"{MEDIA}/ext", f"{MEDIA}/ext.offline"); os.mkdir(f"{MEDIA}/ext")
scan()
s = state(drive, reconcile())
check("unavailable", "empty mount point keeps references and healthy member",
      read(franchise_file(drive)) == files[drive] and ("Series", sid("Saga One")) in members(cid_of(drive))
      and (s["Status"] == "InSync" or reasons(drive) == ["LocationUnavailable"]), s)
os.rmdir(f"{MEDIA}/ext"); os.rename(f"{MEDIA}/ext.offline", f"{MEDIA}/ext")
scan()
check("unavailable", "recovers after remount", wait_for(lambda: len(members(cid_of(drive))) == 2 and state(drive, reconcile())["Status"] == "InSync", 40), status())

# ---------------------------------------------------------------- missing provider identifiers
d = detail(noids)[0]
check("no ids", "reference without provider IDs", not d["Sources"][0]["Reference"]["ProviderIds"], d["Sources"][0])
os.rename(f"{MEDIA}/tv/No Ids Show", f"{MEDIA}/tv/No Ids Renamed")
scan()
check("no ids", "renamed series without IDs is Missing, not guessed", reasons(noids) == ["Missing"], status())
os.rename(f"{MEDIA}/tv/No Ids Renamed", f"{MEDIA}/tv/No Ids Show")
scan()
check("no ids", "recovers at the original path", wait_for(lambda: state(noids)["Status"] == "InSync") and has(noids, "No Ids Show", "Saga One"), status())

# ---------------------------------------------------------------- changed provider identifiers
nfo = f"{MEDIA}/tv/Saga Two/tvshow.nfo"
original = read(nfo)
open(nfo, "wb").write(original.replace(b"900002", b"911111"))
refresh = f"/Items/{sid('Saga Two')}/Refresh?metadataRefreshMode=FullRefresh&replaceAllMetadata=true"
req("POST", refresh); time.sleep(15)
check("changed ids", "re-identified series is Missing and left in place", wait_for(lambda: state(saga, reconcile())["Unresolved"] != []) and reasons(saga) == ["Missing"] and len(members(cid_of(saga))) == 2, (status(), members(cid_of(saga))))
open(nfo, "wb").write(original)
req("POST", refresh); time.sleep(15)
check("changed ids", "restored IDs resolve again", wait_for(lambda: state(saga, reconcile())["Status"] == "InSync"), status())

# ---------------------------------------------------------------- duplicates and ambiguity
shutil.copytree(f"{MEDIA}/tv/Saga Two", f"{MEDIA}/tv2/Saga Two Copy")
scan()
check("duplicate", "original stays selected while it exists", wait_for(lambda: state(saga)["Status"] == "InSync") and has(saga, "Saga One", "Saga Two"), status())
os.rename(f"{MEDIA}/tv/Saga Two", f"{MEDIA}/tv/Saga Two Again")
scan()
copy, again = sid("Saga Two @tv2"), sid("Saga Two")
check("ambiguous", "renamed original plus duplicate is Ambiguous", reasons(saga) == ["Ambiguous"], status())
for _ in range(3):
    reconcile()
check("ambiguous", "neither candidate is added by repeated runs", not {copy, again} & {m[1] for m in members(cid_of(saga))}, members(cid_of(saga)))
shutil.rmtree(f"{MEDIA}/tv2/Saga Two Copy")
scan()
check("ambiguous", "removing the duplicate leaves a candidate, still unapproved", offered(saga, again), status())
os.rename(f"{MEDIA}/tv/Saga Two Again", f"{MEDIA}/tv/Saga Two")
scan()
check("ambiguous", "original path restored", has(saga, "Saga One", "Saga Two"))

# ---------------------------------------------------------------- write failures
settle()
os.chmod(COLLECTIONS, 0o555)
code, res, raw, _ = create("Blocked", [sid("Saga One")])
blocked = res["Franchise"]["Id"] if code == 201 else None
check("write failure", "franchise saved and failure reported", code == 201 and res["Projection"]["Status"] == "Failed", raw[:500])
s = state(blocked, reconcile())
check("write failure", "diagnostics name the failure without media paths", s["Status"] == "Failed" and s["Detail"] and "/media" not in json.dumps(s), s)
check("write failure", "other franchises unaffected", state(saga)["Status"] == "InSync")
check("write failure", "failure logged", "Projection of franchise" in log_text())
os.chmod(COLLECTIONS, 0o755)
check("write failure", "repaired once writes work again", wait_for(lambda: state(blocked, reconcile())["Status"] == "InSync", 30) and has(blocked, "Saga One"), status())
check("write failure", "exactly one collection afterwards", len(marked().get(n(blocked), [])) == 1, marked())

# ---------------------------------------------------------------- concurrency
d, _ = detail(saga)
stop = threading.Event()
edits = []


def editor(i):
    for k in range(6):
        d, etag = detail(saga)
        code = req("PUT", f"{ADMIN}/{saga}", body={"Name": f"Saga e{i}-{k}", "Sources": keep(d)}, headers={"If-Match": etag})[0]
        edits.append(code)


with concurrent.futures.ThreadPoolExecutor(16) as pool:
    jobs = [pool.submit(editor, i) for i in range(4)]
    jobs += [pool.submit(reconcile) for _ in range(8)]
    jobs += [pool.submit(req, "POST", "/Library/Refresh") for _ in range(3)]
    for job in jobs:
        job.result()
settle()
final = detail(saga)[0]["Name"]
check("concurrency", "edits only succeed or are refused as stale", set(edits) <= {200, 412} and 200 in edits, sorted(edits))
check("concurrency", "newest configuration wins and reaches the collection", wait_for(lambda: box(cid_of(saga))[0]["Name"] == final, 30) and detail(saga)[0]["Name"] == final, (final, box(cid_of(saga))))
check("concurrency", "one collection per franchise after concurrent scans", all(len(v) == 1 for v in marked().values()) and len(marked()) == 4, marked())
check("concurrency", "all in sync", all(f["Status"] == "InSync" for f in reconcile()["Report"]["Franchises"]), status())

# ---------------------------------------------------------------- interrupted server
outcomes = []
for index, delay in enumerate((0.02, 0.08, 0.2, 0.5, 1.0)):
    name = f"Killed {index}"
    ids = [sid("Saga One")]
    worker = threading.Thread(target=lambda: _quiet(name, ids))

    answered = []

    def _quiet(name, ids):
        try:
            answered.append(create(name, ids)[0])
        except Exception:
            pass

    worker.start()
    time.sleep(delay)
    subprocess.run(["docker", "kill", "jf-test"], check=True, capture_output=True)
    worker.join()
    subprocess.run(["docker", "start", "jf-test"], check=True, capture_output=True)
    jf.wait_up()
    settle()
    report = reconcile()["Report"]
    mine_ = [f for f in report["Franchises"] if f["Name"] == name]
    outcomes.append((delay, "answered" if answered else "cut off", [f["Status"] for f in mine_]))
    check("interrupted", f"kill after {delay}s: consistent", all(f["Status"] == "InSync" for f in report["Franchises"]) and not report["Unreadable"], report)
    settle()
    ids_ = {n(f["Id"]) for f in report["Franchises"]}
    check("interrupted", f"kill after {delay}s: one collection per franchise, no orphan",
          set(marked()) == ids_ and all(len(v) == 1 for v in marked().values()), (marked(), ids_))
print("INFO kill outcomes:", outcomes)

# ---------------------------------------------------------------- interrupted file writes
tags = {f: detail(f)[1] for f in (saga, drive)}
subprocess.run(["docker", "stop", "jf-test"], check=True, capture_output=True)
open(franchise_file(saga), "r+b").truncate(25)
os.remove(franchise_file(drive))
tmp = f"{STORE}/franchises/.{n(saga)}.json.dead.tmp"
open(tmp, "w").write("{")
subprocess.run(["docker", "start", "jf-test"], check=True, capture_output=True)
jf.wait_up()
check("recovery", "truncated and lost files restored from backup", wait_for(lambda: {f: detail(f)[1] for f in tags} == tags), status())
check("recovery", "temporary file removed", not os.path.exists(tmp))

# ---------------------------------------------------------------- parental rating, tags and library permissions
libraries = {v["Name"]: v["ItemId"] for v in get("/Library/VirtualFolders")}
rated = new("Rated", "Rated Show", "Saga One")
secret = new("Vault", "Vault Show @tv2")
d = f"{MEDIA}/tv/Saga One/Season 01"
shutil.copy(f"{MEDIA}/.clip.mkv", d + "/Saga One - S01E050.mkv")
open(d + "/Saga One - S01E050.nfo", "w").write('<?xml version="1.0"?>\n<episodedetails><title>Adults Only</title><season>1</season><episode>50</episode><mpaa>TV-MA</mpaa></episodedetails>\n')
scan()
child_id, child = make_user("child", [libraries["Shows"], libraries["Removable"]])
ratings = {r["Name"]: r for r in get("/Localization/ParentalRatings")}
limit = ratings["TV-PG"]["RatingScore"]
policy = next(u for u in get("/Users") if u["Id"] == child_id)["Policy"]
code = req("POST", f"/Users/{child_id}/Policy", body={**policy, "MaxParentalRating": limit["score"], "MaxParentalSubRating": limit.get("subScore")})[0]
native = {i["Name"] for i in items("IncludeItemTypes=Series,Episode", child, child_id)}
check("parental", "limit applies natively", code == 204 and "Rated Show" not in native and "Adults Only" not in native and "Saga One" in native, (code, limit, sorted(native)[:20]))
seen = listing(rated, child)
raw = json.dumps(seen)
check("parental", "restricted series and episode hidden by the plugin", isinstance(seen, dict) and list(seen) == ["Saga One"] and "Adults Only" not in raw and "Rated Show" not in raw, raw[:600])
source = detail(rated)[0]["Sources"][1]["SourceId"]
season = get(f"{API}/Franchises/{rated}/Sources/{source}/Seasons", child)["Items"][0]["Id"]
a = [e["Id"] for e in get(f"{API}/Franchises/{rated}/Sources/{source}/Seasons/{season}/Episodes?limit=200", child)["Items"]]
b = [e["Id"] for e in get(f"/Shows/{sid('Saga One')}/Episodes?seasonId={season}&userId={child_id}&isMissing=false", child)["Items"]]
check("parental", "episode list equals the native one", a == b and a, (len(a), len(b)))
hidden = detail(rated)[0]["Sources"][0]["SourceId"]
check("parental", "restricted source is not found", req("GET", f"{API}/Franchises/{rated}/Sources/{hidden}/Seasons", child)[0] == 404)
names = [f["Name"] for f in get(API + "/Franchises?limit=200", child)["Items"]]
check("permissions", "library without access hides its franchise", "Vault" not in names and "Rated" in names and req("GET", f"{API}/Franchises/{secret}", child)[0] == 404, names)
policy = next(u for u in get("/Users") if u["Id"] == child_id)["Policy"]
req("POST", f"/Users/{child_id}/Policy", body={**policy, "EnabledFolders": [libraries["Restricted"]]})
names = [f["Name"] for f in get(API + "/Franchises?limit=200", child)["Items"]]
check("permissions", "permission change applies immediately", names == ["Vault"], names)
req("POST", f"/Users/{child_id}/Policy", body={**policy, "BlockedTags": ["hideshow"]})
names = [f["Name"] for f in get(API + "/Franchises?limit=200", child)["Items"]]
check("tags", "series-level blocked tag hides the franchise's only source", "Drive" in names and req("GET", f"{API}/Franchises/{rated}", child)[0] == 200 and "Rated Show" not in json.dumps(listing(rated, child)), names)

# ---------------------------------------------------------------- authorization of new routes
routes = [("GET", "/Reconciliation"), ("POST", "/Reconciliation"), ("GET", "/Export"), ("POST", "/Import"), ("POST", "/Cleanup"), ("POST", "/Resume")]
anon = [(p, c) for m, p in routes for c in [req(m, MAINT + p, None, body={"Confirm": True} if m == "POST" else None)[0]] if c != 401]
users = [(p, c) for m, p in routes for c in [req(m, MAINT + p, child, body={"Confirm": True} if m == "POST" else None)[0]] if c != 403]
check("SG-3", "maintenance routes reject anonymous and non-admin callers", not anon and not users, (anon, users))
check("SG-3", "no refused call changed anything", not status()["Suspended"])

# ---------------------------------------------------------------- backup and restore
settle(); reconcile()
exported = req("GET", MAINT + "/Export")[1]
tags = {n(f["Id"]): f["ETag"] for f in get(ADMIN + "?limit=200")["Items"]}
boxes = marked()
code, res, raw, _ = req("POST", MAINT + "/Import", body=exported)
check("R-6", "import over existing franchises changes nothing", code == 200 and not res["Restored"] and len(res["Skipped"]) == len(tags) and {n(f["Id"]): f["ETag"] for f in get(ADMIN + "?limit=200")["Items"]} == tags, raw[:300])
bad = {**exported, "franchises": exported["franchises"] + [{"schemaVersion": 1}]}
check("R-6", "invalid import refused", req("POST", MAINT + "/Import", body=bad)[0] == 400)
subprocess.run(["docker", "stop", "jf-test"], check=True, capture_output=True)
shutil.rmtree(STORE)
subprocess.run(["docker", "start", "jf-test"], check=True, capture_output=True)
jf.wait_up(); settle()
check("R-6", "configuration wiped", get(ADMIN)["TotalRecordCount"] == 0)
code, res, raw, _ = req("POST", MAINT + "/Import", body=exported)
settle()
check("R-6", "restored identically", code == 200 and len(res["Restored"]) == len(tags) and {n(f["Id"]): f["ETag"] for f in get(ADMIN + "?limit=200")["Items"]} == tags, (raw[:300], tags))
check("R-6", "existing collections are reused, none added", marked() == boxes and all(f["Status"] == "InSync" for f in reconcile()["Report"]["Franchises"]), (boxes, marked()))

# ---------------------------------------------------------------- plugin removal while media changes
media = media_snapshot()
os.makedirs(DATA + "/noplugin", exist_ok=True)
compose_up(DATA + "/noplugin")
os.rename(f"{MEDIA}/tv/Saga Two", f"{MEDIA}/tv/Saga Two Absent")
scan()
check("reinstall", "library works without the plugin", req("GET", API + "/Health")[0] == 404 and sid("Saga Two") and members(mine["Id"]) == mine_before[0])
compose_up()
check("reinstall", "startup reconciliation reports a rename made while absent",
      wait_for(lambda: state(saga)["Unresolved"] != [], 30) and offered(saga, sid("Saga Two")), (members(cid_of(saga)), status()))
os.rename(f"{MEDIA}/tv/Saga Two Absent", f"{MEDIA}/tv/Saga Two")
scan()
check("reinstall", "returning original recovers automatically", has(saga, "Saga One", "Saga Two"), (members(cid_of(saga)), status()))

# ---------------------------------------------------------------- uninstall cleanup
settle(); reconcile()
total = len(marked())
check("cleanup", "refused without confirmation", req("POST", MAINT + "/Cleanup", body={"Confirm": False})[0] == 400 and len(marked()) == total)
code, res, raw, _ = req("POST", MAINT + "/Cleanup", body={"Confirm": True})
settle()
check("cleanup", "owned collections removed", code == 200 and [r["Outcome"] for r in res] == ["Removed"] * total and not marked(), (raw, marked()))
check("cleanup", "user collection and definitions kept", members(mine["Id"]) == mine_before[0] and box(mine["Id"])[0]["ProviderIds"] == mine_before[1] and get(ADMIN)["TotalRecordCount"] == total)
restart(); scan(); settle()
check("cleanup", "stays suspended across restart and scan", status()["Suspended"] and not marked() and all(f["Status"] == "Suspended" for f in reconcile()["Report"]["Franchises"]), status())
compose_up(DATA + "/noplugin"); scan()
unknown = [l for l in log_text().splitlines() if "unknown type" in l.lower()]
check("cleanup", "removal after cleanup leaves no unknown types", not unknown, unknown[:3])
compose_up(); settle()
check("cleanup", "reinstall remains suspended", status()["Suspended"] and not marked())
code = req("POST", MAINT + "/Resume")[0]
settle()
check("cleanup", "resume recreates one collection each", code == 200 and wait_for(lambda: len(marked()) == total and all(len(v) == 1 for v in marked().values())) and all(f["Status"] == "InSync" for f in reconcile()["Report"]["Franchises"]), (marked(), status()))
check("cleanup", "user collection still unchanged", members(mine["Id"]) == mine_before[0])

failed = [r for r in results if not r[2]]
print(f"\n{len(results) - len(failed)} passed, {len(failed)} failed")
sys.exit(1 if failed else 0)
