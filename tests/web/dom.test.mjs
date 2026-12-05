import test from 'node:test';
import assert from 'node:assert/strict';
import { plural } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/dom.js';

test('plural inflects the noun by the count (0 and 2+ plural, exactly 1 singular)', () => {
  assert.equal(plural(0, 'viewing order'), '0 viewing orders');
  assert.equal(plural(1, 'viewing order'), '1 viewing order');
  assert.equal(plural(2, 'viewing order'), '2 viewing orders');
  assert.equal(plural(1, 'member'), '1 member');
  assert.equal(plural(3, 'film', 'films'), '3 films');
  assert.equal(plural(1, 'series', 'series'), '1 series');
  assert.equal(plural(2, 'series', 'series'), '2 series');
});
