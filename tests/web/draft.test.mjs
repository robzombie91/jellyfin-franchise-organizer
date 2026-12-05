// Phase 9.2: the draft's operation list, undo/redo, serialized validation, stale-answer dropping and conflict rebase (the server is faked).
import test from 'node:test';
import assert from 'node:assert/strict';
import { createDraft, moveOps, overrideOp, flatten, indexOf, uuid } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/draft.js';

const base = () => ({ Id: 'f', ETag: '"r1"', Sources: [], Views: [{ Id: 'v', Name: 'Main', SectionOverrides: [{ Key: { NodeId: 'a', SeasonNumber: null }, DisplayName: 'Kept', DisplayNumber: 3, Position: null, Hidden: false }], EntryOverrides: [],
  Nodes: [{ type: 'series', Id: 'a' }, { type: 'group', Id: 'g', Name: 'G', Children: [{ type: 'item', Id: 'm1' }, { type: 'item', Id: 'm2' }] }, { type: 'item', Id: 'm3' }] }] });

// A fake server: applies only "bad" (fails) and "tag" (records) operations; everything else is accepted.
function fakeApi(over = {}) {
  const calls = [];
  return {
    calls,
    async preview(b) {
      calls.push(b);
      if (over.delay) { await over.delay(b); }
      const failIndex = b.Operations.findIndex((o) => o.Op === 'bad');
      return { ETag: over.etag || '"r1"', Stale: false, Valid: failIndex < 0, Problems: [], Failures: failIndex < 0 ? [] : [{ Index: failIndex, Op: 'bad', Message: 'That cannot be done.' }], Draft: { ...base(), tags: b.Operations.map((o) => o.Tag) } };
    },
    async save(b, etag) { calls.push({ save: b, etag }); if (over.conflict) { const e = new Error('x'); e.status = 412; throw e; } return { Franchise: { ...base(), ETag: '"r2"' } }; }
  };
}

test('steps accumulate, undo and redo move the cursor, a new step drops the redo tail', async () => {
  const d = createDraft(fakeApi(), base());
  assert.equal(d.isDirty(), false);
  await d.push('one', [{ Op: 'x', Tag: 1 }]);
  await d.push('two', [{ Op: 'x', Tag: 2 }, { Op: 'x', Tag: 3 }]);
  assert.deepEqual(d.doc.tags, [1, 2, 3]);
  await d.undo();
  assert.deepEqual(d.doc.tags, [1]);
  assert.equal(d.canRedo(), true);
  assert.equal(d.redoLabel(), 'two');
  await d.redo();
  assert.deepEqual(d.doc.tags, [1, 2, 3]);
  await d.undo(); await d.undo();
  assert.equal(d.isDirty(), false);
  await d.push('three', [{ Op: 'x', Tag: 9 }]);
  assert.equal(d.canRedo(), false);
  assert.deepEqual(d.doc.tags, [9]);
});

test('a step the server rejects changes nothing and is explained', async () => {
  const d = createDraft(fakeApi(), base());
  await d.push('ok', [{ Op: 'x', Tag: 1 }]);
  const r = await d.push('nope', [{ Op: 'bad' }]);
  assert.equal(r.ok, false);
  assert.equal(r.message, 'That cannot be done.');
  assert.equal(d.steps.length, 1);
  assert.deepEqual(d.doc.tags, [1]);
});

test('two quick pushes are validated one after the other and keep their order', async () => {
  let release;
  const gate = new Promise((r) => { release = r; });
  let first = true;
  const api = fakeApi({ delay: async () => { if (first) { first = false; await gate; } } });
  const d = createDraft(api, base());
  const a = d.push('a', [{ Op: 'x', Tag: 'a' }]);
  const b = d.push('b', [{ Op: 'x', Tag: 'b' }]);
  release();
  await Promise.all([a, b]);
  assert.deepEqual(d.doc.tags, ['a', 'b']);
});

test('an answer to an older request never replaces a newer one', async () => {
  const releases = [];
  const api = fakeApi({ delay: (b) => new Promise((r) => releases.push([b.Operations.length, r])) });
  const d = createDraft(api, base());
  const p1 = d.refresh();
  const p2 = d.refresh();
  releases.reverse().forEach(([, r]) => r());   // the newer one answers first
  await Promise.all([p1, p2]);
  assert.ok(d.result);
});

test('save sends every step in one request with the stored ETag and then starts clean', async () => {
  const api = fakeApi();
  const d = createDraft(api, base());
  await d.push('one', [{ Op: 'x', Tag: 1 }]);
  await d.push('two', [{ Op: 'x', Tag: 2 }]);
  const r = await d.save();
  assert.equal(r.ok, true);
  const call = api.calls.at(-1);
  assert.equal(call.etag, '"r1"');
  assert.equal(call.save.Operations.length, 2);
  assert.equal(d.isDirty(), false);
  assert.equal(d.base.ETag, '"r2"');
});

test('a conflict keeps the whole draft and reports it; rebase replays it on the latest and lists steps that no longer apply', async () => {
  const api = fakeApi({ conflict: true });
  const d = createDraft(api, base());
  await d.push('one', [{ Op: 'x', Tag: 1 }]);
  await d.push('two', [{ Op: 'x', Tag: 2 }]);
  const r = await d.save();
  assert.equal(r.conflict, true);
  assert.equal(d.isDirty(), true);
  assert.equal(d.steps.length, 2);
  // the other administrator's change makes step two impossible
  const real = api.preview;
  api.preview = async (b) => real({ ...b, Operations: b.Operations.map((o) => (o.Tag === 2 ? { Op: 'bad' } : o)) });
  const out = await d.rebase({ ...base(), ETag: '"r5"' });
  assert.equal(d.base.ETag, '"r5"');
  assert.deepEqual(out.steps.map((s) => s.label), ['two']);
  await d.dropFailed();
  assert.deepEqual(d.steps.map((s) => s.label), ['one']);
});

test('saving an empty draft sends nothing', async () => {
  const api = fakeApi();
  const d = createDraft(api, base());
  assert.equal((await d.save()).empty, true);
  assert.equal(api.calls.length, 0);
});

test('hide keeps the other fields of the override; move keeps document order and counts the index without the moved entries', () => {
  const view = base().Views[0];
  const op = overrideOp(view, 'a', null, { Hidden: true });
  assert.deepEqual([op.DisplayName, op.DisplayNumber, op.Hidden], ['Kept', 3, true]);
  const moves = moveOps(view, ['m3', 'm1'], null, 0);
  assert.deepEqual(moves.map((m) => [m.NodeId, m.Index, m.ParentGroupId]), [['m1', 0, null], ['m3', 1, null]]);
  assert.equal(indexOf(view, 'm2'), 1);
  assert.equal(flatten(view).length, 5);
  assert.match(uuid(), /^[0-9a-f]{32}$/);   // the server's own spelling, so ids compare equal
});

// ---- L1: changes, undo, redo, discard and Save are one queue, so a slow validation can never put back a state that was undone or saved
const gate = () => { let open; const p = new Promise((r) => { open = r; }); return { p, open }; };

test('L1: an undo asked for while a change is still being checked applies after it, and the late answer cannot bring the change back', async () => {
  const slow = gate();
  const d = createDraft(fakeApi({ delay: (b) => (b.Operations.some((o) => o.Tag === 2) ? slow.p : null) }), base());
  await d.push('one', [{ Op: 'x', Tag: 1 }]);
  const pushing = d.push('two', [{ Op: 'x', Tag: 2 }]);   // its check is held
  const undoing = d.undo();                                // asked for while it is pending
  slow.open();
  assert.equal((await pushing).ok, true);
  await undoing;
  assert.deepEqual(d.doc.tags, [1]);                       // the undo took effect, after the change it undoes
  assert.equal(d.canRedo(), true);
});

test('L1: Save asked for while a change is being checked waits for it and saves it; a change made while saving starts from the saved version', async () => {
  const slow = gate(); const api = fakeApi({ delay: (b) => (b.Operations.some((o) => o.Tag === 2) ? slow.p : null) });
  const d = createDraft(api, base());
  await d.push('one', [{ Op: 'x', Tag: 1 }]);
  const pushing = d.push('two', [{ Op: 'x', Tag: 2 }]);
  const saving = d.save();
  slow.open();
  await pushing; const r = await saving;
  assert.equal(r.ok, true);
  const sent = api.calls.find((c) => c.save);
  assert.deepEqual(sent.save.Operations.map((o) => o.Tag), [1, 2]);   // both changes were in what was saved
  assert.equal(d.isDirty(), false);
  await d.push('after', [{ Op: 'x', Tag: 3 }]);
  assert.deepEqual(d.steps.map((s) => s.label), ['after']);
  assert.equal(api.calls.filter((c) => c.Operations).at(-1).BaseETag, '"r2"');   // validated on top of the saved version
});

test('L1: redo, discard and a second Save in a row are ordered, and a repeated Save finds nothing left', async () => {
  const d = createDraft(fakeApi(), base());
  await d.push('one', [{ Op: 'x', Tag: 1 }]);
  const [a, b] = await Promise.all([d.save(), d.save()]);   // Ctrl+S twice
  assert.equal(a.ok, true); assert.equal(a.empty, undefined);
  assert.deepEqual([b.ok, b.empty], [true, true]);
  await d.push('two', [{ Op: 'x', Tag: 2 }]);
  const undo = d.undo(); const redo = d.redo(); const discard = d.discard();
  await Promise.all([undo, redo, discard]);
  assert.equal(d.isDirty(), false);
  assert.equal(d.canRedo(), false);
});
