Franchise Organizer 1.0.0.1 is a maintenance update to 1.0.0.0 for Jellyfin 12.4.x. It has no new features and no storage changes.

- **Templates:** adding a template to a franchise checks the 100-title limit only on the titles that are kept. Titles that no viewing order uses no longer count, so a template that fits is no longer refused. A franchise that would really go over the limit is still refused.
- **Community templates** (GitHub workflow only; nothing changes on your server):
  - "Published" and "Taken out" are posted only after the community collection has been updated. If the update fails, the bot says so and nothing changes.
  - A temporary GitHub outage no longer resets a template's votes and reviews.
- **Releases** are now checked automatically before they are published: package contents, version, plugin ID, target ABI, checksums and the manifest, a full build and every test, and a comparison of the packaged plugin with its source.

Compatibility: no storage changes from 1.0.0.0, 0.7.5.x or 0.7.4.x. You can go back to 1.0.0.0 by installing it over this version.

Back up your Jellyfin data before upgrading. Restart Jellyfin and refresh the web client after installation. The integrated web interface requires File Transformation.
