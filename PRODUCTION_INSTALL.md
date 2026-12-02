# Supervised production installation

> **Upgrade to 0.3.0.0 (prepared, not applied): see `PRODUCTION_UPGRADE.md`.** This file records the original 0.1.0.0 installation.

**Status (2026-12-01): INSTALLED and validated; awaiting the user's manual client checks.** Build `70bf4b1` (sha256 `b5ffa54f…0b88`), one franchise. Gate: GATE 2 granted for a limited, supervised installation.

## Production preflight (2026-12-01, run by the user)
- Libraries: `Anime` (`/mnt/disk1/Anime`, where both series live): NFO saver **on**, SaveLocalMetadata off, real-time monitor on. `Movies` and `Shows`: no savers. "Save watched state in NFO" is off.
- **No Collections library and no collections exist.** The plugin will create the first one; Jellyfin then registers the Collections library and starts one of its own library scans. This cannot be avoided. Possible outcome: "Library scan required" (finding N-1), cleared by running "Scan All Libraries".
- Grouping off; no Franchise Organizer present; 2.4 GB data directory, 1.6 TB free.
- Baseline (read-only): 304 items for the two series, 1 user, **no watched or resume state on these series** (so that part of the check is weak), 142 series, 12,543 episodes, 0 collections.
- Extra safety copy of the 304 NFO files of the two series: `~/jellyfin-unified-prod/nfo-backup.tar.gz` (not in git).

## Production-like rehearsal (2026-12-01)
Same configuration as above (NFO saver on in the series library, no Collections library, real-time monitor on), after letting the test library settle with extra scans: 42 checks passed, 0 differences in 666 media entries across creation, restart, both rollbacks.
An earlier run on an **unsettled** test library failed: the scan triggered by the first collection made Jellyfin rewrite 12 `season.nfo` files (season dates recomputed). Production's 12 equivalent files have kept their pre-Jellyfin timestamps through days of scans with the saver on, so they appear settled. `jfu-media.py compare` will show it if that is wrong; the NFO copy above allows manual restoration (the user's action, never mine).

## Preparation findings (read-only, without root)
| Item | Finding |
|---|---|
| Server | `jellyfin-server` / `jellyfin-web` 12.4-1.1 / 12.4-1, API reports 12.4.0, healthy. Compatible. |
| Paths (journal) | data `/var/lib/jellyfin`, config `/etc/jellyfin`, logs `/var/log/jellyfin`; service `jellyfin.service`, user `jellyfin` |
| Plugin directory | `/var/lib/jellyfin/plugins` |
| Installed third-party plugins | File Transformation 3.0.3.0, Home Screen Sections 3.0.4.0, Intro Skipper 12.0.8.0, JavaScript Injector 4.1.0.0, Jellyfin Enhanced 12.18.0.0, Meilisearch 1.12.1.7, Merge Versions 12.0.1.0, Plugin Pages 3.0.3.0 |
| Journal, last 5 days | No error that concerns this plugin; mostly OMDb lookup failures |
| Backup space | 1.6 TB free on `/` |
| **Metadata saving** | **Likely enabled.** Media folders are world-writable, and 96 NFO files under `/mnt/disk1/Anime/Pokemon` are owned by `jellyfin` (dated 2026-11-27/28). None in the two Dragon Ball folders. Library settings are unreadable without root. |
| Collections library | **Unknown** until `preflight` |

### Plugin interaction notes
- File Transformation is **already installed** on production. This plugin registers nothing with it and installs no web files.
- JavaScript Injector (which this project does not use) is installed. It is left untouched.
- The isolated tests ran without any of these third-party plugins. Interaction with them (notably Merge Versions and Meilisearch) is **untested**.

## Artifact
`~/jellyfin-unified-prod/artifact-70bf4b1/`, built from clean commit `70bf4b1` (the hash is embedded in the DLL).
```
b5ffa54f35b582319ec1b3fd034e0b91c176ceaa220cbc7022db9bc110c60b88  Jellyfin.Plugin.FranchiseOrganizer.dll
ea8df25d8bc7d74fea5f48df00c4f631641d4894ba0e24114599755c32dd2839  meta.json
```
This exact file passed 132 unit tests (at build) and all 304 runtime checks of `run_all.sh`.

## Tools (`tools/production/`)
| Script | Needs | Purpose |
|---|---|---|
| `jfu-server.sh` | sudo | `preflight`, `backup`, `install`, `uninstall`, `restore` |
| `jfu-api.py` | admin API key | `check`, `baseline`, `export`, `create`, `verify`, `cleanup` |
| `jfu-media.py` | read access | media manifest and comparison |
| `rehearse.sh` | Docker | end-to-end rehearsal on a disposable instance |

## Backup requirements
The backup holds the whole data directory (database, users, watch history, plugins, collections; not transcodes) and `/etc/jellyfin`, taken **with Jellyfin stopped**, compared with the source and checksummed. It goes to `/var/backups/jellyfin-unified/<timestamp>/` (root only: it contains password hashes and tokens). The cache is not included. Media is not part of it.

## Procedure
Run from the repository directory in a normal terminal (sudo prompts for a password). **Stopping Jellyfin interrupts playback.**

1. `sudo tools/production/jfu-server.sh preflight | tee ~/jellyfin-unified-prod/preflight.txt`
   Review: library savers, Collections library, grouping off, plugin not present.
2. In the dashboard create an API key (API Keys, "jfu-install"). Save it without echoing it:
   `(umask 077; read -rs k; printf %s "$k" > ~/jellyfin-unified-prod/api-key)`
3. `tools/production/jfu-api.py check`
4. `sudo tools/production/jfu-server.sh backup`
5. Immediately before installing, with nothing playing:
   `tools/production/jfu-api.py baseline "/mnt/disk1/Anime/Dragon Ball Z Kai" "/mnt/disk1/Anime/Dragonball Super"`
   (use the series folder paths as Jellyfin shows them).
   The media manifest `~/jellyfin-unified-prod/media-before.json` was recorded on 2026-12-01; confirm with
   `tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json`.
6. `sudo tools/production/jfu-server.sh install ~/jellyfin-unified-prod/artifact-70bf4b1`
7. `tools/production/jfu-api.py check` (plugin Active, franchises 0).
8. `tools/production/jfu-api.py create` (exports first). It refuses if any metadata saver may be active; see below.
9. Wait one minute, then `tools/production/jfu-api.py verify` and the `jfu-media.py compare` command above.
10. Manual check in your normal client, then delete the API key in the dashboard and `~/jellyfin-unified-prod/api-key`.

### If metadata savers are active
In the rehearsal, with the NFO saver on, writable media and "save watched state in NFO" set, creating, restarting, cleaning up, uninstalling and restoring changed **no** media file. If you accept that evidence, pass `--nfo-savers-reviewed` to `create`. Do not change saver settings.

## Stop conditions
Stop, and roll back if installed, when: any media or NFO difference; `verify` fails; status is not InSync (for "Library scan required", report it before running any scan); Conflict, Failed or "not the planned" in the log; the server is unhealthy or unstable.
A watch-state difference caused by someone watching during the procedure is not a plugin fault: retake the baseline.

## Verification
`verify` runs one reconciliation (must be InSync with no writes) and compares: collection name, marker and exact membership; series, season and episode metadata, artwork tags, media sources and playback info; every user's watch states, resume positions and visible series, movies and episode counts; other collections; item counts (only one added collection); saver settings. `jfu-media.py compare` checks the files.

## Rollback
This section describes the rollback of the installed 0.1.0.0 build. Franchise files written by newer builds (schema 2 or 3) are invisible to it; see D-033 before downgrading from a newer build.

1. **Preferred, keeps all later watch history:** `tools/production/jfu-api.py cleanup`, then `sudo tools/production/jfu-server.sh uninstall`. The plugin and its data are moved to `/var/backups/jellyfin-unified/uninstalled-*`. Needs a working API key.
   If the API is unusable: `sudo tools/production/jfu-server.sh uninstall --keep-collections`, then delete the "Dragon Ball — Unified" collection in Jellyfin.
2. **Last resort:** `sudo tools/production/jfu-server.sh restore /var/backups/jellyfin-unified/<timestamp>`. This loses every change since the backup. The replaced files are kept in `replaced-*`.

## Rehearsal
Disposable instance, synthetic video with copied Dragon Ball NFO text, NFO saver on, an existing Collections library, watch states, a pre-existing collection. The server script ran with test paths and `docker stop/start` in place of `systemctl`, as a normal user, so sudo, `chown` to `jellyfin` and the journal step are **not** rehearsed.

First run: install, refusals (no backup, wrong build, active savers, uninstall with collections), both rollbacks and all media comparisons passed. `verify` failed on membership and series counts. Cause: the script listed items without a user, and Jellyfin then shows collections in place of their members (SRC: `Folder.CollapseBoxSetItems`; RUN). The collection was correct. The plugin's own lookups do not use that path (SRC). The scripts now list as a user.

**Rerun with the corrected scripts, 2026-12-01: 44 checks passed, 0 failed.** That covers: the NFO saver positive control; refusals (no backup, untested build, active savers, uninstall with a collection present); creation, with exact membership, ownership marker and plugin-specific folder; unchanged metadata, playback info, watch states, resume positions and each user's visible series, movies and episode counts; unchanged item counts apart from one collection; a restart; no change to any media or NFO file (978 entries compared three times); rollback 1 (cleanup, uninstall) and rollback 2 (restore from backup) each returning to the pre-install state.

## Known limitations of the native collection
- Shows the two series as two cards; there is no flattened season view (Phase 4/6) and no cross-series order.
- Artwork is whatever Jellyfin generates for a collection.
- Third-party tools that list items **without a user** (some API-key integrations) will see the collection in place of its two series, as with any collection. Check Seerr and the *arr tools after installing.
- The collection updates automatically; members added or removed by hand are not kept.
- A renamed or moved series folder needs approval through the API.

## Installation results
Installed 2026-12-01 16:45 EST by the user's `backup` and `install` commands (the install script checks the tested hashes and a verified backup before installing).

| Check | Result |
|---|---|
| Service | active, healthy, 0 restarts; plugin `Franchise Organizer 0.1.0.0` Active; unauthenticated Health 401, authenticated `ok` |
| Other plugins | all 8 third-party plugins Active; search, user views and listings work |
| Franchise | exactly one, "Dragon Ball — Unified": Dragon Ball Z Kai and Dragon Ball Super; InSync, writes 0 |
| Collections library | created by Jellyfin; registered; no "Library scan required" |
| `jfu-api.py verify` | 14 of 14 passed, before and after a restart: original IDs, metadata, artwork tags, media sources and playback info, visible library per user, other collections, item counts (+1 collection), saver settings |
| Media | 920 entries (304 NFO) compared 4 times, including after the scans settled and after the restart: **0 differences** |
| Persistence | after `systemctl restart`: same collection ID, revision 2, InSync |
| Logs | Only the usual OMDb lookup errors and playlist warnings. |

Warnings:
- At the install start only, Home Screen Sections failed once registering with File Transformation (disposed service provider). It was not present at two earlier starts today and did not recur at the restart. Judged a startup race between those plugins; unconfirmed.
- Not tested: watched and resume state (these series have none; none was created), real playback by the user, and the Home Screen Sections page display.

Locations (private, not in git): backup `/var/backups/jellyfin-unified/<timestamp>/` (root only); `~/jellyfin-unified-prod/`: `baseline.json`, `media-before.json`, `nfo-backup.tar.gz`, `export-*.json`, `created.json`, `verify.json`, `api-key`.

Remaining for the user: inspect the collection and play episodes in a normal client; check the Home Screen Sections rows; delete the API key in the dashboard and `~/jellyfin-unified-prod/api-key`. Roll back with the procedure above if anything is wrong.
