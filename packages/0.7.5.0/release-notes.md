Franchise Organizer 0.7.5.0 is a beta update for Jellyfin 12.4.x.

- **Franchise templates.** Save a franchise's viewing orders as a template (franchise → Advanced → Save as template…) without anything specific to your server: titles are matched by TMDB/TVDB/IMDb IDs, never paths or item IDs. Apply one from the admin page's **Templates** section with a preview against your own library first. Each title is found, needs a choice between copies, or is missing (keep it as missing so it appears once you add it, pick a suggested title, or leave it out). Create a new franchise, replace an existing one (type its name to confirm), or add the template's orders to one; **Undo** restores the franchise afterwards.
- **Community templates.** **Browse community templates** lists templates others shared, with votes, ratings and the latest reviews, and applies them the same way. **Submit to the community…** opens a GitHub form with your template filled in; templates are checked automatically and published once the maintainer approves them. Votes (👍/👎) and reviews (`/rate 1-5`) are made on GitHub. Templates can be up to 1 MB; large ones are submitted as a link to a GitHub gist.
- **Privacy:** browsing community templates is the only time the plugin contacts the internet: read-only requests to GitHub, with nothing about your library or server sent. If you never open it, nothing changes.

Compatibility: no storage changes. Franchises created from templates are ordinary franchises; a title kept as missing reads in 0.7.4.x as a missing title.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.
