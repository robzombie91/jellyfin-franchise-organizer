// Phase 9.4.3: reading Jellyfin Web 12.4's listing state, filter parameters, sort values and placement for every supported sort, with conservative fallbacks.
import test from 'node:test';
import assert from 'node:assert/strict';
import { listingOf, sortOf, filterParams, letterParams, letterMatches, valueOf, franchiseValue, compareTuple, follows, dateKey, MODES } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/sorting.js';
import { placementWith, detectOrderWith, placementByKey } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/order.js';

const LIB = 'f137a2dd21bbc1b99aa5c0f6bf02a805';
const USER = 'de874cf3f1cd49a6a6b7ff1bc4e59190';
const store = (o) => (k) => (k in o ? o[k] : null);

test('the listing tab: main tabs and Movies favourites get cards; Collections, Episodes and other tabs do not; the landing tab is honoured', () => {
  assert.equal(listingOf('movies', LIB, null, USER, store({})).viewType, 'movies');
  assert.equal(listingOf('movies', LIB, '0', USER, store({})).kind, 'Movie');
  const fav = listingOf('movies', LIB, '2', USER, store({}));
  assert.equal(fav.viewType, 'favorites'); assert.equal(fav.favorites, true);
  assert.equal(listingOf('movies', LIB, '3', USER, store({})), null);                  // Collections: the franchise's own collection is listed there
  assert.equal(listingOf('movies', LIB, '1', USER, store({})), null);                  // Suggestions
  assert.equal(listingOf('tv', LIB, null, USER, store({})).viewType, 'series');
  assert.equal(listingOf('tv', LIB, '5', USER, store({})), null);                      // Episodes
  assert.equal(listingOf('tv', LIB, '6', USER, store({})), null);                      // Collections
  // No tab in the URL: the user's landing tab decides, as Jellyfin Web does.
  assert.equal(listingOf('movies', LIB, null, USER, store({ [`${USER}-landing-${LIB}`]: 'collections' })), null);
  assert.equal(listingOf('movies', LIB, null, USER, store({ [`${USER}-landing-${LIB}`]: 'favorites' })).viewType, 'favorites');
  assert.equal(listingOf('movies', LIB, null, USER, store({ [`${USER}-landing-${LIB}`]: 'unknown-view' })).viewType, 'movies');
  // The legacy #/list route has no stored React settings: inferred as before.
  assert.equal(listingOf('list', LIB, null, USER, store({})).settings, null);
  assert.equal(listingOf('movies', '', null, USER, store({})), null);
});

test('stored settings: absent means Jellyfin\'s defaults; a corrupt value is flagged rather than trusted', () => {
  const none = listingOf('movies', LIB, '0', USER, store({}));
  assert.deepEqual(sortOf(none.settings), { by: 'SortName', mode: 'name', order: 'asc' });
  const stored = listingOf('movies', LIB, '0', USER, store({ [`movies - ${LIB}`]: JSON.stringify({ SortBy: ['DateCreated', 'SortName'], SortOrder: 'Descending', StartIndex: 100, Filters: { Status: ['IsUnplayed'] } }) }));
  assert.deepEqual(sortOf(stored.settings), { by: 'DateCreated,SortName', mode: 'added', order: 'desc' });
  assert.equal(listingOf('movies', LIB, '0', USER, store({ [`movies - ${LIB}`]: '{not json' })).corrupt, true);
  assert.equal(listingOf('tv', LIB, '0', USER, store({ [`series - ${LIB}`]: JSON.stringify({ SortBy: ['DateLastContentAdded', 'SortName'] }) })).settings.SortBy[0], 'DateLastContentAdded');
});

test('sort modes: name, date added, release date, date episode added supported; random, ratings, runtime, play count and date played are not', () => {
  assert.equal(sortOf({ SortBy: ['SortName'] }).mode, 'name');
  assert.equal(sortOf({ SortBy: ['DateCreated', 'SortName'] }).mode, 'added');
  assert.equal(sortOf({ SortBy: ['ProductionYear', 'PremiereDate', 'SortName'] }).mode, 'release');
  assert.equal(sortOf({ SortBy: ['DateLastContentAdded', 'SortName'] }).mode, 'contentAdded');
  for (const by of [['Random'], ['CommunityRating', 'SortName'], ['CriticRating', 'SortName'], ['OfficialRating', 'SortName'], ['Runtime', 'SortName'], ['PlayCount', 'SortName'], ['DatePlayed', 'SortName'], ['SeriesDatePlayed', 'SortName']]) {
    assert.equal(sortOf({ SortBy: by }).mode, null, by.join(','));
  }
  assert.ok(Object.values(MODES).includes('premiere'));
});

test('filters become the query parameters Jellyfin 12.4 binds (pipe or comma); unknown filters are refused rather than half-applied', () => {
  assert.deepEqual(filterParams({}), {});
  assert.deepEqual(filterParams({ Filters: {} }), {});
  assert.deepEqual(filterParams({ Filters: { Status: ['IsUnplayed', 'IsFavorite'] } }), { Filters: 'IsUnplayed,IsFavorite' });
  assert.deepEqual(filterParams({ Filters: { Genres: ['Action', 'Science Fiction'], Years: [1999, 2001], OfficialRatings: ['PG-13'], Tags: ['a'] } }),
    { Genres: 'Action|Science Fiction', Years: '1999,2001', OfficialRatings: 'PG-13', Tags: 'a' });
  assert.deepEqual(filterParams({ Filters: { Features: ['HasSubtitles'], VideoBasicFilter: ['IsSD', 'Is4K'], SeriesStatus: ['Continuing'] } }), { HasSubtitles: true, IsHD: false, Is4K: true, SeriesStatus: 'Continuing' });
  assert.deepEqual(filterParams({}, true), { IsFavorite: true });                       // the favourites tab
  assert.equal(filterParams({ Filters: { EpisodeFilter: ['IsMissing'] } }), null);
  assert.equal(filterParams({ Filters: { SomethingNew: ['x'] } }), null);
  assert.equal(filterParams({ Filters: { Status: ['IsLiked'] } }), null);
  assert.equal(filterParams({ Filters: { Genres: ['Rock|Pop'] } }), null);              // would be split by the server
  assert.equal(filterParams({ Filters: { Status: 'IsPlayed' } }), null);
});

test('the letter picker matches the franchise as Jellyfin matches SortName', () => {
  assert.deepEqual(letterParams({}), {});
  assert.deepEqual(letterParams({ Alphabet: 'P' }), { NameStartsWith: 'P' });
  assert.deepEqual(letterParams({ Alphabet: '#' }), { NameLessThan: 'A' });
  assert.equal(letterMatches('pokemon', { NameStartsWith: 'P' }), true);
  assert.equal(letterMatches('digimon', { NameStartsWith: 'P' }), false);
  assert.equal(letterMatches('300 saga', { NameLessThan: 'A' }), true);
  assert.equal(letterMatches('alpha', { NameLessThan: 'A' }), false);
  assert.equal(letterMatches('anything', {}), true);
});

test('dates order like the stored ticks whatever the number of fraction digits; a missing value sorts first, as SQLite orders NULL', () => {
  assert.equal(dateKey('2026-12-01T10:00:00.12Z'), '2026-12-01T10:00:00.1200000');
  assert.ok(dateKey('2026-12-01T10:00:00.12Z') < dateKey('2026-12-01T10:00:00.123Z'));    // a plain string comparison gets this wrong
  assert.equal(dateKey('2026-12-01T10:00:00Z'), '2026-12-01T10:00:00.0000000');
  assert.equal(dateKey(null), null);
  assert.ok(compareTuple([null, 'a'], ['2000', 'a']) < 0);
  assert.ok(compareTuple([1999, null, 'b'], [1999, '1999-01-01', 'a']) < 0);
  assert.ok(compareTuple(['x', 'the 2'], ['x', 'the 10']) < 0);                          // the name element uses Jellyfin's numeric name order
});

test('a franchise sorts as new as its newest member (date added) and as old as its first release (release date); no value means no claim', () => {
  const members = [
    { Name: 'B', SortName: 'b', DateCreated: '2020-01-01T00:00:00Z', ProductionYear: 2005, PremiereDate: '2005-06-01T00:00:00Z', DateLastMediaAdded: '2024-01-01T00:00:00Z' },
    { Name: 'A', SortName: 'a', DateCreated: '2023-05-05T00:00:00Z', ProductionYear: 1999, PremiereDate: null, DateLastMediaAdded: null }
  ];
  assert.deepEqual(franchiseValue('added', members, 'saga'), ['2023-05-05T00:00:00.0000000', 'saga']);
  assert.deepEqual(franchiseValue('release', members, 'saga'), [1999, '1999-01-01T00:00:00.0000000', 'saga']);
  assert.deepEqual(franchiseValue('contentAdded', members, 'saga'), ['2024-01-01T00:00:00.0000000', 'saga']);
  assert.deepEqual(franchiseValue('name', [], 'saga'), ['saga']);
  assert.equal(franchiseValue('release', [{ Name: 'x' }], 'saga'), null);
  assert.equal(franchiseValue('added', [{ Name: 'x' }], 'saga'), null);
  assert.equal(franchiseValue(null, members, 'saga'), null);
  assert.deepEqual(valueOf('release', { Name: 'The Film', SortName: 'film', ProductionYear: 2001 }), [2001, '2001-01-01T00:00:00.0000000', 'film']);
});

const page = (items, mode) => items.map((i) => valueOf(mode, i));
const pages1 = { previous: false, next: true, start: 1 };
const pages2 = { previous: true, next: false, start: 4 };

test('date added, newest first, over two pages: one owner page, never twice, never lost; the boundary asks for the neighbour', () => {
  const all = [
    { Name: 'F6', DateCreated: '2026-06-01T00:00:00Z' }, { Name: 'F5', DateCreated: '2026-05-01T00:00:00Z' }, { Name: 'F4', DateCreated: '2026-04-01T00:00:00Z' },
    { Name: 'F3', DateCreated: '2026-03-01T00:00:00Z' }, { Name: 'F2', DateCreated: '2026-02-01T00:00:00Z' }, { Name: 'F1', DateCreated: '2026-01-01T00:00:00Z' }
  ];
  const p1 = page(all.slice(0, 3), 'added'); const p2 = page(all.slice(3), 'added');
  assert.ok(follows(p1, 'desc') && follows(p2, 'desc'));
  const where = (date) => {
    const v = ['2026-' + date + 'T00:00:00.0000000', 'saga'];
    const a = placementWith(p1, v, pages1, undefined, compareTuple, 'desc');
    let b = placementWith(p2, v, pages2, undefined, compareTuple, 'desc');
    if (b.needsBefore) { b = placementWith(p2, v, pages2, p1[p1.length - 1], compareTuple, 'desc'); }
    return [a.index, b.index];
  };
  assert.deepEqual(where('05-15'), [1, null]);       // between F6 and F5, page 1
  assert.deepEqual(where('03-15'), [null, 0]);       // between F4 (last of page 1) and F3: first on page 2, not also last on page 1
  assert.deepEqual(where('01-15'), [null, 2]);
  assert.deepEqual(where('07-01'), [0, null]);
  // The neighbour not known: hidden on page 2 rather than guessed.
  assert.deepEqual(placementWith(p2, ['2026-03-15T00:00:00.0000000', 'saga'], pages2, null, compareTuple, 'desc'), { index: null, needsBefore: false });
});

test('release date ascending with a franchise from 1999 between films of 1998 and 2001; equal years fall back to the name', () => {
  const films = [{ Name: 'Old', ProductionYear: 1998 }, { Name: 'Mid', ProductionYear: 1999, SortName: 'mid' }, { Name: 'New', ProductionYear: 2001 }].map((i) => valueOf('release', i));
  assert.equal(placementWith(films, [1999, '1999-01-01T00:00:00.0000000', 'alpha'], { previous: false, next: false }, undefined, compareTuple, 'asc').index, 1);   // before "Mid" by name
  assert.equal(placementWith(films, [1999, '1999-01-01T00:00:00.0000000', 'zeta'], { previous: false, next: false }, undefined, compareTuple, 'asc').index, 2);
});

test('a stored direction the page does not follow is not trusted', () => {
  const asc = page([{ Name: 'a' }, { Name: 'b' }, { Name: 'c' }, { Name: 'd' }], 'name');
  assert.equal(follows(asc, 'asc'), true);
  assert.equal(follows(asc, 'desc'), false);
  assert.equal(detectOrderWith(asc, compareTuple), 'asc');
  // The pre-9.4.3 name placement is unchanged.
  assert.equal(placementByKey(['a', 'c'], 'b', { previous: false, next: false }).index, 1);
});
