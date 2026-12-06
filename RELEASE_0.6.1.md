# Release 0.6.1.0: browsing layouts (Phase 9.2.1)

Status: **release candidate, built and rehearsed; NOT deployed.** Production runs 0.6.0.0. Deployment waits for the user's go-ahead (production deployment gate).
Source: `master` at `1b60a6c` (merge `5ea69db` of `phase-9.2.1-browsing-layouts`, review remediation `1d288f1`). Not pushed.

## What the user gets
- **List and Grid in every viewing mode.** Seasons and By series: Grid is the sideways card row, List a vertical list with larger rows. Timeline and Chronological: List is the existing list, Grid a wrapping card grid. Switching costs no request and keeps the same entries, order and item IDs; the first visible entry stays where it is on the screen.
- **By series has the inline episode browser**: a series selector, then that series' seasons (chips, or a select when there are more than 14), under the series cards.
- **Remembered per user, franchise and mode**: the layout (defaults: Grid for Seasons and By series, List for the timelines) and the entry last opened in the inline browser (season or film). Explicitly choosing Next Up overrides the remembered season. Stored with the viewing preferences on the server, so it follows the user across browsers and devices.
- **Refined Play control**: a 44 x 44 px target with a 32 px chip at the bottom right of the artwork, clear of watched marks, progress bars and badges, readable in light and dark themes; named after what it plays ("Play S1:E3 · Title").

## Review and remediation (focused review against 0.6.0.0, `PHASE_9_2_1_REPORT.md` §6)
No Critical or High findings. All Medium findings were fixed.

| ID | Severity | New/pre-existing | Finding | Fix |
|---|---|---|---|---|
| M1 | Medium | new | Switching layout scrolled the first entry to the top of the page; at the top of the page this moved the controls out of view. | The first visible entry keeps its screen position (the page scrolls by exactly the distance it moved); at the top nothing moves [RUN]. |
| M2 | Medium | new (a consequence of remembering the season) | With two tabs open, remembering a season in one made a later layout choice in the other fail with "changed elsewhere". | A refused write that holds only layouts and entries is retried once (at most twice) when the server's values for exactly those modes are what this page last knew; a newer choice for the same mode is never overwritten, and writes that include the mode or order follow the D-041 rule unchanged (4 unit tests). |
| L1 | Low | new | Switching layout while a season was still loading showed "Nothing in this entry" (or threw after a failed load). | Repaints only when cards are there; otherwise the load paints in the new layout. |
| L2 | Low | new | A timeline's observers stayed connected when the page was re-rendered into another mode. | Disconnected on every render. |
| L3 | Low | new | Timeline and grid Play buttons were named only "Play"/"Resume". | Named after their entry. |
| L4 | Low | new | Up/Down did not move between rows in the inline List. | They do (Left/Right as before). |
| — | Low | pre-existing | `TypeError: w.find is not a function` (Jellyfin Web's React Router) after a full reload of a franchise page; also on 0.6.0.0 [RUN]. | Not ours; page renders normally. |

Checked without findings: original item IDs in every queue and Play button; watched marks, progress, Next Up and resume; hidden seasons and episodes and anchored films in every mode and layout; restricted users (a hidden franchise is 404, preferences are per user); removed views, seasons, series and members (a remembered key that no longer exists is ignored, Next Up decides); 0.6.0.0 preference files read unchanged and not rewritten; observers and listeners disposed on navigation (DOM element count stable over repeated switching); no extra requests when switching layout.

## Test evidence (risk-based; source `1b60a6c` unless noted)
| Suite | Result |
|---|---|
| xUnit (`./build.sh`, both reproducible builds) | 376 passed, 0 failed |
| Web unit tests (`node --test tests/web`) | 92 passed (88 + 4 for M2) |
| Browser acceptance `research/phase0/phase921.mjs` (extended in the review: hidden season and anchored film in Seasons/By series x List/Grid and in the timelines, control position on switch, Play names) | 105/105 |
| Phase 9.3 franchise page regression `phase93.mjs` | 85/85 |
| Real light and dark themes `light921.mjs` (contrast, Play placement, layout control) | 25/25 |
| Preferences API `phase921_api.py` (incl. a real 0.6.0.0 rollback via copy; backend unchanged by the review) | 38/38 (pre-review build) |
| Phase 9.2 editor regression `phase92.mjs` | 96 passed (pre-review build; the review did not touch the editor) |
| **Upgrade rehearsal `tools/production/rehearse_0610.sh`** (the exact released 0.6.0.0 artifact, then 0.6.1.0): 0.6.0.0 -> 0.6.1.0 -> restart -> rollback to 0.6.0.0 -> 0.6.1.0 | **428 PASS, 0 FAIL** (`research/phase0/.data/rehearsal-0610.log`) |

`run_all.sh` was not run (no change to data integrity, migration or playback state).
Screenshots: `docs/phase9/screenshots-9.2.1/` (every mode in List and Grid, light and dark, desktop, tablet and phone, mixed and movie-only franchises, Pokémon).

What the rehearsal proved (two franchises, custom poster and backdrop, a hidden episode, a second order, an anchored film, two users with watched items and a resume position, preferences saved under 0.6.0.0):
- Franchise files, `settings.json`, artwork, collections and membership, orders, anchors and hidden entries byte-identical after the upgrade, a restart, the rollback and the second upgrade; original item IDs, per-user visibility, watched status and resume position unchanged; no media or NFO change.
- Preference files written by 0.6.0.0 are byte-identical after the upgrade and read back with the same view, mode and revision (no migration, no rewrite).
- Under 0.6.1.0: layouts and remembered entries saved for two users on two franchises without changing the saved mode or order; a stale write refused (409, nothing changed); one user's choices never visible to another; no franchise document or ETag changed; all kept byte-identical over a restart.
- Rollback to 0.6.0.0: preference files untouched while nobody changes a preference, and 0.6.0.0 serves order, mode and revision as saved. An administrative edit made under 0.6.1.0 survived the rollback; one made under 0.6.0.0 survived the second upgrade.
- **A preference change made under 0.6.0.0** rewrote only that user's file: that user's layouts and remembered seasons were dropped (for all their franchises), mode and revision kept and continued; the other user's file stayed byte-identical and their layouts were back after the second upgrade.
- Both artifact folders byte-identical to their `SHA256SUMS` after the rehearsal (only copies are installed).

## Preference storage and compatibility
Same file (`preferences/<userId>.json`, schema 1). Two optional per-mode maps were added to each franchise entry: `layouts` (mode -> `list`|`grid`) and `entries` (mode -> entry key, at most 80 characters). They are left out of the file when empty, so a user who never chose a layout has a file in exactly the 0.6.0.0 format. Revisions, `IfRev`, 409 on stale writes and reset tombstones are unchanged (D-041); the one client-side retry is described under M2 (D-043).

## Rollback compatibility
Same document schema, no migration. **Rollback to 0.6.0.0 is compatible** (`rollback-upgrade` pair `0.6.0.0>0.6.1.0` is in the compatible list): franchise files, settings, artwork, administrative edits and the preferences folder are kept; only the plugin is replaced. 0.6.0.0 ignores the new maps. **Known effect:** if a user changes a viewing preference while 0.6.0.0 runs, 0.6.0.0 rewrites that user's file and their layouts and remembered seasons are lost (all their franchises); their mode, order and revision survive. Other users are not affected. The rollback command prints this.

## Artifact (source commit `1b60a6c`, built twice from clean clones: identical)
| File | SHA-256 |
|---|---|
| Jellyfin.Plugin.FranchiseOrganizer.dll | `f7ebbc000a0f92547b6838849114071e6f92ccaeb54a15c2ebbba08239472fd2` |
| meta.json | `4a0cae924176a0ae298041b4704d803f4994b598ff7ebd9e5f1f5e9a89be03e1` |

DLL version `0.6.1.0+1b60a6c297f21b72ecbb59f4d07e4447a6b339a2`, `meta.json` version 0.6.1.0, targetAbi 12.4.0.0. Copied to `~/jellyfin-unified-prod/artifact-0.6.1.0-1b60a6c/` (write-protected, `sha256sum -c` OK). Pinned in `jfu-server.sh` (`V610_*`, allowed pair `0.6.0.0 -> 0.6.1.0`, compatible rollback with the note above) and `jfu-api.py` (0.6.1.0 markers: `setLayout`, `layoutControl`, `timelineCard`, `untouched`, `foLayoutControl`). The rehearsal installed copies of this artifact and of the released 0.6.0.0 artifact, never the archived folders.

## Production procedure (Fish; you run the sudo steps; stop on any difference or failure)
```fish
cd ~/Projects/Jellyfin-Unified
# 1. artifact integrity (both: the new one, and the one rollback returns to)
begin; cd ~/jellyfin-unified-prod/artifact-0.6.1.0-1b60a6c; and sha256sum -c SHA256SUMS; end
begin; cd ~/jellyfin-unified-prod/artifact-0.6.0.0-8e1e5bd; and sha256sum -c SHA256SUMS; end
# 2. read-only state, baseline and export (expect 0.6.0.0 Active)
python3 tools/production/jfu-api.py check
python3 tools/production/jfu-api.py config-baseline --focused
python3 tools/production/jfu-api.py export
python3 tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json
# 3. full backup (includes the plugin data and preferences; Jellyfin's own backup does not)
sudo tools/production/jfu-server.sh backup
# 4. upgrade (pinned pair 0.6.0.0 -> 0.6.1.0 only)
sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.6.1.0-1b60a6c
# 5. after about a minute
python3 tools/production/jfu-api.py config-verify 0.6.1.0 --focused
python3 tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json
```
Hard-refresh the browser once after the upgrade (new scripts and styles).

Rollback (compatible; keeps all data and preferences; read the printed note about layouts):
```fish
ls -d /var/backups/jellyfin-unified/pre-upgrade-* | tail -1
sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<time>
python3 tools/production/jfu-api.py config-verify 0.6.0.0 --focused
```
Full restore (only if data were damaged; replaces everything since the backup, watch history included): `sudo tools/production/jfu-server.sh restore /var/backups/jellyfin-unified/<dated backup>`.

Stop conditions: any media/NFO difference, failed verify, reconciliation not InSync, plugin error in the journal, unhealthy server.

## Manual acceptance checklist (browser, hard-refresh once)
- [ ] Existing franchises open as before in the mode and order you had saved; custom artwork unchanged.
- [ ] Each mode (Seasons, By series, Timeline, Chronological) has the List/Grid control at the right; both layouts show the same entries in the same order; switching does not jump the page.
- [ ] By series: choose a series, then a season; the episodes appear inline below the selector, the series cards stay below.
- [ ] Reload, and open the page in another browser or on the phone: each mode keeps its layout, and Seasons/By series reopen the season you last looked at.
- [ ] "Next up" (hero button or chip) opens the Next Up season even when another season was remembered; reload: that season is now remembered.
- [ ] Play buttons sit at the bottom right of the artwork, clear of watched ticks, progress bars and badges, in the dark and the light theme; tapping one on the phone plays the right item.
- [ ] Hidden seasons and episodes stay hidden; anchored films appear where you placed them, in List and Grid.
- [ ] A restricted user sees only what they saw before; their layout choices do not affect yours.
- [ ] Existing playback: Play, Resume, Next Up, watched marks and resume positions behave as before here and in Jellyfin's own pages.
- [ ] "Reset saved view" returns to the franchise default (layouts and remembered seasons included).

## Known limits
- In the inline browsers Grid is the sideways card row, not a wrapping grid (a wrapping inline grid needs height-based position restore: Phase 9.4).
- Movie-only franchises have no inline browser, so no layout control in Seasons and By series.
- A remembered entry is kept per mode, not per viewing order; a key that no longer exists is ignored.
- Rolling back to 0.6.0.0 and then changing a viewing preference drops that user's layouts and remembered seasons (see Rollback compatibility).
- Browser tests ran in Firefox headless on the isolated instance with synthetic media; touch emulated by viewport only (no real phone, no Jellyfin mobile app). Focus rings were verified from the stylesheet, not photographed.
- The pre-existing React Router console error after a full page reload (Jellyfin Web) remains.
- Timeline virtualization, the artwork blob cache and episode-count caching remain Phase 9.4. BUG-005 remains open.
