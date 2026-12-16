Franchise Organizer 0.7.5.1 is a bug-fix update to 0.7.5.0 for Jellyfin 12.4.x.

- **Fix: franchises missing from the admin page.** In 0.7.5.0 the franchise list loaded the new template tools first, so if that one script failed to load (a proxy, a browser extension, a stale cache) no franchise was shown, although the library cards still worked. The template tools now load only when you use them.
- When the admin page cannot load or show your franchises, it now says why, and it still lists the franchise names if only drawing them failed. Refused requests are written to the server log.
- Community templates: the list, and the preview of a template downloaded from it, now say that community templates are made by other users and that the maintainer cannot vouch for them.

Compatibility: no storage changes from 0.7.5.0 or 0.7.4.x.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.
