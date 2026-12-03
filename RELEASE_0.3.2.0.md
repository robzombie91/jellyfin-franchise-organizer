# Release 0.3.2.0 — maintenance (BUG-004)

Status: **prepared, NOT deployed.** Production runs 0.3.1.1. Deployment needs the user's explicit approval and the user runs `sudo` steps themselves.

## What changes for the user
- **Each franchise can choose the library (or libraries) where its card appears** ("Show the card in:" in the plugin settings page). By default nothing changes: a franchise with no choice keeps *automatic* placement (every library that holds one of its members), exactly as in 0.3.1.1.
- A choice is stored by Jellyfin's stable library ID (with name and path as a fallback if a library is renamed; a library ID follows the library's **name** [RUN], so a rename is followed through its path).
- **Hide originals** now hides a franchise's members in *every* library they appear in, also libraries that do not show the card (e.g. card in Anime, Pokémon films hidden in Movies). It only hides what the viewing user can replace with a reachable card: a user who cannot open any chosen library sees no card and nothing hidden (fail open). Unreadable settings, an unreachable franchise page or a failed lookup all fall back to showing everything.
- Presentation only: library listing pages. Search, home, collections and playback are unchanged and always use the original item IDs. No media, NFO, metadata, watch state or franchise document is touched; the franchise files are byte-identical before and after the upgrade [RUN].

## Not in this release
BUG-005 (Digimon film "missing from Chronological") did not reproduce; pending the production console check (PHASE_7_6_REPORT.md §2). The ordering engine is unchanged.

## Artifact (reproducible)
Source commit `3a72aed` (the commit is embedded in the DLL's version string). Built twice with `tools/production/make-artifact.sh` in the pinned SDK image: identical hashes.

| File | SHA-256 |
|---|---|
| Jellyfin.Plugin.FranchiseOrganizer.dll | `a40c11b8f0f3a3f9deca619164c54f5dce4851067d6efe017907dfff90b0bb15` |
| meta.json | `4d775b6e70d2f0b8b244b8cc6f671b7422c41034d392ab801276c64954698135` |

Location: `~/jellyfin-unified-prod/artifact-0.3.2.0-3a72aed/` (with `SHA256SUMS`). `tools/production/jfu-server.sh` pins exactly these hashes (`V312_*`) and refuses anything else.

## Compatibility
- Settings: `settings.json` gains an optional `displayLibraries` map. Absent = automatic. 0.3.2.0 reads 0.3.1.1's file unchanged and does not rewrite it until a choice is made.
- Rollback to 0.3.1.1 keeps all data (`jfu-server.sh rollback-upgrade`, same schema). 0.3.1.1 ignores `displayLibraries`: cards return to automatic placement and hiding applies where the card shows. **If any settings change is made under 0.3.1.1 after a rollback, the choice is dropped** (re-choose after upgrading again).

## Procedure (for the approval gate; see PRODUCTION_UPGRADE.md for the general steps)
1. `tools/production/jfu-api.py config-baseline` (GET only; covers every franchise present) and `export`.
2. `sudo tools/production/jfu-server.sh backup`, then `sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.3.2.0-3a72aed`.
3. `tools/production/jfu-api.py config-verify 0.3.2.0`; check the Anime library listing in the browser.
4. Per franchise, choose its card libraries in the settings page (Pokémon, Digimon, Dragon Ball), one at a time.
5. Roll back with `sudo tools/production/jfu-server.sh rollback-upgrade <snapshot>` if anything differs.

## Rehearsal result (2026-12-03)
`tools/production/rehearse_0312.sh`: exact 0.3.1.1 -> 0.3.2.0, restart, explicit choice, restricted users, unreadable settings, rollback to 0.3.1.1, upgrade again, full restore. **247 PASS, 0 FAIL.** Two franchises (hiding + description on one, defaults on the other): franchise files and settings.json byte-identical; automatic placement stays the default; the explicit choice (card in Movies, originals hidden in Anime) survives a restart; native collections list the original items; no media or NFO change.
Earlier run flaws, fixed in the tooling and not in the plugin: a wrong expectation (a user who sees no member has no card, `LibraryEntries.cs:95`) and a verifier that counted users created after the baseline as differences.
Regression: xUnit 245/245, `phase76`, `phase74` as in `f1a0e4c`; `smoke.py` corrected (web injected, api pass).
