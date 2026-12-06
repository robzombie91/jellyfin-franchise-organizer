# Phase 9.2 screenshots

Captured on the isolated test instance (synthetic fixtures, Jellyfin 12.4, Firefox headless) by `research/phase0/phase92*.mjs`, `light92.mjs`. Never production.

| File | Shows |
|---|---|
| 01 | Viewing-order editor, desktop: order selector, presentation and ordering, entries with handle, move buttons, anchor, details, hide, remove |
| 02 | Dragging an entry into a group: insertion line, drop verdict |
| 03 | Anchor dialog (series, season, episode, before or after) with the neighbouring episodes in place |
| 04 | "Preview of this order as users see it", built by the server from the unsaved draft |
| 05 | Bulk bar with several entries selected |
| 06 | Save conflict: draft kept, "Reapply my changes on the latest version" or "Discard my changes and reload" |
| 07 | Unified search picker (series, seasons, episodes, movies) with filters and paging |
| 08 | Franchise page with a saved view and mode and the "Reset saved view" control |
| 09, 11, 12, 13 | Phone (390 px): editor, unsaved draft, picker, anchor dialog |
| 10 | Tablet (820 px) editor |
| 14, 15 | The administration dashboard with Jellyfin's **light theme selected**: the dashboard (sidebar and page) stays dark under that theme in Jellyfin 12.4, so these show the editor and the anchor dialog in the dashboard's own appearance, not a light rendering of them |
| 16 | The franchise page (not the dashboard) under the light theme: saved view and the "Reset saved view" control |
| 17 | Removing a group: the confirmation counts the group's entries, names the members that would leave the franchise, and offers "Dissolve group, keep entries" (review finding M1) |
| 18 | After dissolving: the group is gone and both films keep their order where the group stood |

Screenshots 03, 05 and 13 were recaptured after the review: 03 and 13 show the real episode counts per season; 05 shows an active selection with the bulk-action bar visible.

Performance figures: `../perf-9.2.json`.
