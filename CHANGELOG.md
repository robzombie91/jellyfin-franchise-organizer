# Changelog

Not every development change is a published release. Check the [GitHub Releases](https://github.com/robzombie91/jellyfin-franchise-organizer/releases) page for tagged builds and downloadable artifacts.

## 1.0.0.6 — 2026-12-21

Collection artwork fix: franchise collections get their franchise's poster and backdrop, so the home page, the Collections library and apps show them. No changes to stored franchises or settings.

- **Collection artwork:** the plugin creates its collections locked, so Jellyfin never fetched artwork for them, and only collections matched on TMDB had a poster. Home rows, the Collections library and apps showed them blank.
  - Each franchise's collection now gets a copy of the franchise's artwork in its own folder: the uploaded image, else the chosen member's, else the first member's that has one (the franchise page's rule).
  - It is updated at every sync, when the franchise is saved, and after a TMDB match is made, refreshed or removed. The copy is replaced only when the image changes.
  - An image the plugin did not put there (a TMDB match's, or one set in Jellyfin) is never replaced. Matching on TMDB removes the copies first, so the match's images are downloaded as before.

## 1.0.0.5 — 2026-12-21

Admin page release: a rebuilt administration page that fits its layout to the room it has, plugin settings with defaults for new franchises, and TMDB and TheTVDB suggestions for collections.

- **Layout by available space:** the page measures its own width, not the device, so a window snapped to half the screen gets the tablet layout.
  - Phone or narrow window: the franchise list or one franchise, with a Back button and a ⋯ menu.
  - Half window or tablet: the franchise uses the full width; a switcher opens the list.
  - Full window: the list beside the franchise.
  - Large monitor: adds a side column with a preview, the franchise at a glance and quick links.
- **Franchise tabs:** General, Content, Viewing orders, Appearance and Maintenance. A save bar names what changed. The page follows the skin's accent colour.
- **Plugin settings:** defaults for new franchises (library card, hidden originals, libraries, viewing modes, default mode, inline episode viewer, matching on TMDB).
  - They apply to franchises you create, templates applied as new franchises, and imported backups. The New franchise dialog shows them.
  - "Apply to existing…" copies chosen parts to the franchises you have, after listing every franchise that would change.
  - Sync delay, Sync all now, backup, and cleanup before uninstalling moved here.
- **Collection metadata:** the Appearance tab suggests the TMDB collection your movies' own metadata points to. When the TheTVDB plugin is installed, it also lists the TheTVDB lists the titles belong to, with a link, and can save a list's ID on the collection. Nothing is downloaded from TheTVDB.
- New admin endpoints: `GET`, `PUT Defaults`, `DELETE Defaults`, `POST Defaults/Apply` and `PUT Sync` under `FranchiseOrganizer/Admin/Settings`; `GET Suggestions` and `PUT TvdbList` under `.../CollectionMetadata`.

## 1.0.0.4 — 2026-12-17

Collection metadata release. New admin endpoints; no changes to stored franchises or settings.

- **Collection metadata (Appearance tab):** match a franchise's collection to a TMDB collection, the way Identify works on a collection you made yourself.
  - Search TMDB from the new "Collection metadata" card (the franchise's name is filled in), then choose "Use this". Jellyfin downloads that collection's poster, backdrop and description onto the franchise's collection.
  - The franchise page uses them when its poster or backdrop is set to Automatic, and the collection's description when the franchise has none of its own.
  - The collection keeps the franchise's name (its name is locked against TMDB) and the plugin's marker, so syncing works as before.
  - Refresh downloads the metadata again; Remove match takes away the match, description and images, and locks the collection again.
  - Only the franchise's own collection, in Jellyfin's collections folder, can be matched. New admin endpoints: `GET`, `DELETE`, `POST .../Search`, `POST .../Apply` and `POST .../Refresh` under `FranchiseOrganizer/Admin/Franchises/{id}/CollectionMetadata`.

## 1.0.0.3 — 2026-12-16

Admin page layout release. No storage or API changes.

- **Viewing-order editor:** "Add to this order" no longer moves further down the page as the order grows.
  - When the tab is wide enough (about a 1,600 px window or more with Jellyfin's menu open), it sits in a column beside the order, stays below Jellyfin's header while you scroll, and its results fill the window's height.
  - On narrower screens the tab is stacked as before, with a results list that can use up to 70% of the window's height instead of a fixed short box.
  - The "In this order" tag fits its text instead of stretching across the row.

## 1.0.0.2 — 2026-12-16

Appearance release. No storage or API changes.

- **Franchise cards** in the Movies and Shows libraries keep Jellyfin's hover state, so they zoom, darken or highlight like the cards around them under the stock theme and under skins (ElegantFin, NetFin and the KefinTweaks skins). Clicking still opens the franchise; the card has no play or menu buttons.
- **Franchise page:**
  - Uses the skin's accent colour (for example NetFin's red) for the active mode, the selected season, the layout toggle, Next up, progress bars and badges, instead of Jellyfin blue. The admin page uses the same colour.
  - The franchise name is styled by the skin as a series title is, and the year, season and genre row stays under the name.
  - Card rounding, muted text and the hover outline follow the skin; cards zoom slightly on hover.
  - With the stock theme the page looks as before, apart from the slight zoom on hover.

## 1.0.0.1 — 2026-12-16

Maintenance release. No new features and no storage changes.

- **Templates:** adding a template to a franchise checks the 100-title limit on the titles that are kept. Titles that no viewing order uses no longer count, so a template that fits is no longer refused. A franchise that would really go over the limit is still refused.
- **Community templates** (GitHub workflow only):
  - "Published" and "Taken out" are posted only after the collection has been updated. If the update fails, the bot says so, removes `approved` or `removed` so you can retry, and changes nothing. Re-running a job doesn't post twice.
  - If GitHub can't be read during the nightly update, a template keeps its votes and reviews instead of being reset to zero. If there is nothing to keep, the update stops without changing anything.
- **Releases:** a release workflow checks the package, metadata and manifest, builds the plugin, runs every test and compares the packaged plugin with the source before it publishes. It never replaces an existing release or tag.

## 1.0.0.0 — 2026-12-16

- Community templates (GitHub workflow only, no plugin change): a submission that repeats a published or waiting template (the same titles by ID, or the same name) is flagged `possible-duplicate` with links, for the maintainer to judge; each person can have at most 3 submissions waiting, and a further one is closed with the reason; reopening a submission checks it again. Links and e-mail addresses are refused in community templates. The workflow's actions are pinned to a fixed commit.
- **Templates (from the final review):**
  - A template whose `templateVersion` is not a number is refused with a reason, not a server error.
  - A title kept as missing is pinned to the item it first matches, so a second copy added later does not make it ambiguous.
  - Titles without provider IDs are no longer merged into one source when a template is added to a franchise.
  - A title that no viewing order uses is not added to the collection.
- **Community workflow (from the final review):**
  - Malformed lists in a submission get a "has a problem" comment instead of stopping the check.
  - Group `hidden` flags and whole numbers are checked as the plugin checks them, so the workflow can't approve a template the plugin would refuse.
  - Each check shows a version code. A change after a passing check is announced, and publishing refuses content that differs from the last checked version.
- **A failed backup is shown, not only logged.** If the plugin saves a franchise but cannot write its backup copy (for example, the data folder is not writable), the admin page's reconciliation section now says which franchise and why. It clears after the next successful save.
- **An edit made while a collection was syncing is applied by that sync.** Before, the collection could show the old name or titles for a few seconds, until the next sync.

## 0.7.5.1 — 2026-12-16

- **Fix: franchises missing from the admin page.** In 0.7.5.0 the franchise list loaded the new template tools up front, so if that one script failed to load (a proxy, a browser extension, a stale cache) the whole list disappeared behind "The franchise workspace could not be loaded". The template tools now load only when you use them, and the list no longer depends on them.
- When the admin page cannot load or show the franchises it now says why (the server's answer or the error), and still lists the franchise names if only drawing failed. Refused requests are written to the server log.
- The community template list, and the preview of a template downloaded from it, now say plainly that community templates are made by other users and that the maintainer cannot vouch for them.

## 0.7.5.0 — 2026-12-16

Franchise Organizer 0.7.5.0 is a beta update for Jellyfin 12.4.x. Nothing about storage changes: franchises made from templates are ordinary franchises, read and written as in 0.7.4.x.

- **Franchise templates.** Share a franchise's viewing orders without anything specific to your server. **Save as template** (franchise → Advanced) writes a file with the franchise's titles, matched by TMDB/TVDB/IMDb IDs, and its viewing orders, never paths, item IDs, artwork or users. **Apply a template file** previews it against your library first: each title is found, needs a choice between copies, or is missing (keep it as missing so it appears once you add it, pick a suggested title, or leave it out). Apply it as a new franchise, over an existing one (type its name to confirm), or add its orders to one; **Undo** restores the franchise afterwards.
- **Community templates.** **Browse community templates** lists templates others shared, with votes, ratings and reviews, and applies them the same way. **Submit to the community** opens a GitHub form with your template filled in; templates are checked automatically and published once the maintainer approves them. Large templates (up to 1 MB, enough for shows that span decades) are submitted as a link to a GitHub gist. Vote with 👍/👎 and review (with `/rate 1-5`) on GitHub. Browsing is the only time the plugin contacts the internet, and only GitHub; nothing about your library is sent.
- **Privacy:** browsing community templates is the only time the plugin contacts the internet (GitHub only, read-only, nothing about your library is sent). If you never open it, nothing changes.
- Tests: a background-repair timing test no longer fails on a busy machine.

## 0.7.4.1 — 2026-12-16

Franchise Organizer 0.7.4.1 is a beta fix update for Jellyfin 12.4.x. Nothing about storage changes: it reads and writes the same files as 0.7.4.0.

- **Unwatched counts on split seasons.** Each part of a season split by episode range now shows its own unwatched count and watched check, counted from the episodes it holds, instead of the whole season's. A season section with hidden episodes counts only the episodes it still shows.
- Admin page dialogs keep keyboard focus inside while open (Tab and Shift+Tab wrap around), and the confirmation and date dialogs return focus to the control that opened them.
- Tests: a scheduler timing test no longer fails on a busy machine.

## 0.7.4.0 — 2026-12-16

Franchise Organizer 0.7.4.0 is a beta update for Jellyfin 12.4.x.

- **Episode ranges in viewing orders.** A season entry can show part of its season, such as episodes 1–12, so a season can be split around a film or special, or two series can be interleaved. Add a range when adding a season, change it in the entry's settings, or use **Split** on a season row. Sections are named "Season 1 · Episodes 1–12" unless renamed.
- **Split into seasons** on a whole-series entry replaces it with one entry per season, in the same place, so a season can then be split, moved or interleaved. Each season keeps its name, hidden state, date corrections and hidden episodes; placed films and specials stay between the same episodes.
- Admin page: leaving the page through a dashboard link with unsaved changes now asks first (closing the browser tab already did).
- A franchise that uses a range is saved as schema 4. Earlier versions of the plugin cannot load it: remove the ranges before going back to an earlier version.
- Admin page: imported franchises now appear in the workspace straight away; the Export download is no longer cancelled early by some browsers; names are limited to 200 characters in the form, as the server already required; Home and End move between the workspace tabs.
- Viewing-order editor: clearing a date correction in an entry's settings is shown as queued and can no longer be queued twice; dismissing a name prompt with Escape no longer leaves it waiting; a new item placed *before* an episode is no longer labelled "after" in the undo history.
- The franchise page counts a season split into parts as one season.

## 0.7.3.2 — 2026-12-14

Franchise Organizer 0.7.3.2 is a beta update for Jellyfin 12.4.x.

- Manage membership and review missing or relocated sources in Content. Confirming a replacement keeps the source ID and existing viewing-order placements.
- Find the order editor and date diagnostics together under Viewing Orders. General contains library visibility and browsing preferences.
- Browse by Seasons, Shows, Viewing Order or Release Order. Existing preferences keep their original keys.
- Mobile improvements include responsive controls, SVG icons, scrollable dialogs and touch dragging in the order editor.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.

## 0.7.2.9 — 2026-12-13

- Added per-franchise controls for the inline episode browser and remembered individual viewer and artwork preferences.

## 0.7.2.0 — 2026-12-07

- Franchise cards in the Movies and Shows libraries follow the active sort and direction across every page: Name, Date added (a franchise counts as new as its newest member), Release date (as old as its first release) and Date episode added. Other sorts (Random, ratings, runtime, play count) keep showing the card once, first on the first page.
- Library filters and the letter picker apply to franchise cards: a card is shown only when one of its members matches, as Jellyfin itself decides for the signed-in user.
- Franchise cards appear on the main Movies and Shows tabs and the Movies Favorites tab only. They no longer duplicate the franchise's own collection on the Collections tab.
- Library pages no longer briefly show the hidden original titles (or rearrange the grid) while the franchise cards are added.
- No data or format changes; going back to 0.7.1.0 is safe.

## 0.7.1.0

- A Dates tab for administrators: diagnostics for the Chronological order with explained, advisory warnings; dates read from episode file names as suggestions; bulk corrections with preview, undo and redo, saved as your own sort dates. Jellyfin's metadata, media and NFO files are never changed.

## 0.7.0.1

- Film and series posters are shown as portrait cards beside landscape episode cards.

## 0.7.0.0

- Timelines load more by themselves as you scroll, with a navigation bar to search the whole viewing order and jump to a series, season, position or Next Up.
- The inline episode browser offers List, Grid and Carousel in every mode.
- Film posters are shown whole; large timelines are faster.

## 0.6.2.0

- Administrators can hide viewing modes and individual viewing orders from users, and choose a default viewing mode (Appearance and the viewing-order editor).

## 0.6.1.3

- The browser tab shows the franchise name instead of "Page not found" while you browse a franchise.

## 0.6.1.2 — 2026-12-05

- The inline episode browser (series and season selectors, sideways episode row, Next Up, remembered season) now also appears above the Timeline and Chronological views. Choosing a season there never changes the timeline below it.

## 0.6.1.1

- Carousel layout (one horizontal row) for the Timeline and Chronological views.
- List, Grid or Carousel layout for franchises that contain only movies.

## 0.6.1.0

- List and Grid layouts in every viewing mode, remembered per user, franchise and mode.
- The inline episode browser in By series.
- The last season or entry you opened is remembered.
- A cleaner Play button that no longer overlaps watched marks or progress.

## 0.6.0.0

- Visual viewing-order editor: drag and drop, groups, anchors that place a film or special between episodes, bulk edits, and a draft with preview, undo and redo.
- Saved viewing preferences: each user's mode and viewing order are remembered on the server.

## 0.5.0.0

- Franchise detail page with artwork, summary information and Play, Resume and Next Up.
- Inline episode browser with season selection and episode cards, watched and resume indicators.
- Hidden-episode handling in season browsing and queues; improvements to Next Up, paging, scrolling and touch layouts.

## 0.4.x

- Administration workspace and custom franchise artwork.

## Earlier releases

Earlier tagged releases are documented on the [GitHub Releases page](https://github.com/robzombie91/jellyfin-franchise-organizer/releases).
