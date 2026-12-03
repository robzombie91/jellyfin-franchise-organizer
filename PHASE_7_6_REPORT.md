# Phase 7.6 maintenance report: BUG-004 and BUG-005 (investigation only; implementation NOT authorized)

Status 2026-12-03: **BUG-004 implemented in the isolated instance (Option B, section 5); NOT released, production untouched. BUG-005 unchanged (awaiting production console output, section 6).** Original investigation: read-only of production (GET only, API key read from its mode-600 file inside Python) plus reproduction in the isolated instance. No production write, no media/metadata/playback change, no plugin build, no Phase 8. Tags: [SRC] source, [RUN] measured, [HYP] hypothesis.

## 1. BUG-004: franchise cards appear in every library that holds a member

### Root cause [SRC + RUN]: confirmed
Franchise membership and presentation location are the same thing in the current design. `LibraryEntries.Compute` (`Hiding/LibraryEntries.cs:95`) sets
`libraries = visibleMembers.SelectMany(m => _library.LibrariesOf(user, m)).Distinct()`; `LibrariesOf` (`Jellyfin/JellyfinUserLibrary.cs:55`) returns each member's collection-folder (library) ids via `GetCollectionFolders`. The client (`Web/library.js:88`) then shows the card on every library listing whose id is in `LibraryIds`. Adding one movie from the Movies library therefore adds that library to `LibraryIds`. The only per-franchise control is `ShowInLibrary` (all libraries or none) in `settings.json` (`Storage/FranchiseSettings.cs`, `NotInLibrary`).
Reproduction [RUN]: Pokémon (isolated, Phase 7.4 `phase74.mjs`): "the Movies library shows the same franchise card once, plus its 33 originals". Production: Digimon (4 series in Anime + `Digimon: The Movie` in `/mnt/media/Movies/…`, library id `d035e808…`) produces the same union.
Hiding interaction [SRC]: `library.js:89-90` builds the owner map only from the entries that apply to the current library, so originals are hidden in exactly the libraries where the card is shown. Nothing hides an original in a library that shows no card.

### Recommended approach
Add an optional per-franchise "Display in library" list of library ids (the ids `LibrariesOf` already returns = Jellyfin `VirtualFolders[].ItemId`). **Correction [RUN, section 5]: a library's id is derived from its name and CHANGES on rename**, so the id alone is not stable; the implementation also stores the library's media paths and follows a renamed library by them, stored beside `HideOriginals`/`NotInLibrary` in `settings.json` (not in the franchise document: no schema, revision, ETag, collection or view change).
- **Server:** `LibraryEntry.LibraryIds = memberLibraries ∩ DisplayLibraries` when configured (`LibraryEntries.cs`, ~15 lines); `Presentation` GET/PUT (`AdminController.cs:73-90`) gains `DisplayLibraryIds` (null = automatic). `library.js` needs no change: it already filters on `LibraryIds`, and its per-library hiding follows.
- **Admin UI:** a multi-select in the dashboard franchise row / editor, filled from Jellyfin's own `GET /Library/VirtualFolders` (names shown, ids stored); validation rejects ids that are not libraries.
- **`ShowInLibrary` and `HideOriginals` stay independent**: `ShowInLibrary=false` still wins (no card anywhere, so nothing hidden).

### Migration
- Field absent = **automatic = exactly today's behaviour** (union of member libraries). Deploying changes nothing visible; no document migration. `settings.json` already tolerates missing fields on load and unknown fields on a downgrade (System.Text.Json default); an unreadable file already fails open (hiding off, cards everywhere).
- Franchise ids, collection ids, views and anchors are untouched. All 8 production franchises (Avatar, Digimon, Doctor Who, Dragon Ball, Got Talent, Pokémon, Slime Tensura, Yu-Gi-Oh) stay as they are until the admin sets a library; for the three named, that is one selection each (Anime).
- **Pokémon note:** it currently has hiding ON, so its 33 films are hidden in Movies by the Movies card. After setting Display = Anime, the Movies card disappears and (Option A below) the 33 films reappear in the Movies library. That is the intended consequence, but it is a visible change to confirm at acceptance.

### Deleted, renamed, inaccessible libraries; permissions; fail-open
| Situation | Proposed behaviour |
|---|---|
| Library renamed | **The id changes** [RUN]. Followed by the stored media paths (see section 5). |
| Configured library deleted (id no longer exists) | Ignore the stale id; if **no** configured id exists any more, fall back to automatic and show a warning in the admin page (fail open: a franchise never silently vanishes). Needs one new `IUserLibrary` call listing existing library ids (admin-level, no per-user data). |
| Library exists but the user has no access to it | No card for that user and **no hiding** (nothing replaces the originals). A Movies-only user keeps every original movie. Direct franchise links still work for members they can see. |
| Library accessible, some members not | Unchanged: members are permission-filtered per user before anything is computed. |
| Settings unreadable | Existing fail-open (cards in member libraries, hiding off). |

### Trade-off to decide: originals that live in a *secondary* (non-display) library
| Option | Behaviour | For | Against |
|---|---|---|---|
| **A (recommended default)** | Hide originals only in libraries where the card is displayed. Films stay visible in Movies. | Smallest change; matches existing per-library logic; a Movies-only user and anyone browsing Movies loses nothing; no new failure mode. | The same film is listed in Movies and inside the Anime franchise (by design; Pokémon's 33 films reappear in Movies). |
| B | Hide members everywhere once the user can access any display library. | Cleaner Movies library; "one entry" feel. | Films vanish from Movies for Anime-capable users and are only reachable through the franchise; needs `HiddenMembers` semantics changed to be global; harder fail-open reasoning (user can see the display library but the card may not render); contradicts "Movies-only user must not lose access" only if mis-implemented. |
| C (later, optional) | Per-franchise choice "hide in: display libraries only / all libraries". | Both worlds. | Extra setting and UI now for no stated need. |
Recommendation: implement A; keep C as a Phase 9 option.

### Proposed regression tests
xUnit (`LibraryEntriesTests`, `FranchiseSettingsTests`, with `Fakes.cs`): franchise with Anime + Movies members and no setting (both libraries, unchanged); Display=[Anime] (card only in Anime, hiding member ids only for the Anime listing); Display=[Movies]; Display=[Anime,Movies]; Movies-only user with Display=[Anime] (no entry, no hidden members); deleted library id alone (fallback to automatic + warning flag); one deleted + one valid (valid only); `ShowInLibrary=false` beats Display; `settings.json` without the field loads as automatic; unknown future field ignored; unreadable file fails open; PUT validation (unknown id rejected, empty list rejected or = automatic, decide); franchise id/collection id/ETag unchanged after the setting changes.
Isolated API/browser (`phase76.py`/`.mjs`, new fixtures: the Digimon snapshot and the Pokémon one): card only in the chosen library in the real library pages; the other library lists its originals; restricted users (Anime-only, Movies-only); hiding on/off; restart persistence; rename of a library keeps the setting (rename in isolated); deleted library falls back.
Complexity: **low to medium** (server ~60 lines + settings + one API field + dashboard control + ~15 tests; no web-client logic change).
Risks: Pokémon's visible Movies change (above); `IUserLibrary` interface growth touches fakes; admin-UI library list depends on `/Library/VirtualFolders` shape. No risk to franchise documents or playback ids.

## 2. BUG-005: Digimon movie "missing from chronological"

### Findings so far: root cause NOT confirmed (the defect did not reproduce)
Production data (read-only) [RUN]: franchise `Digimon` (`55c9432f6f6e456685a509be5fc87583`, ETag `r15-4ada…`, collection `f537c347…`), **one** view "Default" (Grouped, Manual) with nodes: series Digital Monsters, **item Digimon: The Movie (Category Movie, Anchor: Digital Monsters S1E54 After)**, series Tamers, Frontier, Data Squad; no section or entry overrides; all 5 sources Resolved. Movie item `7d4c07d5…`: `PremiereDate 2000-10-06`, `ProductionYear 2000`, library Movies. So the date is present and valid; the "four views" are the page's Show as modes (Seasons, By series, Timeline, Chronological).
Reproduction [RUN, isolated, built from a read-only metadata snapshot of the five Digimon sources: `snapshot_digimon.py`, `repro_bug005.py`, `repro_bug005.mjs`]:
| Case | Manual index | Chronological index | Notes |
|---|---|---|---|
| Production shape (anchored After S1E54, node index 1) | 55 (between S1E54 and S2E1) | **81 of 255**, between S2E26 (2000-10-01) and S2E27 (2000-10-08) | present, DateSource Jellyfin |
| Unanchored | 105 | 81 | present |
| Anchored, date override 1990 / 2030 | 55 | 0 / 254 | present (first / last) |
Browser (headless Firefox, all four Show-as modes): the movie row is rendered in Manual and Chronological once the pages are loaded (**5 "Load more" presses for 255 rows; the movie is on page 2**, rows 51-100); Seasons and By series list sections, not rows, so the movie is inside the Season 1 / series section.
Backend code [SRC]: no filter drops an item in chronological order: `TimelineEngine.Build` (`Views/TimelineEngine.cs:277-290`) only fills dates and sorts; `Chronological` (:299) puts undated entries **last** (deterministic) and `FillDates` (:437) gives an undated anchored item the date of its stream neighbour; `ViewBrowser.EntriesAsync` (:204) builds each request fresh (no timeline cache to invalidate) and filters only by user visibility. Frontend [SRC]: `Web/browser.js:319-395` pages by 50 and appends.

### Candidate explanations (ranked, all [HYP] until production data is read)
1. **Expectation/placement mismatch, not exclusion.** The movie is anchored at S1E54 (March 2000) but premiered 2000-10-06, so in Manual/Seasons/By series it sits at the anchor while in Chronological it sits at its release date, 26 episodes later and on the second page of 50. A user looking for it near S1E54 or on the first page will not find it. This fits "present in three views, absent in the fourth" and is consistent with the reproduction.
2. Undated or unparsed date in production at the time of testing (would sort last = bottom of the list after ~5 "Load more" presses): contradicted by the current API data (date present), but the movie may have been added before a metadata refresh.
3. Stale page/Jellyfin Web cache in the browser after the manual add (franchise page data is fetched fresh per mode; a hard reload would clear it).
4. A genuine backend or rendering defect specific to production data: not reproduced, no source evidence.

### Read-only production check needed (console, logged in as the affected user on any Jellyfin page)
```js
(async()=>{const a=(p,q)=>ApiClient.ajax({type:'GET',url:ApiClient.getUrl('FranchiseOrganizer/'+p,q),dataType:'json'});const f=(await a('Franchises')).Items.find(x=>x.Name==='Digimon');const out=[];for(const v of await a(`Franchises/${f.Id}/Views`)){for(const o of ['manual','chronological']){let s=0,all=[];for(;;){const p=await a(`Franchises/${f.Id}/Views/${v.Id}/Timeline`,{order:o,startIndex:s,limit:200});all.push(...p.Items);s+=p.Items.length;if(!p.Items.length||s>=p.TotalRecordCount)break}const i=all.findIndex(e=>e.Item.Name==='Digimon: The Movie');out.push({view:v.Name,order:o,total:all.length,movieIndex:i,date:all[i]?.Date,dateSource:all[i]?.DateSource,neighbours:all.slice(Math.max(0,i-1),i+2).map(e=>e.Item.Name+' '+(e.Date||'').slice(0,10))})}}return out})()
```
Expected if candidate 1: chronological `movieIndex` about 81 of about 255 with DateSource `Jellyfin`, neighbours "United We Stand 2000-10-01" and "Fusion Confusion 2000-10-08". `movieIndex: -1` in chronological only would prove a backend defect and replace this analysis (send the output). Then, in the UI, open Chronological, press Load more twice and look for the row.

### Recommended approach (after the check)
- If candidate 1/3 (likely): no backend defect. Improvements, each small: show a "(anchored at S1E54; released 2000-10-06)" hint on anchored items in Chronological; an anchor/date-conflict note in the editor; "jump to entry" in Chronological (also on the Phase 9 backlog with the Load-more limitation).
- If candidate 2: confirm `DateOf` fallback and add the deterministic fallback already implemented (undated anchored = neighbour's date; undated unanchored = last) to the UI note ("Entries without a date come last") and a hint row.
- If candidate 4: fix at the confirmed location only.
Complexity: **low** (UI hints) unless a backend defect appears (then re-estimate).
Eligibility rule to keep [SRC]: every visible member is in every ordering (Pokémon 1,297 in all four view/order combinations [RUN]); the regression suite below pins it.

### Proposed regression tests
xUnit (`TimelineTests`): item in manual and chronological sets are equal (same ids) for: manually added, valid date, missing date (anchored and unanchored), conflicting date (override vs Jellyfin), before first episode, after last episode, anchored with conflicting date; undated sorts last and deterministically (stable across calls); adding a node updates the next build (no stale state); paging windows (0/50/100, last page, beyond the end) cover all ids once; permission-restricted user sees the same eligible set minus invisible items in both orders; hidden entry override excluded from both.
Isolated (`phase76.py`/`.mjs`, Digimon + Pokémon fixtures): movie present in all four Show-as modes after load-all; membership change (add, remove, re-add) reflected in every view without restart; second-page presence in Chronological; reloading the page after a membership change.

## 3. Risks to existing production franchises (both items)
- No data migration for either item; documents, ids, collections, anchors and playback keys are untouched.
- Pokémon (38 members, 1,297 entries, hiding ON): BUG-004 changes only presentation (cards/hiding per library); verify after rollout with `verify_production.py`.
- Dragon Ball: unchanged unless the admin changes its display library; Dragon Ball's ETag/hash is already a regression baseline.
- A plugin release is required for both fixes (server + dashboard JS); needs explicit approval, an isolated run first, and the existing install/upgrade steps (0.3.1.1 → next).

## 4. Approval gate
Authorized next step requires the user's decision on: (1) BUG-004 Option A (recommended) vs B, and strict-vs-automatic fallback for users without access to the display library (recommended: no card, no hiding, originals stay visible); (2) the console output above to settle BUG-005 before any code change. Nothing has been implemented.

## 5. BUG-004 implementation (authorized 2026-12-03, Option B: hide originals in every library)
**Built and tested in isolation only; version bumped to 0.3.2.0 in the tree (`csproj`, `meta.json`, `build.yaml`); nothing deployed, production settings untouched.**

### Behaviour
- Per franchise, optional **display libraries**. Set: the card appears only in those libraries (that the user can open). Unset (legacy, the default): unchanged automatic placement, i.e. every library holding a visible member.
- **HideOriginals hides the franchise's members in every library listing** (Option B), including libraries with no card, for users who have an accessible replacement. Pokémon placed in Anime with hiding on: Anime shows one Pokémon card and no originals; Movies shows no Pokémon card and none of the 33 films; the other franchises and unrelated content are unaffected [RUN].
- `ShowInLibrary` and `HideOriginals` remain independent. `ShowInLibrary` off = no card and no hiding (fail open). Hiding off restores every original in every library.

### Safeguards (replacement availability, permission-aware, fail open)
Server (`Hiding/LibraryEntries.cs` `Compute`, per user): an entry exists only if the user sees at least one member, and for explicit placement can open at least one of the chosen libraries (`IUserLibrary.CanAccessLibrary`: all folders enabled or the id among the account's enabled folders, account not disabled). `HideOriginals`/`MemberIds` are only sent if additionally the franchise collection is visible. A user who cannot open any chosen library (e.g. a Movies-only account when the franchise is placed in Anime) gets no card and no hiding: their original movies stay listed [RUN]. Members are always the user's visible members, so an Anime-only user has only Anime series hidden.
Client (`Web/library.js`): in the library that shows the card, an original is hidden only if the card was actually placed (unchanged). In every other library, an original is hidden only after the client **probes `FranchiseOrganizer/PageInfo/<id>` for the same user and it answers**; any failure of the probe, of `LibraryEntries`, or an exception leaves the stock listing (`restore()`). This is the reliable "replacement available" signal that does not depend on the frontend state of another page [RUN: simulated failures restore the 33 films in Movies and all originals everywhere]. Hiding stays presentation only: no Jellyfin permission, listing API, search, collection, item page or playback is changed.

### Settings and migration
`settings.json` gains `displayLibraries` (franchise id -> list of `{id, name, locations}`), written only when set (`null` otherwise). Legacy files load as automatic; the old fields are kept when the new one is written; unknown fields are ignored on a downgrade; an unreadable file already fails open (no hiding, cards in member libraries, automatic placement). Franchise documents, ids, collection ids, views, anchors, sources and ETags are byte-identical after every setting change [RUN P76-14].
**Correction to the earlier plan [RUN]: Jellyfin derives a library's id from its name, so renaming a library changes its id** (`0c419071…` -> `29391378…` for Anime -> Anime Shows; renaming back restores it). Cached library items outlive a deleted or renamed library, so existence also cannot be read from items. Therefore: the library list comes from Jellyfin's library definitions (`ILibraryManager.GetVirtualFolders`, `IUserLibrary.AllLibraries`), and each choice stores the library's media `locations`; at run time a choice resolves by id, else by identical locations (a renamed library is followed), else it is gone. Gone choices are ignored; if all are gone the franchise reverts to automatic placement and the admin page shows a warning. Side observation: after a rename, Jellyfin left the isolated Anime library only partly indexed until the next scan.

### Affected files
`Library/LibraryInfo.cs` (new: `LibraryInfo`, `DisplayLibrary` with `Resolve`/`ResolveAll`), `Library/IUserLibrary.cs` + `Jellyfin/JellyfinUserLibrary.cs` (`AllLibraries`, `CanAccessLibrary`), `Storage/FranchiseSettings.cs` (`DisplayLibraries*`), `Hiding/LibraryEntries.cs`, `Api/AdminController.cs` + `Api/Contracts.cs` (`PresentationSetting.DisplayLibraryIds` in/out, `Warning`; PUT validates ids (400 for unknown), null leaves it unchanged, empty list = automatic), `Web/library.js`, `Configuration/adminPage.html` (+ `Web/franchise.css`): a "Show the card in" checkbox list per franchise (libraries from `/Library/VirtualFolders`, Collections/playlists excluded), explanatory text that hiding applies across libraries and that media files, locations, search, collections, playback and permissions do not change, and the rename/deletion warning. Tests: `LibraryEntriesTests`, `FranchiseSettingsTests`, `Fakes.cs`, `HiddenMembersTests.cs`.

### Test results
- xUnit: **245 passed, 0 failed** (was 227; 18 new: automatic legacy placement; explicit Anime / Movies / both; cross-library hiding; hiding off; card off; Movies-only user without the display library (no card, no hiding); Anime-only user (own members only); partly inaccessible; deleted libraries ignored; all deleted -> automatic; unavailable replacement; rename followed by paths; unmatched path = gone; settings persistence, legacy file, independence of settings, unreadable file, names and paths round trip). `node --test tests/web`: 11 passed.
- Isolated API suite `research/phase0/phase76.py` (merged Pokémon + Digimon + unrelated-content fixture, users admin / animeonly / movieonly / bothlibs): **26/26**: legacy automatic placement; unknown id 400; non-admin 401/403; placement; cross-library hiding (38 ids); Movies-only retains everything; timeline totals 1,297 / 1,264 / 33 unchanged; hiding off / card off; documents byte-identical; additional, deleted, all-deleted and re-chosen libraries with warnings; **rename follows**; restart persistence; cross-library playback info (movie from Movies, episode from Anime) with original ids; unrelated content untouched.
- Isolated browser suite `research/phase0/phase76.mjs`: **ALL PASSED** (placement/hiding in Anime and Movies listings; Anime -> Movies -> Anime navigation; Watchlist-URL visit then library; franchise page from the card; fail open for unreachable replacement and unavailable entries; hiding off; card off; legacy automatic; dashboard selector and save; animeonly, movieonly and bothlibs sessions).
- Existing suites: `phase74.py` 33/33 and `phase74.mjs` ALL PASSED on the Pokémon fixture with the new build; the full legacy regression `run_all.sh` (Dragon Ball fixtures, built read-only from the real Dragon Ball directories) on the new 0.3.2.0 build: phase 3, admin page, phase 2, the browser suite and the first-collection scenarios up to the time of writing all pass (253 PASS lines, no failure in them). **5 FAIL lines, all stale expectations in `research/phase0/smoke.py` unrelated to this change** [RUN]: four "is injected" size checks (the script still expects the Phase 1 `FtProbe` tag, 5,491 bytes, while the plugin now injects its own script tag, 5,565 bytes) and `health as admin` (expects Version `0.3.0.0`; it reports `0.3.2.0`; it would equally have failed on 0.3.1.1). I did not change `smoke.py` or loosen anything; fixing those expectations is a small separate task. The long kill-and-retry first-collection scenarios were still running when this was committed; their completion is not recorded here.
- Screenshots (`research/phase0/screenshots76/`, untracked): `76-01-anime-listing` (franchise cards, Pokémon originals hidden), `76-02-movies-listing` (no card, only Digimon: The Movie and the unrelated movie), `76-04-movies-fail-open`, `76-05-legacy-automatic-movies`, `76-06-dashboard-selector`, `76-08-movieonly-movies`.

### Remaining limitations
- A library rename changes its id in Jellyfin; the plugin follows it by media paths, but a user whose account lists enabled folders by id can lose access in Jellyfin itself (Jellyfin behaviour, not changed). Libraries that share identical paths are ambiguous (first match wins).
- Hiding in a library without the card needs one `PageInfo` request per listing visit per hiding franchise placed elsewhere.
- Existing production franchises stay automatic until the admin chooses libraries; Pokémon's Movies card then disappears and its films are hidden by the Anime card (the intended Option B result). Home rows, search, "Latest" and collections are intentionally not hidden.
- The franchise name equals the main series' name for Pokémon (card next to the original while hiding is off) is unchanged.

## 6. BUG-005: production console snippet (unchanged; read-only, run as your user on any Jellyfin page)
Use the snippet in section 2 above. If the movie is present in the production Chronological timeline: classify as a discoverability/pagination limitation, record it in the Phase 9 backlog (done below), do not change the ordering engine, defer jump-to-item and anchor/release-date indicators. If it is absent: send the output; investigate the production-specific discrepancy before any change. The ordering engine was not modified in this phase.

## 7. Proposed maintenance release 0.3.2.0 and production upgrade procedure (NOT approved, nothing run)
1. Commit the implementation (this phase's commits), then `tools/production/make-artifact.sh` from that commit to produce `~/jellyfin-unified-prod/artifact-0.3.2.0-<commit>/` with checksums.
2. Add the pin `0.3.1.1 (commit 7935392, DLL 2b72bcf4…) -> 0.3.2.0 (new commit and DLL hash)` and the matching rollback to `tools/production/jfu-server.sh` (it accepts only pinned upgrades), and extend `jfu-api.py verify-upgrade`.
3. Rehearse in isolation with the released 0.3.1.1 artifact: install, create franchises, upgrade to 0.3.2.0, `verify`, check that franchise files and `settings.json` are byte-identical, that behaviour is unchanged (automatic placement), then choose Anime for a franchise, then `rollback-upgrade` (0.3.2.0 -> 0.3.1.1; the old plugin ignores `displayLibraries`, so rollback keeps all data and returns to automatic placement).
4. Production (you run the privileged steps, same safeguards as 0.3.1.1): checksum check; `jfu-api.py check/baseline` (expect 0.3.1.1 Active, 8 franchises; record the Dragon Ball, Pokémon and Digimon admin hashes and the playback baseline with `verify_production.py baseline`); `sudo jfu-server.sh backup`; `jfu-media.py compare` (0 differences); `sudo jfu-server.sh upgrade <artifact>`; after a minute `verify`, `verify-upgrade 0.3.2.0`, `jfu-media.py compare`, `verify_production.py check` (franchise documents unchanged, playback records unchanged).
5. Still unchanged after the upgrade: every franchise is on automatic placement. Then, one at a time, in the dashboard tick Anime for Pokémon, Digimon and Dragon Ball and check the Anime and Movies libraries as the manual checklist: Anime shows one card, Movies none, Pokémon films hidden in Movies (hiding on), unrelated content unchanged, a Movies-only account still lists the films.
6. Rollback: `sudo jfu-server.sh rollback-upgrade <snapshot>` returns to 0.3.1.1 and keeps all franchise data.
Stop conditions as before (any media/NFO difference, failed verify, reconciliation not InSync, plugin errors in the journal).
