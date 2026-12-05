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

// ---- L5: editing a date never un-hides an episode, hiding never erases a date correction
import { entryOverrideOp } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/orders.js';
const ov = (extra) => ({ Id: 'v', EntryOverrides: [{ Key: { NodeId: 'n', Season: 1, Episode: 2 }, Date: '2001-05-05T00:00:00Z', Hidden: true, ...extra }], SectionOverrides: [] });
const series = { type: 'series', Id: 'n' };

test('L5: a new date on an episode that was hidden keeps it hidden', () => {
  const op = entryOverrideOp(ov(), series, { season: 1, episode: 2, date: '2002-02-02', hidden: false, hideTouched: false });
  assert.equal(op.Hidden, true);
  assert.equal(op.Date, '2002-02-02T00:00:00.000Z');
});

test('L5: hiding an episode with a date correction keeps the date; restoring needs an explicit uncheck', () => {
  const view = ov({ Hidden: false });
  assert.deepEqual([entryOverrideOp(view, series, { season: 1, episode: 2, date: '', hidden: true, hideTouched: true })].map((o) => [o.Hidden, o.Date]), [[true, '2001-05-05T00:00:00Z']]);
  const un = entryOverrideOp(ov(), series, { season: 1, episode: 2, date: '', hidden: false, hideTouched: true });
  assert.deepEqual([un.Hidden, un.Date], [false, '2001-05-05T00:00:00Z']);
});

test('L5: nothing touched sends nothing; an incomplete episode key sends nothing; another episode is not affected by this one\'s override', () => {
  assert.equal(entryOverrideOp(ov(), series, { season: 1, episode: 2, date: '', hidden: true, hideTouched: false }), null);
  assert.equal(entryOverrideOp(ov(), series, { season: 1, episode: null, date: '2002-02-02', hidden: false, hideTouched: false }), null);
  const other = entryOverrideOp(ov(), series, { season: 1, episode: 3, date: '2002-02-02', hidden: false, hideTouched: false });
  assert.deepEqual([other.Hidden, other.Episode], [false, 3]);
});

test('L5: an item entry takes a sort date and has no visibility override', () => {
  const item = { type: 'item', Id: 'i' };
  const op = entryOverrideOp({ Id: 'v', EntryOverrides: [], SectionOverrides: [] }, item, { season: null, episode: null, date: '2003-03-03', hidden: true, hideTouched: true });
  assert.deepEqual([op.Season, op.Episode, op.Hidden, op.Date], [null, null, false, '2003-03-03T00:00:00.000Z']);
});
