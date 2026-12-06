# Release 0.6.1.1: minor browsing-layout bugfix

Status: **release candidate, built; NOT deployed.** Production runs 0.6.1.0 (all automated production verification checks passed; manual acceptance found this gap). Deployment waits for the user's go-ahead.
Source: `master` at `2c7e4c4` (feature `fbb0a5a`, version `2c7e4c4`). Not pushed. A maintenance patch, not a development phase.

## The defect and the fix
Manual acceptance of 0.6.1.0: the sideways card row (the inline episode browser's layout) existed in Seasons and By series only, and movie-only franchises had no layout choice.

| Surface | Layouts offered (0.6.1.1) |
|---|---|
| Seasons, By series (inline episode browser) | List, **Carousel** (the existing sideways row; a layout saved by 0.6.1.0 as "grid" still shows as Carousel) |
| Timeline, Chronological | List, Grid, **Carousel** (new: one horizontal row of the same entries, arrows, next page asked for when the end of the row comes near) |
| Shelf of a movie-only franchise (Seasons, By series) | **List, Grid, Carousel** (new; Grid is the poster grid it always showed) |

- The exact viewing order is untouched: every layout redraws the same loaded entries in the same order with the same original item IDs (anchored movies, specials and interleaved episodes sit where the timeline puts them); Play, watched marks, progress and Next Up are the same components as before. Switching costs no request.
- Remembered per user, franchise and mode in the existing preference maps. `carousel` is a new accepted value of the same optional `layouts` map: no schema change, no migration, revisions and conflict rules unchanged.
- Reused: `layoutControl`, `timelineCard`/`timelineRow`, `lazyArt`, the scroll arrows' styles. New code: `scrollTools`, `shelfRow`/`shelfSection`, the carousel end-of-row loader and three CSS rules.
- Not changed: media, NFOs, native collection membership, original item IDs, franchise documents.

## Testing: minimal only, by the user's explicit waiver
The user waived the extensive regression and rehearsal requirements for this patch. **Not run:** full xUnit, full web, full browser acceptance, historical phase scripts, `run_all.sh`, Docker upgrade/rollback rehearsal, screenshot comparison, performance benchmarks, repeated reproducibility builds, separate reviews. Existing 0.6.1.0 evidence (`RELEASE_0.6.1.md`: 428-check rehearsal, 105/105 browser acceptance, themes, performance) is reused, not repeated.

Run:
- Compilation of the whole solution (inside the targeted test run) and `node --check` on the changed script.
- Targeted preference test: `Phase921Tests` 15 passed (one new: `carousel` is valid in every mode and stays separate per mode).
- One isolated browser smoke test, `research/phase0/smoke9211.mjs`: **ALL PASSED** (Timeline and Chronological: three-button control, Carousel is one scrolling row, identical sequence of entries and item IDs as List, Grid keeps it, remembered after reload; Pokémon timeline carousel loads a bounded number of entries and the next page when scrolled to the end; Solo Films, a movie-only franchise, in Seasons and By series: control present, Grid/List/Carousel show the same films in the same order, remembered; Seasons keeps List/Carousel and shows 0.6.1.0's default row as Carousel; no new console errors). It first failed on a CSS defect (carousel cards stacked because the base list is a flex column), fixed and rerun.
- Artifact checksum verification (below).
- **Known test debt:** `phase921.mjs` (0.6.1.0 acceptance) still expects the inline browsers' two buttons to be named List and Grid; they are now List and Carousel. Update it before the next full regression run.
- `build.sh` gained an opt-in `NO_TESTS=1` (default unchanged: `./build.sh` still tests); it was used for the artifact build only.

## Artifact (source `2c7e4c4`, built once from a clean clone)
| File | SHA-256 |
|---|---|
| Jellyfin.Plugin.FranchiseOrganizer.dll | `6c66965588cf0dc359dfe028b4cf2fdca7fc18c5ca39cc1fa63881ec63299170` |
| meta.json | `70213cd4dab2c89f8466b4819cec82679762e8a3b479f3ad4f3d3e09b50a1e34` |

DLL version `0.6.1.1+2c7e4c416eb2cfe9c8bcb8320ab79acba7a276b1`, `meta.json` 0.6.1.1, targetAbi 12.4.0.0. In `~/jellyfin-unified-prod/artifact-0.6.1.1-2c7e4c4/`, write-protected, `sha256sum -c` OK. Pinned in `jfu-server.sh` (`V6101_*`, allowed pair `0.6.1.0 -> 0.6.1.1`, compatible rollback) and `jfu-api.py` (0.6.1.1 markers: `scrollTools`, `shelfSection`, `foListCarousel`; the 0.6.1.0 markers still apply).

## Compatibility
- **Upgrade 0.6.1.0 -> 0.6.1.1:** same document schema and preference format, no migration; existing layouts and remembered seasons read as before.
- **Rollback to 0.6.1.0 is compatible** (pair in the compatible list). A user's Carousel choice stays in their preference file (0.6.1.0 keeps unknown values when it merges) and is shown as that mode's default layout until the next upgrade. Rolling back further to 0.6.0.0 has the effect already documented in `RELEASE_0.6.1.md`.

## Production procedure (Fish; you run the sudo steps; stop on any difference or failure)
```fish
# 1. artifact integrity (the new one, and the one rollback returns to), then back to the repository
cd ~/jellyfin-unified-prod/artifact-0.6.1.1-2c7e4c4; and sha256sum -c SHA256SUMS
cd ~/jellyfin-unified-prod/artifact-0.6.1.0-1b60a6c; and sha256sum -c SHA256SUMS
cd ~/Projects/Jellyfin-Unified
pwd    # must print the repository directory; stop if a check above failed
# 2. read-only state, baseline and export (expect 0.6.1.0 Active)
python3 tools/production/jfu-api.py check
python3 tools/production/jfu-api.py config-baseline --focused
python3 tools/production/jfu-api.py export
python3 tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json
# 3. full backup (includes the plugin data and preferences)
sudo tools/production/jfu-server.sh backup
# 4. upgrade (pinned pair 0.6.1.0 -> 0.6.1.1 only)
sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.6.1.1-2c7e4c4
# 5. after about a minute
python3 tools/production/jfu-api.py config-verify 0.6.1.1 --focused
python3 tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json
```
Hard-refresh the browser once after the upgrade (new script and styles).

Rollback (compatible; keeps all data and preferences):
```fish
ls -d /var/backups/jellyfin-unified/pre-upgrade-* | tail -1
sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<time>
python3 tools/production/jfu-api.py config-verify 0.6.1.0 --focused
```
Full restore (only if data were damaged; replaces everything since the backup, watch history included): `sudo tools/production/jfu-server.sh restore /var/backups/jellyfin-unified/<dated backup>`.

Stop conditions: any media/NFO difference, failed verify, reconciliation not InSync, plugin error in the journal, unhealthy server.

## Manual acceptance checklist (browser, hard-refresh once)
- [ ] Timeline and Chronological show List, Grid and Carousel buttons; Carousel is one sideways row with arrows (touch: swipe); scrolling to its end loads more entries.
- [ ] The order is identical in List, Grid and Carousel (anchored movies, specials and interleaved episodes in place); Play from a card queues from that entry; watched marks and progress are shown.
- [ ] The choice is remembered per mode after a reload and on another device.
- [ ] A movie-only franchise offers List, Grid and Carousel in Seasons and By series, with the same films in the same order.
- [ ] Seasons and By series still show their episode browser with List and Carousel; what you had saved still looks the same.
- [ ] Phone: the carousel swipes, the buttons are comfortably tappable, nothing overlaps the Play button.
