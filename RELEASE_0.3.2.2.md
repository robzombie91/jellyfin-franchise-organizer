# Release 0.3.2.2: maintenance (BUG-006 correction), frontend only
Status: **prepared, NOT deployed.** Production runs 0.3.2.1 (BUG-007 and BUG-008 accepted there, BUG-006 failed). Deployment needs the user's explicit approval; the user runs the `sudo` steps.

## Changes the user will see
- **BUG-006, franchise cards placed by Jellyfin's own sort order.** 0.3.2.1 compared the franchise name with the cards' visible titles, but Jellyfin orders by SortName. The real Movies library has forced sort titles (the MCU films sort as "mcu 0000000001", and others), so page 1's titles looked unordered, the direction was not recognised and the card went first. Now the SortNames of the page's items are used (one request per page): the card sits where Jellyfin's order puts it, ascending and descending, across page boundaries. Evidence: `PHASE_7_7_REPORT.md` section 7.7.1 (production Movies, read-only GET: 0 inversions by SortName; all five franchises land on the right page and slot).
- **Additional pagination fix:** when the order cannot be determined (another sort mode, or a failed lookup) the card is now shown once, on the first page only (before: on every page).
- **Additional hiding fix:** the originals of a franchise are hidden wherever its card belongs to the listing, also on pages that do not show the card (before: a member could stay visible on another page, seen in descending order).
- BUG-007 and BUG-008 are unchanged (their tests were rerun and pass).
No server logic, data model, setting, API contract or stored file changes. The SortName lookup is the signed-in user's own `GET Items?Ids=..&Fields=SortName` for the ids of cards already on their page; nothing wider.

## Artifact (reproducible)
Source commit `19c5a24` (embedded in the DLL version string), built twice with `tools/production/make-artifact.sh`: identical, `sha256sum -c` OK.
| File | SHA-256 |
|---|---|
| Jellyfin.Plugin.FranchiseOrganizer.dll | `1fda2c35c292627ac2ee180b4924eb7f6c2708593a8e4955e43436af60bb2f76` |
| meta.json | `7c0c5f0ac73bc700a22d58a374dc7c6bf5771218db75b2b4043b474270eb6c2b` |
Location `~/jellyfin-unified-prod/artifact-0.3.2.2-19c5a24/` (with `SHA256SUMS`). `jfu-server.sh` pins them (`V3122_*`), allows `0.3.2.1 -> 0.3.2.2` and treats the rollback to 0.3.2.1 as compatible (data kept; the rollback snapshot of the 0.3.2.1 plugin and its franchise data is taken by `upgrade`). `bash -n` OK; the installer itself was not run (it needs root and production).

## Testing (targeted; waived by the user: upgrade rehearsal, `run_all.sh`, Phase 7.6/7.7 repeat)
Accepted from the build: xUnit 247/247 (twice, two artifact builds). Earlier targeted runs on this code: `node --test tests/web` 16/16; `bug0062.mjs` 21/21 (fails on 0.3.2.1); `phase77.py` 16/16 + `phase77.mjs`; `phase76.py` 26/26 + `phase76.mjs`. New in this step: `test_jfu_api.py` 12/12 (focused verification recognises the 0.3.2.2 scripts, and a rollback to 0.3.2.1 by their markers, and notices a stale script). **Not run:** the upgrade 0.3.2.1 -> 0.3.2.2 and the rollback on a disposable instance (waived); the first real exercise is production, with the backup and rollback below.

## Production procedure (after approval; the user runs sudo)
```sh
cd ~/Projects/Jellyfin-Unified
# 0. verify the artifact
(cd ~/jellyfin-unified-prod/artifact-0.3.2.2-19c5a24 && sha256sum -c SHA256SUMS)
# 1. read-only, seconds: state, focused baseline (immediately before step 2; create/edit no franchise until step 4), export of the franchise configuration
python3 -I tools/production/jfu-api.py check
python3 -I tools/production/jfu-api.py config-baseline --focused
python3 -I tools/production/jfu-api.py export
# 2. fresh full backup, then verify the newest dated directory
sudo tools/production/jfu-server.sh backup
sudo ls -l /var/backups/jellyfin-unified/        # newest dated dir must hold COMPLETE, config.tar.gz, data.tar.gz
# 3. upgrade: it must print "using backup /var/backups/jellyfin-unified/<that dated dir>", never a pre-upgrade-* one
sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.3.2.2-19c5a24
# 4. focused acceptance (seconds)
python3 -I tools/production/jfu-api.py config-verify 0.3.2.2 --focused
```
**Rollback to 0.3.2.1** (if anything is off): `sudo ls /var/backups/jellyfin-unified/` for the newest `pre-upgrade-<timestamp>` created by step 3, then `sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<timestamp>`, then `python3 -I tools/production/jfu-api.py config-verify 0.3.2.1 --focused` (it checks the 0.3.2.1 scripts are served and the 0.3.2.2 one is not). Franchise data is not changed by either direction. Keep the 0.3.2.1 restore point (backup `20261203-191702`, snapshot `pre-upgrade-20261203-191821`) until 0.3.2.2 is accepted.

## Manual acceptance (user, actual Movies library; Ctrl+F5 first)
For **Matrix, Digimon, Dragon Ball, Pokémon, Yu-Gi-Oh!**: (1) ascending: each card exactly once, between its alphabetical neighbours (expected from the read-only analysis: Matrix page 1 after "The Matrix", Digimon page 1 before "Digimon: The Movie", Dragon Ball page 1 after "Django Unchained", Pokémon page 2 after "Pikachu's Vacation", Yu-Gi-Oh! end of page 2; the library may have changed since); (2) descending (Sort > Name again): the same franchises, mirrored, once each; (3) page through all pages: no card repeated, none missing, a card at a page edge appears on exactly one page; (4) cross-library hiding: the franchises' original films are not listed in Movies (or Anime), also on pages that do not carry the card; with hiding off they all return; (5) Anime and Shows listings still sort and show their cards; (6) BUG-007 (New franchise form finds movies) and BUG-008 (editor keeps the search after Add) still work; (7) browser console shows no `[FranchiseOrganizer]` warnings.

## Deferred (backlog, `ROADMAP.md` Phase 9)
Filter-aware pagination; custom franchise sort names; reading Jellyfin Web's active sort state directly (the direction is inferred from exact SortNames); other library sorting modes (date added, release date, random: card first on page 1 only); upstream investigation of Jellyfin's `Ids`-query permission behaviour (it ignores a user's library-folder restriction; not changed, not widened by the plugin). BUG-005 remains open. Phase 8 not begun.
