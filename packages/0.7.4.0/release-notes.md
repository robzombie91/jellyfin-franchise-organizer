Franchise Organizer 0.7.4.0 is a beta update for Jellyfin 12.4.x.

- Episode ranges in viewing orders: a season entry can show part of its season, such as episodes 1–12, so a season can be split around a film or special, or two series can be interleaved. Add a range when adding a season, change it in the entry's settings, or use Split on a season row.
- Split into seasons: a whole-series entry can be replaced by one entry per season in the same place, keeping each season's name, hidden state, date corrections and hidden episodes.
- Admin page: imported franchises appear straight away, Export downloads reliably, and leaving the page with unsaved changes asks first.
- Viewing-order editor fixes for clearing date corrections, dismissing prompts and undo labels.

Compatibility: a franchise that uses an episode range is saved in a new format (schema 4) that 0.7.3.2 and earlier cannot load. Remove the ranges before going back to an earlier version. Franchises without ranges are saved as before.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.
