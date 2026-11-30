# Handoff

**Updated:** 2026-11-30 by Opus 5.5 (Phase 0).

## Current state
- Phase 0 is **complete and stopped at GATE 0**. No plugin code exists.
- The documents are written. The Docker test bed has been run and its container stopped. The probe scripts are in `research/phase0/`.
- The production server was not modified. Its configuration was not readable without sudo, and sudo was not used.

## Blocked on the user (GATE 0)
1. Approve or change `ARCHITECTURE.md` and decisions D-001…D-009 in `DECISIONS.md`.
2. **Toolchain choice** for Phase 1. Option (a) uses Docker, which is already installed and needs no host change. Option (b) is a host install.
   - (a) Build with the `mcr.microsoft.com/dotnet/sdk:10.0` Docker image. *(recommended)*
   - (b) `sudo pacman -S dotnet-sdk` (10.0.x, to match the installed 10.0.14 runtime).
3. Approve **File Transformation** (IAmParadox27) for installation, first in the test instance only.
4. Confirm the PoC pair **Dragon Ball Z Kai + Dragon Ball Super** (D-009), or name another pair.
5. Decide whether hiding originals through the global `EnableGroupingShowsIntoCollections`/`Movies` setting is acceptable (C4). This is not needed until Phase 3.
6. Optionally, run these read-only commands and paste the output. They print no credentials.
   ```
   ! sudo grep -hoE '<(EnableGrouping[A-Za-z]+|DisplaySpecialsWithinSeasons|EnableCaseSensitiveItemIds)>[^<]*' /etc/jellyfin/system.xml
   ! sudo ls /var/lib/jellyfin/plugins
   ! sudo grep -hoE '<(MetadataSavers|SaveLocalMetadata|EnableRealtimeMonitor)>.{0,80}' /var/lib/jellyfin/root/default/*/options.xml
   ```
   The paths assume the Arch package layout. If a path is missing, run `sudo find / -name system.xml -path '*jellyfin*'`.

## Next task (Sonnet 5.5, after GATE 0 approval)
**Phase 1 in `ROADMAP.md`:**
1. Run `git init` if it hasn't been done, and add `.gitignore` for `bin/`, `obj/`, `research/phase0/.token` and `research/phase0/state.json`.
2. Create the solution layout:
   - `src/Jellyfin.Plugin.FranchiseOrganizer` (net10.0, Jellyfin.Controller/Model 12.4.0 with `ExcludeAssets=runtime`)
   - `tests/…Tests` (xUnit)
   - `build.yaml` with targetAbi `12.4.0.0`
3. Build through the toolchain the user chose.
4. Extend the harness:
   - Create a `docker-compose.yml` for the test instance with an internal network, read-only media and a plugin volume mount.
   - Make `gen_media.sh` able to mirror the DBZ Kai and Super folder and NFO layout **by copying NFO text only**, with synthetic video. Run it only against copies, never against `/mnt`.
5. Run two smoke checks:
   - Install File Transformation in the test instance, inject a no-op `<script>`, and verify it loads in jellyfin-web 12.4 (W6).
   - Inspect a mixed BoxSet details page in the browser (C7). Record the results in `FEASIBILITY.md` §6 and §4.
6. Stop at "skeleton loads and answers `GET /FranchiseOrganizer/Health`". Do not implement the store or the resolver until Phase 2.

## Context for the next session
- To recreate the test bed: `bash gen_media.sh <dir>`, `docker network create --internal jf-phase0`, run `jellyfin/jellyfin:12.4` with `/media:ro`, then run `python -I jf.py setup && python -I jf.py libs` with `JF=http://<container-ip>:8096`.
  - The test credentials (`test`/`test`) are throwaway and apply to the test instance only.
  - The scratchpad copy of the source and container data is temporary. Re-clone using `research/phase0/source-commits.txt`.
- Pitfalls hit in Phase 0:
  - The test database stores GUIDs as uppercase hyphenated TEXT.
  - Creating the first-ever collection with `ids=` once produced an empty collection (C6). Always verify writes.
