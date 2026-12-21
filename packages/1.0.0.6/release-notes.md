Franchise Organizer 1.0.0.6 fixes missing posters on franchise collections in 1.0.0.5 for Jellyfin 12.4.x. Franchise collections now get their franchise's poster and backdrop, so the home page, the Collections library and the apps show them.

- **Why some collections had no poster.** The plugin creates its collections locked, so Jellyfin never downloads artwork for them; only collections matched on TMDB had a poster. The franchise cards in your libraries borrow a member's poster through the plugin's web script, but home rows, the Collections library and the apps showed the collection itself, without artwork.
- **What changes.** Each franchise's collection gets a copy of the franchise's artwork in its own folder.
  - The image is the uploaded one, else the member chosen on the Appearance tab, else the first member that has one: the same rule as the franchise page.
  - It is updated at every sync, when you save the franchise, and after a TMDB match is made, refreshed or removed. The copy is replaced only when the image changes.
  - An image the plugin did not put there is never replaced: a TMDB match's, or one you set in Jellyfin. Matching on TMDB removes the plugin's copies first, so the match's images are downloaded as before.
- After installing, the posters appear with the sync that runs when Jellyfin starts. "Sync all now" in Plugin settings does it at once.

Compatibility: no changes to stored franchises or settings from 1.0.0.5. You can go back to 1.0.0.5 by installing it over this version; the copied images stay on the collections.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.
