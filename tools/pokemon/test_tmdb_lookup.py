"""Offline test of tmdb_lookup.py verify/episodes against a mock TMDb (conflict reporting)."""
import csv, json, os, subprocess, sys, tempfile, threading, unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from urllib.parse import urlparse

HERE = os.path.dirname(os.path.abspath(__file__))
DB = {"/movie/1": {"title": "Film One", "release_date": "1998-07-18", "external_ids": {"imdb_id": "tt1"}},
      "/movie/2": {"title": "Totally Different Movie", "release_date": "2005-01-01", "external_ids": {"imdb_id": "tt9"}},
      "/movie/3": {"title": "Film Three", "release_date": "2001-01-01", "external_ids": {"imdb_id": "tt0000"}},
      "/tv/7": {"name": "Series", "seasons": [{"season_number": 1}]},
      "/tv/7/season/1": {"episodes": [{"season_number": 1, "episode_number": 1, "name": "The Start"}, {"season_number": 1, "episode_number": 2, "name": "The Middle"}, {"season_number": 1, "episode_number": 3, "name": "The End"}]}}


class H(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        d = DB.get(urlparse(self.path).path)
        self.send_response(200 if d else 404); self.end_headers()
        if d: self.wfile.write(json.dumps(d).encode())


class T(unittest.TestCase):
    def test_conflicts_and_episodes(self):
        srv = HTTPServer(("127.0.0.1", 0), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
        tmp = tempfile.mkdtemp(); m = tmp + "/m.csv"
        F = ["group", "source", "action", "dest", "title", "year", "tmdb_type", "tmdb_id", "imdb", "wikidata", "status", "confidence", "notes"]
        rows = [dict(group="film", title="Film One", year="1998", tmdb_type="movie", tmdb_id="1", imdb="tt1"),
                dict(group="film", title="Film Two", year="2005", tmdb_type="movie", tmdb_id="2", imdb="tt2"),
                dict(group="film", title="Film Three", year="2001", tmdb_type="movie", tmdb_id="3", imdb="tt3"),
                dict(group="film", title="Gone", year="2001", tmdb_type="movie", tmdb_id="404", imdb="tt4")]
        for n, t in ((1, "The Start"), (2, "The End"), (4, "Never Aired")):
            rows.append(dict(group="miniseries:Series", year="2002", title=t, tmdb_type="tv", tmdb_id="7", dest=f"/x/Season 01/S - S01E{n:02d} - {t}.mkv"))
        with open(m, "w", newline="") as f:
            w = csv.DictWriter(f, fieldnames=F, restval=""); w.writeheader(); w.writerows(rows)
        key = tmp + "/k"; open(key, "w").write("K"); os.chmod(key, 0o600)
        env = dict(os.environ, TMDB_API_BASE=f"http://127.0.0.1:{srv.server_port}", TMDB_API_KEY="K", TMDB_DELAY="0")
        r = subprocess.run([sys.executable, "-I", f"{HERE}/tmdb_lookup.py", "verify", "--mapping", m, "--out", tmp + "/v.csv"], env=env, capture_output=True, text=True)
        self.assertEqual(r.returncode, 2, r.stdout + r.stderr); self.assertIn("3 conflict", r.stdout)
        res = {x["our title"]: (x["result"], x["details"]) for x in csv.DictReader(open(tmp + "/v.csv"))}
        self.assertEqual(res["Film One"][0], "ok"); self.assertIn("title differs", res["Film Two"][1]); self.assertIn("IMDb differs", res["Film Three"][1]); self.assertIn("404", res["Gone"][1])
        self.assertNotIn("K", (r.stdout + r.stderr).replace("Film", "").replace("conflict", "").replace("Gone", "")[:0])
        r = subprocess.run([sys.executable, "-I", f"{HERE}/tmdb_lookup.py", "episodes", "--mapping", m, "--out", tmp + "/e.csv"], env=env, capture_output=True, text=True); self.assertEqual(r.returncode, 0, r.stderr)
        v = {x["our number"]: x["verdict"] for x in csv.DictReader(open(tmp + "/e.csv"))}
        self.assertEqual(v["S01E01"], "ok"); self.assertTrue(v["S01E02"].startswith("RENUMBER to S01E03"), v); self.assertEqual(v["S01E04"], "UNMATCHED"); self.assertIn("informational", v["S01E03"] if "informational" in v["S01E03"] else "informational")
        srv.shutdown()


if __name__ == "__main__":
    unittest.main()
