# Phase 9.0: design and architecture (UI and administration overhaul)

Status: **DRAFT for approval. Nothing implemented, built, released or deployed. Production untouched.** Baseline: production 0.3.2.2.
Authored by Sonnet 5.5 from a read-only audit of the source. Per `CLAUDE.md`, sections 4 (data model / backend) and 9 (security) should get an **Opus 5.5 review** before approval. Tags: [SRC] confirmed in source, [RUN] confirmed at runtime, [HYP] hypothesis to verify in 9.0b.

## 1. Audit of the current interfaces

### 1.1 Administration (`Configuration/adminPage.html` 326 lines + `Web/editor.js` 250 lines) [SRC]
- One dashboard page, `IHasWebPages` configuration page, `data-role=page`, Jellyfin `emby-button`s. Sections stacked vertically: *Franchises* list, a `<details>` "New franchise" form (name, search, results, picked list, Create), *Reconciliation* (summary, scan notice, list, Reconcile / Export / Import), *Before uninstalling* (Clean up collections, Resume).
- Editing a franchise opens an **overlay panel** (`.foPanel`, `editor.js open(ctx)`) with: entries of the current view, per-entry details (name, number, position, season overrides, anchor, date correction / hide), an "add entries" search (query/results/scroll kept since 0.3.2.1), views and settings (presentation, hiding, display libraries, description).
- Anchors and entry overrides take **numeric season/episode inputs**; ordering uses single up/down moves (`POST Nodes/{id}/Move`).
- The list shows only `Name`, `ETag`, `UnresolvedSources` (`AdminSummary`): **no artwork, no source/movie/episode counts, no status** per franchise.
- Accessibility: 3 `aria-` uses in the page, 8 in `editor.js`; no visible-focus or live-region design; no unsaved-change tracking (each action writes immediately with `If-Match`).

### 1.2 User-facing franchise page (`Web/browser.js` 427 lines, `franchise.css` 137, `routes.js`, `main.js`) [SRC]
- Plugin-owned hash route `#/franchise?id=` rendered into a `position: fixed` full-screen `.foApp` layer over Jellyfin Web (not a native details page). Modes: Seasons (flat), By series (grouped), Timeline (manual), Chronological. Series-like header (backdrop, title, Play/Resume from `Timeline/Next`), section grids (`.foGrid`), timeline **list rows** (`.foRow`, 50 per page, "Load more" + IntersectionObserver, 412 reload on stale revision).
- Theme: colours come from `var(--fo-bg)` with fallbacks (`#101010`, `#fff`, `#000`) and Jellyfin's button classes, plus a hard-coded accent `#00a4dc` (4 uses). Responsive breakpoints at 640 px; `prefers-reduced-motion` and `hover: none` handled once each.
- Library cards (`library.js`, 225 lines): card cloned from a native card, placed by SortName (0.3.2.2).

### 1.3 Existing API [SRC]
Admin (`/FranchiseOrganizer/Admin/...`, administrator only, `If-Match` on writes): franchise `GET/POST/PUT/DELETE`, `Sync`, `Presentation`, `Hiding`, `Reconciliation`, `Export`/`Import`, `Cleanup`, `Resume`; per view `POST/PUT/DELETE`, `Nodes` (add/remove/move **one**/anchor), `Overrides` (section name/number/position/hide), `EntryOverrides` (date/hide, one entry). User: `Franchises`, `Sources`, `Sources/{s}/Seasons/{n}/Episodes`, `Views/{v}/Sections`, `Sections/{n}/Items`, `Timeline`, `Timeline/Next` (all user-permission-aware), `LibraryEntries`, `PageInfo/{id}`, `HiddenMembers`, `Health`.
Data model: sources (series/season/movie/episode refs), views (Flat/Grouped, Manual/Chronological), nodes (Series, Season, Item with `EntryCategory` Movie/Special/Ova/Short/Featurette/Other, Group with `GroupKind` Category/Arc/Era/VirtualSeason), anchors, section and entry overrides. Per-franchise **settings** (`settings.json`): ShowInLibrary, HideOriginals, Description, DisplayLibraryIds.

### 1.4 Constraints carried forward
Franchise ids, collection ids, original item ids, watched state, ETag concurrency, fail-open, permission-aware answers, no media/NFO/metadata writes, no new frameworks. BUG-001/004/006/007/008/009 behaviours are regression anchors (section 14).

## 2. Information architecture

```
Dashboard > Franchise Organizer
 ├─ Navigation (left, persistent)        franchise list + search + New
 └─ Workspace (right) for the selected franchise
     Overview | Members | Viewing orders | Appearance | Advanced
 Global (not per franchise): Reconciliation summary, Import, Export all, Before uninstalling  -> "Library" menu at the top of the navigation
```
Deep links: `...#/configurationpage?name=FranchiseOrganizer&f=<id>&tab=members` so selection and tab survive reload and back/forward; scroll and picker state kept in `sessionStorage` per franchise.

## 3. Wireframes

### 3.1 Admin, desktop (>= 1000 px)
```
+--------------------------------------------------------------------------------------+
| Franchise Organizer                                  [Library v] Reconcile  Export    |
+----------------------+---------------------------------------------------------------+
| [search franchises_] | Pokémon                         ● In sync   [Open] [Collection]|
| [ + New franchise  ] | Overview | Members | Viewing orders | Appearance | Advanced   |
| A-Z v                |---------------------------------------------------------------|
| [img] Avatar     3 s | [backdrop/poster]   Description ........................      |
| [img] Digimon    5 s | 38 sources · 33 movies · 1,297 entries · 2 viewing orders      |
| [img] Doctor Who 12 s| Card in: Anime        Originals: hidden        Last sync: 19:02|
| ▶[img] Pokémon  38 s | Unsaved changes: none                                          |
| [img] WWE Univ.  2 s |                                                               |
+----------------------+---------------------------------------------------------------+
```
### 3.2 Admin, mobile (< 700 px)
```
[≡ Pokémon v]  ● In sync          navigation = full-screen list opened by the selector
[Overview|Members|Orders|Appearance|Advanced]   tabs scroll horizontally
(content single column; Save / Cancel bar sticky at the bottom)
```
### 3.3 Members tab
```
[ + Add members ]   filter: [All v]  [search_]            membership (franchise)   |  entries of the selected order
[poster] Pokémon (Series) 1997 · Anime · seasons 1-25 · visible  [edit] [remove]
[poster] Pokémon the Movie 2000 · Movies · Movie · visible       [edit] [remove]
```
### 3.4 Media picker (modal, reused for "New franchise" and "Add members")
```
Search [ title________ ] Type [All v] Library [All v] Year [____]  [Clear]
+-----------------------------------------------------------+  Selection (3)
| [poster] Pokémon (Series) 1997 · Anime        [ Add all ] |  - Pokémon S1-S3
|   v seasons: [x] S1 [x] S2 [x] S3 [ ] S4 ... (episodes v) |  - Mewtwo Strikes Back
| [poster] Mewtwo Strikes Back 1998 · Movies   ✓ Added      |  [ Add selection ]
+-----------------------------------------------------------+  groups/labels: [none v]
```
### 3.5 Viewing orders (editor + preview)
```
Order [Default v] [Rename] [Copy] [Delete] [Set default]   Layout [Grouped|Flat]  Order [Manual|Chronological]
Entries (drag ⋮⋮ to move; keyboard: select, Alt+↑/↓)        | Preview (virtualised, 50 rows)
 ⋮⋮ Season 1 ................ [..]                          |  1  Ep 1 · S1E1 · 1998-04-01
 ⋮⋮ Movie: Mewtwo (anchor: after S1E12) [anchor...]         |  13 Movie · anchored · 1998-07-18 (why?)
Anchor dialog: Movie [..] → Series [..] → Season [v] → Episode [search v] → ( ) before (•) after
```
### 3.6 Franchise page, desktop
```
[backdrop]  Title · year-range · genres      [▶ Resume S2E5]  [Collection]
Show as: Seasons | By series | Timeline | Chronological          [List|Grid]
Season 2  [Select season v]                                     ‹  ›
 [thumb][thumb][thumb][thumb][thumb]  ...horizontal, lazy...  (S:E - title, watched ✓, progress bar)
Seasons   [poster S1 (24)] [poster S2 (23)] ...
Movies    [poster][poster] ... (only if the franchise has films; sole row for movie-only)
```
Mobile: header stacks, episode row scrolls by touch with snap, season selector is a native `<select>`-style sheet.

## 4. Backend and API compatibility (needs Opus review)

| Feature | Existing API sufficient? | Change needed |
|---|---|---|
| Navigation counts, thumbnail, status | No: `AdminSummary` has name/etag/unresolved only | **Add** `GET Admin/Franchises/Summaries` (or extend `AdminSummary`, additive): source count, movie/episode counts, view count, image item id, sync status, display libraries. Counts computed server side from the resolver (cache per revision). |
| Overview "last reconciliation" | `GET Reconciliation` has the report [SRC] | Frontend only |
| Members tab | `GET Sources` (+ seasons/episodes) | Frontend; optional `Sources?include=counts` |
| Picker | Jellyfin `Items` search (user token) | Frontend. Already-added state from `AdminFranchise.Sources` |
| Add whole series / season / episode | `PUT {id}` replace sources + `Nodes` add | Frontend [HYP: confirm Season/Episode source kinds in `FranchiseEditor.Apply`, verify in 9.0b] |
| Drag-and-drop (incl. between groups) | **Yes**: `Move` takes `ParentGroupId` + `Index` | Frontend; each drop is one ETag write |
| Bulk move/remove/hide/label | One call per entry; non-atomic, N ETag cycles | **Add** `POST Views/{v}/Batch` (list of ops, one ETag, all-or-nothing, max N ops) — optional, only if single calls prove too slow/risky in 9.2 |
| Visual anchor selector | `SetAnchor` takes series item, season, episode | Frontend (seasons/episodes endpoints supply the selector data) |
| Preview before commit | Timeline API reads the **saved** document | **Add** `POST Views/{v}/Timeline/Preview` taking a draft view (not stored), same engine, same paging. Alternative: save drafts as the user's pending state client-side and preview only the saved order (weaker). |
| Draft / undo | Client-side only | Frontend; drafts are applied as ordered ops with ETag at Save |
| Custom sort name, artwork/backdrop choice | **No** (not in document or settings) | **Add** to `settings.json` per franchise: `sortName`, `posterItemId` / `backdropItemId` (member item ids or uploaded plugin-owned file name); additive, `PresentationSetting` gains nullable fields. No franchise-document schema change. |
| Episode override editor, diagnostics | `EntryOverrides` single | Diagnostics: **add** read-only `GET Views/{v}/DateDiagnostics` (missing, inherited, overridden, suspicious). Bulk overrides: **add** `POST Views/{v}/EntryOverrides/Batch` (+ preview mode) using the Batch semantics above. |
| Filename-derived dates | No | **Add** server-side parser (`FilenameDates`), preview returns (item, filename, proposed, status); **filesystem paths never returned**, only the file name part, administrator-only [security 9] |
| Timeline jump / search | `Timeline` has startIndex/limit | **Add** `Timeline?findDate=` / `findItem=` returning the index, and `Timeline/Index` (year → first index) — small, additive; search-in-timeline by title server side |
| Inline episode browser | Seasons/Episodes endpoints exist | Frontend. Cross-series season identity needs a **virtual season key** (node id + season number), not the bare number [SRC: `SectionKey`] |
| Library sorting (active sort state, filters, other modes) | Server not involved | Frontend, plus study of Jellyfin Web's state (9.4) |
| Unsaved state / conflicts | `ETag`/`If-Match`, 412 [SRC] | Preserve unchanged |

Every new route is additive; old clients (the 0.3.2.2 scripts during an upgrade) keep working.

## 5. Configuration migrations
- `settings.json`: add optional `sortNames`, `artwork` maps keyed by franchise id (written only when set, like `displayLibraries`). Legacy files load as before. Known risk (0.3.1.1 lesson): an older version rewriting `settings.json` drops unknown fields; document it in the release notes, rollback keeps franchise documents intact.
- Franchise documents: **no schema change planned.** If Batch needs none, `schemaVersion` stays. Any document change would require Opus review and the full upgrade rehearsal.
- Uploaded artwork (if chosen in 9.1): stored in a plugin-owned `artwork/` folder under the plugin configuration path, referenced by file name; never under media paths; included in export/backup.

## 6. Reusable component inventory
Existing, to keep: `h()` DOM helper (`dom.js`), `card()` (`browser.js:196`), `status()` loading/empty/error, `toast()`, `timelineRow`, `playButton`, `progress`, `.foGrid`/`.foGridWide`, ETag-retry wrapper `raw()` (`editor.js`), `placement()`/`order.js`.
New (plain ES modules, no framework): `WorkspaceShell` (nav + tabs + route state), `FranchiseNav`, `MediaPicker` (shared by create and edit), `DraftStore` (ordered local ops, undo/redo, dirty flag, Save/Cancel, conflict state), `DragList` (pointer + keyboard + touch fallback), `AnchorDialog`, `OrderPreview` (virtualised list), `Toolbar/Tabs/ConfirmDialog/DangerZone`, `EpisodeRow` (horizontal scroller), `SeasonSelect`, `DateDiagnosticsTable`.
Decision: no React/Vue/Lit; Jellyfin's `emby-*` elements and its CSS variables only.

## 7. Theme integration and accessibility
- Replace hard-coded colours with Jellyfin CSS variables where they exist and `inherit`/`currentColor`/system colours otherwise; keep one accent via the active theme's button class instead of `#00a4dc`. Test with the default dark theme, a light theme and one popular custom theme (verify what is installed in the test instance).
- Keyboard: every drag action has a button/keyboard equivalent (select + Alt+↑/↓, "Move to…" dialog); roving tabindex in lists/tabs (ARIA tabs pattern); visible `:focus-visible`; `role=status` live region for save/conflict messages; labels on icon buttons; 44 px touch targets; contrast checked against theme variables; `prefers-reduced-motion` for all transitions.
- Clients: supported = Jellyfin Web desktop/mobile browsers and web-based clients that load injected scripts; native TV/desktop/Android/iOS clients are not assumed. Documented in the release notes; the mobile-app icon bug is reproduced first (Phase 9 item) before the icon strategy is fixed (likely inline SVG instead of the icon font).

## 8. Performance strategy
Baselines to **measure first** (9.0b, isolated instance with Pokémon and WWE-shaped fixtures, plus read-only production counts): timeline page time (known: Pokémon ~187 ms at limit 50), admin franchise load, picker search latency, DOM node count of a long list, save round trip, reconciliation time. Targets are set only after the baselines. Techniques: virtualised/windowed lists for previews and long member lists, `loading=lazy` thumbnails and `IntersectionObserver` for the episode row, `AbortController` on superseded searches, debounce, per-revision summary caching, no full-library requests for UI-only changes, batched writes. Retain risk-based production verification (focused mode for frontend-only releases).

## 9. Security and permissions
- All new admin routes require the elevation policy and `If-Match`; user routes stay permission-aware (items the user cannot see are omitted and not counted).
- Filename dates: parse only the file **name**, return no directory paths, administrator-only, preview-then-apply, stored in the plugin document only, reversible by deleting the overrides (batch revert). Never writes media, NFOs, filenames or Jellyfin metadata.
- Uploads (if any): content-type sniffing, size limit, image types only, stored under the plugin folder with generated names, served with fixed content types; no SVG scripts.
- Imported text rendered with `textContent` only (existing `dom.js` rule). The SortName/`Ids` lookup stays limited to ids already visible to the user (decision 2026-12-03).
- Phase 9.5 templates: untrusted declarative JSON, schema validation both sides, size/depth limits, no scripts, no outbound requests by the plugin, administrator approval and preview, reversible; separate repository. Out of scope here.

## 10. Specific design answers
- **Search state / BUG-008:** `MediaPicker` owns its state object outside the render function (as `editor.js open()` does now); Add never re-renders the form; the "Added" markers update in place. Regression test kept.
- **Duplicates:** the same *source* cannot be added twice; two distinct seasons of one series are distinct sources. The "Added" indicator is per season.
- **Movies and specials in the inline browser:** never numbered as episodes. In Chronological/Timeline order they appear in the timeline; in the season row an anchored film shows as a distinct "movie" card (poster aspect, badge) after/before its anchor episode **only when "Show anchored films" is on**; default: films live in the *Movies* row below. Movie-only franchises show only the Movies row.
- **Default season:** the season containing Next Up (from `Timeline/Next`), else first with unwatched, else first. Identical season numbers across series are disambiguated by the node (virtual season) and shown as "Series name · Season N" when more than one series is present; franchise name/number overrides are honoured.
- **Optional:** inline browser as a per-franchise Appearance setting (default on) and a per-user local toggle.
- **BUG-005 lesson:** the timeline row's "why here" explains: manual rank, anchor, effective date and its source (Jellyfin / override / inherited) and the original date; Chronological vs Manual labelled by a persistent banner (exists: `foNote`) plus a mode badge.
- **Custom sort names:** one optional string per franchise, applied by `library.js` (replace the title key) and shown in Appearance with the effective position preview; legacy franchises sort by name as today.
- **Active sort state (9.4):** investigate Jellyfin Web 12.4's sort storage (the React page keeps it in local/session storage per library [HYP: verify]); use it when present, fall back to the exact-SortName inference of 0.3.2.2; never break the fallback.

## 11. Checkpoints, dependencies, relative complexity (S/M/L/XL)
Proposed adjustments to the requested sequence:
1. **9.0b (new, small): measure and verify** - performance baselines, verification of the [HYP] items (Season/Episode sources, Jellyfin Web sort state, mobile icon reproduction), a clickable HTML mock of the workspace and of the franchise page for approval. (S)
2. **9.1 Administration workspace** (M-L): shell, navigation with summaries endpoint, Overview, Members (read), Appearance (incl. sort name and artwork fields = the one settings addition), Advanced + danger zone. Backend: Summaries, settings fields. Release as 0.4.0 (settings addition).
3. **9.3 User-facing page, moved before 9.2** (L): theme pass, inline episode browser, Movies row, grid toggle, icons. Frontend only; high user value; no admin dependency. Release 0.4.1 frontend-only (focused verification).
4. **9.2 Media picker and visual editor** (XL): picker (also replaces the New franchise form), drag-and-drop, anchor dialog, draft/undo, preview endpoint, Batch only if needed. Depends on 9.1 shell and the DraftStore. Release 0.4.2.
5. **9.4 Advanced usability** (L): timeline navigation endpoints, diagnostics, bulk filename dates, library sorting items, accessibility and performance passes. Depends on 9.2 (episode override editor reuse) and 9.3.
6. **9.5 Community templates** (separate design; depends on 9.2 import preview).
Rationale: 9.3 needs no backend and delivers the most visible gain early; the settings additions (sort name, artwork) are batched with 9.1 so there is **one** settings-schema change and one upgrade rehearsal; 9.2 is last of the big three because it is the riskiest and benefits from the shell and the picker work being proven first.

## 12. Acceptance criteria (per checkpoint, abridged)
- **9.0b:** baselines recorded in `PHASE_9_REPORT.md`; every [HYP] resolved or marked; mocks approved.
- **9.1:** list shows artwork/counts/status for all 11 production-shaped franchises without extra per-franchise round trips; selection and tab survive reload and back; unsaved indicator for settings; ETag conflict (412) shows a conflict banner and keeps the draft; destructive actions behind a confirmation in a danger zone; narrow-window layout usable; keyboard-only operation of nav and tabs; settings written only when set; `settings.json` legacy file loads; old 0.3.2.2 settings round-trip byte-identical.
- **9.3:** inline row for a 2-series franchise with duplicate season numbers shows distinct seasons; default season = Next Up; thumbnails/watched/progress match native; movie-only shows Movies row only; touch scroll and arrow keys; theme check in two themes; no regression of BUG-001/004/006 listing tests; Play/Resume use original ids.
- **9.2:** picker preserves query/results/scroll after Add and after a failed Add (BUG-008 test kept); movie-only creation works; multi-add of distinct seasons works, true duplicates refused; drag between groups equals `Move` results; every drag has a keyboard path; unsaved changes warned on navigation; preview equals the saved timeline after Save; large franchise (1,300 entries) preview stays windowed (DOM rows <= window).
- **9.4:** timeline jumps land on the right index; diagnostics list matches a fixture with known bad dates (WWE-shaped), warnings advisory; bulk filename dates: preview, partial apply, full revert restores the previous chronological order, no media/NFO/metadata writes, no paths in responses; custom sort name placed correctly ascending/descending in a paged fixture; sort-state fallback works when the state is absent.
Release milestones: targeted suites per checkpoint; full regression and an upgrade rehearsal at 0.4.0 and the final Phase 9 release only.

## 13. Risks and unresolved design decisions
1. **Preview of a draft** needs either a new preview endpoint (preferred) or a weaker saved-only preview. Decision needed.
2. **Batch endpoint** vs sequential single writes (atomicity vs scope). Decide after measuring 9.2 prototypes.
3. **Artwork:** pick existing member images only (simple, no upload) vs allow uploads (new security surface). Recommendation: members' images first, uploads later.
4. **Navigation counts cost** on big libraries (resolver per franchise); needs per-revision cache.
5. **Jellyfin Web internals** (React sort state, theming variables, dashboard page chrome) can change between 12.x minors; keep fallbacks and the upgrade drill.
6. **Mobile app icon issue** unreproduced; strategy uncertain until 9.0b.
7. **Scope**: sections 1-12 of the request are about 4 release-sized efforts; the plan above releases in slices (0.4.0, 0.4.1, 0.4.2, then 9.4) rather than one big bang.
8. **Opus review** of sections 4, 5 and 9 is pending (CLAUDE.md model allocation).
9. The private beta: new settings fields mean testers' rollback to 0.3.2.2 can drop them; documented.

## 14. Regression anchors
BUG-001 (listing order), BUG-004 (display libraries, cross-library hiding), BUG-006 (SortName placement, one card per listing), BUG-007 (movie-only create), BUG-008 (search kept), BUG-009 (date handling untouched); permission-aware visibility, fail-open, native collection fallback, original playback ids. Existing tests to rerun per checkpoint: `node --test tests/web`, `phase77.mjs`, `phase76.mjs`, `bug0062.mjs` for listing work; xUnit for backend additions.

## 15. Approval gate
Approve or amend: (a) the IA and wireframes, (b) the sequence 9.0b -> 9.1 -> 9.3 -> 9.2 -> 9.4 -> 9.5, (c) the additive API list in section 4, (d) decisions 1-3 in section 13. Then 9.0b starts. Nothing is implemented until then.

## 16. Phase 9.0b addendum (2026-12-04): approved decisions and results
Approved by the user: server-side draft timeline preview using the existing ordering engine; batch endpoint deferred; custom posters/backdrops only from existing member artwork (no uploads); Phase 9.3 before 9.2; incremental releases; Phase 8 stays skipped. Measured baselines, verification findings, mockup guide and outstanding decisions are in `PHASE_9_0B_REPORT.md`; mockups in `docs/phase9/mockups/`, screenshots in `docs/phase9/screenshots/`; the Opus review brief is `OPUS_REVIEW_PROMPT_PHASE9.md`. **Gate: visual design approval (9.0b). 9.1 does not start before it.**
