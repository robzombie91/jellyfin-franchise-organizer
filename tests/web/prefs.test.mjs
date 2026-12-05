// Phase 9.2: saved view choices are written in order, never older over newer, and only what the user chose.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createPrefs, effective } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/prefs.js';

const views = [{ Id: 'a' }, { Id: 'b' }, { Id: 'c' }];
const MODES = ['flat', 'grouped', 'manual', 'chronological'];

test('rapid choices go out one at a time, merged, newest last, with rising sequence numbers', async () => {
  const sent = []; const gates = [];
  const request = (method, path, body) => { if (method !== 'PUT') { return Promise.resolve({}); } sent.push(body); return new Promise((r) => gates.push(r)); };
  const prefs = createPrefs(request, () => 1000);
  const p1 = prefs.save('f', { viewId: 'a' });
  await Promise.resolve(); await Promise.resolve();
  prefs.save('f', { viewId: 'b' }); prefs.save('f', { mode: 'manual' }); prefs.save('f', { viewId: 'c' });
  assert.equal(sent.length, 1);                 // only the first is on its way
  gates[0]({});
  await p1; await new Promise((r) => setTimeout(r, 10));
  assert.equal(sent.length, 2);
  assert.deepEqual([sent[1].ViewId, sent[1].Mode], ['c', 'manual']);   // the merged newest
  assert.ok(sent[1].Seq > sent[0].Seq);
  gates[1]({});
});

test('a failed write is swallowed (not remembering must not break viewing) and later writes still go', async () => {
  let n = 0; const sent = [];
  const prefs = createPrefs(async (m, p, b) => { if (m === 'PUT') { sent.push(b); if (n++ === 0) { throw new Error('down'); } } return {}; });
  await prefs.save('f', { mode: 'flat' });
  await prefs.save('f', { mode: 'grouped' });
  assert.equal(sent.length, 2);
});

test('reset drops what is waiting and deletes', async () => {
  const calls = [];
  const prefs = createPrefs(async (m) => { calls.push(m); return {}; });
  prefs.save('f', { mode: 'flat' });
  prefs.save('f', { mode: 'manual' });
  assert.equal(await prefs.reset('f'), true);
  await new Promise((r) => setTimeout(r, 5));
  assert.deepEqual(calls.filter((c) => c !== 'GET').slice(-1), ['DELETE']);
  assert.equal(calls.filter((c) => c === 'PUT').length, 0);   // nothing had gone out yet, and what was waiting is dropped, never written after the reset
});

test('load returns null when nothing is saved or the server fails', async () => {
  assert.equal(await createPrefs(async () => ({ ViewId: null, Mode: null, Stale: false })).load('f'), null);
  assert.equal(await createPrefs(async () => { throw new Error('x'); }).load('f'), null);
  assert.deepEqual(await createPrefs(async () => ({ ViewId: 'b', Mode: 'manual', Stale: false })).load('f'), { viewId: 'b', mode: 'manual', stale: false });
});

test('precedence: the URL, then the saved choice if still valid, then the first order and the safe mode', () => {
  const p = (q) => new URLSearchParams(q);
  assert.deepEqual([effective({ views, params: p(''), saved: null, modes: MODES }).view.Id, effective({ views, params: p(''), saved: null, modes: MODES }).mode], ['a', 'flat']);
  const saved = { viewId: 'c', mode: 'chronological' };
  const e = effective({ views, params: p(''), saved, modes: MODES });
  assert.deepEqual([e.view.Id, e.mode, e.fromSaved.view, e.fromSaved.mode], ['c', 'chronological', true, true]);
  const explicit = effective({ views, params: p('view=b&mode=grouped'), saved, modes: MODES });
  assert.deepEqual([explicit.view.Id, explicit.mode], ['b', 'grouped']);
  const gone = effective({ views, params: p(''), saved: { viewId: 'zzz', mode: 'manual' }, modes: MODES });
  assert.deepEqual([gone.view.Id, gone.mode, gone.fromSaved.view], ['a', 'manual', false]);   // a deleted order falls back; the mode survives
  assert.equal(effective({ views, params: p('view=zzz'), saved, modes: MODES }).view.Id, 'a');  // an unknown order in the URL is not replaced by the saved one
  assert.equal(effective({ views, params: p('mode=bogus'), saved: null, modes: MODES }).mode, 'flat');
});
