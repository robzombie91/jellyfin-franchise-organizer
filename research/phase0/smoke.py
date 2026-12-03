"""Phase 1 smoke checks against the isolated test instance (run `jf.py setup` first).

Usage: smoke.py api                    plugin status, Health authentication, scanned item counts
       smoke.py web stock|injected     compare served /web/ pages with the file in the container
"""
import json, os, subprocess, sys, urllib.request, urllib.error
import jf

TAG = b'<script defer src="../FtProbe/client.js"></script>'
# Franchise Organizer's own in-memory tag (src/.../Web/WebIntegration.cs): present whenever File Transformation is installed.
PLUGIN_TAG = b'<script type="module" src="../FranchiseOrganizer/Client/main.js"></script>'
ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")


def build_version():
    """The version of the build under test, from the project file (single source; build.yaml and meta.json are tested to agree)."""
    import re
    text = open(os.path.join(ROOT, "src", "Jellyfin.Plugin.FranchiseOrganizer", "Jellyfin.Plugin.FranchiseOrganizer.csproj")).read()
    return re.search(r"<Version>([^<]+)</Version>", text).group(1)
failures = 0


def check(name, ok, detail=""):
    global failures
    failures += not ok
    print("PASS" if ok else "FAIL", name, detail)


def fetch(path, headers=None):
    try:
        with urllib.request.urlopen(urllib.request.Request(jf.BASE + path, headers=headers or {}), timeout=30) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


def auth(token):
    return {"Authorization": jf.AUTH + (f', Token="{token}"' if token else "")}


def api():
    plugins, _ = jf.call("GET", "/Plugins")
    mine = [p for p in plugins if p["Name"] == "Franchise Organizer"]
    check("plugin active", len(mine) == 1 and mine[0]["Status"] == "Active", json.dumps(mine))

    path = "/FranchiseOrganizer/Health"
    for label, headers in (("no header", None), ("no token", auth(None)), ("bad token", auth("0" * 32))):
        code, _ = fetch(path, headers)
        check(f"health rejects {label}", code == 401, code)
    code, body = fetch(path, auth(jf.token()))
    check("health as admin", code == 200 and json.loads(body) == {"Status": "ok", "Version": build_version()}, f"{code} {body!r}")

    users, _ = jf.call("GET", "/Users")
    if not any(u["Name"] == "viewer" for u in users):
        jf.call("POST", "/Users/New", {"Name": "viewer", "Password": "viewer"})
    req = urllib.request.Request(jf.BASE + "/Users/AuthenticateByName", method="POST",
                                 data=json.dumps({"Username": "viewer", "Pw": "viewer"}).encode(),
                                 headers={**auth(None), "Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=30) as r:
        res = json.load(r)
    code, _ = fetch(path, auth(res["AccessToken"]))
    check("health as non-admin", res["User"]["Policy"]["IsAdministrator"] is False and code == 200, code)

    for kind in ("Series", "Season", "Episode", "Movie"):
        out, _ = jf.call("GET", f"/Items?Recursive=true&IncludeItemTypes={kind}&Limit=0&EnableTotalRecordCount=true")
        print("INFO", kind, out["TotalRecordCount"])


def web(expect):
    stock = subprocess.run(["docker", "exec", "jf-test", "cat", "/jellyfin/jellyfin-web/index.html"],
                           check=True, capture_output=True).stdout
    check("file on disk has no injected tag", TAG not in stock)
    # Both tags go in front of </body>; File Transformation runs the probe's and the plugin's callbacks in registration order.
    wants = [stock] if expect == "stock" else [stock.replace(b"</body>", a + b + b"</body>") for a, b in ((TAG, PLUGIN_TAG), (PLUGIN_TAG, TAG))]
    want = wants[0]
    for path in ("/web/", "/web/index.html"):
        for attempt in (1, 2):
            code, body = fetch(path)
            check(f"{path} #{attempt} is {expect}", code == 200 and body in wants,
                  f"{code} {len(body)} bytes, expected {len(want)}")
    check("server API answers", fetch("/health")[1] == b"Healthy")


if __name__ == "__main__":
    api() if sys.argv[1] == "api" else web(sys.argv[2])
    sys.exit(1 if failures else 0)
