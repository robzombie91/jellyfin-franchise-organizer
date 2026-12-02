// BUG-001 regression: run with `node --test tests/web/`. No dependencies.
import test from 'node:test';
import assert from 'node:assert/strict';
import { keyOf, detectOrder, insertionIndex } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/order.js';

// A realistic Anime library page in Jellyfin's SortName order: leading articles ignored, digits first.
const anime = ['3-gatsu no Lion', '86', 'Akira', 'The Apothecary Diaries', 'Attack on Titan', 'Bleach', 'Cowboy Bebop', 'Death Note',
  'Demon Slayer', 'Dr. Stone', 'Fullmetal Alchemist', 'Gintama', 'Hunter x Hunter', 'Naruto', 'One Piece', 'The Promised Neverland',
  'Re:Zero', 'Steins;Gate', 'Vinland Saga', 'Yu Yu Hakusho'];
const keys = (names) => names.map(keyOf);
const both = { previous: false, next: false };
const place = (names, name, pages = both) => {
  const i = insertionIndex(keys(names), name, pages);
  return i === null ? null : [...names.slice(0, i), `[${name}]`, ...names.slice(i)];
};

// The 0.3.1.0 logic, verbatim: every pair must be ordered by the visible titles, ascending only.
const legacySorted = (names) => {
  const n = names.map((x) => x.toLowerCase());
  return n.length > 1 && n.every((x, i) => i === 0 || n[i - 1].localeCompare(x, undefined, { sensitivity: 'base', numeric: true }) <= 0);
};

test('BUG-001 reproduced: the old check calls a real, name-sorted Anime page "not sorted", so the card went first', () => {
  assert.equal(legacySorted(anime), false);
  assert.equal(detectOrder(keys(anime)), 'asc');
});

test('Dragon Ball lands between Dr. Stone and Fullmetal Alchemist, not first', () => {
  const r = place(anime, 'Dragon Ball');
  assert.equal(r.indexOf('[Dragon Ball]'), r.indexOf('Dr. Stone') + 1);
  assert.equal(r[r.indexOf('[Dragon Ball]') + 1], 'Fullmetal Alchemist');
  assert.deepEqual(r.filter((x) => !x.startsWith('[')), anime, 'native order untouched');
});

test('descending name sort: the card goes after the larger names, before the smaller', () => {
  const desc = [...anime].reverse();
  const r = place(desc, 'Dragon Ball');
  assert.equal(r.indexOf('[Dragon Ball]'), r.indexOf('Fullmetal Alchemist') + 1);
  assert.equal(r[r.indexOf('[Dragon Ball]') + 1], 'Dr. Stone');
  assert.equal(detectOrder(keys(desc)), 'desc');
});

test('articles are ignored for the franchise too ("The Dragon Ball" sorts under D)', () => {
  const r = place(anime, 'The Dragon Ball');
  assert.equal(r.indexOf('[The Dragon Ball]'), r.indexOf('Dr. Stone') + 1);
});

test('paging: a card that belongs past the last card, or before the first, waits for its own page', () => {
  assert.equal(place(anime, 'Zzz', { previous: false, next: true }), null);
  assert.equal(place(anime, 'Zzz', { previous: true, next: false }).at(-1), '[Zzz]');
  assert.equal(place(anime, '0', { previous: true, next: false }), null);
  assert.equal(place(anime, '0', { previous: false, next: true })[0], '[0]');
  const middlePage = anime.slice(5, 12); // Bleach … Gintama
  assert.equal(place(middlePage, 'Dragon Ball', { previous: true, next: true }).indexOf('[Dragon Ball]'), middlePage.indexOf('Fullmetal Alchemist'));
  assert.equal(place(middlePage, 'Akira', { previous: true, next: true }), null);
  assert.equal(place(middlePage, 'Naruto', { previous: true, next: true }), null);
});

test('another sort (date added, random titles) keeps the old behaviour: first', () => {
  const shuffled = ['Naruto', 'Akira', 'Gintama', 'Bleach', 'Death Note', 'One Piece', 'Cowboy Bebop', 'Steins;Gate'];
  assert.equal(detectOrder(keys(shuffled)), null);
  assert.equal(insertionIndex(keys(shuffled), 'Dragon Ball', both), 0);
});

test('numbers sort numerically and equal names do not confuse the direction', () => {
  assert.equal(place(['Show 2', 'Show 10', 'Show 20'], 'Show 3').indexOf('[Show 3]'), 1);
  assert.equal(detectOrder(['a', 'a', 'a']), null);
});
