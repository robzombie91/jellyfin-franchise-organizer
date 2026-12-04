# Roadmap

This roadmap was revised from the brief using the Phase 0 findings. Each **gate** requires the user's explicit approval before the next phase starts. All experimental builds run in the Docker test instance. Nothing is installed on production without permission.

| Phase | Scope | Exit criteria / gate | Model |
|---|---|---|---|
| **0 ✔** | Environment, source and plugin investigation, runtime probes, architecture | **GATE 0: approve ARCHITECTURE.md and D-001…D-009; answer the HANDOFF questions** | Opus |
| 1 ✔ | Toolchain (.NET 10 SDK, per the user's choice), plugin skeleton, a reproducible Docker test harness (12.4 with synthetic DBZ Kai/Super layout), File Transformation smoke test (W6), mixed-BoxSet UI check (C7) | Skeleton loads in the test instance and answers `GET /FranchiseOrganizer/Health`; FT script injection verified; SG-3 and SG-6 skeleton checks pass | Sonnet (Opus reviews the harness) |
| 2 ✔ | Minimal two-series franchise: FranchiseStore v1, durable refs, ReferenceResolver, `series()` rule, one projected BoxSet, browse API (seasons and episodes, paged) | TEST_PLAN PoC-1…PoC-8 and SG-1, SG-2, SG-4, SG-5, SG-8 pass in the test instance. GATE 2 (production install) moved after the Phase 3 review (D-024) | Sonnet; Opus reviews data-integrity code |
| 3 ✔ | Reconciler (post-scan and events), missing-media reporting, export/import and backups, admin config page (dashboard `IHasWebPages`), uninstall cleanup | Rename, delete and restore scenarios pass (R-1…R-6, SG-4, SG-7). **Required before routine production use.** Then the targeted review, then **GATE 2: permission for a limited, supervised production install (D-024)** | Sonnet |
| 4 ✔ | **Flat and grouped section listing; virtual season name, number, order and hide overrides**; groups (virtual seasons and categories), `items()`, `specials()` and placement overrides, movies between episodes | Pokémon-style specials placed via overrides on synthetic data; F-1…F-4 pass | Sonnet |
| 5 ✔ | Multiple views per franchise, chronological and manual ordering, franchise next-item | Two views of one franchise, each with an independent order | Sonnet; Opus reviews ordering semantics |
| 6 | Web franchise browser (plugin route, posters, grouped **and flattened** season presentation, groups, resume, play buttons, continuous play queue) and standalone fallback page | Usable in jellyfin-web 12.4; degrades cleanly without FT | Sonnet |
| 6.1 | Presentation: franchise cards in libraries, direct entry, series-like page, management only in the dashboard (D-036); reconciler shutdown fix; upgrade-verification fix | Plan below; acceptance 61-1…61-12; **gate P61-G** before any deployment | Sonnet; Opus reviews the settings change and the redirect |
| 7 ✔* | Pokémon validation on production (read-only to the library; writes only plugin JSON and BoxSets). Franchise created 2026-12-02 (38 members, 1,297 timeline entries), hiding enabled 2026-12-03; *final browser acceptance of hiding by the user pending* | User acceptance | Sonnet; Opus for any data issue |
| **7.7 ✔** | **Movie-library corrective maintenance**: BUG-006 (card placement in paged libraries), BUG-007 (movie-only franchises form), BUG-008 (search kept while adding members). Released as 0.3.2.1; BUG-007/008 accepted in production, BUG-006 reopened (see 7.7.1). `PHASE_7_7_REPORT.md`. |
| **7.7.1 ✔ closed** | BUG-006 reopened after 0.3.2.1 failed production acceptance; root cause = card placed by visible title instead of Jellyfin SortName (forced sort titles). Fixed in **0.3.2.2**, deployed and **manually accepted in production** (2026-12-03). **BUG-006, BUG-007 and BUG-008 are resolved.** `PHASE_7_7_REPORT.md` section 7.7.1. |
| **7.8.1 ✔** | 0.3.2.2 release (artifact `19c5a24`, pins `V3122_*`, focused verification, `RELEASE_0.3.2.2.md`) deployed; **0.3.2.2 is the current stable production release.** |
| **7.6** | **Corrective maintenance before Phase 8** (0.3.2.0 DEPLOYED to production 2026-12-03; awaiting the user's manual acceptance of display libraries; BUG-005 open): BUG-004 implemented in isolation (explicit per-franchise display libraries; HideOriginals hides members in every library for users with an accessible replacement; fail-open; rename-following by media paths; tree version 0.3.2.0, not released) and BUG-005 (Digimon movie in Chronological; not reproduced; awaiting production console output). Report `PHASE_7_6_REPORT.md` | **Maintenance release approval gate**: user approves release 0.3.2.0, rehearsal, supervised production upgrade | Sonnet |
| ~~8~~ **skipped** | ~~`dateWindow()` rules; grouping by year, month, era, promotion, show and event type; WWE validation~~ Skipped by the user (2026-12-03): WWE/WWF franchises can be created manually with the existing functionality. The WWE-specific requirements (date-window rules, grouping facets, 50-entry pages under 300 ms at 3k+ items) stay recorded as **potential future enhancements, to be revisited only if limitations appear in actual use**. | — | — |
| **9 (next milestone)** | Upgrade drill (12.x minor bump in test instance), config migration tests, maintenance docs; **plus the usability backlog below** (including the inline episode browser) and **Phase 9.5** (community template repository, below) | Upgrade checklist is green | Sonnet |

## Project status (development in HIATUS since 2026-12-03; resumes only when the user explicitly authorizes it)
Production runs **0.3.2.2 (stable)**, manually accepted. Phases 0-7.8.1 done; **Phase 8 skipped**; **Phase 9 is the next development milestone**, not begun. Resolved: BUG-001 to BUG-004, BUG-006, BUG-007, BUG-008. **Open investigation: BUG-005** (see the backlog entry). Resume steps are in `HANDOFF.md` (top section).
## Phase 9 backlog (from Pokémon, Phase 7; Phase 7.6 additions at the end)
- Timeline needs 25 "Load more" presses for ~1,300 entries (50 per page); consider a larger page, jump-to-season/index, or virtualised list.
- Scroll-triggered automatic loading was not demonstrated in headless Firefox; confirm in a real browser or fix the observer.
- Supplementary series cannot be grouped (groups hold item nodes only, no nesting): evaluate series in groups / a "supplementary" section kind.
- Actual Watchlist (KefinTweaks) compatibility on production is only URL-tested; needs the user's manual check.
- `ReferenceError: e is not defined` in a `blob:` (hls.js worker) script at playback; reproduces with Jellyfin's native Play, no plugin code involved; retest in a real browser.
- Editor note: a hidden Season 0 container can hold files whose metadata names another season (3 such files in Pokémon).
- Franchise card and main series card share the name "Pokémon" while hiding is off.
- Fixtures: keep physical-layout fidelity (done for Pokémon, Phase 7 closeout).
- **Mobile compatibility and usability (reported by the user):** the plugin works in the Jellyfin mobile app, but icons render incorrectly. Investigate which icons (franchise card/page controls, play, editor), why (icon font or SVG not available in the app's WebView, or File Transformation not applied), and test touch navigation, the franchise page layout on small screens, "Load more" ergonomics and resume/playback from the mobile app.
- Digimon (user-created manually, working) should be added to the regression set as a second real-world franchise.
- Open maintenance: rotate the API key; user's final Pokémon hiding acceptance.
- **BUG-005 (open investigation, no code change planned):** the user reports that `Digimon: The Movie` appears correctly in the Chronological view in production (the isolated reproduction put it at index 81 of 255, second page; anchored items sit at their release date in Chronological). Kept open as an investigation per the user's latest instruction; close it only on the user's explicit word. Discoverability/pagination of anchored items stays a Phase 9 usability topic.
- Phase 7.6 follow-ups: a library rename changes its id in Jellyfin (the plugin follows by media paths; a rename also left the library partly indexed until a scan); per-visit `PageInfo` probe cost for hiding franchises placed in another library; Home rows, search and Latest do not hide originals (by design); optional per-franchise "hide in display libraries only" mode (Option A) if Option B proves too aggressive.
- **Phase 7.7/7.7.1 deferred limitations (also: read Jellyfin Web's active sort state directly; investigate upstream Jellyfin's `Ids` query ignoring a user's library-folder restriction) (BUG-006/007/008):** (1) filter-aware alphabetical pagination: the neighbour lookup for a card at the top of page 2+ ignores the active library filters (e.g. "Unplayed only"), the card then stays hidden rather than misplaced; (2) custom franchise sort names (a franchise sorts by its own name, articles dropped); (3) support for additional library sorting modes (date added, release date, random, ratings keep "card first"); (4) faster, risk-based production verification: the full `config-verify` re-reads every item of every franchise source (about 15 minutes for 13.5k items), `--focused` (Phase 7.8 tooling) is the first step, extend with a documented risk table per release type.

- **Inline episode browser (UI backlog, requested):** on the franchise page, a season selector and a horizontally scrolling row of episodes with Jellyfin's native thumbnails, watched indicators and resume progress, so episodes can be browsed in place without leaving the page.
- Phase 7.7/7.7.1 backlog restated: filter-aware pagination, custom franchise sort names, reading Jellyfin Web's active sort state directly, other library sorting modes, and the upstream question that Jellyfin's `Ids` query ignores a user's library-folder restriction (the plugin must not widen its SortName lookup beyond ids already visible to the current user).
## Phase 9.5 (proposed, retained): community template repository
A repository of shareable franchise templates (for example for WWE/WWF, Pokémon, Digimon). Requirements recorded so far: a **strict, declarative JSON format** (data only, no executable content); **external metadata integration** (templates may be matched against external metadata sources; any external access is opt-in, and the standing rule that no library data is sent to third parties still applies); **security requirements**: strict schema validation, size limits, no scripts or paths executed from a template, templates applied only through the plugin's existing validated editor APIs, a preview before anything is written, and nothing moved, renamed or modified in the media. Detailed design to be done at Phase 9.5 (Opus); this entry only keeps the requirement from being lost.
## Phase 10 (optional, proposed; no release commitment)
Public release preparation, only if the user decides to publish: licence and attribution review, README/installation guide, plugin repository manifest and signed/checksummed release artifacts, compatibility matrix (Jellyfin 12.x, File Transformation dependency), removal of personal paths and library names from docs, a clean-install and upgrade test, a security review (admin-only routes, data stored in plugin config only), issue templates and a support statement. Nothing here is scheduled; personal-use status stays the default.

## Deferred review findings (`CODE_REVIEW.md`, D-030)
| Finding | Work | When |
|---|---|---|
| L-2 (R-4) | Browse routes return 404 for newer-schema files; consider repairing only from admin routes and reconciliation | Phase 4 |
| M-3 | Re-read the document after collection writes and project once more if it changed | Phase 4 |
| M-5 | Verify writes against persisted state, once a suitable Jellyfin API is confirmed in source | Before routine use is recommended |
| L-3 | Cache resolutions for browse lists | Phase 4 or 6 |
| L-4 | Surface failed backup writes in the reconciliation status | Phase 4 |

**Moved earlier than in the brief:** WWE-scale performance was validated in Phase 0 (§8), and the rule-based design accounts for it from Phase 2 onwards.

## Phase 6 requirements recorded at the P5-G review (approved, not implemented)
- **Optional hiding of original items, per franchise.** Off by default. The switch and its state are stored separately from the franchise documents (plugin configuration), so turning it off or rolling back needs no schema change.
- **Presentation only, reversible.** Originals are filtered out of Jellyfin's own listings at presentation time; nothing is moved, renamed, copied or written, and unticking the option restores them immediately.
- **Efficient lookup.** A resolved-member lookup maintained by the reconciler (earlier L-3), not a resolution per listed item, and permission-aware: it never reveals a member to a user who cannot see it.
- **Fail open.** If the unified replacement cannot be shown (unreadable or newer-schema franchise, unresolved sources, switch off, error), the originals stay visible.
- **Unsupported schema for non-admins.** A newer-schema franchise answers a non-admin as if it did not exist (404) and exposes no internal configuration detail; administrators get the explanation (earlier L-2).

## Phase 6.1 plan (implemented 2026-12-01 in the isolated instance, gate P61-G pending; design D-036, evidence W10–W13)
Smallest changes that reach the wanted experience. No schema, API-contract or reconciler-semantics change; the server gains one read-only route and one settings property.

**Server**
1. `FranchiseSettings`: add an opt-out list `notInLibrary` beside `hideOriginals` (absent = shown). Admin route `GET/PUT …/Franchises/{id}/Presentation` `{ ShowInLibrary, HideOriginals }`; the existing `…/Hiding` route stays for compatibility. Note: if rolled back to 0.3.0.0 and hiding is then toggled there, 0.3.0.0 rewrites the file without `notInLibrary` (opt-outs lost, franchise shown again; presentation only).
2. Extend `HiddenMembers` into a per-user **library entries** answer (new route `GET FranchiseOrganizer/LibraryEntries`; `HiddenMembers` kept): for each franchise the user can see, `FranchiseId, Name, SortName, LibraryIds` (top-level library of each visible resolved member), `ImageItemId` (the collection if it has a Primary image, else the first visible member series), `HideOriginals`, and `MemberIds` only when hiding is on. Same cache and generation keys, same fail-open rules, same 404 rule for newer-schema franchises.
3. `Reconciler`: stop disposing the `SemaphoreSlim` (or ignore `ObjectDisposedException` on release once disposal has begun). Unit test: dispose during a run raises nothing. Fixes the production log error (PRODUCTION_UPGRADE.md, "Production result").

**Web client (Jellyfin Web, via File Transformation)**
4. `hiding.js` → `library.js`: on the series/movies grid of a library page, insert the franchise cards whose `LibraryIds` include that library, linking to `#/franchise?id=`; position by name when sorted by name ascending, else first; hide originals only when `HideOriginals`. Card built from a cloned native card (as today), stripping third-party decorations.
5. `main.js`: replace the collection-page button with a `history.replaceState` redirect from `#/details?id=<franchise collection>` to `#/franchise?id=…`, unless `fo=native`.
6. `browser.js`: default to the default view's flattened seasons; series-like header (backdrop, title, metadata line, Play/Resume from franchise Next-up, overview) using Jellyfin's CSS classes; Series/Timeline/Chronological and other views in a secondary selector; remove Edit and `openEditor`; Back goes to history, not to the collection.
7. Move `h`/`toast` into a small `dom.js` shared by the browser and the editor.

**Dashboard (no File Transformation needed)**
8. `adminPage.html`: per franchise: Edit (loads `editor.js` inline in the page), Open (`#/franchise?id=`), native collection (`#/details?id=…&fo=native`), "Show in library" and "Hide originals" switches, Delete (existing route, with confirmation). "New franchise": name plus a series search (`/Items?IncludeItemTypes=Series&SearchTerm=`) → existing `POST Admin/Franchises`. Load `franchise.css`.
9. `editor.js`: accept a container to render into instead of an overlay; drop the hiding checkbox (moved to item 8).

**Tooling and docs**
10. `jfu-api.py verify`/`verify-upgrade`: detect a post-install baseline (baseline collections already contain the franchise collection) and then expect identical collections and counts; rehearsal repeats procedure step 4 after `create`.
11. Docs: PRODUCTION_UPGRADE checklist, TEST_PLAN 61-x, README status.

**Acceptance (isolated instance, extend `phase6*.mjs`)**: 61-1 franchise card appears in the Anime/Shows grid of each library holding a member, for admin and restricted user, absent for a user who sees no member; 61-2 card opens unified seasons directly; 61-3 Collections, search and home-row entries of the collection land on the franchise page, Back returns to the list without looping; 61-4 `fo=native` shows the native collection; 61-5 Play/Resume and episode play use original IDs and resume ticks; 61-6 "Show in library" off removes the card at once; 61-7 hiding on/off reversible, off by default; 61-8 dashboard creates, edits, deletes a franchise without File Transformation installed; 61-9 no Edit in the browser, non-admins get 403 on admin routes; 61-10 media/metadata/user data unchanged (`verify`, `jfu-media.py compare`); 61-11 File Transformation + Home Screen Sections cold starts, home page intact; 61-12 stop during a reconciliation logs no `ObjectDisposedException`.

**Risks:** DOM coupling to jellyfin-web 12.4 listing and tab markup (W5), interaction with Jellyfin Enhanced, Home Screen Sections and Merge Versions DOM changes (not reproduced, production-only), redirect flash and history edge cases, paging/count/A–Z mismatch, other clients unchanged. All are presentation-only and fail open to the stock UI.

