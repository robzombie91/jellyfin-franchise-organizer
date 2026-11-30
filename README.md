# Jellyfin Franchise Organizer

A personal-use Jellyfin **12.4** plugin, in early development. It presents existing TV series, movies and specials as unified **franchises**, with virtual seasons, categories, timelines and custom viewing orders. It never moves, duplicates or modifies the underlying media or metadata. Playback, watched state and resume all use Jellyfin's original items.

## Status
**Phase 1 (skeleton and test harness) is complete. Awaiting approval to start Phase 2.** The plugin loads and answers `GET /FranchiseOrganizer/Health`. It has no franchise features yet and is not installed on any production server.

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
| `CLAUDE.md` | Standing instructions for Claude sessions |
| `research/phase0/` | Isolated test harness, Phase 0 probes and scale results |
| `src/`, `tests/` | Plugin and xUnit tests |
