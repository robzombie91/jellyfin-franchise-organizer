// 1.0.0.5 administration page: size tiers, the defaults summary and save-bar words, the franchise list and the collection suggestions.
import test from 'node:test';
import assert from 'node:assert/strict';
const W = '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/';
const { sizeOf, TIERS, TIER_NAMES } = await import(W + 'layout.js');
const { draftOf, defaultsSummary, defaultsChanges, changedText } = await import(W + 'settings.js');
const { visibleFranchises, presentationChanges, franchiseLine } = await import(W + 'workspace.js');
const { tvdbListUrl, shareText } = await import(W + 'collection.js');

test('the tier follows the room the page has, in em of its font size', () => {
  assert.equal(sizeOf(390), 'compact');              // phone
  assert.equal(sizeOf(561), 'compact');              // 37.4em
  assert.equal(sizeOf(563), 'medium');               // just over 37.5em
  assert.equal(sizeOf(720), 'medium');               // half of a 1440 window
  assert.equal(sizeOf(900), 'wide');                 // exactly 60em
  assert.equal(sizeOf(1200), 'wide');                // full laptop window minus the drawer
  assert.equal(sizeOf(1410), 'xwide');               // exactly 94em
  assert.equal(sizeOf(2400), 'xwide');
  assert.equal(sizeOf(900, 20), 'medium');           // a bigger font makes the same pixels a smaller tier
  assert.equal(sizeOf(0), 'compact');
  assert.equal(sizeOf(undefined), 'compact');
  assert.equal(sizeOf(1000, 0), 'wide');             // a zero font size falls back to 15px
  assert.deepEqual(TIERS.map(([n]) => n), Object.keys(TIER_NAMES));
});

const builtIn = { ShowInLibrary: true, HideOriginals: false, DisplayLibraryIds: [], HiddenModes: [], DefaultMode: null, InlineViewer: 'seasons', MatchCollection: false };
const libs = [{ ItemId: 'aaaaaaaabbbbccccddddeeeeeeeeeeee', Name: 'Movies' }, { ItemId: 'ffffffff-0000-1111-2222-333333333333', Name: 'Anime' }];

test('a draft of the defaults never hides originals without a card', () => {
  const d = draftOf({ ...builtIn, ShowInLibrary: false, HideOriginals: true });
  assert.equal(d.showInLibrary, false);
  assert.equal(d.hideOriginals, false);
  assert.equal(draftOf({}).inlineViewer, 'seasons');
  assert.equal(draftOf({}).showInLibrary, true);
});

test('the defaults summary says what a new franchise gets', () => {
  assert.deepEqual(defaultsSummary(draftOf(builtIn), libs),
    ['Card shown automatically', 'Originals visible', 'All viewing modes', 'Opens in the automatic mode', 'Inline viewer: Seasons and Shows only']);
  const custom = draftOf({ ...builtIn, HideOriginals: true, DisplayLibraryIds: ['aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee', 'ffffffff000011112222333333333333', 'gone'],
    HiddenModes: ['flat'], DefaultMode: 'manual', InlineViewer: 'all', MatchCollection: true });
  const s = defaultsSummary(custom, libs);
  assert.equal(s[0], 'Card in Movies, Anime');       // dashed and plain IDs both match; an unknown library is left out
  assert.equal(s[1], 'Originals hidden');
  assert.match(s[2], /^3 of 4 viewing modes$/);
  assert.equal(s[3], 'Opens in Viewing Order');
  assert.equal(s[4], 'Inline viewer: All viewing modes');
  assert.equal(s[5], 'Matched on TMDB when the movies agree');
  assert.deepEqual(defaultsSummary(draftOf({ ...builtIn, ShowInLibrary: false })).slice(0, 2), ['No library card', 'All viewing modes']);
});

test('the save bar names only what changed', () => {
  const base = draftOf(builtIn);
  assert.deepEqual(defaultsChanges(base, base), []);
  const d = { ...base, hideOriginals: true, hiddenModes: ['grouped'], defaultMode: 'flat' };
  assert.deepEqual(defaultsChanges(d, base), ['hidden originals', 'viewing modes', 'default mode']);
  assert.equal(changedText([]), '');
  assert.equal(changedText(['description']), 'Description changed');
  assert.equal(changedText(['description', 'poster']), 'Description and poster changed');
  assert.equal(changedText(['a', 'b', 'c']), 'A, b and c changed');
});

test('a franchise draft names its changed parts once each', () => {
  const base = { description: '', showInLibrary: true, hideOriginals: false, libs: [], sortName: '', posterMode: 'auto', poster: null, posterUpload: null,
    backdropMode: 'auto', backdrop: null, backdropUpload: null, hiddenModes: [], defaultMode: '', inlineViewer: 'seasons' };
  assert.deepEqual(presentationChanges(base, base), []);
  assert.deepEqual(presentationChanges({ ...base, posterMode: 'upload', posterUpload: 'x', libs: ['a'] }, base), ['card libraries', 'poster']);
  assert.deepEqual(presentationChanges({ ...base, description: 'x', hideOriginals: true }, base), ['description', 'hidden originals']);
});

const list = [
  { Name: 'star Wars', Sources: 11, Status: 'warn' }, { Name: 'Alien', Sources: 23, Status: 'ok' },
  { Name: 'Dragon Ball', Sources: 20, Status: 'bad' }, { Name: 'Batman', Sources: 44, Status: 'ok' }, { Name: 'Star Trek', Sources: 26, Status: 'ok' },
];
const names = (l) => l.map((f) => f.Name);

test('the franchise list searches, filters and sorts without changing its input', () => {
  const copy = JSON.stringify(list);
  assert.deepEqual(names(visibleFranchises(list)), ['Alien', 'Batman', 'Dragon Ball', 'Star Trek', 'star Wars']);
  assert.deepEqual(names(visibleFranchises(list, { text: '  STAR ' })), ['Star Trek', 'star Wars']);
  assert.deepEqual(names(visibleFranchises(list, { filter: 'attention' })), ['Dragon Ball', 'star Wars']);
  assert.deepEqual(names(visibleFranchises(list, { sort: 'size' })), ['Batman', 'Star Trek', 'Alien', 'Dragon Ball', 'star Wars']);
  assert.deepEqual(names(visibleFranchises(list, { sort: 'attention' })), ['Dragon Ball', 'star Wars', 'Alien', 'Batman', 'Star Trek']);
  assert.deepEqual(visibleFranchises([], { text: 'x' }), []);
  assert.equal(JSON.stringify(list), copy);
});

test('the line under a franchise prefers what needs review', () => {
  assert.equal(franchiseLine({ Sources: 1, Views: 0 }), '1 source');
  assert.equal(franchiseLine({ Sources: 8, Views: 1 }), '8 sources · 1 order');
  assert.equal(franchiseLine({ Sources: 11, Views: 3, Unresolved: 2 }), '11 sources · 2 to review');
});

test('a TheTVDB list link is made only for a plain numeric ID', () => {
  assert.equal(tvdbListUrl('1043'), 'https://www.thetvdb.com/dereferrer/list/1043');
  assert.equal(tvdbListUrl(' 2210 '), 'https://www.thetvdb.com/dereferrer/list/2210');
  assert.equal(tvdbListUrl(77), 'https://www.thetvdb.com/dereferrer/list/77');
  for (const bad of ['', null, undefined, 'abc', '12;13', '1/../x', '1234567890123', 'javascript:1']) { assert.equal(tvdbListUrl(bad), null, String(bad)); }
});

test('the suggestion share reads "n of m"', () => {
  assert.equal(shareText(6, 8), '6 of 8 movies');
  assert.equal(shareText(1, 1), '1 of 1 movie');
  assert.equal(shareText(3, 5, 'title'), '3 of 5 titles');
});
