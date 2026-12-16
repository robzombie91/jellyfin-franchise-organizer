Franchise Organizer 0.7.4.1 is a beta fix update for Jellyfin 12.4.x.

- Split seasons: each part of a season split by episode range now shows its own unwatched count and watched check, counted from the episodes it holds, instead of the whole season's. A season with hidden episodes counts only the episodes it still shows.
- Admin page: dialogs keep keyboard focus inside while open (Tab and Shift+Tab wrap around), and the confirmation and date dialogs return focus to the control that opened them.

Compatibility: no storage changes. 0.7.4.1 reads and writes the same files as 0.7.4.0, and franchises that use episode ranges still need 0.7.4.0 or later.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.
