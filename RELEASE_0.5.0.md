# Release 0.5.0.0 (Phase 9.3, franchise page and inline episode browser) - CANDIDATE, at the production deployment gate

Remediation accepted by the user at `4e2d3cf` (2026-12-05). Merged locally into `master` (merge `f48496e`), version bump and verification update in `500a89d` (the artifact's source commit). Not pushed. Production is taken to run **0.4.1.0** (user statement; not contacted by Claude). Upgrade path: 0.4.1.0 -> 0.5.0.0.

## Changes the user will see
- Franchise page: hero (artwork, counts, Play/Resume/Next up/Watch again), mode buttons, inline episode browser with a season selector, lazy cards, watched marks and resume progress, state restore, touch layout. Design: D-039. Remediation of the independent review: `PHASE_9_3_REMEDIATION.md`.
- API additions (all optional, no schema change): `SectionDto.EpisodeCount`, `TimelineEntryDto.SectionNodeId` and `SectionIndex`.

## Review findings verified against the remediation (final build)
`phase93c.mjs` on the DLL that is the release artifact (byte-identical, `cmp`): **ALL PASSED, 58 checks**. xUnit 328/328 (three of its tests fail on the pre-fix logic).
| Finding | Verified by |
|---|---|
| H1 hidden episodes (anchored and unanchored, before paging, not in cards or queues) | xUnit `Phase93RemediationTests`; phase93c Trim franchise; rehearsal: the hidden episode is listed by 0.4.1.0 and absent in 0.5.0.0 |
| M1 refresh on return | phase93c: hero, marks and 50 % progress update, selection and scroll kept |
| M2 vertical scroll | phase93c at phone width: 520 -> 520; fresh visit at 0 |
| M3 touch overlap | phase93c with hover disabled and coarse pointer: no overlap, 44 px |
| M4 anchored/group Next Up | phase93c: host season selected, card centred; repeated season numbers (Alpha/Beta) |
Low findings L1, L2, L4-L8 and the visual items: see `PHASE_9_3_REMEDIATION.md`. L3 (artwork blob cache) is deferred to Phase 9.4.

## Performance (Pokémon, 1,297 entries, isolated Docker, `research/phase0/perf93.mjs`, time to first episode card measured in-page)
| | runs (ms) | median | requests |
|---|---|---|---|
| Cold (Jellyfin restarted, fresh browser session) x5 | 1421, 1446, 1431, 1390, 1408 | **1,421** | 62 |
| Warm (same session, leave and return) x5 | 552, 542, 539, 537, 536 | **539** | 10 |
Spread under 4 %. (The 1,027 ms single sample in the remediation report was inflated by the polling interval of `waitFor`; cold work is dominated by the 51 image requests.) Server medians: Sections flat 308 ms, grouped 163 ms, Timeline/Next 186 ms. Deferred to 9.4: caching the episode counts of flat Sections.

## Upgrade and rollback rehearsal `tools/production/rehearse_0500.sh`: 282 PASS, 0 FAIL (log `research/phase0/.data/rehearsal-0500.log`)
Exact 0.4.1.0 artifact (production's build) -> 0.5.0.0 -> restart -> rollback to 0.4.1.0 -> 0.5.0.0 again. Starting state: two franchises, custom poster and backdrop, a hidden episode, a second view with a moved entry, a viewer with watched items and a resume position, a user restricted to Movies. After every step: franchise files and `settings.json` byte-identical; media and NFO files unchanged; every item ID, path, the viewer's played flags and resume positions, the restricted user's visible items, library entries and franchise lists identical; views, orders and hidden entries identical; custom artwork files and versions identical and served; `config-verify` (full and focused) with the 0.5.0.0 markers (seasons.js, episodes.js served); reconciliation InSync. After the upgrade the hidden episode no longer appears in its season section and sections report `EpisodeCount`; the rolled-back 0.4.1.0 serves no seasons.js/episodes.js (404) and everything else is intact.
Rehearsal note: marking items watched makes Jellyfin's own NFO saver rewrite those episodes' NFOs in the synthetic library, so the rehearsal re-records its media manifest after that step (a Jellyfin behaviour of the test library setup, independent of the plugin; the production NFO-saver review stands in `PRODUCTION_INSTALL.md`).

## Compatibility
Same schema and settings; no data migration. **Rollback to 0.4.1.0 is compatible**: franchise files, settings, custom artwork and edits are kept; only the plugin is replaced (`rollback-upgrade` treats the pair as compatible).

## Artifact (source commit `500a89d`, built twice from clean clones: identical)
| File | SHA-256 |
|---|---|
| Jellyfin.Plugin.FranchiseOrganizer.dll | `4eb4727997291ba54554e058e6ee172d7ccbbd06ebf38a6fdd1392000f462cec` |
| meta.json | `9bbb619eb5b6c91cb573ef5e8679e326dfa4041e37fa74066c404ca67c5c6626` |
Copied to `~/jellyfin-unified-prod/artifact-0.5.0.0-500a89d/` (`sha256sum -c` OK). Pinned in `jfu-server.sh` (`V500_*`, allowed pair 0.4.1.0 -> 0.5.0.0, compatible rollback) and `jfu-api.py` (0.5.0.0 markers; client list includes seasons.js and episodes.js).

## Production procedure (Fish; you run the sudo steps; stop on any difference or failure)
```fish
cd ~/Projects/Jellyfin-Unified
# 1. artifact integrity
begin; cd ~/jellyfin-unified-prod/artifact-0.5.0.0-500a89d; and sha256sum -c SHA256SUMS; end
# 2. read-only state, baseline and export (expect 0.4.1.0 Active)
python3 tools/production/jfu-api.py check
python3 tools/production/jfu-api.py config-baseline --focused
python3 tools/production/jfu-api.py export
python3 tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json
# 3. full backup (note the newest dated directory it prints)
sudo tools/production/jfu-server.sh backup
# 4. upgrade (pinned pair 0.4.1.0 -> 0.5.0.0 only)
sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.5.0.0-500a89d
# 5. after about a minute
python3 tools/production/jfu-api.py config-verify 0.5.0.0 --focused
python3 tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json
```
Manual acceptance (browser, hard-refresh once): open a franchise: hero counts, Play/Next up, Seasons selector and cards, a hidden episode absent, a film anchored in a season shown and marked Movie, Next up opens its season; Back from an episode restores season and position; mobile layout: play button clear of the watched mark; the franchise cards, Collections page and administration workspace still work; Pokémon (large) opens quickly.
Rollback (compatible, keeps all data):
```fish
ls -d /var/backups/jellyfin-unified/pre-upgrade-* | tail -1
sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<time>
python3 tools/production/jfu-api.py config-verify 0.4.1.0 --focused
```
Stop conditions: any media/NFO difference, failed verify, reconciliation not InSync, plugin error in the journal, unhealthy server.

## Known limits (carried to 9.4)
Artwork blob cache lifetime (L3); flat Sections cost on very large franchises; By-series mode has no inline browser; touch emulation only (no real device); real playback stubbed in tests.
