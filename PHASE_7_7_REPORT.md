# Phase 7.7: movie-library corrective maintenance (BUG-006, BUG-007, BUG-008)

Status: implemented and tested in isolation; tree version **0.3.2.1 (not built for release, not deployed)**. Production runs 0.3.2.0. Nothing in production was touched; no media, NFO, metadata, watched state or resume position changed (checked: `phase77.py` P77-15/16).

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
