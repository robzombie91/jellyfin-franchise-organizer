## Production upgrade preparation (approval gate pending)
- Release 0.3.0.0, commit `981ed31`, artifact `~/jellyfin-unified-prod/artifact-0.3.0.0-981ed31/` (DLL sha256 `d1b679ea…941a`), reproducible via `tools/production/make-artifact.sh`.
- `jfu-server.sh` gained `upgrade`, `rollback-upgrade`, multi-build `install`/`uninstall`; `jfu-api.py` gained `verify-upgrade` and `verify --edited`. Rehearsal `tools/production/rehearse_upgrade.sh`: 231 checks, 0 failures. All in `PRODUCTION_UPGRADE.md` (procedure, rollback, limitations, manual acceptance checklist).
- Nothing applied to production. Next: user's approval, then the supervised upgrade; Pokémon/WWE validation and Phase 7 not started.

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
- Production still runs 0.1.0.0 with one franchise; Phases 4, 5 and this remediation are **not deployed**. Production manual acceptance is still outstanding with you.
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
