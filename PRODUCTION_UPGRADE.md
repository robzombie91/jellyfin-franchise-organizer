# Supervised production upgrade: 0.3.1.0 to 0.3.1.1 (prepared 2026-12-02; APPLIED successfully, production runs 0.3.1.1 Active, confirmed by the user)
| | |
|---|---|
| Artifact | `~/jellyfin-unified-prod/artifact-0.3.1.1-7935392/` (source commit `7935392`; rebuilt from the same commit by `make-artifact.sh`, embedded in the DLL's version string) |
| DLL sha256 | `2b72bcf42ea2e669706c12fea3cf9324bc791a5a93445ccc9f1f5a599c953529` |
| meta.json sha256 | `027f25521ca5a222ec2763e3afe98c1e42aab8dcc9e63bdde6d72319229c6d91` |
| Installer pins | `jfu-server.sh upgrade` accepts 0.1.0.0 -> 0.3.0.0, 0.3.0.0 -> 0.3.1.0 and **0.3.1.0 (commit `7296cf9`, DLL `4c17a992…`) -> 0.3.1.1**; any other pair, a modified DLL or an unknown build is refused |
| Franchise schema | unchanged: files are not rewritten by the upgrade; descriptions and "Show in library" live in `settings.json` (created only when a setting is first saved) |

Procedure (same safeguards as the earlier upgrade; the API key from before can be reused, otherwise create "jfu-upgrade" and delete it afterwards):
1. `(cd ~/jellyfin-unified-prod/artifact-0.3.1.1-7935392 && sha256sum -c SHA256SUMS)`
2. `tools/production/jfu-api.py check` (expect **0.3.1.0** Active, 1 franchise), then `tools/production/jfu-api.py baseline "/mnt/disk1/Anime/Dragon Ball Z Kai" "/mnt/disk1/Anime/Dragonball Super"` and `tools/production/jfu-api.py export`. Taking the baseline now, with the franchise present, is correct: `verify` recognises it and expects identical collections and counts.
3. `sudo tools/production/jfu-server.sh backup`
4. `tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json` (expect 0 differences)
5. `sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.3.1.1-7935392`
6. After one minute: `tools/production/jfu-api.py verify`, `tools/production/jfu-api.py verify-upgrade 0.3.1.1`, `jfu-media.py compare` again.
7. Manual checks: the franchise card in the Anime library list; clicking it opens the unified seasons; the collection page (Collections, search) shows the same page; Dashboard -> Franchise Organizer lists the franchise (Show in library on, Hide originals off, description box, Edit/Rename/Open/Native collection/Delete); Home Screen Sections and File Transformation still Active; no Franchise Organizer error in the journal (the shutdown `ObjectDisposedException` is fixed).

Rollback: `sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<time>` returns to **0.3.1.0** and **keeps every franchise file, edit and setting** (same schema; 0.3.1.0 and 0.3.1.1 read and write the same settings). A copy of the data at rollback time is kept in `rolled-back-<time>/data-at-rollback`. Last resort: `restore` the pre-upgrade backup.

Stop conditions are the same as for the previous upgrade (any media/NFO difference, failed verify, reconciliation not InSync, plugin error in the journal, unhealthy server).

Manual checks added in 0.3.1.1: in the Anime library the franchise card sits at its alphabetical place (not first), also with the name sort descending; open the franchise, then use Jellyfin's Home, library, Search, Dashboard buttons: the franchise page must disappear each time without Back; Back/Forward still work.

## Production version correction (2026-12-02)
The user confirmed that production runs **0.3.1.0 Active** (an earlier version of this document and of `HANDOFF.md` wrongly said 0.3.0.0 and that 0.3.1.0 was never deployed). The only supported path to 0.3.1.1 is therefore 0.3.1.0 -> 0.3.1.1; there is no 0.3.0.0 -> 0.3.1.1 path.

## 0.3.1.0 -> 0.3.1.1 rehearsal 2026-12-02 (`tools/production/rehearse_0311.sh`): 136 checks passed, 0 failed
Run with the exact released artifacts `artifact-0.3.1.0-7296cf9` (checksums match the pins) and `artifact-0.3.1.1-7935392`; log `research/phase0/.data/rehearsal_0311_from_0310.log`. Production-like instance (library named "Anime", NFO saver on, File Transformation 3.0.3.0, Home Screen Sections 3.0.4.0). The franchise is created on 0.3.1.0 and its settings are then moved away from the defaults (**Hide originals on, custom description**), so that preservation is tested with real settings.
- Guards: install refused while installed, same version refused, unknown/modified artifact refused, the older 0.3.0.0 build refused.
- Upgrade: 0.3.1.1 Active (one plugin), `verify` passes, franchise files and `settings.json` byte-identical, same franchise, collection ID, sources, description and visibility settings, 0 media/NFO differences; again after a restart.
- Browser on 0.3.1.1: one franchise card, originals hidden, custom description shown, Home/Search/Dashboard remove the franchise page (Back reopens it), and both Watchlist paths (BUG-003) keep card and hiding.
- Rollback to 0.3.1.0 (`rollback-upgrade`): 0.3.1.0 Active, `verify` passes, files and settings byte-identical, same collection ID, description and visibility, card and hiding work. Upgrade again, then full-backup restore: same again.
The earlier 0.3.0.0 -> 0.3.1.x rehearsal below is history.

Required production commands (you run the privileged ones; same order as above): steps 1-7 with the artifact `~/jellyfin-unified-prod/artifact-0.3.1.1-7935392`. Rollback: `sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<time>` returns to 0.3.1.0.

## Rehearsal 2026-12-01 (isolated, `tools/production/rehearse_031.sh` (removed; see git history before 4515f91 and its 0.3.1.0 variant)): 288 checks passed, 0 failed
Starting state: the exact production 0.3.0.0 artifact, franchise created, baseline re-taken after install (the step that caused the earlier false failures); `verify` passes with both the pre-install and the post-install baseline. Then: refusals (same version, unknown artifact, modified DLL, 0.1.0.0 build, install while installed); upgrade: same franchise and collection ID, exactly one collection, files byte-identical, no settings file created, media/NFO unchanged, reconciliation InSync with 0 writes, restart persistence; browser (Firefox): card once in the library list, originals still listed, hiding off by default, card opens unified seasons, collection URL shows the franchise page, `fo=native` shows the native one, placeholder artwork, dashboard lists the franchise, Home Screen Sections renders, no plugin console errors; edits through the dashboard (hiding on/off with immediate restore, custom description on the franchise page, new view in the editor, card off/on) persist across a restart; rollback after the edits keeps all franchise files and settings byte-identical and 0.3.0.0 verifies; upgrade again and `restore` of the full pre-upgrade backup returns the exact original files; no media or NFO change at any point.

---
# Supervised production upgrade: 0.1.0.0 to 0.3.0.0

**Status: applied to production by the user on 2026-12-01 (19:56 local). 0.3.0.0 is Active.** Two `verify` checks failed; they are false failures caused by the procedure, not by the plugin (see "Production result" at the end). Every privileged command is for the user to run.

## Release
| | |
|---|---|
| Version | **0.3.0.0** (csproj, `meta.json`, `build.yaml` agree; production runs 0.1.0.0; the 0.2.0.0 label was only used by development builds and was never installed) |
| Source | commit `981ed31` (embedded in the DLL's version string `0.3.0.0+981ed31…`) |
| Artifact | `~/jellyfin-unified-prod/artifact-0.3.0.0-981ed31/` |
| DLL sha256 | `d1b679ea18e71320b5e3dfcb3936058530dd7940eb6a92cc1718aed6ecd1941a` |
| meta.json sha256 | `761b371241eab2ca06dcfa5fc71efc3cc89d11e5de71bfffca6a69fdc3d05646` |
| Reproduce | clean checkout of `981ed31`, `tools/production/make-artifact.sh <dir>`; two independent builds gave the same DLL hash |
| Tested | 215 unit tests at build; Phase 6 browser suites; the upgrade rehearsal below |
| Contents | the Phase 6 web client is embedded in the DLL (nothing is written under `jellyfin-web`); no new dependencies |

The installer pins both builds: `jfu-server.sh` accepts only the 0.1.0.0 artifact (commit `70bf4b1`) and this one.

## What the upgrade changes
- Replaces the plugin directory `FranchiseOrganizer_0.1.0.0` with `FranchiseOrganizer_0.3.0.0`. Only one version is ever present.
- Adds, in memory, a File Transformation registration for `index.html` (File Transformation is already installed). JavaScript Injector is not used and not touched.
- Does **not** touch media, NFOs, the Jellyfin database, other plugins, server settings or the franchise files (reading a schema 1 file never rewrites it).
- A new file `settings.json` appears beside the franchise files only when original-item hiding is switched on for a franchise. It is off by default.

## Schema compatibility (D-033, D-034)
- Franchise files are schema 1, 2 or 3. 0.3.0.0 reads all three and migrates a file **only** when an edit needs a newer feature (several views, item or group entries, anchors, overrides, ordering).
- The existing Dragon Ball franchise is schema 1 (series only). It stays schema 1 until it is edited with such a feature.
- 0.1.0.0 can read only schema 1. A franchise file that 0.3.0.0 has migrated is invisible to 0.1.0.0: it cannot browse, edit or delete it, and its collection is left as last written. Nothing is lost, but **a plain downgrade after such an edit does not restore the old configuration**. Use `rollback-upgrade` below, which puts back the schema 1 files saved by `upgrade`; edits made in 0.3.0.0 are kept aside, not applied.

## Procedure (run from the repository, in a normal terminal)
Stopping Jellyfin interrupts playback; make sure nothing is playing.

1. Confirm the artifact: `(cd ~/jellyfin-unified-prod/artifact-0.3.0.0-981ed31 && sha256sum -c SHA256SUMS)`
2. Create an API key in the dashboard ("jfu-upgrade") and save it without echoing:
   `(umask 077; read -rs k; printf %s "$k" > ~/jellyfin-unified-prod/api-key)`
3. `tools/production/jfu-api.py check` (expect: 0.1.0.0 Active, 1 franchise)
4. Freshly record the baseline and the export (read-only):
   `tools/production/jfu-api.py baseline "/mnt/disk1/Anime/Dragon Ball Z Kai" "/mnt/disk1/Anime/Dragonball Super"` then `tools/production/jfu-api.py export`.
   `~/jellyfin-unified-prod/created.json` from the original installation is reused by `verify`; keep it.
5. `sudo tools/production/jfu-server.sh backup` (full backup, Jellyfin stopped for a few minutes)
6. `tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json` (expect 0 differences)
7. `sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.3.0.0-981ed31`
   It verifies both checksums, that 0.1.0.0 is what is installed, and a backup less than 24 hours old; stops Jellyfin; snapshots the old plugin and franchise data to `/var/backups/jellyfin-unified/pre-upgrade-<time>/`; installs 0.3.0.0; starts Jellyfin; checks the plugin's Health route. If Jellyfin does not become healthy it puts the old plugin back by itself.
8. Wait one minute, then `tools/production/jfu-api.py verify` and `tools/production/jfu-api.py verify-upgrade 0.3.0.0`, then the `jfu-media.py compare` command again.
9. Manual acceptance (checklist below), then delete the API key in the dashboard and `~/jellyfin-unified-prod/api-key`.

## Stop conditions
Stop and roll back when: any media or NFO difference; `verify` or `verify-upgrade` fails; reconciliation is not InSync; Conflict, Failed or "not the planned" in the log; Home Screen Sections or File Transformation no longer Active; an error in the journal that names Franchise Organizer; the server is unhealthy. A watch-state difference caused by someone watching meanwhile is not a plugin fault: retake the baseline.

## Rollback
Choose the first that fits.
1. **Back to 0.1.0.0 with its franchise files, keeping all watch history (preferred):**
   `sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<time>`
   then `tools/production/jfu-api.py verify` and `verify-upgrade 0.1.0.0`. The 0.3.0.0 plugin and its franchise files (including later edits) are moved to `/var/backups/jellyfin-unified/rolled-back-<time>/`; nothing is deleted. Reinstalling 0.3.0.0 later (`upgrade`) will find the schema 1 files again, not those edits; to bring them back, copy the files from `rolled-back-<time>/data` by hand after stopping Jellyfin.
2. **Remove the plugin entirely:** `tools/production/jfu-api.py cleanup`, then `sudo tools/production/jfu-server.sh uninstall` (works with either version; the original procedure in `PRODUCTION_INSTALL.md`).
3. **Last resort, loses everything since the backup (watch history too):** `sudo tools/production/jfu-server.sh restore /var/backups/jellyfin-unified/<backup>`. Restores data and config, hence 0.1.0.0 and its files, exactly as backed up.

## Isolated upgrade rehearsal (2026-12-01): 231 checks passed, 0 failed
`tools/production/rehearse_upgrade.sh` on a disposable, production-like instance: the Dragon Ball Z Kai and Dragon Ball Super NFOs mirrored beside synthetic video (666 entries, 328 NFO files, writable on purpose), NFO saver on, real-time monitor on, no Collections library at first, **File Transformation 3.0.3.0 and Home Screen Sections 3.0.4.0 installed**, watched and resume state on both series. Log: `research/phase0/.data/upgrade_rehearsal3.log`; screenshots `research/phase0/.data/shots/up-*.png`.

Starting state: the production 0.1.0.0 artifact (`70bf4b1`, checksums identical to the installed ones), its franchise created exactly as in production, verified.

| Step | Result |
|---|---|
| Guards | upgrade refused with nothing installed, with the old artifact, with a modified DLL; install refused while a version is present |
| Upgrade 0.1.0.0 to 0.3.0.0 | plugin 0.3.0.0 Active, old directory gone; franchise file **byte-identical** (still schema 1, not rewritten); same franchise ID and **same native collection ID**, exactly one collection (no duplicate), membership exactly the two series; reconciliation InSync with 0 writes |
| Unchanged by the upgrade | original item IDs, metadata, artwork tags, media sources and playback info, every user's watch state and resume positions, visible library, other collections, item counts (only the one collection), saver settings; **0 differences in 666 media entries** |
| Web client | injected by File Transformation; all five client files served; collection page offers "Open unified franchise"; unified browser opens (Series view: two cards); Seasons view shows the seasons of Kai and Super side by side; timeline and chronological load; watched tick, resume bar and Next up present; hiding **off by default** (setting off, no card replaced in Shows); Home Screen Sections page renders its sections; editor opens; no plugin console errors |
| Restart | all of the above again, franchise files still byte-identical |
| Rollback 1 (no edits) | 0.1.0.0 Active, franchise files identical to the pre-upgrade files, verify passes, 0 media differences |
| Edits in 0.3.0.0 | through the editor: created a view, added a movie entry; the file became schema 2; persisted across a restart; membership then includes the movie, both series still members, no duplicate items |
| Rollback 2 (after the edits) | 0.1.0.0 Active; franchise files identical to the pre-upgrade (schema 1) files; the edited files and the 0.3.0.0 plugin kept in `rolled-back-*`; collection ID unchanged and membership back to exactly the two series (strict `verify` passes); 0 media differences |
| Last resort | upgrade again, then `restore` of the full pre-upgrade backup: 0.1.0.0 state, verify passes, 0 media differences |

Not covered by this rehearsal: sudo, `chown` to the `jellyfin` user and the journal step (the script ran as a normal user against a container, as in the earlier rehearsals); the production-only third-party plugins; real playback.

## Remaining compatibility limitations
- Only File Transformation 3.0.3.0 and Home Screen Sections 3.0.4.0 were reproduced. Plugin Pages, Jellyfin Enhanced, Meilisearch, Intro Skipper, Merge Versions and JavaScript Injector were **not**, so interaction with them is untested. The one Home Screen Sections registration failure seen at the first production start (a disposed service provider) was not reproduced in 6 cold starts plus every restart of the rehearsal; it is neither explained nor ruled out. If it recurs, Home Screen Sections rows may be absent until Jellyfin restarts; the plugin itself does not depend on it.
- If File Transformation is absent or fails, the unified browser, button and hiding are absent; the API and the native collection keep working. There is no standalone page.
- Original-item hiding only affects Jellyfin Web's Movies, Shows and generic list pages. Search, home rows, Home Screen Sections rows, the Collections list, native and third-party clients are unaffected, and those lists' counts and paging still reflect the unhidden items.
- Actual video decoding and progress reporting could not be exercised in headless Firefox; they are manual checks below.
- A franchise edited in 0.3.0.0 with a newer feature is not readable by 0.1.0.0 (see Schema compatibility).

## Manual acceptance checklist (production, supervised, by the user)
Use a normal browser signed in as yourself. Tick each; any failure is a stop condition.

**Before changing anything (after the upgrade)**
- [ ] Dashboard → Plugins: Franchise Organizer 0.3.0.0 Active; File Transformation, Home Screen Sections, Intro Skipper, Jellyfin Enhanced, Meilisearch, Merge Versions, Plugin Pages, JavaScript Injector all still Active.
- [ ] Dashboard → Franchise Organizer page: one franchise, "Dragon Ball — Unified", InSync.
- [ ] `jfu-api.py verify` and `verify-upgrade 0.3.0.0` pass; `jfu-media.py compare` shows 0 differences.

**Ordinary library navigation (nothing may have changed)**
- [ ] Home page loads with its usual rows, including the Home Screen Sections rows; no blank sections, no console errors (F12) that name FranchiseOrganizer.
- [ ] Shows, Movies, Anime library listings show **all** original series and movies, including both Dragon Ball series, with the usual counts and sorting; paging and the A–Z jump work.
- [ ] Open a Dragon Ball series and an unrelated series (e.g. Pokémon, only to look): seasons, episodes, artwork and metadata as before.
- [ ] Search finds the Dragon Ball series and episodes as before.
- [ ] Collections list shows the one "Dragon Ball — Unified" collection (and any others you had) once each.
- [ ] Another user (if any), with restricted libraries, sees only what they could see before.

**Unified franchise browser**
- [ ] Open the Dragon Ball collection: a button "Open unified franchise" is present.
- [ ] Series view: two cards. Seasons view: the seasons of Kai and Super side by side, each labelled with its series.
- [ ] Open a season, then an episode card: the link opens the original episode page.
- [ ] Timeline and Chronological: they load, page further ("Load more"), and "Next up" names a sensible episode.
- [ ] Back button, reload and a bookmarked `#/franchise?id=…` all work.
- [ ] Light and dark themes both readable; narrow window (phone width) usable.

**Playback, resume and watched state** (the part the isolated tests could not exercise)
- [ ] From the unified browser press ▶ on an episode: it plays in the normal Jellyfin player, the title is the right episode, and the next episodes queue.
- [ ] Stop after a few minutes. The episode shows a resume bar in the unified browser **and** in the native series page; "Resume" in either continues at the same place.
- [ ] Finish or mark an episode watched in the native page: the tick appears in the unified browser; mark it unwatched again and it disappears.
- [ ] Mark one watched in the unified browser's native item page: "Next up" advances.
- [ ] Playing the same episode from the native page and from the unified browser shows the same item (no duplicate entry in Continue Watching).
- [ ] Continue Watching on the home page shows the episode once.

**Original-item hiding** (off by default; try it, then switch it off again if you do not want it)
- [ ] Before touching it: hiding is **off** in the editor ("Library listings" unchecked) and Shows still lists both series.
- [ ] Turn it on (Edit → Library listings): in Shows (and Movies for franchise movies), Kai and Super are replaced by one "Dragon Ball — Unified" card; clicking it opens the native collection page. Search and the home rows still show the originals. Items are still reachable from the unified browser and by direct link.
- [ ] Turn it off: the originals return immediately (reload if a list was open).
- [ ] Ask a restricted user (or use a second account) to confirm they are unaffected if they cannot see the franchise.

**Editor** (only if you want to try it; each change is reversible; do not create further franchises)
- [ ] Edit opens for you (administrator) and not for a non-administrator.
- [ ] Create a view, rename it, delete it again. Reorder two entries with ↑/↓ and put them back. (Note: this migrates the franchise file to schema 2 or 3; see Rollback.)
- [ ] Conflict: open the editor in two tabs, change in one, then change in the other: a notice appears and your typed text is kept.

**After a restart of Jellyfin (`sudo systemctl restart jellyfin`)**
- [ ] The franchise, its collection ID (same collection, no second one), views and hiding setting are unchanged; unified browser opens.

## Production result (2026-12-01) and diagnosis
Evidence read on 2026-12-01 without touching the server: `~/jellyfin-unified-prod/{created,baseline,verify,export-*}.json` and `journalctl -u jellyfin` (read-only).

Timeline [RUN, journal and file times]: baseline and export 19:55:02 → backup stop 19:55:13 → Jellyfin up with 0.1.0.0 at 19:56:00 → `upgrade` stops it at 19:56:04 → 0.3.0.0 loaded at 19:56:06, "Franchise browser registered with File Transformation", startup complete 19:56:09, "Reconcile franchises Completed" 19:56:11 → `verify` 19:56:19 (`passed: false`).

**1. The collection-comparison and item-count failures are caused by the procedure's step 4, not by the upgrade [SRC + RUN].**
`jfu-api.py verify` was written for the first installation: it assumes the baseline was taken **before** the franchise existed. It expects `BoxSet = baseline + 1` and compares "other collections" (every collection except the franchise's) with **all** baseline collections. Step 4 of this procedure re-took the baseline with the franchise already installed, so the baseline already holds `BoxSet: 1` and the franchise collection `d15c425e…`:
- "other collections unchanged" reports `collection: removed d15c425e96dd9c4a76607af3c3d51c69`, because the franchise collection is in the baseline but excluded from the current side;
- "item counts unchanged except one collection" expects `BoxSet: 2` against an actual (and correct) `1`.
`verify-upgrade` has the same assumption in "exactly one collection of the franchise (no duplicate)" (`len(boxes) == len(baseline collections) + 1`), so it fails the same way after a re-baseline. The rehearsal did not catch this because `rehearse_upgrade.sh` takes its baseline before `create` and never repeats step 4.
**Correct reading:** with a post-install baseline, the expected values are: collections identical to the baseline (including `d15c425e…`, same members), and counts identical to the baseline (`Series 142, Season 716, Episode 12543, Movie 130, Video 0, BoxSet 1`). Fixing the scripts is part of Phase 6.1 (ROADMAP); until then, judge these two checks by hand against the values above.

**2. The original collection ID was preserved [RUN].** `d15c425e96dd9c4a76607af3c3d51c69` in `created.json` (16:46, the original creation), in the pre-upgrade baseline and export (19:55, 0.1.0.0) and in `verify.json` (19:56, 0.3.0.0); same franchise `ca88e07b…`, revision 2, both sources Resolved to the original series IDs `d843e758…` (Kai) and `3ad369e5…` (Super). The file stayed schema 1 (no `Ordering`/`EntryOverrides` in the export; the API fills defaults on read).

**3. The scheduled-task exception is a shutdown race in `Reconciler`, raised by 0.1.0.0, not by 0.3.0.0 [RUN + SRC].**
At 19:56:04 `upgrade` stopped Jellyfin four seconds after the backup step had started it, while 0.1.0.0's startup reconciliation was running. Host shutdown cancelled the task and disposed the DI singletons; `Reconciler.Dispose()` disposes its `SemaphoreSlim`, and the still-running `RunAsync` then called `_gate.Release()` in its `finally` → `ObjectDisposedException` ("Error executing Scheduled Task … Reconciler.RunAsync … Reconcile franchises Failed"). The process was already exiting; the run was a cancelled idempotent re-projection, and the first 0.3.0.0 run at 19:56:11 completed. **The same code is in 0.3.0.0** (`Reconciler.cs` is unchanged since `70bf4b1`), so the message can recur whenever Jellyfin stops during a reconciliation. It is cosmetic (the log line and a "Failed" task entry); the fix is in Phase 6.1 (don't dispose the gate, or ignore `ObjectDisposedException` on release during shutdown).

**Unrelated, pre-existing:** `GET /Users/…/Items` "Invalid parent id: 1aa8d79a-…" appears 7 times since 16:46 (before 0.3.0.0 and from 0.1.0.0, which had no web client). Not caused by this plugin's web client [RUN, journal]; the requesting client is not identified [HYP: a stale parent ID held by a browser tab or another plugin].

**4. Production is safe to keep using [RUN, with one condition].** Plugin 0.3.0.0 Active, File Transformation registration succeeded, reconciliation completed after start, same franchise, collection and source IDs, franchise file not migrated. The two failures are explained above and say nothing about duplicates or media. **Condition:** this rests on the other `verify` checks having passed (media, playback, watch state, visible listings, saver settings), as reported by the user; `verify.json` stores only the overall result. If in doubt, rerun `jfu-api.py verify` and `jfu-media.py compare ~/jellyfin-unified-prod/media-before.json` and read only the two checks above as explained. The manual acceptance checklist above is still open.
