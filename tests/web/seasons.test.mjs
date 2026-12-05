import test from 'node:test';
import assert from 'node:assert/strict';
import { entryKey, entryLabel, seriesCount, chooseDefault, readState, writeState, episodeNumber, progressPercent, runtime } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/seasons.js';

const season = (node, n, series, extra = {}) => ({ NodeId: node, SeasonNumber: n, Kind: 'Season', Name: extra.Name ?? null, Number: n, Item: { Name: extra.itemName ?? `Season ${n}`, SeriesName: series, UserData: { UnplayedItemCount: extra.unwatched ?? 0 } } });
const movie = (node, name, watched = false) => ({ NodeId: node, SeasonNumber: null, Kind: 'Item', Category: 'Movie', Name: null, Item: { Name: name, Type: 'Movie', UserData: { Played: watched } } });

test('entry keys are stable across id spelling and distinguish seasons of one node', () => {
  assert.equal(entryKey({ NodeId: 'AB-CD', SeasonNumber: 2 }), 'abcd:2');
  assert.notEqual(entryKey({ NodeId: 'x', SeasonNumber: 1 }), entryKey({ NodeId: 'x', SeasonNumber: 2 }));
  assert.equal(entryKey({ NodeId: 'x', SeasonNumber: null }), 'x:');
});

test('overlapping season numbers from two series are told apart; a single series is not prefixed', () => {
  const two = [season('a', 1, 'Alpha'), season('b', 1, 'Beta')];
  assert.equal(seriesCount(two), 2);
  assert.equal(entryLabel(two[0], true), 'Alpha · Season 1');
  assert.equal(entryLabel(two[1], true), 'Beta · Season 1');
  assert.equal(entryLabel(two[0], false), 'Season 1');
  assert.equal(seriesCount([season('a', 1, 'Alpha'), season('a', 2, 'Alpha')]), 1);
});

test('administrator names win, are not doubled, and unnumbered or year-numbered seasons keep readable labels', () => {
  assert.equal(entryLabel(season('a', 1, 'Alpha', { Name: 'The Beginning' }), true), 'Alpha · The Beginning');
  assert.equal(entryLabel(season('a', 1, 'Alpha', { Name: 'Alpha: Origins' }), true), 'Alpha: Origins');
  assert.equal(entryLabel(season('w', 2005, 'WWE Raw', { itemName: 'Season 2005' }), false), 'Season 2005');
  assert.equal(entryLabel(season('w', 2005, 'WWE Raw', { itemName: '2005' }), false), '2005');
  assert.equal(entryLabel({ NodeId: 'u', SeasonNumber: null, Kind: 'Season', Number: null, Item: {} }, false), 'Unnumbered season');
  assert.equal(entryLabel({ NodeId: 'u', SeasonNumber: 0, Kind: 'Season', Number: 0, Item: {} }, false), 'Specials');
  assert.equal(entryLabel(movie('m', 'The Movie'), true), 'The Movie');
});

test('default entry: remembered, else the Next Up season, else first with unwatched, else first', () => {
  const list = [season('a', 1, 'A'), season('b', 1, 'B', { unwatched: 3 }), movie('m', 'Film'), season('b', 2, 'B', { unwatched: 5 })];
  assert.equal(chooseDefault([], null, null), null);
  assert.equal(chooseDefault(list, { NodeId: 'b', SeasonNumber: 2 }, 'a:1'), 'a:1');
  assert.equal(chooseDefault(list, { NodeId: 'b', SeasonNumber: 2 }, 'gone:9'), 'b:2');
  assert.equal(chooseDefault(list, { NodeId: 'b', SeasonNumber: 1 }, null), 'b:1');
  assert.equal(chooseDefault(list, { NodeId: 'm', SeasonNumber: null }, null), 'm:');
  assert.equal(chooseDefault(list, null, null), 'b:1');
  assert.equal(chooseDefault([season('a', 1, 'A'), season('a', 2, 'A')], null, null), 'a:1');
  assert.equal(chooseDefault([movie('m1', 'One', true), movie('m2', 'Two')], null, null), 'm2:');
});

test('remembered state survives a round trip and bad data is ignored', () => {
  const store = new Map();
  const storage = { getItem: (k) => store.get(k) ?? null, setItem: (k, v) => store.set(k, v) };
  assert.equal(readState(storage, 'F', 'V'), null);
  writeState(storage, 'F-1', 'V', { key: 'a:1', left: 412.6, top: 90 });
  assert.deepEqual(readState(storage, 'f1', 'v'), { key: 'a:1', left: 413, top: 90 });
  store.set('foPage:f1:v', '{broken');
  assert.equal(readState(storage, 'F-1', 'V'), null);
  assert.doesNotThrow(() => writeState({ setItem() { throw new Error('quota'); } }, 'F', 'V', { key: 'x' }));
});

test('episode numbers never apply to movies and specials; progress and runtime', () => {
  assert.equal(episodeNumber({ Type: 'Episode', ParentIndexNumber: 2, IndexNumber: 5 }), 'S2:E5');
  assert.equal(episodeNumber({ Type: 'Episode', ParentIndexNumber: 2005, IndexNumber: 12 }), 'S2005:E12');
  assert.equal(episodeNumber({ Type: 'Episode', IndexNumber: 3 }), 'E3');
  assert.equal(episodeNumber({ Type: 'Episode', ParentIndexNumber: 1, IndexNumber: 3, IndexNumberEnd: 4 }), 'S1:E3–4');
  assert.equal(episodeNumber({ Type: 'Movie', IndexNumber: 1 }), '');
  assert.equal(progressPercent({ RunTimeTicks: 1000, UserData: { PlaybackPositionTicks: 250 } }), 25);
  assert.equal(progressPercent({ RunTimeTicks: 1000, UserData: { PlaybackPositionTicks: 250, Played: true } }), null);
  assert.equal(runtime({ RunTimeTicks: 24 * 60 * 10000000 }), 24);
  assert.equal(runtime({ RunTimeTicks: 5 * 10000000 }), null);
});

import { hostEntry, loadTarget, queueFrom, isGroup } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/seasons.js';

const sec = (node, season, kind = 'Season') => ({ NodeId: node, SeasonNumber: season, Kind: kind });

test('hostEntry uses the section node the server names, so equal season numbers of two series never collide', () => {
  const entries = [sec('aaaa-1', 1), sec('aaaa-1', 2), sec('bbbb-2', 1), sec('bbbb-2', 2)];
  assert.equal(entryKey(hostEntry(entries, { NodeId: 'x', SectionNodeId: 'BBBB-2', SeasonNumber: 1 })), 'bbbb2:1');
  assert.equal(entryKey(hostEntry(entries, { NodeId: 'x', SectionNodeId: 'aaaa-1', SeasonNumber: 2 })), 'aaaa1:2');
  assert.equal(hostEntry(entries, { NodeId: 'aaaa-1', SeasonNumber: 9 }), null, 'no guessing when the season is not there');
  assert.equal(hostEntry(entries, null), null);
});

test('hostEntry finds an anchored film, a group and a season of a single-season node', () => {
  const entries = [sec('s-1', 1), sec('movie-1', null, 'Item'), sec('grp-1', null, 'Group'), sec('season-node', null)];
  assert.equal(hostEntry(entries, { NodeId: 'movie-9', SectionNodeId: 's-1', SeasonNumber: 1 }).NodeId, 's-1');          // anchored film: its host
  assert.equal(hostEntry(entries, { NodeId: 'child', SectionNodeId: 'grp-1' }).NodeId, 'grp-1');                         // child of a group
  assert.equal(hostEntry(entries, { NodeId: 'season-node', SectionNodeId: 'season-node', SeasonNumber: 4 }).NodeId, 'season-node'); // SeasonNode: section number is null, entry number is not
  assert.equal(hostEntry(entries, { NodeId: 'movie-1', SeasonNumber: null }).NodeId, 'movie-1');                        // older servers send no SectionNodeId
  assert.equal(isGroup(entries[2]), true);
});

test('loadTarget is the smallest whole number of pages that reaches an index', () => {
  assert.equal(loadTarget(0, 50), 50);
  assert.equal(loadTarget(49, 50), 50);
  assert.equal(loadTarget(50, 50), 100);
  assert.equal(loadTarget(2917, 200), 3000);
});

test('queueFrom starts at the card, stops at the bound and keeps playable original items only', () => {
  const items = Array.from({ length: 1000 }, (_, i) => ({ Id: 'id' + i, Type: i === 500 ? 'Photo' : 'Episode' }));
  const q = queueFrom(items, 850, 300);
  assert.equal(q[0].Id, 'id850');
  assert.equal(q.length, 150);
  assert.equal(queueFrom(items, 400, 300).length, 299);
  assert.ok(!queueFrom(items, 400, 300).some((i) => i.Id === 'id500'));
  assert.deepEqual(queueFrom([], 0, 10), []);
});
