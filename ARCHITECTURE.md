# Architecture Recommendation

Status: **APPROVED at GATE 0 (2026-11-30), with safeguards D-010…D-017 (§8).** Evidence IDs (I*, C*, P*, W*) refer to `FEASIBILITY.md`.

## 1. Recommendation in one paragraph

Build a **new, small plugin**, working name *Franchise Organizer*, that owns a **reference-based franchise model**. It **projects** each franchise into exactly one **native collection (BoxSet) per franchise** (never one per virtual node, D-017) that acts as the cross-client entry point. A **web-client franchise browser** is injected through **File Transformation** and provides:

- virtual seasons, categories and arcs,
- timelines,
- mixed-media browsing.

All playback uses the **original item IDs**. This is option 4 from the brief, implemented as a new plugin (option 3). It borrows proven *patterns*, not code, from Watch Order and Franchise Explorer.

## 2. Components

```
┌──────────────────────── Jellyfin Server 12.4 (unmodified) ─────────────────────────┐
│  Library (Series/Season/Episode/Movie) ── user data, Next Up, playback (native)    │
│        ▲ InternalItemsQuery (paged, AncestorIds, date range)   ▲ ICollectionManager│
│ ┌──────┴────────────────── Franchise Organizer plugin ─────────┴──────────────────┐│
│ │ FranchiseStore      versioned JSON (one file per franchise), atomic writes,     ││
│ │                     rolling backups, schema migration                           ││
│ │ ReferenceResolver   durable ref → current item ID (ID, then provider IDs,       ││
│ │                     then path)                                                  ││
│ │ Reconciler          post-scan task + ItemAdded/Removed events → re-resolve refs,││
│ │                     re-sync the BoxSet, report missing items                    ││
│ │ ViewEngine          node tree + rules → paged item lists (SQL-side)             ││
│ │ CollectionProjector one BoxSet per franchise; top-level members only;           ││
│ │                     diff-sync                                                   ││
│ │ REST API            /FranchiseOrganizer/...  (CRUD, browse, next-item, health)  ││
│ │ WebClient           registers index.html <script> via File Transformation       ││
│ │                     (optional) + serves the client bundle                       ││
│ └─────────────────────────────────────────────────────────────────────────────────┘│
└────────────────────────────────────────────────────────────────────────────────────┘
   Web client: #/franchise?id=… plugin-owned route → links to native #/details?id=…
   Other clients: see the native BoxSet (and optionally collapsed libraries, C4)
```

## 3. Data model (draft, v1)

- **Franchise**: id, name, artwork overrides, `collectionId` (the projected BoxSet), `schemaVersion`, and a list of **views**, each representing a viewing order such as "Story", "Broadcast" or "Chronological".
- **Revision**: each franchise document carries a `revision` used as its ETag (D-014).
- **View** is a tree of **Nodes**. Nodes are plugin-model only and have no BoxSet. A node is one of the following:
  - **Group** (a virtual season, category, arc or era), carrying a display name, artwork and sort key.
  - **Source rule**, which resolves lazily and with paging, and never materialises:
    - `series(ref)`, optionally limited by season and episode range,
    - `items(refs[])`,
    - `dateWindow(sourceRefs[], from, to)` for WWE,
    - `specials(series ref)`.
  - **Placement override**, for example "insert ref X after ref Y". Overrides hold only the exceptions, such as Pokémon movies.
- **Durable reference (`Ref`)**: `{ kind, lastItemId, path, providerIds, seriesProviderIds, season, episode, title, year }`. The resolver tries the ID first, then provider IDs, then the path. A cached ID is verified against type and identity before use (D-010), an ambiguous provider-ID match is never selected automatically (D-011), and a match at a different path is only offered for approval (D-028). These steps rely on I1–I5.
- **No custom `BaseItem` types** (I7), **no channels** (§3 of FEASIBILITY), **no direct database access**.

### Grouped and flattened presentation

- A view has a default `presentation`: **grouped** (series, then seasons) or **flat** (seasons from all sources side by side).
- The unit of a flat view is a **section**. A series node yields one section per season, discovered at run time. A future movie, specials or category node yields one section itself. All sections share one ordering space, so they can be interleaved.
- A season node may be limited to a range of episodes (`firstEpisode`, `lastEpisode`; schema 4, D-052). Several season nodes of one season split it into sections that can be placed apart.
- A section has a stable key, `(nodeId, seasonNumber)`, with a null season number meaning "the node itself". It does not use season item IDs, which change on rename (I3).
- **Section overrides** hold the virtual name, virtual number, position and hidden flag. They are stored only as exceptions and never written to Jellyfin metadata. A season with no number cannot be overridden.
- Schema v1 stores these fields and preserves them across edits. Applying them is Phase 4 (API) and Phase 6 (UI). The ordering rule for `position` is defined in Phase 4.

### API (Phase 2)

| Route under `/FranchiseOrganizer` | Access |
|---|---|
| `GET Health` | any authenticated user |
| `GET Franchises`, `Franchises/{id}`, `…/Sources`, `…/Sources/{sourceId}/Seasons`, `…/Seasons/{seasonId}/Episodes` | a signed-in user, filtered to what they can see (API keys get 403) |
| `GET/POST Admin/Franchises`, `GET/PUT/DELETE Admin/Franchises/{id}`, `POST …/{id}/Sync` | elevation; `PUT` and `DELETE` need `If-Match` |

| `GET/POST Admin/Reconciliation`, `GET Admin/Export`, `POST Admin/Import`, `POST Admin/Cleanup`, `POST Admin/Resume` | elevation |

An admin page in the dashboard uses the Admin routes.

### Organization API (Phase 4)

Browse (any signed-in user, filtered to what they can see), under `/FranchiseOrganizer/Franchises/{id}/Views`:

| Route | Purpose |
|---|---|
| `GET Views` | the franchise's views |
| `GET {viewId}/Sections?presentation=flat\|grouped&startIndex&limit` | ordered entries; flat lists every season of every series directly |
| `GET {viewId}/Sections/{nodeId}/Items?season=&startIndex&limit` | episodes of a season, the seasons of a series, an item, or a group's items |

Manage (administrators, `If-Match` required), under `/FranchiseOrganizer/Admin/Franchises/{id}/Views`: `POST` (create or copy a view), `PUT {viewId}`, `DELETE {viewId}`, `POST {viewId}/Nodes` (add series, season, item or group), `DELETE {viewId}/Nodes/{nodeId}`, `POST {viewId}/Nodes/{nodeId}/Move`, `PUT {viewId}/Overrides`. `PUT Admin/Franchises/{id}` now also accepts movie and episode sources. Entries reference Jellyfin items; names, numbers and artwork come from Jellyfin. Model and rules: D-032.

Example, the Dragon Ball franchise in a flat view: Kai S1-S2, *Super S1 (named "Resurrection of F", position 0.0025)*, Kai S3-S6 (S7 hidden), the movie entry, Super S2-S5, an "Extras" group (a special and an OVA), and one season of another series.

### Timelines (Phase 5)

Under `/FranchiseOrganizer/Franchises/{id}/Views/{viewId}` (any signed-in user, filtered to what they can see):

| Route | Purpose |
|---|---|
| `GET Timeline?order=manual\|chronological&startIndex&limit` | one paged stream of playable items with index, date, date source and the user's watch state |
| `GET Timeline/Next?order=` | first unplayed entry in that order, with its index and the `Revision` it belongs to (204 if all played) |

Paging contract (D-034): Sections and Timeline responses carry `Revision`. Send it back as `ifRevision` on the following pages; a franchise edit, a library change or a change of the user's access answers **412**, and the client restarts from page 0. Entries the user cannot see are left out of pages and Next. Season numbers up to 9999 are accepted; unnumbered seasons (negative keys) cannot be referenced by new season nodes, anchors or overrides. An anchor needs series, season and episode.

Admin additions under `/FranchiseOrganizer/Admin/Franchises/{id}/Views`: `PUT {viewId}` and `POST` accept `Ordering`; `PUT {viewId}/Nodes/{nodeId}/Anchor` and `DELETE` (anchor an item between episodes by season and episode number); `PUT {viewId}/EntryOverrides` (a sort date, or hide one entry); `POST {viewId}/Nodes` accepts `AnchorSeriesItemId`, `AnchorSeason`, `AnchorEpisode`, `AnchorPlacement`. Ordering rules and the downgrade limits: D-033.

### Reconciliation (Phase 3)

```
scheduled task (start, daily) ─┐
library post-scan task ────────┤
series/movie/collection events ┼─► Reconciler ─► CollectionProjector ─► BoxSet
verification after a write ────┤   (single flight)   (one at a time; only owned BoxSets)
admin request ─────────────────┘        └─► status.json (diagnostics only)
```

Projection statuses: InSync, Partial, Conflict, Failed, Suspended, and LibraryScanRequired (the BoxSet is correct but no library exposes it, D-031).

Rules are in D-022, D-025, D-026 and D-031. Files under `PluginConfigurationsPath/FranchiseOrganizer/`: `franchises/`, `backups/`, `quarantine/`, `deleted/`, `status.json`, `projection-suspended`.

Source and list routes take `startIndex` and `limit` (1–200). Seasons and episodes are queried live.

## 4. Why this shape

| Requirement | How it is met | Evidence |
|---|---|---|
| Native entry point and posters | A BoxSet per franchise, with artwork set through supported image APIs on the BoxSet only | C1, C2 |
| Hide originals without deleting them | The optional server setting `EnableGroupingShowsIntoCollections`/`Movies` (global, user decision) | C4 |
| Virtual seasons, categories, timelines and mixed media | The ViewEngine plus an injected web browser. This works in the web client only. | W1, W2 |
| Watched state and resume | Original item IDs, with no synchronisation | P1, I4 |
| Survives rescans and renames | Durable refs plus a Reconciler that re-adds BoxSet links lost through I5. Renames to a new path need approval (D-028) | I2–I5 |
| WWE scale | Rule-based nodes resolved by paged SQL queries, plus a BoxSet holding only top-level members | §8 |
| Safe removal | The plugin's own JSON and BoxSets are the only artefacts. BoxSets are optionally removed by an explicit "uninstall cleanup" action. Without File Transformation the web client is stock. | C2, W1 |
| Next Up per franchise | Computed by the plugin as the first unplayed item in view order | P3 |

## 5. Alternatives evaluated

Scores run from 1 (poor) to 5 (good).

| Approach | Complexity | Native UI | Metadata reuse | Watched state | Mixed media | Rescan resilience | Upgrade risk | Library risk | Maintenance | Personal fit | Verdict |
|---|---|---|---|---|---|---|---|---|---|---|---|
| **A. Recommended: new plugin, BoxSet entry plus injected browser** | 3 | 3 (BoxSet native; browser web-only) | 5 | 5 | 5 | 4 (with reconciler) | 3 (web injection) | 5 | 3 | **5** | **Recommend** |
| B. Extend Watch Order (GPL-3) | 3 | 3 | 5 | 5 | 5 | 4 | 3 | 5 | 2 | 3 | Its core is a flat linear order. Hierarchy, categories and paging would mean rewriting most of it, then maintaining a fork of a one-commit upstream. |
| C. Extend Franchise Explorer | 2 | 3 | 5 | 5 | 5 | 4 | 2 | 4 | 1 | 2 | It is conceptually closest, but the licence is a draft, the project calls itself unfinished, and it has about 20k lines of UI. All state lives in the config XML with no paging, and it depends on JavaScript Injector (W3). |
| D. Extend Franchise Collections | — | 4 | 5 | 5 | 3 | 3 | 4 | 5 | 3 | 2 | **No licence, so it cannot be used.** It also materialises playlists and makes an external MCU call. |
| E. Collections and playlists only (no code) | 5 | 4 | 5 | 5 | 3 | 1 (I5 silently drops entries) | 5 | 5 | 4 | 2 | Gives no virtual seasons or categories, and the WWE playlists would be too large (§8). It is a useful **stopgap**. |
| F. Channel-based virtual library | 3 | 3 | 2 | **1** | 4 | 3 | 4 | 4 | 3 | 1 | Duplicate playable items with separate watched state. **Rejected.** |
| G. Resolver-based virtual library or custom item types | 2 | 5 | 3 | **1** | 4 | 2 | 2 | **2** | 2 | 1 | New IDs mean duplicates, and orphaned rows remain on removal (I7). **Rejected.** |
| H. Modify Jellyfin Web or Server | 1 | 5 | 5 | 5 | 5 | 5 | **1** | 3 | **1** | 1 | Requires approval, and every upgrade breaks it. **Not recommended.** |

## 6. Known limitations of the recommendation

- Virtual seasons, categories and timelines appear **only in the web client** and in apps that wrap it, such as Jellyfin Media Player and some Android builds. Native TV and mobile apps see the BoxSet and its top-level members.
- The grouping setting is **all-or-nothing per server and per type**.
- Web injection must be retested after every jellyfin-web upgrade. The design keeps the dependency to one `<script>` tag and one plugin-owned route, so failures degrade to "no franchise page" and never break the stock UI.
- When File Transformation is absent, a standalone page served by the plugin controller is the fallback. It is reachable by URL and uses the same API.

## 7. Technology choices (deferred items stay deferred)

- **C#, net10.0, `Jellyfin.Controller`/`Jellyfin.Model` 12.4.0, targetAbi `12.4.0.0`.** No other NuGet packages at first. File Transformation is called by reflection, so it is not a compile-time dependency.
- **Persistence:** JSON through `System.Text.Json` in `PluginConfigurationsPath/FranchiseOrganizer/`, written atomically (temp file then rename). Only franchise definitions and overrides are stored, never resolved episode lists. **SQLite is not needed**, and this will be revisited only if override counts reach the tens of thousands.
- **Frontend:** plain ES modules, served as an embedded resource, with no build framework at first. This will be revisited in Phase 6.
- **Tests:** xUnit for resolver, rules and migration logic, plus the Docker harness in `research/phase0/` for integration.

## 8. Mandatory safeguards (GATE 0)

| Safeguard | Component | Decision | Tests |
|---|---|---|---|
| Verify cached item IDs against identity and type | ReferenceResolver | D-010 | SG-1 |
| Never auto-select an ambiguous provider-ID match | ReferenceResolver | D-011 | SG-2 |
| Authentication, authorization and per-user library access | REST API, ViewEngine | D-012 | SG-3 |
| Touch only plugin-owned BoxSets | CollectionProjector | D-013 | SG-4 |
| Reject stale concurrent edits | FranchiseStore, REST API | D-014 | SG-5, R-5 |
| Stock web client survives File Transformation failure | WebClient | D-015 | SG-6 |
| Rename recovery tested before routine production use | Reconciler | D-016 | SG-7, R-1…R-6 |
| No silent substitution of another copy | ReferenceResolver | D-028 | SG-9 |
| One BoxSet per franchise | CollectionProjector | D-017 | SG-8 |
