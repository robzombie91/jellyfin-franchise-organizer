# Pre-production code review (through Phase 3)

**Reviewer:** Opus 5.5, 2026-11-30. **Scope:** `REVIEW_OPUS.md` (files, invariants, destructive operations). **Method:** source reading of the scoped files, plus two targeted checks of Jellyfin 12.4 source. No tests were run, nothing was installed, no code was changed. Paths are under `src/Jellyfin.Plugin.FranchiseOrganizer/`. Line numbers refer to commit `0b248c2`.

## Verdict
**Approved after specified corrections:** R-1 to R-3 below, then supervised production testing. No Critical or High findings. No path was found that modifies media, modifies a collection without established ownership, or exposes hidden items to a non-admin.

## Remediation status (Sonnet 5.5, 2026-11-30)
The findings below are as originally written; line numbers refer to `0b248c2`.

| Item | Findings | Status | Commit and evidence |
|---|---|---|---|
| R-1 | M-1, L-5 | **Resolved** | `56b9c2f`; unit tests |
| R-2 | M-2 | **Resolved** for the plugin's own check (D-029); a real hung mount is untested at runtime | `11fad70`; unit tests |
| R-3 | M-4 | **Resolved** after the N-1 correction | `first_collection.py`: 106 passed |
| R-3 | L-1 | **Partly resolved:** mismatch is logged and an unmarked result is never recorded. A mismatch plus an interruption still needs manual repair | unit tests |
| — | L-6 | **Resolved:** marker conflict tested at runtime | `first_collection.py` `api` |
| — | N-1 | **Resolved** (option A, D-031): detected and reported; a library scan is still needed | unit and runtime tests |
| R-4 | L-2 | Deferred (D-030) | |
| R-5 | M-3, M-5, L-3, L-4 | Deferred (D-030) | |

### N-1 resolution (2026-11-30)
Option A is implemented (D-031). The state has two variants, both reproduced and both passing: the library item is missing, or it exists but is not linked to the collections folder. The first correction tested only path containment; a full runtime run caught it reporting InSync for the second variant, and detection now mirrors Jellyfin's listing rule. The original description follows.

### N-1 · Medium · Confirmed (runtime) · Interrupted first-collection setup leaves the collection hidden while reported InSync
- **Where:** projection status in `Projection/CollectionProjector.cs`; cause is Jellyfin's registration of the Collections library (C15).
- **Trigger:** the server is killed about 0.15 s into creating the first collection the server has ever had. Reproduced in every run at that delay, not at 0.05 s or 0.4 s.
- **Consequence:** ownership and membership are correct and nothing is lost, but the collection and the Collections library are not shown until a library scan. Restarts do not help. The plugin reports InSync.
- **Cannot occur** on a server where the Collections library is already registered.
- **Options (not implemented; R-3 says stop and report):** (a) report it in diagnostics and ask for a library scan, no new side effects; (b) additionally call `ILibraryManager.ValidateTopLibraryFolders`, a server maintenance call that needs its own review and test; (c) accept, with the production precondition that a Collections library already exists.
- **Regression test:** the `kill:0.15` scenario, currently failing by design.

## Verdict after remediation
R-1, R-2 and R-3 are complete and N-1 is resolved. **The review's condition for supervised production testing is met.** Installation still needs the user's explicit permission (D-024).

The N-1 change was made after the review and has not had a separate review. It adds one read-only exposure test and one status.

Checklist for the supervised test:
1. Export the franchise configuration first; start with one franchise.
2. Take read-only checksums of that franchise's NFO files before and after. Test libraries had metadata savers off and media mounted read-only, so behaviour with an NFO saver enabled is unverified (by source, the plugin writes only to collections).
3. Confirm the status is InSync (if "Library scan required", run "Scan All Libraries") and that the log shows no Conflict, Failed or planned-ID mismatch.
4. Know the rollback: dashboard cleanup, then remove the plugin folder and restart.

## Invariants checked
| Invariant | Result |
|---|---|
| No BoxSet modified without ownership | **Holds.** Every write goes through `CollectionProjector`, behind `Owns()` (`Projection/CollectionProjector.cs:237`), which requires the recorded ID, the marker and the managed folder. Deletion re-checks the managed folder (`Jellyfin/JellyfinCollectionGateway.cs:104`, `:137`). |
| Background work never overwrites newer configuration | **Holds** for stored data: the reconciler writes only `SetCollectionIdAsync`, under the store lock on the latest document. See M-3 for a transient effect on collections. |
| No ambiguous or contradicted match is selected; no automatic move to another path | **Holds.** See M-1 for an over-conservative case. |
| Lock order without cycles | **Holds.** Reconciler gate, then projector gate, then per-franchise store lock. `FranchiseStore.UpdateAsync` never takes the projector gate. |
| Non-admins learn nothing about invisible items | **Holds.** All browse paths re-check visibility as the caller (`Api/FranchisesController.cs:48-49`, `Jellyfin/JellyfinUserLibrary.cs:35`). L-2 notes minor side channels. |
| Atomic, recoverable writes | **Holds.** Temp file, fsync, `File.Move` (`Storage/FranchiseStore.cs:225`), validation on load, quarantine and restore (`:294-326`). Directory fsync is missing (known). |

Two concerns were checked against Jellyfin source and **dismissed**:
- The ownership-marker lookup (`FindByMarker`) works with a custom key. Provider matching is a generic `key:value` predicate (`JellyfinQueryHelperExtensions.WhereProviderMatch`).
- Creating the first collection calls `AddVirtualFolder(..., refreshLibrary: true)`, which starts a scan in the background without awaiting it. Calling it from a post-scan task therefore cannot deadlock. Behaviour is untested; see M-4.

## Findings

### Medium

**M-1 · Confirmed (source) · The original at its stored path is reported Ambiguous when another copy exists and the item ID changed**
- **Where:** `Resolution/ReferenceResolver.cs:59`, `:74`, `:81`.
- **Defect:** `matches.Count != 1` returns Ambiguous before the stored-path rule is applied. If the cached ID no longer exists but the original is still at its stored path, it is found only through provider IDs. Any other copy then makes the result Ambiguous, although D-028 says an item at the stored path is the same media.
- **Trigger:** the item ID changes without a path change (for example `EnableCaseSensitiveItemIds` toggled, a type-name change after an upgrade, or a database rebuild) while a copy with the same provider IDs exists elsewhere.
- **Consequence:** the source is hidden and frozen until an administrator acts. No wrong substitution, no data loss.
- **Fix:** among verified provider-ID matches, if exactly one is at the stored path, return it. Otherwise keep the current behaviour.
- **Test:** a reference whose cached ID is gone, with an original at the stored path and a copy elsewhere, resolves to the original. Two items at the stored path remain Ambiguous.

**M-2 · Theoretical · A hung media mount can block all projection**
- **Where:** `Jellyfin/JellyfinLibraryGateway.cs:67`, called from `CollectionProjector.Reason()` inside the global projector gate.
- **Defect:** `Directory.EnumerateFileSystemEntries` on an unresponsive network or FUSE mount (an unavailable-media scenario in scope) can block indefinitely while the gate is held.
- **Consequence:** reconciliation, and the sync after every admin edit, delete or cleanup, hang until the mount recovers. Configuration is not damaged.
- **Fix:** compute diagnostics outside the gate, and bound the probe (a task with a short timeout, treating a timeout as `LocationUnavailable`), or cache it per run and per location.
- **Test:** a fake gateway whose probe never returns. Sync and `DeleteAsync` must still complete within the timeout.

**M-3 · Confirmed (source), transient · A sync can project a document that was edited during the sync**
- **Where:** `Projection/CollectionProjector.cs:135-140`.
- **Defect:** the document is read under the store lock, which is released before the Jellyfin writes. An admin edit committed in between is projected only by the following sync.
- **Consequence:** for a few seconds the collection can show the old name or member set. The edit's own sync is queued on the gate and corrects it. Stored data is never affected. Removal follows the old desired set, which never removes a member the new set requires.
- **Fix (optional):** re-read the document after the writes and loop once if the revision changed.
- **Test:** existing `UserEditDuringReconciliationIsNotOverwritten` covers the final state. Add an assertion that no rename to a stale name persists after both syncs.

**M-4 · Test gap · The plugin has never created the first collection on a server**
- **Where:** `Jellyfin/JellyfinCollectionGateway.cs:63-75`. Both runtime suites create a user collection first (`phase2.py`, `phase3.py` setup).
- **Risk:** creating the first collection adds the Collections library and starts a scan (C13). From the startup task or the post-scan task, that scan may cancel or requeue the running one, and adds can be lost (C13). Production may have no collections.
- **Fix:** none expected; delayed verification should converge. Confirm it.
- **Test:** on a fresh instance with no collections, import a franchise while the server is stopped, start it, and expect exactly one owned collection with the right members after `settle()`. Repeat with creation through the post-scan task.

**M-5 · Theoretical · Write verification reads the object Jellyfin has just changed in memory**
- **Where:** `Projection/CollectionProjector.cs:348`, `Jellyfin/JellyfinCollectionGateway.cs:146`.
- **Defect:** `Get()` returns the cached `BoxSet` that `AddToCollectionAsync` mutated, so the read-back succeeds even if the change is later overwritten by a concurrent scan's save (the probable C13 mechanism). This is known limitation 1.
- **Consequence:** a lost write is caught only by a later trigger: the post-scan task (normally the scan that caused it), delayed verification, or the daily task. Membership is incomplete until then. Never destructive.
- **Fix:** acceptable for supervised testing. Later, verify against persisted state through a query that bypasses the item cache, once the right Jellyfin API is confirmed in source.
- **Test:** runtime: add members during a forced collections-folder scan and assert convergence within one post-scan run.

### Low
- **L-1 · Theoretical · Planned and actual collection IDs could differ on another path layout.** `CollectionProjector.cs:313-315` records `PlannedId` before creating. If the server's collections folder path differs in form from `GetFullPath(DataPath/collections)` (for example a symlink or trailing separator), the IDs differ. A crash between create and the second record then leaves a marked, unrecorded collection, giving a permanent Conflict. Verified equal only in the Docker layout. **Fix:** log an error when `created != planned`, and check it on the first production sync. **Test:** unit test with a gateway whose planned ID differs, then interrupt.
- **L-2 · Confirmed · Read requests repair storage, and newer-schema files return 409.** `Storage/FranchiseStore.cs:139`, `:294-326`. Any authenticated user's GET can quarantine and restore files. A future-schema franchise answers 409 instead of 404, revealing existence of an ID. **Fix:** map newer-schema to 404 for non-admin routes. Consider repairing only from the reconciler and admin routes.
- **L-3 · Confirmed · Browse list cost grows with franchises × sources.** `Api/FranchisesController.cs:48-49` resolves every source of every franchise per request. Broken references add provider-ID queries per request. Acceptable at personal scale. **Fix:** cache resolutions per reconcile run.
- **L-4 · Confirmed · A failed backup write is only logged.** `Storage/FranchiseStore.cs:288`. A later restore can roll back by one revision silently. **Fix:** surface in the reconciliation status.
- **L-5 · Theoretical · The cached-ID step does not compare paths.** `Resolution/ReferenceResolver.cs:59` relies on the ID being a hash of the path (I1). With case-insensitive IDs, a path differing in case is accepted as the stored path. **Fix:** require `IsAtStoredPath` for the cached item too (case-sensitive), or document the dependency. **Test:** cached item with a different path is not auto-accepted.
- **L-6 · Test gap · The marker-conflict path has no runtime test.** `FindByMarker` returning a non-recorded collection is unit-tested only.

### Informational
- **I-1:** approval accepts any visible series, not only a listed candidate (`Services/FranchiseEditor.cs:73`). Consistent with D-028; a dashboard control should offer candidates.
- **I-2:** import validates structure only (`Services/BackupService.cs:91`) and does not apply the 100-source editor limit. Admin-only.
- **I-3:** destructive operations match the list in `REVIEW_OPUS.md`; no others were found in the scoped files.

## Remaining review areas
None in scope. Not reviewed: Jellyfin-side persistence internals behind M-5, and `adminPage.html` beyond its use of `textContent`.

## Remediation handoff (Sonnet 5.5)
Do these in order. Run `./build.sh` after each step, and `research/phase0/run_all.sh` once at the end. Do not install on production.

| # | Required before supervised testing | Finding | Work |
|---|---|---|---|
| R-1 | yes | M-1, L-5 | Resolver: prefer the single verified match at the stored path; require the stored path for the cached item. Unit tests as listed. Update D-028 wording if needed. |
| R-2 | yes | M-2 | Bound the location probe with a timeout and move it out of the projector gate. Unit test with a hanging probe. |
| R-3 | yes | M-4, L-1 | Add the first-collection runtime scenario to `phase3.py` (fresh instance, no prior collection). Log an error when the planned and created IDs differ. If the scenario fails, stop and report. |
| R-4 | no | L-2 | Newer-schema franchises return 404 on browse routes. |
| R-5 | no | M-3, M-5, L-3, L-4, L-6 | Defer to Phase 4 or later; record in `HANDOFF.md`. |

**Supervised production test, after R-1 to R-3:** export first, keep projection to one franchise, and confirm the Phase 3 log shows no Conflict or Failed status.

---

# Phase 4–5 targeted review

**Reviewer:** Opus 5.5, 2026-12-01. **Scope:** commits `aa827bc`, `f3cde63`, `5fcae95` and `dbc36ad` only: ordering, anchors, multi-episode files, duplicates, paging, caching, access, schema migration and rollback, and the Next endpoint. **Method:** source reading only. No tests or runtime checks were run and no code was changed. Paths are under `src/Jellyfin.Plugin.FranchiseOrganizer/`. Line numbers refer to `dbc36ad`.

**Identifiers:** findings from this review carry the prefix `P5-` (for example `P5-M-3`). They are separate from the unprefixed findings of the review above (for example `M-3`, `L-2`), which keep their meaning.

**Verification status:** *Confirmed (source)* = the defect was traced in the code; nothing here was run. *Hypothetical* = the code path exists but needs a particular library state. *Design limit* = behaves as written, but the behaviour is a risk.

## Verdict
1 High, 6 Medium and 7 Low findings. Before Phase 6, fix P5-H-1, P5-M-4, P5-M-6, P5-M-2, P5-M-3 and P5-L-1 (gate P5-G below). The rest can be scheduled later.

## Findings

### High

**P5-H-1 · Confirmed (source) · Seasons numbered by year break ordering, and an admin cannot correct it**
- **Where:** `Views/TimelineEngine.cs:117` (`Offset = key / 1000m`); `Views/ViewBrowser.cs:291`; `Model/DocumentValidator.cs:65,66,73,87` cap season keys at 999.
- **Defect:** season 2019 gets an offset of 2.019, which crosses into later nodes' positions. A series at node 0 with seasons 2019 and 2020 sorts after the items at nodes 1 and 2, in both the manual timeline and the flat sections. Because the validator rejects seasons above 999, season nodes, anchors and overrides cannot refer to these seasons, so an admin cannot fix the order.
- **Correction:** stop folding the season into the decimal rank. Compare `(position or node index, node index, season order, …)` as a tuple, where season order is the season's place in the sorted list of seasons. Keep `Position` as "node index plus a fraction". Raise the validator's season range (for example to 9999). Test with seasons 2019 and 2020.

### Medium

**P5-M-1 · Confirmed (source) · An anchor before an episode inside a multi-episode file lands after that file**
- **Where:** `Views/TimelineEngine.cs:47,196,262`; `Jellyfin/JellyfinUserLibrary.cs:93`. `EpisodeKey` has no `IndexNumberEnd`.
- **Defect:** with a file covering E5–E6, an anchor "before E6" gets Sub 11 and the file gets Sub 10, so the anchored item plays after E6. Entry overrides also cannot address E6.
- **Correction:** carry `IndexNumberEnd`. A "before N" anchor goes before the file whose range contains N; an "after N" anchor goes after that file. Test both placements.

**P5-M-2 · Confirmed (source) · Hiding a whole series is not applied consistently**
- **Where:** `Views/TimelineEngine.cs:188` treats an `(node, null)` hidden override as hiding every season. `Views/ViewBrowser.cs:326-328` (flat sections) and `:122` (`ItemsAsync`) match only an exact key.
- **Defect:** the editor accepts `(series, null, Hidden)`. The grouped presentation and the timeline then hide the series; the flat presentation and the season item lists still show it.
- **Correction:** one shared `IsHidden(view, node, season)` helper, used in all three places.

**P5-M-3 · Confirmed (source) · Anchored items can disappear from sections, or be hidden wrongly**
- **Where:** `Views/ViewBrowser.cs:304`; `Views/TimelineEngine.cs:276-290` (`Host`).
- **Defect:** `Host` ignores the user's visibility, whether the season exists, and hidden state. It returns the first series node even when that series hides the season and a later season node shows it.
- **Consequences:** a user who can see the movie library but not the series library gets the movie in the timeline but in no section. An anchor to a season that does not exist (removed or renumbered) leaves the item in no section. An item can be hidden even though its season is visible through another node.
- **Correction:** choose the host per user: the first node that is visible to them, shows that season (not hidden) and whose season exists; otherwise the item keeps its own place. Use the same rule in the timeline and section builders.

**P5-M-4 · Confirmed path (source), hypothetical frequency · Files migrate to schema 3 without an edit, which weakens rollback**
- **Where:** `Storage/FranchiseStore.cs:269,276` sets the current schema on every write. That includes `SetCollectionIdAsync` (`:170-175`), called by `Projection/CollectionProjector.cs:393-396` when a collection is created or recreated, and `RestoreAsync` (`:132`), used by backup import.
- **Defect:** contradicts D-032 and D-033 ("migrate on their first edit"). If the reconciler recreates a deleted collection after the upgrade, a schema 1 franchise becomes schema 3 and 0.1.0.0 can no longer read it. The D-033 downgrade recipe ("restore the v1 backup") also fails through import, which writes schema 3; only copying the file by hand works.
- **Correction:** `SetCollectionIdAsync` and `RestoreAsync` keep the document's version; better, `Write` stamps the lowest schema the content needs. Add tests and correct the D-033 wording.

**P5-M-5 · Hypothetical · Keys for unnumbered seasons depend on position**
- **Where:** `Views/TimelineEngine.cs:102-112` (`SeasonKeys`) numbers unnumbered seasons -1, -2, … in Jellyfin's order.
- **Defect:** if a new unnumbered season appears, or the seasons' sort names change, every season node, anchor, section override and entry override with a negative key silently points to a different season.
- **Correction:** store an identity for unnumbered seasons (provider IDs, path or name), or refuse negative keys for anchors and overrides and document the limit.

**P5-M-6 · Hypothetical, by design · Pages can shift during edits**
- **Where:** `Views/ViewBrowser.cs:100-106,157-161`; `Api/Contracts.cs:14` (`Page<T>` carries no revision).
- **Defect:** every page is rebuilt from the latest document and library. An edit or scan between page requests skips or repeats entries, and the `Index` returned by Next goes stale.
- **Correction:** return a `Revision` (document revision plus library-index version) on Sections, Timeline and Next responses. Accept an optional `ifRevision` and answer 412, or return a `stale` flag, so the client reloads.

### Low

- **P5-L-1 · Confirmed (source) · Next can return an entry with no item.** `Views/ViewBrowser.cs:174`: `d.Item?.UserData?.Played != true` is true when `Item` is null (item removed, or access changed after the index was cached). Timeline pages likewise send null-item entries that still show the item's season, episode and date. **Correction:** require `d.Item is { } i && i.UserData?.Played != true`; leave null-item entries out of Timeline pages.
- **P5-L-2 · Confirmed (source) · The episode index cache ignores permission changes.** `Jellyfin/JellyfinUserLibrary.cs:32-41` invalidates only on item events. Series access is re-checked live (`:77`), so the gap is limited to episode-level rating or tag blocks, for up to 10 minutes (and it causes P5-L-1). Any item update invalidates every user's cache, which costs performance during scans. **Correction:** drop a user's entries when the account is updated (check that `IUserManager.OnUserUpdated` exists in 12.4 [HYP]).
- **P5-L-3 · Confirmed (source) · Ties between episodes are ordered by item ID.** `Views/TimelineEngine.cs:148-150,196`: unnumbered and same-numbered episodes tie and are then ordered by an MD5 of the path, unlike Jellyfin's sort-name order in sections, and the order flips after a rename. **Correction:** break ties first by the episode's position in the already-sorted index query.
- **P5-L-4 · Design limit · Entry overrides are keyed by episode number.** Same-numbered episodes collide, unnumbered episodes cannot be addressed (`Model/DocumentValidator.cs:87`), and renumbering moves an override (a "hide" can hide the wrong episode). **Correction:** document in D-033, or key by item identity.
- **P5-L-5 · Confirmed (source), partly hypothetical · Duplicates are detected by source ID only.** `Services/ViewEditor.cs:333-339` compares source IDs and `:374` matches only `LastItemId`. If `LastItemId` is stale after a rename (unverified whether the reconciler updates it), the same item can be added as a second source; the timeline removes the duplicate (`Views/TimelineEngine.cs:137`), sections do not. `Views/ViewBrowser.cs:246` returns duplicate-free lists only for seasons that hold an anchored item. **Correction:** compare resolved item IDs; make sections either always remove duplicates or never.
- **P5-L-6 · Confirmed (source) · Missing dates are inherited per node, not per series.** `Views/TimelineEngine.cs:295`: a series split across season nodes inherits within each season only. **Correction:** group by the series item, or amend D-033.
- **P5-L-7 · Confirmed (source) · Partial anchor fields are ignored without an error.** `Services/ViewEditor.cs:213`: `AnchorSeason` or `AnchorPlacement` without a series or episode is dropped silently. **Correction:** reject partial anchors.

### Not verified
- **P5-Q-1:** whether an anchor-only series source (kept by `Services/ViewEditor.cs:122`) is added to the collection by the projector.

### Checked and holds
The order is fully deterministic. Decimal positions compare correctly. Hidden entries are excluded before duplicates are removed. Admin writes require `If-Match` and are validated. Schema 1 and 2 files load with the right defaults. Browse access is checked per item for the requesting user.

## Effect on Phase 6
- **P5-M-6** must be fixed before the web UI pages through results. **P5-M-2, P5-M-3 and P5-L-1** become visible once the UI shows sections and the timeline side by side.
- **Hiding original members (approved Phase 6 requirement):** store the switch in plugin configuration, not in franchise documents, so turning it off or rolling back needs no schema change. Fix **P5-M-4** first either way.
- **Earlier L-3** (resolution cost) becomes material: hiding originals puts member lookups on busy library-listing paths, and `Views/ViewBrowser.cs:237-238` already resolves sources repeatedly within each request. Phase 6 needs a resolved-member cache maintained by the reconciler.
- **Earlier L-2** (newer-schema files answer 409) matters for any rollback that involves hiding; map it to 404 for non-admins.
- **Earlier M-3** is unaffected. **P5-H-1** does not block Phase 6 but decides whether the UI shows a correct order.

## Remediation gate P5-G

| Item | Findings | Before Phase 6 | Status |
|---|---|---|---|
| P5-R-1 | P5-H-1 | yes | Done (see remediation below) |
| P5-R-2 | P5-M-4 | yes | Done |
| P5-R-3 | P5-M-6 | yes | Done |
| P5-R-4 | P5-M-2, P5-M-3 | yes | Done |
| P5-R-5 | P5-L-1 | yes | Done |
| P5-R-6 | P5-Q-1 (check only) | yes | Done: confirmed and fixed |
| P5-R-7 | P5-M-1, P5-M-5, P5-L-2 to P5-L-7 | no, schedule | Done early (P5-L-4 documented only) |

Each correction needs unit tests, and runtime checks in the isolated instance where Jellyfin behaviour is involved (P5-H-1, P5-M-1, P5-M-4). Production stays on 0.1.0.0.

---

# Remediation of the Phase 4–5 review (Sonnet 5.5, 2026-12-01)

Decision: D-034. Evidence kinds are kept apart: **Review** = what Opus found by reading source (above); **Unit** = xUnit regression test in `RemediationTests.cs` (or the amended older tests); **Runtime** = `research/phase0/run_phase5r.sh` (31 checks) in the isolated instance, [RUN]. None of the review findings had been reproduced at runtime before the fix, and the regression tests were written alongside the corrections, not run against the old code first; the old behaviour is therefore established by the review's source reading only. Identifiers keep the `P5-` prefix; the unprefixed `L-4`, `M-3`, `L-2`, `L-3` of the earlier review are unchanged and still deferred (D-030).

| Finding | Resolution | Unit | Runtime |
|---|---|---|---|
| P5-H-1 | Season order compared as a number, not a decimal fraction; season range raised to 9999 for nodes, anchors and both override kinds | `SeasonsNumberedByYear…` (manual and chronological), `SeasonOrderIsStructured…`, `YearNumberedSeasonsOrder…` | seasons 2019 and 2020: flat order, timeline, anchor, section and entry overrides, season node |
| P5-M-1 | `EpisodeKey` carries `IndexNumberEnd`; anchors and overrides address the file by range | `AnchorsAroundAMultiEpisodeFile…`, `AnOverrideOnAnyNumber…` | Jellyfin reads `S01E05-E06` as 5–6; before 6 and after 6 land around the file; override on 6 hides it |
| P5-M-2 | One `ViewContext.IsHidden` for flat, grouped, item lists, group children, timeline | `SectionHiddenWithoutASeason…`, `HidingAWholeSeries…`, `HiddenGroupChildren…` | whole-series hide in all four places |
| P5-M-3 | `ViewContext.Host`: first visible, existing, not-hidden node per user; otherwise the item keeps its place | `HostIsChosenPerUser…`, `AnItemAnchoredToA…` (3 tests), `ItemsWithoutAnEligibleHost…` | missing season; user without the series library |
| P5-M-4 | Store stamps the lowest schema the content needs and omits schema-3-only members below 3; D-032/D-033 text corrected | `RecordingTheCollection…`, `ReconciliationRecreating…`, `ImportRestoresEach…`, `ARemovedFeatureLowers…`, `VersionOneFiles…`, `VersionTwoFiles…` | collection deleted and recreated, rename: schema 1 and no new members; adding an item: schema 2 |
| P5-M-5 | New references to unnumbered seasons are refused; existing ones load and can be cleared. Stable identities not implemented | `UnnumberedSeasonsCannotBeReferenced…` | 400 with reason |
| P5-M-6 | `Revision` on Sections and Timeline (document revision plus library-index state); `ifRevision` → 412; Next returns the revision | `APageFromBefore…`, `NextCarriesTheRevision…` | stale after an edit and after a policy change |
| P5-L-1 | Entries without an item are left out of Timeline pages and Next | `EntriesTheUserCanNoLongerSee…` | no null items after a policy change; Next has an item |
| P5-L-2 | Per-user index checked against an access fingerprint on every use; `OnUserUpdated` also invalidates. `OnUserUpdated` exists in 12.4 (installed assemblies); that a policy change raises it is **not** confirmed | not unit-testable (needs Jellyfin's `User`) | blocked-tag change effective on the next request |
| P5-L-3 | Index order breaks ties before the item ID | `EqualEpisodeNumbersKeepJellyfinsOrder…` | none (unit only) |
| P5-L-4 | Documented only (D-034) | none | none |
| P5-L-5 | Duplicates by resolved item; editor reuses and refuses; first node in view order wins everywhere | `ItemNodesForOneItem…`, `AHiddenFirstNode…`, `TwoSourcesForOneItem…` | none (unit only) |
| P5-L-6 | Date inheritance by series item across nodes | `MissingDatesAreInherited…` | none (unit only) |
| P5-L-7 | Partial anchors refused | `PartialAnchorsAreRejected…` | 400 |
| P5-Q-1 | **Confirmed by reading** the projector: every non-episode source was added, so an anchor-only series became a member. Fixed: anchor-only sources are resolved and reported but not added | `ASeriesThatIsOnlyAnAnchorTarget…`, `…AlsoListedStays…` | members are the listed series and movie only |

**Limits that remain:** the revision also changes during scans and whenever the reconciler records a collection ID (conservative); `TotalRecordCount` of a timeline counts entries before the access filter; the fingerprint covers the account settings listed in D-034, not every possible access input; sections do not de-duplicate episodes that two series nodes share; explicit season positions only reorder siblings if they are set on the siblings.

