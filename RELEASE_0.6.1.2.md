# Release 0.6.1.2: the inline episode browser in Timeline and Chronological

Status: **release candidate, built; NOT deployed.** Deployment waits for the user's go-ahead. Source: `master` at `d37dd4c` (fix `dcd8e77`, version `d37dd4c`). Not pushed. Maintenance patch.

## The defect and the correction
Manual acceptance of 0.6.1.1: the Carousel layout added to Timeline and Chronological is not what was asked for. The requirement is the **existing inline episode browser** of Seasons and By series (series selector, season selector, sideways episode thumbnails, previous/next arrows, numbering and titles, watched marks and resume progress, Play, Next Up, remembered series and season) in Timeline and Chronological too, independent of the timeline's own layout.

0.6.1.2 mounts that same component (`createEpisodeBrowser` in `episodes.js`, through `inlineBrowser` in `browser.js`) above the timeline. The page now reads:
1. Franchise hero. 2. Viewing mode controls. 3. The timeline's List/Grid/Carousel control. 4. **Episodes**: the inline series/season browser. 5. **Timeline** or **Chronological**: the main content in the chosen layout.

- The inline browser is always the sideways row here, shows the series selector when the franchise has more than one series, and has no layout control of its own (the List/Grid/Carousel control belongs to the timeline).
- It reads the franchise's flat sections (one request, made alongside the first timeline page) and never filters, reorders or redraws the timeline. Choosing a series or season changes only the browser.
- Its season is remembered per user, franchise and mode under the timeline's mode (`entries.manual` / `entries.chronological` in the existing preference map; no format change). The hero's "Next up" now opens the Next Up season in it.
- Kept: all List, Grid and Carousel layouts (0.6.1.1), manual and chronological order, anchored films, hidden entries, permissions (the browser shows what the sections show to that user), preferences, original item IDs for playback, watch history. No change to franchise documents, media, NFOs or collections.

## Testing: minimal, as instructed
Not run (waived): full suites, rehearsals, benchmarks, extensive visual testing. Existing 0.6.1.0 evidence (`RELEASE_0.6.1.md`) and 0.6.1.1 smoke evidence (`RELEASE_0.6.1.1.md`) stand.

Run:
- Compilation (`NO_TESTS=1 ./build.sh`) and `node --check` of the changed script.
- One isolated browser smoke test, `research/phase0/smoke9212.mjs`, on the mixed franchise Alpha Beta (two series, specials, films), from nothing saved: **ALL PASSED**. In both Timeline and Chronological: the series selector, the season selector (chips) and the sideways-scrolling episode row with thumbnails are physically present and visible, with previous/next controls; the page order is layout control, inline browser, timeline; the inline browser has no layout control; after switching series and season the main timeline's sequence of indexes and item IDs is identical to before; no new console errors. (A first run started from a remembered single-film entry, for which the shared component hides the season chips by design; the script now resets that user's preference first.)
- Evidence screenshots: `docs/phase9/screenshots-0.6.1.2/timeline-inline-browser.png`, `chronological-inline-browser.png`.
- Artifact checksum verification (below).
- Test debt carried from 0.6.1.1: `phase921.mjs` expects "Grid layout" buttons in the inline browsers (now List/Carousel); its timeline checks may also need to wait for the inline browser now present there.

## Artifact (source `d37dd4c`, built once from a clean clone)
| File | SHA-256 |
|---|---|
| Jellyfin.Plugin.FranchiseOrganizer.dll | `61a85a5b897c98946b4482759053eaf21a47a2221911511f0cc49400b79bdb59` |
| meta.json | `48f553e4430c6f23b1ad334211b68f1c3e71757ed812f8b832113d0c0d46daf8` |

DLL version `0.6.1.2+d37dd4c503746c5832628ba086614e4150167594`, `meta.json` 0.6.1.2, targetAbi 12.4.0.0. In `~/jellyfin-unified-prod/artifact-0.6.1.2-d37dd4c/`, write-protected, `sha256sum -c` OK. Pinned in `jfu-server.sh` (`V6102_*`; allowed pairs `0.6.1.1 -> 0.6.1.2` and `0.6.1.0 -> 0.6.1.2`, both compatible rollbacks) and `jfu-api.py` (0.6.1.2 marker `foCompanion`; the 0.6.1.1 and 0.6.1.0 markers still apply).

## Compatibility
Same document schema and preference format; no migration. Rollback to 0.6.1.1 (or 0.6.1.0) keeps everything; the season remembered in the timeline modes stays in the file, unused, until the next upgrade (rolling back to 0.6.1.0 additionally shows Carousel choices as the default layout, as noted for 0.6.1.1).

## Production procedure (Fish; you run the sudo steps; stop on any difference or failure)
First see what production runs: `python3 ~/Projects/Jellyfin-Unified/tools/production/jfu-api.py check` (0.6.1.1 or 0.6.1.0; both upgrade directly). In the rollback check below use the artifact folder of the version it reports.
```fish
# 1. artifact integrity (the new one, and the one a rollback returns to), then back to the repository
cd ~/jellyfin-unified-prod/artifact-0.6.1.2-d37dd4c; and sha256sum -c SHA256SUMS
cd ~/jellyfin-unified-prod/artifact-0.6.1.1-2c7e4c4; and sha256sum -c SHA256SUMS   # or artifact-0.6.1.0-1b60a6c if production runs 0.6.1.0
cd ~/Projects/Jellyfin-Unified
pwd    # must print the repository directory; stop if a check above failed
# 2. read-only state, baseline and export
python3 tools/production/jfu-api.py check
python3 tools/production/jfu-api.py config-baseline --focused
python3 tools/production/jfu-api.py export
python3 tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json
# 3. full backup (includes the plugin data and preferences)
sudo tools/production/jfu-server.sh backup
# 4. upgrade (pinned pairs 0.6.1.1 -> 0.6.1.2 and 0.6.1.0 -> 0.6.1.2 only)
sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.6.1.2-d37dd4c
# 5. after about a minute
python3 tools/production/jfu-api.py config-verify 0.6.1.2 --focused
python3 tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json
```
Hard-refresh the browser once after the upgrade.

Rollback (compatible; keeps all data and preferences):
```fish
cd ~/Projects/Jellyfin-Unified
ls -d /var/backups/jellyfin-unified/pre-upgrade-* | tail -1
sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<time>
python3 tools/production/jfu-api.py config-verify 0.6.1.1 --focused    # or 0.6.1.0, the version you upgraded from
```
Full restore (only if data were damaged; replaces everything since the backup, watch history included): `sudo tools/production/jfu-server.sh restore /var/backups/jellyfin-unified/<dated backup>`.

Stop conditions: any media/NFO difference, failed verify, reconciliation not InSync, plugin error in the journal, unhealthy server.

## Manual acceptance checklist (browser, hard-refresh once)
- [ ] Timeline and Chronological show, in order: the List/Grid/Carousel control, an **Episodes** section with the series selector (franchises with several series) and season chips or select, a sideways row of episode thumbnails with arrows, then the **Timeline/Chronological** content.
- [ ] Choosing a series or season changes only the Episodes row; the timeline below keeps its order (anchored films, specials and interleaved episodes in place) and its layout.
- [ ] Watched marks, resume progress and Play on the inline cards; "Next up" in the hero opens the Next Up season in the row.
- [ ] Reload and another device: the season chosen in each timeline mode is remembered; List/Grid/Carousel of the timeline still are.
- [ ] Seasons and By series are unchanged; a movie-only franchise still offers List/Grid/Carousel.
- [ ] Phone: the row swipes, selectors fit, Play is not overlapped.
