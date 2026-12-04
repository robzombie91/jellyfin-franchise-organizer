# 0.3.2.2 (early beta)

Frontend-only fixes on top of 0.3.2.1; same data model, settings and API.

## What is in this beta
- Franchise creation from series **and movies**, including movie-only franchises.
- Franchise cards in library listings placed by **Jellyfin's own SortName order**, ascending and descending, once, across the pages of a paged library; a card at a page edge appears on exactly one page.
- Optional hiding of originals, in presentation only, on every page of the listing, with fail-open behaviour (if the franchise page cannot be shown, originals stay visible).
- Per-franchise display libraries; the editor keeps its search while you add members.

## Verified
xUnit (247), web unit tests (16) and browser tests of listing placement in a synthetic paged library, run in an isolated Jellyfin 12.4 instance; used on the author's production server with several franchises.

## Known limitations
- Placement at the top of page 2+ ignores active library filters (for example "Unplayed only"): the card then stays hidden rather than misplaced.
- A franchise card sorts by its own name (leading articles dropped); custom sort names are not supported yet.
- Other sort orders (date added, release date, random) show the card first on page 1.
- The sort direction is inferred from the listing, not read from Jellyfin Web's state.
- Needs the File Transformation plugin for the web UI. Tested with the stock web client; the mobile app works but some icons render incorrectly.
- Jellyfin 12.4 ignores a user's library restriction when items are fetched by id; the plugin only requests items already visible on the user's page and does not widen access.

## Files
`FranchiseOrganizer_0.3.2.2.zip` (DLL + meta.json) and `SHA256SUMS`.
