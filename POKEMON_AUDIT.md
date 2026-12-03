# Phase 7.0: Pokémon media and metadata audit (2026-12-02)

**Status: audit complete, read-only. No file, NFO, artwork, library or Jellyfin setting was changed; no scan or refresh was triggered. A plan is proposed below and awaits approval.** Tags: [RUN] observed on disk, [SRC] confirmed in Jellyfin 12.4 source, [DOC] public reference page, [HYP] inference, to be confirmed.

## 0. Method and limits
- Filesystem: `/mnt/disk1/Anime/Pokemon` (566 GB). Every `.nfo` (1,347) was parsed with a script (read-only). Nothing Pokémon-related exists in `/mnt/media/Movies`, `/mnt/media/TV_SHOWS` or elsewhere under `/mnt/media` and `/mnt/disk1` (the only other hits are ROM backups and recomp projects, not media).
- **Jellyfin's current identification could not be queried.** Read-only GETs against the production API were denied by the permission classifier, and I did not work around that. The NFOs are used as evidence instead: the NFO saver is on, and 1,334 of the 1,347 NFOs were rewritten on 2026-11-27 (13:55-14:04) by Jellyfin, so they mirror its database as of that date [RUN]. **Open item:** a live comparison (item names, types, IDs, watched state) needs your permission for read-only `GET /Items` on production, or an export you provide.
- Reference data: TheTVDB pages (series 76703) were read by a research subagent [DOC]. **TMDb returned 403 and Bulbapedia was unreachable**, so TMDb movie IDs and official English titles are not verified here; English titles below are from general knowledge [HYP] unless marked [DOC].
- Jellyfin source (v12.4 sparse clone in the session scratchpad): `Episode.GetUserDataKeys` [SRC].

## 1. Inventory
Everything is one TV series folder, `Pokemon/` (`tvshow.nfo`: title "Pokémon", tvdb 76703, tmdb 60572, imdb tt0168366, `displayorder` aired). Layout: `Season 1`…`Season 25` (main series, files `Pokémon - NxMM - Title.mkv` + `.nfo` + `-thumb.jpg`) and `Season 0` (everything else).

| Area | Video files | Notes |
|---|---|---|
| Season 1-25 main series | 1,223 | all have NFOs; per-season posters distinct; season NFOs present |
| Season 0, loose theatrical films | 24 | `[Anime Time] Pokemon - 001…019` (two files share 014) + 4 unnumbered |
| Season 0 / Pokemon Chronicles | 20 | 22 episodes; "001-003" is one 60-minute file |
| Season 0 / Shorts | 13 | |
| Season 0 / Specials (root) | 7 | Detective Pikachu, Mewtwo Prologue, Mewtwo Returns, Arceus Chronicles, Mastermind of Mirage, Distant Blue Sky, Legend of X, Y and Z |
| Specials / Mega Evolution | 4 | |
| Specials / Mystery Dungeon | 3 | |
| Specials / `Orgins` (sic) | 4 | Pokémon Origins |
| Specials / Pokemon Concierge | 4 | |
| Specials / Pokemon Generations | 18 | 3-5 minutes each |
| **Season 0 total** | **97** | 111 GB |

The 24 theatrical films are complete (films 1-13, both Victini films, Kyurem, Genesect, Diancie, Hoopa, Volcanion, I Choose You, The Power of Us, Mewtwo Strikes Back Evolution, Secrets of the Jungle). No two mkv files have the same size (no duplicate copies), and there are no samples, other video containers or subtitle files.

## 2. Core finding (root cause) [RUN]
Season 0 holds 97 files that are not episodes of the main series, but Jellyfin matched most of them **by episode number** to unrelated entries of the provider's Season 0 list. The file name "001 - The First Movie" is read as Season 0, Episode 1, which the provider list calls "Pocket Monsters, Fall Special!". Per file (from its NFO): **2 correct, 18 unidentified (title is the raw file name, no provider IDs), 77 wrongly identified.** Of the 77, 11 were pushed into the main series as **Season 1 Episode 44/45/48** (real, existing episodes "The Problem with Paras", "The Song of Jigglypuff", "Holy Matrimony!").

Visible consequences: wrong titles, plots, air dates and provider IDs (the same tvdb ID on 3-9 different files), and **one artwork image reused for every file with the same episode number** (the `-thumb.jpg` files of `004 - 4Ever`, `Chronicles 004`, `Generations 004`, `Concierge 004` and `Mega Evolution Special 4` are byte-identical; likewise for 002, 005, 006, 010).

The season/episode numbers in these NFOs are not those of TheTVDB's *current* Season 0 (TVDB now has E01 = Mewtwo Strikes Back; the NFOs say E01 = "Fall Special"), so the list Jellyfin matched against is a different or older one [DOC]/[RUN]. Any renaming that depends on special numbers must be validated against the provider Jellyfin actually queries before it is executed.

### Impact on watched state and resume [SRC]
`Episode.GetUserDataKeys()` builds the key from the series key plus `ParentIndexNumber` (000) and `IndexNumber` (000). Episodes with the same season and episode number therefore **share one watched/resume record**. Today that is 22 shared keys covering 78 items (largest: S1E44 ×9 including the genuine episode, S0E1 ×5, S0E4 ×5). Playing or marking one of them marks the others, and the real S1E44/45/48 are affected. Item IDs are MD5(type+path) (project facts I1-I3): renaming or moving a file changes its ID, and changing its season/episode changes its watched key. The current watched state of the Pokémon files could not be read (§0), so what a change would lose is unknown until it is exported.

## 3. Findings

### 3.1 Confirmed corrections required
Paths are under `Pokemon/Season 0`. "Expected" is from the file name and runtime, cross-checked with TheTVDB [DOC].

| # | Path | Current identification (NFO) | Expected | Recommended change | Evidence | Confidence |
|---|---|---|---|---|---|---|
| C1 | 20 loose film files `[Anime Time] Pokemon - 001…019` | Titles and IDs of unrelated specials ("Pocket Monsters, Fall Special!", "Pikachu's Winter Vacation", "Slowking's Day", "Masara Town recaps"…) | The film named in the file (table 3.5) | Re-identify as films (Movies library, `[tmdbid-]` folder per film) or as specials with unique numbers (§5); drop the wrong NFO fields | NFO title and air date vs file name and runtime (74-105 min vs 20-min specials); duplicate thumbs | High |
| C2 | `Pokemon The Movie - I Choose You`, `… The Power Of Us` | Season 1 Episode 45 "The Song of Jigglypuff" (shares a key with the real S1E45) | Films, 2017 and 2018 | as C1; both leave main Season 1 | NFO season 1 / episode 45 | High |
| C3 | `Pokemon Mewtwo Strikes Back Evolution`, `Pokemon The Movie - Secrets Of The Jungle` | Unidentified (title = file name, no IDs) | Films, 2019 and 2020 | as C1 | NFO | High |
| C4 | `Specials/`: `Mewtwo - Prologue To Awakening`, `Mewtwo Returns`, `The Mastermind Of Mirage Pokemon`, `Pokemon Special - Distant Blue Sky`, `Pokemon Specials - The Legend Of Xyand Z`; `Orgins/` ×4 | Season 1 Episode 44 ("The Problem with Paras") or 48 ("Holy Matrimony!"); 9 items on one watched key with the real episode | Specials (runtimes 20-63 min fit the real programmes) | Give each its own Season 0 identity (§5) so none shares S1E44/48 | NFO `season 1`, `episode 44/48`; real files exist as Season 1 `1x44`, `1x48` | High |
| C5 | `Pokemon Chronicles/` ×20 (22 episodes) | Titles of unrelated specials by episode number (e.g. file 007 "We're No Angels" is tagged "Slowking's Day") | The Chronicles episodes named in the file | Re-identify (§5); keep as a Chronicles group | NFO vs file name | High |
| C6 | `Specials/Pokemon Generations/` ×18, `Pokemon Concierge/` ×4, `Mega Evolution/` ×4, `Orgins/` ×4 | Season 0 episodes 1-18 / 1-4 of unrelated specials | Their own mini-series (Generations 2016, Concierge 2023, Origins 2013, Mega Evolution specials 2014-15) | Identify as separate series or numbered specials (§5) | NFO titles vs file names; durations (Generations 3-5 min) | High |
| C7 | `Specials/[Anime Time] Pokemon - Detective Pikachu.mkv` (104 min, 4.5 GB) | Unidentified special | Probably the **2019 live-action film "Pokémon Detective Pikachu"** (104 min), not an anime special | Treat as a movie, `Pokemon Detective Pikachu (2019)` | Runtime matches; no anime special that long [HYP, needs a look at the file] | Medium-high |
| C8 | 11 shorts (`Camp Pikachu`, `Eevee And Friends`, `Meloetta's Moonlight Serenade`, `Mewtwo's Origin`, `Pikachu & Pichu`, `…Music Squad`, `Island Adventure!`, `Pikaboo`, `Rescue Adventure`, `Winter Vacation 2…`, `What's This Key`), 3 Mystery Dungeon, `The Arceus Chronicles` | Title is the raw file name including "[Anime Time]", no provider IDs | Official titles (TVDB lists most shorts as Season 0 specials, 1998-2015) [DOC] | Provide identity (IDs or NFO fixes) | NFO | High |
| C9 | Two films numbered `014` (`Black Victini and Reshiram`, `White Victini and Zekrom`) | Both "The Legend of Thunder!" (S0E14), same artwork | Two different films released on the same day (2011-07-16) | Distinct identity; they are films 14 and 15, so `015…019` are numbered one too low | file names, NFO | High |
| C10 | Season 0 numbering collisions (22 shared keys, 78 items) | One watched/resume record per key [SRC] | One per item | Resolved by C1-C9; afterwards verify no (season, episode) pair repeats | `Episode.GetUserDataKeys` | High |

### 3.2 Ambiguous items requiring manual identification
- **Which provider list Jellyfin queried for Season 0**, and therefore which numbers are "right". The NFO numbering (E1 Fall Special, E2 Birth of Mewtwo, E3 Pikachu's Winter Vacation …) matches TheTVDB's current Season 0 not at all and TMDb's unverifiably (unreachable). Resolve this before choosing any numbering scheme.
- **Victini film naming.** The English titles ("Black—Victini and Reshiram", "White—Victini and Zekrom") appear to swap the Japanese hero names (TVDB E22 "…Black Hero Zekrom", E29 "…White Hero Reshiram") [DOC/HYP]. The file names follow the English release; no rename is needed, but a provider match must pair them correctly.
- **Pokémon Chronicles overlap.** 001-003 (60 min) is "The Legend of Thunder", which TVDB also lists as a separate Japanese special; 004 and 022 are Pikachu's Winter Vacation packagings. The Chronicles are English-dub repackagings of Japanese specials [HYP]: decide whether to keep them as a Chronicles group or merge them with the specials list.
- **`Mewtwo's Origin` (10 min)** vs TVDB "The Birth of Mewtwo" (1998): possibly a different cut.
- **`Season 9`, `9x26 … part1` / `part2`.** Two files for one episode. Jellyfin's multi-part naming (`- part1`, `- part2`) should stack them, but the `part2` NFO is a stray `<movie>` document with no season/episode and an artwork path inside Jellyfin's metadata folder [RUN]. TVDB lists the pair as S09E26 and S09E27, same air date [DOC]. Needs a live look at how Jellyfin presents it.
- **Gaps in the main series** (not errors in the files): S2E10, S2E19, S5E41, S8E28, S10E48, S12E16 and S25E29/31/36/38 have no file. TVDB does not mark them unaired [DOC]; you may simply not have them. Check before treating them as missing.
- **Seasons 14-25 follow "official/DVD" order** (Season 25 = Ultimate Journeys; aired order has only 20 seasons) while `tvshow.nfo` says `displayorder aired`. The NFO titles match the file names throughout, so this is consistent today [RUN]; do not change the display order.
- **Detective Pikachu:** movie or special (C7).

### 3.3 Optional improvements (no functional need)
- Typo folder `Specials/Orgins` → `Origins`; typo in `Mystery Dungeo - Team Go-Getters…`; `Xyand Z` spacing; the `[Anime Time]` prefix; the double space in `Pokemon  - 001`. Renaming changes item IDs, so do it only together with the C-group work, never alone.
- Main-series files such as `25X01` use an uppercase X; they parse correctly and the titles match.
- The `Specials` and `Shorts` sub-folders are ignored by Jellyfin but help humans; keep them.

### 3.4 Correct and requiring no change
- **Seasons 1-25: file name, season, episode and title agree in every NFO** except spelling variants (e.g. "Haunter vs. Kadabra" / "Versus", "Goin' Apricorn" / "Going Apricorn!"); 0 numbering conflicts [RUN]. Provider IDs are present on all but the one stray part-2 NFO. No duplicate files, no samples. Do not touch them.
- Season posters (`season01…25-poster.jpg`) and series art (`folder`, `backdrop`, `banner`, `logo`, `landscape`) are all distinct images; season NFOs carry plausible premiere dates (S14 2010-09-23, S19 2015-10-29, S20 2016-11-17, S25 2021-12-17).
- **`Pikachu's Vacation`** (S0E19, 1998) and **`Gotta Dance!!`** (S0E27, 2003) in `Shorts` are identified correctly.
- The multi-episode name `Chronicles - 001-003` is a valid multi-episode pattern.
- Watched/resume of Seasons 1-25 is unaffected by anything above, except S1E44/45/48 (C2, C4).

### 3.5 Expected identification of the 24 films (for C1-C3, C9)
JP release dates and TVDB numbers from TheTVDB [DOC]; English titles [HYP]. The TVDB special numbers are *reference only* (§2).

| File | Film | JP release | TVDB S00 |
|---|---|---|---|
| 001 The First Movie (1999) | Mewtwo Strikes Back (US: The First Movie) | 1998-07-18 | E01 |
| 002 The Movie 2000 | Revelation: Lugia | 1999-07-17 | E02 |
| 003 The Movie 3 | Spell of the Unown: Entei | 2000-07-08 | E03 |
| 004 4Ever | Celebi: The Voice of the Forest | 2001-07-07 | E05 |
| 005 Heroes | Guardian of the Water City (Latias and Latios) | 2002-07-13 | E06 |
| 006 Jirachi Wish Maker | Wishing Star Jirachi | 2003-07-19 | E07 |
| 007 Destiny Deoxys | Deoxys, the Visitor | 2004-07-17 | E08 |
| 008 Lucario and the Mystery of Mew | Mew and the Wave Guiding Hero Lucario | 2005-07-16 | E09 |
| 009 Ranger and the Temple of the Sea | Pokémon Ranger and the Prince of the Sea Manaphy | 2006-07-15 | E12 |
| 010 The Rise of Darkrai | Dialga vs Palkia vs Darkrai | 2007-07-14 | E13 |
| 011 Giratina and the Sky Warrior | Giratina and the Sky's Bouquet Shaymin | 2008-07-19 | E15 |
| 012 Arceus and the Jewel of Life | Arceus: Conquering the Spacetime | 2009-07-18 | E17 |
| 013 Zoroark: Master of Illusions | Phantom Ruler Zoroark | 2010-07-10 | E21 |
| 014 Black – Victini and Reshiram | one of the two Victini films (see 3.2) | 2011-07-16 | E22 or E29 |
| 014 White – Victini and Zekrom | the other | 2011-07-16 | E29 or E22 |
| 015 Kyurem vs. the Sword of Justice | Kyurem vs the Sacred Swordsman Keldeo | 2012-07-14 | E30 |
| 016 Genesect and the Legend Awakened | Genesect: Mewtwo Awakens | 2013-07-13 | E48 |
| 017 Diancie and the Cocoon of Destruction | Cocoon of Destruction and Diancie | 2014-07-19 | E54 |
| 018 Hoopa and the Clash of Ages | Ring Demon Hoopa | 2015-07-18 | E60 |
| 019 Volcanion and the Mechanical Marvel | Volcanion and the Mechanical Magearna | 2016-07-16 | E63 |
| I Choose You! | I Choose You! | 2017 (TVDB 2017-07-06) | E65 |
| The Power of Us | The Power of Us | 2018-07-13 | E70 |
| Mewtwo Strikes Back Evolution | same | 2019-07-12 | E71 |
| Secrets of the Jungle | Coco | 2020-12-25 | E80 |

## 4. Provider identifier health
- Series: tmdb 60572, tvdb 76703, imdb tt0168366, tvrage 31 and zap2it are present and consistent with TVDB [DOC].
- Main series: tvdb and tmdb episode IDs are present on every file except the stray part-2 NFO.
- Season 0: **the same tvdb ID sits on several different files** (316023 ×8, 394460 ×6, 316019 ×5, 316020/394459/4231613/4231791 ×4 …), IMDb IDs of one film are attached to a TV special (e.g. tt0190641 on "Fall Special"), and 18 files have no ID at all. These IDs cannot be trusted as keys for franchise membership until the files are re-identified. (For the plugin, item IDs, not provider IDs, remain the safe reference.)

## 5. Proposed correction plan (smallest change that fixes identity; nothing executed)
**Step 0, before any change (needs your OK):** (a) a read-only export of the Pokémon items from production (names, types, IDs, played/resume) to know what a change would lose; (b) find out which provider and numbering Jellyfin uses for Season 0 (TMDb vs TVDB); (c) obtain verified TMDb movie IDs for the 24 films and for the live-action Detective Pikachu (TMDb was unreachable here); (d) back up the NFOs first (an `nfo-backup.tar.gz` practice already exists).

Two options for the 97 Season 0 files; I recommend **B for the films and A for everything else**:
- **A. Keep in the series, fix identity with unique Season 0 numbering.** Rename each file to `Pokémon - S00E<n> - <official title>.mkv`, with `n` from the verified provider list, or from a reserved local range (for example E901 and up) where the provider has no entry, with the NFO supplying title and plot. Smallest churn, no cross-library move. Identity relies on the provider list being stable (it has already changed once, §2), so items without a provider entry should rely on local NFO values.
- **B. Move the 24 films to the Movies library** (`/mnt/media/Movies/<Title> (<year>) [tmdbid-N]/…`). Gives correct classification and TMDb movie matching. It is a cross-disk move, so the files get new item IDs and lose watched state unless re-applied (below). It is also what a future Pokémon franchise will want: films as movies, series as series.

By group: films (24) → B. Detective Pikachu → B (after a look at the file). Chronicles, Generations, Origins, Concierge, Mega Evolution, Mystery Dungeon, shorts and the other specials → A. Optional later: give each mini-series its own Series folder with its own `tvshow.nfo`, which fixes the numbering naturally and is the more robust form for Generations, Concierge and Origins (to decide with you).

After the file changes: remove the stale NFOs of changed files, let Jellyfin write fresh ones in a controlled refresh (a refresh writes NFOs, so only with your explicit approval), then verify that no (season, episode) pair repeats and that S1E44/45/48 each map to a single file.

**Watched state and IDs:** renames and moves change item IDs, and changed season/episode numbers change watched keys [SRC]. Before executing, export played/resume for the affected items and re-apply them through the API to the new IDs. Seasons 1-25 are untouched, so their IDs and watch history are unaffected.

## 6. Decisions needed
1. Permission for a read-only production export of the Pokémon items (§0, Step 0a).
2. Option A vs B per group (recommended split above) and whether each mini-series should become its own Series.
3. A source for verified TMDb/TVDB IDs (a TMDb API key you provide, or you check the pages), because TMDb was unreachable from here.
4. Whether to confirm that Detective Pikachu is the 2019 live-action film (a quick look at the file).

## 7. Evidence log
Raw tables lived in the session scratchpad (`scan.py` and its `nfo.json`); every command was read-only (`find`, `ls`, `grep`, XML parsing, `md5sum`, `du`). Key counts: 1,347 NFOs (1,319 episodedetails, 26 season, 1 tvshow, 1 movie); 1,320 mkv; Season 0 = 97 video files; 22 shared (season, episode) keys covering 78 items; NFO `dateadded` values range from 2024-06-21 to 2026-11-27, NFO file times mostly 2026-11-27. Source: `MediaBrowser.Controller/Entities/TV/Episode.cs`, `GetUserDataKeys` (v12.4).

## 8. Phase 7.1 preparation: final identification, mapping and migration design (nothing executed)

Tooling: `tools/pokemon/` (`mapping.csv`, `export_pokemon_items.py`, `analyze_state.py`, `tmdb_lookup.py`, `migrate.py`, `restore_state.py`, `test_migrate.py`). The migration tests (5, synthetic files, cross-filesystem copy included) pass. A dry run against the real library (plan written outside the repo, media read only) reports 78 files, 0 errors, 0 destination conflicts: 32 cross-disk copies (74.2 GB) and 46 same-disk renames; 156 sidecars to archive.

### 8.1 Identifications
- **Detective Pikachu [RUN]**: the 2019 live-action film (Wikidata Q-id in mapping.csv, TMDb movie id from Wikidata). Evidence: 1920x804 Blu-ray remux, 104:29, 17 PGS subtitle tracks, chapters including Credits, a frame at 40:00 with live actors and a CGI Charizard. Embedded subtitles travel with the file; there are no external subtitle files anywhere in Season 0.
- **Victini pair**: the files are named after the two English releases (Black - Victini and Reshiram, White - Victini and Zekrom). Wikidata lists them as separate items with separate TMDb ids. Frame comparison was inconclusive, so the pairing is by file name only [HYP for audio/video content]. `tmdb_lookup.py verify` will print TMDb's title next to each id; the two rows must be checked by eye before approval.
- **Chronicles overlap [RUN]**: there are no duplicate files. No two files share a size, and the five pairs with near-equal duration differ in resolution and encode (Chronicles is 1440x1080, the shorts 640x480/848x480/1280x720). The overlap is only in title: Pikachu's Winter Vacation 1/2 appear as Chronicles 004/022 (1440x1080) and as separate shorts (640x480). They are different encodes of the same episodes, so both are kept; D5 below asks whether to keep the shorts copies.
- **Provider IDs [DOC]**: 24 films, Detective Pikachu, the 4 miniseries and 7 shorts/specials have IDs from Wikidata cross-references (TMDb, IMDb). TMDb itself was unreachable from here (HTTP 403), so none is TMDb-confirmed. Run `tmdb_lookup.py verify` with your key before approval.
- **Still unidentified (19 files, held, not moved)**: Camp Pikachu, Gotta Dance, Meloetta's Moonlight Serenade, Mewtwo's Origin, Pikachu's Island Adventure, Pikachu's Pikaboo, Pikachu's Vacation, Pikachu's Winter Vacation 2, Mewtwo Prologue to Awakening, The Arceus Chronicles, Distant Blue Sky, The Legend of X, Y and Z, Mega Evolution Special 1-4, Mystery Dungeon x3. Accessible sources gave no usable record. `tmdb_lookup.py search` produces candidates for you to pick from. Nothing is guessed.

### 8.2 Mapping (`tools/pokemon/mapping.csv`, 97 rows, every Season 0 video exactly once)
| Group | Files | Action | Destination |
|---|---|---|---|
| Theatrical films | 24 | copy + verify (other disk) | `/mnt/media/Movies/<Title> (<Year>) [tmdbid-N]/<Title> (<Year>).mkv` |
| Detective Pikachu | 1 | copy + verify | `/mnt/media/Movies/Pokémon Detective Pikachu (2019) [tmdbid-N]/` |
| Shorts/specials with a TMDb movie record | 7 | copy + verify, pending D3 | Movies folder or a shorts folder |
| Chronicles / Origins / Generations / Concierge | 46 | same-disk rename | `/mnt/disk1/Anime/<Series> (<Year>) [tmdbid-N]/Season 01/<Series> - S01Exx - <Title>.mkv` |
| Unidentified | 19 | hold | stays where it is |
Sidecars (`.nfo`, `-thumb.jpg`, any subtitle files) are archived into the plan directory, not moved: the NFOs carry the wrong identities and Jellyfin writes fresh ones. Season-level `season.nfo` and `season-specials-poster.jpg` stay with the remaining series. Episode numbers of the miniseries come from file names and are marked "needs lookup" until `tmdb_lookup.py episodes` compares them to TMDb's lists.

### 8.3 Conflicts and data-loss risks
- Destination conflicts: none today (checked case-insensitively, including leftover `.part` files). `migrate.py` refuses to run if one appears.
- Names: `:` and `?` are removed or replaced, which can differ from Jellyfin's own folder naming; harmless because the `[tmdbid-]` tag decides identity.
- **Item IDs change for every moved file** (path-based, I1-I3). Watched state follows provider keys only where Jellyfin keeps them (I4); plugin franchise membership of these files, if any, must be re-projected (I5). The Pokémon series itself stays one series, so franchise links to it are unaffected.
- 74 GB must be copied across filesystems; the plan checks free space with a 5 GB margin. Sources of copies stay until `finalize`.
- A Jellyfin scan between execute and a verified state would register duplicates temporarily; run the stages with library scans paused or accept a short overlap.
- Source `.nfo` and thumbs are never deleted by the tool; they stay beside the (left or removed) source and remain in the plan archive.

### 8.4 Watched-state collisions (`analyze_state.py`) [SRC]
State is keyed by series + season number + episode number. Classification per user and item:
- **unique**: its (season, episode) pair is used by one file only, so the state truly belongs to it and `restore_state.py` can restore it by verified identity (same sha256 at the destination, matched by exact destination path).
- **ambiguous**: it shares the pair with another file (e.g. Season 0 episode 1 is shared by a film, a short and a special; 11 files share S1E44/45/48 with genuine episodes). The data cannot show which file the user watched, so these are reported and skipped, not guessed. You can set them by hand afterwards.
- **genuine**: the real main-series episode that others collided with. Its state stays; those episodes never move.
- Movies already in the Movies library are unaffected. Exact counts need the export (the audit could not read production).

### 8.5 Migration procedure (reversible, `migrate.py`)
1. `manifest --hash` writes plan.json (source and destination manifests, sha256 of every file and sidecar, tamper-evident plan hash).
2. `dry-run` re-validates against the disk: sources unchanged, destinations free, roots, names, space; writes nothing; exit 1 on any error.
3. `execute --execute --confirm <plan sha>`: archive sidecars, then same-disk atomic rename, or copy to `.part`, fsync, re-hash, hard-link into place (never overwrites). Every step goes to `journal.jsonl`.
4. `verify` re-hashes all destinations. Then library scan, review in Jellyfin, `restore_state.py` (dry run, then `--apply`).
5. `finalize` removes the sources of verified copies, only after both sides re-hash equal. Last, separate approval.
6. `rollback --execute` at any stage reverses from the disk state (renames back, deletes verified unfinalized copies, copies finalized files back with verification, removes created directories) and refuses to overwrite.
Before step 3, also take a copy of Jellyfin's NFO files and `/var/lib/jellyfin` data only with your explicit permission (CLAUDE.md forbids touching production); the Pokémon NFOs are archived by the tool.

### 8.6 Export and TMDb key (what you run)
```
umask 077; mkdir -p ~/.config/jfu; read -rs -p "Jellyfin API key: " K; printf '%s' "$K" > ~/.config/jfu/jellyfin-key; unset K
python3 tools/pokemon/export_pokemon_items.py --url http://localhost:8096 --out ~/pokemon-export
python3 tools/pokemon/analyze_state.py ~/pokemon-export/pokemon_items.json --mapping tools/pokemon/mapping.csv --out ~/pokemon-export/state_classification.csv
umask 077; read -rs -p "TMDb key: " K; printf '%s' "$K" > ~/.config/jfu/tmdb-key; unset K
python3 tools/pokemon/tmdb_lookup.py verify --out ~/pokemon-export/review_verify.csv
```
GET only; keys are read from files (mode 600) or environment variables, never printed, logged or passed as arguments; output is mode 600 and outside Git. Delete the API keys afterwards. `tmdb_lookup.py` sends only public titles and ids to TMDb.

### 8.7 Decisions for the Phase 7.1 gate
- D1 Approve the mapping for the 25 films (after `verify` shows OK for all, especially the Victini pair).
- D2 Miniseries folder names and years (Origins, Generations, Concierge, Chronicles) and Season 01 numbering.
- D3 The 7 shorts/specials that have TMDb movie records: Movies library, or keep in a separate Pokémon shorts folder.
- D4 The 19 unidentified files: identify via `tmdb_lookup.py search`, or leave them in place.
- D5 Keep both copies of Pikachu's Winter Vacation 1/2 (shorts and Chronicles)?
- D6 Ambiguous watched states: accept loss or set by hand.
- D7 Permission for the production export and for the real migration run (with pause of scans).

## 9. Final migration validation (2026-12-02; nothing executed)
- **Decisions applied**: 25 films and the 7 shorts/specials with TMDb movie records go to Movies; Chronicles, Origins, Generations, Concierge become series; 19 files held; both Winter Vacation encodes kept; Seasons 1-25 unchanged. No "Evolutions" files exist in the library. Two of the seven (Mewtwo Returns, The Mastermind of Mirage Pokémon) began as TV specials but have TMDb movie records.
- **Victini resolved [RUN]**: the "Black" file shows the BLACK title card (fire, Reshiram), the "White" file the WHITE card (Zekrom); the two files have different title timing (290.6 s vs 279.7 s) and sizes, so they are distinct cuts and the names are right.
- **Provider IDs**: all 36 movie/series ids are consistent with Wikidata (instance type film or series, year matches the file mapping, IMDb id present). Item types were checked: no album or episode item was selected. TMDb itself was unreachable (HTTP 403) and no key was available, so TMDb confirmation (`tmdb_lookup.py verify`) is still required; miniseries episode numbers and series years rest on file names until `tmdb_lookup.py episodes` runs.
- **Space [RUN]**: `/mnt/media` has 8.9 TB free for 74 GB of film copies, `/mnt/disk1` 13 TB free; both XFS, different filesystems; destination roots are group-writable (dry-run checks write access for the running user).
- **Final manifest** (`tools/pokemon/manifest/`): 78 files, 105.3 GB, sha256 of every file and all 156 sidecars (78 NFO + 78 thumbnails), plan sha256 `f5754e5ea3b4c909e8b3699df7d8a98cd1e15fb1cebfc71e2aea57482fbadf7a`. `dry-run` against the live library: 0 errors, 0 warnings, 32 copies and 46 renames, no destination exists, no hash collisions between files (so no hidden duplicates). Embedded content that the byte-identical copy preserves and `verify` re-checks by ffprobe: 59 files with chapters, 1 file with 17 subtitle streams (Detective Pikachu); there are no external subtitle files.
- **Safeguards (all tested)**: interrupted or killed copy (.part written beside the target, journaled begin/end, removed on failure or by rollback; a foreign .part blocks the run and is never deleted), disk full, insufficient space (refused before anything runs), destination conflict (also one appearing after the dry run, and case variants), checksum mismatch (partial copy removed, nothing else changes), partial rollback (continues past a file that was edited since, reports it, exit 1), `execute --resume`, finalize refuses when a copy no longer matches, unwritable root, tampered plan.
- **Recoverability of the wrong NFOs and artwork**: the NFOs and thumbnails are copied into `plan/sidecars/<row>/` with their hashes (checked at execute and by `verify`) and are also left untouched beside the sources; neither is deleted by any command. `finalize` removes only video files.
- **Playback state**: restore matches by exact destination path, only for items classed "unique"; ambiguous records stay in the export file and are never assigned. Fixed during validation: the first `restore_state.py` used a `Path` filter that `/Items` does not provide [SRC].
- **Residual risks**: (1) item ids change for every moved file, so franchise membership of moved items must be re-projected by the plugin; (2) a library scan during execute could briefly show both copies, so pause scans; (3) TMDb confirmation pending; (4) the export has not been run against the production server, so unique/ambiguous counts are unknown; (5) the NFO saver will write new NFOs for the moved items, which is expected.

## 10. Export and provider verification results (2026-12-02; user-run export, TMDb key; nothing executed)
- **Playback state [RUN]**: 1,333 items exported for user `rob`. Only 2 items have any playback state, both unique and both in Seasons 1-25, which do not move: S9E26 "Pokémon Ranger! Deoxys' Crisis!" (played) and S1E38 "Cyber Soldier Porygon" (resume at 9,231,876,340 ticks, about 15.4 min). **0 ambiguous records and no Season 0 item has any state, so nothing needs restoring** (`restore_state.py` will find nothing to do). The export is kept anyway.
- **TMDb verification of 36 ids [RUN]**: 33 agree with Wikidata on title, year and IMDb id. Findings:
  - **Pokémon Origins: real conflict, fixed.** Wikidata's TMDb id 245170 is a Marathi series. The correct record is TMDb tv **61295** (first aired 2013-10-02, 4 episodes "File 1: Red" to "File 4: Charizard", IMDb tt3218680 equal to Wikidata's). Mapping and destination folder now use 61295.
  - 4Ever (12600) and Pokémon Ranger and the Temple of the Sea (16808): title and release date match TMDb exactly but the IMDb ids differ from Wikidata's (TMDb tt0287635 / tt1000095). Non-blocking: Jellyfin identity is the TMDb id in the folder tag; the IMDb difference is on the Wikidata or IMDb side [HYP: duplicate IMDb entries for one film].
  - Victini: TMDb titles for 115223 (Black - Victini and Reshiram) and 88557 (White - Victini and Zekrom) match the file names and the title cards seen in the files.
- **Episode numbering [RUN]**: Generations (18), Concierge (4, TMDb has 8 so 4 episodes have no file) and Origins (4) match TMDb. **Chronicles did not**: TMDb's series has 16 episodes in the English broadcast order, while the file numbers (001-022) follow another order. 16 files match TMDb titles exactly and were **renumbered to TMDb's numbers** (e.g. file 005 becomes S01E01, 019 becomes S01E06). Re-check after the change: all numbers agree with TMDb.
- **Four Chronicles files are not TMDb series episodes and are now held (not moved), decisions needed:**
  - D8 `001-003 The Legend Of Thunder, Part 1-3` (60.5 min): TMDb has a movie 295613 "Pokémon Chronicles: The Legend of Thunder!" (2001-12-30, 69 min). Proposal: move to Movies.
  - D9 `004 Pikachu's Winter Vacation (Delibird's Dilemma And Snorlax Snowman)` (19.5 min) matches TMDb movie 791427 (1998, 19 min); `022 ... (Christmas Night And Kanga Games)` (17.9 min) is ambiguous between 268998 (Winter Vacation 2, 1999, 22 min) and 791437 (Pichu & Pikachu's Winter Vacation 2001, 39 min). The loose short "Winter Vacation 2 - Winter Games And Stantler's Little Helpers" (22.1 min) is also unresolved. Both encodes are retained as decided.
  - `020 Trouble In Big Town`: no TMDb series episode, movie or search hit; stays in place.
  - Also now TMDb-verified but outside the approved 7: "Pikachu's Vacation" is TMDb movie 33376 (1998-07-18, 23 min); proposal D10 move to Movies like the other shorts.
- **Revised manifest** (supersedes section 9): 74 files, 101.2 GB, 32 copies and 42 renames, plan sha256 `73f470400d87a274aee80ab294b42951c975a1a059141f84455b9dd900ab68f5`. Dry-run 0 errors; `preflight` re-read every source and sidecar: **MANIFEST MATCHES THE FILESYSTEM**. Held files: 19 earlier + 4 Chronicles = 23.

## 11. Final decisions and approved manifest (2026-12-02; migration authorized, not yet run)
- **Decisions recorded**: D8 Legend of Thunder (001-003) held for later investigation, never merged, remuxed or modified. D9 file 004 held: the condition "content confirmed to match TMDb 791427" is **not met** (runtime 19.5 min fits, but frames show Gen-2 Pokémon such as Chikorita and the file is titled Delibird's Dilemma / Snorlax Snowman; secondary sources found by web search, Bulbapedia and dogasu summaries not fetched in full, place those segments in the Dec 2000 special TMDb 791437, and Christmas Night + Kanga Games in the 1998 special 791427 [DOC, unverified]). File 022 held (ambiguous), 020 Trouble in Big Town and the loose Winter Vacation 2 untouched, all other unresolved files in place. D10 Pikachu's Vacation approved for Movies as TMDb 33376.
- **Playback**: the two records (S9E26 played; S1E38 resume 9,231,876,340 ticks) belong to unchanged main-series episodes; no restoration is needed, `postcheck.py` verifies they stay unchanged after the scan.
- **Final manifest** (`tools/pokemon/manifest/`): **75 files, 102.1 GB**, plan sha256 `9fb2919883ec663b9d652975b3e29efa1619c5991021ea11afa91f1a66fcc71c`. 25 films (24 anime + Detective Pikachu) + 8 shorts/specials to Movies (33 cross-disk copies, 75.1 GB); 42 same-disk renames into 4 series folders (Chronicles 16, Origins 4, Generations 18, Concierge 4). 37 distinct TMDb ids, 0 duplicate destinations, 150 sidecars archived (75 NFOs, 75 thumbnails). Dry-run: 0 errors, 0 warnings, no destination exists. `preflight` (full re-hash): **MANIFEST MATCHES THE FILESYSTEM**. Held files: 22 (18 original unresolved + 4 Chronicles; Pikachu's Vacation left the unresolved list).
- **Safeguards added**: execute refuses a restrictive umask (new files must be readable by the Jellyfin service), `postcheck.py` (post-scan identity, ID, numbering, duplicate, held-file and playback checks), supervised sequence in `tools/pokemon/README.md` (stop Jellyfin, preflight, execute, verify, finalize, start, scan, postcheck; rollback R1/R2). Jellyfin was **active** when this was prepared, so the migration was not started: it requires the privileged stop that only the user can perform.
- **Known side effects**: the original NFOs and thumbnails of renamed miniseries stay beside their old (now empty of video) locations in Season 0 and are archived; Jellyfin writes fresh NFOs for the new items. Item ids change for every migrated file.

## 12. Migration executed; postcheck investigation (2026-12-02, read-only)
- **Executed by the user and verified**: 75 files migrated, hashes verified, finalized; all 75 destinations exist, 0 sources left, all files world-readable and all new directories traversable [RUN]; `jellyfin` (uid 953) is not the owner, so it reads through the "other" bits.
- **Real state, not a script defect: the index has not been updated.** Jellyfin restarted 19:01:23. Read-only API checks [RUN]: the 1,306 Pokémon episodes now indexed are exactly the 1,306 of the pre-migration export, 69 of the 75 old source paths are still indexed, 0 items exist under any new `[tmdbid-` path, and searches for the new movies and series return nothing. The last *Scan Media Library* task ran 2026-12-01 21:46 (before the migration), the journal since startup shows no scan activity, and every library reports `Idle`. Conclusion: **no scan has processed the migration yet** (or the scan was not started); this is not a permission or API problem. The only journal error since start is an unrelated `Invalid parent id` on a client `GET /Users/.../Items`.
- **Postcheck defect fixed (affects 2 of the 77 failure lines)**: the 6 shorts moved and 7 of the held shorts live in a folder named `Shorts`, which Jellyfin treats as an extras folder, so they were **never indexed as episodes**, before or after (6 of the 75 "sources" and 7 of the 22 "held files" were never in the index; the user's report named 3 of those 7 because the script prints only the first 3). The script now expects a held file to be indexed only if it was in the pre-migration export, and prints a note when the index is unchanged. The 69 "obsolete sources remain" is real and will clear after the scan.
- Pagination, parameters and path matching were checked: the same queries reproduce the pre-migration export exactly (1,306 items), so they are correct. Playback records: S9E26 and S1E38 unchanged [RUN].
- Not done (as instructed): no scan, rollback, re-finalize, deletion, metadata change or franchise creation.

## 13. Migration phase closed (2026-12-02)
Production postcheck after the supervised scan: **ALL CHECKS PASSED** (exit statuses 0 0).
- 75 media files migrated and hash-verified; 33 movies and standalone specials indexed in Movies, 42 episodes indexed across four independent series (Chronicles 16, Origins 4, Generations 18, Concierge 4); all expected TMDb ids and episode numbers match; no migrated source path remains indexed.
- 15 previously indexed held files remain indexed; 7 further held files (all in `Shorts` folders, which Jellyfin treats as extras) were never indexed and stay outside scope.
- Both original playback records (S9E26 played, S1E38 resume) are unchanged. The archive (`~/pokemon-migration/plan`, `plan-v1`, `plan-v2`, logs) and rollback records are preserved.
- Read-only snapshot used for the franchise design [RUN]: main series "Pokémon" (TMDb 60572) has 25 seasons with 1,222 episodes plus a 17-item Specials season (the held files); movies carry their TMDb premiere dates (1998-07-18 ... 2020-12-25).
