"""Regression tests for jfu-api.py's baseline handling, replaying the real production sequence (PRODUCTION_UPGRADE.md,
"Production result"): baseline before install -> create -> baseline again (step 4) -> upgrade -> verify / verify-upgrade.
Run: python3 -B tools/production/test_jfu_api.py   (no server needed; the server is a small in-memory model)."""
import importlib.util, io, os, contextlib, unittest

spec = importlib.util.spec_from_file_location("jfu_api", os.path.join(os.path.dirname(__file__), "jfu-api.py"))
api = importlib.util.module_from_spec(spec)
spec.loader.exec_module(api)

FID, CID, A, B = "f1", "box1", "sa", "sb"
OTHER = {"oth": {"name": "Other", "path": "/x", "providerIds": {}, "members": ["m1"]}}


class Server:
    """What the production server looked like: two series, one unrelated collection, then the franchise and its collection."""
    def __init__(self):
        self.franchise = False
        self.files = {}

    def collections(self):
        c = dict(OTHER)
        if self.franchise:
            c[CID] = {"name": api.NAME, "path": f"/c/[fo-{FID}]", "providerIds": {"FranchiseOrganizer": FID}, "members": sorted([A, B])}
        return c

    def counts(self):
        return {"Series": 2, "Season": 4, "Episode": 40, "Movie": 1, "Video": 0, "BoxSet": 1 + self.franchise}

    def snapshot(self, ids):
        return {"media": {A: {"n": 1}}, "userData": {"u": {A: {"Played": True, "PlaybackPositionTicks": 0}}}, "playback": {"e": [1]}, "collections": self.collections(),
                "counts": self.counts(), "visible": {"u": {"series": [A, B], "movies": [], "episodes": 40}}}

    def get(self, path):
        if path.endswith("/Admin/Franchises"):
            return {"TotalRecordCount": 1, "Items": [{"Id": FID}]}
        if path.endswith(f"/Franchises/{FID}"):
            return {"Id": FID, "CollectionId": CID, "Name": api.NAME, "Sources": [{"Status": "Resolved", "ItemId": A}, {"Status": "Resolved", "ItemId": B}], "Views": [{}]}
        if path.endswith("/Hiding"):
            return {"Enabled": False}
        raise AssertionError(path)

    def request(self, method, path, body=None, expect=None):
        return {"Report": {"Franchises": [{"Id": FID, "Status": "InSync", "Writes": 0}]}}


class Sequence(unittest.TestCase):
    def setUp(self):
        self.s = Server()
        s = self.s
        api.snapshot, api.get, api.request = s.snapshot, s.get, s.request
        api.save = lambda name, value: s.files.__setitem__(name, value) or name
        api.load = lambda name: s.files[name]
        api.libraries = lambda: []
        api.saver_summary = lambda f: {}
        api.plugins = lambda: [("Franchise Organizer", "0.3.0.0", "Active")]
        api.items = lambda **q: ([{"Id": CID, "Name": api.NAME}] if s.franchise else []) + [{"Id": "oth", "Name": "Other"}]
        api.find_series = lambda folder: {"/a": A, "/b": B}[folder]
        api.viewer = lambda: "admin"
        api.count = lambda kind, user: s.counts()[kind]
        class Page:
            status = 200

            def read(self):
                return b"FranchiseOrganizer/Client/main.js"
        api.urllib.request.urlopen = lambda *a, **k: Page()
        s.files["created.json"] = {"Franchise": {"Id": FID, "CollectionId": CID}}

    def run_command(self, fn, *args):
        with contextlib.redirect_stdout(io.StringIO()) as out:
            try:
                fn(*args)
                code = 0
            except SystemExit as e:
                code = e.code
        return code, out.getvalue()

    def baseline(self):
        self.assertEqual(self.run_command(api.baseline, ["/a", "/b"])[0], 0)

    def test_pre_install_baseline_expects_one_added_collection(self):
        self.baseline()                      # before the franchise existed
        self.s.franchise = True
        self.assertEqual(self.run_command(api.verify)[0], 0)
        self.assertEqual(self.run_command(api.verify_upgrade, ["0.3.0.0"])[0], 0)

    def test_post_install_baseline_expects_identical_collections_and_counts(self):
        """The production sequence that produced the false failures."""
        self.baseline()
        self.s.franchise = True
        self.baseline()                      # procedure step 4
        code, out = self.run_command(api.verify)
        self.assertEqual(code, 0, out)
        code, out = self.run_command(api.verify_upgrade, ["0.3.0.0"])
        self.assertEqual(code, 0, out)

    def test_post_install_baseline_still_catches_real_problems(self):
        self.baseline()
        self.s.franchise = True
        self.baseline()
        self.s.collections_backup = self.s.collections
        # A duplicate playable item shows up in the counts.
        counts = self.s.counts
        self.s.counts = lambda: {**counts(), "Episode": 41}
        self.assertEqual(self.run_command(api.verify)[0], 1)
        self.s.counts = counts
        # An unrelated collection changed.
        original = self.s.collections
        self.s.collections = lambda: {**original(), "oth": {**OTHER["oth"], "members": []}}
        self.assertEqual(self.run_command(api.verify)[0], 1)

    def test_pre_install_baseline_still_catches_a_missing_franchise_collection(self):
        self.baseline()
        self.s.franchise = True
        original = self.s.counts
        self.s.counts = lambda: {**original(), "BoxSet": 1}   # the added collection is not counted
        self.assertEqual(self.run_command(api.verify)[0], 1)


if __name__ == "__main__":
    unittest.main()
