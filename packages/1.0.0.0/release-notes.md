Franchise Organizer 1.0.0.0 is the final release for Jellyfin 12.4.x. It includes everything from 0.7.5.1 plus the fixes from a final code review.

**Plugin**
- **A failed backup is shown on the admin page.** If a franchise is saved but its backup copy cannot be written (for example, the data folder is not writable), the reconciliation section names the franchise and the reason. The message clears after the next successful save.
- **An edit made while a collection is syncing is applied by that sync.** Before, the collection could show the old name or titles for a few seconds.
- **Templates:**
  - A title kept as missing is pinned to the item it first matches, so a second copy added later does not make it ambiguous.
  - Titles without TMDB, TVDB or IMDb IDs are no longer merged into one title when a template is added to a franchise.
  - A title that no viewing order uses is not added to the collection.
  - A template file with an unreadable version is refused with a reason instead of a server error.

**Community templates** (GitHub workflow only)
- Links and e-mail addresses are refused in submitted templates.
- A submission that repeats a published or waiting template is flagged for the maintainer.
- Each person can have at most 3 submissions waiting.
- Each check shows a version code. A change after a passing check is announced, and only the checked version can be published.

Compatibility: no storage changes from 0.7.5.x or 0.7.4.x. Other Jellyfin clients than the web client are tested by the community; please report what you find in the issues.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.
