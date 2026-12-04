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


class MultiFranchise(unittest.TestCase):
    """config-baseline / config-verify derive everything from the live server: three franchises (as in production: Dragon Ball, Pokémon,
    Digimon), different sizes and non-default settings, no fixed counts."""
    def setUp(self):
        self.files = {}
        self.docs = {f"f{i}": {"Id": f"f{i}", "Name": n, "CollectionId": f"c{i}", "Revision": f"r{i}", "Views": [{"Id": "v"}],
                               "Sources": [{"Status": "Resolved", "ItemId": f"s{i}{j}"} for j in range(k)]}
                     for i, (n, k) in enumerate((("Dragon Ball", 2), ("Pokémon", 38), ("Digimon", 5)))}
        self.pres = {"f0": {"ShowInLibrary": True, "HideOriginals": False}, "f1": {"ShowInLibrary": True, "HideOriginals": True, "Description": "d"},
                     "f2": {"ShowInLibrary": True, "HideOriginals": False}}
        self.version = "0.3.1.1"
        self.userdata = {"u": {"e1": {"Played": True, "PlaybackPositionTicks": 0}}}
        self.reports = lambda: [{"Id": i, "Status": "InSync", "Writes": 0} for i in self.docs]
        api.get = self.get
        api.request = lambda *a, **k: {"Report": {"Franchises": self.reports()}}
        api.snapshot = lambda ids: {"media": {i: {"n": 1} for i in ids}, "userData": json_copy(self.userdata), "playback": {"e": [1]},
                                    "collections": {f"c{i}": {"members": [1]} for i in range(3)}, "counts": {"Series": 45}, "visible": {"u": {"series": ids}}}
        api.save = lambda name, value: self.files.__setitem__(name, value) or name
        api.load = lambda name: self.files[name]
        api.libraries = lambda: []
        api.saver_summary = lambda f: {}
        api.plugins = lambda: [("Franchise Organizer", self.version, "Active")]

        outer = self

        class Page:
            status = 200
            def __init__(self, url): self.url = url
            def read(self):
                if self.url.endswith("library.js"):
                    return b"LibraryEntries" + (b" NavigateNextIcon" if outer.version >= "0.3.2.1" else b"") + (b" requestSortNames" if outer.version >= "0.3.2.2" else b"")
                if self.url.endswith("order.js"): return (b"export function placement" if outer.version >= "0.3.2.1" else b"x") + (b" sortKeyOf" if outer.version >= "0.3.2.2" else b"")
                if self.url.endswith("editor.js"): return b"search_" if outer.version >= "0.3.2.1" else b"x"
                return b"FranchiseOrganizer/Client/main.js"
        api.urllib.request.urlopen = lambda url, *a, **k: Page(url)
        # the focused state: two collections, one user, a sampled episode per franchise
        self.fo_items = {"BoxSet": [{"Id": "c0"}, {"Id": "c1"}, {"Id": "c2"}]}
        api.viewer = lambda: "admin"
        def fake_items(**q):
            if q.get("IncludeItemTypes") == "BoxSet": return self.fo_items["BoxSet"]
            if "ParentId" in q and q["ParentId"].startswith("c"): return [{"Id": "m" + q["ParentId"]}]
            if q.get("IncludeItemTypes") in ("Series", "Movie"): return [{"Id": "s1"}]
            if q.get("IncludeItemTypes") == "Episode": return [{"Id": "ep" + q["ParentId"]}]
            return [{"Id": i, "Type": "Episode", "UserData": {"Played": self.userdata["u"]["e1"]["Played"]}} for i in q["Ids"].split(",")]
        api.items = fake_items

    def get(self, path):
        if path == "/Users": return [{"Id": "u"}]
        if "/PlaybackInfo" in path: return {"MediaSources": [{"Id": "ms", "Path": "/p/" + path.split("/")[2], "Size": 1, "Container": "mkv"}]}
        if path.endswith("/Admin/Franchises"):
            return {"TotalRecordCount": len(self.docs), "Items": [{"Id": i} for i in self.docs]}
        fid = path.split("/Franchises/")[1].split("/")[0]
        return self.pres[fid] if path.endswith("/Presentation") else self.docs[fid]

    def run_command(self, fn, *args):
        with contextlib.redirect_stdout(io.StringIO()) as out:
            try:
                fn(*args); code = 0
            except SystemExit as e:
                code = e.code
        return code, out.getvalue()

    def test_any_number_of_franchises_and_settings_pass_after_a_pure_upgrade(self):
        self.assertEqual(self.run_command(api.config_baseline)[0], 0)
        self.version = "0.3.2.0"          # the upgrade adds DisplayLibraryIds = [] (automatic) to the presentation
        for p in self.pres.values():
            p["DisplayLibraryIds"] = []
        code, out = self.run_command(api.config_verify, ["0.3.2.0"])
        self.assertEqual(code, 0, out)
        self.assertIn("the same 3 franchise(s)", out)
        self.assertIn("automatic placement", out)

    def test_catches_each_kind_of_damage(self):
        cases = [("a franchise vanished", lambda: self.docs.pop("f2")),
                 ("a duplicate franchise appeared", lambda: (self.docs.update(f9={**self.docs["f0"], "Id": "f9"}), self.pres.update(f9=dict(self.pres["f0"])))),
                 ("a document changed", lambda: self.docs["f1"].update(Revision="r-other")),
                 ("hiding was reset", lambda: self.pres["f1"].update(HideOriginals=False)),
                 ("description lost", lambda: self.pres["f1"].pop("Description")),
                 ("automatic placement was replaced by a choice", lambda: self.pres["f0"].update(DisplayLibraryIds=["abc"])),
                 ("a watch state changed", lambda: self.userdata["u"]["e1"].update(Played=False)),
                 ("a source stopped resolving", lambda: self.docs["f1"]["Sources"][3].update(Status="Missing"))]
        for label, damage in cases:
            with self.subTest(label):
                self.setUp()
                self.run_command(api.config_baseline)
                self.version = "0.3.2.0"
                for p in self.pres.values():
                    p["DisplayLibraryIds"] = []
                damage()
                self.assertEqual(self.run_command(api.config_verify, ["0.3.2.0"])[0], 1, label)

    def test_display_set_allows_only_the_display_libraries_to_change(self):
        self.run_command(api.config_baseline)
        self.version = "0.3.2.0"
        for p in self.pres.values():
            p["DisplayLibraryIds"] = []
        self.pres["f1"]["DisplayLibraryIds"] = ["ABC-DEF"]
        self.assertEqual(self.run_command(api.config_verify, ["0.3.2.0"])[0], 1)
        self.assertEqual(self.run_command(api.config_verify, ["0.3.2.0", "--display-set"])[0], 0)
        self.pres["f1"]["HideOriginals"] = False
        self.assertEqual(self.run_command(api.config_verify, ["0.3.2.0", "--display-set"])[0], 1)

    def test_a_new_user_is_not_a_regression_but_a_changed_listing_is(self):
        visible = {"u": {"series": ["a"]}}
        self.snapshot_visible = visible
        original = api.snapshot
        api.snapshot = lambda ids: {**original(ids), "visible": json_copy(self.snapshot_visible)}
        self.run_command(api.config_baseline)
        self.version = "0.3.2.0"
        for p in self.pres.values():
            p["DisplayLibraryIds"] = []
        self.snapshot_visible = {**visible, "newuser": {"series": []}}
        self.assertEqual(self.run_command(api.config_verify, ["0.3.2.0"])[0], 0)
        self.snapshot_visible = {"u": {"series": []}}
        self.assertEqual(self.run_command(api.config_verify, ["0.3.2.0"])[0], 1)

    def test_focused_mode_passes_after_a_frontend_only_upgrade_and_catches_damage(self):
        self.run_command(api.config_baseline, ["--focused"])
        self.assertIn("config-baseline-focused.json", self.files)
        self.version = "0.3.2.1"
        for p in self.pres.values():
            p["DisplayLibraryIds"] = []
        code, out = self.run_command(api.config_verify, ["0.3.2.1", "--focused"])
        self.assertEqual(code, 0, out)
        self.assertIn("served library.js is the 0.3.2.1 script", out)
        self.assertIn("representative playback", out)
        for label, damage in (("a collection vanished", lambda: self.fo_items["BoxSet"].pop()), ("a duplicate collection", lambda: self.fo_items["BoxSet"].append({"Id": "c9"})),
                              ("a watch state changed", lambda: self.userdata["u"]["e1"].update(Played=False)), ("a document changed", lambda: self.docs["f1"].update(Revision="x"))):
            with self.subTest(label):
                self.setUp(); self.run_command(api.config_baseline, ["--focused"]); self.version = "0.3.2.1"
                for p in self.pres.values(): p["DisplayLibraryIds"] = []
                damage()
                self.assertEqual(self.run_command(api.config_verify, ["0.3.2.1", "--focused"])[0], 1, label)

    def test_a_stale_frontend_script_is_noticed(self):
        self.run_command(api.config_baseline, ["--focused"])
        self.version = "0.3.2.1"
        for p in self.pres.values(): p["DisplayLibraryIds"] = []
        self.version = "0.3.2.0"     # the plugin reports 0.3.2.1 but the served scripts are old: simulate through the fake page
        api.plugins = lambda: [("Franchise Organizer", "0.3.2.1", "Active")]
        self.assertEqual(self.run_command(api.config_verify, ["0.3.2.1", "--focused"])[0], 1)

    def test_upgrade_to_0322_and_rollback_to_0321_are_told_apart_by_their_scripts(self):
        self.run_command(api.config_baseline, ["--focused"])
        for p in self.pres.values(): p["DisplayLibraryIds"] = []
        self.version = "0.3.2.2"
        api.plugins = lambda: [("Franchise Organizer", "0.3.2.2", "Active")]
        code, out = self.run_command(api.config_verify, ["0.3.2.2", "--focused"])
        self.assertEqual(code, 0, out); self.assertIn("served library.js is the 0.3.2.2 script (requestSortNames)", out)
        self.version = "0.3.2.1"     # rolled back: 0.3.2.1 scripts served, plugin reports 0.3.2.1
        api.plugins = lambda: [("Franchise Organizer", "0.3.2.1", "Active")]
        code, out = self.run_command(api.config_verify, ["0.3.2.1", "--focused"])
        self.assertEqual(code, 0, out); self.assertIn("not the 0.3.2.2 script", out)
        api.plugins = lambda: [("Franchise Organizer", "0.3.2.2", "Active")]   # plugin 0.3.2.2 but old scripts served
        self.assertEqual(self.run_command(api.config_verify, ["0.3.2.2", "--focused"])[0], 1)

    def test_no_franchise_is_refused(self):
        self.docs.clear()
        self.assertNotEqual(self.run_command(api.config_baseline)[0], 0)


def json_copy(x):
    import json
    return json.loads(json.dumps(x))


if __name__ == "__main__":
    unittest.main()
