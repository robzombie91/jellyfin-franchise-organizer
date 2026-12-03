# Phase 7.6 maintenance report: BUG-004 and BUG-005 (investigation only; implementation NOT authorized)

Status 2026-12-03: read-only investigation of production (GET only, API key read from its mode-600 file inside Python) plus reproduction in the isolated instance. No production write, no media/metadata/playback change, no plugin build, no Phase 8. Tags: [SRC] source, [RUN] measured, [HYP] hypothesis.

## 1. BUG-004: franchise cards appear in every library that holds a member

### Root cause [SRC + RUN]: confirmed
Franchise membership and presentation location are the same thing in the current design. `LibraryEntries.Compute` (`Hiding/LibraryEntries.cs:95`) sets
`libraries = visibleMembers.SelectMany(m => _library.LibrariesOf(user, m)).Distinct()`; `LibrariesOf` (`Jellyfin/JellyfinUserLibrary.cs:55`) returns each member's collection-folder (library) ids via `GetCollectionFolders`. The client (`Web/library.js:88`) then shows the card on every library listing whose id is in `LibraryIds`. Adding one movie from the Movies library therefore adds that library to `LibraryIds`. The only per-franchise control is `ShowInLibrary` (all libraries or none) in `settings.json` (`Storage/FranchiseSettings.cs`, `NotInLibrary`).
Reproduction [RUN]: Pokémon (isolated, Phase 7.4 `phase74.mjs`): "the Movies library shows the same franchise card once, plus its 33 originals". Production: Digimon (4 series in Anime + `Digimon: The Movie` in `/mnt/media/Movies/…`, library id `d035e808…`) produces the same union.
Hiding interaction [SRC]: `library.js:89-90` builds the owner map only from the entries that apply to the current library, so originals are hidden in exactly the libraries where the card is shown. Nothing hides an original in a library that shows no card.

### Recommended approach
Add an optional per-franchise "Display in library" list of **library ids** (the ids `LibrariesOf` already returns = Jellyfin `VirtualFolders[].ItemId`, stable across rename), stored beside `HideOriginals`/`NotInLibrary` in `settings.json` (not in the franchise document: no schema, revision, ETag, collection or view change).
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
| Library renamed | None needed: ids are stable. |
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
