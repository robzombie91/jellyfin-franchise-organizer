# Targeted review handoff (for Opus)

Review the data-integrity and security code before GATE 2 (D-024). **Do not re-investigate the repository or Jellyfin beyond the files below.** Do not install anything.

## Context in five lines
- Plugin for Jellyfin 12.4. Franchise JSON is the source of truth; each franchise projects to one BoxSet it owns. Sources are series only.
- Hard rules: `CLAUDE.md`. Decisions: D-010…D-017 and D-021…D-028 in `DECISIONS.md`, all approved. Jellyfin facts: `FEASIBILITY.md` I1–I8, C9–C14.
- Media must never be modified. The only things the plugin may write: its own data folder, and BoxSets it owns.

## Files (under `src/Jellyfin.Plugin.FranchiseOrganizer/`)
| Area | Files |
|---|---|
| FranchiseStore, concurrency, recovery | `Storage/FranchiseStore.cs`, `Storage/ProjectionSwitch.cs`, `Model/FranchiseDocument.cs`, `Model/DocumentValidator.cs`, `Services/BackupService.cs`, `Services/FranchiseEditor.cs` |
| ReferenceResolver | `Resolution/ReferenceResolver.cs`, `Jellyfin/JellyfinLibraryGateway.cs` |
| Reconciler | `Reconciliation/*.cs`, `Jellyfin/ReconciliationTriggers.cs`, `PluginServiceRegistrator.cs` |
| CollectionProjector | `Projection/*.cs`, `Jellyfin/JellyfinCollectionGateway.cs`, `Jellyfin/FranchiseExternalId.cs` |
| Authentication and authorization | `Api/*.cs`, `Jellyfin/JellyfinUserLibrary.cs`, `Configuration/adminPage.html` |

Tests: `tests/Jellyfin.Plugin.FranchiseOrganizer.Tests/`; runtime: `research/phase0/phase2.py`, `phase3.py`.

## Potentially destructive operations (complete list)
| Operation | Where | Guard to verify |
|---|---|---|
| Delete BoxSet (`DeleteItem`, `DeleteFileLocation = true`, removes its folder) | `JellyfinCollectionGateway.DeleteAsync`, called by `CollectionProjector.DeleteAsync` and `CleanupOneAsync` | recorded ID **and** marker **and** directly inside the server collections folder (C10) |
| Create BoxSet (could take over an existing one, C9) | `JellyfinCollectionGateway.CreateAsync` | folder name holds the franchise ID; refuses an occupied path; projector refuses if any BoxSet has the marker |
| Remove members / rename | `CollectionProjector.SyncLockedAsync` | owned; removal only when every source resolves (D-022) |
| Recursive delete of a franchise's backup folder | `FranchiseStore.DeleteAsync` | after If-Match; main file then moved to `deleted/` |
| Move files to `quarantine/` | `FranchiseStore.Load`, `RestoreAsync` | only unparseable files; newer schema untouched |
| Delete `.*.tmp`, old backups, suspension flag | `FranchiseStore` constructor and `Write`, `ProjectionSwitch.Resume` | inside the plugin data folder only |

## Invariants to challenge
1. No path modifies a BoxSet without established ownership, including under interleaving of reconcile, edit, delete, cleanup and import.
2. Background work never overwrites newer user configuration (`SetCollectionIdAsync` mutates only the latest document, under the per-franchise lock).
3. No ambiguous or contradicted reference is ever selected, and no automatic path moves a reference to a different location (D-028). Check every use of `ResolveResult.Item` and `Candidates`.
4. Lock order is projector gate → store lock; the reconciler gate sits above both. Check for deadlock or a missed path.
5. A non-admin learns nothing about items they cannot see.

## Architectural question: automatic recovery of renames (D-028)
Today only the stored path proves continuity, so every rename or relocation of a series folder waits for approval. This was chosen over heuristics. Is a reliable automatic test worth its design cost?

| Option | What it could show | Why it is not implemented |
|---|---|---|
| Fingerprint per source (relative file names and sizes) | A moved folder keeps both | Schema v2 and extra queries; an exact copy matches too, and re-encoding during a move breaks it |
| Correlate `ItemRemoved` and `ItemAdded` within one scan | A copy that already existed raises no add | Lost while the plugin or server is down; a new copy added as the original goes looks identical |
| Record copies seen beside the original | Proves a candidate is **not** a rename | Negative evidence only; never proves that it is one |
| Keep approval, add a dashboard approve action | No inference at all | UI work not yet requested |

Related points to check:
- A different copy placed **at the stored path** with matching provider IDs is accepted, as the same location.
- The cached-ID step does not compare paths. It relies on the ID being a hash of the path (I1). With `EnableCaseSensitiveItemIds` off, paths differing only in case may share an ID. [HYP]
- Approval is the ordinary edit, so an administrator may point a source at any visible series, not only a listed candidate.

## Known limitations and open questions
1. Write verification re-reads the object Jellyfin has just changed in memory. A persistence failure that raises no error is only caught by a later reload and reconcile.
2. Approval has no dashboard control; it needs an API call. Remapping a media mount, or importing onto a server with different paths, needs one approval per source (edits can approve all sources of a franchise at once).
3. A crash between Jellyfin creating the collection folder and creating the item could leave an unmarked BoxSet at the recorded ID, giving a permanent Conflict until deleted by hand. [HYP]
4. Browse requests by any user can trigger quarantine and restore, because `Load` repairs on read. A newer-schema file returns 409 to anyone who knows its ID.
5. Administrators see stored titles and paths of unresolved sources regardless of their library access; export contains all of them.
6. Recording a collection ID bumps the revision, so a concurrent admin edit gets 412.
7. Collections kept by deleting a franchise without `deleteCollection` are unrecorded afterwards; cleanup does not remove them.
8. One global projector gate: a hung Jellyfin collection write blocks all projection, edits' sync, delete and cleanup.
9. Directories are not fsynced. One server process is assumed. Hand edits are unlocked, and a hand-deleted franchise file is restored from backup.
10. `ItemUpdated` is not watched; re-identification is picked up by scans, the daily task or a manual run.
11. Episode references do not resolve (D-023).

## Test results
Final build, 2026-11-30 (includes D-028): `./build.sh` 111 unit tests passed (three consecutive runs), 0 warnings. `research/phase0/run_all.sh`, one clean run: Phase 3 runtime 105/105, Phase 2 regression 65/65, admin page 10/10, Phase 1 web and API checks 18/18 plus the browser probe.

SG-9 evidence: unit tests in `ReferenceResolverTests` and `ReconcilerTests`; runtime sections "renamed and relocated series" and "SG-9 an independent copy" in `phase3.py`.

An earlier run on this build stopped near the end of Phase 3 on a name clash in the test script; the script was fixed and every suite rerun.

What the runtime run did **not** prove:
- Interrupted creation: five `SIGKILL` trials converged and two cut the request off, but none is known to have hit between recording and creating. That window is covered by unit tests only.
- `LocationUnavailable`: Jellyfin kept the items of an absent or empty library (C14), so the reason is unit-tested only.
- A silently lost collection write: simulated by removing members through the API; the immediate read-back retry is unit-tested only. A real failure (read-only collections folder) was tested.
- A new ID at an unchanged path (server-side ID change) is unit-tested only.

## Wanted from the review
Findings ranked by severity, each with a concrete failure scenario; a go or no-go for a limited supervised production install; an answer to the architectural question, and any change needed to D-025…D-028.
