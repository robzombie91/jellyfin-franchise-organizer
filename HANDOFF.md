# Handoff

**Updated:** 2026-11-30 by Sonnet 5.5 (Phase 2).

## Current state
- Phase 2 is **complete and stopped at GATE 2**. Do not start Phase 3 or install on production without approval.
- Built: FranchiseStore v1, resolver, `series()` nodes, one owned BoxSet per franchise, paged browse and admin API. Design: `ARCHITECTURE.md`; new decisions D-019…D-023; findings C9–C12, I8.
- Tests: 69 unit and 64 runtime checks passed (`TEST_PLAN.md`).
- **Phase 2 work is uncommitted.** Commit only when asked.
- Production server and media were not modified.

## Open items
- GATE 2: permission for a limited, supervised production install (D-016).
- The Opus review of data-integrity code listed in `ROADMAP.md` has not been done. Recommended before production: `Storage/`, `Resolution/`, `Projection/`, `Jellyfin/JellyfinCollectionGateway.cs`.
- Flat presentation and section overrides are stored and preserved but have no API to set or apply them (Phase 4).
- Browsing resolves live; the BoxSet changes only on create, update or `Sync` (Phase 3 adds the reconciler).
- Specials are listed only under season 0, never interleaved. A series split across several folders shows only the referenced folder.
- Administrators see the stored title and path of missing sources, and all franchise names.
- Atomic writes flush the file but not the directory. The store assumes one server process.
- Old stopped container `jf-phase0` and its network still exist.

## Next task (after approval): Phase 3
Reconciler (post-scan task and events), missing-media reporting, export/import, admin config page, uninstall cleanup. Acceptance: R-1…R-6, SG-4, SG-7.
- The reconciler must write through `FranchiseStore` with revision checks and `CollectionProjector`.

## Pitfalls
- Never create a collection by plain name (C9). Never look up identity with grouping on (I8).
- Jellyfin omits null properties from JSON responses.
- After a restart, wait for `/health` to return `Healthy`.
- `harness.sh reset` deletes the test server state; `run_phase2.sh` also deletes `.data/media`.
- Test credentials in the scripts are throwaway and for the test instance only.
