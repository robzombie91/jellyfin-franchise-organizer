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
