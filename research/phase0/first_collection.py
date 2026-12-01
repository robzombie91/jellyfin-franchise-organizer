"""The plugin creates the first collection a server has ever had (review findings M-4, L-1, L-6).

Usage: first_collection.py api|existing|scan|startup|postscan|kill:<seconds>|kill:library[+<seconds>]
kill:library kills the server as soon as the Collections library definition appears on disk, which is
inside Jellyfin's registration of it. It exits 3 if that run did not end in the interrupted state.
Each scenario needs a freshly reset instance: use run_first_collection.sh.
"""
import glob, hashlib, json, os, signal, subprocess, sys, threading, time, urllib.parse

from testlib import (ADMIN, API, DATA, HERE, STORE, box, check, create, detail, get, items, jf, members, n, req, restart, results,
                     scan, series_ids, sync)

MAINT = API + "/Admin"
PLUGIN = "c0f4c2a75d0e4a539a631f6b7a9d2e48"
COLLECTIONS = DATA + "/config/data/collections"
SUSPENDED = STORE + "/projection-suspended"
scenario, _, argument = sys.argv[1].partition(":")
tag = f"first/{sys.argv[1]}"


def ok(name, condition, detail_=""):
    check(tag, name, condition, detail_)


def settle():
    jf.wait_scan()
    time.sleep(8)


def reconcile():
    return req("POST", MAINT + "/Reconciliation")[1]


def boxsets():
    return items("IncludeItemTypes=BoxSet&Fields=ProviderIds")


def collection_libraries():
    return [v["Name"] for v in get("/Library/VirtualFolders") if v.get("CollectionType") == "boxsets"]


def pristine():
    return not boxsets() and not collection_libraries() and not glob.glob(COLLECTIONS + "/*")


def log_text():
    return "".join(open(p, errors="replace").read() for p in sorted(glob.glob(DATA + "/config/log/*.log")))


def wanted():
    ids = series_ids()
    return sorted(("Series", ids[x]) for x in ("Saga One", "Saga Two"))


def wait_for(predicate, timeout=90):
    end = time.time() + timeout
    while True:
        try:
            value = predicate()
        except (Exception, SystemExit):
            value = False
        if value or time.time() > end:
            return value
        time.sleep(1)


def owned(fid):
    """Exactly one BoxSet: marked, recorded, named, and holding exactly the two series."""
    sets = boxsets()
    if len(sets) != 1 or sets[0]["ProviderIds"].get("FranchiseOrganizer") != n(fid):
        return False
    cid = n(detail(fid)[0].get("CollectionId"))
    return cid == sets[0]["Id"] and sets[0]["Name"] == "First" and members(cid) == wanted()


def status_of(fid):
    """The stored report only; asking does not reconcile."""
    report = get(MAINT + "/Reconciliation").get("Report") or {"Franchises": []}
    return next((f for f in report["Franchises"] if n(f["Id"]) == n(fid)), {})


def collection_dirs():
    return sorted(glob.glob(COLLECTIONS + "/*"))


def last_library_scan():
    task = next(t for t in get("/ScheduledTasks") if t["Key"] == "RefreshLibrary")
    return (task.get("LastExecutionResult") or {}).get("EndTimeUtc"), task["State"]


def dashboard(expected):
    shots = os.environ.get("SHOTS", DATA + "/shots")
    os.makedirs(shots, exist_ok=True)
    out = subprocess.run(["node", "notice.mjs", jf.BASE, expected, shots], cwd=HERE, capture_output=True, text=True, timeout=150)
    print(out.stdout.strip())
    ok(f"dashboard notice {expected}", out.returncode == 0, out.stdout + out.stderr[-600:])


def hidden_then_recovered(fid):
    """N-1: correct but unexposed collection is reported, left alone, and cleared by an administrator's scan."""
    cid = n(detail(fid)[0]["CollectionId"])
    linked = [v.get("ItemId") for v in get("/Library/VirtualFolders") if v.get("CollectionType") == "boxsets"]
    print("INFO hidden variant:", "library item exists but shows nothing" if any(linked) else "library item missing")
    state_ = status_of(fid)
    ok("not reported as synchronized", state_.get("Status") == "LibraryScanRequired", state_)
    ok("diagnostic gives instructions", "Scan All Libraries" in (state_.get("Detail") or ""), state_)
    ok("sync reports the same", sync(fid) == "LibraryScanRequired")

    def snapshot():
        item = box(cid)[0]
        xml = glob.glob(f"{COLLECTIONS}/*{n(fid)}*/collection.xml")
        return (item["Id"], item["Name"], item["ProviderIds"].get("FranchiseOrganizer"), members(cid), collection_dirs(),
                [(os.stat(p).st_mtime_ns, hashlib.sha256(open(p, "rb").read()).hexdigest()) for p in xml],
                detail(fid)[0]["Revision"], detail(fid)[0]["CollectionId"])

    settle()
    before = snapshot()
    ok("ownership and membership correct while hidden",
       before[0] == cid and before[2] == n(fid) and before[3] == wanted() and len(before[4]) == 1, before)
    scanned = last_library_scan()
    reports = [reconcile() for _ in range(3)]
    ok("repeated runs write nothing", all(f["Writes"] == 0 and f["Status"] == "LibraryScanRequired" for r in reports for f in r["Report"]["Franchises"]), reports[-1])
    time.sleep(15)
    restart(); settle()
    ok("persists across a restart", status_of(fid).get("Status") == "LibraryScanRequired" and not boxsets(), (status_of(fid), boxsets()))
    ok("no library scan was started", last_library_scan() == scanned and scanned[1] == "Idle", (scanned, last_library_scan()))
    ok("collection not recreated, duplicated, rewritten or deleted", snapshot() == before, (before, snapshot()))
    dashboard("shown")

    scan(); jf.wait_scan()
    cleared = wait_for(lambda: status_of(fid).get("Status") == "InSync", 60)
    ok("diagnostic clears by itself after a library scan", cleared and not status_of(fid).get("Detail"), status_of(fid))
    settle()
    ok("same collection, now visible, with ownership and membership kept", owned(fid) and boxsets()[0]["Id"] == cid, (boxsets(), detail(fid)[0]))
    after = snapshot()
    ok("no duplicate and no configuration change", after[4] == before[4] and after[6:] == before[6:], (before, after))
    dashboard("hidden")
    restart(); settle()
    ok("stays in sync after a restart", status_of(fid).get("Status") == "InSync" and owned(fid), status_of(fid))


def new_franchise():
    ids = series_ids()
    return create("First", [ids["Saga One"], ids["Saga Two"]])


def verify(fid, expect_revision=True):
    ok("one owned collection with exactly the two series", wait_for(lambda: owned(fid)), (boxsets(), detail(fid)[0]))
    ok("reported InSync", wait_for(lambda: status_of(fid).get("Status") in (None, "InSync"), 60), status_of(fid))
    ok("the Collections library now exists", collection_libraries(), get("/Library/VirtualFolders"))
    if expect_revision:
        ok("planned ID matched the real one", "not the planned" not in log_text() and detail(fid)[0]["Revision"] == 2, detail(fid)[0]["Revision"])
    settle()
    ok("still correct after delayed verification", owned(fid), (boxsets(), detail(fid)[0]))
    xml = glob.glob(f"{COLLECTIONS}/*{n(fid)}*/collection.xml")
    ok("marker written to collection.xml", wait_for(lambda: xml and f"<FranchiseOrganizerId>{n(fid)}<" in open(xml[0]).read(), 30), xml)
    restart(); scan(); settle()
    ok("persists through restart and scan", owned(fid), (boxsets(), detail(fid)[0]))


code = req("POST", f"/Plugins/{PLUGIN}/Configuration", body={"ReconcileDelaySeconds": 3})[0]
assert code == 204, code

if scenario == "scan":
    def running():
        return any(t["Key"] == "RefreshLibrary" and t["State"] == "Running" for t in get("/ScheduledTasks"))

    ok("server has never had a collection", pristine(), boxsets())
    jf.call("POST", "/Library/Refresh")
    both = wait_for(lambda: running() and {"Saga One", "Saga Two"} <= set(series_ids()), 120)
    ok("series visible while the initial scan still runs", both, series_ids())
    code, res, raw, _ = new_franchise()
    during = running()
    ok("created during the initial scan", code == 201 and during, (code, during, raw[:300]))
    fid = res["Franchise"]["Id"]
    print("INFO first projection during scan:", res["Projection"]["Status"], res["Projection"].get("Detail"))
    jf.wait_scan()
    verify(fid, expect_revision=False)  # a verification run may legitimately have repaired it
    ok("no planned-ID mismatch", "not the planned" not in log_text())

else:
    settle()
    ok("server has never had a collection", pristine(), (boxsets(), collection_libraries()))

if scenario == "existing":
    # A server that already has a Collections library: no new diagnostic may appear.
    ids = series_ids()
    _, mine, _, _ = req("POST", "/Collections?" + urllib.parse.urlencode({"name": "Existing"}))
    for _ in range(3):
        settle()
        req("POST", f"/Collections/{mine['Id']}/Items?ids={ids['Saga One']}")
        time.sleep(3)
        if members(mine["Id"]):
            break
    mine_before = (members(mine["Id"]), box(mine["Id"])[0]["ProviderIds"])
    code, res, raw, _ = new_franchise()
    ok("created and immediately in sync", code == 201 and res["Projection"]["Status"] == "InSync", raw[:500])
    fid = res["Franchise"]["Id"]
    cid = n(res["Franchise"]["CollectionId"])
    reconcile(); restart(); scan(); settle()
    ok("in sync after restart and scan", status_of(fid).get("Status") == "InSync" and members(cid) == wanted(), status_of(fid))
    ok("two collections, the user's unchanged", len(boxsets()) == 2 and (members(mine["Id"]), box(mine["Id"])[0]["ProviderIds"]) == mine_before, boxsets())
    ok("library scan never requested", "LibraryScanRequired" not in log_text())
    dashboard("hidden")

elif scenario == "api":
    code, res, raw, _ = new_franchise()
    ok("created and in sync", code == 201 and res["Projection"]["Status"] == "InSync", raw[:500])
    fid = res["Franchise"]["Id"]
    verify(fid)
    cid = n(detail(fid)[0]["CollectionId"])
    ids = series_ids()

    # An unrelated collection, to show recovery leaves others alone.
    _, mine, _, _ = req("POST", "/Collections?" + urllib.parse.urlencode({"name": "First"}))
    req("POST", f"/Collections/{mine['Id']}/Items?ids={ids['Saga One']}")
    settle()
    mine_state = lambda: (members(mine["Id"]), box(mine["Id"])[0]["ProviderIds"], box(mine["Id"])[0]["Path"])
    before = mine_state()
    req("DELETE", f"/Collections/{cid}/Items?ids={ids['Saga Two']}")
    time.sleep(3)
    reconcile()
    ok("lost membership recovered", wait_for(lambda: members(cid) == wanted(), 30) and mine_state() == before, (members(cid), mine_state()))
    req("DELETE", f"/Items/{cid}")
    ok("deleted collection recreated", wait_for(lambda: box(cid) and members(cid) == wanted(), 45) and mine_state() == before, boxsets())

    # A marked collection that is not the recorded one: nothing may be modified (L-6).
    settle()
    item = get(f"/Items/{mine['Id']}?userId={get('/Users/Me')['Id']}")
    req("DELETE", f"/Items/{cid}")
    req("POST", f"/Items/{mine['Id']}", body={**item, "ProviderIds": {"FranchiseOrganizer": n(fid)}})
    settle()
    # The deletion may have been repaired before the marker was planted; remove that collection again.
    if box(cid):
        req("DELETE", f"/Items/{cid}")
        settle()
    planted = mine_state()
    status = sync(fid)
    reconcile(); settle()
    ok("foreign marked collection gives Conflict", status == "Conflict" and not box(cid), (status, boxsets()))
    ok("and is not modified", mine_state() == planted and planted[0] == before[0], (planted, mine_state()))
    req("POST", f"/Items/{mine['Id']}", body={**item, "ProviderIds": {}})
    time.sleep(5)
    reconcile()
    ok("recovers once the stray marker is removed", wait_for(lambda: box(cid) and members(cid) == wanted(), 30) and members(mine["Id"]) == before[0], boxsets())

elif scenario in ("startup", "postscan"):
    req("POST", MAINT + "/Cleanup", body={"Confirm": True})
    code, res, raw, _ = new_franchise()
    fid = res["Franchise"]["Id"]
    ok("franchise saved while suspended, no collection", code == 201 and res["Projection"]["Status"] == "Suspended" and pristine(), (raw[:300], boxsets()))
    if scenario == "startup":
        subprocess.run(["docker", "stop", "jf-test"], check=True, capture_output=True)
        os.remove(SUSPENDED)
        subprocess.run(["docker", "start", "jf-test"], check=True, capture_output=True)
        jf.wait_up()
    else:
        os.remove(SUSPENDED)
        time.sleep(10)
        ok("nothing happens before a trigger", pristine(), boxsets())
        jf.call("POST", "/Library/Refresh")
    verify(fid, expect_revision=False)
    ok("no planned-ID mismatch", "not the planned" not in log_text())

elif scenario == "kill":
    answered = []

    def attempt():
        try:
            answered.append(new_franchise()[0])
        except Exception:
            pass

    ids = series_ids()
    worker = threading.Thread(target=attempt)
    if argument.startswith("library"):
        # The container runs as this user, so its process can be killed directly, without Docker's delay.
        pid = int(subprocess.run(["docker", "inspect", "jf-test", "--format", "{{.State.Pid}}"], check=True, capture_output=True, text=True).stdout)
        definition = DATA + "/config/root/default/Collections/collections.mblink"
        worker.start()
        deadline = time.time() + 30
        while not os.path.exists(definition) and time.time() < deadline:
            time.sleep(0.001)
        time.sleep(float(argument.partition("+")[2] or 0))
        os.kill(pid, signal.SIGKILL)
        subprocess.run(["docker", "wait", "jf-test"], check=True, capture_output=True, timeout=60)
    else:
        worker.start()
        time.sleep(float(argument))
        subprocess.run(["docker", "kill", "jf-test"], check=True, capture_output=True)
    worker.join()
    stored = [json.load(open(p)) for p in glob.glob(STORE + "/franchises/*.json")]
    folders = glob.glob(COLLECTIONS + "/*")
    print(f"INFO at kill: {'answered' if answered else 'cut off'}, saved={len(stored)}, "
          f"recorded={[bool(s.get('collectionId')) for s in stored]}, collection folders={len(folders)}")
    subprocess.run(["docker", "start", "jf-test"], check=True, capture_output=True)
    jf.wait_up()
    settle()
    report = reconcile()["Report"]
    settle()
    if not stored:
        ok("nothing saved, nothing created", not boxsets() and not report["Franchises"], boxsets())
        code, res, raw, _ = new_franchise()
        ok("a later creation succeeds", code == 201, raw[:300])
        fid = res["Franchise"]["Id"]
        settle()
    else:
        fid = stored[0]["id"]
    ok("startup run reported a state", wait_for(lambda: status_of(fid).get("Status") in ("InSync", "LibraryScanRequired"), 60), status_of(fid))
    settle()
    reconcile()
    visible = bool(boxsets())
    state_ = status_of(fid).get("Status")
    print(f"INFO after restart: status={state_}, visible={visible}")
    ok("status matches visibility", state_ == ("InSync" if visible else "LibraryScanRequired"), (state_, boxsets(), collection_libraries()))
    if argument.startswith("library") and visible:
        print("INFO not reproduced in this run")
        ok("one owned collection", owned(fid), (boxsets(), detail(fid)[0]))
        sys.exit(3 if all(r[2] for r in results) else 1)
    if visible:
        ok("one owned collection", owned(fid), (boxsets(), detail(fid)[0]))
    else:
        hidden_then_recovered(fid)
    ok("no planned-ID mismatch", "not the planned" not in log_text())

failed = [r for r in results if not r[2]]
print(f"\n{len(results) - len(failed)} passed, {len(failed)} failed")
sys.exit(1 if failed else 0)
