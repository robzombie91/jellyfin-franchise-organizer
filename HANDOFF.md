# Handoff

**Updated:** 2026-12-01 by Opus 5.5 (Phase 4–5 targeted review).

## Current state
- **Phase 5 is complete in the isolated instance and stopped at its gate.** Production still runs 0.1.0.0 with one franchise; Phases 4 and 5 are **not deployed** and need approval. Production manual acceptance (client playback, Home Screen Sections rows, deleting the API key) is still outstanding with the user.
- Phase 5 is accepted; D-032 and D-033 are approved. Phase 5: schema 3; manual and chronological timelines; anchors between episodes; entry date overrides; paged timeline and next-entry APIs.
- **Remediation gate P5-G is open.** The Phase 4–5 targeted review (`CODE_REVIEW.md`, section "Phase 4–5 targeted review", IDs prefixed `P5-`) found 1 High, 6 Medium and 7 Low findings, from source reading only. Phase 6 has not started and must wait for P5-R-1 to P5-R-6.
- Phase 4 follow-ups done: no season truncation, unnumbered seasons kept, decimal positions, downgrade limits documented (D-033).
- Tests: 175 unit; `phase5.py` 59; regression `phase4.py` 50 and Phase 2 65. Phase 3 and the first-collection and production rehearsal suites were not rerun (reconciler, projector and install tooling are unchanged).
- Performance (test instance): 3,120-entry timeline, first page 102 ms cold, warm median 30 ms, p95 39 ms.
- Production tooling still pins the 0.1.0.0 artifact. A production upgrade needs a new artifact, pins, a rehearsal (including the downgrade limits) and approval.

## Next steps
1. Remediate gate P5-G in this order: P5-R-1 (P5-H-1, seasons numbered by year), P5-R-2 (P5-M-4, migration without an edit), P5-R-3 (P5-M-6, page revision), P5-R-4 (P5-M-2, P5-M-3, hidden and anchored sections), P5-R-5 (P5-L-1, Next with no item), P5-R-6 (check P5-Q-1). Unit tests for each; runtime checks in the isolated instance for P5-H-1 and P5-M-4. P5-R-7 can be scheduled later.
2. Then Phase 6 (web browser), including the approved optional, reversible, presentation-only hiding of original franchise members (off by default). Keep its switch in plugin configuration, not in franchise documents, and plan a reconciler-maintained resolved-member cache (earlier L-3). Map newer-schema 409 to 404 for non-admins (earlier L-2).
3. User decides: production manual acceptance. Before any production upgrade: rehearse upgrade and rollback with the newer build (after P5-M-4 is fixed).

## Open items
- Limits: no web interface yet; a franchise-wide timeline is built in memory from a cached per-series index (fine at thousands of entries, not designed for hundreds of thousands); anchors need a series shown in the same view; section positions do not affect chronological order; episode references match by their own provider IDs or path only; groups hold items, not seasons, and do not nest. Deferred review items L-2, M-3, L-3 are unchanged.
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
