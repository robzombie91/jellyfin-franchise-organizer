# Pokémon franchise: proposed configuration and isolated validation (Phase 7.4)

Status: **created in production (Phase 7.5); two acceptance discrepancies explained (section 6); original-item hiding ENABLED 2026-12-03 (section 7); final hiding acceptance by the user pending. Original-item hiding stays OFF until then.**
Evidence tags: [RUN] = measured in the isolated Docker instance (synthetic fixtures built from a read-only snapshot of the real library: real names, dates, TMDb ids and S/E numbering; tiny clips; generated flat-colour posters).

## 1. Proposed structure
One franchise "Pokémon" (one BoxSet, 38 top-level members: 5 series + 33 movies/specials; 1,300 timeline entries = 1,225 main + 42 miniseries + 33 films). Season 0 of the main series (12 numbered + 4 unnumbered unresolved files) is hidden by a section override in both views, so it stays out of the timeline. Original-item hiding stays OFF.

| Member | Source (TMDb) | Continuity |
|---|---|---|
| Pokémon, Seasons 1-25 (original names/numbers kept) | 60572 | original animated continuity |
| Pokémon Chronicles (16) | 13230 | original continuity, supplementary |
| Pokémon Origins (4) | 61295 | alternate continuity (game-based) |
| Pokémon Generations (18) | 67882 | supplementary |
| Pokémon Concierge (4) | 221301 | standalone production |
| 28 original-continuity films, shorts and specials (see `pokemon_franchise.py`) | per `MOVIES` | original |
| I Choose You!, The Power of Us, Mewtwo Strikes Back Evolution, Secrets of the Jungle | 436931, 494407, 571891, 662708 | alternate continuity |
| Detective Pikachu | 447404 | standalone |

**View 1, "Release order"** (Flat, Chronological): everything by release date; films land between the episodes aired around them (First Movie and Pikachu's Vacation between S1E54 and S1E55 [RUN]).
**View 2, "Ash's story (provisional order)"** (Flat, Manual, proposal only): main series, with the 28 original-continuity films anchored directly after the last episode aired before their release (e.g. First Movie after S1E54, Movie 2000 after S2E24, Volcanion after S19E33) [RUN]; then Chronicles; group "Alternate Continuity" (4); Origins, Generations, Concierge as separate series sections; group "Standalone Productions" (Detective Pikachu). Origins, Concierge and Detective Pikachu are never placed inside Ash's chronology.
Built by `tools/pokemon/franchise/build_franchise.py` (dry run by default; `--apply` creates; refuses if the franchise already exists; finds items by TMDb id so it uses the real post-migration identities).

## 2. Validation results [RUN]
- `research/phase0/phase74.py`: 27/27 API checks pass (membership, both libraries, 1,300 unique original ids in all four view/order combinations, Season 0 absent, date-monotonic chronological order, anchors, season names Season 1..25, played/resume state on the original items, Next, PlaybackInfo via original id, restricted users: Anime-only 1,267 / Movies-only 33 entries, non-admin cannot read admin detail, hiding off, restart persistence of franchise/collection/order/watch state).
- `research/phase0/phase74.mjs` (headless Firefox): all checks pass: one franchise card in the Anime library (name order) and in the Movies library; 62 season cards; chronological timeline loads all 1,300 rows; movie row sits among season 1 episodes; movie card opens the native page of the original item; navigation to Home/libraries/Search/Watchlist URL/Dashboard leaves the franchise page; Play queues the original item first; editor opens with 38 rows; hiding ON shows only the franchise card in each library, OFF restores 5 originals (+33 movies); restricted users see only their library's entries. Screenshots: `research/phase0/screenshots74/` (untracked, 2.6 MB).
- Performance (ms, median of 5): Sections 164-168; timeline page 188-191 (limit 50), 313 (limit 200); Next 188; admin detail 55; full timeline 26 pages of 50 = 4.9 s, 7 pages of 200 = 1.3 s. Browser: open from card 520, first chronological render 520, "Load more" 25 presses to all 1,300 rows 8.8 s (10,780 DOM nodes), editor 507 (845 nodes, panel 2,321 px).

## 3. Limitations found (no refactoring done)
1. **Same-name card.** Franchise "Pokémon" next to the main series "Pokémon" in the library while hiding is off (two identical-looking cards; the franchise one is subtitled "Franchise"). Hiding or a different franchise name resolves it; decision for the reviewer.
2. **Non-main series sections are all called "Season 1"** in the flat Seasons mode (Chronicles, Origins, Generations, Concierge). By series mode and Timeline label them by series. Fix without code: a section override DisplayName per section (not applied yet).
3. **Series cannot be grouped** (groups hold item nodes only, no nesting), so "supplementary" is expressed by view order and section names, not by a group.
4. **Anchors are per item and computed from dates**; episode dates inside a season are not monotonic in the source, so anchors use season blocks. Future reorderings of main seasons need anchors recomputed (rerun the builder on a new franchise).
5. **1,300-row timeline needs 25 "Load more" presses** (50 per page) in the browser; scrolling alone did not trigger loading in headless Firefox (the IntersectionObserver did not fire; manual presses work). Worth a look only if it reproduces in a real browser.
6. Watchlist (KefinTweaks) cannot be reproduced in isolation by project rule; only the URL navigation (`home?pageTab=watchlist`) was tested. Playback itself cannot be decoded headless; verified that the original item is sent to the session.
7. One uncaught `ReferenceError: e is not defined` appears in the console during the Play step together with Jellyfin's headless HLS error; attributed to Jellyfin Web's player by timing, not confirmed.

## 4. Production (Phase 7.5)
- Franchise `be5d41323c0f4789bcc3421e2c752312`, collection `e5b69bae3002039eea56eed8be211037`, views Release order `07e67403a64f4275a974da54d2c0a02f` (default, first) and Ash's story (provisional order) `94f9d74b2c4b4e7fb4e92f065508a073`. Plugin 0.3.1.1 Active (verified before applying); projection InSync; ShowInLibrary on, HideOriginals off.
- Changes versus the isolated build: descriptive section names (Pokémon Chronicles / Origins / Generations / Concierge, both views), groups "Alternate Continuity" and "Standalone Productions", narrative view named "provisional". **The narrative anchors are computed from release dates and are NOT independently verified; the view stays provisional.**
- Safeguards [RUN]: pre-creation export of all franchise configurations and a user-data baseline in `~/pokemon-migration/franchise-pre/` (outside Git); builder refuses an existing "Pokémon" franchise; all 38 identities found by unique TMDb id.
- `tools/pokemon/franchise/verify_production.py check ~/pokemon-migration/franchise-pre/baseline.json` (read-only): ALL CHECKS PASSED: 38 sources Resolved and distinct, collection = the same 38 top-level members, expected timeline 1,225 + 42 + 33 = 1,300 unique original ids, Season 0 hidden and 4 section names in both views, 28 anchors, both groups, presentation, the 3 user-data records (S9E26 played, S1E38 resume 9,231,876,340, a Concierge S1E1 resume) unchanged, Dragon Ball admin detail byte-identical. An API key has no user session, so the browse endpoints (Timeline/Sections) return 403 for it: timeline counts above are derived from native items plus the document, and are measured by the browser snippet below.
- Not yet verified: restart persistence (restarting `jellyfin.service` is the user's step).

### Manual acceptance (user)
1. Anime library: one "Pokémon" franchise card (subtitle Franchise) beside the five original series; open it: Seasons 1-25 named as before, then Pokémon Chronicles/Origins/Generations/Concierge, then 33 film/special cards; "Show as" Timeline and Chronological; View selector: Release order first.
2. Browser console on the franchise page, counts (expect 1300 / 1300 / 62 and 31):
```js
(async()=>{const a=(p,q)=>ApiClient.ajax({type:'GET',url:ApiClient.getUrl('FranchiseOrganizer/'+p,q),dataType:'json'});const f=(await a('Franchises')).Items.find(x=>x.Name==='Pokémon');const vs=await a(`Franchises/${f.Id}/Views`);const r={};for(const v of vs){for(const o of ['manual','chronological']){let s=0,ids=[];for(;;){const p=await a(`Franchises/${f.Id}/Views/${v.Id}/Timeline`,{order:o,startIndex:s,limit:200});ids.push(...p.Items.map(e=>e.Item.Id));s+=p.Items.length;if(!p.Items.length||s>=p.TotalRecordCount)break}r[v.Name+'/'+o]=[ids.length,new Set(ids).size]}r[v.Name+'/sections']=(await a(`Franchises/${f.Id}/Views/${v.Id}/Sections`,{presentation:'flat',limit:200})).TotalRecordCount}return r})()
```
3. Playback: play a Movies-library film (e.g. Detective Pikachu) from the franchise page; play an episode; resume S1E38 "Cyber Soldier Porygon" (should offer 9,231,876,340 ticks ≈ 15 min) from the franchise page and from the native page; S9E26 stays Played.
4. Restart `jellyfin.service`, rerun `python3 -I tools/pokemon/franchise/verify_production.py check ~/pokemon-migration/franchise-pre/baseline.json` and the franchise page.
5. Only after you accept: tell me to enable original-item hiding (not done).

## 5. Outstanding limitations (for later investigation)
1. Excessive "Load more" presses (50 per page; 25 for the whole timeline).
2. Automatic (scroll-triggered) timeline loading not demonstrated in headless Firefox.
3. Supplementary series cannot be grouped.
4. Actual Watchlist (KefinTweaks) compatibility untested here.
5. The `ReferenceError: e is not defined` during playback: **investigated, not ours [RUN]**. `research/phase0/errtrace.mjs` captured it: `error` event from a `blob:` script at line 1 (hls.js transmuxer worker) with no stack, fired together with `HLS Error ... internalException`, and it reproduces identically with Jellyfin's native Play button on a native episode page. Cause inside the blob is not identified (no stack); no plugin code involved. `phase74.mjs` still filters this exact message only; revisit with a real browser.

## 6. Acceptance discrepancies (Phase 7.5 follow-up, read-only investigation)
**Live counts 1,297 (not 1,300): the verifier's expectation was wrong; the plugin is right [SRC+RUN].**
- The three missing entries are the main-series files that live in the physical `Season 0/Specials/` folder but whose metadata says Season 1 (Jellyfin matched them to real episodes by name/provider id):
  - `62f4734f67aac12ed8668daacd7b95af` "The Problem with Paras", metadata S1E44, `Season 0/Specials/[Anime Time] Pokemon Special - Distant Blue Sky.mkv` (Tmdb 984017)
  - `dae04cd890c7c7a04ccfed1c6d3544cc` same metadata S1E44, `…/[Anime Time] Pokemon - Mewtwo - Prologue To Awakening.mkv`
  - `93553b29862c1059e34900ce59042cf4` "Holy Matrimony!", metadata S1E48, `…/[Anime Time]Pokemon Specials - The Legend Of Xyand Z.mkv` (Tmdb 984021)
  (The legitimate files for those episodes, `Season 1/…1x44…` `653fa7b7…` and `…1x48…` `0461f3c9…`, are in the timeline.) They are unresolved held Season 0 files (see POKEMON_AUDIT.md), so excluding them is exactly the approved configuration.
- Mechanism: the Season 0 override hides a *season container*. `TimelineEngine.SeasonKeyOf` (Views/TimelineEngine.cs:154) keys an episode by its season item's number, falling back to the episode's own metadata season only if there is no season item; `IsHidden(series, key)` is checked at line 368. So these three (container Season 0) are hidden even though their metadata says S1. Not permissions, virtual items, missing metadata or eligibility: all three are ordinary FileSystem episodes, visible to the user through `/Items`.
- Why the isolated fixture gave 1,300: `fixtures_pokemon.py` builds folders from each episode's metadata season, so it put these three under `Season 1` (hence the duplicate S1E44/S1E48 pairs there). It did not reproduce the physical Season 0 layout. Fixture limitation, not a plugin difference.
- Old expectation counted episodes by metadata season (1,225 = 1,221 + these 3 + ...). Corrected `verify_production.py` now derives the exclusion from the Season 0 container (the same rule the plugin applies), lists every excluded item and expects 1,222 + 42 + 33 = **1,297**, written to `~/pokemon-migration/franchise-pre/expected-timeline-ids.json`. No assertion was loosened: the unexplained delta is now fully accounted for item by item, and the Season 0 hidden-override checks are unchanged. Result: ALL CHECKS PASSED.
- Read-only console check (run on any Jellyfin page while logged in; expect `1297 true` and an empty list; the three ids must not appear):
```js
(async()=>{const a=(p,q)=>ApiClient.ajax({type:'GET',url:ApiClient.getUrl('FranchiseOrganizer/'+p,q),dataType:'json'});const f=(await a('Franchises')).Items.find(x=>x.Name==='Pokémon');const v=(await a(`Franchises/${f.Id}/Views`))[0];let s=0,ids=[];for(;;){const p=await a(`Franchises/${f.Id}/Views/${v.Id}/Timeline`,{order:'chronological',startIndex:s,limit:200});ids.push(...p.Items.map(e=>e.Item.Id.replace(/-/g,'')));s+=p.Items.length;if(!p.Items.length||s>=p.TotalRecordCount)break}return {n:ids.length,unique:new Set(ids).size===ids.length,wronglyPresent:['62f4734f67aac12ed8668daacd7b95af','dae04cd890c7c7a04ccfed1c6d3544cc','93553b29862c1059e34900ce59042cf4'].filter(i=>ids.includes(i)),ids:ids.sort()}})()
```
  (`ids` can be diffed against `expected-timeline-ids.json`.)
- Proposed corrections: none to the plugin. Optional later: a note in the editor that the hidden Season 0 may contain files whose metadata says another season; and a fixture mode reproducing physical folders. The 3 files are metadata mismatches left by the held Season 0 decisions (no media/NFO change made).

**Playback records (5 vs 3) are ordinary manual testing, no existing record changed [RUN].**
- The three baseline records compare individually `same`: S9E26 "Pokémon Ranger! Deoxys' Crisis!" played (last played 2026-11-27 18:58Z); S1E38 "Cyber Soldier Porygon" resume 9,231,876,340 ticks, Played false (2026-11-27 19:07Z); Concierge S1E1 "I'm Haru, the New Concierge!" resume 4,809,047,530 ticks (2026-12-03 00:09Z, before the franchise existed at ≈00:31Z).
- Two additions, both PlayCount 1, position 0, Played true, keyed by provider keys: `fe276c9f796bb10bd1bc6cceffac74f2` "The Case of the K-9 Caper!" (S1E54, last played 00:37:09Z) and `780c67607185c22abdc2d6cc9a304c96` "Pokémon: The First Movie" (Tmdb 10228, 00:37:23Z). They are 14 s apart and ≈6 minutes after creation: S1E54 is the anchor episode and the First Movie follows it in both views, i.e. consistent with the acceptance test of cross-library placement and playback (marked played or played through by the user). Not an unintended write by the plugin (it never writes user data; the verifier is read-only). Nothing was reset or restored. If those two were not intended, unmark them in Jellyfin yourself; the baseline file is untouched, and the verifier now prints ADDED/CHANGED/REMOVED per record and fails only on changed or removed baseline records.

## 7. Final acceptance: original-item hiding (2026-12-03)
- **Corrected expectation: 1,297 timeline entries** (1,222 main-series episodes outside the Season 0 folder + 42 miniseries + 33 films; Anime-only user 1,264, Movies-only user 33). Isolated fixture now reproduces the physical layout (the three `[Anime Time]` files with S1 metadata sit in `Season 0/Specials`); `phase74.py` 33/33 and `phase74.mjs` ALL PASSED with 1,297 (timings unchanged: sections ~165 ms, timeline pages ~187/315 ms, whole timeline 1.3 s in 200-entry pages).
- **Production change:** only `PUT Admin/Franchises/be5d4132…/Presentation {ShowInLibrary: true, HideOriginals: true}` (stored outside the franchise document; ETag `r87-d835af6fed948646` unchanged). Before: configuration exported to `~/pokemon-migration/franchise-pre/Pokémon-before-hiding.json`, Dragon Ball baseline hash on file. After: `verify_production.py` (`JF_EXPECT_HIDING=1`) ALL CHECKS PASSED: 38 sources Resolved, collection = same 38, 1,297 expected unique original ids, presentation ShowInLibrary on / HideOriginals on, baseline playback records unchanged (the two manual-test additions only), Dragon Ball byte-identical. The verifier's former "projection in sync" line was vacuous (status is only reported by POST Sync, a write) and was removed; collection-equals-sources is the read-only proxy.
- **Hiding behaviour [RUN, isolated]:** `HiddenMembers` is empty with hiding off for every user; on, admin gets one replacement for all 38 members; the Anime-only user only the 5 series, the Movies-only user only the 33 movies (no cross-library id leaks, permission-aware); originals and timeline unchanged server-side (hiding is client presentation only); the browser test shows only the franchise card in the Anime and Movies libraries, and the franchise page stays reachable. Fail-open (unusable franchise, unresolved sources, error) was validated in Phase 6 and is unchanged (no plugin change).
- **Not verifiable with an API key** (browse and `HiddenMembers` need a user session): the browser checks below.

### Manual hiding acceptance (user)
1. Anime library: only one "Pokémon" card (the franchise), no Pokémon/Chronicles/Origins/Generations/Concierge cards; other anime (including Dragon Ball's franchise card and non-Pokémon series) unchanged.
2. Movies library: the Pokémon films are gone from the list; other movies unchanged; Collections/Search still find the originals (hiding is library-listing only) and the franchise.
3. Open the franchise from each library; play a film and an episode; S1E38 resumes at 15:23, S9E26 still Played.
4. Rerun `JF_EXPECT_HIDING=1 python3 -I tools/pokemon/franchise/verify_production.py check ~/pokemon-migration/franchise-pre/baseline.json` and the console snippet in section 6 (expect 1297).
5. To turn hiding off again: `PUT Admin/Franchises/<id>/Presentation` with `HideOriginals:false` (or the dashboard switch). Nothing else changes.

## 8. Incident: API key on a command line (2026-12-02)
During Phase 7.5 I passed the production Jellyfin API key as a `curl -H` argument once (a plugin-version check). It was visible only in the process list for that call; it was not written to a log, file or commit (checked: no repo file contains it) and was not sent anywhere but `localhost`. **Recurrence prevention:** (1) rule added to CLAUDE.md: keys only from mode-600 files read inside Python/Fish, never on a command line, in an env var set inline, or in output; (2) all tooling already follows it (`verify_production.py`, `build_franchise.py --key-file`, `jf.py` token file); (3) no further action needed unless you want the key rotated (Dashboard > API Keys: delete and recreate, then update `~/.config/jfu/jellyfin-key`), which costs nothing and I recommend as hygiene, not because exposure is likely.
