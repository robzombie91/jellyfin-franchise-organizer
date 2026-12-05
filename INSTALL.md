# Installing the beta

## Option A: plugin repository (like other plugins)
Dashboard > Plugins > Repositories > **+**, name `Franchise Organizer (beta)`, URL
`https://raw.githubusercontent.com/robzombie91/jellyfin-franchise-organizer/main/manifest.json`
Then Catalog > *Franchise Organizer* > Install, and restart Jellyfin. **This only works if the repository is public; while it stays private use option B**: Jellyfin cannot sign in to a private GitHub repository, so while it is private use option B.

## Option B: manual install

0. **Review first:** have the source reviewed (see "Review the code before you install it" in the README), especially because the plugin runs inside the Jellyfin server process.
1. **Back up** your Jellyfin data and config directories (database, plugins, collections). The plugin does not touch media, but it creates collections and stores its own JSON under `plugins/configurations/FranchiseOrganizer/`.
2. Install the **File Transformation** plugin (3.0.3.0) from its own repository if you want franchise cards and pages in the web UI.
3. Download `FranchiseOrganizer_0.3.2.2.zip` and `SHA256SUMS` from the release. Verify the zip: `sha256sum -c --ignore-missing SHA256SUMS`; after unzipping, the same command also checks the DLL and `meta.json`.
4. Stop Jellyfin. Create `<jellyfin data dir>/plugins/FranchiseOrganizer_0.3.2.2/`, unzip the two files into it, start Jellyfin.
5. Dashboard > Plugins: *Franchise Organizer* should show **Active**. Open its page to create a franchise.
6. Hard-reload your browser (Ctrl+F5) after installing or upgrading.

## Upgrade / uninstall
- Upgrade: stop Jellyfin, replace the plugin folder with the new version's folder (remove the old `FranchiseOrganizer_*` folder), start Jellyfin. Franchise data is kept.
- Uninstall: delete the franchises you made in the plugin page first (this removes their collections), then remove the plugin folder. Media is never touched.

## Reporting a problem
Open an issue with: Jellyfin version, plugin version, browser or app, what you did, what you expected, and the browser console lines starting with `[FranchiseOrganizer]`. Do not paste API keys, tokens or file paths you consider private.
