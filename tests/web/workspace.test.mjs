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

// Leaving the dashboard page with unsaved changes: which link clicks count as leaving.
import { leavesPage } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/workspace.js';
const link = (attrs) => ({ getAttribute: (k) => attrs[k] ?? null, hasAttribute: (k) => k in attrs });
const click = (extra = {}) => ({ button: 0, ctrlKey: false, metaKey: false, shiftKey: false, altKey: false, defaultPrevented: false, ...extra });
test('a plain click on a link to another page leaves; new tabs, downloads, modified clicks and the same page do not', () => {
  const here = '#/configurationpage?name=Franchise%20Organizer';
  assert.equal(leavesPage(click(), link({ href: '#/dashboard/libraries' }), here), true);
  assert.equal(leavesPage(click(), link({ href: '#/franchise?id=1' }), here), true);
  assert.equal(leavesPage(click(), link({ href: here }), here), false);
  assert.equal(leavesPage(click(), link({ href: '#' }), here), false);
  assert.equal(leavesPage(click(), link({ href: '/x', target: '_blank' }), here), false);
  assert.equal(leavesPage(click(), link({ href: '/x', download: '' }), here), false);
  assert.equal(leavesPage(click({ ctrlKey: true }), link({ href: '/x' }), here), false);
  assert.equal(leavesPage(click({ button: 1 }), link({ href: '/x' }), here), false);
  assert.equal(leavesPage(click({ defaultPrevented: true }), link({ href: '/x' }), here), false);
  assert.equal(leavesPage(click(), null, here), false);
});
