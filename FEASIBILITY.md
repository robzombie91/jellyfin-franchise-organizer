# Phase 0 Feasibility Findings

Investigation date: 2026-11-30. Investigator: Claude Opus 5.5.

**Source baselines.** Exact commits are listed in `research/phase0/source-commits.txt`.

- Jellyfin Server is `jellyfin/jellyfin` tag `v12.4` (commit `83d0d0e`). It matches the installed `jellyfin-server 12.4-1.1`, whose assemblies report `12.4.0`.
- Jellyfin Web is `jellyfin/jellyfin-web` tag `v12.4` (commit `0a580ce`).

Server paths below are relative to the `jellyfin` repository.

**Runtime test bed.** An isolated `jellyfin/jellyfin:12.4` Docker container ran on an `--internal` network, with no internet access and read-only synthetic media. It held 4 series, 1 movie and 3,141 episodes, of which 3,120 were dated "wrestling" episodes. The scripts and raw output are in `research/phase0/`, and the run can be reproduced with `gen_media.sh`, `jf.py`, `tests.py` and `scale.py`. The production server was never modified.

**Classification codes:** **[SRC]** confirmed by source · **[RUN]** confirmed by runtime testing · **[DOC]** supported by documentation or README · **[HYP]** hypothesis requiring testing · **[NO]** unsupported or unavailable · **[UNRES]** unresolved.

---

## 1. Environment

| Item | Finding | Class |
|---|---|---|
| Server | `jellyfin-server 12.4-1.1` (Arch package), running as the systemd `jellyfin.service` under the `jellyfin` user. `/System/Info/Public` reports `12.4.0`. | RUN |
| Web | `jellyfin-web 12.4-1`, installed at `/usr/share/jellyfin/web` (root-owned, read-only to the server) | RUN |
| Binaries | `/usr/lib/jellyfin/*.dll` | RUN |
| Data, config and plugin directories | `/var/lib/jellyfin`, `/etc/jellyfin`, `/var/cache/jellyfin` are **not readable by user `rob`**. The installed plugins, library options, NFO-saver settings and grouping settings could not be inspected without sudo, which was deliberately not used. | UNRES |
| .NET | `dotnet-runtime-10.0` and `aspnet-runtime-10.0` 10.0.14 are installed. **No .NET SDK is installed.** | RUN |
| Tools | git, gh, docker and docker-compose, sqlite3, jq, node and npm, ffmpeg | RUN |
| NuGet | `Jellyfin.Controller` and `Jellyfin.Model` 12.4.0 are published on nuget.org | RUN |
| Media roots (from the *arr container mounts) | `/mnt/disk1/Anime` (73 entries), `/mnt/media/TV_SHOWS` (69), `/mnt/media/Movies` (140). The exact Jellyfin library definitions are unverified because the config is unreadable. | RUN / UNRES |

### Library contents relevant to the use cases
- **No original *Dragon Ball* or *Dragon Ball Z*.** These are present instead:
  - `Dragon Ball Z Kai`: tvshow.nfo title "Dragon Ball Kai", TMDB 61709, TVDB 88031, 7 seasons, 159 videos.
  - `Dragonball Super`: TMDB 62715, TVDB 295068, 5 seasons, 131 videos.
  - `Dragon Ball Super Beerus (2026)`: a separate one-episode series.
- **Pokémon** is a single series (`/mnt/disk1/Anime/Pokemon`, TMDB 60572) with 1,320 videos across Seasons 0–25. **The movies are Season 0 specials (24 videos), not Movie items.** 22 of those NFOs carry `<displayseason>0</displayseason>` and none carry `airsbefore_*`. Native placement within seasons therefore needs manual data.
- **WWE** is a single series, `/mnt/media/TV_SHOWS/WWE`, titled "WWE Raw", with 111 videos. The pay-per-views are Season 00 specials with `<aired>` dates. `WWE Friday Night SmackDown` has NFOs but **0 videos**. The current wrestling collection is small, but the brief expects it to grow to thousands.

## 2. Item identity and persistence

| # | Finding | Evidence | Class |
|---|---|---|---|
| I1 | An item ID is the MD5 of the UTF-16LE string `typeof(item).FullName + path`. The path is case-sensitive by default (`EnableCaseSensitiveItemIds = true`). | `LibraryManager.GetNewItemIdInternal` in `Emby.Server.Implementations/Library/LibraryManager.cs:797`; `BaseExtensions.GetMD5`; `ServerConfiguration.cs:89`. The formula reproduced real episode and movie IDs exactly. | SRC + RUN |
| I2 | IDs are **stable across rescans and restarts**: 3,211 of 3,211 items kept the same ID. | `tests.py diff` | RUN |
| I3 | **Renaming or moving a file produces a new ID.** This applies to episodes and movies alike. | Rename probe | RUN |
| I4 | **Watched state survives a rename.** User data is keyed by provider-derived keys: an episode uses the series provider ID plus `SSSEEE`, and a movie uses its TMDB or IMDb ID. `Folder.ValidateChildren` reattaches orphaned user data to new items with matching keys. | `Episode.GetUserDataKeys` at `MediaBrowser.Controller/Entities/TV/Episode.cs:162`; `Video.GetUserDataKeys`; `Folder.cs:725-736`. A renamed episode and movie kept `Played=true`. | SRC + RUN |
| I5 | **Collection and playlist membership does NOT survive a rename or removal.** Deleting an item deletes every `LinkedChildren` row where it is the child. Collections and playlists lose the entry silently. | `ItemPersistenceService.cs:145-146`. The renamed S01E01 and the movie disappeared from the collection and the playlist. | SRC + RUN |
| I6 | `LinkedChild` is now ID-only, with `Path` marked `[Obsolete]`, and is stored in the `LinkedChildren` table, keyed `(ParentId, SortOrder)`. Rerouting happens only for alternate-version merges. | `LinkedChild.cs`; `LinkedChildConfiguration.cs`; `Folder.cs:722` (`RerouteLinkedChildReferencesAsync`) | SRC |
| I7 | Items whose CLR type is unknown are skipped at load with a warning, for example when a plugin that defined custom `BaseItem` types is removed. Custom item types would leave orphaned rows behind after removal. | `BaseItemMapper.DeserializeBaseItem` at `Jellyfin.Server.Implementations/Item/BaseItemMapper.cs:498` | SRC |
| I8 | `InternalItemsQuery.GroupByPresentationUniqueKey` defaults to **true**, collapsing items that share a presentation key. Identity lookups must set it to false. With it false, a provider-ID lookup returned both copies of a duplicated series across two libraries. | SRC + RUN |

**Implication:** the plugin must store **durable references** and **reconcile** after scans:

- the provider IDs of the item or its series, with season and episode numbers,
- the path,
- the last known item ID.

Native collections can serve as a projection of the plugin's model, but they cannot be its source of truth.

## 3. Plugin extension points (12.4)

| Capability | Status | Evidence | Class |
|---|---|---|---|
| DI registration | `IPluginServiceRegistrator`, discovered by reflection | `Emby.Server.Implementations/Plugins/PluginManager.cs:208` | SRC |
| Custom REST endpoints | Plugin assemblies are added as MVC application parts, so any `ControllerBase` in the plugin works | `Jellyfin.Server/Extensions/ApiServiceCollectionExtensions.cs:160` | SRC |
| ASP.NET middleware | Through `IStartupFilter`; File Transformation uses this | §6 | SRC |
| Hosted services, scheduled tasks, post-scan tasks | `IHostedService`, `IScheduledTask`, `ILibraryPostScanTask` | interface files | SRC |
| Library and user events | `ILibraryManager.ItemAdded/ItemUpdated/ItemRemoved`, `IUserDataManager.UserDataSaved`, `ISessionManager.PlaybackStart/Progress/Stopped` | `ILibraryManager.cs:36`, `IUserDataManager.cs:20`, `ISessionManager.cs:27-59` | SRC |
| Server-side queries | `InternalItemsQuery` supports `AncestorIds[]`, `Min/MaxPremiereDate`, `StartIndex`/`Limit`, `HasAnyProviderIds` and type filters, all executed in SQL | `InternalItemsQuery.cs:174-368` | SRC + RUN |
| Search extension (new in 12) | `ISearchProvider` | `MediaBrowser.Controller/Library/ISearchProvider.cs` | SRC |
| Plugin web pages (`IHasWebPages`) | They render only inside the **admin dashboard**. `EnableInMainMenu` adds the page to the dashboard drawer. Listing requires `RequiresElevation`. | `PluginPageInfo.cs`; `DashboardController.cs:50`; jellyfin-web `apps/dashboard/.../PluginDrawerSection.tsx` | SRC |
| Plugin-defined home sections | **None.** `HomeSectionType` is a fixed enum. | `Enums/HomeSectionType.cs` | SRC / NO |
| Custom library ("register a library") | **No supported mechanism.** Libraries (`CollectionFolder`) are path-backed and resolved by item resolvers. A resolver-based virtual library would create new items with new IDs, which are duplicate playable entries. | `LibraryManager.ResolvePath`; `ResolverHelper.cs:36` | SRC / NO |
| Channels (`IChannel`) | Channel items are **separate items**, with an ID hashed from the channel and external ID and `SourceType.Channel`. Their user data is keyed by `ExternalId`. They would **duplicate playable entries and would not share watched state** with library items. | `ChannelManager.cs:941-1130`; `BaseItem.GetUserDataKeys` at `BaseItem.cs:1766` | SRC / NO for this use |
| Virtual series containing other series' episodes | **No.** An episode belongs to exactly one Series and Season through its parent chain and `SeriesId`. | entity model | SRC / NO |
| An existing item in multiple logical hierarchies | **Yes, through linked children:** BoxSets and Playlists reference items without duplicating them | §4 | SRC + RUN |

## 4. Collections (BoxSet) as the native franchise entry

| # | Finding | Class |
|---|---|---|
| C1 | One collection can hold **Series, Movies and Episodes** together. The web API returned `[Series, Episode, Movie, Series]` children. | RUN |
| C2 | Collections are stored under program data (`/config/data/collections/<name> [boxset]/collection.xml`), **not beside media files**. Creating them never writes to media folders. | RUN |
| C3 | `BoxSet.DisplayOrder` can be `PremiereDate` (the default), `SortName` or `Default`, which keeps the linked order. Sorting happens **in memory over all children** on every request. | SRC (`BoxSet.cs:117-142`) |
| C4 | **Server-wide `EnableGroupingShowsIntoCollections` and `EnableGroupingMoviesIntoCollections`** (both off by default) collapse the member Series and Movies into their BoxSet when browsing libraries. With the shows setting enabled, the TV library listed the `Saga` BoxSet *in place of* `Saga One` and `Saga Two`. Search, direct details, Next Up and playback of the originals still worked. This is the only supported **"hide originals without deleting"** mechanism found. It is global and applies to **every** collection containing a series or movie. | SRC (`Folder.cs:1201-1320`, `ServerConfiguration.cs:207-209`) + RUN (shows). Movie collapse is SRC-only, because the runtime movie had already lost membership through I5. |
| C5 | Per-user hiding through library access or `BlockedTags` would also block access through the franchise. Item visibility is enforced per user, so neither mechanism can hide an item in one place and show it in another. Adding tags would also write metadata to the items, and possibly to their NFOs if NFO saving is enabled. | SRC (`BaseItem.IsVisible`) / HYP for the NFO side effects |
| C6 | `POST /Collections?ids=…` created the first-ever collection, which also creates the Collections folder, **with no children**. Repeats and `POST /Collections/{id}/Items` worked. Writes must be verified and retried. | RUN (observed once, not reproduced) |
| C7 | jellyfin-web 12.4 renders a mixed BoxSet details page in **separate sections by type** (observed order: Movies, Series, Episodes), each with native cards, under a header reading "4 items" with Play and Shuffle. It had no console errors. **Linked order across types is not shown**, so a viewing order cannot be expressed on this page. The collection had no primary image (blank placeholder). Tested in Firefox 161, Phase 1. | RUN |
| C8 | The Collections view with grouping enabled, and native-client behaviour, were **not verified**. | HYP |
| C9 | `CreateCollectionAsync` derives the folder from the name and calls `AddChild` with an ID hashed from that path. A second collection with an existing name would therefore take over the first one's identity. | SRC (`CollectionManager.CreateCollectionAsync`, `Folder.AddChild`) |
| C10 | `DeleteItem` on a collections-folder BoxSet removes its folder and not its linked items (`GetRecursiveChildren(false)`). A legacy BoxSet located in a media library has real children, so the plugin must never delete one. | SRC; linked items surviving is also RUN |
| C11 | A custom provider ID on a BoxSet is re-read from `collection.xml` only if registered through `IExternalId`. With registration it survived scan, replace-all refresh, restart, and plugin removal and reinstall. | SRC + RUN |
| C12 | Jellyfin logged one `collection.xml` sharing violation when a collection was created and immediately given items through the stock API. Not seen on a plugin collection. | RUN (once) |
| C13 | Creating the first collection on a server adds the Collections library and starts a scan; items added during it can be lost although the request succeeded (the C6 behaviour, seen again in Phase 3). Delayed verification covers this. | RUN (twice, intermittent); cause HYP from `EnsureLibraryFolder` calling `AddVirtualFolder(..., refreshLibrary: true)` |
| C14 | With a library location absent, or present but empty, a scan kept that library's items (`inaccessible or empty, skipping`). | RUN (test instance) |
| C16 | A listing with no user (as an API key sends) makes Jellyfin show collections in place of their members, even with grouping off. The plugin's `ILibraryManager` queries are unaffected. | SRC (`Folder.CollapseBoxSetItems`) + RUN |
| C15 | If the server is killed while registering the first Collections library, the library definition and the collection can exist while the library item does not. Restarts do not fix it: the collection is hidden from library views and `Recursive` queries, although it is readable by ID with correct marker and members. One library scan registers it. Two variants occur: the library item is missing (`GetCollectionFolders(boxSet)` is empty), or it matches the path while its `PhysicalFolderIds` lack the collections folder, so listings stay empty (SRC: `GetTopParentIdsForQuery`). The plugin detects both by that listing rule (D-031). `ValidateTopLibraryFolders` is the interrupted step (SRC) and is deliberately not called. The window is narrow: reproduced by killing the server just after `collections.mblink` appears, and not on every attempt. | SRC + RUN |

## 5. Playback, user data and Next Up

| # | Finding | Class |
|---|---|---|
| P1 | Referencing original item IDs is **sufficient for watched state and resume**. User data belongs to the item, so no synchronisation is needed. Played and resume positions set through the API persisted across rescan and restart. | SRC + RUN |
| P2 | Mixed movie and episode queues play through playlists or `PlayRequest.ItemIds` (`ISessionManager.SendPlayCommand`, used by Watch Order's `AutoplayFollower`). | SRC |
| P3 | **Next Up is per-series** (`TVSeriesManager`). Franchise-level "next item" must be computed by the plugin, which is cheap: one query for the first unplayed member in order. | SRC |
| P4 | Continue Watching (resume) works natively because the items are originals. | SRC (inference from P1) |
| P5 | `DisplaySpecialsWithinSeasons` (default on) interleaves specials using `airsbefore_*`/`airsafter_*` metadata. The Pokémon NFOs lack these fields. | SRC (`Series.cs:414-465`) + filesystem |

## 6. Web integration (File Transformation and related plugins)

| # | Finding | Class |
|---|---|---|
| W1 | **File Transformation** (`IAmParadox27/jellyfin-plugin-file-transformation`, commit `2dd4279`, ~1,050 lines of C#, licence file present) registers ASP.NET middleware through `IStartupFilter`. The middleware intercepts `/web/*` responses and rewrites them **in memory**. Other plugins register transformations by reflection: `PluginInterface.RegisterTransformation(JObject{id, fileNamePattern, callbackAssembly, callbackClass, callbackMethod})`. **No files on disk are modified**, so removing it restores the stock web client. | SRC |
| W2 | Jellyfin Web 12.4 exposes `window.ApiClient`, `window.Dashboard`, `window.Emby` and `window.Events` to injected scripts. Routing is hash-based (`#/details?id=…`). Injected UIs reuse native pages by linking to `#/details?id=<itemId>`. | SRC (jellyfin-web `ServerConnections.js:95`, `dashboard.js:267`, `appRouter.js:552`, `index.jsx:60`) |
| W3 | **JavaScript Injector** (`n00bcodr`) **writes to `index.html` on disk** (`Plugin.cs:70,100`). This violates the restriction against modifying Jellyfin Web, and it would fail here anyway because `/usr/share/jellyfin/web` is root-owned. **Do not use it.** | SRC |
| W4 | **Plugin Pages** (IAmParadox27) adds user-facing pages on top of File Transformation. Release 3.0 targets 12.x. | SRC + DOC |
| W5 | Every DOM-dependent injection (selectors such as `.MuiDrawer-root`, `MutationObserver` hooks) is **fragile across jellyfin-web upgrades**. A `<script>` tag injected into `index.html` is the most robust part. Rendering into a plugin-owned container on a plugin-owned hash route is more robust than patching native pages. | SRC (Watch Order `client.js`) + judgement |
| W6 | File Transformation **3.0.3.0** (release `Release-12.4.0.zip`; tag commit equals the audited `2dd4279`) loads on 12.4. A plugin registered by reflection injected one deferred `<script>` into `/web/` and `/web/index.html`. In jellyfin-web the script ran once, and `ApiClient`, `Dashboard` and `Events` were present. The `index.html` on disk was unchanged. | RUN |
| W7 | A callback that **throws** or returns **null** leaves the served page byte-identical to the stock file. A File Transformation DLL replaced with random bytes is marked `Malfunctioned`, and `/web/` stays stock. | RUN |
| W8 | A callback that returns an **empty string** makes `/web/` serve **0 bytes with status 200**, blanking the web client. File Transformation offers no protection, so D-015 is mandatory in our callback. | SRC + RUN |
| W9 | The registration payload must be built with File Transformation's own `Newtonsoft.Json.Linq.JObject` type (obtained from the method's parameter type), which needs no compile-time reference. | RUN |
| W10 | The plugin's own `IHasWebPages` page (`EnableInMainMenu = true`) is already the dashboard entry: it opens at `#/configurationpage?name=FranchiseOrganizer`, its inline script runs and calls the Admin routes with `ApiClient`. It needs **no** File Transformation. A dashboard script can load the plugin's embedded ES modules from the anonymous `FranchiseOrganizer/Client/{file}` route with `import()`. | RUN (Phase 3 `admin_page.mjs`) + SRC (`Plugin.cs`, `WebController.cs`); `import()` from a classic script is standard browser behaviour (DOC) |
| W11 | The third-party **Plugin Pages** (W4, installed in production as 3.0.3.0) adds pages to the **user** side menu on top of File Transformation. It does not add dashboard pages, so it is not the dashboard entry point and is not needed for management. | DOC (W4); not run with this plugin |
| W12 | Jellyfin Web has no extension point for adding a non-item card to a library's item grid, nor for rendering a native series page for something that is not a `Series` item. A franchise can appear "in" a library only by DOM insertion on the listing page (as hiding already does, Phase 6 [RUN]). Server-side alternatives are excluded: library grouping into collections (`EnableGroupingShowsIntoCollections`) is server-wide, applies to every collection, replaces the members and breaks identity lookups (I8); a fake item or channel is prohibited (§3). | Server side SRC (§3, §4); DOM insertion RUN (Phase 6 hiding); absence of a client-side hook HYP (none found in Phase 0 or 6) |
| W13 | Jellyfin Web's internal modules (card builder, item details controller, backdrop manager) are bundled and not importable by an injected script; their CSS classes (`card`, `portraitCard`, `cardBox`, `cardImageContainer`, `cardText`, `detailPagePrimaryContainer`, `listItem`, `emby-button`) are global and styled by the active theme. A plugin page can therefore *look* native by using those classes, but must build its own DOM. Class names may change between jellyfin-web releases (W5): the failure mode is cosmetic. | SRC (Phase 6 `browser.js`, `hiding.js` reuse these classes [RUN]); stability across versions HYP |

## 7. Existing plugins

| | Watch Order (Verdancy-Rin) | Franchise Collections (shakanuga) | Franchise Explorer (Gost1o1) |
|---|---|---|---|
| Commit | `ecbb880` (2026-11-26) | `7136054` (2026-11-18) | `077ee8c` (2026-11-29) |
| Licence | GPL-3.0 | **None stated** (all rights reserved; cannot legally be built on) | Custom "Personal and Noncommercial Use (Draft) v0.1" (personal modification allowed) |
| Target | `Jellyfin.Controller 12.1.0`, net10.0, targetAbi 12.1 | `$(JellyfinVersion)`, 12.x | 12.2.0, net10.0 |
| Size | ~8.5k lines of C#, ~5.8k lines of JS/HTML | ~3k lines of C#, ~0.9k lines of JS/HTML | ~8.5k lines of C#, ~20k lines of JS/HTML (one config page is 6.8k lines) |
| Data model | **A flat linear list** of entries (movie, episode, episode range, season, series), each with optional `Section` headings | Franchise → entries (movie or series range), materialised into a BoxSet plus per-user playlists | **A hierarchical `FranchiseNode` tree** (franchise, era, phase, row), each node linked to a native BoxSet `CollectionId`. `MediaIdentity` holds provider IDs for recovery. |
| References | Provider IDs with a title-and-year fallback, resolved to item IDs | IMDb, TMDB and TVDB IDs with a title-and-year fallback | Item ID plus a provider-ID and path snapshot, with a recovery planner |
| Storage | One JSON file per order under `PluginConfigurationsPath/WatchOrder/orders` | Plugin config plus sync state | **Everything in the plugin configuration XML** (nodes, links, rows), plus JSON side files |
| Library writes | Per-user native playlists | BoxSets through `ICollectionManager`, and playlists | BoxSets created from the browser config page through the REST API |
| Web UI | Injected through File Transformation (optional). Adds a hash route `#/watchorders` and DOM hooks. | None injected; an optional standalone page | Its own browser page, plus a My Media tile that **depends on JavaScript Injector** (W3) |
| Scale model | Resolves a whole order in memory, which suits hundreds of items | Builds an in-memory index of all movies and series | Configuration XML grows with every link, and there is no paging |
| External calls | None found | **Fetches `aaronperris.com/mcu/mcu.json`** | IMDb list sources (auto-add) |
| Maturity | 1 squashed commit, roughly 2 stars | 15 commits, 0 stars | 296 commits, self-described "UNFINISHED — USE WITH CAUTION" |

**Patterns worth reusing as ideas, not code:**
- provider-ID durable references with a fallback (all three),
- File Transformation `index.html` script injection plus a plugin-served `ClientScript` endpoint (Watch Order),
- node tree with a BoxSet per node and identity snapshots for recovery (Franchise Explorer),
- `ICollectionManager` diff-sync, which adds and removes only the deltas (Franchise Collections).

## 8. WWE-scale performance (3,120 dated episodes, `research/phase0/scale.out`)

| Query | Median |
|---|---|
| Date-range page across the whole library (1 year, limit 50) | 13 ms |
| Date-range page within one series (`ParentId`) | 9 ms |
| Deep page `StartIndex=3000`, sorted by date | 30 ms |
| All 3,141 episodes, sorted, unpaged | 88 ms |
| `Ids=` lookup of 200 items | 12 ms |
| Count of unplayed items in a 5-year window (`Limit=0`) | 12 ms |
| **BoxSet with 3,120 episodes**: item detail | **205 ms** |
| **BoxSet with 3,120 episodes**: page of 50 | **268 ms** (sorts everything in memory, C3) |
| Playlist with 3,120 items: page of 50 / full list | 146 ms / 172 ms |
| Collection fill: 3,120 items in 150-item calls | 3.6 s |
| Playlist creation with 3,120 items | 0.9 s |

**Implication:** timelines must be **rule-based and resolved by paged SQL queries** (`AncestorIds` plus date range plus `StartIndex`/`Limit`). They should not be materialised into BoxSets or playlists. A native BoxSet should contain only **top-level members** (a handful of series and movies), never thousands of episodes. Small synthetic files on a fast disk do not reflect real-world latency. The ratios are the useful result.

## 9. Unresolved and open questions

1. **Production settings are unreadable** (permission denied): grouping flags, NFO saver, real-time monitoring, installed plugins, library definitions. *Action:* the user runs a read-only command, or exports the settings from the dashboard (§HANDOFF).
2. The Collections view with grouping, and the mixed BoxSet on the user's other clients (C8). The jellyfin-web details page is verified (C7).
3. File Transformation behaviour across jellyfin-web upgrades. Runtime behaviour on 12.4 is verified (W6–W9).
4. Whether the global grouping setting is acceptable, given that it affects every collection containing a series or movie (C4).
5. Whether the user's clients (web, TV, mobile) matter for franchise browsing beyond the web client.
6. Pokémon placement data (P5): manual overrides versus adding `airsbefore_*` to the NFOs. The second option is forbidden, because the plugin must not rewrite NFOs.
7. Root cause of C6: a first-collection creation race.
