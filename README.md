# Jellyfin Franchise Organizer

A personal-use Jellyfin **12.4** plugin, in early development. It presents existing TV series, movies and specials as unified **franchises**, with virtual seasons, categories, timelines and custom viewing orders. It never moves, duplicates or modifies the underlying media or metadata. Playback, watched state and resume all use Jellyfin's original items.

## Status
**2026-12-02 (current): production runs Franchise Organizer 0.3.1.1 Active (upgrade from 0.3.1.0 completed). The Pokémon media audit/migration preparation (Phase 7.0/7.1) is documented in `POKEMON_AUDIT.md` and `tools/pokemon/`; nothing has been executed. The line below is historical.**

**2026-12-01: production runs 0.3.0.0 (Phase 6 web client) with one franchise; verification failures explained as procedural (`PRODUCTION_UPGRADE.md`). Phase 6.1 (franchise cards in library lists, direct navigation, series-like page, management in the dashboard) is approved; release 0.3.1.0 is built, pinned and rehearsed in the isolated instance (not deployed; the production upgrade awaits approval, see `PRODUCTION_UPGRADE.md`).**

**Phase 3 is complete in the test instance, reviewed and remediated (`CODE_REVIEW.md`). Installed on the production server with one franchise (2026-12-01); the user's manual client checks are pending (`PRODUCTION_INSTALL.md`). Phases 4 (organization API) and 5 (ordering and chronological timelines) are complete in the isolated instance and not yet deployed; the Phase 4–5 review findings were remediated (D-034) and the P5-G gate awaits approval.** Franchises are created and browsed through the REST API (see `ARCHITECTURE.md`), appear as one native collection each, and are repaired automatically after library changes. A series found at a different path (renamed, relocated or another copy) is used only after approval. A dashboard page offers status, reconcile, export, import and cleanup. There is no franchise browsing interface yet. The plugin is not installed on any production server (D-024).

## Build
Requires Docker only. The .NET 10 SDK image is pinned by digest.
```
./build.sh            # restore (locked), build, test, package into dist/FranchiseOrganizer/
LOCKED=0 ./build.sh   # after an intentional dependency change, to update packages.lock.json
```
Test instance commands are in `TEST_PLAN.md`.

## Documents
| File | Purpose |
|---|---|
| `PROJECT_BRIEF.md` | The original requirements |
| `FEASIBILITY.md` | Verified findings with source and runtime evidence |
| `ARCHITECTURE.md` | The recommended architecture and alternatives |
| `DECISIONS.md` | Decision records |
| `ROADMAP.md` | Phases and approval gates |
| `TEST_PLAN.md` | Acceptance and regression tests |
| `HANDOFF.md` | Current state and next task |
| `PRODUCTION_INSTALL.md` | Production installation, verification and rollback |
| `REVIEW_OPUS.md` | Scope for the targeted review before production |
| `CODE_REVIEW.md` | Review findings and remediation plan |
| `CLAUDE.md` | Standing instructions for Claude sessions |
| `research/phase0/` | Isolated test harness, Phase 0 probes and scale results |
| `src/`, `tests/` | Plugin and xUnit tests |
