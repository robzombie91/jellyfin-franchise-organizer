## Phase 7.1 preparation complete; STOPPED at the correction approval gate (2026-12-02)
- Details: `POKEMON_AUDIT.md` section 8. Tooling in `tools/pokemon/`: `mapping.csv` (97 rows), read-only export, state analysis, TMDb lookup, `migrate.py` (manifest/dry-run/execute/verify/finalize/rollback), `restore_state.py`. Tests: `python3 -m unittest tools/pokemon/test_migrate.py` (5 pass). **No media, NFO or production state was touched; the migration was not executed.** Real-library dry run: 78 files, 0 errors.
- Identified: Detective Pikachu (2019 live action, [RUN]); no duplicate Chronicles files; 24 films + 4 miniseries + 7 shorts have Wikidata-sourced IDs [DOC], not yet TMDb-confirmed. 19 files remain unidentified and held.
- Next (needs the user): run the export and `tmdb_lookup.py verify/search/episodes` (section 8.6), decide D1-D7, then approve Phase 7.1 execution. Pokémon seasons 1-25 are untouched by design. 0.3.1.1 deployment is still awaiting approval.

## Phase 7.0 Pokémon audit complete (read-only); stopped for approval before any change (2026-12-02)
- Full results and plan: `POKEMON_AUDIT.md`. Nothing was renamed, moved, rewritten, scanned or refreshed; no Pokémon franchise created; plugin code untouched; Phase 7 implementation not started. Production still runs 0.3.1.0; the 0.3.1.1 upgrade is still awaiting your approval (see the section below).
- Everything is one series folder `/mnt/disk1/Anime/Pokemon` (Seasons 1-25 plus Season 0 with 97 non-episode files: 24 films, Chronicles, shorts, specials). **Seasons 1-25 (1,223 files) are correct; leave untouched.**
- **Main finding [RUN]:** 77 of the 97 Season 0 files are wrongly identified (matched by episode number to unrelated specials; 11 even sit on the real S1E44/45/48), 18 are unidentified, 2 are correct. Artwork is shared between files with the same episode number. By Jellyfin's code [SRC] episodes with the same season+episode share one watched/resume record (22 shared keys, 78 items today).
- Probable live-action film "Pokémon Detective Pikachu" (104 min) filed as an anime special.
- **Limits:** production API reads were denied by the permission classifier, so Jellyfin's live state was inferred from NFOs that Jellyfin rewrote on 2026-11-27; TMDb and Bulbapedia were unreachable (no verified TMDb movie IDs). 
- Needs from you: permission for a read-only production export of the Pokémon items (or an export), choice of option A/B per group (recommended: films to Movies with `[tmdbid-]`, rest as uniquely numbered specials or own series), a source for verified TMDb IDs, and a look at Detective Pikachu. `POKEMON_AUDIT.md` section 6.

## 0.3.1.1 prepared and rehearsed from the real production version 0.3.1.0; stopped at the approval gate (nothing deployed, Phase 7 not started) (2026-12-02)
- **Correction:** production runs **0.3.1.0 Active** (confirmed by the user). Earlier notes saying 0.3.0.0 / "0.3.1.0 never deployed" were wrong. Supported path: 0.3.1.0 -> 0.3.1.1 only (pins in `jfu-server.sh`); rollback returns to 0.3.1.0 and keeps all data.
- BUG-001 (card placement) and BUG-002 (franchise page stays) fixed in 0.3.1.1 (`6f67992`); root causes in the commit message and in `PRODUCTION_UPGRADE.md`.
- **BUG-003 (franchise -> Watchlist -> library; library -> Watchlist -> library) [RUN]: resolved by the 0.3.1.1 route handling, no further change.** Cause: any navigation to a non-listing route (the Watchlist) called `stop()` and disconnected the card observer; returning through Jellyfin's router (pushState) fires no event, so `listings()` never ran again and Jellyfin's fresh grid showed the originals without the card (franchise path: BUG-002 as well). `research/phase0/bug003.mjs` (35 checks) with four stand-ins for the Watchlist (real library tab, KefinTweaks-style replaceState + history bridge, other route by router, other route by hash write) x both paths: the exact 0.3.1.0 DLL fails (no card, Kai and Super visible, 20 failures; the `hash` variant reproduces both paths); 0.3.1.1 passes all.
- **Actual Watchlist provider [HYP/DOC]:** KefinTweaks (installed through JS Injector in production; not reproducible here by project rule). From its public source, as read by a subagent and not independently verified: the Watchlist is `#/<page>?pageTab=watchlist`, written with `history.replaceState`; it wraps `history.pushState/replaceState` itself, hides tab contents, listens for `hashchange`. Jellyfin Enhanced only documents it. Limitation: the exact production sequence was not reproduced with the real plugin; the stand-ins reproduce the mechanisms. **Manual check after the upgrade:** both Watchlist paths in the Anime library, with and without Hide originals.
- Upgrade rehearsal from the exact 0.3.1.0 artifact: 136 checks, 0 failed (`tools/production/rehearse_0311.sh`; settings changed to non-default before the upgrade; files, `settings.json`, collection ID, description and visibility byte/field-identical after upgrade, restart, rollback and full restore).
- Artifact unchanged: `~/jellyfin-unified-prod/artifact-0.3.1.1-7935392`. Commands and rollback: top of `PRODUCTION_UPGRADE.md`. Next: your approval.

## Production after the 0.3.0.0 upgrade (2026-12-01): safe to use; diagnosis in `PRODUCTION_UPGRADE.md`, "Production result"
- 0.3.0.0 Active since 19:56; same franchise `ca88e07b…`, **same collection `d15c425e…`**, sources resolved to the original series IDs, file still schema 1, File Transformation registration OK, reconciliation completed.
- The `verify` failures ("other collections unchanged", "item counts") and the matching `verify-upgrade` collection-count check are **false failures**: step 4 re-took the baseline after the franchise existed, and the scripts assume a pre-install baseline. The correct expectation is identical collections and counts (BoxSet 1).
- The "Error executing Scheduled Task" was 0.1.0.0's reconciler hit by shutdown (`upgrade` stopped Jellyfin 4 s after start): `Reconciler.Dispose` disposes the semaphore that `RunAsync` releases. Cosmetic; same code in 0.3.0.0; fix planned in 6.1.
- Still open with the user: the manual acceptance checklist; delete the `jfu-upgrade` API key and `~/jellyfin-unified-prod/api-key` when done.

## 0.3.1.0 prepared and rehearsed; stopped at the production upgrade approval gate (nothing deployed, Phase 7 not started)
- Artifact `~/jellyfin-unified-prod/artifact-0.3.1.0-7296cf9` (pins in `jfu-server.sh`), commands and rollback in `PRODUCTION_UPGRADE.md` (top section). Rehearsal `tools/production/rehearse_031.sh`: 288 checks passed.
- Presentation refinements done: artwork fallbacks, custom description (dashboard, `settings.json`), series on season cards, years/seasons metadata, no redirect (franchise page shown over the collection URL).
- Remaining: the user's approval, then the production steps listed in `PRODUCTION_UPGRADE.md` (user runs the privileged commands), then manual client checks. (Superseded: production runs 0.3.1.0, see the top section.)
- Limits: library counts, A-Z, non-name sorts and paging do not include cards; only Jellyfin Web shows cards/page; real playback decoding untested headless; 0.3.0.0 drops card opt-outs/descriptions if "Hide originals" is toggled there; native collection page logs one Jellyfin console error with `&fo=native`.
- Test commands: `node research/phase0/phase61.mjs|phase61_dashboard.mjs`, `phase61_art.py` (artwork fixtures), `phase61_shutdown.sh`, `python3 -B tools/production/test_jfu_api.py`.

## Phase 6 status (completion gate P6-G pending approval)
- Done: web client (`src/.../Web/`), hiding, editor panel, backend corrections, D-035; targeted validation round complete. 215 unit tests pass (`HiddenMembersTests`, `FranchiseSettingsTests` added).
- Browser acceptance (isolated instance; run `run_phase6.sh <Kai dir> <Super dir>` once, then): `phase6.mjs` (browser, hiding, restricted user, light/narrow checks), `phase6_editor.mjs` (editor workflows, conflict, restart-check mode), `phase6_play.mjs` (playback), `phase6_nonadmin.sh` (403s). All pass. Logs in `.data/phase6*.log`, screenshots `.data/shots/p6*.png`.
- Compatibility [RUN]: File Transformation 3.0.3.0 + Home Screen Sections 3.0.4.0 (production versions, `harness.sh hss`) + this plugin: 6 consecutive cold starts, no registration error, index.html carries both plugins' scripts, home page and Phase 6 suite unaffected. Gap: the production-only plugins (Plugin Pages, Jellyfin Enhanced, Meilisearch, Intro Skipper, Merge Versions) were not reproduced, so the single HSS "disposed service provider" race seen once at production install is neither reproduced nor ruled out. Our registration happens in `IHostedService.StartAsync` and tolerates a failure (client then simply absent; API unaffected).
- Playback [RUN, partial]: headless Firefox cannot decode Jellyfin's HLS here (native Play fails identically), so verified: play command targets the original item id with following entries queued and the stored resume position, server reports it now-playing, resume/watched state stored on the original item shows in the browser. Real decoding and progress reporting need a manual check in a normal browser.
- Defects found and fixed in this round: stale view list after editing and returning (browser cached views), series nodes labelled "(undefined)" in the editor (lowercase `type` discriminator), conflict (412) lost typed editor input, overlay colours wrong on the light theme (body background is transparent), unreadable "Show in timeline" button.
- Known flake (pre-existing): `RemediationEngineTests.EqualEpisodeNumbersKeepJellyfinsOrderNotTheIdOrder` asserts on random GUID order and fails about 1 run in 24.
- Documented limitations / deferred: no drag-and-drop reordering; no standalone fallback browser (needs File Transformation); hiding only in `#/movies`, `#/tv`, `#/list` of Jellyfin Web (search, home rows, native and third-party clients unaffected; the list's own count/paging still reflect the unhidden items).
- Next: P6-G approval; do not deploy or start Phase 7 without it.

## Current state
- **Remediation gate P5-G is complete and awaits your approval.** All P5- findings are resolved or documented (`CODE_REVIEW.md`, "Remediation of the Phase 4–5 review"); decision D-034. Phase 6 has not started.
- (Superseded: production runs 0.3.0.0 since 2026-12-01, see the top section.)
- Tests: 204 unit; runtime `run_phase5r.sh` 31 (new), Phase 3 105, Phase 4 50, Phase 5 59, all passing. Phase 4's four failed expectations were updated to the new semantics (default season position, lowest schema).
- Regression tests were written alongside the fixes, not shown failing on the old code.

## Next steps
1. You: approve gate P5-G (and D-034), then Phase 6 (web browser) with the requirements in `ROADMAP.md` ("Phase 6 requirements recorded at the P5-G review": optional per-franchise hiding of originals, off by default, stored outside franchise documents, presentation-only, reconciler-maintained resolved-member lookup, fail open, 404 for non-admins on newer-schema franchises).
2. Phase 6 clients must follow the paging contract (`Revision` / `ifRevision`, 412 restarts from page 0).
3. Before any production upgrade: new artifact, pins, rehearsal of upgrade and rollback (a series-only franchise now stays schema 1 and readable by 0.1.0.0), approval.

## Open items
- Limits: revision changes during scans and when the reconciler records a collection ID; timeline `TotalRecordCount` is before the access filter; fingerprint covers the listed account settings only; unnumbered seasons cannot be referenced by new edits (no stable identity); entry overrides are keyed by episode number (P5-L-4); sections do not de-duplicate episodes shared by two series nodes; explicit season positions reorder siblings only if set on each.
- Not confirmed from source: whether a policy change raises `IUserManager.OnUserUpdated` in 12.4 (no source clone was available; the event exists in the installed assemblies). The access fingerprint does not depend on it.
- Deferred earlier findings (L-2, M-3, L-3, L-4 of the first review, D-030) are unchanged; earlier L-3 (resolution cost) and L-2 (409 to 404) are now Phase 6 requirements.
- Automatic rename recovery is an open architectural question in `REVIEW_OPUS.md`.
- Specials are listed only under season 0. A series split across folders shows only the referenced folder.
- Old stopped container `jf-phase0` and its network still exist.

## Pitfalls
- Builds and tests run through `./build.sh <cmd>` (Docker); `dotnet` on the host has no SDK. Do not run `./build.sh` while a runtime suite runs: it replaces the mounted `dist/` folder.
- `/Items` without a user (an API key) shows collections in place of their members. Name a user in checks.
- Never create a collection by plain name (C9). Never look up identity with grouping on (I8).
- The collection ID is deterministic: a deleted-and-recreated BoxSet has the same ID.
- The first-ever collection can lose a concurrent add (C13): wait for the scan, then verify.
- Runtime suites take 5–15 minutes each; run in the background, logs under `research/phase0/.data/`. Run one at a time (shared instance).
- Jellyfin omits null properties from JSON responses. After a restart, wait for `/health`.
- `harness.sh reset` deletes the test server state; the run scripts also delete `.data/media`.
- Test credentials in the scripts are throwaway and for the test instance only.
