// Phase 9.2: what an anchor choice means, and the in-context neighbours.
import test from 'node:test';
import assert from 'node:assert/strict';
const { anchorOf, contextOf, seasonLabel, episodeLabel } = await import('../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/anchors.js');

const season = (n) => ({ Id: 's' + n, IndexNumber: n, Name: 'S' + n });
test('an anchor needs a series, a numbered season and an episode', () => {
  assert.equal(anchorOf({ seriesId: 'x', season: season(2), episode: null, placement: 'After' }), null);
  assert.equal(anchorOf({ seriesId: 'x', season: { Id: 'u', IndexNumber: null }, episode: { IndexNumber: 1 }, placement: 'After' }), null);   // unnumbered
  assert.deepEqual(anchorOf({ seriesId: 'x', season: season(2019), episode: { IndexNumber: 54 }, placement: 'Before' }), { SeriesItemId: 'x', Season: 2019, Episode: 54, Placement: 'Before' });
  assert.equal(anchorOf({ seriesId: 'x', season: season(0), episode: { IndexNumber: 0 }, placement: 'whatever' }).Placement, 'After');
});

test('the item is shown after or before its anchor episode, between the neighbours', () => {
  const n = [{ Id: 'e53', IndexNumber: 53, Name: 'A' }, { Id: 'e54', IndexNumber: 54, Name: 'B' }, { Id: 'e55', IndexNumber: 55, Name: 'C' }];
  const after = contextOf(n, 'e54', 'After', 'Film').map((c) => c.inserted ? 'film' : episodeLabel(c.ep));
  assert.deepEqual(after, ['E53', 'E54', 'film', 'E55']);
  assert.deepEqual(contextOf(n, 'e54', 'Before', 'Film').map((c) => c.inserted ? 'film' : episodeLabel(c.ep)), ['E53', 'film', 'E54', 'E55']);
  assert.deepEqual(contextOf(n.slice(1), 'e54', 'Before', 'F').map((c) => c.inserted ? 'film' : episodeLabel(c.ep)), ['film', 'E54', 'E55']);
});

test('seasons and multi-episode files are labelled so they cannot be mixed up', () => {
  assert.equal(seasonLabel(season(0)), 'Specials (season 0)');
  assert.equal(seasonLabel(season(2019)), 'Season 2019');
  assert.match(seasonLabel({ IndexNumber: null, Name: 'Extras' }), /unnumbered/);
  assert.equal(episodeLabel({ IndexNumber: 5, IndexNumberEnd: 6 }), 'E5–E6');
});
