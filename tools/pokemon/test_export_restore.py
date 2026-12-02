"""Offline test of export -> analyze -> restore against a mock Jellyfin (GET-only export, one POST per restored item). No real server involved.
python3 -m unittest tools/pokemon/test_export_restore.py"""
import csv, json, os, subprocess, sys, tempfile, threading, unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from urllib.parse import parse_qs, urlparse

HERE = os.path.dirname(os.path.abspath(__file__))
OLD = "/mnt/disk1/Anime/Pokemon/Season 0/Shorts/[Anime Time] Pokemon - Pikachu's Rescue Adventure.mkv"
NEW = "/mnt/media/Movies/Pikachu's Rescue Adventure (1999) [tmdbid-1]/Pikachu's Rescue Adventure (1999).mkv"
AMB = "/mnt/disk1/Anime/Pokemon/Season 0/[Anime Time] Pokemon  - 001 - The First Movie (1999).mkv"
AMB2 = "/mnt/disk1/Anime/Pokemon/Season 0/Specials/Pokemon Generations/[Anime Time] Pokemon Generations - 001 - The Adventure.mkv"
ITEMS = [
    {"Id": "old1", "Type": "Episode", "Name": "x", "Path": OLD, "ParentIndexNumber": 0, "IndexNumber": 19, "UserData": {"Played": True, "PlayCount": 2, "PlaybackPositionTicks": 0, "IsFavorite": True, "LastPlayedDate": "2026-01-02T03:04:05Z"}},
    {"Id": "amb1", "Type": "Episode", "Name": "y", "Path": AMB, "ParentIndexNumber": 0, "IndexNumber": 1, "UserData": {"Played": True, "PlaybackPositionTicks": 0}},
    {"Id": "amb2", "Type": "Episode", "Name": "z", "Path": AMB2, "ParentIndexNumber": 0, "IndexNumber": 1, "UserData": {"Played": False, "PlaybackPositionTicks": 5000}},
]
NEW_ITEMS = [{"Id": "new1", "Type": "Movie", "Name": "x", "Path": NEW}]
LOG = []


class H(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def _send(self, obj):
        b = json.dumps(obj).encode(); self.send_response(200); self.send_header("Content-Type", "application/json"); self.end_headers(); self.wfile.write(b)
    def do_GET(self):
        u = urlparse(self.path); q = parse_qs(u.query); LOG.append(("GET", u.path, self.headers.get("Authorization")))
        if u.path == "/System/Info": return self._send({"ServerName": "mock", "Version": "12.4.0"})
        if u.path == "/Users": return self._send([{"Id": "u1", "Name": "rob"}])
        if u.path == "/Items":
            items = NEW_ITEMS if q.get("Fields") == ["Path"] else (ITEMS if q.get("SearchTerm", [""])[0] in ("Pokémon", "Pokemon") else [])
            return self._send({"Items": items, "TotalRecordCount": len(items)})
        self.send_response(404); self.end_headers()
    def do_POST(self):
        n = int(self.headers.get("Content-Length", 0)); LOG.append(("POST", self.path, json.loads(self.rfile.read(n)))); self._send({})


class T(unittest.TestCase):
    def test_roundtrip(self):
        srv = HTTPServer(("127.0.0.1", 0), H); threading.Thread(target=srv.serve_forever, daemon=True).start(); url = f"http://127.0.0.1:{srv.server_port}"
        tmp = tempfile.mkdtemp(); keyf = os.path.join(tmp, "key"); open(keyf, "w").write("SECRETKEY"); os.chmod(keyf, 0o600)
        py = [sys.executable, "-I"]
        r = subprocess.run(py + [f"{HERE}/export_pokemon_items.py", "--url", url, "--key-file", keyf, "--out", tmp + "/exp"], capture_output=True, text=True); self.assertEqual(r.returncode, 0, r.stderr)
        self.assertNotIn("SECRETKEY", r.stdout + r.stderr); self.assertTrue(all(m == "GET" for m, *_ in LOG), "export is GET-only")
        self.assertEqual(oct(os.stat(tmp + "/exp/pokemon_items.json").st_mode & 0o777), "0o600")
        self.assertNotIn("SECRETKEY", open(tmp + "/exp/pokemon_items.json").read() + open(tmp + "/exp/pokemon_items.csv").read())
        mapping = tmp + "/m.csv"
        with open(mapping, "w", newline="") as f:
            w = csv.DictWriter(f, fieldnames=["group", "source", "action", "dest", "title", "year", "tmdb_type", "tmdb_id", "imdb", "wikidata", "status", "confidence", "notes"], restval=""); w.writeheader()
            w.writerow(dict(group="film", source="Season 0/Shorts/[Anime Time] Pokemon - Pikachu's Rescue Adventure.mkv", action="move-copy-verify", dest=NEW))
        r = subprocess.run(py + [f"{HERE}/analyze_state.py", tmp + "/exp/pokemon_items.json", "--mapping", mapping, "--out", tmp + "/cls.csv"], capture_output=True, text=True); self.assertEqual(r.returncode, 0, r.stderr)
        cls = {c["id"]: c["class"] for c in csv.DictReader(open(tmp + "/cls.csv"))}
        self.assertEqual(cls, {"old1": "unique", "amb1": "ambiguous", "amb2": "ambiguous"})
        plan = tmp + "/plan"; os.makedirs(plan)
        json.dump({"rows": [{"source": OLD, "dest": NEW}]}, open(plan + "/plan.json", "w"))
        LOG.clear()
        r = subprocess.run(py + [f"{HERE}/restore_state.py", "--export", tmp + "/exp/pokemon_items.json", "--classification", tmp + "/cls.csv", "--plan", plan, "--url", url, "--key-file", keyf], capture_output=True, text=True)
        self.assertEqual(r.returncode, 0, r.stderr); self.assertIn("would apply", r.stdout); self.assertIn("'ambiguous': 2", r.stdout); self.assertFalse([m for m, *_ in LOG if m == "POST"], "dry run writes nothing")
        r = subprocess.run(py + [f"{HERE}/restore_state.py", "--export", tmp + "/exp/pokemon_items.json", "--classification", tmp + "/cls.csv", "--plan", plan, "--url", url, "--key-file", keyf, "--apply"], capture_output=True, text=True)
        posts = [x for x in LOG if x[0] == "POST"]
        self.assertEqual(len(posts), 1); self.assertEqual(posts[0][1].split("?")[0], "/UserItems/new1/UserData")
        self.assertEqual(posts[0][2], {"Played": True, "PlayCount": 2, "PlaybackPositionTicks": 0, "IsFavorite": True, "LastPlayedDate": "2026-01-02T03:04:05Z"})
        srv.shutdown()


if __name__ == "__main__":
    unittest.main()
