# Handoff

**Updated:** 2026-12-01 by Sonnet 5.5 (production preparation).

## Current state
- **Installed on production (2026-12-01)** and validated, with one franchise; see `PRODUCTION_INSTALL.md`. Awaiting the user's manual client checks. Rollback is documented and rehearsed.
- Preparation is done as far as possible without root: see `PRODUCTION_INSTALL.md`. sudo needs the user's password; do not work around it (for example through Docker).
- Release artifact: `~/jellyfin-unified-prod/artifact-70bf4b1/`; 304 runtime checks passed on it. Production media manifest: `~/jellyfin-unified-prod/media-before.json`.
- `tools/production/` (install, API, media and rehearsal scripts) is **uncommitted**.
- Rehearsals passed (44, and 42 production-like with no Collections library and NFO saver on). Production preflight reviewed; see `PRODUCTION_INSTALL.md`.
- The user should delete the production API key after their checks.
- The user asked that further half-hour test runs be postponed.

## Next steps
1. The user's manual validation; then decide on further franchises (not before the user agrees) or Phase 4.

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
