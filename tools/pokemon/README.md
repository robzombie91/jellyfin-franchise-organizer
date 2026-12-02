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

## Supervised migration (authorized 2026-12-02 subject to the safeguards; run in this order in ONE Fish window, from the repository root)
Approved manifest: 75 files, 102.1 GB (33 cross-disk copies = 75.1 GB, 42 same-disk renames), plan sha256 `9fb2919883ec663b9d652975b3e29efa1619c5991021ea11afa91f1a66fcc71c`. Jellyfin must be **stopped** for steps 2-6, so no scan can see the transient state and no duplicate (source + destination) is ever indexed.

**0. Prevent scans (Dashboard, before stopping Jellyfin; write the old settings down).** Per library (Anime, Movies, any other that covers `/mnt/disk1/Anime` or `/mnt/media/Movies`): untick *Enable real time monitoring*. Dashboard → Scheduled Tasks → *Scan Media Library*: remove the triggers (and any Franchise Organizer / library-refresh trigger). Pause Sonarr/Radarr/Autoscan-style notifiers that call Jellyfin. Then:
```fish
sudo systemctl stop jellyfin; systemctl is-active jellyfin
```
It must print `inactive` (or `failed`). If it prints `active`, stop here.

**1. Preflight: the manifest must still match the filesystem (about 10 minutes, read-only).**
```fish
set -g SHA 9fb2919883ec663b9d652975b3e29efa1619c5991021ea11afa91f1a66fcc71c
umask 022; python3 tools/pokemon/migrate.py preflight --plan ~/pokemon-migration/plan 2>&1 | tail -3
python3 tools/pokemon/migrate.py dry-run --plan ~/pokemon-migration/plan | tail -1
```
Required: `MANIFEST MATCHES THE FILESYSTEM`, the sha equals `$SHA`, `0 errors, 0 warnings`. Anything else: stop.

**2. Execute** (refuses any overwrite, any changed file, any checksum difference; stops at the first problem; copies leave their sources in place):
```fish
python3 tools/pokemon/migrate.py execute --plan ~/pokemon-migration/plan --execute --confirm $SHA 2>&1 | tee ~/pokemon-migration/execute.log
```
If it stops or is interrupted: do not improvise; run `python3 tools/pokemon/migrate.py rollback --plan ~/pokemon-migration/plan --execute` (or, after fixing the cause, the same execute command with `--resume`).

**3. Verify** (re-hashes every destination, compares video/audio/subtitle/chapter counts with ffprobe, checks the sidecar archive):
```fish
python3 tools/pokemon/migrate.py verify --plan ~/pokemon-migration/plan 2>&1 | tee ~/pokemon-migration/verify.log | tail -3; grep -c -E "MISSING|MISMATCH|DIFFER|ARCHIVE" ~/pokemon-migration/verify.log
```
The count must be `0`. If not: roll back (step R1) and report.

**4. Finalize** (only after step 3 is clean; removes the 33 source copies after re-checking both hashes, so Jellyfin never sees duplicates; the archived NFOs/thumbnails stay in `~/pokemon-migration/plan/sidecars` and beside the old files):
```fish
python3 tools/pokemon/migrate.py finalize --plan ~/pokemon-migration/plan --execute --confirm $SHA 2>&1 | tee ~/pokemon-migration/finalize.log | tail -3
```

**5. Start Jellyfin and scan under supervision.**
```fish
sudo systemctl start jellyfin; systemctl is-active jellyfin
```
In the dashboard run **Scan Library** on the Anime library and on the Movies library (no other scan), wait until the activity log shows it finished.

**6. Check identities, IDs, numbering, held files and the two playback records** (GET only; needs the Jellyfin key file from the earlier step):
```fish
python3 tools/pokemon/postcheck.py --plan ~/pokemon-migration/plan --mapping tools/pokemon/mapping.csv --export ~/pokemon-export/pokemon_items.json --sources-removed 2>&1 | tee ~/pokemon-migration/postcheck.log | tail -8
```
Required: `ALL CHECKS PASSED` (75 destinations indexed once with the intended type, TMDb id and season/episode; no item left at a migrated source path; no duplicate TMDb ids; 22 held files still in place; the S9E26 played record and the S1E38 resume position unchanged). Restore the real-time monitoring and scan triggers you noted. Do not create the unified Pokémon franchise before this passes.

**R. Rollback (Jellyfin stopped for all of it).**
- R1, before finalize: `sudo systemctl stop jellyfin; python3 tools/pokemon/migrate.py rollback --plan ~/pokemon-migration/plan --execute`: renames are reversed, unfinalized copies are deleted after a hash check, directories created by the run are removed.
- R2, after finalize: the same command; the finalized films are copied back from the new location with hash verification, then removed there; renames are reversed. Then start Jellyfin and scan the two libraries; item ids return to the old path-based values.
- If any file was edited meanwhile the rollback skips it, reports `SKIPPED`, and exits 1: nothing is overwritten.

Tests: `python3 -m unittest discover -s tools/pokemon -p "test_*.py"` (synthetic files and mock servers only).
