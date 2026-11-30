# Handoff

**Updated:** 2026-11-30 by Sonnet 5.5 (Phase 1).

## Current state
- Phase 1 is **complete and stopped at its boundary**. Do not start Phase 2 without approval.
- GATE 0 was approved. Safeguards are D-010…D-018 and SG-1…SG-8.
- The plugin skeleton loads in the isolated 12.4 instance and answers `GET /FranchiseOrganizer/Health` (authenticated; returns `{"Status":"ok","Version":"0.1.0.0"}`).
- Build: `./build.sh`. Test commands and results: `TEST_PLAN.md`. Web findings: `FEASIBILITY.md` C7, C8, W6–W9.
- Production server not modified. Global collection grouping stays off (D-006).

## Deviations and notes
- File Transformation registration lives in the test-only `research/phase0/ft-probe/`, not in the product plugin. The product `WebClient` component is Phase 6. The probe shows a working registration pattern.
- The Phase 1 exit criterion in `ROADMAP.md` now names the Health endpoint (there is no franchise API yet).
- The earlier handoff said to run the mirror "only against copies, never against `/mnt`". It was run with the two real series folders under `/mnt/disk1/Anime` as **read-only sources** (names listed, `.nfo` files copied); all output went to `research/phase0/.data/` (gitignored). Copied NFO hashes matched the originals. **Confirm this is acceptable before running it again.**
- Test-project packages added: `Microsoft.NET.Test.Sdk` 18.12.0, `xunit` 2.9.3, `xunit.runner.visualstudio` 3.1.5.

## Open items
- Opus review of the harness (`ROADMAP.md` Phase 1 model column) has not been done.
- Not verified: grouping view and native clients (C8); the web client rendering under a failing transformation in a browser (served bytes were compared instead).
- The stopped Phase 0 container `jf-phase0` and its network still exist. Its bind mounts point at an old scratchpad. Remove when convenient.
- Optional read-only production settings check, unchanged from Phase 0:
  ```
  ! sudo grep -hoE '<(EnableGrouping[A-Za-z]+|DisplaySpecialsWithinSeasons|EnableCaseSensitiveItemIds)>[^<]*' /etc/jellyfin/system.xml
  ! sudo ls /var/lib/jellyfin/plugins
  ! sudo grep -hoE '<(MetadataSavers|SaveLocalMetadata|EnableRealtimeMonitor)>.{0,80}' /var/lib/jellyfin/root/default/*/options.xml
  ```

## Next task (after approval): Phase 2
FranchiseStore v1, durable refs, ReferenceResolver, `series()` rule, one projected BoxSet, paged browse API. Acceptance: PoC-1…PoC-8 and SG-1, SG-2, SG-4, SG-5, SG-8.
- Read D-010…D-017 first. Opus reviews data-integrity code.
- Verify early that the BoxSet ownership marker survives rescan and restart (D-013, [HYP]).
- The native BoxSet page groups by type and ignores cross-type order (C7).

## Pitfalls
- After a restart, wait for `/health` to return `Healthy`; the startup server answers some routes earlier.
- Creating the first-ever collection with `ids=` once produced an empty collection (C6). Create, then add items, then verify.
- The test database stores GUIDs as uppercase hyphenated TEXT.
- Test credentials (`test`/`test`, `viewer`/`viewer`) are throwaway and for the test instance only.
