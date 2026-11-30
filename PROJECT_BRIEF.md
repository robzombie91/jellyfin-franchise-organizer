# Jellyfin Franchise Organizer — Project Initialization

## 1. Project overview

I want to develop a personal-use Jellyfin plugin that removes the organizational limitations imposed by the traditional separation of television shows, movies, specials and additional content.

The plugin should allow me to combine existing media into unified franchises, organize that content logically, and watch it in an appropriate order without modifying the underlying media files.

This is not intended to be another metadata scraper, media downloader, file organizer or conventional playlist manager.

The ultimate goal is to make interconnected media franchises appear as cohesive, browsable entities within Jellyfin.

## 2. Existing environment

Begin by inspecting my actual environment rather than assuming its configuration.

Determine:

- Installed Jellyfin server version.
- Installed Jellyfin Web version.
- Operating system and deployment method.
- Available .NET SDK versions.
- Jellyfin plugin directory.
- Relevant development tools.
- Server configuration and metadata storage locations.
- Available media libraries.
- Existing installed plugins.
- Compatible Jellyfin plugin SDK and NuGet dependencies.

Do not expose credentials, API keys or authentication tokens.

Do not make changes to the active Jellyfin installation during the investigation.

## 3. Core project philosophy

The physical organization of my media is independent of its logical presentation.

Jellyfin already indexes my media and obtains metadata from existing NFO files and metadata providers. The plugin should reuse this information wherever possible.

For example, a movie can physically remain in my movie library while logically appearing between two episodes of a television series.

The plugin should act as an organizational layer above the existing Jellyfin library.

## 4. Intended use cases

### Use case A — Combining sequential television series

A simple franchise may consist of multiple independently indexed television series that should be accessible from a single entry.

Example:

Dragon Ball
- Dragon Ball
- Dragon Ball Z
- Dragon Ball Super
- Other related series

The initial proof of concept should use only two existing sequential television series.

Prefer Dragon Ball and Dragon Ball Z if both exist in my library. Otherwise, identify suitable alternatives and report them before choosing the test case.

### Use case B — Pokémon

Pokémon is an example of a more complicated franchise containing:

- Multiple television series.
- Numerous seasons.
- Movies.
- Specials.
- Animated shorts.
- Side stories.
- Featurettes.
- Alternate continuities.

I want the ability to organize all this content beneath a unified Pokémon entry.

Movies and specials should optionally appear within the appropriate season or between specific episodes.

Content that does not belong within the main viewing timeline should be accessible through separate categories.

The plugin should reuse existing media metadata and permit manual corrections where metadata alone cannot determine the appropriate placement.

### Use case C — WWE/WWF

Professional wrestling represents a more advanced chronological organization problem.

Content may include:

- WWF programming.
- WWE programming.
- Raw.
- SmackDown.
- NXT.
- Historical weekly television shows.
- Pay-per-view events.
- Premium live events.
- Documentaries.
- Specials.
- Additional related programming.

Rather than navigating separate series and movie libraries, I want the ability to browse and watch programming in chronological broadcast order.

The plugin should eventually support grouping by:

- Year.
- Month.
- Wrestling era.
- Promotion.
- Show.
- Event type.

Existing broadcast and release dates should be used where available, with manual overrides for missing or inaccurate information.

## 5. Long-term functional requirements

The eventual plugin should support:

- Creating custom franchises.
- Combining existing television series.
- Referencing existing movies and episodes.
- Creating virtual seasons.
- Creating custom categories and story arcs.
- Inserting movies between episodes.
- Associating specials and extras with relevant content.
- Automatic chronological ordering.
- Manual ordering.
- Multiple viewing orders.
- Custom franchise artwork.
- Metadata inheritance.
- Display-name overrides.
- Optional hiding of original library entries.
- Playback through Jellyfin's existing playback system.
- Existing watched status and playback progress.
- Continuous playback across mixed media types.
- Persistence across server restarts.
- Resilience against library scans and metadata refreshes.
- Configuration backups and restoration.
- Safe handling of missing or removed media.

These are long-term requirements, not instructions to implement everything immediately.

### Flattened franchise seasons (added after Phase 1)

A franchise must be able to hold the seasons of multiple television series **directly** beneath one franchise container, with no series-folder layer in between. For example, *Dragon Ball* → *Z Kai* Season 1 … remaining *Z Kai* seasons → *Super* Season 1 … remaining *Super* seasons.

- The franchise browser should support both a **grouped** presentation (series containing their seasons) and a **flattened** presentation.
- Virtual season names, numbering and ordering must be independently configurable without changing Jellyfin metadata.
- Movies, specials and custom categories must later be able to appear alongside these season folders.

## 6. Metadata handling

Reuse existing Jellyfin metadata wherever possible, including:

- Titles.
- Original titles.
- Release dates.
- Broadcast dates.
- Season numbers.
- Episode numbers.
- Descriptions.
- Cast and crew.
- Artwork.
- Ratings.
- Genres.
- TMDB identifiers.
- TVDB identifiers.
- IMDb identifiers.
- Media information.
- Audio tracks.
- Subtitles.
- Chapter information.
- Existing NFO-derived metadata.

The plugin should not unnecessarily parse NFO files independently if Jellyfin already exposes the required information.

Investigate how existing provider identifiers and media paths can help recover franchise references if Jellyfin item IDs change.

Do not assume item IDs are permanently stable without verifying their behavior.

## 7. Architectural restrictions

The following restrictions are mandatory:

- Do not move original media files.
- Do not rename original media files.
- Do not duplicate original media files.
- Do not rewrite existing NFO files.
- Do not overwrite existing media artwork or metadata.
- Do not directly manipulate Jellyfin's internal database.
- Do not delete existing library entries.
- Do not destructively modify existing media entries.
- Do not create duplicate playable entries unless explicitly approved after architectural review.
- Do not modify Jellyfin Server source code without approval.
- Do not modify Jellyfin Web source code without approval.
- Do not introduce unnecessary external services.
- Do not transmit personal library information to third parties.

Supported Jellyfin APIs that indirectly write to the database are permitted when their behavior is understood and they do not destructively modify existing media.

Removing the plugin should leave my original library functional and unaffected.

## 8. Interface expectations

Ideally, franchises should appear as native Jellyfin content rather than ordinary playlists or a disconnected external application.

Investigate whether this can be accomplished through supported plugin interfaces.

The preferred experience would include:

- Franchise browsing.
- Franchise posters.
- Franchise details pages.
- Virtual seasons and categories.
- Mixed movies and television episodes.
- Playback controls.
- Watched indicators.
- Resume playback.
- Continuous viewing.

However, do not promise native integration before verifying that Jellyfin supports it.

If native integration is not practical, investigate alternatives in the following general order:

1. Supported native plugin integration.
2. Plugin-provided custom library views.
3. Plugin-provided web interface.
4. Reuse or extension of collections and playlists.
5. Other non-destructive approaches.
6. Jellyfin Web modifications.
7. Jellyfin Server modifications.

The final two options require explicit approval.

Because this is a personal-use plugin, universal compatibility with every Jellyfin client is not mandatory for the first release.

## 9. Phase 0 — Technical feasibility investigation

Your current assignment is investigation and architecture only.

Inspect the relevant Jellyfin source code corresponding to my installed version.

Investigate:

### Library architecture

- BaseItem and relevant derived types.
- Series, Season, Episode and Movie entities.
- Collections and playlists.
- Folder hierarchies.
- Library managers.
- Item resolution.
- Media indexing.
- Item identifiers.
- Relationships between media items.
- Library query behavior.

### Plugin architecture

- Supported plugin interfaces.
- Plugin initialization and lifecycle.
- Dependency injection.
- Custom API endpoints.
- Configuration storage.
- Custom library providers.
- Virtual folders and views.
- Scheduled tasks.
- Library event subscriptions.
- Plugin-provided interface extensions.

Verify which of these capabilities actually exist in the installed version.

### Metadata

- Access to indexed NFO-derived metadata.
- Artwork retrieval.
- Provider identifiers.
- Broadcast dates.
- Release dates.
- Specials and extras.
- Metadata refresh behavior.

### Playback and user data

- Playback initiation using existing item IDs.
- Watched status.
- Resume positions.
- User-specific playback information.
- Next Up.
- Continue Watching.
- Playback queues.
- Continuous playback across different media types.

Determine whether referencing original items is sufficient to preserve watched status without synchronization.

### Interface feasibility

Determine whether a plugin can:

- Register a custom library.
- Expose a virtual series.
- Display an existing item within multiple logical hierarchies.
- Display movies within television-oriented views.
- Add custom pages to Jellyfin Web.
- Expose custom browsing structures to other clients.
- Hide original entries without deleting them.
- Present native-looking franchise pages.

### Persistence and reliability

Investigate:

- Library rescans.
- Metadata refreshes.
- Deleted and replaced media.
- Changed item identifiers.
- Server restarts.
- Jellyfin upgrades.
- Plugin upgrades.
- Plugin removal.
- Configuration corruption.
- Concurrent access.
- Backup and recovery.

## 10. Evidence requirements

Do not rely exclusively on documentation, assumptions or previous knowledge.

For important findings, provide:

- Jellyfin version or source commit.
- Source repository.
- Relevant source file path.
- Class or interface name.
- Relevant method.
- Explanation of the observed behavior.
- Architectural implications.

Classify findings as:

- Confirmed by source.
- Confirmed by runtime testing.
- Supported by documentation.
- Hypothesis requiring testing.
- Unsupported or unavailable.
- Unresolved.

Do not invent extension points or API capabilities.

If the source contradicts documentation, investigate the discrepancy.

Review existing Jellyfin plugins and related projects for useful implementation patterns, but verify that their approaches remain compatible with the installed Jellyfin version.

## 11. Architectural evaluation

Compare realistic architectural approaches, including:

- Reference-based virtual franchises.
- Custom library views.
- Existing collections or playlists.
- Plugin-provided custom browsing interfaces.
- Virtual media hierarchies.
- Other viable supported approaches.

For each approach, evaluate:

- Implementation complexity.
- Native interface integration.
- Metadata reuse.
- Watched-state preservation.
- Playback compatibility.
- Mixed media support.
- Rescan behavior.
- Upgrade compatibility.
- Risk to the existing library.
- Maintenance burden.
- Suitability for personal use.

Recommend the least invasive approach that satisfies the essential requirements.

Do not overengineer the project to support hypothetical public distribution.

## 12. Initial proof-of-concept requirements

After architecture approval, the initial proof of concept should demonstrate:

- Two existing television series accessible beneath one virtual franchise.
- Dynamic discovery of their existing seasons and episodes.
- Reuse of existing metadata and artwork.
- Playback using the original media items.
- Preservation of watched status and resume positions.
- Persistent franchise configuration.
- Safe removal of the plugin.
- No destructive changes to the underlying library.

Movies, specials, advanced timelines and automatic franchise discovery are not required for the first prototype.

Use an isolated test instance for any experiment that could affect persistent server state.

Do not install experimental builds into the active Jellyfin server without permission.

## 13. Development standards

Prefer:

- C#.
- The .NET version supported by my installed Jellyfin release.
- Official Jellyfin plugin development conventions.
- Minimal dependencies.
- Supported public interfaces.
- Clear separation of concerns.
- Automated testing.
- Explicit error handling.
- Structured logging.
- Reproducible builds.
- Versioned configuration schemas.
- Safe configuration migration.
- Git version control.

Select frontend and persistence technologies only after evaluating the architecture.

Do not introduce frameworks, databases or dependencies simply because they might become useful later.

## 14. Claude model allocation

This project will use multiple Claude models to balance capability and usage consumption.

### Opus 5.5

Responsible for:

- Initial feasibility investigation.
- Jellyfin source analysis.
- Architecture.
- Data model design.
- Security and data integrity review.
- Difficult debugging.
- Cross-layer issues.
- Major architectural decisions.
- Upgrade compatibility investigations.

### Sonnet 5.5

The primary development model, responsible for:

- Routine implementation.
- Plugin development.
- Frontend implementation.
- Automated tests.
- Routine debugging.
- Refactoring.
- Documentation.
- Maintenance.

### Haiku 5.5

Optional for:

- Mechanical changes.
- Simple documentation.
- Formatting.
- Straightforward summaries.

### Fable 5.2

Reserved for exceptional escalation when Opus cannot resolve a critical architectural or technical blocker.

Do not recommend escalation simply because a task is lengthy.

Escalate when:

- Two reasonable implementation attempts fail.
- An architectural assumption proves incorrect.
- A difficult issue spans multiple system layers.
- Existing media or user playback data may be affected.
- An irreversible design decision requires deeper investigation.

Record sufficient context before switching models.

Do not assume subsequent Claude sessions will retain previous conversations.

## 15. Persistent project documentation

Establish a project repository with concise, maintainable documentation.

Create:

- README.md — project purpose, current status and build instructions when available.
- CLAUDE.md — persistent development instructions, restrictions and model allocation.
- FEASIBILITY.md — technical findings with source references.
- ARCHITECTURE.md — recommended architecture and alternatives.
- ROADMAP.md — phased development plan and approval gates.
- DECISIONS.md — architectural decisions and supporting rationale.
- TEST_PLAN.md — acceptance criteria and regression testing.
- HANDOFF.md — current state, next task, blockers and instructions for the next Claude session.

Avoid duplicating the same information across multiple documents.

Keep CLAUDE.md and HANDOFF.md focused enough to minimize recurring context consumption.

Record verified facts rather than speculative progress.

## 16. Usage efficiency

Conserve Claude usage without sacrificing correctness.

- Search source code selectively.
- Avoid repeatedly reading unchanged source files.
- Record important findings once.
- Use existing investigation documents in later sessions.
- Batch related tool operations where practical.
- Avoid unnecessary dependencies and experiments.
- Avoid repetitive explanations.
- Do not repeatedly attempt the same unsuccessful solution.
- Use concise handoffs between models.
- Do not perform implementation work during an investigation-only phase.

Quality and correctness take priority over token savings when existing data or architectural integrity is at risk.

## 17. Proposed development phases

Phase 0 — Environment inspection and technical feasibility.

Phase 1 — Architecture and isolated proof of concept.

Phase 2 — Minimal two-series franchise organizer.

Phase 3 — Persistent configuration and management interface.

Phase 4 — Movies, specials, extras and manual placement.

Phase 5 — Chronological sorting and custom viewing orders.

Phase 6 — Native-looking browsing and playback integration.

Phase 7 — Complex franchise validation using Pokémon.

Phase 8 — Chronological wrestling library validation using WWE/WWF.

Phase 9 — Reliability, upgrade compatibility and maintenance.

Revise this roadmap based on verified technical findings.

## 18. Current assignment and approval gate

You are currently acting as the principal architect and technical investigator.

Begin Phase 0.

1. Inspect the actual development and Jellyfin environment.
2. Identify the installed Jellyfin version.
3. Obtain or inspect the corresponding source code.
4. Investigate the necessary plugin extension points.
5. Evaluate architectural alternatives.
6. Identify an appropriate two-series test case from my existing library, if safely accessible.
7. Establish the project documentation.
8. Recommend an architecture supported by evidence.
9. Identify unresolved questions and technical blockers.
10. Prepare a concise handoff for Sonnet 5.5.

Stop at the Phase 0 architecture approval gate.

Do not begin production plugin implementation.

Do not modify my active Jellyfin installation.

Do not make destructive changes.

Do not claim functionality has been verified unless it has actually been tested or confirmed through source inspection.