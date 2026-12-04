# Phase 9.0b: baselines, technical verification, mockups

Status: **complete, stopped at the visual design approval gate** (2026-12-04). Nothing was implemented in the plugin, built, released or deployed. Production was only read (admin API GETs); every write and every browser measurement ran in the isolated Docker instance (`research/phase0`). Tags: [RUN] measured, [SRC] read in source, [HYP] not confirmed.

## 1. Performance baselines (current interface, isolated instance, Pokémon 38 sources / 1,297 timeline entries, Digimon small)

Script: `research/phase0/perf9.mjs <base> <outdir>` (headless Firefox over WebDriver BiDi plus `ApiClient.ajax` timings; 7 samples per call). Raw JSON is kept out of Git.

| Measure | Result [RUN] |
|---|---|
| Admin list API | median 5 ms (max 23) |
| Admin franchise detail (Pokémon / Digimon) | 62 ms (max 83) / 12 ms |
| LibraryEntries | 7 ms |
| Timeline page, 50 entries, manual / chronological | 195 ms / 193 ms |
| Timeline 200 entries / deep page (offset deep in the list) | 194 ms / 192 ms: **cost is per request (~190 ms), not per row or offset** |
| Sections (Pokémon) | 173 ms |
| Media search (Series+Movie) | 18 ms |
| Save latency (unchanged-value PUT Presentation) | 4 ms (max 10) |
| Admin page: ready / DOM / requests / transfer | 517 ms / 478 elements / 14 (7 plugin API) / 137 KB; 0 images |
| Admin with editor open | 580 elements (editor panel 101) |
| Franchise page, Pokémon, flat | 528 ms / 806 DOM / 52 requests (44 Items API) / 39 images |
| Franchise page, Pokémon, chronological (first 50) | 523 ms / 739 DOM / 60 requests / 50 images / ~273 KB images |
| Franchise page, Digimon | 519 ms / 369 DOM / 15 requests |
| Pokémon timeline fully loaded via "Load more" | **~10 s, 10,715 DOM elements, 1,297 images** |

Findings: (a) the server is fast; the cost is client-side and request-count. (b) Fully expanding a large timeline is the only real hazard (10k DOM nodes, 1,297 images). Phase 9 must window the list (render about 50-100 rows, recycle) and lazy-load images; the mockup demonstrates a windowed preview (16 rows in the DOM for 1,297 entries). (c) The ~190 ms timeline cost is constant, so a larger page size (100) is cheaper per row than 50; this feeds the draft-preview endpoint design (one call per preview, debounced).
Production: the admin list and detail GETs were timed read-only and were in the same range; the **timeline API cannot be measured from production with an API key** (it requires a user session, 403 otherwise) and was not. Thumbnail load time was counted by request and bytes, not timed per image. A WWE-shaped fixture (many small seasons) was **not** measured [HYP: behaves like Pokémon].

## 2. Technical verification

| Question | Finding |
|---|---|
| Seasons/episodes as source kinds | [SRC] `MediaKind` is Series, Movie, Episode only. Seasons exist only as view-level `SeasonNode`s; the Sections API returns `{NodeId, SeasonNumber, Kind, Name, NativeName, Number, Position, Item}`. Episode picks already exist as Episode sources. |
| Move / drag-and-drop API | [SRC] `Nodes/{id}/Move` takes `ParentGroupId` and `Index`; groups hold only ItemNodes (inserting anything else is rejected), groups cannot nest. A drag-and-drop UI maps 1:1 onto Move; no new endpoint needed. Reordering across a series' own seasons is not a thing (seasons are fixed by the series). |
| Anchors | [SRC] Anchor(SeriesItemId, Season, Episode, Placement before/after). The mockup replaces typed numbers with series/season/episode pickers; the API is unchanged. |
| Active sort in Jellyfin Web | [RUN] Web 12.4 persists sort/filter/view state in `localStorage` under `"movies - <libraryId>"` / `"series - <libraryId>"`. Reading it is possible from the plugin's page script (same origin). Default when the key is absent: [HYP] Jellyfin's default (SortName ascending), not verified. |
| Theme integration | [RUN] Web exposes `--jf-palette-*` CSS variables (primary-main #00a4dc, background-default #101010, background-paper #202020, text-primary #fff, text-secondary rgba(255,255,255,.7)). The plugin CSS hard-codes #00a4dc/#fff/#000/#101010 today; the mockups use the variables with the stock values as fallbacks, so a custom theme restyles them. |
| Inconsistent mobile icons | [HYP, not reproduced] The plugin uses Unicode glyphs (↑ ↓ ▶ ✓, 2 uses each) while Jellyfin uses the Material Icons font; glyph fallback differs per phone font. Fix: use the Material Icons class (already loaded by Web) with text labels. Could not test in the real mobile app. |
| Inline episode browser APIs | [RUN] Sufficient with existing calls: the Seasons/Sections endpoint for the season list and `Items?ParentId=<season>` / the plugin Episodes endpoint for cards. Episode DTO has Name, Id, RunTimeTicks, ParentIndexNumber, SeasonId, ImageTags.Primary, UserData{Played, PlaybackPositionTicks, IsFavorite}: enough for thumbnails, watched tick and resume bar. Next Up: Timeline/Next. No backend change needed for 9.3 beyond optional convenience. |
| Member artwork selection | [SRC] There is **no artwork field** in the document or Presentation; this needs a new, additive setting that stores a member item id plus image type (Primary/Backdrop), resolved at read time. Not implemented; design only. Cannot confirm the Web library card uses the BoxSet image the plugin would need to override. |
| Unconfirmed | Real mobile app icon cause; default sort without a stored key; WWE-shaped timing; production timeline latency; per-image thumbnail timing. |

## 3. Mockups

Standalone, no server, no network, no dependencies, plain scripts: open `docs/phase9/mockups/admin.html` or `franchise.html` straight from disk (double-click, or `firefox docs/phase9/mockups/admin.html`). All data is synthetic (fictional shows, generated gradient posters).

URL hash shortcuts: `admin.html#f=orion&tab=orders` (tabs: overview, members, orders, appearance, advanced; franchises: orion, nova, arena, harbor, quasar, echo); `&dirty=1` (unsaved draft), `&conflict=1` (stale-ETag banner), `&picker=1`, `&anchor=i1`, `&theme=light|violet`. `franchise.html#mode=seasons|series|manual|chronological`, `&view=grid`, `&demo=movies`, `&theme=...`. The grey demo bar switches themes; admin has demo checkboxes for a 412 conflict and a failing Add.

What is demonstrated: searchable franchise sidebar with status dots (collapses to a selector on mobile); tabs Overview / Members / Viewing orders / Appearance / Advanced with arrow-key navigation; sticky save bar with unsaved indicator, undo/redo, Cancel, discard confirmation, conflict and reconcile banners; the media picker (type/library/year filters, season and episode selection, selection kept across searches, "Added" state, scroll preserved, failure keeps everything); the order editor (mouse drag with before/after/into-group drop cues, Alt+Up/Down, up/down buttons and a "Move to position" menu as accessible alternatives, anchor picker, groups, live draft preview windowed for 1,297 entries, manual vs chronological); appearance (description, member-artwork poster/backdrop picks, display libraries, sort name with a "sorts between X and Y" preview); diagnostics (filename-date suggestions for ISO, "Month D, YYYY"; ambiguous and unsupported formats flagged, select, preview, apply as overrides, revert, nothing automatic); the user page (backdrop hero, inline season selector, horizontal episode cards with watched tick, resume bar and Next Up, season posters below with unwatched badges, movies row, movie-only variant, timeline list/grid, jump to Next Up/year, search, "why is this here" lines, load-more with a position indicator).

Screenshots (`docs/phase9/screenshots/`, 19 files, desktop 1400 px and mobile 390 px, plus light and custom-violet themes): admin-01..12 and franchise-01..07.

Limits of the mockups: drag-and-drop is only exercised in a real browser (screenshots are static); the draft preview here is client-side, the real one calls the server-side preview endpoint; touch drag is not tested (buttons and the Move menu are the touch path).

## 4. Closed-beta considerations
- 0.3.2.2 remains the stable baseline for testers; Phase 9 work lives on separate branches/pre-releases (`0.4.x-beta`), never replacing the stable manifest entry.
- Record legitimate beta feedback in HANDOFF (and GitHub issues); triage by regression anchors, not by feature requests.
- Do not expand scope to attract users; Phase 9 scope is the approved list only.
- Never commit private production data, credentials, tokens or configuration exports. This report contains only synthetic mockup data and aggregate timings; no library titles or paths from production other than franchise names already public in the project notes.
- New settings fields mean a tester's rollback to 0.3.2.2 can drop them (documented, see section 9 of the design).

## 5. Outstanding design decisions (for the user)
1. Approve the visual direction of the five mockups (or list changes).
2. Member artwork: confirm "existing member artwork only, stored as item id + image type" and that the franchise card image override is acceptable even if the Web card cannot be verified to honour it (needs a 9.3 spike).
3. Mobile icons: approve replacing Unicode glyphs with Material Icons plus text labels.
4. Season selector: default to the season containing Next Up (as in the mockup) or always Season 1.
5. Chronological view: keep "entries without a date last", with the per-row "why here" line.
6. Timeline grid: ship in 9.3 alongside the list, or defer to 9.4.
7. Diagnostics ambiguous dates (02.03.2001): never auto-guess (mockup), or offer a per-franchise day/month preference.
8. Does `Open native collection` belong in the header (shown disabled in the mockup)?
