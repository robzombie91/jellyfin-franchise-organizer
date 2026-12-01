# Handoff

**Updated:** 2026-12-01 by Sonnet 5.5 (Phase 4).

## Current state
- **Phase 4 is complete in the isolated instance and stopped at its gate.** Production still runs 0.1.0.0 with one franchise; Phase 4 is **not deployed** and needs approval.
- Production manual acceptance (client playback, Home Screen Sections rows, deleting the API key) is **still outstanding** with the user and is separate from Phase 4.
- Phase 4: schema v2 with season, item and group entries, flat and grouped section listing, view editing API, overrides, episode and movie sources. Design: D-032, `ARCHITECTURE.md`. Plugin version 0.2.0.0.
- Tests: 148 unit; `phase4.py` 50 checks; Phase 2 65 and Phase 3 105 (regression); the earlier first-collection and production rehearsal suites were not rerun.
- Production tooling (`tools/production/`) still pins the 0.1.0.0 artifact; upgrading needs a new artifact, pins, a rehearsal, and the user's approval.

## Next steps
1. User decides: manual production acceptance; approval of D-032; Phase 5 (ordering and chronological timelines).
2. Before any production upgrade: rehearse upgrade from 0.1.0.0 (the migration was tested at runtime against the installed build's artifact) and rollback.

## Open items
- Phase 4 limits: no web interface yet; sections list all seasons of a series in memory (up to 200); a series season without a number is skipped; episode references match by their own provider IDs or path only; groups hold items, not seasons, and do not nest; the deferred review items (L-2, M-3, L-3) are unchanged.
- Automatic rename recovery is an open architectural question in `REVIEW_OPUS.md`.
- Known limitations: `REVIEW_OPUS.md` and `CODE_REVIEW.md`.
- The delay before delayed reconciliation is the plugin setting `ReconcileDelaySeconds` (default 30); the dashboard page does not expose it.
- Specials are listed only under season 0. A series split across folders shows only the referenced folder.
- Old stopped container `jf-phase0` and its network still exist.

## Pitfalls
- `/Items` without a user (an API key) shows collections in place of their members. Name a user in checks.
- Never create a collection by plain name (C9). Never look up identity with grouping on (I8).
- The first-ever collection can lose a concurrent add (C13): wait for the scan, then verify.
- Do not run `./build.sh` while a runtime suite runs: it replaces the mounted `dist/` folder.
- `run_all.sh` takes about 35 minutes; run it in the background. Keep its log under `research/phase0/.data/`.
- Jellyfin omits null properties from JSON responses. After a restart, wait for `/health`.
- `harness.sh reset` deletes the test server state; the run scripts also delete `.data/media`.
- Test credentials in the scripts are throwaway and for the test instance only.
