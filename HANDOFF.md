# Handoff

**Updated:** 2026-11-30 by Sonnet 5.5 (review remediation).

## Current state
- Review remediation is **complete up to a stop point**. Status per finding: top of `CODE_REVIEW.md`.
- R-1 and R-2 are resolved. R-3's runtime scenario found **N-1** (one interrupted first-collection case), reported and not fixed.
- Tests: 127 unit; runtime Phase 3 105/105, Phase 2 65/65, admin page 10/10, Phase 1 18/18; first collection 50 passed, **1 expected failure** (N-1). `run_all.sh` therefore exits 1.
- D-029 is **proposed**. D-030 records the deferrals.
- Production server and media were not modified.

## Next steps
1. The user chooses an option for N-1 (`CODE_REVIEW.md`) and approves or changes D-029.
2. Apply it, rerun `./build.sh` and `research/phase0/run_all.sh`.
3. Ask for GATE 2. Before any supervised production test: confirm a Collections library already exists, export the configuration, start with one franchise.
4. Phase 4 only after approval.

## Open items
- Automatic rename recovery is an open architectural question in `REVIEW_OPUS.md`.
- Known limitations: `REVIEW_OPUS.md` and `CODE_REVIEW.md`.
- The delay before delayed reconciliation is the plugin setting `ReconcileDelaySeconds` (default 30); the dashboard page does not expose it.
- Specials are listed only under season 0. A series split across folders shows only the referenced folder.
- Old stopped container `jf-phase0` and its network still exist.

## Pitfalls
- Never create a collection by plain name (C9). Never look up identity with grouping on (I8).
- The first-ever collection can lose a concurrent add (C13): wait for the scan, then verify.
- Do not run `./build.sh` while a runtime suite runs: it replaces the mounted `dist/` folder.
- `run_all.sh` takes about 25 minutes; run it in the background. Keep its log under `research/phase0/.data/`.
- Jellyfin omits null properties from JSON responses. After a restart, wait for `/health`.
- `harness.sh reset` deletes the test server state; the run scripts also delete `.data/media`.
- Test credentials in the scripts are throwaway and for the test instance only.
