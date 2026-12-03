"""Offline test of postcheck.py against a mock Jellyfin."""
import csv, json, os, subprocess, sys, tempfile, threading, unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from urllib.parse import parse_qs, urlparse

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = "/mnt/disk1/Anime/Pokemon/Season 0/Film.mkv"; DST = "/mnt/media/Movies/Film (1998) [tmdbid-1]/Film (1998).mkv"
EPD = "/mnt/disk1/Anime/Ser (2002) [tmdbid-7]/Season 01/Ser - S01E02 - T.mkv"; EPS = "/mnt/disk1/Anime/Pokemon/Season 0/Chron/T.mkv"
HELD = "/mnt/disk1/Anime/Pokemon/Season 0/held.mkv"
STATE = {"movie_tmdb": "1", "ep_no": 2, "pos": 100, "held": True}


class H(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        u = urlparse(self.path); q = parse_qs(u.query); kind = q.get("IncludeItemTypes", [""])[0]; items = []
        if u.path == "/Users": items = None; body = [{"Id": "u1", "Name": "rob"}]
        elif u.path == "/System/Info": items = None; body = {}
        elif kind == "Movie": items = [{"Id": "m1", "Type": "Movie", "Path": DST, "ProviderIds": {"Tmdb": STATE["movie_tmdb"]}}]
        elif kind == "Series": items = [{"Id": "s1", "Type": "Series", "Path": "/mnt/disk1/Anime/Ser (2002) [tmdbid-7]", "ProviderIds": {"Tmdb": "7"}}]
        elif kind == "Episode":
            items = [{"Id": "e1", "Type": "Episode", "Path": EPD, "SeriesId": "s1", "ParentIndexNumber": 1, "IndexNumber": STATE["ep_no"], "ProviderIds": {}},
                     {"Id": "main", "Type": "Episode", "Path": "/mnt/disk1/Anime/Pokemon/Season 1/x.mkv", "UserData": {"Played": False, "PlayCount": 1, "PlaybackPositionTicks": STATE["pos"]}}]
            if STATE["held"]: items.append({"Id": "h", "Type": "Episode", "Path": HELD})
        if items is not None: body = {"Items": items, "TotalRecordCount": len(items)}
        b = json.dumps(body).encode(); self.send_response(200); self.end_headers(); self.wfile.write(b)


class T(unittest.TestCase):
    def run_check(self, **state):
        STATE.update(movie_tmdb="1", ep_no=2, pos=100, held=True); STATE.update(state)
        srv = HTTPServer(("127.0.0.1", 0), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
        tmp = tempfile.mkdtemp(); os.makedirs(tmp + "/plan"); key = tmp + "/k"; open(key, "w").write("K"); os.chmod(key, 0o600)
        json.dump({"source_root": "/mnt/disk1/Anime/Pokemon", "rows": [{"source": SRC, "dest": DST, "tmdb_type": "movie", "tmdb_id": "1"}, {"source": EPS, "dest": EPD, "tmdb_type": "tv", "tmdb_id": "7"}]}, open(tmp + "/plan/plan.json", "w"))
        with open(tmp + "/m.csv", "w", newline="") as f:
            w = csv.DictWriter(f, fieldnames=["source", "action"]); w.writeheader(); w.writerow({"source": "Season 0/held.mkv", "action": "hold"})
        json.dump({"users": {"u1": {"name": "rob", "items": [{"Id": "h", "Path": HELD}, {"Id": "main", "Name": "Porygon", "UserData": {"Played": False, "PlayCount": 1, "PlaybackPositionTicks": 100}}]}}}, open(tmp + "/ex.json", "w"))
        r = subprocess.run([sys.executable, "-I", f"{HERE}/postcheck.py", "--plan", tmp + "/plan", "--mapping", tmp + "/m.csv", "--export", tmp + "/ex.json", "--url", f"http://127.0.0.1:{srv.server_port}", "--key-file", key, "--sources-removed"], capture_output=True, text=True)
        srv.shutdown(); return r

    def test_pass(self):
        r = self.run_check(); self.assertEqual(r.returncode, 0, r.stdout + r.stderr); self.assertIn("ALL CHECKS PASSED", r.stdout)

    def test_failures_detected(self):
        for st, needle in ((dict(movie_tmdb="999"), "tmdb=999"), (dict(ep_no=5), "season/episode=1/5"), (dict(pos=7), "playback record unchanged"), (dict(held=False), "held files")):
            r = self.run_check(**st); self.assertEqual(r.returncode, 1, st); self.assertIn("FAIL", r.stdout); self.assertIn(needle, r.stdout)


if __name__ == "__main__":
    unittest.main()
