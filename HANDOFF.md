# Handoff

**Updated:** 2026-12-01 by Sonnet 5.5 (production preparation).

## Current state
- GATE 2 is granted for a limited, supervised installation. **Nothing is installed; production is unchanged.**
- Preparation is done as far as possible without root: see `PRODUCTION_INSTALL.md`. sudo needs the user's password; do not work around it (for example through Docker).
- Release artifact: `~/jellyfin-unified-prod/artifact-70bf4b1/`; 304 runtime checks passed on it. Production media manifest: `~/jellyfin-unified-prod/media-before.json`.
- `tools/production/` (install, API, media and rehearsal scripts) is **uncommitted**.
- Rehearsal: first run passed except two checks that failed because of a flaw in the check script (fixed). **The corrected rerun was stopped at the user's request during its backup step, so the corrected `verify` has not passed end to end.**
- The user asked that further half-hour test runs be postponed.

## Next steps
1. Rerun `tools/production/rehearse.sh` (a few minutes) and record the result in `PRODUCTION_INSTALL.md`. Do not install before it passes.
2. User runs `preflight` and provides an admin API key. Review metadata savers (likely enabled), then follow `PRODUCTION_INSTALL.md`.
3. Phase 4 only after approval.

## Open items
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
