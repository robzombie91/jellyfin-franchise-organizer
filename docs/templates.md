# Franchise templates (draft, `templateVersion` 1)

> Status: **proposed** (D-053). Not implemented yet; this specification is for review.

A franchise template describes a franchise and its viewing orders **without anything specific to one server**. Anyone can share one; each administrator applies it to their own library, where every title is matched by its provider IDs and the result is previewed before a franchise is created.

## What a template can and cannot contain

| Contains | Never contains |
|---|---|
| Franchise name and a short description | Item IDs, file paths, library names |
| Titles: kind, display title and year, provider IDs | Artwork, URLs, scripts, HTML |
| Viewing orders: series, seasons (and episode ranges), films and specials, groups | Watch state, users, server settings |
| Section names, hidden entries, date corrections, hidden episodes | Anything executable |

## Example

```json
{
  "format": "franchise-organizer-template",
  "templateVersion": 1,
  "name": "Example Saga",
  "description": "Main series, the film between seasons 1 and 2, and the spin-off in story order.",
  "titles": [
    { "key": "main", "kind": "series", "title": "Example Saga", "year": 2001, "ids": { "Tvdb": "70001", "Tmdb": "10001" } },
    { "key": "film", "kind": "movie", "title": "Example Saga: The Movie", "year": 2003, "ids": { "Tmdb": "20002", "Imdb": "tt0200002" } },
    { "key": "spin", "kind": "series", "title": "Example Saga: Origins", "year": 2010, "ids": { "Tvdb": "70003" } }
  ],
  "orders": [
    {
      "name": "Story order",
      "presentation": "flat",
      "ordering": "manual",
      "entries": [
        { "season": "main", "number": 1, "first": 1, "last": 12, "name": "Season 1 · Part 1" },
        { "item": "film", "category": "movie", "anchor": { "series": "main", "season": 1, "episode": 12, "placement": "after" } },
        { "season": "main", "number": 1, "first": 13 },
        { "series": "spin", "hiddenEpisodes": [ { "season": 0, "episode": 1 } ] },
        { "group": "Extras", "kind": "category", "items": [ { "item": "film", "category": "featurette" } ] }
      ]
    },
    {
      "name": "Release order",
      "presentation": "grouped",
      "ordering": "chronological",
      "entries": [ { "series": "main", "dates": [ { "season": 2, "episode": 1, "date": "2004-03-01" } ] }, { "item": "film", "category": "movie" }, { "series": "spin" } ]
    }
  ]
}
```

## Fields

**Top level** (all required unless noted): `format` (exactly `franchise-organizer-template`), `templateVersion` (1), `name` (1–200 characters), `description` (optional, up to 2,000), `titles` (1–100), `orders` (1–20; the first is the default order).

**Title:** `key` (1–40 characters: letters, digits, `-`, `_`; unique in the file), `kind` (`series`, `movie` or `episode`), `title` and `year` (optional, for display only, never used for matching), `ids` (any of `Tmdb` and `Tvdb`: digits; `Imdb`: `tt` and digits).

**Order:** `name`, `presentation` (`grouped` or `flat`), `ordering` (`manual` or `chronological`, default `manual`), `hidden` (optional, not on the first order), `entries` (up to 500).

**Entry**, exactly one of:
- `{ "series": key }`: a whole series.
- `{ "season": key, "number": n, "first": a, "last": b }`: one season of a series; `first` and `last` are optional (an episode range).
- `{ "item": key, "category": c, "anchor": { "series": key, "season": s, "episode": e, "placement": "after" | "before" } }`: a film, special or single episode; `category` is `movie`, `special`, `ova`, `short`, `featurette` or `other`; `anchor` is optional.
- `{ "group": name, "kind": "category" | "arc" | "era" | "virtualSeason", "items": [ item entries ] }`.

Optional on series, season and item entries: `name` (section name; on a series entry use `seasonNames`, an object of season number to name), `hidden` (true), and on series and season entries `dates` (season, episode, `YYYY-MM-DD`) and `hiddenEpisodes` (season, episode).

## Applying a template

1. **Franchises → New from template**, and choose the file. Nothing is written yet.
2. The preview lists each title as **Found**, **Ambiguous** (pick the right one) or **Missing** (pick an item by search, or leave it out), and what leaving a title out removes.
3. **Create franchise** builds a new franchise. Your existing franchises, media and metadata are never changed.

## Saving a template

**Save as template** on a franchise downloads its template. Check it before sharing: it contains the franchise name, the titles' names, years and provider IDs, and your viewing orders, and nothing else.
