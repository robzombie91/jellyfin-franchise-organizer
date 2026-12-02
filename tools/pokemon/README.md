# Pokémon audit and migration tooling (Phase 7.1)

Python 3 standard library only. Nothing here runs against media or Jellyfin unless you run it. The migration is **not executed** until the final approval.
Keys live in files with mode 600 outside the repo (`~/.config/jfu/`), never on a command line; outputs go to `~/pokemon-export` / `~/pokemon-migration`, outside Git.

## 1. Read-only production export and playback-state analysis (you run these)
```
# Jellyfin Dashboard -> API Keys -> "+" (name: pokemon-export). Delete the key when finished.
umask 077; mkdir -p ~/.config/jfu
read -rs -p "Jellyfin API key: " K; printf '%s' "$K" > ~/.config/jfu/jellyfin-key; unset K
python3 tools/pokemon/export_pokemon_items.py --url http://localhost:8096 --out ~/pokemon-export
python3 tools/pokemon/analyze_state.py ~/pokemon-export/pokemon_items.json --mapping tools/pokemon/mapping.csv --out ~/pokemon-export/state_classification.csv
```
The export sends GET requests only. Keep the output files: they hold the playback records that `restore_state.py` uses later, including the ambiguous ones (kept, never assigned by guess).

## 2. Provider verification against TMDb (you run these; only public titles and ids are sent)
```
umask 077; read -rs -p "TMDb key or read-access token: " K; printf '%s' "$K" > ~/.config/jfu/tmdb-key; unset K
python3 tools/pokemon/tmdb_lookup.py verify   --out ~/pokemon-export/review_verify.csv     # every id: TMDb title/date beside ours; look for CHECK/FAIL
python3 tools/pokemon/tmdb_lookup.py episodes --out ~/pokemon-export/review_episodes.csv   # miniseries season/episode numbering
python3 tools/pokemon/tmdb_lookup.py search   --out ~/pokemon-export/review_candidates.csv # candidates for the 19 held files
```
## 3. Migration (after approval; dry-run steps are safe now)
```
python3 tools/pokemon/migrate.py manifest --out ~/pokemon-migration/plan --hash   # reads ~105 GB once, writes plan + manifests
python3 tools/pokemon/migrate.py dry-run  --plan ~/pokemon-migration/plan         # writes nothing; exit 1 on any problem
# --- final approval gate: pause library scans; then ---
python3 tools/pokemon/migrate.py execute  --plan ~/pokemon-migration/plan --execute --confirm <plan sha256> [--resume]
python3 tools/pokemon/migrate.py verify   --plan ~/pokemon-migration/plan
# scan the library in Jellyfin, review, then restore playback state:
python3 tools/pokemon/restore_state.py --export ~/pokemon-export/pokemon_items.json --classification ~/pokemon-export/state_classification.csv --plan ~/pokemon-migration/plan           # dry run
python3 tools/pokemon/restore_state.py ... --apply
python3 tools/pokemon/migrate.py finalize --plan ~/pokemon-migration/plan --execute --confirm <plan sha256>   # only now are sources of copies removed
python3 tools/pokemon/migrate.py rollback --plan ~/pokemon-migration/plan --execute                          # at any stage before/after finalize
```
Tests: `python3 -m unittest discover -s tools/pokemon -p "test_*.py"` (synthetic files only).
