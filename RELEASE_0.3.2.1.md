# Release 0.3.2.1: maintenance (BUG-006, BUG-007, BUG-008), frontend only

Status: **prepared, NOT deployed.** Production runs 0.3.2.0. Deployment needs the user's explicit approval; the user runs the `sudo` steps.

## What changes for the user
- **BUG-006, alphabetical placement in paged libraries.** In a library with more than 100 titles (a real Movies library) Jellyfin Web 12.4 pages the listing. 0.3.2.0 did not recognise the new pager, so a franchise card was appended to the end of every page. Now the card appears once, on the page where its name sorts, between its alphabetical neighbours, ascending and descending. Other sort orders keep "card first".
- **BUG-007, movie-only franchises.** The *New franchise* form searches series **and** movies (the backend already supported it). A franchise page that holds only films is headed "Movies" and shows no invented seasons. Manual and release-date orders, native collection, artwork/description fallback, display library and hiding work as for any franchise.
- **BUG-008, the editor keeps the search.** Adding a member no longer clears the query or the results; added titles read "Added" (disabled); a failed add keeps the search for a retry; *Clear* empties it; opening another franchise starts empty.

No server logic, data model, setting, API contract or stored file changes: franchise documents and `settings.json` are untouched by the upgrade and by a rollback.

## Artifact (reproducible)
Source commit `2dd913f` (embedded in the DLL's version string). Built twice with `tools/production/make-artifact.sh` in the pinned SDK image: identical hashes.

| File | SHA-256 |
|---|---|
| Jellyfin.Plugin.FranchiseOrganizer.dll | `30260e839884993d001d640cb81b0f4fdd5bd9a0506f40e1e09b68c0d1147458` |
| meta.json | `4de896bc1da6a01abdc660aa2d99ac3538fb920064d666aa2b85e40467c20d30` |

Location `~/jellyfin-unified-prod/artifact-0.3.2.1-2dd913f/` (with `SHA256SUMS`). `jfu-server.sh` pins exactly these (`V3121_*`), allows `0.3.2.0 -> 0.3.2.1` and treats the rollback as compatible (data kept).

## Production procedure (after approval; the user runs the sudo commands)
1. Read-only, seconds: `tools/production/jfu-api.py check`, `config-baseline --focused`, `export`.
2. `sudo tools/production/jfu-server.sh backup`; `sudo ls -l /var/backups/jellyfin-unified/`: newest dated directory must hold `data.tar.gz`, `config.tar.gz`, `COMPLETE`.
3. `sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.3.2.1-2dd913f`: it must print `using backup <that dated directory>` (never a `pre-upgrade-*` one; the selection now rejects snapshots).
4. `tools/production/jfu-api.py config-verify 0.3.2.1 --focused`.
5. Manual: hard-reload the browser (Ctrl+F5), open Movies, page through, check where your cards sit; open the dashboard form and the editor.
6. Rollback if anything is off: `sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<timestamp>`.

## Focused production verification: what it replaces and what it omits
The full `config-verify` re-reads every item of every franchise source (about 15 minutes for 13.5k items). For a release that changes **only the embedded browser scripts and the admin page** (no C# logic, no stored data, no setting, no API), the focused mode keeps every check that could detect damage to user data or identity and drops only the library-wide scan.

Kept (all must pass):
| Check | Why |
|---|---|
| plugin version, exactly one copy, Active; artifact checksums pinned by the installer | right build loaded |
| every franchise document identical (sources, views, overrides, ETag/revision, collection ID) | documents untouched |
| presentation settings identical per franchise; automatic placement stays automatic | settings untouched |
| every source resolves | memberships intact |
| every collection (ID and member list), franchise collections included | collection IDs and memberships, no duplicates |
| per user: series and movies they can see | permissions |
| per franchise sample (first two sources, first three episodes): watch state and resume position per user | watched state |
| same sample: playback media sources (original item IDs, path, size, container) | playback identity |
| served scripts carry this build's markers (`NavigateNextIcon`, `placement`, search state); `index.html` carries the client tag | frontend assets really updated or rolled back |
| one reconciliation: every franchise InSync, zero writes | projection healthy |
| saver settings of the libraries | no metadata writer switched on |

Omitted, with the reason:
| Omitted | Why it is safe for this release |
|---|---|
| per-item metadata and media-source snapshot of every source item (`media`), watch state of every item, library-wide counts | no code path of this release reads or writes items, metadata or user data; the sample, collections and per-user listings would show any collateral effect |
| per-user episode counts | same; the series/movie listings per user are kept |

Do **not** use `--focused` for a release that changes C# logic, storage, settings, projection or APIs (use the full verification). The full mode is unchanged; it was last run on production for 0.3.2.0 (all franchise checks passed; four differences were caused by a franchise created during the run).

## Rehearsal status: partly run, the remainder EXPLICITLY WAIVED by the user (2026-12-03)
`tools/production/rehearse_0321.sh` (exact 0.3.2.0 artifact, 285-film Movies library, two franchises, one with an explicit display library) was run twice; the log of the second run (487 PASS lines, two complete passes of the script because the file then contained its body twice, fixed afterwards) shows, with **no failure other than my own wrong expectation of the old behaviour**:
- upgrade 0.3.2.0 -> 0.3.2.1: franchise files and `settings.json` byte-identical, no media/NFO change, full and focused `config-verify` pass, served scripts are the new ones, explicit display library kept, native collections list the original items, restart: still identical;
- the new browser behaviour: exactly one card on the page where its name sorts (page 3, between "Saga Movie" and "Sierra Hotel"), none on page 1, nothing duplicated, Anime card and hiding unchanged;
- rollback to 0.3.2.0: files and settings byte-identical, full and focused `config-verify` pass (served `library.js` is the 0.3.2.0 script); second upgrade: identical; movie-only creation form and the editor (two consecutive adds, query kept, "Added") work;
- the only FAILs were the two "old behaviour" assertions (I expected the card at the end of every page; the code was corrected twice to the observable defect: the card shows on every page). The final corrected run was **stopped on the user's instruction** and the remaining complete rehearsal is **waived**; the corrected assertion has therefore not been re-executed (it only describes the 0.3.2.0 defect and does not gate anything in production).
The disposable rehearsal container and network were removed; the instance directory `~/rehearsal-0321` is disposable. Production was not touched.

## Production upgrade, copy and run (focused acceptance)
Commit/state: artifact `~/jellyfin-unified-prod/artifact-0.3.2.1-2dd913f` (checksum file verified; installer pins `V3121_*`).
```sh
cd ~/Projects/Jellyfin-Unified
# 1. read-only (no sudo), seconds
python3 -I tools/production/jfu-api.py check
python3 -I tools/production/jfu-api.py config-baseline --focused
python3 -I tools/production/jfu-api.py export
# 2. fresh full backup, then verify the newest dated directory
sudo tools/production/jfu-server.sh backup
sudo ls -l /var/backups/jellyfin-unified/        # newest dated dir: COMPLETE, config.tar.gz, data.tar.gz
# 3. upgrade: it must print "using backup /var/backups/jellyfin-unified/<that dated dir>", not pre-upgrade-*
sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.3.2.1-2dd913f
# 4. focused acceptance (seconds)
python3 -I tools/production/jfu-api.py config-verify 0.3.2.1 --focused
```
Then in the browser: Ctrl+F5; Movies (page through; your cards sit once, alphabetically); dashboard *New franchise* (movie search); editor search keeps its query. Rollback: `sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<timestamp>` (the upgrade prints the snapshot path; data and settings are kept).
Take the focused baseline **immediately** before step 2, and do not create or edit franchises between baseline and verification (a franchise created meanwhile shows up as a difference, as with Matrix in 0.3.2.0).
