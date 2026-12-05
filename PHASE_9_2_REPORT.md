# Phase 9.2 report: visual viewing-order editor and persistent viewing preferences (target 0.6.0.0)

Branch `phase-9.2-visual-editor`. Not merged, not versioned, not packaged, not deployed. Isolated test instance only. Screenshots: `docs/phase9/screenshots-9.2/` (README there). Raw figures: `docs/phase9/perf-9.2.json`.

## What was built
- **Visual editor** in the administration workspace (Viewing orders tab; `Web/orders.js`, `draft.js`, `dnd.js`, `picker.js`, `anchors.js`). It replaces the old editor in the workspace (`editor.js` stays in the package, unused).
- **Draft workflow.** Changes are steps in a draft (undo/redo, Cancel, Save). The client holds no ordering logic: every step is validated and rendered by the server through `POST Admin/Franchises/{id}/Draft/Preview` (non-mutating), and Save sends the same operations in one atomic request (`POST .../Draft`, If-Match, 412 on a stale ETag, nothing written).
- **Interaction.** Pointer-event drag and drop (mouse and touch) with insertion line, auto-scroll, Escape to cancel and an explained refusal for invalid drops; keyboard (Alt+Up/Down, Space to select, Ctrl+Z, Ctrl+Shift+Z or Y, Ctrl+S); Move up/down buttons and a "Move to…" dialog.
- **Anchors**: series, season, episode, before or after, shown in place among its neighbours. Unnumbered seasons are disabled.
- **Unified picker**: one debounced search over series, seasons, episodes and movies with filters, paging (20), a 300-result cap.
- **Bulk edits**: move, hide, show, label, reset customisations, remove from order.
- **Order management**: new, duplicate, rename, delete, make default, presentation and ordering.
- **Diagnostics** (warnings versus blocking errors) and **conflict workflow** (draft kept; reapply on the latest, or discard).
- **Per-user preferences**: the franchise page remembers the viewer's order and mode (`FranchiseOrganizer/Preferences/{franchiseId}`), with "Reset saved view". Precedence: address, then a valid saved choice, then the first order and mode "flat". Saved only when the user chooses; a deleted order falls back and the stale choice is cleared.

## API and storage changes (all additive)
- New: `Admin/Franchises/{id}/Draft/Preview`, `Admin/Franchises/{id}/Draft`, `Preferences/{franchiseId}` (GET, PUT, DELETE).
- Operations reuse `ViewEditor`; new `updateNode`, `setDefaultView`; client-chosen entry and order IDs.
- Storage: `preferences/<userId>.json` (schemaVersion 1, atomic writes, skipped when unchanged, unreadable files kept as `.unreadable`, 500 franchises per user, removed with the franchise or user). Franchise documents are unchanged (no schema bump).

## Security and integrity
- Draft endpoints are administrator-only; limits: 1 MiB body (clean 413 before binding), 1000 operations, page size 200, two concurrent previews (429).
- Preferences use the authenticated user only; API keys are refused; a `userId` in the request is ignored; users cannot read or write a franchise they cannot see (404). `PreferencesController` is the single documented exemption from the elevation rule (it writes only the caller's own data).
- A late write with a lower sequence number never replaces a newer one. Preference writes never touch franchise documents or administrative ETags [RUN].
- Export excludes preferences (xUnit). Older versions read only `franchises/` and backup folders [SRC FranchiseStore]; the 0.5.0.0 plugin was started on the data folder with preferences present: it lists and reads all franchises and leaves the files untouched [RUN]. Jellyfin's own server backup is expected to include the plugin data folder, hence the preferences [HYP, not verified].

## Tests
| Layer | Result |
|---|---|
| xUnit (`./build.sh`) | 353 passed |
| `node --test tests/web` | 53 passed |
| `phase92_api.py` (isolated instance: authorization, limits, preview writes nothing, preview == saved in manual and chronological order, atomic save, 412/428, two-user isolation, restart persistence, 0.5.0.0 rollback) | 43/43 |
| `phase92.mjs` editor, orders, picker, prefs (real browser: mouse drag, keyboard, undo/redo, anchors, bulk, 412 conflict reapply, 720-episode picker paging, saved views, rapid switching, deleted order, ETag unchanged) | all passed |
| `phase92b.mjs` phone 390 and tablet 820 (no horizontal overflow, targets at least 38 px, touch drag, picker and anchor dialog fit) | all passed |
| `light92.mjs` real Jellyfin light theme (contrast checks) | all passed |

Not repeated: the full regression suites and upgrade rehearsal (no change to documents, migration or playback state).

## Performance (isolated instance, Firefox headless, in-page timing)
| Franchise | Rows shown | DOM nodes | Open (ms) | Search (ms) | Draft step (ms) | Timeline preview, first page (ms) |
|---|---|---|---|---|---|---|
| Alpha Beta | 4 | 195 | 18 | 330 (1 req) | 31 (5 req) | 464 (19 rows) |
| Marathon Franchise | 1 | 115 | 1 | 330 (1 req) | – (– req) | 617 (50 rows) |
| Pokémon | 38 | 1111 | 1 | 329 (1 req) | 401 (1 req) | 1234 (50 rows) |
| Year Franchise | 2 | 141 | 1 | 327 (1 req) | 21 (1 req) | 461 (21 rows) |
| Solo Films | 3 | 170 | 1 | 325 (1 req) | 24 (1 req) | 445 (3 rows) |

Open is the time to build the editor when the tab is selected (editors are cached per franchise; the first open costs one request). Search includes the 300 ms debounce. Rows are capped at 100 with "Show more"; the Pokémon franchise (about 1,300 entries) shows 38 top-level rows. A draft step on Pokémon costs about 0.4 s because the server re-applies the whole draft to a document of that size. The 720-episode Marathon season is one entry and loads no episodes until previewed or picked. The franchise page itself is unchanged except for one preference read.

## Findings along the way
- Jellyfin's light theme does not change the administration dashboard (surfaces stay dark, text stays white); the franchise page does go light. Fixed: "Reset saved view" had 2.6:1 contrast on the light page; now readable.
- Oversized draft bodies produced a 500 during binding; now a clean 413 via a resource filter.

## Limitations
- The editor is the only place to build anchors visually; an anchor on a multi-episode file resolves to the whole file.
- Anchored items cannot be placed in groups (the engine ignores anchors for grouped items); the editor refuses the drop and says why.
- Preferences follow the Jellyfin user, not the device. Not tested: real Jellyfin mobile apps.
- A very large draft (hundreds of steps) on a very large franchise re-validates every step; limit 1000 operations.
