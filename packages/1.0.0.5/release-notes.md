Franchise Organizer 1.0.0.5 rebuilds the administration page of 1.0.0.4 for Jellyfin 12.4.x. Its layout follows the room it has, from a phone to a large monitor. It adds plugin settings with defaults for new franchises, and TMDB and TheTVDB suggestions for collections.

- **Layout by available space.** The page measures its own width, not the device, so a window snapped to half the screen gets the tablet layout.
  - Phone or narrow window: the franchise list or one franchise, with a Back button. Templates, Plugin settings and help are in the ⋯ menu.
  - Half window or tablet: the franchise uses the full width, and a switcher opens the list.
  - Full window: the list sits beside the franchise.
  - Large monitor: adds a side column with a preview, the franchise at a glance and quick links.
- **Franchise screen.**
  - The list can be searched, filtered to the franchises that need attention, and sorted by name, size or attention.
  - Five tabs: General, Content, Viewing orders, Appearance and Maintenance.
  - A save bar names what you changed. The page follows the skin's accent colour.
- **Plugin settings.**
  - Defaults for new franchises:
    - show the card and hide the original entries;
    - which libraries show the card;
    - which viewing modes are shown, and the mode it opens in;
    - the inline episode viewer;
    - matching on TMDB when the movies agree.
  - They apply to franchises you create, templates applied as new franchises, and imported backups. The New franchise dialog shows them before you create.
  - "Apply to existing…" copies the parts you choose to your franchises, after listing every franchise that would change.
  - Sync delay, Sync all now, backup, and cleanup before uninstalling moved here.
- **Collection metadata (Appearance tab).**
  - Suggests the TMDB collection your movies' own metadata points to, with "Use this". Searching by name still works.
  - When the TheTVDB plugin is installed, it lists the TheTVDB lists the titles belong to, with a link, and can save a list's ID on the collection.
  - TMDB stays the source of the poster, backdrop and description. Nothing is downloaded from TheTVDB, and its API key is not used.

New admin endpoints:
- under `FranchiseOrganizer/Admin/Settings`: `GET`, `PUT Defaults`, `DELETE Defaults`, `POST Defaults/Apply` and `PUT Sync`;
- under `.../CollectionMetadata`: `GET Suggestions` and `PUT TvdbList`.

Compatibility: the defaults for new franchises are stored in the plugin's settings file. Nothing else changes in stored franchises or settings from 1.0.0.4. You can go back to 1.0.0.4 by installing it over this version: it keeps the saved defaults without using them, and a saved TheTVDB list ID stays on the collection.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.
