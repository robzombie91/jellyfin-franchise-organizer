Franchise Organizer 1.0.0.4 adds collection metadata to 1.0.0.3 for Jellyfin 12.4.x: you can match a franchise's collection to a TMDB collection, the way Identify works on a collection you made yourself.

- **Collection metadata (Appearance tab).** Choose "Find a match…" to search TMDB for collections; the franchise's name is filled in, and you can add a year. Choose "Use this" on a result, and Jellyfin downloads that collection's poster, backdrop and description onto the franchise's collection.
  - The franchise page uses the collection's poster and backdrop when they are set to Automatic, and its description when the franchise has none of its own. The card says when a setting keeps them from showing.
  - The collection keeps the franchise's name (locked against TMDB) and the plugin's marker, so syncing works as before.
  - "Refresh" downloads the metadata again. "Remove match" removes the match, the description and the images, and locks the collection again.
  - Collections stay locked until you choose a match, so Jellyfin never matches them by name on its own. Only the franchise's own collection, in Jellyfin's collections folder, can be matched.
- The General tab's description hint now says the matched collection's description is used when the franchise has none.

New admin endpoints under `FranchiseOrganizer/Admin/Franchises/{id}/CollectionMetadata`: `GET`, `DELETE`, `POST Search`, `POST Apply` and `POST Refresh`.

Compatibility: no changes to stored franchises or settings from 1.0.0.3, 1.0.0.2, 1.0.0.1, 1.0.0.0, 0.7.5.x or 0.7.4.x. You can go back to 1.0.0.3 by installing it over this version; a collection you matched keeps its downloaded metadata and images.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.
