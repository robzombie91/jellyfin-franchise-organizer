// Episode ranges of season entries: labels, membership, split checks and the operations a split sends.
import test from 'node:test';
import assert from 'node:assert/strict';
import { rangeLabel, isRanged, inRange, splitProblem, splitOps } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/draft.js';
const { describeNode } = await import('../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/orders.js');

const season = (extra = {}) => ({ type: 'season', Id: 'n1', SourceId: 's1', SeasonNumber: 1, ...extra });

test('range labels match the server’s section names', () => {
  assert.equal(rangeLabel(season()), null);
  assert.equal(rangeLabel(season({ FirstEpisode: 1, LastEpisode: 12 })), 'Episodes 1–12');
  assert.equal(rangeLabel(season({ FirstEpisode: 5, LastEpisode: 5 })), 'Episode 5');
  assert.equal(rangeLabel(season({ FirstEpisode: 13 })), 'Episodes 13 onwards');
  assert.equal(rangeLabel(season({ LastEpisode: 4, FirstEpisode: null })), 'Episodes up to 4');
  assert.equal(rangeLabel(season({ FirstEpisode: 0, LastEpisode: 0 })), 'Episode 0');
});

test('an episode belongs to a range by number; a whole season holds everything', () => {
  assert.equal(isRanged(season()), false);
  assert.equal(isRanged({ type: 'series', FirstEpisode: 1 }), false);
  assert.equal(inRange(season(), null), true);
  const r = season({ FirstEpisode: 3, LastEpisode: 5 });
  assert.deepEqual([2, 3, 5, 6, null].map((n) => inRange(r, n)), [false, true, true, false, false]);
});

test('a split point must fall inside the entry and leave something for the second part', () => {
  assert.match(splitProblem({ type: 'series' }, 3), /Only a season entry/);
  assert.match(splitProblem(season(), NaN), /Enter the number/);
  assert.equal(splitProblem(season(), 6), null);
  assert.match(splitProblem(season({ FirstEpisode: 4 }), 3), /starts at episode 4/);
  assert.equal(splitProblem(season({ FirstEpisode: 4 }), 4), null);
  assert.match(splitProblem(season({ LastEpisode: 8 }), 8), /ends at episode 8/);
});

test('splitting keeps the first part, adds the rest right after it, and moves the second part’s corrections with their episodes', () => {
  const node = season({ FirstEpisode: 2, LastEpisode: 10 });
  const view = { Id: 'v', SectionOverrides: [], Nodes: [{ type: 'item', Id: 'm' }, node, { type: 'series', Id: 'x' }],
    EntryOverrides: [{ Key: { NodeId: 'n1', Season: 1, Episode: 3 }, Hidden: true }, { Key: { NodeId: 'n1', Season: 1, Episode: 8 }, Date: '2001-01-01T00:00:00Z' }, { Key: { NodeId: 'other', Season: 1, Episode: 9 }, Hidden: true }] };

  const ops = splitOps(view, node, 6, 'n2', 'series-item');

  assert.deepEqual(ops[0], { Op: 'setEpisodeRange', ViewId: 'v', NodeId: 'n1', FirstEpisode: 2, LastEpisode: 6 });
  assert.deepEqual(ops[1], { Op: 'addNode', ViewId: 'v', NodeId: 'n2', Type: 'season', ItemId: 'series-item', SeasonNumber: 1, FirstEpisode: 7, LastEpisode: 10, Index: 2 });
  assert.deepEqual(ops.slice(2), [
    { Op: 'setEntryOverride', ViewId: 'v', NodeId: 'n2', Season: 1, Episode: 8, Date: '2001-01-01T00:00:00Z', Hidden: false },
    { Op: 'setEntryOverride', ViewId: 'v', NodeId: 'n1', Season: 1, Episode: 8, Date: null, Hidden: false }]);
});

test('splitting a whole season leaves both outer ends open', () => {
  const node = season();
  const ops = splitOps({ Id: 'v', SectionOverrides: [], EntryOverrides: [], Nodes: [node] }, node, 12, 'n2', 'it');
  assert.equal(ops[0].FirstEpisode, null);
  assert.equal(ops[0].LastEpisode, 12);
  assert.equal(ops[1].FirstEpisode, 13);
  assert.equal(ops[1].LastEpisode, null);
  assert.equal(ops[1].Index, 1);
});

test('a row for part of a season names its range and is not called automatic', () => {
  const doc = { Sources: [{ SourceId: 's1', ItemId: 'aa', Status: 'Resolved', Reference: { Kind: 'Series', Title: 'Show' } }] };
  const node = season({ FirstEpisode: 1, LastEpisode: 12 });
  const view = { Id: 'v', SectionOverrides: [], EntryOverrides: [], Nodes: [node] };
  const r = describeNode(doc, view, node, { aa: { Name: 'Show' } });
  assert.match(r.sub, /Season 1 · Episodes 1–12/);
  assert.ok(r.chips.some((c) => c.text === 'Part of the season'));
  assert.ok(!r.chips.some((c) => c.text === 'Automatic'));
});

import { seriesToSeasonsOps } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/draft.js';
test('a series entry becomes one entry per season in its place, and each season keeps its own settings', () => {
  const view = { Id: 'v', Nodes: [{ type: 'item', Id: 'm' }, { type: 'series', Id: 'sr', SourceId: 's1' }],
    SectionOverrides: [{ Key: { NodeId: 'sr', SeasonNumber: 2 }, DisplayName: 'Arc Two', DisplayNumber: null, Position: null, Hidden: true }],
    EntryOverrides: [{ Key: { NodeId: 'sr', Season: 1, Episode: 4 }, Date: '2001-01-01T00:00:00Z', Hidden: false }] };
  const ops = seriesToSeasonsOps(view, view.Nodes[1], [1, 2], ['a', 'b'], 'item');
  assert.deepEqual(ops.map((o) => o.Op), ['addNode', 'addNode', 'setEntryOverride', 'setOverride', 'removeNode']);
  assert.deepEqual(ops.slice(0, 2).map((o) => [o.NodeId, o.SeasonNumber, o.Index, o.ItemId, o.Type]), [['a', 1, 1, 'item', 'season'], ['b', 2, 2, 'item', 'season']]);
  assert.deepEqual(ops[2], { Op: 'setEntryOverride', ViewId: 'v', NodeId: 'a', Season: 1, Episode: 4, Date: '2001-01-01T00:00:00Z', Hidden: false });
  assert.deepEqual(ops[3], { Op: 'setOverride', ViewId: 'v', NodeId: 'b', SeasonNumber: null, DisplayName: 'Arc Two', DisplayNumber: null, Position: null, Hidden: true });
  assert.deepEqual(ops[4], { Op: 'removeNode', ViewId: 'v', NodeId: 'sr' });
});
test('a hidden series stays hidden as seasons', () => {
  const view = { Id: 'v', Nodes: [{ type: 'series', Id: 'sr' }], SectionOverrides: [{ Key: { NodeId: 'sr', SeasonNumber: null }, Hidden: true }], EntryOverrides: [] };
  const ops = seriesToSeasonsOps(view, view.Nodes[0], [1, 2], ['a', 'b'], 'item');
  assert.deepEqual(ops.filter((o) => o.Op === 'setOverride').map((o) => [o.NodeId, o.Hidden]), [['a', true], ['b', true]]);
});
