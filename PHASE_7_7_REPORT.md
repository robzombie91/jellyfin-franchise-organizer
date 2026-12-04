# Phase 7.7: movie-library corrective maintenance (BUG-006, BUG-007, BUG-008)

Status (updated): 0.3.2.1 was released; BUG-007 and BUG-008 were accepted in production, BUG-006 was corrected in 0.3.2.2 (section 7.7.1) and accepted. Original status: implemented and tested in isolation as 0.3.2.1. Nothing in production was touched; no media, NFO, metadata, watched state or resume position changed (checked: `phase77.py` P77-15/16).

## Root causes (reproduced, then confirmed)

### BUG-006: franchise card misplaced in the Movies library [RUN, isolated 0.3.2.0 build]
Fixture: 285 synthetic films, card of the movie-only franchise "Nova Saga". On 0.3.2.0 page 1 (A to I, 100 films) showed `... Iira 10, *Nova Saga` (card appended at the end of page 1) although "Nova" belongs on page 2.
- **It is not a television-only fix.** The BUG-001 logic (`order.js`) is library-agnostic and correct for one page. The bug is in how `library.js` learns whether other pages exist: `pagesAround()` looked for `.page:not(.hide) .btnPreviousPage/.btnNextPage` [SRC `library.js` before this change]. **Jellyfin Web 12.4's library pages are React pages** [RUN]: the toolbar sits outside `.page`, the buttons are `Previous` / `Next` icon buttons (`svg[data-testid=NavigateBeforeIcon/NavigateNextIcon]`) and the range is a chip "1-100 of 285". So the plugin always believed there was one page and appended any card that sorts after the last visible film to that page. Libraries with fewer than 100 titles (every earlier test, including the Anime library) never showed it; a real Movies library with hundreds of films always does. The same applies to a long Anime library.
- **A second latent defect in `order.js`** [SRC, test reproduced]: a name that sorts between the last item of one page and the first of the next was hidden on both pages (page N: "after the last, wait for the next page"; page N+1: "before the first, wait for the previous page"), i.e. lost.
- Not causes: Movies cards render like television cards (`.cardText` first line is the title); native SortName handling (articles dropped, numbers padded, custom sort titles) is already tolerated by the 90% direction rule; no sort UI difference.

### BUG-007: movie-only franchise cannot be created [RUN, SRC]
The backend already supports it: `AdminController.Create` takes any visible item id (`FranchiseEditor.Apply` accepts series, movies and episodes; Pokémon and Digimon already hold movies). Created through the API, a movie-only franchise gets its collection, an item node per film (no seasons are made up), manual and chronological orders, Flat and Grouped presentation, artwork and description fallback to the first member. **The restriction was only in the dashboard form** (`adminPage.html`): the search used `IncludeItemTypes: 'Series'`, the label said "series" and creation required "at least one series" (the request field is still named `SeriesIds`, kept for compatibility). One small presentation defect also existed: the franchise page headed a movie-only grid "Seasons" / "Series".

### BUG-008: search cleared after Add [SRC, RUN]
`editor.js` `act()` reloads the franchise and calls `draw()`, which rebuilds the whole panel including the search form, so the query, results, filters and the scroll position of the results were lost after every Add (also after a failed Add).

## Implementation
| Area | Change |
|---|---|
| `Web/order.js` | new `placement(keys, name, pages, before)`; `insertionIndex` wraps it. A card is never claimed by the page it sorts after; the next page claims it when it sorts at or after the previous page's last item (unknown neighbour: hidden, never guessed). One owner page, so never lost, never twice. |
| `Web/library.js` | `pagesAround()` recognises the 12.4 React pager (icon buttons, range chip) and keeps the legacy classes; one single-item request (`SortBy SortName`, same direction) fetches the previous page's last item only when a card would sit at the top of page 2+; cached per library/page/direction; any failure leaves the card hidden. No new sorting system: the existing `order.js` comparison is reused. |
| `Web/browser.js` | heading "Movies" (or "Entries") instead of "Seasons"/"Series" when a view holds only single entries. |
| `Configuration/adminPage.html` | New franchise form searches series **and** movies, labels results, "Added" state, Clear button, message "at least one series or movie"; the search stays after Add. |
| `Web/editor.js` | search session state (query, results, filters, results scroll) lives in `open()`'s closure: survives Add, failed Add and 412 reload; "Added" disabled for members (another season of a member series stays possible); Clear button; a new editor session (another franchise) starts empty. |
| Version | 0.3.2.1 (csproj, build.yaml, meta.json). No server-side change except the manifest. |

## Regression results
| Suite | Result |
|---|---|
| `dotnet test` (xUnit) | **247/247** (+2: movie-only editor create incl. single movie and duplicate refusal; movie-only timeline manual vs chronological, undated last, single film) |
| `node --test tests/web` | **14/14** (+3: page ownership at boundaries, ascending/descending, unknown neighbour) |
| `research/phase0/phase77.py` (movie-only API, restart) | **16/16** (creation, no invented seasons, collection members, both orders, single film, Flat/Chronological, page info, mixed and two-series franchises, explicit Movies and Anime display library with cross-library hiding, restricted users, native collection for the user, hiding off, restart persistence, watch state, media byte-identical) |
| `research/phase0/phase77.mjs` (real browser) | **ALL PASSED** (re-run for idempotence): paged Movies listing with exactly one card on the right page, alphabetical neighbours, navigation forward/back no duplicates, boundary franchise once on page 2, **descending** order, sort restored; franchise page in all four Show-as modes; BUG-007 form; BUG-008 consecutive adds, "Added", failed add keeps state and retry, Clear, other franchise starts empty |
| `phase76.py` / `phase76.mjs` (affected: library listing, explicit libraries, hiding) rebuilt on the merged fixture | **26/26** and **ALL PASSED** on the 0.3.2.0+ tree |
Not repeated (unaffected by these changes): `run_all.sh`, the upgrade rehearsal (re-run for 0.3.2.1, see proposal), `phase74` (Pokémon page, no listing placement change).

## Remaining limitations
- A franchise card sorts by its name (articles dropped); a custom sort name cannot be set on a franchise (native films with custom sort titles are respected because their position comes from Jellyfin).
- Placement of a card at the top of page 2+ uses one extra request that ignores the user's active filters (e.g. "Unplayed only"); on any doubt the card stays hidden on that page rather than appearing in the wrong place.
- Other sort orders (date added, release date, random) keep the earlier behaviour: card first.
- The request field `SeriesIds` keeps its historical name.
- The dashboard search results show up to 20 (form) / 12 (editor) matches.
- BUG-005 remains open pending the production console output.

## Proposed maintenance release 0.3.2.1
Contents: BUG-006, BUG-007, BUG-008 (client script and admin page only; no data model, setting or API change). Risk: low, rollback by `rollback-upgrade` to 0.3.2.0 (same schema, no data change). Steps after approval: commit; `tools/production/make-artifact.sh` twice (hash identical), pin `V3121_*` and the 0.3.2.0 -> 0.3.2.1 upgrade in `jfu-server.sh`; rerun `rehearse_0312.sh`-style rehearsal for 0.3.2.0 -> 0.3.2.1 (franchise files and settings.json byte-identical, rollback); then the supervised production upgrade with `config-baseline` / `config-verify` (all current franchises derived from the live server).


## Phase 7.7.1: BUG-006 reopened after production acceptance of 0.3.2.1 (version 0.3.2.2): CLOSED
**Closed 2026-12-03: 0.3.2.2 deployed and manually accepted in production by the user. BUG-006, BUG-007 and BUG-008 are resolved. 0.3.2.2 is the stable release. BUG-005 stays an open investigation (user reports Digimon: The Movie appears correctly in Chronological in production; no code change).**

### Confirmed root cause [RUN, read-only GET of the production Movies library, 165 films / 2 pages]
`library.js` placed the franchise card by comparing its name with the cards' **visible titles**; Jellyfin orders by **SortName**. Production holds forced sort titles (24+ MCU films sorted as "mcu 0000000001", "Minions & Monsters", "The Conjuring: The Devil Made Me Do It" under C...). On page 1 the visible titles have about 14 descending pairs (about 86% ascending, below the 90% rule), so `detectOrder` returned null and the card went **first**. Compared by SortName the whole library has **0 inversions**, both pages ascending, and the placement function puts every franchise on the right page and slot (Matrix p1 idx 69, Digimon 24, Dragon Ball 26, Pokemon p2 idx 4, Yu-Gi-Oh p2 end).
Not causes: stale assets, File Transformation caching, pager detection (the 0.3.2.1 fix stands), hidden originals (hidden cards stay in the DOM and in the keys). I did not inspect the production DOM or browser caches; the SortName evidence explains the symptom completely.
**Why the earlier tests passed:** the fixture had one forced sort title (inside the 90% tolerance) and the franchise sat on page 2 where titles and SortNames agree. Production-shaped fixture now: 24 forced-sort films on page 1 (`fixtures_movies.py`), a page-1 franchise "Delta Saga" and a franchise exactly at the page 1/2 boundary. On the 0.3.2.1 build the card was **first** (reproduced, `bug0062.mjs`).
Two further defects found while validating (both fixed): (1) unknown order put the card first on **every** page (duplicates in a paged library); now only on the first page; (2) originals of a franchise were hidden only on the page showing its card, so descending order left a member visible on another page; now hidden wherever the card belongs to the listing.

### Correction
`order.js` `sortKeyOf`, unknown order = first page only. `library.js`: SortNames of the page's items from one `GET Items?Ids=..&Fields=SortName` (signed-in user's own client, cached per id, cleared on every navigation and `refresh()`); neighbour lookup for the previous page uses SortName; card not placed until the names are known; if the lookup fails the card is **not guessed**: shown once, first on page 1; originals hidden on every page of the listing. The direction is still inferred, but from exact SortNames (0 inversions), no longer from titles. Jellyfin Web 12.4 keeps the sort direction in a React state/local setting I did not rely on.

### Targeted test results (isolated, 0.3.2.2 build; `run_all.sh`, the full regression and an upgrade rehearsal were not repeated)
| Suite | Result |
|---|---|
| `build.sh` (xUnit) | 247/247 |
| `node --test tests/web` | 16/16 (new: forced sort titles; unknown order shown once. The first fails on 0.3.2.1: no `sortKeyOf`) |
| `bug0062.mjs` (new, real browser, 4 pages) | **21/21**: ascending, descending, ascending restored: each card exactly once, natives in the server's SortName order, each card after exactly the expected number of films (alphabetical placement, not just no duplicates); page-boundary franchise on the right page; Anime listing intact; lookup failing (client rejects the Ids request): each card once, listing intact; request asks only for `Fields=SortName` of the listed ids. **Fails on 0.3.2.1** (card first) |
| `phase77.py` / `phase77.mjs` | 16/16 / ALL PASSED (BUG-006 paging, BUG-007, BUG-008 preserved) |
| `phase76.py` / `phase76.mjs` (Anime and Movies listing, hiding, restricted users; merged fixture rebuilt by hand with an Unrelated Show/Movie) | 26/26 / ALL PASSED |
| `bug0062_perm.py` | no token is refused; see limitation 1 |

### Remaining limitations
1. **Permissions [RUN]:** the SortName lookup is the signed-in user's own request and only asks for the ids of cards already on their page. Jellyfin 12.4 itself does not apply a user's library restriction to an `Ids` lookup (an anime-only user gets the SortName of movie ids with no plugin involved), so the plugin adds no exposure; nothing to fix here.
2. Sort direction is inferred (now from exact SortNames), not read from Jellyfin Web's state. Other sort modes keep "card first, first page only".
3. Not browser-tested: a failing lookup is simulated by rejecting the request in the page, not by a server error; a Shows (TV) library of the same shape was covered by the Anime listing in `phase76.mjs` only.
4. The filter-aware neighbour limitation and custom franchise sort names (Phase 9) are unchanged.
5. The merged Pokemon+Digimon+unrelated snapshot used by phase76 was not recorded before; rebuilt from `snapshot.json` + `snapshot_digimon.json` + "Unrelated Show/Movie" (distinct folder and file names).

### Proposed release 0.3.2.2 (frontend only, no data/API change, rollback to 0.3.2.1 by `rollback-upgrade`)
Steps after approval: commit (done); `make-artifact.sh` twice (hash identical); pins `V3122_*` and the 0.3.2.1 -> 0.3.2.2 upgrade in `jfu-server.sh`; supervised upgrade with `config-baseline --focused` / `config-verify 0.3.2.2 --focused`; then manual check of the Movies listing (Matrix, Digimon, Dragon Ball, Pokemon, Yu-Gi-Oh) both ascending and descending.
