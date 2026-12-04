# Phase 9.1 targeted architecture review (Opus 5.5, 2026-12-04)

Scope: branch `phase-9.1-admin-workspace` at checkpoint `9552d6e`, read only. I compiled nothing, ran no tests and changed no code. Basis: `OPUS_REVIEW_PROMPT_PHASE9.md` and `PHASE_9_DESIGN.md`, with the six 9.0b recommendations now approved. **Confirmed** means verified in this branch's source [SRC]. **Theoretical** means a risk that depends on conditions not yet observed.

No Critical findings. The design boundaries hold:
- Writes are admin-only (`RequiresElevation` on `AdminController`).
- Artwork is never uploaded or written.
- Read paths only use a chosen image if the item is among the **caller's visible members**, so other users' items cannot leak through artwork.
- Ambiguous and replacement-candidate sources (`Item` null) cannot be chosen as artwork.

## High

**H1. An unreadable `settings.json` is silently overwritten with empty settings (confirmed, pre-existing; this branch puts more data at risk).**
- Where: `FranchiseSettings.Load` catches `JsonException`/`IOException`, resets every map to empty, and leaves the file in place. The next `Save()` writes the empty state over it.
- Effect: one bad parse loses every franchise's hiding, card visibility, description, display libraries, and now sort name and artwork.
- Correction:
  - On a parse failure, copy the file to `settings.json.unreadable-<timestamp>`.
  - Mark the instance read-only: setters throw a `FranchiseError` that maps to 503/409.
  - Surface the state in Health and the workspace.
  - Add a unit test.

## Medium

**M1. A Presentation PUT can be applied partially (confirmed, introduced on the read/write path this branch extends).**
- Where: `SetPresentation` validates the artwork and display libraries first. It then calls `SetShowInLibrary`, `SetHideOriginals`, `SetDescription` and `SetDisplayLibraries`, each saving separately. Only after those does `SetSortName` check its length (more than 200 characters throws).
- Effect: a request with an over-long sort name returns 400, but the switches, description and libraries are already saved. One PUT also costs up to six atomic file writes, and they are not atomic as a group.
- Correction: validate every field (description length, sort-name length and characters, artwork, libraries) before any write. Add `FranchiseSettings.Update(id, Action<Editor>)`, which applies all changes under the gate and saves once.

**M2. No concurrency control on Presentation, and the workspace always sends every field (confirmed).**
- Where: `workspace.js:87-90` PUTs `ShowInLibrary`, `HideOriginals`, `Description`, `SortName` and `ArtworkChosen: true` with both artwork IDs on every save. The Presentation routes have no ETag.
- Effect: with two tabs or two admins, the last writer silently reverts the other's changes, including Hide originals, which changes users' libraries. The "null leaves it as it is" contract exists, but the client never uses it.
- Correction, preferred first:
  - **(a)** Add a per-franchise settings stamp: a hash of that franchise's settings entries. Return it as the `ETag` on GET Presentation, require `If-Match` on PUT, and reuse the existing 412 flow and the "reload and re-apply my draft" banner.
  - **(b)** Minimum: the workspace sends only changed fields (null elsewhere), and `ArtworkChosen` only when artwork changed.

**M3. Rolling back loses the new fields, and there is no forward compatibility (confirmed).**
- Where: in 0.3.2.2 the `Content` record has four fields. System.Text.Json skips unknown properties when reading, so rollback starts cleanly. The first settings write by 0.3.2.2 (any Presentation or Hiding toggle) then drops `sortNames` and `artwork`. This branch's own `Content` will drop whatever 0.4.1+ adds in the same way.
- What does work: settings without the new fields round-trip byte-identically (the JsonIgnore-when-null test).
- Correction:
  - Add `[JsonExtensionData] Dictionary<string, JsonElement>? Extra` to `Content` and carry it through `Save()`, so 0.4.0+ preserves fields from later versions.
  - Have the upgrade script back up `settings.json` alongside the franchise documents.
  - Document in the 0.4.0 notes that rolling back to 0.3.2.2 forgets sort names and artwork choices. Nothing else is lost; it is cosmetic.

**M4. Artwork references stored as raw item IDs go stale when a file is renamed or moved (confirmed behaviour, theoretical impact).**
- Where: item ID = MD5(type + path), which changes on rename or move (I1–I3), and the Reconciler re-resolves the source to a new ID.
- What already works: reads fall back to automatic artwork, so nothing breaks or leaks.
- Effect:
  - The stale ID stays in `settings.json` forever.
  - GET Presentation returns it, so the Appearance tab shows a selection that matches no member.
  - Nothing warns, unlike missing display libraries.
- Correction, while keeping the approved "item ID plus image type" decision for the API:
  - **Store `SourceId` + slot** instead of the item ID. `SourceId` is the plugin's stable per-source key, and resolving it at read time follows renames for free.
  - The API can keep accepting and returning item IDs, mapped through the resolver.
  - If you keep raw IDs instead: return a `Warning` from GET Presentation when the choice is no longer a resolved member, and clear it on the next save.

## Low

- **L1. Custom sort-name key mismatch (confirmed).**
  - Where: `library.js:119` passes `entry.SortName` to `placement()`, which applies `keyOf()` and drops a leading "the/a/an". Neighbours' keys come from `sortKeyOf()`, which keeps the SortName verbatim, as Jellyfin does for a forced sort name.
  - Effect: a custom sort name starting with an article is placed as if the article were not there.
  - Correction: let `placement()` take a precomputed key and pass `sortKeyOf(entry.SortName, entry.Name)`. Add a test in `tests/web/order.test.mjs`.
- **L2. Sort-name input is barely validated.** Control characters and newlines are accepted. Reject `char.IsControl` and normalise whitespace. Rendering is safe, because `h()` sets text, not HTML.
- **L3. Episode sources can be chosen as poster or backdrop.** A 16:9 episode thumbnail then becomes the poster. Restrict artwork choices to Series and Movie members, or at least label the choice in the UI.
- **L4. Settings are not cleaned up when a franchise is deleted (pre-existing).** Description, sort name and artwork entries stay behind, keyed by franchise ID. They are harmless unless an import reuses the ID. Clear them in the delete path, after the `If-Match` delete succeeds.
- **L5. `FranchiseNavSummary.ImageItemId` documentation is wrong.** It says "chosen poster, else first resolved member", but the code uses chosen poster, then the collection, then the first member with an image.
- **L6. `Summaries` re-resolves every source of every franchise on each call.** That is fine at the current scale (a handful of franchises). Revisit if franchise count reaches the hundreds.

## No finding

- **Route precedence:** the literal `Summaries` route beats `{id}`, so the two do not conflict.
- **`workspace.js` delivery:** it is served through the public client allow-list, which `editor.js` already is. It contains no secrets.
- **Rename and Delete:** both send the document `If-Match`. Rename keeps sources by `SourceId` (`SourceInput(SourceId, null)` = keep).

## Draft preview endpoint (not implemented on this branch; design guidance for 9.2)

- **Route:** `POST Admin/Franchises/{id}/Views/{viewId}/Preview?startIndex&limit`. Admin only, user session required (an API key gets 400, as the Timeline API does).
- **Input:** the body is the draft view's node list, not a whole document.
  - Validate it with the same `ViewEditor` rules: groups hold only ItemNodes, anchors refer to member episodes.
  - Every referenced item must be a resolved member. Reject foreign IDs, because Jellyfin's `Ids` lookup ignores library restrictions (known limitation).
- **Execution:**
  - Build the timeline from an in-memory clone with the existing `TimelineEngine`. Never touch `FranchiseStore`.
  - Page with the existing `InternalItemsQuery`. Cap `limit` at 200.
  - Cap node count, using the existing view limits.
  - Accept a `CancellationToken`, and allow at most 2 concurrent previews per server (SemaphoreSlim).
  - The client debounces requests by about 300 ms.
- **Response:**
  - Echo the stored document's ETag, so the UI can flag "the saved franchise changed since your draft".
  - Return per-entry "why here" data (date source, anchor) so the client renders it without extra calls.

## Tests to add with the corrections (targeted)

- `SetPresentation`:
  - a rejected request writes nothing (M1)
  - a stale `If-Match` gets 412 (M2)
- `Content` preserves unknown fields (M3).
- Artwork:
  - a non-member gets 400
  - after the member is re-resolved, it still points at that member (M4)
- An unreadable settings file is preserved and blocks writes (H1).
- `LibraryEntries`: a chosen poster that the user cannot see falls back.
- Web: placement with a custom sort name that starts with an article (L1).

## Recommended order

1. Run `./build.sh` (Docker access is needed first).
2. Fix H1, M1, M2 and M3, plus L1 and L5. All are small and local to `FranchiseSettings`, `AdminController` and `workspace.js`.
3. Decide M4 (`SourceId` storage is recommended). It changes the stored format, so it should land before anything is committed to `master` or released.
4. Run the targeted tests above, then the isolated-instance browser check.
