# Decision Records

Format: ID · status · decision · rationale (evidence IDs from `FEASIBILITY.md`). Statuses: PROPOSED, ACCEPTED, REJECTED, SUPERSEDED.

## D-001 · PROPOSED · Build a new plugin; do not fork an existing one
- Watch Order's core is a flat linear order (§7). An organiser needs a hierarchical, paged model, which would mean rewriting most of it.
- Franchise Collections has **no licence** and makes external calls.
- Franchise Explorer has a draft noncommercial licence and is self-described as unfinished. It also has about 20k lines of UI, stores all state in the config XML, and depends on JavaScript Injector, which writes to `index.html` on disk (W3).
- Their *patterns* are reused as ideas: provider-ID references, File Transformation script injection, a node tree with a BoxSet per node, and diff-sync.

## D-002 · PROPOSED · Native BoxSet as the franchise entry point; the plugin model is the source of truth
- BoxSets mix series, movies and episodes, live in program data, and appear in every client (C1, C2).
- BoxSet links are silently dropped when items are renamed or removed (I5), so the plugin keeps durable references and re-projects.
- **Only top-level members go into the BoxSet**, because large BoxSets cost hundreds of milliseconds per request (§8, C3).

## D-003 · PROPOSED · Durable references (ID, then provider IDs, then path) plus a Reconciler
- IDs are stable across rescans and restarts but change when a file is renamed or moved (I1–I3).
- Watched state already follows provider keys (I4), so resolving through provider IDs matches Jellyfin's own notion of "same item".

## D-004 · PROPOSED · Rule-based, lazily resolved, paged view nodes
- Paged SQL queries with date and ancestor filters take 10–30 ms at 3k items. Materialised BoxSets and playlists take 150–300 ms and grow without bound (§8).
- Overrides store only exceptions.

## D-005 · PROPOSED · Web UI injected through File Transformation, with a standalone-page fallback
- Plugin `IHasWebPages` pages are admin-dashboard only (§3). File Transformation is in-memory and non-destructive (W1).
- The UI uses a plugin-owned hash route and links to native details pages, which minimises fragile DOM hooks (W5).
- **JavaScript Injector is forbidden** (W3).

## D-006 · PROPOSED · Hiding originals uses only the native grouping setting, as an explicit user choice
- `EnableGroupingShowsIntoCollections`/`Movies` is the only supported non-destructive mechanism (C4). It is global.
- The plugin never changes this server setting automatically. It only documents the setting and reports its state.

## D-007 · ACCEPTED (by brief) · Rejected approaches
- Channels (F) and resolver-based or custom-type virtual libraries (G) are rejected: they create duplicate playable items with separate watched state and leave orphaned rows (§3, I7).
- No direct database access.
- No modification of Jellyfin Server or Web (H).

## D-008 · PROPOSED · Persistence in JSON files, not plugin XML configuration or SQLite
- One file per franchise, with `schemaVersion`, atomic writes, rolling backups, and export/import for backup and restore.
- Franchise Explorer's single growing XML configuration is the anti-pattern.

## D-009 · PROPOSED · Proof-of-concept test pair: *Dragon Ball Z Kai* + *Dragon Ball Super*
- Original *Dragon Ball* and *Dragon Ball Z* are not in the library (§1).
- The pair has clean NFOs with TMDB and TVDB IDs, multiple seasons and specials posters.
- The PoC is first run against **copies of the metadata only** in the Docker test instance, using synthetic media with the same folder and NFO layout. Production comes later, with permission.
