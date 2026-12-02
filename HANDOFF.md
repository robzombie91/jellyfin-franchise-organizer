## Phase 6 status (completion gate P6-G pending approval)
- Done: web client (`src/.../Web/`), hiding (`Hiding/`, `FranchiseSettings`), editor panel, backend corrections, D-035. 207 unit tests pass.
- Acceptance: `research/phase0/run_phase6.sh <Kai dir> <Super dir>` then `node phase6.mjs $JF ./.data/shots <franchiseId> x` (18/18 pass; log `.data/phase6.log`, screenshots `.data/shots/p6-*.png`).
- Not yet covered: automated editor flows (only manually inspected), HiddenMembers unit tests beyond FranchiseSettings, third-party plugin / Home Screen Sections compatibility run, standalone fallback page.
- Next: review at P6-G; do not deploy or start Phase 7 without approval.

# Handoff

**Updated:** 2026-12-01 by Sonnet 5.5 (Phase 4–5 remediation).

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
