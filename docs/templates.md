# Franchise templates (`templateVersion` 1)

> Status: released in 0.7.5.0 (fixes in 0.7.5.1); accepted (D-053).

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
    { "key": "spin", "kind": "series", "title": "Example Saga: Origins", "year": 2010, "ids": { "Tvdb": "70003" } },
    { "key": "making", "kind": "movie", "title": "Making Example Saga", "year": 2004, "ids": { "Tmdb": "30004" } }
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
        { "group": "Extras", "kind": "category", "items": [ { "item": "making", "category": "featurette" } ] }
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

## Size

A template file can be up to 1 MB: enough for a franchise at every other limit (100 titles, 20 viewing orders of 500 entries, 5,000 date corrections and hidden episodes per order). One entry can stand for a whole series however many episodes it has, and a viewing order sorted by release date interleaves series by air date without an entry per episode. **Save as template** says so when a franchise would make a larger file.

## Fields

**Top level** (all required unless noted): `format` (exactly `franchise-organizer-template`), `templateVersion` (1), `name` (1–200 characters), `description` (optional, up to 2,000), `titles` (1–100), `orders` (1–20; the first is the default order).

**Title:** `key` (1–40 characters: letters, digits, `-`, `_`; unique in the file), `kind` (`series`, `movie` or `episode`), `title` and `year` (optional, for display only, never used for matching), `ids` (any of `Tmdb` and `Tvdb`: digits; `Imdb`: `tt` and digits).

**Order:** `name`, `presentation` (`grouped` or `flat`), `ordering` (`manual` or `chronological`, default `manual`), `hidden` (optional, not on the first order), `entries` (up to 500).

**Entry**, exactly one of:
- `{ "series": key }`: a whole series.
- `{ "season": key, "number": n, "first": a, "last": b }`: one season of a series; `first` and `last` are optional (an episode range).
- `{ "item": key, "category": c, "anchor": { "series": key, "season": s, "episode": e, "placement": "after" | "before" } }`: a film, special or single episode; `category` is `movie`, `special`, `ova`, `short`, `featurette` or `other`; `anchor` is optional.
- `{ "group": name, "kind": "category" | "arc" | "era" | "virtualSeason", "items": [ item entries ] }`.

Optional on series, season and item entries: `name` (section name; on a series entry use `seasonNames`, an object of season number to name) and `hidden` (true). On series and season entries: `dates` (season, episode, `YYYY-MM-DD`) and `hiddenEpisodes` (season, episode); on series entries also `hiddenSeasons` (season numbers). On item entries: `date` (`YYYY-MM-DD`, the date it sorts by in a chronological order).

The file is strict JSON: no comments, no trailing commas, no repeated or unknown properties. Dates must be real days between 1900 and 2200. The same title cannot appear twice in one order (as a whole series and as one of its seasons counts twice), and every key an entry uses must be defined under `titles` with a matching kind.

## Applying a template

1. **Templates → Apply a template file…** and choose the file, or **Browse community templates** and pick one. Nothing is written yet.
2. Choose where it goes: **a new franchise** (the default), **replace an existing franchise** (its sources and viewing orders become the template's; its collection, artwork and settings stay), or **add the template's orders** to an existing franchise.
3. The preview lists each title:
   - **Found**: matched by its provider IDs.
   - **Ambiguous**: several matches; pick the right one.
   - **Missing**: not in your library. Pick one of the **suggestions** (titles in your library with a similar name and year), find an item by search, **keep it as missing** (the default: its entries stay and appear by themselves once you add the media), or **leave it out**.
   It also lists what leaving a title out removes, and, when replacing, what the franchise loses.
4. **Create franchise**, **Replace** (type the franchise's name to confirm) or **Add orders**. After Replace or Add, **Undo** restores the franchise as it was.

Your media, metadata and files are never changed. Suggestions are never used unless you pick them.

## Saving a template

**Save as template** on a franchise downloads its template. Check it before sharing: it contains the franchise name, the titles' names, years and provider IDs, and your viewing orders, and nothing else.

**Save as template** is on the franchise's **Advanced** tab (save or cancel any edits first). **Download template** saves the file; **Submit to the community…** opens the submission form below.

## The community collection

Templates other people shared, checked automatically and approved by the maintainer.

**Browsing.** **Templates → Browse community templates** lists them with their votes, rating and latest reviews. Opening the list is the only time the plugin contacts the internet: it downloads the list (and, when you pick one, the template) from this repository's `templates` branch on `raw.githubusercontent.com`. Nothing about your library or server is sent. A downloaded template must match the checksum in the list, and is previewed against your library like a file.

**Community content.** Community templates are made by other Jellyfin users, not by this project. The maintainer looks each one over before it is published, but cannot vouch for its names, descriptions or viewing orders. The community list and the preview of a community template both say so; check the preview before you apply one.

**Submitting.**
1. Open a franchise, then **Advanced → Save as template… → Submit to the community…**. GitHub's *Submit a franchise template* form opens with your template filled in (or copied to your clipboard if it is too long: paste it into the **Template** field). You need a GitHub account. You can also open the form directly from the repository's **Issues → New issue**.
   - **Large templates** (long-running shows with years of seasons and many date corrections): an issue holds at most 65,536 characters, so a template over about 60,000 is downloaded instead. Create a [gist](https://gist.github.com) with that file as its only file (secret is fine), and paste the gist's link into the form's **Template link** field, leaving **Template** empty. The gist must be your own. The revision that is checked is the one published: if you change the gist later, edit the issue (any change) so the new revision is checked.
2. Within a minute a bot comments whether the template passed the checks. If not, edit the issue to fix it; it is checked again on every edit.
   - If much of it is already published or waiting for review (the same titles, by their IDs, or the same name), the bot says which and adds `possible-duplicate`. That is not a refusal: if your template adds something, such as another viewing order or corrections, say so in a comment.
   - Links and e-mail addresses are not allowed anywhere in a community template (names, description, order and entry names). Put them in a comment on the issue instead.
   - At most 3 of your submissions can wait for review at once. A further one is closed, labelled `too-many-pending`, with the reason; open it again once one of the others is published or closed (or ask a maintainer to reopen it).
3. A maintainer reviews it and adds the `approved` label. The bot publishes it, comments with its name, and every server can find it.

**Voting and reviewing** happen on the template's GitHub issue (**Vote or review on GitHub** in the list):
- React 👍 or 👎 to the first post to vote. One vote per person; the submitter's own vote is not counted.
- Comment with your experience to review it, and add `/rate 1` to `/rate 5` anywhere in the comment to rate it. Only your latest rating counts.
- The list's counts update every night (and whenever a template is published or removed).

**For maintainers.**
- `approved` publishes or, after an edit, republishes a submission (remove and re-add the label). Only people with write access can approve; anyone else's label is removed.
- Each passing check shows a **version** code for the checked content. A change after a passing check gets a new bot comment ("The template changed") so you are notified. Publishing refuses a template that differs from the last checked version, and the published comment names the version it published. Submissions checked before this was added need one more check first: edit the issue (any change), or close and reopen it.
- `removed` takes a template out of the collection. Close or lock the issue as usual for spam.
- `possible-duplicate` is a hint, not a block: compare the issues it links and decide. A story-order and a release-order version of one franchise can both be worth keeping.
- `too-many-pending`: the submitter had 3 unapproved submissions open, so this one was closed. Reopening it yourself lets it through and checks it. People with write access are never limited.
- Reopening any submission checks it again. Editing a closed one does too, except one closed for `too-many-pending`.
- The `templates` branch is written only by the workflow. Do not edit it by hand: the nightly run would undo it.
- **Published** and **Taken out of the community collection** are posted only after the `templates` branch has accepted the change. If it cannot be updated (or the run fails for another reason), the bot says **Not published** or **Not taken out**, removes `approved` or `removed`, and nothing changes; add the label again to retry. Re-running a job does not post the announcement twice.
- The nightly run keeps a template's votes and reviews if GitHub cannot be read for it, and stops without changing the collection if it has nothing to keep.
- Labels are created by the workflow the first time it runs.
