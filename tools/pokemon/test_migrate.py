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
        self.files = {"film": os.path.join(self.src, "Season 0", "Film A.mkv"), "filmB": os.path.join(self.src, "Season 0", "Film B.mkv"), "ep": os.path.join(self.src, "Season 0", "Chron", "Chron - 004 - T.mkv")}
        for k, p in self.files.items():
            open(p, "wb").write(os.urandom(300000) + k.encode())
            open(p[:-4] + ".nfo", "w").write("<wrong/>"); open(p[:-4] + "-thumb.jpg", "wb").write(b"jpg")
        rows = [dict(group="film", source="Season 0/Film A.mkv", action="move-copy-verify", dest=f"{self.movies}/Film A (1998) [tmdbid-1]/Film A (1998).mkv", title="Film A", tmdb_type="movie", tmdb_id="1", status="verified"),
                dict(group="film", source="Season 0/Film B.mkv", action="move-copy-verify", dest=f"{self.movies}/Film B (1999) [tmdbid-3]/Film B (1999).mkv", title="Film B", tmdb_type="movie", tmdb_id="3", status="verified"),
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
        self.assertTrue(os.path.exists(self.files["filmB"]))
        self.assertTrue(os.path.exists(ep_dst) and not os.path.exists(self.files["ep"]), "same filesystem: renamed")
        self.assertEqual(run("verify", "--plan", self.plan).returncode, 0)
        self.assertTrue(os.path.exists(os.path.join(self.plan, "sidecars", "000", "Film A.nfo")), "sidecars archived")
        self.assertEqual(open(os.path.join(self.plan, "sidecars", "000", "Film A.nfo")).read(), "<wrong/>", "wrong NFO stays recoverable")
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

    def test_preflight_detects_drift(self):
        self.manifest("--hash"); open(os.path.join(self.src, "Season 0", "none.mkv"), "wb").write(b"held")
        pf = lambda: run("preflight", "--plan", self.plan, "--mapping", self.mapping)
        r = pf(); self.assertEqual(r.returncode, 0, r.stdout + r.stderr); self.assertIn("MANIFEST MATCHES", r.stdout)
        self.corrupt_in_place("filmB"); r = pf(); self.assertEqual(r.returncode, 1); self.assertIn("content differs", r.stdout)
        open(os.path.join(self.src, "Season 0", "New Film.mkv"), "wb").write(b"x"); r = pf(); self.assertIn("not in the plan or the hold list", r.stdout)

    def test_restrictive_umask_blocks_execute(self):
        sha = self.manifest("--hash")
        r = subprocess.run(["sh", "-c", f'umask 077; "{sys.executable}" -I "{MIG}" execute --plan "{self.plan}" --execute --confirm {sha}'], capture_output=True, text=True)
        self.assertNotEqual(r.returncode, 0); self.assertIn("umask", r.stderr); self.assertTrue(all(os.path.exists(p) for p in self.files.values())); self.assertFalse(os.path.exists(f"{self.movies}/Film A (1998) [tmdbid-1]"))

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


    # ------------------------------------------------------------ failure scenarios
    def corrupt_in_place(self, key):
        """Change content but keep size, mtime and inode, so only the sha256 can notice."""
        p = self.files[key]; st = os.stat(p)
        with open(p, "r+b") as f:
            f.seek(10); f.write(b"\x00\x01\x02\x03")
        os.utime(p, ns=(st.st_atime_ns, st.st_mtime_ns))

    def restore_bytes(self, key, original):
        p = self.files[key]; st = os.stat(p)
        with open(p, "r+b") as f:
            f.seek(0); f.write(original)
        os.utime(p, ns=(st.st_atime_ns, st.st_mtime_ns))

    def test_checksum_mismatch_midway_then_partial_rollback_then_resume(self):
        original_b = open(self.files["filmB"], "rb").read()
        sha = self.manifest("--hash")
        self.corrupt_in_place("filmB")
        dstA = f"{self.movies}/Film A (1998) [tmdbid-1]/Film A (1998).mkv"; dstB = f"{self.movies}/Film B (1999) [tmdbid-3]/Film B (1999).mkv"
        e = run("execute", "--plan", self.plan, "--execute", "--confirm", sha)
        self.assertNotEqual(e.returncode, 0); self.assertIn("checksum mismatch", e.stderr)
        self.assertTrue(os.path.exists(dstA), "film A finished before the failure"); self.assertFalse(os.path.exists(dstB)); self.assertFalse(os.path.exists(dstB + ".part"), "partial copy removed")
        self.assertTrue(all(os.path.exists(p) for p in self.files.values()), "no source was touched")
        self.assertTrue(os.path.exists(self.files["ep"]), "the rename row after the failure did not run")
        # fix the source and resume: film A is recognised as done and skipped, the rest completes
        self.restore_bytes("filmB", original_b)
        r = run("execute", "--plan", self.plan, "--execute", "--confirm", sha, "--resume"); self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertIn("1 rows already complete", r.stdout); self.assertEqual(run("verify", "--plan", self.plan).returncode, 0)
        # and the partial-state rollback path: corrupt again, fresh plan state
        self.assertEqual(run("rollback", "--plan", self.plan, "--execute").returncode, 0)
        self.assertFalse(os.path.exists(dstA) or os.path.exists(dstB))

    def test_partial_rollback_after_failure(self):
        sha = self.manifest("--hash"); self.corrupt_in_place("filmB")
        run("execute", "--plan", self.plan, "--execute", "--confirm", sha)
        r = run("rollback", "--plan", self.plan, "--execute"); self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertFalse(os.path.exists(f"{self.movies}/Film A (1998) [tmdbid-1]"), "directory made by the run is removed")
        self.assertTrue(all(os.path.exists(p) for p in self.files.values()))

    def test_killed_copy_leaves_part_file_rollback_removes_only_ours(self):
        sha = self.manifest("--hash")
        ours = f"{self.movies}/Film A (1998) [tmdbid-1]/Film A (1998).mkv.part"
        os.makedirs(os.path.dirname(ours)); open(ours, "wb").write(b"half")                     # as left by SIGKILL
        d = run("dry-run", "--plan", self.plan); self.assertIn("leftover partial copy", d.stdout); self.assertEqual(d.returncode, 1)
        e = run("execute", "--plan", self.plan, "--execute", "--confirm", sha); self.assertNotEqual(e.returncode, 0)   # refuses to run over it
        self.assertEqual(open(ours, "rb").read(), b"half", "a foreign .part file is never deleted")
        os.unlink(ours)
        # a journaled begin-copy without end: rollback removes exactly that file
        with open(os.path.join(self.plan, "journal.jsonl"), "a") as j:
            os.makedirs(os.path.dirname(ours), exist_ok=True); open(ours, "wb").write(b"half"); j.write(json.dumps({"op": "begin-copy", "source": self.files["film"], "part": ours}) + "\n")
        r = run("rollback", "--plan", self.plan, "--execute"); self.assertEqual(r.returncode, 0, r.stdout + r.stderr); self.assertFalse(os.path.exists(ours))

    def inproc(self, *argv, free=None):
        import importlib.util
        from unittest import mock
        spec = importlib.util.spec_from_file_location("migrate_mod", MIG); mod = importlib.util.module_from_spec(spec); spec.loader.exec_module(mod)
        out = []
        patches = [mock.patch.object(sys, "argv", ["migrate.py", *argv]), mock.patch("builtins.print", lambda *a, **k: out.append(" ".join(map(str, a))))]
        if free is not None:
            patches.append(mock.patch.object(mod.shutil, "disk_usage", lambda p: shutil._ntuple_diskusage(10 ** 13, 10 ** 13 - free, free)))
        for p in patches: p.start()
        try:
            try: mod.main(); code = 0
            except SystemExit as e: code = e.code if isinstance(e.code, int) else (1 if e.code else 0); out.append(str(e.code))
        finally:
            for p in patches: p.stop()
        return code, "\n".join(out)

    def test_insufficient_space_blocks_execute_before_touching_anything(self):
        sha = self.manifest("--hash")
        code, out = self.inproc("dry-run", "--plan", self.plan, free=1 << 20); self.assertEqual(code, 1); self.assertIn("not enough free space", out)
        code, out = self.inproc("execute", "--plan", self.plan, "--execute", "--confirm", sha, free=1 << 20); self.assertNotEqual(code, 0)
        self.assertTrue(all(os.path.exists(p) for p in self.files.values())); self.assertFalse(os.path.exists(f"{self.movies}/Film A (1998) [tmdbid-1]"))

    def test_disk_full_during_copy_cleans_up(self):
        sha = self.manifest("--hash")
        import importlib.util
        from unittest import mock
        spec = importlib.util.spec_from_file_location("migrate_mod2", MIG); mod = importlib.util.module_from_spec(spec); spec.loader.exec_module(mod)
        dst = f"{self.movies}/Film A (1998) [tmdbid-1]/Film A (1998).mkv"; os.makedirs(os.path.dirname(dst))
        with mock.patch.object(mod.os, "fsync", side_effect=OSError(28, "No space left on device")):
            with self.assertRaises(OSError): mod.copy_verified(self.files["film"], dst, self.hashes["film"], os.path.getsize(self.files["film"]))
        self.assertFalse(os.path.exists(dst) or os.path.exists(dst + ".part"))

    def test_destination_appearing_after_the_dry_run_blocks_execute(self):
        sha = self.manifest("--hash"); self.assertEqual(run("dry-run", "--plan", self.plan).returncode, 0)
        dst = f"{self.movies}/Film B (1999) [tmdbid-3]/Film B (1999).mkv"; os.makedirs(os.path.dirname(dst)); open(dst, "w").write("precious")
        e = run("execute", "--plan", self.plan, "--execute", "--confirm", sha); self.assertNotEqual(e.returncode, 0)
        self.assertEqual(open(dst).read(), "precious"); self.assertFalse(os.path.exists(f"{self.movies}/Film A (1998) [tmdbid-1]"), "nothing ran")

    def test_rollback_refuses_to_delete_a_modified_copy_but_continues(self):
        sha = self.manifest("--hash"); run("execute", "--plan", self.plan, "--execute", "--confirm", sha)
        dstA = f"{self.movies}/Film A (1998) [tmdbid-1]/Film A (1998).mkv"; dstB = f"{self.movies}/Film B (1999) [tmdbid-3]/Film B (1999).mkv"
        open(dstB, "ab").write(b"user edit")
        r = run("rollback", "--plan", self.plan, "--execute"); self.assertEqual(r.returncode, 1); self.assertIn("SKIPPED", r.stdout)
        self.assertTrue(os.path.exists(dstB), "modified file kept"); self.assertFalse(os.path.exists(dstA), "the rest was still rolled back"); self.assertTrue(os.path.exists(self.files["ep"]))

    def test_finalize_never_removes_a_source_whose_copy_is_bad(self):
        sha = self.manifest("--hash"); run("execute", "--plan", self.plan, "--execute", "--confirm", sha)
        dstA = f"{self.movies}/Film A (1998) [tmdbid-1]/Film A (1998).mkv"; open(dstA, "ab").write(b"x")
        f = run("finalize", "--plan", self.plan, "--execute", "--confirm", sha); self.assertNotEqual(f.returncode, 0); self.assertTrue(os.path.exists(self.files["film"]))

    def test_verify_detects_corrupt_destination_and_archive(self):
        sha = self.manifest("--hash"); run("execute", "--plan", self.plan, "--execute", "--confirm", sha)
        self.assertEqual(run("verify", "--plan", self.plan).returncode, 0)
        os.unlink(os.path.join(self.plan, "sidecars", "000", "Film A.nfo"))
        v = run("verify", "--plan", self.plan); self.assertEqual(v.returncode, 1); self.assertIn("ARCHIVE", v.stdout)

    def test_unwritable_destination_root(self):
        if os.geteuid() == 0: self.skipTest("root ignores permissions")
        self.manifest("--hash"); os.chmod(self.anime, 0o500)
        try:
            d = run("dry-run", "--plan", self.plan); self.assertEqual(d.returncode, 1); self.assertIn("not writable", d.stdout)
        finally: os.chmod(self.anime, 0o700)

    # ------------------------------------------------------------ sidecars, subtitles, chapters
    def test_subtitles_artwork_and_chapters_are_preserved(self):
        if not shutil.which("ffmpeg"): self.skipTest("ffmpeg missing")
        film = self.files["film"]; d = os.path.dirname(film)
        with open(os.path.join(self.base, "ch.txt"), "w") as f:
            f.write(";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=1000\ntitle=One\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=1000\nEND=2000\ntitle=Credits\n")
        with open(os.path.join(self.base, "s.srt"), "w") as f: f.write("1\n00:00:00,000 --> 00:00:01,000\nhello\n")
        r = subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc=d=2:s=64x64:r=5", "-f", "lavfi", "-i", "sine=d=2", "-i", os.path.join(self.base, "s.srt"), "-i", os.path.join(self.base, "ch.txt"),
                            "-map", "0", "-map", "1", "-map", "2", "-map_metadata", "3", "-c:v", "libx264", "-c:a", "aac", "-c:s", "srt", film], capture_output=True, text=True)
        if r.returncode: self.skipTest("ffmpeg could not build the test file: " + r.stderr[:200])
        for name in ("Film A.en.srt", "Film A.en.forced.srt", "Film A-poster.jpg", "Film A-fanart.jpg", "Film A.chapters.xml"): open(os.path.join(d, name), "w").write(name)
        open(os.path.join(d, "Film A-B.mkv"), "wb").write(b"other video"); open(os.path.join(d, "Film A-B.nfo"), "w").write("belongs to the other video")
        sha = self.manifest("--hash")
        plan = json.load(open(os.path.join(self.plan, "plan.json"))); row = plan["rows"][0]
        names = sorted(os.path.basename(s["path"]) for s in row["sidecars"])
        self.assertEqual(names, ["Film A-fanart.jpg", "Film A-poster.jpg", "Film A-thumb.jpg", "Film A.chapters.xml", "Film A.en.forced.srt", "Film A.en.srt", "Film A.nfo"])
        self.assertEqual((row["media"]["subtitle"], row["media"]["chapters"]), (1, 2), "embedded subtitle and chapters recorded")
        self.assertEqual(run("execute", "--plan", self.plan, "--execute", "--confirm", sha).returncode, 0)
        v = run("verify", "--plan", self.plan); self.assertEqual(v.returncode, 0, v.stdout)
        self.assertTrue(os.path.exists(os.path.join(self.plan, "sidecars", "000", "Film A.en.forced.srt")))


if __name__ == "__main__":
    unittest.main()
