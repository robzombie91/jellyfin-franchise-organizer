import { test } from 'node:test';
import assert from 'node:assert/strict';
import { parseQuery, search, seriesList, seasonList, describe, positionIndex, fold } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/navigate.js';

// An outline as the server builds it: two series that both have a season 1, an anchored film, a special, a custom season label.
const A = 'a0', B = 'b0', F = 'f0';
const E = (Index, Name, Series, Season, Episode, SectionNodeId, Section) => ({ Index, ItemId: `i${Index}`, Name, Series, Season, Episode, Kind: 'Episode', Section, SectionNodeId });
const outline = [
  E(0, 'Pilot', 'Pokémon', 1, 1, A, 'Indigo League'),
  E(1, 'Pokémon Emergency!', 'Pokémon', 1, 2, A, 'Indigo League'),
  { Index: 2, ItemId: 'i2', Name: 'Mewtwo Strikes Back', Series: null, Season: null, Episode: null, Kind: 'Movie', Section: 'Indigo League', SectionNodeId: A },
  E(3, 'Ash Catches a Pokémon', 'Pokémon', 1, 15, A, 'Indigo League'),
  E(4, 'Origins 1', 'Pokémon Origins', 1, 1, B, 'Season 1'),
  E(5, 'Origins 15', 'Pokémon Origins', 1, 15, B, 'Season 1'),
  { Index: 6, ItemId: 'i6', Name: 'Pikachu Short', Series: null, Season: null, Episode: null, Kind: 'Special', Section: 'Shorts', SectionNodeId: F },
];

test('queries: SxxEyy, 1x15, season/episode words and plain words', () => {
  assert.deepEqual(parseQuery('S01E15'), { words: [], season: 1, episode: 15 });
  assert.deepEqual(parseQuery('pokemon s1 e15'), { words: ['pokemon'], season: 1, episode: 15 });
  assert.deepEqual(parseQuery('1x2'), { words: [], season: 1, episode: 2 });
  assert.deepEqual(parseQuery('Season 1 Episode 15'), { words: [], season: 1, episode: 15 });
  assert.deepEqual(parseQuery('episode 15 origins'), { words: ['origins'], season: null, episode: 15 });
  assert.deepEqual(parseQuery('  Mewtwo   strikes '), { words: ['mewtwo', 'strikes'], season: null, episode: null });
  assert.equal(fold('Pokémon'), 'pokemon');
});

test('search covers the whole outline in order, tells equal numbers of different series apart, and is bounded', () => {
  assert.deepEqual(search(outline, 'S01E15').items.map((e) => e.Index), [3, 5]);             // both series' S01E15, in timeline order
  assert.deepEqual(search(outline, 'origins s01e15').items.map((e) => e.Index), [5]);        // narrowed by series
  assert.deepEqual(search(outline, 'mewtwo').items.map((e) => e.Index), [2]);                // an anchored film by title
  assert.deepEqual(search(outline, 'indigo league').items.map((e) => e.Index), [0, 1, 2, 3]); // a custom section label
  assert.deepEqual(search(outline, 'special').items.map((e) => e.Index), [6]);               // by kind
  assert.deepEqual(search(outline, 'pokemon emergency').items.map((e) => e.Index), [1]);     // accents ignored
  assert.deepEqual(search(outline, '').items, []);
  const big = Array.from({ length: 1300 }, (_, i) => E(i, `Episode ${i}`, 'Long', 1, i + 1, A, 'S1'));
  const r = search(big, 'episode', 30);
  assert.equal(r.items.length, 30);
  assert.equal(r.more, 1270);
  assert.equal(search(big, 's1e1299').items[0].Index, 1298);                                // a distant entry, found without paging
});

test('jump lists: first entry of each series and of each season section', () => {
  assert.deepEqual(seriesList(outline), [{ label: 'Pokémon', index: 0 }, { label: 'Pokémon Origins', index: 4 }]);
  assert.deepEqual(seasonList(outline).map((s) => [s.label, s.index]), [['Pokémon · Indigo League', 0], ['Pokémon Origins · Season 1', 4]]);
  assert.deepEqual(seasonList(outline, 'Pokémon Origins').map((s) => [s.label, s.index]), [['Season 1', 4]]);
});

test('results read clearly and positions are 1-based and bounded', () => {
  assert.equal(describe(outline[3]), '#4 · S01E15 · Ash Catches a Pokémon — Pokémon');
  assert.equal(describe(outline[2]), '#3 · Movie · Mewtwo Strikes Back');
  assert.equal(positionIndex('1', 7), 0);
  assert.equal(positionIndex('7', 7), 6);
  assert.equal(positionIndex('8', 7), null);
  assert.equal(positionIndex('0', 7), null);
  assert.equal(positionIndex('x', 7), null);
});
