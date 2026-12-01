# Handoff

**Updated:** 2026-11-30 by Opus 5.5 (targeted review).

## Current state
- Phase 3 is **complete and stopped at its boundary**. Do not install on production or start Phase 4 without approval.
- Built: reconciler and triggers, recovery of interrupted writes, export/import, uninstall cleanup, dashboard page. Design: `ARCHITECTURE.md`; results: `TEST_PLAN.md`.
- Phases 2 and 3 are committed. Commit only when asked.
- D-025…D-028 are approved or user-directed. **D-028:** a series at a different path waits for approval; approval is a `PUT` with `If-Match` (no dashboard control).
- The repository is ready for the targeted Opus review.
- Production server and media were not modified.

## Next steps, in order
1. ~~Targeted Opus review~~ Done: `CODE_REVIEW.md`. Verdict: approved after corrections R-1 to R-3. No Critical or High findings.
2. Sonnet: apply R-1 to R-3 from the remediation table in `CODE_REVIEW.md`, then rerun `./build.sh` and `research/phase0/run_all.sh`.
3. Ask the user for GATE 2 (limited, supervised production install).
4. Phase 4 only after approval: flat and grouped section listing, overrides, groups, `items()`, `specials()` (F-1…F-4).

## Open items
- Automatic rename recovery is an open architectural question in `REVIEW_OPUS.md`.
- Known limitations: `REVIEW_OPUS.md`.
- The delay before delayed reconciliation is the plugin setting `ReconcileDelaySeconds` (default 30); the dashboard page does not expose it.
- Specials are listed only under season 0. A series split across folders shows only the referenced folder.
- Old stopped container `jf-phase0` and its network still exist.

## Pitfalls
- Never create a collection by plain name (C9). Never look up identity with grouping on (I8).
- The first-ever collection can lose a concurrent add (C13): wait for the scan, then verify.
- Do not run `./build.sh` while a runtime suite runs: it replaces the mounted `dist/` folder.
- `run_phase3.sh` takes about 10 minutes, longer than a foreground command limit.
- Jellyfin omits null properties from JSON responses. After a restart, wait for `/health`.
- `harness.sh reset` deletes the test server state; the run scripts also delete `.data/media`.
- Test credentials in the scripts are throwaway and for the test instance only.
