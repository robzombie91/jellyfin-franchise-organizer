// Phase 9.2: how the picker asks for results (bounded pages, specials, source-series and season filters) and describes them.
import test from 'node:test';
import assert from 'node:assert/strict';
const w = globalThis; // picker.js imports dom.js, which only touches the DOM when called
const { queryFor, describe, PAGE, MAX_SHOWN, same } = await import('../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/picker.js');

test('every search is one bounded page', () => {
  const q = queryFor({ term: 'ash', type: 'all', seriesId: '', season: '', start: 40 });
  assert.equal(q.Limit, PAGE);
  assert.equal(q.StartIndex, 40);
  assert.ok(PAGE <= 50 && MAX_SHOWN <= 500);
  assert.equal(q.IncludeItemTypes, 'Series,Season,Episode,Movie');
});

test('specials are episodes of season 0; a series and a season narrow the search', () => {
  assert.deepEqual([queryFor({ term: 'x', type: 'special', start: 0 }).IncludeItemTypes, queryFor({ term: 'x', type: 'special', start: 0 }).ParentIndexNumber], ['Episode', 0]);
  const q = queryFor({ term: '', type: 'Episode', seriesId: 'abc', season: '3', start: 0 });
  assert.deepEqual([q.ParentId, q.ParentIndexNumber], ['abc', 3]);
  assert.equal(queryFor({ term: 'x', type: 'Movie', seriesId: '', season: '5', start: 0 }).ParentIndexNumber, undefined);
});

test('results are described by kind, number, series and year', () => {
  assert.equal(describe({ Type: 'Episode', ParentIndexNumber: 2, IndexNumber: 5, SeriesName: 'Show', ProductionYear: 2001 }), 'Episode · S2E5 · Show · 2001');
  assert.equal(describe({ Type: 'Episode', ParentIndexNumber: 0, IndexNumber: 1, SeriesName: 'Show' }), 'Special · S0E1 · Show');
  assert.equal(describe({ Type: 'Movie', ProductionYear: 2010 }), 'Movie · 2010');
  assert.equal(describe({ Type: 'Season', IndexNumber: 2019, SeriesName: 'WWE' }), 'Season 2019 · WWE');
  assert.equal(same('AB-CD', 'abcd'), true);
});
