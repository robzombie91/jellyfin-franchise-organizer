// Phase 9.2: what an entry row says, and which drops are allowed (with the reason) in the visual editor.
import test from 'node:test';
import assert from 'node:assert/strict';
const { describeNode, dropVerdict } = await import('../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/orders.js');

const doc = { Sources: [{ SourceId: 's1', ItemId: 'AA-11', Status: 'Resolved', Reference: { Kind: 'Series', Title: 'Show' } }, { SourceId: 's2', ItemId: 'bb22', Status: 'Missing', Reference: { Kind: 'Movie', Title: 'Old Film' } }] };
const names = { aa11: { Name: 'Show', ProductionYear: 1999 } };
const view = { Id: 'v', SectionOverrides: [{ Key: { NodeId: 'a', SeasonNumber: null }, DisplayName: 'Saga', Hidden: false }, { Key: { NodeId: 'a', SeasonNumber: 2 }, Hidden: true }], EntryOverrides: [{ Key: { NodeId: 'a', Season: 1, Episode: 3 }, Date: '2000-01-01T00:00:00Z' }],
  Nodes: [{ type: 'series', Id: 'a', SourceId: 's1' }, { type: 'item', Id: 'm', SourceId: 's2', Category: 'Movie', Anchor: { SourceId: 's1', Season: 1, Episode: 54, Placement: 'After' } }, { type: 'item', Id: 'm2', SourceId: 's2', Category: 'Special' },
    { type: 'group', Id: 'g', Name: 'Films', Kind: 'Category', Children: [{ type: 'item', Id: 'c1', SourceId: 's2', Category: 'Movie' }] }, { type: 'season', Id: 't', SourceId: 's1', SeasonNumber: 2 }] };
const d = (id) => describeNode(doc, view, view.Nodes.find((n) => n.Id === id) || view.Nodes[3].Children[0], names);

test('a series row shows its name, year and what is manual, hidden or corrected', () => {
  const r = d('a');
  assert.equal(r.title, 'Show');
  assert.match(r.sub, /1999/);
  const chips = r.chips.map((c) => c.text);
  assert.ok(chips.includes('Custom name, number or position'));
  assert.ok(chips.includes('1 season hidden'));
  assert.ok(chips.includes('1 date correction'));
  assert.ok(!chips.includes('Automatic'));
});

test('an anchored item names its place; an unanchored one says it keeps its own; a missing source is flagged', () => {
  const a = d('m');
  assert.ok(a.chips.some((c) => c.tone === 'anchor' && /After S1E54 of Show/.test(c.text)));
  assert.ok(a.chips.some((c) => c.tone === 'bad' && /Missing/.test(c.text)));
  assert.ok(d('m2').chips.some((c) => c.text === 'Own place'));
  assert.equal(d('m').title, 'Old Film');   // the stored title when the library has none
});

test('a plain season row is automatic and says which season', () => {
  const r = d('t');
  assert.match(r.sub, /Season 2/);
  assert.ok(r.chips.some((c) => c.text === 'Automatic'));
});

test('only single items go into a group, groups never nest, and an anchored item stays out of groups', () => {
  assert.equal(dropVerdict(view, ['m2'], 'g', 0).ok, true);
  assert.match(dropVerdict(view, ['a'], 'g', 0).reason, /Only single items/);
  assert.match(dropVerdict(view, ['t'], 'g', 0).reason, /Only single items/);
  assert.match(dropVerdict(view, ['g'], 'g', 0).reason, /cannot be placed inside groups/);
  assert.match(dropVerdict(view, ['m'], 'g', 0).reason, /between episodes/);
  assert.equal(dropVerdict(view, ['a', 'g'], null, 1).ok, true);
  assert.equal(dropVerdict(view, ['nope'], null, 0).ok, false);
  assert.equal(dropVerdict(view, ['m2'], 'missing', 0).ok, false);
});
