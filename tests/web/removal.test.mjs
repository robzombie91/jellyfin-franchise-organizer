// M1: what removing entries or dissolving a group does, derived the way the server derives it.
import test from 'node:test';
import assert from 'node:assert/strict';
import { removalEffects, dissolveOps } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/draft.js';

const item = (Id, SourceId, extra = {}) => ({ type: 'item', Id, SourceId, ...extra });
const group = (Id, Children) => ({ type: 'group', Id, Name: Id, Children });
const doc = (views) => ({ Sources: [], Views: views.map((Nodes, i) => ({ Id: 'v' + i, Nodes, SectionOverrides: [], EntryOverrides: [] })) });

test('a group counts its entries; sources used nowhere else leave the franchise', () => {
  const d = doc([[item('a', 's1'), group('G', [item('f1', 's2'), item('f2', 's3'), item('f3', 's4')])]]);
  const r = removalEffects(d, 'v0', ['G']);
  assert.equal(r.entries.length, 3);
  assert.equal(r.groups.length, 1);
  assert.deepEqual(r.leaving.sort(), ['s2', 's3', 's4']);
});

test('a source still used by another order stays', () => {
  const d = doc([[group('G', [item('f1', 's2'), item('f2', 's3')])], [item('x', 's3')]]);
  assert.deepEqual(removalEffects(d, 'v0', ['G']).leaving, ['s2']);
});

test('a source still used by another entry of the same order stays', () => {
  const d = doc([[item('a', 's1'), item('b', 's1'), item('c', 's2')]]);
  assert.deepEqual(removalEffects(d, 'v0', ['a']).leaving, []);
  assert.deepEqual(removalEffects(d, 'v0', ['a', 'b']).leaving, ['s1']);
});

test('an anchor keeps its series: removing the series entry does not remove the member while an item is anchored to it', () => {
  const d = doc([[{ type: 'series', Id: 'ser', SourceId: 'sh' }, item('film', 'sf', { Anchor: { SourceId: 'sh', Season: 1, Episode: 2, Placement: 'After' } })]]);
  assert.deepEqual(removalEffects(d, 'v0', ['ser']).leaving, []);
  assert.deepEqual(removalEffects(d, 'v0', ['ser', 'film']).leaving.sort(), ['sf', 'sh']);
});

test('removing the anchored item frees its anchor series only if nothing else holds it', () => {
  const d = doc([[item('film', 'sf', { Anchor: { SourceId: 'sh', Season: 1, Episode: 1, Placement: 'Before' } })], [{ type: 'series', Id: 'ser', SourceId: 'sh' }]]);
  assert.deepEqual(removalEffects(d, 'v0', ['film']).leaving, ['sf']);
});

test('customisations of removed entries are counted', () => {
  const d = doc([[item('a', 's1'), item('b', 's2')]]);
  d.Views[0].SectionOverrides = [{ Key: { NodeId: 'a', SeasonNumber: null }, Hidden: true }];
  d.Views[0].EntryOverrides = [{ Key: { NodeId: 'a', Season: null, Episode: null }, Date: 'x' }, { Key: { NodeId: 'b', Season: null, Episode: null }, Date: 'y' }];
  assert.equal(removalEffects(d, 'v0', ['a']).customisations, 2);
});

// the server's MoveNode and RemoveNode on a model
const serverApply = (nodes, ops) => {
  nodes = structuredClone(nodes);
  for (const op of ops) {
    if (op.Op === 'removeNode') { nodes = nodes.filter((n) => n.Id !== op.NodeId).map((n) => (n.type === 'group' ? { ...n, Children: n.Children.filter((c) => c.Id !== op.NodeId) } : n)); continue; }
    let moved = null;
    nodes = nodes.filter((n) => { if (n.Id === op.NodeId) { moved = n; return false; } return true; });
    for (const g of nodes) { if (g.type === 'group') { g.Children = g.Children.filter((c) => { if (c.Id === op.NodeId) { moved = c; return false; } return true; }); } }
    const list = op.ParentGroupId ? nodes.find((n) => n.Id === op.ParentGroupId).Children : nodes;
    list.splice(Math.max(0, Math.min(op.Index ?? list.length, list.length)), 0, moved);
  }
  return nodes;
};
const flat = (nodes) => nodes.map((n) => (n.type === 'group' ? `${n.Id}[${n.Children.map((c) => c.Id).join('')}]` : n.Id)).join(' ');

test('dissolving a group keeps its entries, in order, where the group stood', () => {
  const nodes = [item('a', 's'), group('G', [item('x', 's'), item('y', 's'), item('z', 's')]), item('b', 's')];
  assert.equal(flat(serverApply(nodes, dissolveOps({ Id: 'v', Nodes: nodes }, ['G']))), 'a x y z b');
});

test('dissolving several groups, an empty group, and the first and last position', () => {
  const nodes = [group('G', [item('x', 's'), item('y', 's')]), item('m', 's'), group('H', [item('p', 's')]), group('E', []), item('n', 's')];
  assert.equal(flat(serverApply(nodes, dissolveOps({ Id: 'v', Nodes: nodes }, ['G', 'H', 'E']))), 'x y m p n');
  assert.equal(flat(serverApply(nodes, dissolveOps({ Id: 'v', Nodes: nodes }, ['H']))), 'G[xy] m p E[] n');
  const last = [item('a', 's'), group('G', [item('x', 's'), item('y', 's')])];
  assert.equal(flat(serverApply(last, dissolveOps({ Id: 'v', Nodes: last }, ['G']))), 'a x y');
});

test('dissolving never removes a member: no entry is lost', () => {
  const nodes = [group('G', [item('x', 's1'), item('y', 's2')])];
  const after = serverApply(nodes, dissolveOps({ Id: 'v', Nodes: nodes }, ['G']));
  assert.equal(after.filter((n) => n.type === 'item').length, 2);
});
