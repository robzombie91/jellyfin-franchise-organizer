// BUG-001 regression: run with `node --test tests/web/`. No dependencies.
import test from 'node:test';
import assert from 'node:assert/strict';
import { keyOf, sortKeyOf, detectOrder, insertionIndex } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/order.js';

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

// BUG-006: Jellyfin 12.4's Movies page is a 100-item page of a longer listing; a card must be shown on exactly one page.
import { placement } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/order.js';
const page2 = Array.from({ length: 10 }, (_, i) => `Jjra ${String(i + 1).padStart(2, '0')}`); // the second page of a library, J...
const mid = { previous: true, next: true };

test('BUG-006: a card inside the page range lands in place; one after the last item waits for a later page', () => {
  assert.equal(placement(keys(page2), 'Jjra 05 Saga', mid, 'iira 10').index, 5);
  assert.equal(placement(keys(page2), 'Zeta', mid, 'iira 10').index, null);
});

test('BUG-006: a card between two pages is claimed by the later page only, never by both, never lost', () => {
  const between = 'Iz Saga';                                   // after the last item of page 1 ("Iira 10"), before the first of page 2 ("Jjra 01")
  const page1 = Array.from({ length: 10 }, (_, i) => `Iira ${String(i + 1).padStart(2, '0')}`);
  assert.equal(placement(keys(page1), between, { previous: false, next: true }).index, null, 'page 1 does not claim it');
  assert.deepEqual(placement(keys(page2), between, mid, undefined), { index: null, needsBefore: true }, 'page 2 first needs the previous page\'s last item');
  assert.equal(placement(keys(page2), between, mid, 'iira 10').index, 0, 'then page 2 shows it first');
  assert.equal(placement(keys(page2), 'Iira 03 Saga', mid, 'iira 10').index, null, 'a name inside page 1 is not claimed by page 2');
  assert.equal(placement(keys(page1), 'Iira 03 Saga', { previous: false, next: true }).index, 3);
});

test('BUG-006: descending listings are symmetric; an unknown neighbour hides the card instead of guessing', () => {
  const desc = [...page2].reverse();                          // Jjra 10 ... Jjra 01 on page 2 of a descending listing; page 1 ended at "Kkra 01"
  assert.equal(placement(keys(desc), 'Jz Saga', mid, 'kkra 01').index, 0);
  assert.equal(placement(keys(desc), 'Kz Saga', mid, 'kkra 01').index, null);
  assert.equal(placement(keys(desc), 'Jz Saga', mid, null).index, null);
});

// BUG-006 in production (0.3.2.1): Jellyfin lists by SortName, but the cards only show titles. A real Movies library has forced sort titles
// ("MCU 0001" for Thor, Black Widow...), so the visible titles are not in order and the direction was not recognised: the card went first.
test('forced sort titles: visible titles lose the order, SortNames keep it (production Movies page 1)', () => {
  const rows = [['Austin Powers', 'austin powers'], ['Django Unchained', 'django unchained'], ['Eternals', 'eternals'], ['Thor', 'mcu 0000000007'], ['The Avengers', 'mcu 0000000009'],
    ['Ant-Man', 'mcu 0000000018'], ['Black Widow', 'mcu 0000000020'], ['Black Panther', 'mcu 0000000021'], ['Doctor Strange', 'mcu 0000000023'], ['Minions', 'minions']];
  const titles = rows.map((r) => keyOf(r[0]));
  const sorts = rows.map((r) => sortKeyOf(r[1], r[0]));
  assert.equal(detectOrder(titles), null);
  assert.equal(detectOrder(sorts), 'asc');
  assert.equal(placement(sorts, 'Dragon Ball', { previous: false, next: true }, null).index, 2);
  assert.equal(placement(sorts, 'Zorro', { previous: false, next: true }, null).index, null);
  assert.equal(sortKeyOf('', 'The Matrix'), 'matrix');
  assert.equal(sortKeyOf(undefined, 'A Quiet Night'), 'quiet night');
});

test('unknown sort order: the card is shown once, on the first page only', () => {
  const shuffled = ['kilo', 'alpha', 'zulu', 'echo', 'mike', 'bravo'];
  assert.equal(placement(shuffled, 'Dragon Ball', { previous: false, next: true }, null).index, 0);
  assert.equal(placement(shuffled, 'Dragon Ball', { previous: true, next: true }, 'x').index, null);
  assert.equal(placement(shuffled, 'Dragon Ball', { previous: true, next: false }, undefined).index, null);
});

// Phase 9.1 review L1: a custom sort name is a forced SortName, used verbatim by Jellyfin, so a leading article is NOT dropped from it.
import { placementByKey } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/order.js';
test('custom sort name keeps its leading article when placing the card', () => {
  const sorts = ['alpha', 'bravo', 'the matrix', 'zulu']; // "The Matrix" stored with its article (a forced sort name)
  assert.equal(detectOrder(sorts), 'asc');
  // A sort name "The Apple" belongs under T (before "the matrix"), not under A as the plain title "The Apple" would sit.
  assert.equal(placementByKey(sorts, sortKeyOf('The Apple', 'Dragon Ball'), both).index, 2);
  assert.equal(placement(sorts, 'The Apple', both).index, 1); // the old behaviour: article dropped, so it sorted under A
  assert.equal(placementByKey(sorts, sortKeyOf('', 'The Apple'), both).index, 1); // no custom name: the title's article is dropped, as before
});
