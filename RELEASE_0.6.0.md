# Release 0.6.0.0 (Phase 9.2, visual viewing-order editor and saved viewing preferences) - CANDIDATE, at the production deployment gate

Remediation of the independent review accepted by the user at `9a250d2` and `dfd573a` (2026-12-05). Merged locally into `master` (merge `09a878d`), version bump in `6b8df7d`, then one further fix found by the rehearsal (below). **The artifact's source commit is `8e1e5bd`.** Not pushed, not deployed. Production is taken to run **0.5.0.0** (accepted by the user's deployment on 2026-12-05).

## What the user gets
- **Visual viewing-order editor** (dashboard, Franchise Organizer, Viewing orders tab): drag and drop with a keyboard and a button alternative and touch support; several entries selected and moved together; groups (add, rename, dissolve keeping entries, remove with a clear statement of what leaves the order and what leaves the franchise); anchors for films and specials ("place between episodes" with seasons, episodes, before or after); a unified search picker (series, seasons, episodes, movies) with filters and paging; per-entry settings (label, season name and number, hide, date corrections, hide or restore single episodes).
- **Drafts:** every change is checked by the server, shown in a live "preview of this order as users see it" built by the server's own engine, can be undone and redone, and is saved in one atomic step (Save, Ctrl+S) or thrown away (Cancel). A save conflict keeps the draft and offers "Reapply my changes on the latest version".
- **Saved viewing preferences** (franchise page, every user for themselves): the chosen viewing order and mode (Seasons, By series, Chronological, Timeline) are remembered across browser sessions, devices and mobile, with a "Reset saved view" control. Nothing is saved until the user chooses; the franchise default applies otherwise.
- Nothing about media, NFO files, metadata, artwork files or watched state is changed by any of this.

## Review and remediation (`PHASE_9_2_REVIEW.md`)
H1 exact multi-entry moves, M1 group removal and dissolve with membership warning, M2 server-revision preference concurrency (no device clocks), M3 corrected backup statements, M4 release prerequisites (this release), L1 serialised draft queue, L2 413 for chunked bodies, L3 saved banner, L4 "Show more", L5 episode visibility, L6 quarantine instead of deleting preference files, L7 UTC calendar days. Verification of each: `PHASE_9_2_REVIEW.md` (Resolutions). One more defect was found by this release's rehearsal and fixed before the artifact: the removed-users cleanup ran when the preference store was first used rather than at server start; it is now a hosted service started with the server (`PreferenceMaintenance`).

## Test evidence (final build, source `8e1e5bd`)
| Check | Result |
|---|---|
| xUnit (`./build.sh`) | 362 passed |
| `node --test tests/web` | 85 passed |
| `phase92_api.py` (isolated instance: authorization, limits, chunked 413, preview writes nothing, preview == saved, 412/428, revisions, stale and reset, restart persistence, two-user isolation, 0.5.0.0 rollback) | 58/58 |
| Browser (Firefox headless, isolated instance): `phase92.mjs` all parts incl. `remediation`; `phase92b.mjs` phone and tablet; `light92.mjs`; `phase93c.mjs` (9.3 regressions) | all passed (on `dfd573a`; the last change touches only the server start-up path) |
| **Upgrade rehearsal `tools/production/rehearse_0600.sh`** (the exact released 0.5.0.0 artifact, then 0.6.0.0): 0.5.0.0 -> 0.6.0.0 -> restart -> rollback to 0.5.0.0 -> 0.6.0.0; with populated preference files; quarantine; native backup; full backup and restore | **462 PASS, 0 FAIL** (`research/phase0/.data/rehearsal-0600-final.log`) |

What the rehearsal proved (starting state: two franchises, custom poster and backdrop, a hidden episode, a second order with a moved entry, an anchored film, two users with watched items and a resume position):
- Franchise files, `settings.json`, artwork, native collections (same IDs, members are the original items), orders, anchors and hidden entries byte-identical after the upgrade, after a restart, after the rollback and after the second upgrade; original item IDs, per-user visibility, watched status and resume position unchanged (657 item records, 630 user-data records, 313 restricted-user records); no media or NFO change (the manifest is re-taken once after the test marks items watched, because Jellyfin's own NFO saver rewrites those synthetic NFOs; see `RELEASE_0.5.0.md`).
- An administrative edit saved under 0.6.0.0 (draft endpoint) survived the rollback and the second upgrade, and so did an edit made under the rolled-back 0.5.0.0.
- Personal preferences created under 0.6.0.0: preference files byte-identical while 0.5.0.0 ran (it has no preferences endpoint: 404, and ignores the folder), and after the second upgrade each user's saved view **and revision** are exactly as saved. Preference writes changed neither a franchise file nor an administrative ETag. A write based on an old revision is refused with 409 and the current state.
- Full backup and restore with populated preferences: the backup archive lists the preference files and they are byte-identical to the live ones; after a later change (a new saved mode and a new administrative order) the restore brought back preference files and franchise files **byte-identical to the backup**, each user's saved view and revision as saved, and the later order gone.
- A preference file of a user that does not exist is moved to `preferences/quarantine/<id>.<time>.json` at server start, byte-identical, never deleted; real users' files untouched.
- Jellyfin's own backup (`Backup/Create`, 56 entries) holds no plugin configuration, no franchise documents and no Franchise Organizer preferences [RUN]; consistent with `BackupService.cs:407-456` [SRC].

## Backup and restore requirements
- **Jellyfin's native backup does not include the plugin-managed data directory** (`plugins/configurations/FranchiseOrganizer/`: franchise documents, settings, artwork, preferences). It is not sufficient on its own for this plugin.
- **The project's full backup** (`sudo tools/production/jfu-server.sh backup`, and the pre-upgrade snapshot taken by `upgrade`) archives the whole data folder and therefore the preferences; restore (`jfu-server.sh restore`) returns them byte-identical [RUN, rehearsal].
- **The franchise export** (`jfu-api.py export`, Plugin management) deliberately excludes personal viewing preferences.

## Preference storage and concurrency
`preferences/<userId>.json` (schema 1, atomic writes, 500 franchises per user, unreadable files kept as `.unreadable`, removed with the franchise, removed users' files quarantined). Each (user, franchise) entry has a server-counted revision. PUT carries `IfRev`, DELETE `?ifRev=` (both required: 428 without); a stale one gets 409 with the authoritative state and writes nothing; the page adopts that state, tells the user and does not retry. A reset leaves an empty marker so a delayed older write cannot bring a choice back. Device clocks are never compared. Files from earlier 0.6 builds with `seq` load as revision 0 (never shipped to production). Preferences never touch franchise documents or administrative ETags (D-040, D-041).

## Rollback compatibility
Same document schema, no migration. **Rollback to 0.5.0.0 is compatible** (`rollback-upgrade` pair `0.5.0.0>0.6.0.0` is in the compatible list): franchise files, settings, custom artwork, administrative edits (including those made under 0.6.0.0) and the preferences folder are all kept; only the plugin is replaced. 0.5.0.0 ignores preferences; they are available again after the next upgrade to 0.6.0.0.

## Artifact (source commit `8e1e5bd`, built twice from clean clones: identical)
| File | SHA-256 |
|---|---|
| Jellyfin.Plugin.FranchiseOrganizer.dll | `9b72eb70fe31d269cc836945fe2f9832df7bed5e8b982b2a2a860cd982528e39` |
| meta.json | `30c699a98c5292bb0f5349d4ead610d425d52c124c1a74fbdae4c0cbee45766f` |
Copied to `~/jellyfin-unified-prod/artifact-0.6.0.0-8e1e5bd/` (`sha256sum -c` OK; byte-identical to the DLL the rehearsal ran). Pinned in `jfu-server.sh` (`V600_*`, allowed pair `0.5.0.0 -> 0.6.0.0`, compatible rollback) and `jfu-api.py` (0.6.0.0 markers; client list includes anchors.js, dnd.js, draft.js, orders.js, picker.js, prefs.js).

**Incident: the 0.5.0.0 artifact's `meta.json` was rewritten, cause confirmed, repaired (2026-12-05).** `~/jellyfin-unified-prod/artifact-0.5.0.0-500a89d/meta.json` stopped matching its `SHA256SUMS` (`db5ab302...` instead of `9bbb619e...`); the DLL was never affected. Cause [RUN, from file times and the script]: `research/phase0/phase92_api.py`'s rollback section started the isolated test instance (`jf-test`) with that artifact folder bind-mounted **read-write** as its plugin directory, and Jellyfin rewrites `meta.json` (adds `changelog` and `timestamp`, reorders and indents the keys) in any plugin directory it loads. The rewrites happened at 17:51:14 and 18:46:01, each about 40 s after one of my runs of that script (the script and the mount were mine, from the 9.2 work); both rewrites are byte-identical to each other. It was not production (the `jellyfin.service` instance loads `/var/lib/jellyfin/plugins`, which holds a copy), not `jfu-server.sh` (it only copies out of an artifact), and not the rehearsals (they copy). Only that one file was affected; all 11 archived artifact folders verify against their checksums now. Evidence kept in `~/jellyfin-unified-prod/incident-0.5.0.0-meta-20261205/` (the modified manifest, the 17:51 copy, file stats). **Repair:** the original `meta.json` was restored from the exact release source commit (`git show e08ac28:src/Jellyfin.Plugin.FranchiseOrganizer/meta.json`, the pre-rewrite hash `500a89d`) and the complete folder verifies against its original checksums (`4eb47279...` DLL, `9bbb619e...` meta). **Prevention:** the test helper now mounts a copy, never the artifact, and `phase92_api.py` asserts the artifact is byte-identical before and after (59/59); `rehearse_0600.sh` verifies both artifact folders before and after; archived artifact folders are write-protected (`chmod a-w`) and `make-artifact.sh` protects new ones. The 0.6.0.0 artifact was never touched.

## Production procedure (Fish; you run the sudo steps; stop on any difference or failure)
```fish
cd ~/Projects/Jellyfin-Unified
# 1. artifact integrity
begin; cd ~/jellyfin-unified-prod/artifact-0.6.0.0-8e1e5bd; and sha256sum -c SHA256SUMS; end
# 2. read-only state, baseline and export (expect 0.5.0.0 Active)
python3 tools/production/jfu-api.py check
python3 tools/production/jfu-api.py config-baseline --focused
python3 tools/production/jfu-api.py export
python3 tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json
# 3. full backup (this one includes the plugin data; Jellyfin's own backup does not)
sudo tools/production/jfu-server.sh backup
# 4. upgrade (pinned pair 0.5.0.0 -> 0.6.0.0 only)
sudo tools/production/jfu-server.sh upgrade ~/jellyfin-unified-prod/artifact-0.6.0.0-8e1e5bd
# 5. after about a minute
python3 tools/production/jfu-api.py config-verify 0.6.0.0 --focused
python3 tools/production/jfu-media.py compare ~/jellyfin-unified-prod/media-before.json
```
Hard-refresh the browser once after the upgrade (new scripts).

Rollback (compatible, keeps all data and preferences):
```fish
ls -d /var/backups/jellyfin-unified/pre-upgrade-* | tail -1
sudo tools/production/jfu-server.sh rollback-upgrade /var/backups/jellyfin-unified/pre-upgrade-<time>
python3 tools/production/jfu-api.py config-verify 0.5.0.0 --focused
```
Full restore (only if data were damaged; replaces everything since the backup, watch history included): `sudo tools/production/jfu-server.sh restore /var/backups/jellyfin-unified/<dated backup>`.

Stop conditions: any media/NFO difference, failed verify, reconciliation not InSync, plugin error in the journal, unhealthy server.

## Manual acceptance checklist (browser, hard-refresh once)
- [ ] Existing franchises open as before; custom artwork (posters, backdrops, library cards) is unchanged.
- [ ] Dashboard, Franchise Organizer, Viewing orders: the visual editor opens; entries show artwork, kind, label and settings.
- [ ] Drag one entry; drag several selected entries together (including non-adjacent ones) and check they land as a block in their own order; the arrow buttons and "Move to..." do the same without dragging.
- [ ] Add a group, put films in it, **dissolve** it (entries stay, in order); try Remove on a group and read what it says leaves the order and what leaves the franchise; Cancel it.
- [ ] Place a movie and a special between episodes (anchor dialog: series, season, episode, before or after); the preview shows it in place.
- [ ] Draft: the preview updates; Undo and Redo work; Cancel discards (with a prompt); Save (button and Ctrl+S, once) saves, and the "saved" message goes away when you change something again.
- [ ] Franchise page: pick a mode and an order; reload, close the browser and open it again: the choice is remembered.
- [ ] Same user on the phone: the same saved choice appears; change it on the phone, then reload the desktop: the phone's choice is shown (if you change it on both at the same time, the later arrival is refused with a message, by design).
- [ ] "Reset saved view" returns to the franchise default.
- [ ] Existing playback: Play, Resume, Next Up, watched marks and resume positions behave as before in the franchise page and in Jellyfin's own pages.

## Known limits
- Browser tests ran in Firefox headless on the isolated instance with synthetic media; touch is emulated (no real phone or tablet, no Jellyfin mobile apps). The administration dashboard stays dark under Jellyfin's light theme (not ours to change).
- A stale tab's choice is refused once and must be repeated (no automatic retry, by design).
- The rehearsal ran on synthetic media with two franchises; the production Pokémon franchise (1,297 entries) was exercised in the editor only through the test instance's 720-episode fixture.
- Artwork blob cache lifetime (L3 of 9.3) is deferred to Phase 9.4.
