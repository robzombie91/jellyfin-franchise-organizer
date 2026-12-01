# Handoff

**Updated:** 2026-11-30 by Sonnet 5.5 (N-1).

## Current state
- Review remediation is **complete**, including N-1 (D-031). Status per finding: top of `CODE_REVIEW.md`.
- Tests on the final build: 132 unit; runtime Phase 3 105, Phase 2 65, admin page 10, Phase 1 18, first collection 106; no failures.
- D-029 and D-031 are approved. Deferred findings: `ROADMAP.md`.
- Production server and media were not modified. The plugin is not installed there.

## Next steps
1. Ask the user for GATE 2. Do not install without explicit permission.
2. If granted, follow the supervised-test checklist in `CODE_REVIEW.md` ("Verdict after remediation"). No production install procedure has been written or rehearsed yet.
3. Phase 4 only after approval.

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
- `run_all.sh` takes about 35 minutes; run it in the background. Keep its log under `research/phase0/.data/`.
- Jellyfin omits null properties from JSON responses. After a restart, wait for `/health`.
- `harness.sh reset` deletes the test server state; the run scripts also delete `.data/media`.
- Test credentials in the scripts are throwaway and for the test instance only.
