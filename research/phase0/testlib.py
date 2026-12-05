"""Helpers shared by the acceptance scripts. Isolated test instance only."""
import hashlib, json, os, shutil, subprocess, time, urllib.request, urllib.error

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
    """Series IDs by name, suffixed with the library directory for anything outside /media/tv."""
    found = {}
    for s in items("IncludeItemTypes=Series&Fields=Path"):
        library = s["Path"].split("/")[2]
        found[s["Name"] + ("" if library == "tv" else " @" + library)] = s["Id"]
    return found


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


def artifact_unchanged(folder):
    """True if every file listed in the folder's SHA256SUMS still has its recorded checksum (an archived release artifact)."""
    listed = [line.split(None, 1) for line in open(os.path.join(folder, "SHA256SUMS")).read().splitlines() if line.strip()]
    return bool(listed) and all(hashlib.sha256(open(os.path.join(folder, name.strip().lstrip("*")), "rb").read()).hexdigest() == digest for digest, name in listed)


def compose_up(plugin_dir=None):
    """Starts the test instance. The plugin directory that is given is never mounted itself: Jellyfin rewrites meta.json (and more) in a plugin directory it loads, which
    changed the archived 0.5.0.0 release artifact once. A copy under .data is mounted instead, so release artifacts stay byte-identical."""
    env = {**os.environ, "JF_UID": str(os.getuid()), "JF_GID": str(os.getgid())}
    if plugin_dir:
        mounted = DATA + "/mounted-plugin"
        for root, dirs, files in os.walk(mounted):   # an earlier copy of a write-protected artifact is itself write-protected
            for n in dirs + files:
                os.chmod(os.path.join(root, n), 0o755)
        shutil.rmtree(mounted, ignore_errors=True)
        shutil.copytree(plugin_dir, mounted, copy_function=shutil.copyfile)
        for root, dirs, files in os.walk(mounted):   # the copy must be writable (Jellyfin writes into it); the source stays as it is
            os.chmod(root, 0o755)
            for f in files:
                os.chmod(os.path.join(root, f), 0o644)
        env["FO_PLUGIN_DIR"] = mounted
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


