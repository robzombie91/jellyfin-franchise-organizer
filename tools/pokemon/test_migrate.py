"""Sandbox tests for migrate.py with synthetic files only (no real media): python3 -m unittest tools/pokemon/test_migrate.py
Cross-filesystem copies use /dev/shm (a different filesystem) when it exists."""
import csv, json, os, shutil, subprocess, sys, tempfile, unittest

HERE = os.path.dirname(os.path.abspath(__file__))
MIG = os.path.join(HERE, "migrate.py")
FIELDS = ["group", "source", "action", "dest", "title", "year", "tmdb_type", "tmdb_id", "imdb", "wikidata", "status", "confidence", "notes"]


def run(*args):
    return subprocess.run([sys.executable, "-I", MIG, *args], capture_output=True, text=True)


class Sandbox(unittest.TestCase):
    def setUp(self):
        self.base = tempfile.mkdtemp()
        self.other = tempfile.mkdtemp(dir="/dev/shm") if os.path.isdir("/dev/shm") else tempfile.mkdtemp()
        self.src = os.path.join(self.base, "Pokemon"); self.anime = os.path.join(self.base, "Anime"); self.movies = os.path.join(self.other, "Movies")
        os.makedirs(os.path.join(self.src, "Season 0", "Chron")); os.makedirs(self.anime); os.makedirs(self.movies)
        self.files = {"film": os.path.join(self.src, "Season 0", "Film A.mkv"), "ep": os.path.join(self.src, "Season 0", "Chron", "Chron - 004 - T.mkv")}
        for k, p in self.files.items():
            open(p, "wb").write(os.urandom(300000) + k.encode())
            open(p[:-4] + ".nfo", "w").write("<wrong/>"); open(p[:-4] + "-thumb.jpg", "wb").write(b"jpg")
        rows = [dict(group="film", source="Season 0/Film A.mkv", action="move-copy-verify", dest=f"{self.movies}/Film A (1998) [tmdbid-1]/Film A (1998).mkv", title="Film A", tmdb_type="movie", tmdb_id="1", status="verified"),
                dict(group="miniseries:Chron", source="Season 0/Chron/Chron - 004 - T.mkv", action="move-rename", dest=f"{self.anime}/Chron (2002) [tmdbid-2]/Season 01/Chron - S01E04 - T.mkv", title="T", tmdb_type="tv", tmdb_id="2", status="x"),
                dict(group="unresolved", source="Season 0/none.mkv", action="hold", dest="", title="x", status="needs-lookup")]
        self.mapping = os.path.join(self.base, "mapping.csv")
        with open(self.mapping, "w", newline="") as f:
            w = csv.DictWriter(f, fieldnames=FIELDS, restval=""); w.writeheader(); w.writerows(rows)
        self.plan = os.path.join(self.base, "plan")
        self.hashes = {k: __import__("hashlib").sha256(open(p, "rb").read()).hexdigest() for k, p in self.files.items()}

    def tearDown(self):
        shutil.rmtree(self.base, ignore_errors=True); shutil.rmtree(self.other, ignore_errors=True)

    def manifest(self, *extra):
        r = run("manifest", "--mapping", self.mapping, "--out", self.plan, "--source-root", self.src, "--dest-root", self.movies, "--dest-root", self.anime, *extra)
        self.assertEqual(r.returncode, 0, r.stderr + r.stdout)
        return json.load(open(os.path.join(self.plan, "plan.json")))["plan_sha256"]

    def test_full_cycle_and_rollback(self):
        sha = self.manifest("--hash")
        d = run("dry-run", "--plan", self.plan); self.assertEqual(d.returncode, 0, d.stdout + d.stderr)
        self.assertIn("copy", d.stdout); self.assertIn("rename", d.stdout)
        self.assertTrue(all(os.path.exists(p) for p in self.files.values()), "dry-run must not touch anything")
        self.assertNotEqual(run("execute", "--plan", self.plan).returncode, 0)                       # needs --execute
        self.assertNotEqual(run("execute", "--plan", self.plan, "--execute", "--confirm", "bad").returncode, 0)
        e = run("execute", "--plan", self.plan, "--execute", "--confirm", sha); self.assertEqual(e.returncode, 0, e.stdout + e.stderr)
        film_dst = f"{self.movies}/Film A (1998) [tmdbid-1]/Film A (1998).mkv"; ep_dst = f"{self.anime}/Chron (2002) [tmdbid-2]/Season 01/Chron - S01E04 - T.mkv"
        self.assertTrue(os.path.exists(film_dst) and os.path.exists(self.files["film"]), "copy leaves the source")
        self.assertTrue(os.path.exists(ep_dst) and not os.path.exists(self.files["ep"]), "same filesystem: renamed")
        self.assertEqual(run("verify", "--plan", self.plan).returncode, 0)
        self.assertTrue(os.path.exists(os.path.join(self.plan, "sidecars", "000", "Film A.nfo")), "sidecars archived")
        self.assertTrue(os.path.exists(self.files["film"][:-4] + ".nfo"), "sidecars are not moved")
        # rollback before finalize: copy deleted, rename undone
        r = run("rollback", "--plan", self.plan, "--execute"); self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertFalse(os.path.exists(film_dst)); self.assertTrue(os.path.exists(self.files["ep"]))
        self.assertFalse(os.path.isdir(os.path.dirname(film_dst)), "directories created by the run are removed")
        # again, finalize, then rollback copies back
        self.assertEqual(run("execute", "--plan", self.plan, "--execute", "--confirm", sha).returncode, 0)
        f = run("finalize", "--plan", self.plan, "--execute", "--confirm", sha); self.assertEqual(f.returncode, 0, f.stdout + f.stderr)
        self.assertFalse(os.path.exists(self.files["film"]))
        r = run("rollback", "--plan", self.plan, "--execute"); self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        for k, p in self.files.items():
            self.assertEqual(__import__("hashlib").sha256(open(p, "rb").read()).hexdigest(), self.hashes[k])
        self.assertFalse(os.path.exists(film_dst))

    def test_refuses_to_overwrite(self):
        self.manifest("--hash")
        dst = f"{self.movies}/Film A (1998) [tmdbid-1]/Film A (1998).mkv"
        os.makedirs(os.path.dirname(dst)); open(dst, "w").write("precious")
        d = run("dry-run", "--plan", self.plan); self.assertEqual(d.returncode, 1); self.assertIn("DESTINATION EXISTS", d.stdout)
        self.assertEqual(open(dst).read(), "precious")

    def test_case_variant_and_changed_source_detected(self):
        self.manifest("--hash")
        os.makedirs(f"{self.movies}/Film A (1998) [tmdbid-1]"); open(f"{self.movies}/Film A (1998) [tmdbid-1]/film a (1998).mkv", "w").write("x")
        self.assertIn("case-variant", run("dry-run", "--plan", self.plan).stdout)
        open(self.files["ep"], "ab").write(b"changed")
        self.assertIn("source changed", run("dry-run", "--plan", self.plan).stdout)

    def test_tampered_plan_and_missing_hash(self):
        self.manifest()                                           # no --hash
        e = run("execute", "--plan", self.plan, "--execute", "--confirm", json.load(open(os.path.join(self.plan, "plan.json")))["plan_sha256"])
        self.assertNotEqual(e.returncode, 0); self.assertIn("--hash", e.stderr + e.stdout)
        p = json.load(open(os.path.join(self.plan, "plan.json"))); p["rows"][0]["dest"] = "/etc/evil.mkv"
        json.dump(p, open(os.path.join(self.plan, "plan.json"), "w"))
        self.assertIn("modified", run("dry-run", "--plan", self.plan).stderr)

    def test_destination_outside_roots_rejected(self):
        self.manifest("--hash")
        r = run("manifest", "--mapping", self.mapping, "--out", self.plan + "2", "--source-root", self.src, "--dest-root", "/nonexistent-root")
        self.assertEqual(r.returncode, 0)
        d = run("dry-run", "--plan", self.plan + "2"); self.assertEqual(d.returncode, 1); self.assertIn("outside the allowed roots", d.stdout)


if __name__ == "__main__":
    unittest.main()
