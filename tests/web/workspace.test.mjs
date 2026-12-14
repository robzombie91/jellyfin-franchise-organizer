import test from 'node:test';
import assert from 'node:assert/strict';
import { definitionUpdate } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/workspace.js';

const doc = { Name: 'Saga', Sources: [
  { SourceId: 'a', ItemId: 'AB-CD' }, { SourceId: 'b', ItemId: null }
] };

test('repair preserves source IDs and does not re-resolve the other members', () => {
  assert.deepEqual(definitionUpdate(doc, { sourceId: 'b', itemId: 'new' }), {
    Name: 'Saga', Sources: [{ SourceId: 'a' }, { SourceId: 'b', ItemId: 'new' }]
  });
  assert.equal(doc.Sources[1].ItemId, null);
});
test('add, remove and rename use complete source lists', () => {
  assert.deepEqual(definitionUpdate(doc, { itemId: 'new' }).Sources, [{ SourceId: 'a' }, { SourceId: 'b' }, { ItemId: 'new' }]);
  assert.deepEqual(definitionUpdate(doc, { sourceId: 'a' }).Sources, [{ SourceId: 'b' }]);
  assert.deepEqual(definitionUpdate(doc, { name: 'New' }), { Name: 'New', Sources: [{ SourceId: 'a' }, { SourceId: 'b' }] });
});
test('reject duplicate targets, stale IDs and removing the final member', () => {
  assert.equal(definitionUpdate(doc, { itemId: 'abcd' }), null);
  assert.equal(definitionUpdate(doc, { sourceId: 'gone' }), null);
  assert.equal(definitionUpdate({ ...doc, Sources: doc.Sources.slice(0, 1) }, { sourceId: 'a' }), null);
});
