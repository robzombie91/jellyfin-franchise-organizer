# Pokémon audit and migration tooling (Phase 7.1)

Python 3 standard library only. Commands are written for **Fish** and run from the repository root (`cd ~/Projects/Jellyfin-Unified`). Nothing here touches media unless a step says `execute`/`finalize`/`rollback`, and those wait for a separate authorization.
Keys are stored in mode-600 files under `~/.config/jfu/` (never on a command line, in history, in logs or in Git); outputs go to `~/pokemon-export` and `~/pokemon-migration`, outside Git.

## Prerequisites (in this order)

### 1. Store the Jellyfin API key
Create it in Jellyfin: Dashboard → Advanced → API Keys → "+" (name `pokemon-export`). Then:
```fish
umask 077; mkdir -p ~/.config/jfu; read -s -g -P "Jellyfin API key: " K; printf '%s' $K > ~/.config/jfu/jellyfin-key; set -e K; chmod 600 ~/.config/jfu/jellyfin-key; umask 022; ls -l ~/.config/jfu/jellyfin-key
```
`read -s` does not echo, `printf` writes the value to the file only (it is not printed or logged), `set -e K` removes it from the shell. The listing should show `-rw-------`.

### 2. Export every Pokémon item with metadata, provider IDs, watched state and resume position (GET requests only)
```fish
python3 tools/pokemon/export_pokemon_items.py --url http://localhost:8096 --out ~/pokemon-export
```
Adjust `--url` if Jellyfin listens elsewhere. If Jellyfin sees the media under another path than `/mnt/disk1/Anime/Pokemon`, add `--path-prefix <that path>`. Writes `pokemon_items.json` (everything, per user) and `pokemon_items.csv` into `~/pokemon-export` (mode 600). Expect roughly 1,300 items per user; it prints the count.

### 3. Classify watched/resume records as unique, ambiguous or genuine (offline)
```fish
python3 tools/pokemon/analyze_state.py ~/pokemon-export/pokemon_items.json --mapping tools/pokemon/mapping.csv --out ~/pokemon-export/state_classification.csv
```
`unique` = restorable by verified identity; `ambiguous` = several files share one season/episode record, kept in the export and never assigned by guess; `genuine` = a real main-series episode that stays where it is. Keep `~/pokemon-export/` until the migration is finished.

### 4. Store the TMDb key (free account → Settings → API; the v3 key or the v4 read-access token both work)
```fish
umask 077; read -s -g -P "TMDb key or read-access token: " K; printf '%s' $K > ~/.config/jfu/tmdb-key; set -e K; chmod 600 ~/.config/jfu/tmdb-key; umask 022; ls -l ~/.config/jfu/tmdb-key
```
Delete both key files (and the Jellyfin API key in the dashboard) when you are done: `rm ~/.config/jfu/tmdb-key ~/.config/jfu/jellyfin-key`.

### 5. Verify the proposed movie and series IDs, and 7. report Wikidata-vs-TMDb conflicts
```fish
python3 tools/pokemon/tmdb_lookup.py verify --out ~/pokemon-export/review_verify.csv
```
Every ID in `mapping.csv` (Wikidata-sourced) is fetched from TMDb and compared on **title, year, IMDb ID and existence**. The console prints each conflict and the exit code is 2 if there are any; the CSV has one row per ID with `result` = `ok`, `ok (weak)` (TMDb has no IMDb ID to compare) or `CONFLICT`, and the reasons. Only public titles and numeric IDs are sent to TMDb. Check the two Victini rows by eye in the CSV (Black = 115223, White = 88557).
```fish
grep -E "CONFLICT|weak" ~/pokemon-export/review_verify.csv
```

### 6. Verify miniseries episode numbering
```fish
python3 tools/pokemon/tmdb_lookup.py episodes --out ~/pokemon-export/review_episodes.csv
```
Compares the numbers taken from file names (Chronicles, Origins, Generations, Concierge) with TMDb's season/episode lists: `ok`, `RENUMBER to SxxEyy` (the title matches another number), `UNMATCHED`, or `CHECK range` (multi-episode file), plus TMDb episodes with no file. It changes nothing; a renumbering means `mapping.csv` must be edited and the manifest regenerated, which I will do only after you have reviewed the results.

Optional, for the 19 held files: `python3 tools/pokemon/tmdb_lookup.py search --out ~/pokemon-export/review_candidates.csv`.

## Preventing library scans during the migration [DOC for the Jellyfin settings, not tested on your server]
Jellyfin has no global "pause scanning" switch, so every trigger has to be turned off, and written down first so it can be restored:
1. **Per library** (Anime, Movies, and any other library whose folders include `/mnt/disk1/Anime` or `/mnt/media/Movies`): Dashboard → Libraries → library → Manage Library/Settings → untick **Enable real time monitoring** → Save. This is what would otherwise notice files appearing and disappearing mid-copy.
2. **Scheduled scans**: Dashboard → Scheduled Tasks → **Scan Media Library** → note its triggers (screenshot), then delete or disable them. Check the other library-related tasks (e.g. metadata refresh, any Franchise Organizer task) and do the same.
3. **External triggers**: pause anything that calls Jellyfin's library-refresh API (Sonarr/Radarr "Connect → Jellyfin/Emby" notifications, Autoscan and similar), and do not press **Scan Library** / **Refresh Metadata** in any client during the run.
4. **Check**: Dashboard → Activity/Scheduled Tasks shows no running scan, and the three settings above are as intended; then, and only then, start `execute`.
5. **After `verify` passes** switch scanning back on deliberately: run one manual **Scan Library** (so the new items appear), check them, run `restore_state.py` (dry run, then `--apply`), then restore the triggers and real-time monitoring from your notes.
A scan that does run mid-copy would only see `*.mkv.part` files (not a video extension) or an incomplete rename set, but it could register the wrong paths or a temporary duplicate, hence the full pause.

## Confirming the manifest matches the filesystem (immediately before execution)
```fish
python3 tools/pokemon/migrate.py preflight --plan ~/pokemon-migration/plan
python3 tools/pokemon/migrate.py dry-run   --plan ~/pokemon-migration/plan
```
`preflight` re-reads every source file and sidecar (~105 GB, about 10 minutes), checks them against the manifest hashes, checks that `mapping.csv`, the plan and the source tree still agree (nothing added, removed or changed), and re-runs the safety checks (destinations free, space, permissions). It prints `MANIFEST MATCHES THE FILESYSTEM` or lists every difference. Read-only.

## Migration (only after separate authorization)
```fish
python3 tools/pokemon/migrate.py execute  --plan ~/pokemon-migration/plan --execute --confirm <plan sha256 printed by preflight> [--resume]
python3 tools/pokemon/migrate.py verify   --plan ~/pokemon-migration/plan
python3 tools/pokemon/restore_state.py --export ~/pokemon-export/pokemon_items.json --classification ~/pokemon-export/state_classification.csv --plan ~/pokemon-migration/plan --url http://localhost:8096
python3 tools/pokemon/migrate.py finalize --plan ~/pokemon-migration/plan --execute --confirm <plan sha256>
python3 tools/pokemon/migrate.py rollback --plan ~/pokemon-migration/plan --execute
```
(`restore_state.py` is a dry run until `--apply` is added; `rollback` works at any stage.)

Tests: `python3 -m unittest discover -s tools/pokemon -p "test_*.py"` (synthetic files and mock servers only).
