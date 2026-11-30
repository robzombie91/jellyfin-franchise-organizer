"""Tiny Jellyfin API helper for the isolated Phase 0 test instance only."""
import json, os, sys, time, urllib.request, urllib.error

BASE = os.environ.get("JF", "http://172.19.0.2:8096")
TOKEN_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), ".token")
AUTH = 'MediaBrowser Client="phase0", Device="phase0", DeviceId="phase0", Version="0.1"'


def token():
    return open(TOKEN_FILE).read().strip() if os.path.exists(TOKEN_FILE) else None


def call(method, path, body=None, raw=False, timeout=600):
    hdr = AUTH + (f', Token="{token()}"' if token() else "")
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(BASE + path, data=data, method=method,
                                 headers={"Authorization": hdr, "Content-Type": "application/json"})
    t = time.perf_counter()
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            out = r.read()
    except urllib.error.HTTPError as e:
        raise SystemExit(f"{method} {path} -> {e.code} {e.read()[:300]!r}")
    ms = (time.perf_counter() - t) * 1000
    if raw:
        return out, ms
    return (json.loads(out) if out else None), ms


def wait_up():
    for _ in range(120):
        try:
            # The temporary startup server answers some routes early; wait for the real one.
            with urllib.request.urlopen(BASE + "/health", timeout=2) as r:
                if r.read() == b"Healthy":
                    return
        except Exception:
            pass
        time.sleep(1)
    raise SystemExit("server not up")


def setup():
    wait_up()
    info, _ = call("GET", "/System/Info/Public")
    if not info.get("StartupWizardCompleted"):
        call("GET", "/Startup/User")  # creates the initial user record
        call("POST", "/Startup/Configuration", {"UICulture": "en-US", "MetadataCountryCode": "US", "PreferredMetadataLanguage": "en"})
        call("POST", "/Startup/User", {"Name": "test", "Password": "test"})
        call("POST", "/Startup/RemoteAccess", {"EnableRemoteAccess": False})
        call("POST", "/Startup/Complete")
    res, _ = call("POST", "/Users/AuthenticateByName", {"Username": "test", "Pw": "test"})
    open(TOKEN_FILE, "w").write(res["AccessToken"])
    print("user", res["User"]["Id"])


def add_library(name, ctype, path):
    opts = {"LibraryOptions": {"PathInfos": [{"Path": path}], "EnableRealtimeMonitor": False,
                               "MetadataSavers": [], "SaveLocalMetadata": False,
                               "EnableChapterImageExtraction": False, "ExtractTrickplayImagesDuringLibraryScan": False}}
    call("POST", f"/Library/VirtualFolders?name={name}&collectionType={ctype}&refreshLibrary=false", opts)


def wait_scan():
    time.sleep(3)
    while True:
        tasks, _ = call("GET", "/ScheduledTasks?isHidden=false")
        running = [t for t in tasks if t["State"] != "Idle"]
        if not running:
            return
        print(" ", [(t["Name"], round(t.get("CurrentProgressPercentage") or 0)) for t in running], flush=True)
        time.sleep(15)


if __name__ == "__main__":
    cmd = sys.argv[1]
    if cmd == "setup":
        setup()
    elif cmd == "libs":
        add_library("Shows", "tvshows", "/media/tv")
        add_library("Movies", "movies", "/media/movies")
        t = time.time(); call("POST", "/Library/Refresh"); wait_scan(); print("scan secs", round(time.time() - t))
    elif cmd == "scan":
        t = time.time(); call("POST", "/Library/Refresh"); wait_scan(); print("scan secs", round(time.time() - t))
    elif cmd == "get":
        out, ms = call("GET", sys.argv[2]); print(json.dumps(out)[:4000]); print(f"[{ms:.0f} ms]", file=sys.stderr)
