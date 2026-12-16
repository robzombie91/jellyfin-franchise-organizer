Franchise Organizer 1.0.0.3 is a small layout update to 1.0.0.2 for Jellyfin 12.4.x. It changes only the viewing-order editor on the admin page: no storage or API changes.

- **"Add to this order" stays in view.** Before, it sat below the order, so every entry you added pushed it further down and its results showed in a short box.
  - When the tab is wide enough (about a 1,600 px window or more with Jellyfin's menu open), it is a column beside the order that stays below Jellyfin's header while you scroll, and its results fill the window's height.
  - On narrower screens the tab is stacked as before, and the results list can use up to 70% of the window's height.
- The "In this order" tag fits its text instead of stretching across the row.

Compatibility: no storage changes from 1.0.0.2, 1.0.0.1, 1.0.0.0, 0.7.5.x or 0.7.4.x. You can go back to 1.0.0.2 by installing it over this version.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.
