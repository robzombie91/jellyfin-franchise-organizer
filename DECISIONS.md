# Decision Records

Format: ID · status · decision · rationale (evidence IDs from `FEASIBILITY.md`). Statuses: PROPOSED, ACCEPTED, REJECTED, SUPERSEDED.

**GATE 0 (2026-11-30):** the user accepted D-001…D-009 and required the safeguards recorded in D-010…D-017.

## D-001 · ACCEPTED · Build a new plugin; do not fork an existing one
- Watch Order's core is a flat linear order (§7). An organiser needs a hierarchical, paged model, which would mean rewriting most of it.
- Franchise Collections has **no licence** and makes external calls.
- Franchise Explorer has a draft noncommercial licence and is self-described as unfinished. It also has about 20k lines of UI, stores all state in the config XML, and depends on JavaScript Injector, which writes to `index.html` on disk (W3).
- Their *patterns* are reused as ideas: provider-ID references, File Transformation script injection, a node tree, and diff-sync. Franchise Explorer's BoxSet per node is **not** adopted (D-017).

## D-002 · ACCEPTED · Native BoxSet as the franchise entry point; the plugin model is the source of truth
- BoxSets mix series, movies and episodes, live in program data, and appear in every client (C1, C2).
- BoxSet links are silently dropped when items are renamed or removed (I5), so the plugin keeps durable references and re-projects.
- **Only top-level members go into the BoxSet**, because large BoxSets cost hundreds of milliseconds per request (§8, C3).

## D-003 · ACCEPTED · Durable references (ID, then provider IDs, then path) plus a Reconciler
- IDs are stable across rescans and restarts but change when a file is renamed or moved (I1–I3).
- Watched state already follows provider keys (I4), so resolving through provider IDs matches Jellyfin's own notion of "same item".

## D-004 · ACCEPTED · Rule-based, lazily resolved, paged view nodes
- Paged SQL queries with date and ancestor filters take 10–30 ms at 3k items. Materialised BoxSets and playlists take 150–300 ms and grow without bound (§8).
- Overrides store only exceptions.

## D-005 · ACCEPTED · Web UI injected through File Transformation, with a standalone-page fallback
- Plugin `IHasWebPages` pages are admin-dashboard only (§3). File Transformation is in-memory and non-destructive (W1).
- The UI uses a plugin-owned hash route and links to native details pages, which minimises fragile DOM hooks (W5).
- **JavaScript Injector is forbidden** (W3).

## D-006 · ACCEPTED · Hiding originals uses only the native grouping setting, as an explicit user choice
- `EnableGroupingShowsIntoCollections`/`Movies` is the only supported non-destructive mechanism (C4). It is global.
- The plugin never changes this server setting automatically. It only documents the setting and reports its state.
- GATE 0: **do not enable global collection grouping on the production server.**

## D-007 · ACCEPTED (by brief) · Rejected approaches
- Channels (F) and resolver-based or custom-type virtual libraries (G) are rejected: they create duplicate playable items with separate watched state and leave orphaned rows (§3, I7).
- No direct database access.
- No modification of Jellyfin Server or Web (H).

## D-008 · ACCEPTED · Persistence in JSON files, not plugin XML configuration or SQLite
- One file per franchise, with `schemaVersion`, atomic writes, rolling backups, and export/import for backup and restore.
- Franchise Explorer's single growing XML configuration is the anti-pattern.

## D-009 · ACCEPTED · Proof-of-concept test pair: *Dragon Ball Z Kai* + *Dragon Ball Super*
- Original *Dragon Ball* and *Dragon Ball Z* are not in the library (§1).
- The pair has clean NFOs with TMDB and TVDB IDs, multiple seasons and specials posters.
- The PoC is first run against **copies of the metadata only** in the Docker test instance, using synthetic media with the same folder and NFO layout. Production comes later, with permission.

## D-010 · ACCEPTED · Verify cached item IDs before use (amends D-003)
- A cached `lastItemId` is a hint, not proof. It is accepted only if the item exists **and** its type equals the reference's `kind` **and** its identity matches the reference: provider IDs; for episodes, series provider IDs plus season and episode number; or, where no provider ID is stored, the exact path.
- On any mismatch the cached ID is discarded and resolution continues down the ladder. A reference that cannot be verified is unresolved, never "probably right".
- Reason: an ID is only a hash of type and path (I1), so different content at the same path keeps the same ID.

## D-011 · ACCEPTED · Never auto-select an ambiguous provider-ID match (amends D-003)
- If a provider-ID lookup returns more than one candidate of the expected type, the reference is marked **Ambiguous** and resolution stops. No ordering, "first result", title similarity or recency tie-break is applied.
- Candidates are reported for an explicit administrator choice. Until then the entry is treated like missing media: hidden from views, kept in JSON.
- Conflicting provider IDs (two IDs on one reference pointing to different items) are also Ambiguous.

## D-012 · ACCEPTED · Every endpoint respects Jellyfin authentication, authorization and library access
- Every API controller carries `[Authorize]`. Mutating and administrative endpoints require the elevation policy.
- Read endpoints resolve and query **as the calling user**, so library access and parental restrictions apply. Inaccessible items are not exposed through titles, IDs, counts, images or "missing" reports. A franchise with no visible member is not listed for that user.
- The user identity comes from the authenticated request, never from a client-supplied parameter alone.
- Open for Phase 6: a `<script>` tag cannot send an auth header, so the static client bundle needs an anonymous route. Such a route must contain no library or franchise data, and needs approval when it is introduced.

## D-013 · ACCEPTED · Modify or remove only BoxSets the plugin owns (amends D-002)
- Ownership requires **both** the `collectionId` recorded in the franchise JSON **and** a matching plugin marker on the BoxSet (a `FranchiseOrganizer` provider-ID entry holding the franchise ID).
- If either is missing or disagrees, the plugin does not modify or delete that BoxSet. It reports the conflict.
- A BoxSet is never adopted by name. Uninstall cleanup applies the same test.
- [RUN] The marker survives a library scan, a replace-all metadata refresh, a restart, and plugin removal and reinstall (C11). The plugin registers it as a BoxSet external ID so that Jellyfin reads it back from `collection.xml`.

## D-014 · ACCEPTED · Reject stale concurrent edits (amends D-008)
- Each franchise document has a monotonically increasing `revision`, exposed as an `ETag`.
- Update and delete require `If-Match`. A missing header returns 428 and a stale one returns 412. Nothing is merged and nothing is overwritten.
- Compare-and-write happens under a per-franchise lock around the atomic file replacement. The Reconciler uses the same path.

## D-015 · ACCEPTED · File Transformation failure must leave the stock web client working (amends D-005)
- File Transformation is optional: no compile-time reference, registration wrapped in error handling, and the server API works without it.
- The transformation callback must never throw and must return the **input unchanged** on any error. It must never return an empty or partial document: [SRC] File Transformation writes any non-null string it receives, including an empty one (`TransformationHelper.ApplyTransformation`).
- The callback is idempotent and only inserts one deferred `<script>` tag.

## D-016 · ACCEPTED · Reconciliation and rename recovery gate routine production use
- GATE 2 permits only a limited, supervised production validation.
- Routine production use is not recommended until R-1…R-6 and the Phase 3 safeguard tests pass.

## D-017 · ACCEPTED · One BoxSet per franchise (clarifies D-002)
- Each franchise projects to exactly **one** BoxSet holding its top-level members.
- Views, groups, virtual seasons, categories, arcs and other nodes exist only in the plugin model. They never create BoxSets.

## D-018 · ACCEPTED · Build with the .NET 10 SDK Docker image
- Chosen at GATE 0 over a host SDK install. The image is pinned by digest in `build.sh`, and NuGet versions are locked by `packages.lock.json`.
- File Transformation is approved for the **isolated test instance only**.

## D-019 · ACCEPTED · Media directories are read-only inputs
- After Phase 1 the user permitted reading media directories and NFO files for inspection and synthetic fixtures. All writes there remain prohibited (full rules in `CLAUDE.md`).

## D-020 · ACCEPTED · Flat presentation uses stable season sections (supports the added requirement)
- Section key `(nodeId, seasonNumber)` with sparse overrides, stored in the view (ARCHITECTURE §3). Season item IDs and series-folder structure are not part of the key.

## D-021 · ACCEPTED · Collection folders are unique per franchise
- The BoxSet is created as `<name> [fo-<franchiseId>]` and renamed afterwards, because creating by plain name would reuse an existing collection's folder and ID (C9).
- Creation is refused if the folder is occupied, or if any BoxSet already carries the marker. Deletion additionally requires the BoxSet to sit directly in the server's collections folder (C10).

## D-022 · ACCEPTED · Conservative projection
- While any source is unresolved, sync adds members and removes none.
- When all sources resolve, the owned BoxSet is made to match the model, so members added to it by hand are removed.
- Writes are read back and retried once. Deleting a franchise keeps its BoxSet unless `deleteCollection=true`.

- **Approved clarification:** plugin-owned collections are managed projections of the franchise configuration. Manual changes to their membership are not authoritative.

## D-023 · ACCEPTED · Resolver and store details
- A reference with provider IDs needs at least one shared ID and no disagreement. A series re-identified with entirely new IDs becomes Missing until an administrator re-points it.
- Episode references are not resolved yet (they report Missing). Resolution never rewrites stored references.
- The ETag is the revision plus a content hash. The last 10 revisions are backed up. A file with a newer `schemaVersion` is left untouched. Unknown properties count as corruption, so they are never silently dropped.

## D-024 · ACCEPTED · GATE 2 deferred (amends D-016)
- No production installation until Phase 3 is complete **and** a targeted Opus review of the data-integrity code (`REVIEW_OPUS.md`) is done. Then the user is asked.

## D-025 · ACCEPTED · Reconciliation
- Triggers: server start and daily (a dashboard scheduled task), library scan completion, a delayed run after series, movies or collections are added or removed (deferred while a scan runs), a delayed verification after any collection write or failure (at most three without a quiet run), and on request.
- Runs never overlap; requests made during a run share the next one. Reconciliation writes no franchise configuration except the projected collection ID, and never rewrites references (D-023).
- Unresolved sources are classed as Missing, LocationUnavailable or Ambiguous. References are never deleted automatically.

## D-026 · ACCEPTED · Record the collection ID before creating (refines D-021)
- The BoxSet ID follows from its path, so it is saved first. An interruption then cannot leave an unrecorded plugin collection. Ownership still requires the marker (D-013).

## D-027 · ACCEPTED · Backup and cleanup
- Import restores only franchises that are absent or damaged beyond recovery; it never overwrites a readable one. The whole file is validated before any write.
- Uninstall cleanup deletes owned collections, keeps definitions, and suspends projection until an administrator resumes it.
- Uninstalling through Jellyfin triggers no automatic deletion.

## D-028 · ACCEPTED · A different location is a replacement candidate, never an automatic substitute (amends D-003, D-010, D-011)
- **User direction:** a separately existing copy must not silently replace the selected series because it shares provider IDs. Where continuity cannot be established confidently, keep the original reference and require explicit approval. Keep automatic recovery when the original returns.
- **Remediation (review M-1, L-5):** the cached item is accepted only if it also has the stored path. Exactly one verified provider-ID match at the stored path is used even if copies exist elsewhere; two items there, or a contradicting one, are Ambiguous.
- **Rule:** provider IDs identify the work, not the copy. A provider-ID match is used automatically only at the **stored path** (the verified cached ID, or a new ID at the same path). A single match anywhere else, including a missing stored path, is a **replacement candidate**. Several or contradicting matches remain Ambiguous. Paths compare exactly.
- **Effect:** while unapproved, the source is hidden from browsing, nothing is removed from or added to the collection for it, and the reference is unchanged. If the original returns to its path it resolves again with no action.
- **Approval:** `PUT Admin/Franchises/{id}` with `If-Match`, giving the source's `sourceId` and the candidate's `itemId`. Approval replaces the reference, so a later return of the old original does not switch back.
- **Cost:** renaming or relocating a series folder, remapping a media mount, or importing onto a server with different paths now needs approval for each affected source.
- Automatic recovery of renames is **not** attempted: no reliable evidence of continuity is available without a design change (open question in `REVIEW_OPUS.md`).

## D-029 · ACCEPTED (remediation of review M-2) · Bounded storage checks
- The only plugin code that reads media storage is the "is this library location readable" diagnostic. It runs after the collection lock is released.
- Each check runs on its own thread, is waited for at most 5 seconds, and then counts as `LocationUnavailable`. At most one check per location and four in total can be outstanding; a check already overdue is not waited for again.
- A stuck thread cannot be cancelled. It ends when the filesystem call returns or the server stops.
- This bounds the plugin only. Jellyfin's own scans and requests may still block on the same mount.

## D-030 · ACCEPTED · CLOSED (2026-12-16) · Deferred review findings
- **R-4** (L-2: newer-schema franchises should return 404 on browse routes; repair-on-read) is deferred, not required before supervised testing.
- **R-5** (M-3, M-5, L-3, L-4) is deferred to Phase 4 or later.
- Owners and phases are listed in `ROADMAP.md`.
- **Closed 2026-12-16.**
  - R-4: done. Browse routes answer 404 for a franchise with a newer schema (`FranchisesController`).
  - R-5: M-3 is fixed. A sync re-reads the franchise after its writes and syncs once more if something else changed it. L-4 is fixed: a failed backup is listed in the reconciliation status and on the admin page until the next good backup. M-5 is mitigated by delayed and scheduled verification (`LostWriteIsRepairedByTheScheduledVerification`), and nothing further is planned. L-3 (no resolution cache for the browse list) is kept as the performance item under D-037 and is not needed at current library sizes.

## D-031 · ACCEPTED · An unexposed collection is reported, not repaired (finding N-1, option A)
- A BoxSet that no library would list gives the status **LibraryScanRequired** instead of InSync or Partial. Conflict, Failed and Suspended take precedence.
- The test mirrors Jellyfin's listing rule: some library from `GetCollectionFolders(boxSet)` must have the BoxSet's top folder in `PhysicalFolderIds`. Path containment alone missed a variant (C15).
- Membership is still maintained as usual. For this condition itself the plugin writes nothing: it does not recreate or delete the collection, start a scan, or call Jellyfin initialisation methods.
- The dashboard page shows instructions to run "Scan All Libraries". The status clears at the next reconciliation after a scan, which the post-scan task runs automatically.

## D-032 · ACCEPTED (shipped by the first tagged release, 0.3.2.2-beta.1; closed 2026-12-16) · Phase 4 · Entries, groups and schema version 2
- A view is a tree of nodes: `series` (all seasons of a series, discovered at run time), `season` (one season of a series), `item` (one movie or episode, with a label: Movie, Special, Ova, Short, Featurette, Other), and `group` (a named container of items, one level deep: category, arc, era or virtual season). Nodes reference franchise sources; items and series are never copied.
- Sources may now be series, movies or episodes. Episode references resolve by the same rules as series (D-010, D-011, D-028); matching uses the episode's own provider IDs or its path.
- Schema version 2 adds the new node types. Version 1 files load unchanged and are never rewritten by reading; their backups stay version 1. A build older than this one treats version 2 as newer and leaves it untouched (D-014 gate), so rolling back to 0.1.0.0 is safe. *Amended by D-034: a file is written with the lowest version its content needs; an edit migrates it only if the edit uses a newer feature.*
- The collection still holds one BoxSet per franchise (D-017) with series and movie sources only (D-002). Episode sources, such as specials, are listed by the franchise view, not the collection.
- Order is the node order, plus `Position` overrides: a node's index (the default position of all its seasons), or an explicit position. *Amended by D-034: the season number is no longer divided by 1000 into the position; seasons of one node tie on position and are ordered by season number.*
- Flat presentation lists every season of every series node directly; grouped lists the series. Names, numbers and artwork come from Jellyfin; overrides add a virtual name, number, position or hidden flag.
- Limits: 500 nodes per view, 20 views, 100 sources.

## D-033 · ACCEPTED (shipped by 0.3.2.2-beta.1; closed 2026-12-16) · Phase 5 · Ordering and chronological timelines
- **Two orderings per view** (`Manual`, `Chronological`, the view's default; a request may choose). Each view orders independently. The timeline is one stream of playable items: episodes of series and season nodes, standalone items, and a group's items. An item reachable twice appears once, at its first place.
- **Manual order** = sections in view order (the Phase 4 flat sections, with position overrides), each expanded to its entries: episodes by number, a group's items in order.
- **Anchors** place an item between individual episodes. An item node may carry `(series source, season, episode, after|before)`. By number, not identity, so it holds when episodes are renamed, added or missing: after the last episode numbered up to the anchor (or before the first numbered from it). The item joins the section of the first node that shows that series and season; if the view does not show it, the item keeps its own place. Anchored items follow their section's hidden state.
- **Chronological order** sorts by date, then breaks ties by the manual structure. The date is, in turn: the entry's date override, Jellyfin's premiere date, or the date inherited from the entry before it in the same series (the first dated entry, for leading undated ones). An anchored item without a date inherits like an episode. **Missing dates:** standalone items and series with no date at all sort after every dated entry, by node order, season, episode.
- **Total order, always:** the comparison ends with node order, season, episode, own position and finally the item ID, so identical dates, equal positions and any library return order give one result. **Identical dates:** earlier node first, then season, episode. **Conflicting positions:** equal positions order by node, then season. Positions are compared as decimals, so `0.1 + 0.2` ties with `0.3`; at most 1,000,000 in size. *Amended by D-034: seasons are compared as numbers, not folded into the position.* Section positions apply to the manual order only.
- **Entry overrides** hold a date or a hidden flag for one entry; keyed by node, season and episode number (episodes) or node (items); never written to Jellyfin.
- **Seasons:** every season is listed (pages are read until the total is reached). Unnumbered seasons are keyed -1, -2, ... in Jellyfin's order, after the numbered ones.
- **Efficiency:** a light per-series episode index (ID, season, episode, date) is cached per user and invalidated when episodes, seasons or series change (10 minute limit); only the requested page is turned into Jellyfin items. Seasons without anchored items keep Jellyfin's own SQL paging.
- **Schema 3** adds the view ordering, anchors and entry overrides. Files of version 1 and 2 still load and are never rewritten by reading. *Amended by D-034: they are migrated only by an edit that needs schema 3, not by any edit.*
- **Rolling back to the 0.1.0.0 plugin (schema 1 only):** it treats version 2 and 3 files as newer and leaves them untouched. For those franchises it cannot browse (409), edit or delete them; the reconciler reports them as unreadable; their collections stay as last written and are not updated, and its cleanup reports them as failed and does not remove their collections. Nothing is lost. Reinstalling a newer build resumes them. A franchise edited by a newer build that uses a newer feature cannot be read by the old one even if it was created by it; its version 1 backup stays in `backups/` and can be restored by hand, losing later edits. Before a downgrade, run cleanup in the newer build, export, or restore the pre-upgrade backup. *Corrected by D-034: files that use only series nodes stay schema 1 and remain readable by 0.1.0.0, whatever the newer build did to them (reconciliation, restore, rename). Importing an export keeps each file's own lowest schema, so restoring a version 1 export through import now works.*

## D-034 · ACCEPTED (shipped by 0.3.2.2-beta.1; closed 2026-12-16) · Phase 4–5 remediation · Ordering, hosts, schema and paging corrections
Answers the Phase 4–5 targeted review (`CODE_REVIEW.md`, findings `P5-*`). Where it differs from D-032 and D-033, this decision wins.
- **Ordering (P5-H-1).** Season keys are never folded into a decimal. Entries compare as a tuple: position (a node's index, or an explicit override), node index, season order, place among the episodes, Jellyfin's own order within the node, item ID. Season order: numbered seasons by number, then unnumbered ones in Jellyfin's order. Any season number up to **9999** is accepted (years). *Consequence:* the seasons of one node share its index as their default position; an explicit position now moves a season relative to other nodes, and to sibling seasons only if those have positions too.
- **Multi-episode files (P5-M-1).** An episode carries its last number (`IndexNumberEnd`). An anchor "before N" goes before the file whose range covers N, "after N" after it; if no file covers N, by number. An entry override addresses a file by any number in its range. If several overrides address one file, the one on the file's first number wins, else the lowest number; it applies whole (a date and a hidden flag are not merged).
- **One visibility rule (P5-M-2).** A section hidden with no season hides every season of that node. One helper (`ViewContext.IsHidden`) serves flat sections, grouped sections, section item lists, group children and the timeline.
- **Hosts by real state (P5-M-3).** An anchored item joins the first node, in view order, that shows the anchor's series (by resolved item) and season, is visible to the requesting user, whose season exists in their library, and whose section is not hidden. With no such node the item keeps its own place (own section, own timeline position). Sections, section item lists and the timeline use the same `ViewContext.Host`.
- **Schema (P5-M-4).** A file is written with the lowest schema its content needs: 1 = series nodes only; 2 = season, item or group nodes or episode sources; 3 = anchors, entry overrides or a chronological default ordering. Below 3, the members `ordering` and `entryOverrides` are left out of the file, because 0.1.0.0 rejects unknown members. Recording a collection ID (reconciliation) and import never raise the version; only an edit that uses a newer feature does, and removing the feature lowers it again. [RUN] a series-only franchise stayed schema 1 through collection deletion, recreation and a rename.
- **Unnumbered seasons (P5-M-5).** Their keys (-1, -2, …) follow Jellyfin's order, so they are not stable. New season nodes, section overrides, anchors and entry overrides that name an unnumbered season are refused with a reason. Existing ones keep loading and can be removed or replaced by a numbered one. *Not chosen:* storing a season identity (provider IDs or path); a later phase can add it.
- **Stale pages (P5-M-6).** Sections and Timeline responses carry `Revision` = franchise document revision plus the library-index state (item changes, and the requesting user's access). A request may send `ifRevision`; if the current revision differs the answer is **412**, and the client starts again from the first page. A client pages a browse like this: read page 0 without `ifRevision`, keep `Revision`, send it on every later page, restart on 412. `Timeline/Next` returns the same `Revision` on its entry so a client can compare its `Index` with a page. Without `ifRevision` nothing changes for existing clients. The revision also changes during scans and when the reconciler records a collection ID: it is conservative on purpose.
- **Access (P5-L-1, P5-L-2).** A timeline entry whose item the user cannot see is left out with all its metadata, from pages and from Next (`Index` stays the place in the whole timeline; `TotalRecordCount` is the count before this filter). The per-user episode index is checked against a fingerprint of the account's access settings (enabled folders, blocked and allowed tags, parental rating, unrated blocks, disabled flag) on every use, and `IUserManager.OnUserUpdated` also drops it. `OnUserUpdated` exists in 12.4 (checked in the installed assemblies); whether a policy change raises it was not confirmed from source, so the fingerprint is what is relied on. [RUN] a blocked-tag change applied to the next request, with no waiting.
- **Ties (P5-L-3).** Equal numbers keep Jellyfin's own order (the index query's order) before falling back to the item ID.
- **Duplicates (P5-L-5).** Compared by resolved item, not source record. The editor reuses a source that resolves to the item and refuses a second entry for it. In a view, an item reachable by several item nodes appears once: the first node in view order (hidden nodes do not count) in sections and timeline alike. An episode reachable through two series or season nodes appears once in the timeline, at its first place in the sorted order; sections list each node's own episodes.
- **Dates (P5-L-6).** A missing date is inherited along the series (by its item), across every node that shows it, in season and episode order.
- **Anchors (P5-L-7).** An anchor needs series, season and episode (placement defaults to After); any anchor field without the others is refused.
- **Entry overrides by number (P5-L-4, limit).** Same-numbered episodes of a season share an override; unnumbered episodes cannot be addressed; renumbering in Jellyfin moves an override to the new owner of the number (a "hide" can then hide a different episode). Keying by item identity is possible later.
- **Anchor-only series (P5-Q-1).** A series that a view refers to only as the target of an anchor is **not** a collection member (it was before). It is kept as a source so the anchor resolves and is reported if missing.
- **Phase 6 requirements** (approved, not implemented): see `ROADMAP.md`, "Phase 6 requirements recorded at the P5-G review".

## D-035 · ACCEPTED (shipped by 0.3.2.2-beta.1; closed 2026-12-16) · Phase 6 · Web client, hiding and the editor
- **Delivery [RUN]:** File Transformation injects one `<script type="module">` into `index.html` in memory (`Web/WebIntegration.cs`, safe: any doubt returns the original). Client files are embedded and served from an allow-listed anonymous route `FranchiseOrganizer/Client/{file}` (static code, no data). Nothing is written to disk; no request is intercepted.
- **Browser [RUN]:** a plugin-owned hash route `#/franchise?id=` drawn as an overlay under Jellyfin's header (unknown hashes do not redirect in jellyfin-web). Entry: one button on the franchise's native collection page. All ordering, paging and revisions come from the existing API; the client only draws. 412 restarts the window with a notice.
- **Playback [RUN]:** jellyfin-web 12.4 has no global playbackManager, so playback goes through the browser's own session (`sendPlayCommand` with original item IDs and resume ticks), falling back to the item page.
- **Hiding:** per-franchise flag in `settings.json`, outside franchise documents. The server only reports per-user `HiddenMembers` (cached; keyed on store, settings, item and user-access generations; fails open). The client swaps cards in `#/movies`, `#/tv`, `#/list` at DOM level; it never touches requests, item pages, search, home rows, playback or the browser. Any error restores the original cards. First franchise wins for overlapping members.
- **Editor:** a panel over the existing Admin routes with If-Match; no ordering logic in JS. Unnumbered-season references are shown with a warning and can be cleared/removed but not created.
- **Limits:** native/third-party clients and search/home rows are unaffected by hiding. Group entries cannot be dragged (↑/↓ only).

## D-036 · ACCEPTED (Phase 6.1; shipped by 0.3.2.2-beta.1; closed 2026-12-16) · Franchises presented like series; management only in the dashboard
Context: Phase 6 works, but a franchise is reached through the Collections list or a hidden-original replacement card, then the native collection page, then an "Open unified franchise" button, and the browser opens on series cards with an Edit button. The wanted experience is a franchise beside the ordinary series in its library, opening straight onto its unified seasons, looking like a series page, with all organization in the dashboard. Evidence W10–W13.
- **Library presence, client side (W12).** The franchise card is inserted into the series (or movies) grid of each library that holds at least one of its members the user can see, linking to `#/franchise?id=`. On by default per franchise, switchable off ("Show in library"); stored in `settings.json` beside the hiding flag as an opt-out list, so an absent file still means on and 0.3.0.0 ignores the new property. Hiding originals stays a separate, optional, off-by-default switch; when on, the franchise card takes the first hidden member's place. Presentation only; nothing on the server is filtered or written.
- **Direct entry.** Opening the franchise's native collection (`#/details?id=<collection>` from Collections, search, home rows) is replaced in history by `#/franchise?id=…`, so there is no intermediate page or button; `&fo=native` (used by the dashboard) skips the redirect. The native BoxSet stays as supporting infrastructure: membership, other clients, ownership.
- **Series-like page (W13).** `#/franchise` opens on the default view's flattened seasons. Layout follows the native series page using Jellyfin's own CSS classes: backdrop, title, a metadata line (years, seasons, episodes), Play/Resume driven by the existing franchise Next-up, overview, a "Seasons" card grid, then episodes of a season as a native-style list. Artwork and overview are read from the native collection when it has them, otherwise from the first resolved member series; nothing is written. Series/Timeline/Chronological and other views move to a secondary selector. No Edit button.
- **Management only in the dashboard (W10, W11).** The existing `IHasWebPages` page becomes the single place to create, edit and delete franchises and to set "Show in library" and "Hide originals"; it loads `editor.js` from the plugin's Client route, so management no longer depends on File Transformation. The Plugin Pages plugin is not used.
- **Unchanged:** API, schema, reconciler semantics, item IDs, metadata, permissions, playback and user data; the browser still plays original item IDs.
- **Rejected:** server-side grouping into collections (global, hides all members, I8); fake series items or channels (prohibited); depending on Plugin Pages (user menu only, another third-party dependency).
- **Limits:** only Jellyfin Web shows the franchise card and the series-like page; other clients show the native collection and the originals. Listing counts, paging, A–Z jump and non-name sort orders do not account for the inserted card (placed by name when sorted by name ascending, otherwise first). DOM coupling to jellyfin-web 12.4 markup; failures are cosmetic and fail open.


Approved defaults (2026-12-01): library cards on, hiding originals off, collection page redirects to the franchise page, default presentation unified seasons, management only in the dashboard. Implementation notes: "Show in library" off also disables hiding for that franchise (the card is what replaces the originals, so hiding without it would leave nothing to open; fail open). A franchise needs one visible member to get a card; the native collection is optional for the card (its ID is only sent when the user can see it). Delete in the dashboard removes the franchise and its owned collection, never series or movies. The Reconciler no longer disposes its semaphore and `Dispose` cancels runs (`OperationCanceledException`, treated as quiet shutdown by the debouncer).

## D-037 · ACCEPTED (2026-12-04) · Phase 9.1 settings: safety, versioning, forward compatibility, artwork references
Accepted from the Opus review of the 9.1 checkpoint (`PHASE_9_1_REVIEW.md`). Implemented on branch `phase-9.1-admin-workspace`; **not yet built or run** (see HANDOFF).
- **Unreadable `settings.json` is never overwritten (H1).** Missing = defaults and writable. Unreadable, malformed, empty, `null` or wrongly typed = defaults for reads (fail open: nothing hidden, cards shown), **every write refused (409)**, the original left on disk, a copy kept as `settings.json.unreadable-<hash>`, the reason and the recovery steps reported in Health (`SettingsProblem`), in `GET Presentation` and in the workspace. Recovery is the administrator's: fix or move the file, then `POST Admin/Franchises/Settings/Recheck` (the workspace's Recheck button) or restart. The plugin never repairs or deletes the file.
- **Presentation saves are atomic (M1).** `FranchiseSettings.Apply` validates every field (description and sort-name length, control characters in sort names, artwork membership, libraries) before any change, applies the change to a copy, replaces the file atomically once, and only then swaps the copy in. A rejected request or a failed write leaves memory and disk as they were. All setters use the same path.
- **Per-franchise version (M2).** `GET Presentation` returns a version token (body `Version`, `ETag` header: a hash of that franchise's presentation entries). `PUT` takes it as `If-Match`; a stale token gets **412** and changes nothing. The header is optional only so older callers still work (they overwrite, as before). The workspace sends changed fields only (plus the two required switches), keeps the draft on 412, and offers "Load latest and keep my changes" (fields the administrator did not change take the server's value) or discard.
- **Forward compatibility (M3).** Unknown top-level fields in `settings.json` are carried through every save (`JsonExtensionData`), so 0.4.0 and later preserve fields written by newer versions. **This cannot fix 0.3.2.2**: it only knows four fields and drops the rest the first time it saves settings. Rolling back to 0.3.2.2 therefore keeps everything it understands, and the cosmetic sort names and artwork choices are forgotten once 0.3.2.2 writes settings (hiding or a card toggle). They return only from the snapshot. The pre-upgrade snapshot already copies the whole plugin data folder, which holds `settings.json`.
- **Artwork is stored as source references (M4).** `artwork` holds `{posterSourceId, backdropSourceId}`: the plugin's stable per-member key, not Jellyfin item IDs, so a renamed or moved file keeps its choice (item IDs change on rename, I1-I3). The slot is the image type (poster = primary image, backdrop = first backdrop). Only Series and Movie sources qualify (an episode's 16:9 thumbnail is not a poster); a series source stands for the series item, never its seasons or episodes, so the source id alone identifies the exact item. The source must currently resolve to one item (`Resolved`; ambiguous, missing and replacement-candidate sources are refused on write and ignored on read). The API still takes and returns item IDs and maps them through the resolver. Reads require the item to be one of the members **this user can see** and to have the image; otherwise the automatic artwork is used (collection, first member). A source that is not part of the franchise is rejected (400). Uploads are not supported. The unreleased checkpoint format (`posterItemId`) is not migrated; nothing was ever deployed with it.
- **Sort names (L1, L2).** A custom sort name is compared as Jellyfin compares a forced SortName: verbatim and lower-cased (a leading "The" is kept), unlike a plain title whose article is dropped. Control characters are rejected.
- **Deleting a franchise removes its presentation entries (L4)** after the deletion succeeds (skipped if the settings file is unreadable).
- **Deferred:** Summaries performance (re-resolves every source per call; fine at this scale, measure first), Unicode glyph replacement in `browser.js`/`editor.js` (9.2/9.3; `workspace.js` already uses Material Icons with text labels).

## D-038 · ACCEPTED (2026-12-04) · Phase 9.1.1 custom franchise artwork (0.4.1.0)
- **Three independent modes per slot** (poster, backdrop): automatic, a franchise member (existing source reference, unchanged), or an uploaded image. Existing clients keep working: `ArtworkChosen` keeps its legacy meaning; the new `PosterMode`/`BackdropMode` fields are optional.
- **Upload is two-step.** `POST Admin/Franchises/{id}/Artwork/Staging` (admin only, raw body, 5 MiB cap) validates the CONTENT and returns a token; nothing references it, so an unsaved upload or a Cancel changes nothing. Save (the existing Presentation PUT, `If-Match` honoured) commits the staged file under a content-hash name (`poster-<sha12>.<ext>`) in `artwork/<franchise N>/`. Client file names are never used for storage; unsafe names are refused. Staging expires after 1 h (max 24).
- **Review (2026-12-04) hardened:** decode ceiling 16 MP (a viewer's browser decodes the whole image; the server never decodes), an existing file of the generated name is reused only if its bytes are identical, symlinks refused, franchise delete takes the artwork gate.
- **Validation is structural, not by extension or Content-Type**: PNG chunk CRCs/IHDR/IEND with no trailing data and no APNG; JPEG marker walk (baseline/progressive, 8-bit, EOI last); WebP RIFF size exact (VP8/VP8L/VP8X, no animation). SVG, scripts, executables and polyglots fail. 100..8192 px per side, 40 MP, 5 MiB.
- **Atomicity and safety.** An artwork save is serialised by a gate, writes the file first, then settings atomically, then prunes unreferenced files; unreadable settings (D-037) refuse the save before any file is written. A stale version (412) leaves no stray file.
- **Serving.** `GET FranchiseOrganizer/Artwork/{id}/{slot}`: authenticated user who can see the franchise (404 otherwise), fixed content type, `nosniff`, `Referrer-Policy: no-referrer`, a sandboxing CSP, private immutable cache; the URL carries the content version. **The access token never appears in a URL:** the web UI fetches with an `Authorization` header and shows a local blob URL (cached, capped at 40). [RUN] Jellyfin 12.4 would accept the token as `ApiKey` (not `api_key`) in a query string, which was rejected as a design because URLs reach proxy logs and history. Missing, unreadable, altered-size or symlinked files fall back to the automatic artwork everywhere and the workspace says so.
- **Lifecycle.** Replace/remove prune the old file; deleting a franchise moves its folder to `deleted/artwork-<id>` beside the document backup; export carries the images (base64) and import validates every image first ("nothing imported" on any bad one) and restores only for restored franchises.
- **Rollback caveat.** 0.4.0.0 ignores the new nested fields and drops them on its next settings write, leaving the image files orphaned (harmless, not served). Export/import carries images only, not other presentation settings (as before).
- **UI note [RUN]:** the upload uses `fetch`, because `ApiClient.ajax` corrupts binary bodies. Jellyfin's real light theme (Settings > Display > Theme and Server Dashboard theme, then reload) defines the `--jf-palette-*` variables the workspace uses; contrast verified.

## D-039 · ACCEPTED (released in 0.5.0.0; closed 2026-12-16) · Phase 9.3 franchise page and inline episode browser (0.5.0.0)
- **No backend or schema change.** The browser is fed by existing user routes: `Views/{v}/Sections?presentation=flat` (one entry per season/film), `Sections/{node}/Items?season` (50 per page, only for the selected season), `Timeline/Next` (Next Up). A standalone entry (film) uses its own item with no request.
- **Season selection never touches the URL** (`replaceState` re-renders the whole page via the route watcher). The selection and row scroll are kept in `sessionStorage` (`foPage:<franchise>:<view>`) and restored only on a pop (Back/Forward from the player or item page), not on a fresh visit.
- **Entry identity** is `<nodeId>:<seasonNumber|''>`, so overlapping season numbers, year-numbered seasons (S2003) and unnumbered seasons never collide; labels are prefixed with the series name when the view holds more than one series. Up to 14 entries show as chips (tablist), more as a native select; mobile always uses the select.
- **Thumbnails are lazy** (data-src plus one IntersectionObserver per row, disposed on season change and destroy). Pages load as the row nears its end. Queues for Play-from-here are capped at 300 original ids.
- **Icons are Material Icons** (`icon()` in dom.js, aria-hidden, with text or aria-label) instead of Unicode glyphs on the page. The grouped (By series), Timeline and Chronological modes keep their existing renderers; the hero offers them as buttons.
- **Not done (9.4):** timeline grid redesign and virtualization. Mobile-app icon defect could not be reproduced here (no app); the Unicode glyphs on this page were replaced as the likely cause.


## D-040 · ACCEPTED (2026-12-05) · Phase 9.2 draft editor and viewing preferences (0.6.0.0)
- **The draft is an operation list, validated by the server.** The client keeps no ordering engine: each step is previewed through `Draft/Preview` (same `ViewEditor` functions and the same timeline engine as saving), and Save posts the same operations atomically with If-Match. Preview equals saved was verified for manual and chronological order [RUN].
- **Additive API only; no document schema change.** New operations `updateNode` and `setDefaultView`; client-chosen entry and order IDs so later steps can refer to earlier ones. The default order is the first view.
- **Preferences live in their own store** (`preferences/<userId>.json`), never in franchise documents, so a preference write cannot change an ETag or conflict with an administrator. Older versions ignore the folder [SRC/RUN]. Concurrency is revision-based, see D-041 (the first build used device-clock sequence numbers; the review rejected that).
- **Precedence:** address, then a valid saved choice, then the first order and mode "flat" (the mode default stays flat so existing links and 0.5.0.0 behaviour do not change). Saved only on a user action; fallbacks are never saved.
- **`PreferencesController` is exempt from the elevation test** because it writes only the authenticated caller's own data (API keys refused, identity never taken from the request).
- **Limits:** 1 MiB, 1000 operations, page 200, two concurrent previews (429).

## D-041 · ACCEPTED (2026-12-05) · Phase 9.2 review remediation: revisions for preferences, quarantine, dissolve, backups
- **Preferences use a server-counted revision, never a device clock (M2).** Every accepted change of a (user, franchise) entry, a reset included, raises `Rev`. PUT carries `IfRev`, DELETE `?ifRev=`; both are required (428). A stale one gets 409 with the authoritative state and writes nothing; the client adopts that state, drops its pending change, tells the user, and never retries automatically (a retry could resurrect an older choice). A reset keeps an empty entry (tombstone) so delayed older writes are refused; tombstones are trimmed first at the 500-entry cap. An unchanged write succeeds and leaves the revision. `Updated` is informational only. Legacy files (`seq`) load as revision 0. Schema version stays 1 (additive). Rationale: arrival order at the one server is the only ordering all devices agree on. Cost: a stale tab's click is refused once and the user chooses again.
- **User cleanup is quarantine (L6).** Files of users the lookup does not return move to `preferences/quarantine/<id>.<timestamp>.json`; an empty lookup (identities unresolved) touches nothing. It runs at server start in a hosted service (`PreferenceMaintenance`): the first version ran inside the lazily created store, i.e. not until a preference was first used. The 0.6.0.0 rehearsal checks it right after a restart, before any preference request [RUN]. Only files named like the store's own (32 hex digits) are considered; anything else in the folder is left alone.
- **Group removal says what it does and offers dissolve (M1).** The confirmation counts the group's children, separates "leaves this order" from "leaves the franchise" using the server's retention rule (any node of any order, and anchor references, keep a member), and offers "Dissolve group, keep entries" (children go to the top level where the group stood, in order). Media are never touched.
- **Multi-entry moves are computed against the server's move semantics (H1)**: each index is worked out on a model of the list as it is when that operation applies (first entry before the follower, each later one right after the previous). Checked exhaustively on a six-entry list.
- **Backups (M3).** Jellyfin 12.4's native backup does not include plugin configuration (`plugins/configurations/`) [SRC BackupService.cs:407-456]. Full production backup (`jfu-server.sh backup`, pre-upgrade snapshot) includes plugin data and preferences; franchise export excludes preferences by design; native backup alone is insufficient.
- **0.6.0.0 release prerequisites (M4)** are recorded in `RELEASE_0.6.0_CHECKLIST.md`; nothing is prepared or hashed yet.

## D-042 · ACCEPTED (2026-12-05) · Release 0.6.0.0: compatible upgrade and rollback with preferences
- **0.5.0.0 -> 0.6.0.0 is a supported transition, and rollback is compatible** (`jfu-server.sh`, `V600_*`): no schema change, so the live franchise data, settings, artwork, administrative edits and the `preferences/` folder stay; only the plugin is replaced. 0.5.0.0 ignores `preferences/`; the files are byte-identical when 0.6.0.0 returns [RUN, `rehearse_0600.sh`].
- **Backups:** the project's full backup and the pre-upgrade snapshot include the plugin data folder and, therefore, the preferences (restore verified byte-identical [RUN]); Jellyfin's native backup does not (archive listed [RUN]; `BackupService.cs:407-456` [SRC]); the franchise export excludes preferences on purpose.
- **Rehearsal rules kept:** the exact released previous artifact is the starting point; the rehearsal asserts bytes (franchise files, preference files, quarantine), not only presence.
- **Archived release artifacts are immutable.** Nothing may write into an `artifact-*` folder: Jellyfin rewrites `meta.json` in any plugin directory it loads (observed once, 2026-12-05, from a test that mounted the 0.5.0.0 artifact read-write). Tests mount copies, `jfu-server.sh` only copies out, the rehearsals verify the folders before and after, and the folders are write-protected.


## D-043 · ACCEPTED (2026-12-05, the user's release instruction after the focused review; released in 0.6.1.0) · Phase 9.2.1 browsing layouts, saved entries and the Play control (0.6.1.0)
- **Layout is separate from mode.** Four modes, each with a List or Grid layout, switched without a request and without touching order, queues or ids (the same loaded items are re-arranged). Defaults keep what 0.6.0.0 showed (Seasons and By series: Grid; Timeline and Chronological: List).
- **Inline Grid is the existing card row; List is new** (vertical). The wrapping grid exists only in the timelines. Chosen to keep the accepted 9.3 behaviour (arrows, horizontal restore, bounded paging) and to avoid a second position-restore scheme; revisit in 9.4.
- **By series reuses the inline browser** (`mode: 'grouped'`), fed by the flat sections (one extra request), with a series selector in front of the season controls. No second renderer.
- **Preferences: additive optional maps, no schema bump.** `Layouts` and `Entries` per mode inside the existing file and revision protocol. Rationale: one write queue, one revision, one reset. Consequence, accepted and documented: 0.6.0.0 reads them (ignored) and, on its next write for that user, drops them for all that user's franchises.
- **A remembered inline entry wins over Next Up on a fresh visit** (the user asked for sessions to persist); the Next up button still jumps; a stale key falls back to Next Up. Saved only when the user selects.
- **One Play control**: 44 x 44 px target, 32 px theme-coloured chip, 22 px `play_arrow`, bottom-right of artwork on cards (clear of the badge, tag and progress bar), always visible. No black circle; colours from `--fo-bg`, `--fo-fg`, `--fo-accent`.
- **One bounded client retry for per-mode maps (review M2).** A refused write that holds only `Layouts`/`Entries` is re-sent on the current revision when the server's values for exactly the modes it touches equal what the page last knew (nobody chose otherwise for them); at most two retries; a write that includes the mode or order, or a mode someone else changed, follows D-041 (refused, reported, not retried). Rationale: remembering the season is frequent and automatic, so without it a second tab would routinely turn an unrelated layout click into a "changed elsewhere" message.
- **Layout switch keeps the first visible entry's screen position** (review M1), rather than scrolling it to the top.
- **Layout buttons are 44 px up to 1024 px wide** (a tablet cannot be told apart from a narrow desktop window by CSS alone).

## D-044 · ACCEPTED (2026-12-06, the user's Phase 9.4.1A instruction; released in 0.6.2.0) · Viewing visibility: modes in the settings file, orders in the franchise document
- **Presentation, not access control.** Hiding a mode or an order only changes what the franchise page offers. Library permissions, playback item IDs and franchise membership are untouched, and hidden orders are still served by the Sections/Timeline endpoints (so administrators can preview them).
- **Modes** (`flat`, `grouped`, `manual`, `chronological`) are stored per franchise in `settings.json` as optional `Modes` (`{Hidden: [...], Default}`), written only when something is hidden or a default is chosen, so an older file round-trips byte for byte. They travel with the Appearance draft: `PUT Admin/Franchises/{id}/Presentation` with `HiddenModes`/`DefaultMode` and the same `If-Match` version (the canonical version string gains `m=` only when set). Rules: valid names only; at least one mode stays enabled; the default cannot be a hidden mode (empty = automatic). All four modes apply to movie-only and mixed franchises alike. Users read them from `Franchises/{id}` (`HiddenModes`, `DefaultMode`); a hidden remembered or URL mode falls back to the default, else Seasons, else the first shown mode; the remembered mode is never rewritten, so showing the mode again restores it.
- **Orders** carry `Hidden` on `FranchiseView` (the franchise document, so the draft, undo/redo, preview and ETag protection apply unchanged). Serialized only when true, so documents without hidden orders are byte-identical. Rules (server, `ViewEditor` and `DocumentValidator`): the default (first) order and the last visible order cannot be hidden; a hidden order cannot be made the default; deleting the default promotes the first visible order; deleting the last visible order is refused; a copy starts visible. Users' `Views` and preference validation skip hidden orders; a remembered hidden order is reported as none (default applies) but not marked stale or erased, and returns when the order is shown.
- **Compatibility caveat [SRC]:** the document deserializer rejects unknown members (`UnmappedMemberHandling.Disallow`), so a franchise with a hidden order cannot be read by 0.6.1.x and older. Resolved for release in D-045.

## D-045 · ACCEPTED (2026-12-06, the user's 0.6.2.0 instruction) · Release 0.6.2.0: hidden orders stay in the document; rollback is guarded, not advertised as unrestricted
- **Options.** (a) Keep the hidden flag in the franchise document (chosen): one atomic draft save, existing ETag/undo/preview unchanged, no data lost. (b) Move hidden order IDs to `settings.json` (older versions would ignore them): rejected for this release because a draft Save would then write two files non-atomically, the editor rules would have to span both, and a half-applied save could expose or hide the wrong order. (c) Bump `SchemaVersion`: an older plugin would still reject the document, only with a different message, and `OldestSchemaVersion` handling would need review; not done.
- **Decision.** Format unchanged: `hidden` is written only when true, so 0.6.1.3 reads every franchise that has no hidden order. Upgrade 0.6.1.3 -> 0.6.2.0 is the supported pair; its rollback is **conditional**. `jfu-server.sh rollback-upgrade` refuses while any franchise file has a view-level `"hidden": true` (an episode override's own `hidden` is ignored by the scan), names the franchises and prints the procedure. The procedure is `jfu-api.py hidden-orders show-all <record>` (record file mode 600, created exclusively, never overwritten) -> rollback -> after re-upgrading `hidden-orders restore <record>`. It changes only the visibility flag through the admin API with `If-Match`; nothing is discarded, no snapshot is restored over newer edits, and no setting is silently removed.
- **Modes** live in `settings.json`; 0.6.1.3 ignores and preserves them (it offers every mode meanwhile), so no procedure is needed.
- **Verification tooling.** `config-verify` ignores a `Hidden: false` view field (the baseline from an older version has none). Markers `shownModes` and `Hide from users` identify the served scripts.
- **Evidence.** `research/phase0/compat620.py` (21 checks, isolated instance); the installer's scan function on synthetic files. The full `rollback-upgrade` path and the real 0.6.1.3 plugin reading a hidden-order file were not rehearsed (the 0.6.1.x rejection is [SRC], not [RUN]).


## D-046 · ACCEPTED (2026-12-06, the user approved the feature direction for 0.7.0.0) · Timeline navigation and performance: outline + client search, bounded window, one cache of visible timelines
- **Search and jump:** one `Timeline/Outline` request per page view gives every visible entry (index, item, name, series, season, episode, kind, section label, section node) with the pages' own indexes and revision. The client searches it and jumps by index, loading only the page around the target. Rejected: a server search endpoint (one round trip per keystroke, and the lists for the Series and Season jumps would still be needed), and loading pages up to the target (the old behaviour; 25 pages for Pokémon).
- **Rendering:** a bounded window of at most 300 real elements, with drop and refetch at both ends and scroll compensation. Rejected: full virtualisation (rewrites three layouts, and risks focus, keyboard and lazy art) and a library (no new dependency). Playback queues always come from the server.
- **Cache:** visible timelines keyed by user, franchise, document revision, view, order and `IndexRevision(user)`, at most 32 for at most 5 minutes. It serves pages, flat counts, the outline and Next Up; draft previews bypass it. Counts never cover media a user cannot see, because the entry list is the user's own.
- **Posters:** shown whole (contain) inside uniform 16:9 frames wherever they stand among episodes.
- **Inline layout:** remembered under the additive preference key `inline.<mode>`. Older versions load and keep it ([SRC] 0.6.2.0) and ignore it.
- **Artwork blobs:** a URL the page shows is never revoked; the rest are bounded (40, LRU) and swept after the page is left.
- Evidence: `PHASE_9_4_1B_REPORT.md`.

## D-047 · ACCEPTED (2026-12-06, the user's 0.7.0.0 instruction) · Release 0.7.0.0: plugin-only rollback to 0.6.2.0; posters shown whole over a blurred fill
- **Compatibility:** 0.7.0.0 changes no persisted format except accepting the additive preference keys `inline.<mode>`.
  - The real 0.6.2.0 DLL reads files that hold these keys, keeps them when it writes other preference settings, and refuses to write them itself (`research/compat700`, 9/9).
  - So `0.6.2.0 -> 0.7.0.0` rolls back as a plugin-only swap (`compat=1`) with a note.
  - The D-045 hidden-orders guard stays where it applies: rolling back to 0.6.1.3.
- **Cache safety:** the cache key includes the user and `IndexRevision(user)`, which is recomputed per request. Revoking access is effective at once, and user data is never cached. This was accepted as the basis for the visible-timeline cache.
- **Posters:** a poster in a 16:9 frame is drawn whole at full frame height over a blurred, darkened copy of itself. Rejected: 2:3 cells among 16:9 episode cards, which give uneven rows and misaligned Play controls, and cropping.
- **Review fixes:** see `RELEASE_0.7.0.md` (M1, M2, L1 to L4).

## D-048 · ACCEPTED (2026-12-06, the user accepted the implementation for review and release preparation) · Date diagnostics and corrections: entry overrides through the draft, advisory server-side checks
- **No second override system:** a correction is an `EntryOverride` date written by the existing `setEntryOverride` draft operation. Overrides stay per viewing order (their existing scope); the Dates tab works on one order at a time and says so. The chronological engine is unchanged.
- **One read-only admin route** (`Admin/Franchises/{id}/Dates`) builds the diagnostics of the stored franchise or of a draft compared with it: counts, a filtered page, and compact data on every match for "select all". Save is the existing `Draft` route (atomic, If-Match), so preview, undo, redo, Cancel and conflict handling are the tested ones.
- **Advisory, conservative checks** with reasons. Thresholds: 30 days for reversals and out-of-step episodes, 400 days for gaps, a one-day file-name tolerance. Exemptions: specials, unnumbered seasons, deliberately ordered seasons, your own dates and inherited dates. Nothing is applied automatically.
- **File-name dates:** unambiguous forms only, English month names, Gregorian validation, invariant culture. Numeric day-month order is never guessed. Bare file names only, administrators only.
- **Your own dates are never replaced silently:** a bulk action that would replace one asks to keep, replace or cancel.
- **Rejected:** a separate corrections store (a second system, and a format change with its own rollback risk); client-side diagnostics (they would need every episode and file name in the browser and would duplicate the engine); automatic corrections.

## D-049 · ACCEPTED (2026-12-06, the user's 0.7.1.0 review and release instruction; released, production accepted 2026-12-07) · Release 0.7.1.0: plugin-only rollback to 0.7.0.1; file-name dates for episodes only
- **Rollback:** formats are unchanged and date corrections are ordinary entry overrides, so the pair 0.7.0.1 -> 0.7.1.0 is data-compatible both ways. Rolling back swaps the plugin only and keeps every correction in effect. Evidence: the exact 0.7.0.1 release DLL read, used and extended 0.7.1.0 corrections in the isolated instance (`compat_0701.py`, 16/16).
- **Review fixes that narrow behaviour:**
  - File-name dates are read for episodes only, because a date in a film's name is usually its title.
  - A day written before a month must stand alone, so an episode number is not read as a day.
  - Bulk actions judge "your date" from the draft document, not from the report a selection came from.
- **Not done (out of scope, documented):** detecting episode titles that belong to another series; configurable thresholds; caching the diagnostics.

## D-050 · ACCEPTED (2026-12-07, Phase 9.4.3 reviewed and validated by Opus; ships in 0.7.2.0) · Library sorting: read Jellyfin Web's own view settings; filter through Jellyfin as the user; fall back rather than guess
- **Source of the active sort, direction, filters and letter:** Jellyfin Web 12.4 stores them in `localStorage` under `${viewType} - ${libraryId}` ([SRC] web bundle; [RUN]). The plugin reads them on every pass and never writes them. The tab comes from the URL `tab` parameter, else the user's landing tab, else the first tab. The direction is checked against the page's own items (90 % rule). A page that disagrees is not trusted: for a date sort the card falls back, and for the name sort the direction is inferred as before.
- **Supported sorts:**
  - Name (`SortName`)
  - Date added (`DateCreated,SortName`)
  - Release date (`ProductionYear,PremiereDate,SortName`)
  - Date episode added (`DateLastContentAdded,SortName`)

  Jellyfin orders every field in one direction ([SRC] `RequestHelpers.GetOrderBy`), so a card's sort value is a tuple ending with its sort key. A franchise counts as **as new as its newest member** for Date added and Date episode added, and **as old as its first release** for Release date.
- **Unsupported sorts** (Random, ratings, runtime, play count, date played) and **unknown filters** keep the pre-9.4.3 rule: the card is shown once, first on the first page. Nothing is emulated.
- **Filters:** the server adds `Members` (the user's visible top-level members, always filled) to `LibraryEntries`. The client asks Jellyfin, as the signed-in user, for those ids with the listing's own filter parameters. If none matches, the card is not shown in that listing. Matching is Jellyfin's own, not re-implemented. Only items the user can already see are ever sent (this covers the upstream `Ids` restriction question).
- **Tabs:** cards appear only on the main Movies and Shows tabs and on the Movies Favorites tab. This fixes the duplicate on the Collections tab, where the franchise's own collection is already listed.
- **Rejected:**
  - Parsing the DOM or the sort menu (fragile, and localised).
  - Re-implementing Jellyfin's filters client-side.
  - Server-side placement (it would need the client's view state).
  - Emulating Random or rating sorts.
- **Requests (revised in the review, with D-051):** one query mirroring Jellyfin's own listing (same sort, filters and letter, from `StartIndex - 1`) gives the page's sort facts and the item before the page boundary; members for filters and dates come in one batched request per filter set; a separate neighbour request only where the mirror cannot answer.

## D-051 · ACCEPTED (2026-12-07, Phase 9.4.3 review; ships in 0.7.2.0) · Library listings are completed before they are painted: synchronous observer, prefetched facts, a held grid, fail open
- **Problem:** Jellyfin Web paints its grid as soon as its items arrive; the plugin hid originals and inserted cards after several round trips and a debounce, so every load with franchises showed hidden members for a frame and then rearranged the grid (production recording; [RUN] frame recordings).
- **Decision:**
  - A `MutationObserver` applies each change synchronously, before the browser paints it. No debounce, no timers on the normal path.
  - Data a pass needs is fetched ahead and kept: `LibraryEntries` (kept across navigations, refreshed on each), the sort facts (one mirror of Jellyfin's listing query, sent when the listing opens) and the filtered members.
  - While something is still unknown, **the grid only** is held: laid out, not painted (`visibility: hidden`), and released in the same pass that completes it, or after at most 2 s (fail open). Jellyfin's placeholders and the rest of the page are untouched.
  - A per-user hint (library ids with cards, whether originals may be hidden; no titles) says which libraries to hold before the first answer. `main.js` imports `library.js` at start-up so the observer exists before Jellyfin's first paint; until the user is known, the last user's hint decides.
  - Every asynchronous answer carries its navigation token and is ignored after the user has moved on. Leaving the listings disconnects the one observer and releases every hold. A failed `LibraryEntries` with nothing known, or any exception, shows Jellyfin's own grid.
- **Rejected:**
  - Fixed delays or a page-wide loading screen (slower for every library, including those without franchises).
  - Hiding the whole page, or replacing Jellyfin's placeholders.
  - CSS rules hiding members by id up front (ids differ per user and filter, and a stale rule would hide real items).
  - Requesting more on every pass (the prefetched mirror replaces the per-pass facts request).
- **Measured:** 0 hidden-member frames and 0 plugin rearrangements cold, warm and under rapid switching, admin and restricted user; held 46-65 ms cold, 0 warm; no hold for a library without franchises (`PHASE_9_4_3_REPORT.md` §8).

## D-052 · ACCEPTED (2026-12-16, released in 0.7.4.0 with fixes in 0.7.4.1; production accepted by the user 2026-12-16) · Episode ranges: a season entry may show part of its season
- **Problem:** a season could only be placed whole. A film that sits in the middle of a season could be anchored between two episodes, but a season could not be split around a *series* (crossovers, two shows watched in alternation) or presented as separate parts.
- **Decision:**
  - `SeasonNode` gains optional `firstEpisode` and `lastEpisode` (inclusive; either end open). Nothing else changes: series nodes stay whole, and another part of a season is simply another season node of the same season.
  - A file belongs to the range that holds its **first** number, so a multi-episode file (S01E12E13) is never split or shown twice. Unnumbered episodes belong only to whole-season entries.
  - Overlapping ranges are allowed; an episode reachable twice appears once, at its first place (the existing rule, D-034). Two entries with the same season *and* the same range are refused, as two whole-season entries were.
  - An anchored item joins the first season entry whose range holds its anchor episode (by the file that covers it); if no range holds it, the first entry of that season, as before.
  - Ranged sections are always listed from the timeline engine, so the section list, the timeline and the Play queue agree. Their name is the season's own plus the range ("Season 1 · Episodes 1–12") unless the administrator renamed the section.
  - **Schema 4**, written only when a range is used (a document without ranges keeps its version). An older build refuses a schema 4 file instead of silently showing whole seasons.
  - Editing: `addNode` (season) takes the range; new `setEpisodeRange` draft operation and `PUT …/Nodes/{nodeId}/Range`. The editor adds the range to the season dialog and the entry settings, and a **Split** action (one undo step) that moves the second part's date corrections and hidden episodes with their episodes.
  - Diagnostics warn (`RangeEmpty`) when a range holds no episode of the season.
- **Rejected:**
  - Ranges on series nodes (a range across seasons): the same result is reached with season nodes, and section keys of series nodes are per season.
  - Ranges by episode ID: numbers survive renames and re-scans; IDs do not (I3).
  - Refusing overlaps: harmless under the existing de-duplication, and a refusal would make editing ranges one at a time awkward.
- **Rollback:** a franchise that uses ranges is schema 4, which 0.7.3.2 and earlier refuse to load. Remove the ranges (or restore the pre-upgrade backup) before going back.


## D-053 · ACCEPTED (2026-12-16, released in 0.7.5.0 with fixes in 0.7.5.1; spam and duplicate checks added to the workflow; closed by the user 2026-12-16) · Phase 9.5.1 and the community collection · Franchise templates: a data-only file, matched only against your own library
- **Problem:** building a large franchise (sources, viewing orders, splits, anchors, date fixes) takes hours, and the work cannot be shared: an export (D-030 backup) is full of one server's item IDs and file paths, and restoring it elsewhere would leak those paths and match nothing.
- **Decision:**
  - **A separate file format**, `franchise-organizer-template`, `templateVersion` 1 (specification: [`docs/templates.md`](docs/templates.md)). It is not a franchise document: it holds no item IDs, file paths, franchise or collection IDs, revisions, artwork, user data, watch state or server settings.
  - **Titles are referenced by provider IDs only** (Tmdb, Tvdb, Imdb, each with a strict pattern), with title and year for display. Matching uses the existing resolver rules (D-010): at least one ID in common and none in disagreement, same kind. **Never by name**: a name match on another server is a guess.
  - **Orders mirror view nodes**, with entries pointing at titles through short keys local to the file: whole series, season (with an optional episode range, D-052), film or special (with category and an optional anchor), group. Optional per-entry data: a section name, hidden, date corrections and hidden episodes (by season and episode number).
  - **Missing media is checked, kept by default, and suggested, never guessed.** The preview shows every title as:
    - **Found**: one verified match; used.
    - **Ambiguous**: several matches; the administrator chooses one.
    - **Missing**: no match by provider ID. The preview offers **suggestions**: items of the same kind whose title (and year, when given) is close, each shown with its own year and IDs. A suggestion is used only when the administrator picks it, as is any item found by search. Otherwise the title is **kept as missing** (the default) or **left out**.
  - **A title kept as missing** is stored as a reference with its provider IDs, title and year, and no item. Its entries stay in the orders: viewers do not see them, and the administrator sees them as missing, as with any removed title. When the media is added later, the reference is matched by its provider IDs. A reference that was never matched (no item and no path) has nothing it could be confused with, so one verified match is accepted directly instead of being offered as a replacement (resolver change, tested on its own).
  - **Left out** drops the title and everything that depends on it; the preview lists each: entries, anchors (the film stays, unanchored), date corrections and hidden episodes.
  - **Target: a new franchise, or an existing one if the administrator agrees.** A template never touches media, metadata or files.
    - **New franchise** (the default): nothing existing changes.
    - **Replace an existing franchise:** its sources and viewing orders become the template's. Kept: the franchise ID, its collection, artwork, library and visibility settings, and the name unless the administrator takes the template's. Users' saved choices that point at an order of the same name follow it; others fall back to the default order. The preview names what will be replaced (orders, entries, date corrections, hidden episodes), and **Replace** needs a typed confirmation (the franchise's name), like deleting. It is written with If-Match, so a franchise changed since the preview is refused, not overwritten.
    - **Add the template's orders to an existing franchise:** existing orders stay as they are; the template's orders are added (renamed "… (template)" on a name clash, within the 20-order limit), and its titles are added as sources where the franchise does not have them already (same item = same source).
    - **Undo:** every write already keeps a rolling backup (10 per franchise). After Replace or Add, the admin page offers **Undo** while the franchise is unchanged since; it restores the previous revision through the store (If-Match on the new one).
  - **Preview first.** Nothing is written until **Create franchise**, **Replace** or **Add orders**.
  - **The server re-checks at apply.** The apply request carries the template and the administrator's choices; the server validates and resolves again and does not trust the preview. The result is built through the same `DocumentValidator` and store path as any franchise, then projected like **Create**.
  - **Save as template** on a franchise writes the file from the franchise's sources and orders. A title without provider IDs is kept with a warning: it can only be matched by hand elsewhere.
  - **Scope of 9.5.1:** the format, Save as template, and applying a template (new, replace or add orders) with preview, suggestions and Undo. Templates travel as files (shared on GitHub or anywhere), downloaded and uploaded by the administrator.
  - **Community collection** (added at the user's request, 2026-12-16; this brings forward what was planned as 9.5.2):
    - **Submit:** **Save as template → Submit to the community…** opens the repository's *Submit a franchise template* issue form with the template filled in (copied to the clipboard instead when it is too long for a link). A template too long for an issue (over 60,000 characters; GitHub allows 65,536) is downloaded instead, to be put in a **gist** whose link goes in the form's *Template link* field: the gist must be the submitter's own and hold only the template. The check records the gist revision it read, in its own comment (which the submitter cannot edit), and publishing reads that revision, so a gist changed after the check or the review cannot change what is published. No GitHub token is ever held by the plugin; the administrator submits from their own browser and account.
    - **Checked automatically:** the `community-templates` workflow validates every new or edited submission with the same rules as the plugin (`tools/templates/lib.mjs`; both validators are run against the same files in `tests/templates`) and comments with the result, labelled `template-valid` or `template-invalid`. Submissions are only parsed, never run, and no submitted text reaches a shell command.
    - **Reviewed by a maintainer:** only an `approved` label from someone with write access publishes (anyone else's is taken off again). A `removed` label unpublishes. Editing a published submission does not change what is published until it is approved again.
    - **Published to a separate branch, `templates`**, written only by the workflow: `index.json`, `templates/<slug>.json` and `submissions.json`. It shares no history with `main`, so templates never mix with the plugin's code.
    - **Votes and reviews live on the submission issue:** 👍/👎 reactions are votes (one per person; the submitter's own and bots' are not counted); comments of at least 20 characters are reviews, and `/rate 1`–`/rate 5` in a comment is a rating (each person's latest counts). The workflow recounts them nightly into the index: votes, average rating, number of ratings and reviews, and the latest three reviews as plain text (500 characters at most). Voting and reviewing happen on GitHub, where people have accounts and spam is moderated; the plugin only shows the counts.
    - **The plugin reads the collection only when an administrator opens _Browse community templates_.** It sends GET requests to `raw.githubusercontent.com/robzombie91/jellyfin-franchise-organizer/templates/`, nothing else, with no query and nothing about the library. Limits: index 1 MB, template 1 MB, 15-second timeout; the index is cached for 10 minutes (**Refresh** skips the cache). Every index entry is checked (slug pattern, SHA-256, counts, plain-text names) and each downloaded template must match its SHA-256 in the index, then goes through the same strict parser and preview as a file. A GitHub outage is reported as unavailable (502) and changes nothing.
- **Safety requirements** (from the roadmap, made concrete):
  - Strict parsing: unknown properties, duplicate properties, comments and trailing commas are refused, with a clear message. A newer `templateVersion` is refused, not partly read.
  - Limits: file 1 MB (raised from 256 KB at the user's request, so a franchise at every other limit, about 670 KB, can be a template; **Save as template** refuses a franchise whose file would be larger, with the reason); 100 titles (the franchise source limit); 20 orders; 500 entries per order; 5,000 date corrections and hidden episodes per order. Names up to 200 characters, the description up to 2,000, and no control characters.
  - Text from a template is only ever shown as text (never HTML). There are no URLs, scripts, paths or images in the format, so there is nothing to fetch, run or open.
  - Administrator-only endpoints (`RequiresElevation`, as all `Admin` routes). Preview is read-only. Matching runs against the server's own library and only reveals items the administrator can see.
- **Later phases (each needs its own go-ahead):**
  - ~~9.5.2: a community template collection~~ done above, as a branch of this repository rather than a separate one, so the issue form, workflow and validator ship with the plugin's code.
  - 9.5.3 (not started; needs its own go-ahead): optional external metadata, opt-in and off by default, with its own decision record; no library data leaves the server without explicit consent.
- **Rejected:**
  - Reusing the backup export as the sharing format: it carries server-specific IDs and paths, and its restore overwrites by ID.
  - Matching by title and year automatically: wrong matches would be silent. Close titles are offered as suggestions for the administrator to confirm.
  - Replacing an existing franchise without a typed confirmation, or merging orders entry by entry: a template's orders are added whole or replace the franchise's, so the result is predictable and the preview can say exactly what changes.
  - ~~Downloading templates from inside the plugin~~: accepted for the community collection only, opt-in per click, read-only, checksummed and size-limited (see above).
  - Voting inside the plugin: it would need a GitHub token on every server or a vote service of our own, and anonymous server votes are trivial to stuff. Votes stay on GitHub, one per account.
  - Publishing submissions automatically once they pass the checks: the checks prove a template is well formed, not that its order is right or its name appropriate. A maintainer approves each one.
- **Rollback:** nothing is stored beyond the franchises written from templates, which are ordinary franchises (schema 2–4); a missing reference (no item) reads in earlier versions as a missing title. A replaced franchise can be restored with Undo or from its rolling backups.
