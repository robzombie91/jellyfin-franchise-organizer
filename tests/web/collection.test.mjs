import test from 'node:test';
import assert from 'node:assert/strict';
import { providerLinks, safeImage, usageNotes, resultTitle } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/collection.js';

test('a TMDB id links to its collection page; other ids are labels only', () => {
  assert.deepEqual(providerLinks({ Tmdb: '86311' }), [{ label: 'TMDB collection 86311', url: 'https://www.themoviedb.org/collection/86311' }]);
  assert.deepEqual(providerLinks({ Imdb: 'tt1' }), [{ label: 'Imdb tt1', url: null }]);
  assert.deepEqual(providerLinks({ Tmdb: '86311/../x' }), [{ label: 'Tmdb 86311/../x', url: null }]);
  assert.deepEqual(providerLinks({ Tmdb: '' }), []);
  assert.deepEqual(providerLinks(null), []);
});

test('only https images are shown', () => {
  assert.equal(safeImage('https://image.tmdb.org/t/p/w500/a.jpg'), 'https://image.tmdb.org/t/p/w500/a.jpg');
  for (const bad of ['http://image.tmdb.org/a.jpg', 'javascript:alert(1)', 'data:image/png;base64,AAAA', '', null, 'not a url']) { assert.equal(safeImage(bad), null); }
});

test('notes explain when the franchise page would not show the collection artwork or description', () => {
  const ok = { Available: true };
  assert.deepEqual(usageNotes({ PosterMode: 'auto', BackdropMode: 'auto', Description: '' }, ok), []);
  const notes = usageNotes({ PosterMode: 'custom', BackdropMode: 'member', Description: 'Ours' }, ok);
  assert.equal(notes.length, 3);
  assert.match(notes[0], /poster is an uploaded image/);
  assert.match(notes[1], /backdrop is taken from a franchise member/);
  assert.match(notes[2], /own description/);
  assert.deepEqual(usageNotes({ PosterMode: 'custom' }, { Available: false }), []);
  assert.deepEqual(usageNotes(null, ok), []);
});

test('result titles carry the year when there is one', () => {
  assert.equal(resultTitle({ Name: 'The Avengers Collection', Year: 2012 }), 'The Avengers Collection (2012)');
  assert.equal(resultTitle({ Name: 'Alien Collection' }), 'Alien Collection');
  assert.equal(resultTitle({}), 'Untitled');
});
