// H1: moving several entries together must give the intended final order. The model below applies each operation the way the server's ViewEditor.MoveNode does
// (remove the entry from wherever it is, insert it into the parent at clamp(index)), so the test asserts the exact final sequence the server would produce.
import test from 'node:test';
import assert from 'node:assert/strict';
import { moveOps } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/draft.js';

const item = (Id) => ({ type: 'item', Id });
const group = (Id, kids) => ({ type: 'group', Id, Children: kids.map(item) });
const view = (nodes) => ({ Id: 'v', Nodes: nodes });
const serverMove = (v, ops) => {
  let nodes = structuredClone(v.Nodes);
  for (const op of ops) {
    let moved = null;
    nodes = nodes.filter((n) => { if (n.Id === op.NodeId) { moved = n; return false; } return true; });
    for (const g of nodes) { if (g.type === 'group') { const keep = g.Children.filter((c) => { if (c.Id === op.NodeId) { moved = c; return false; } return true; }); g.Children = keep; } }
    const list = op.ParentGroupId ? nodes.find((n) => n.Id === op.ParentGroupId).Children : nodes;
    list.splice(Math.max(0, Math.min(op.Index ?? list.length, list.length)), 0, moved);
  }
  return nodes;
};
const flat = (nodes) => nodes.map((n) => (n.type === 'group' ? `${n.Id}[${n.Children.map((c) => c.Id).join('')}]` : n.Id)).join(' ');

test('every selection moved to every position of a flat list: the exact final sequence', () => {
  const L = ['A', 'B', 'C', 'D', 'E', 'F'];
  let cases = 0;
  for (let mask = 1; mask < (1 << L.length); mask++) {
    const ids = L.filter((_, i) => mask & (1 << i));
    const rest = L.filter((x) => !ids.includes(x));
    for (let index = 0; index <= rest.length; index++) {
      const want = [...rest.slice(0, index), ...ids, ...rest.slice(index)].join('');
      const got = serverMove(view(L.map(item)), moveOps(view(L.map(item)), ids, null, index)).map((n) => n.Id).join('');
      assert.equal(got, want, `move ${ids.join('+')} to index ${index} among the rest`);
      cases++;
    }
  }
  assert.equal(cases, 249);
});

test('the example of the review: A B C D E, A+B after D gives C D A B E', () => {
  const v = view(['A', 'B', 'C', 'D', 'E'].map(item));
  assert.equal(flat(serverMove(v, moveOps(v, ['A', 'B'], null, 2))), 'C D A B E');
});

test('selection given in any order keeps the document order', () => {
  const v = view(['A', 'B', 'C', 'D'].map(item));
  assert.equal(flat(serverMove(v, moveOps(v, ['C', 'A'], null, 1))), 'B A C D');
});

test('into a group: from the top level, from another group, mixed, at the start and the end', () => {
  const v = () => view([item('A'), group('G', ['x', 'y', 'z']), item('B'), group('H', ['p', 'q']), item('C')]);
  assert.equal(flat(serverMove(v(), moveOps(v(), ['A', 'B'], 'G', 1))), 'G[xAByz] H[pq] C');
  assert.equal(flat(serverMove(v(), moveOps(v(), ['x', 'p'], 'G', 0))), 'A G[xpyz] B H[q] C');
  assert.equal(flat(serverMove(v(), moveOps(v(), ['y', 'B', 'q'], 'H', 2))), 'A G[xz] H[pyBq] C');
  assert.equal(flat(serverMove(v(), moveOps(v(), ['A', 'C'], 'H', 99))), 'G[xyz] B H[pqAC]');
});

test('out of a group to the top level, before and after the group itself', () => {
  const v = () => view([item('A'), group('G', ['x', 'y', 'z']), item('B')]);
  assert.equal(flat(serverMove(v(), moveOps(v(), ['x', 'z'], null, 0))), 'x z A G[y] B');
  assert.equal(flat(serverMove(v(), moveOps(v(), ['x', 'z'], null, 3))), 'A G[y] B x z');
  assert.equal(flat(serverMove(v(), moveOps(v(), ['x', 'y', 'z'], null, 1))), 'A x y z G[] B');
});

test('step up and down by one (selection moves as a block)', () => {
  const v = view(['A', 'B', 'C', 'D', 'E'].map(item));
  // block B+D one place later: the rest is A C E; the block's first entry was at 1, so it goes to index 2
  assert.equal(flat(serverMove(v, moveOps(v, ['B', 'D'], null, 2))), 'A C B D E');
  // and one place earlier from index 1 -> 0
  assert.equal(flat(serverMove(v, moveOps(v, ['B', 'D'], null, 0))), 'B D A C E');
});
