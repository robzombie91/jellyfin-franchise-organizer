// Phase 9.2: saved view choices are written in order, never older over newer, and only what the user chose.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createPrefs, effective } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/prefs.js';

const views = [{ Id: 'a' }, { Id: 'b' }, { Id: 'c' }];
const MODES = ['flat', 'grouped', 'manual', 'chronological'];

// A fake of the server's rules (UserPreferenceStore): a revision counted by the server, writes and resets name the revision they are based on, a reset leaves an empty
// entry that keeps the revision, an unchanged write changes nothing, a refusal is 409 with the current state. Several clients (tabs, devices) can share one.
function fakeServer() {
  const S = { rev: 0, viewId: null, mode: null, log: [], hold: null };
  const dto = () => ({ ViewId: S.viewId, Mode: S.mode, Stale: false, Rev: S.rev });
  const refuse = () => { const e = new Error('conflict'); e.status = 409; e.state = dto(); return e; };
  S.client = (clockSkew = 0) => async (method, path, body) => {
    if (S.hold && method === 'PUT') { await S.hold(body); }
    const ifRev = method === 'PUT' ? body.IfRev : Number(new URL('http://x/' + path).searchParams.get('ifRev'));
    S.log.push({ method, ifRev, clockSkew, body });
    if (method === 'GET') { return dto(); }
    if (ifRev !== S.rev) { throw refuse(); }
    if (method === 'PUT') {
      const viewId = body.ViewId ?? S.viewId; const mode = body.Mode ?? S.mode;
      if (viewId !== S.viewId || mode !== S.mode) { S.viewId = viewId; S.mode = mode; S.rev++; }
      return dto();
    }
    if (S.viewId || S.mode) { S.viewId = null; S.mode = null; S.rev++; }
    return dto();
  };
  return S;
}
const tick = () => new Promise((r) => setTimeout(r, 5));

test('rapid choices go out one at a time, merged, newest last, each based on the revision the server last answered', async () => {
  const sent = []; const gates = [];
  const request = (method, path, body) => { if (method !== 'PUT') { return Promise.resolve({ Rev: 4 }); } sent.push(body); return new Promise((r) => gates.push(r)); };
  const prefs = createPrefs(request);
  await prefs.load('f');
  const p1 = prefs.save('f', { viewId: 'a' });
  await Promise.resolve(); await Promise.resolve();
  prefs.save('f', { viewId: 'b' }); prefs.save('f', { mode: 'manual' }); prefs.save('f', { viewId: 'c' });
  assert.equal(sent.length, 1);                 // only the first is on its way
  gates[0]({ Rev: 5 });
  await p1; await tick();
  assert.equal(sent.length, 2);
  assert.deepEqual([sent[1].ViewId, sent[1].Mode], ['c', 'manual']);   // the merged newest
  assert.deepEqual([sent[0].IfRev, sent[1].IfRev], [4, 5]);
  assert.equal('Seq' in sent[0], false);
  gates[1]({ Rev: 6 });
});

test('a failed write is swallowed (not remembering must not break viewing) and the next one still goes, on the same revision', async () => {
  let n = 0; const sent = [];
  const prefs = createPrefs(async (m, p, b) => { if (m === 'PUT') { sent.push(b); if (n++ === 0) { throw new Error('down'); } } return { Rev: 0 }; });
  await prefs.save('f', { mode: 'flat' });
  await prefs.save('f', { mode: 'grouped' });
  assert.deepEqual(sent.map((b) => b.IfRev), [0, 0]);
});

test('clock skew is irrelevant: two devices whose clocks are an hour apart are ordered by the server alone', async () => {
  const srv = fakeServer(); const realNow = Date.now;
  try {
    const a = createPrefs(srv.client(0)); const b = createPrefs(srv.client(3_600_000));
    await a.load('f'); await b.load('f');
    Date.now = () => realNow() + 3_600_000; await b.save('f', { mode: 'manual' });   // the fast device chooses first
    Date.now = () => realNow() - 3_600_000; await a.load('f'); await a.save('f', { mode: 'chronological' });   // the slow device chooses later, after reading
    assert.equal(srv.mode, 'chronological');                // the later accepted choice wins, not the later clock
    assert.equal(srv.log.filter((l) => l.method === 'PUT').length, 2);
  } finally { Date.now = realNow; }
});

test('two tabs: the choice accepted first stays; the other tab gets the authoritative state, no retry, and can choose again', async () => {
  const srv = fakeServer(); const conflicts = [];
  const a = createPrefs(srv.client());
  const b = createPrefs(srv.client(), { onConflict: (id, st) => conflicts.push([id, st]) });
  await a.load('f'); await b.load('f');                      // both based on revision 0
  await a.save('f', { mode: 'manual' });
  await b.save('f', { mode: 'chronological' });              // based on 0: refused
  assert.equal(srv.mode, 'manual');
  assert.deepEqual(conflicts, [['f', { viewId: null, mode: 'manual', stale: false, rev: 1 }]]);
  assert.equal(srv.log.filter((l) => l.method === 'PUT').length, 2);   // b did not retry
  assert.equal(b.revision('f'), 1);
  await b.save('f', { mode: 'chronological' });              // the user chooses again: now based on 1
  assert.equal(srv.mode, 'chronological');
});

test('a request delayed past a newer accepted choice is refused, never applied over it', async () => {
  const srv = fakeServer(); const conflicts = [];
  const slow = createPrefs(srv.client(), { onConflict: (id, st) => conflicts.push(st) });
  const fast = createPrefs(srv.client());
  await slow.load('f'); await fast.load('f');
  let release; srv.hold = (body) => (body.Mode === 'flat' ? new Promise((r) => { release = r; }) : null);   // slow's request is held in the network
  const delayed = slow.save('f', { mode: 'flat' });
  await tick();
  srv.hold = null;
  await fast.save('f', { mode: 'grouped' });                 // arrives first and is accepted
  release(); await delayed;
  assert.equal(srv.mode, 'grouped');
  assert.equal(conflicts.length, 1);
  assert.equal(conflicts[0].mode, 'grouped');
});

test('what was waiting when a conflict arrives is dropped, not applied on top of the other device\'s newer choice', async () => {
  const srv = fakeServer();
  const a = createPrefs(srv.client()); const b = createPrefs(srv.client());
  await a.load('f'); await b.load('f');
  let release; srv.hold = (body) => (body.Mode === 'flat' ? new Promise((r) => { release = r; }) : null);
  const first = b.save('f', { mode: 'flat' });               // in flight
  await tick();
  srv.hold = null;
  b.save('f', { mode: 'manual' });                           // made while it is on its way: waiting
  await a.save('f', { mode: 'grouped' });                    // the other device is accepted first
  release(); await first; await tick();
  assert.equal(srv.mode, 'grouped');
  assert.equal(srv.log.filter((l) => l.method === 'PUT' && l.body.Mode === 'manual').length, 0);   // the waiting one never went out
});

test('an unchanged write leaves the revision alone and the next write is still accepted; a stale unchanged write is still answered with the current state', async () => {
  const srv = fakeServer(); const conflicts = [];
  const a = createPrefs(srv.client(), { onConflict: (id, st) => conflicts.push(st) });
  const b = createPrefs(srv.client());
  await a.load('f'); await b.load('f');
  await a.save('f', { mode: 'manual' });                     // rev 1
  await a.save('f', { mode: 'manual' });                     // unchanged: no new revision
  assert.equal(srv.rev, 1); assert.equal(a.revision('f'), 1);
  await a.save('f', { mode: 'flat' });                       // still accepted
  assert.equal(srv.mode, 'flat');
  await b.save('f', { mode: 'flat' });                       // b is stale (based on 0) although its value equals the stored one
  assert.equal(b.revision('f'), 2);                          // it adopted the current revision
  await b.save('f', { mode: 'chronological' });
  assert.equal(srv.mode, 'chronological');
  assert.equal(conflicts.length, 0);
});

test('reset drops what is waiting, deletes with the current revision, and a request delayed past it cannot bring the choice back', async () => {
  const srv = fakeServer();
  const a = createPrefs(srv.client()); const b = createPrefs(srv.client());
  await a.load('f'); await b.load('f');
  await a.save('f', { mode: 'manual' });                     // rev 1
  await b.load('f');                                         // b: rev 1
  let release; srv.hold = (body) => (body.Mode === 'chronological' ? new Promise((r) => { release = r; }) : null);
  const late = b.save('f', { mode: 'chronological' });       // based on 1, held
  await tick(); srv.hold = null;
  a.save('f', { mode: 'flat' }); a.save('f', { viewId: 'x' });
  assert.deepEqual(await a.reset('f'), { ok: true });        // a's waiting changes were dropped; the reset is based on rev 1
  assert.equal(srv.rev, 2); assert.equal(srv.mode, null);
  release(); await late;                                     // b's held write is based on 1: refused
  assert.equal(srv.mode, null);
  assert.equal(srv.log.filter((l) => l.method === 'PUT' && l.body.Mode === 'flat').length, 0);
});

test('a reset based on an old revision is refused with the current state and changes nothing', async () => {
  const srv = fakeServer();
  const a = createPrefs(srv.client()); const b = createPrefs(srv.client());
  await a.load('f'); await b.load('f');
  await a.save('f', { mode: 'manual' });
  const r = await b.reset('f');
  assert.deepEqual(r, { ok: false, conflict: true, state: { viewId: null, mode: 'manual', stale: false, rev: 1 } });
  assert.equal(srv.mode, 'manual');
  assert.deepEqual(await b.reset('f'), { ok: true });        // after adopting, a deliberate reset works
  assert.equal(srv.mode, null);
});

test('a refusal whose body could not be read is answered by asking the server', async () => {
  const srv = fakeServer(); const inner = srv.client(); const seen = [];
  const request = async (m, p, b) => { try { return await inner(m, p, b); } catch (e) { delete e.state; throw e; } };
  const a = createPrefs(srv.client()); const b = createPrefs(request, { onConflict: (id, st) => seen.push(st) });
  await a.load('f'); await b.load('f');
  await a.save('f', { mode: 'manual' });
  await b.save('f', { mode: 'flat' });
  assert.equal(seen[0].mode, 'manual');
  assert.equal(b.revision('f'), 1);
});

test('reset when the server cannot be reached is not an error for viewing', async () => {
  const prefs = createPrefs(async (m) => { if (m === 'DELETE') { throw new Error('down'); } return { Rev: 0 }; });
  assert.deepEqual(await prefs.reset('f'), { ok: false });
});

test('load returns null when nothing is saved or the server fails; a saved choice carries its revision', async () => {
  assert.equal(await createPrefs(async () => ({ ViewId: null, Mode: null, Stale: false, Rev: 3 })).load('f'), null);
  assert.equal(await createPrefs(async () => { throw new Error('x'); }).load('f'), null);
  assert.deepEqual(await createPrefs(async () => ({ ViewId: 'b', Mode: 'manual', Stale: false, Rev: 7 })).load('f'), { viewId: 'b', mode: 'manual', stale: false, rev: 7 });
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

// ---- 0.6.1.0: layout per mode and the inline browser's entry per mode (optional maps, merged, written through the same revision queue)
test('layout and entry choices are maps by mode: they merge while waiting, the newest value of a mode wins, and they go out in the same write as the other fields', async () => {
  const sent = []; const gates = [];
  const request = (method, path, body) => { if (method !== 'PUT') { return Promise.resolve({ Rev: 1 }); } sent.push(body); return new Promise((r) => gates.push(() => r({ Rev: 1 + sent.length }))); };
  const prefs = createPrefs(request);
  await prefs.load('f');
  const first = prefs.save('f', { layouts: { manual: 'grid' } });
  await Promise.resolve(); await Promise.resolve();
  prefs.save('f', { layouts: { flat: 'list' } }); prefs.save('f', { layouts: { manual: 'list' }, entries: { flat: 'k:1' } }); prefs.save('f', { entries: { grouped: 'k:' } });
  assert.equal(sent.length, 1);
  assert.deepEqual(sent[0], { ViewId: null, Mode: null, Layouts: { manual: 'grid' }, Entries: null, IfRev: 1 });
  gates[0](); await tick(); await tick(); gates[1](); await first; await prefs.idle('f');
  assert.equal(sent.length, 2, 'what waited went out as one write');
  assert.deepEqual(sent[1], { ViewId: null, Mode: null, Layouts: { flat: 'list', manual: 'list' }, Entries: { flat: 'k:1', grouped: 'k:' }, IfRev: 2 });
});

test('a conflict adopts the server\'s layouts and entries and drops waiting layout changes (no retry on top of someone else\'s newer choice)', async () => {
  const S = fakeServer();
  S.layouts = { manual: 'grid' }; S.entries = { flat: 'a:1' }; S.rev = 5;
  const request = S.client();
  const conflicts = [];
  const prefs = createPrefs(async (m, p, b) => { try { return await request(m, p, b); } catch (e) { if (e.status === 409) { e.state = { ...e.state, Layouts: S.layouts, Entries: S.entries }; } throw e; } }, { onConflict: (id, cur) => conflicts.push(cur) });
  await prefs.load('f');
  S.rev = 9; // another device chose meanwhile
  await prefs.save('f', { layouts: { manual: 'list' } });
  assert.equal(conflicts.length, 1);
  assert.deepEqual(conflicts[0].layouts, { manual: 'grid' });
  assert.deepEqual(conflicts[0].entries, { flat: 'a:1' });
  assert.equal(S.log.filter((x) => x.method === 'PUT').length, 1, 'the refused write was not retried');
});

test('load keeps layouts and entries, and a state that holds only them counts as a saved view (so Reset saved view is offered)', async () => {
  const prefs = createPrefs(async () => ({ ViewId: null, Mode: null, Stale: false, Rev: 3, Layouts: { manual: 'grid' }, Entries: { flat: 'k:2' } }));
  const loaded = await prefs.load('f');
  assert.deepEqual(loaded, { viewId: null, mode: null, stale: false, rev: 3, layouts: { manual: 'grid' }, entries: { flat: 'k:2' } });
  assert.equal(await createPrefs(async () => ({ Rev: 3 })).load('f'), null, 'nothing saved reads as none');
});

// ---- 0.6.1.0 review (M2): a refused layout or entry write is retried once only when nobody changed THOSE modes; a newer choice of the same mode always wins.
function mapServer() {
  const S = { rev: 0, viewId: null, mode: null, layouts: {}, entries: {}, puts: [] };
  const dto = () => ({ ViewId: S.viewId, Mode: S.mode, Stale: false, Rev: S.rev, Layouts: Object.keys(S.layouts).length ? { ...S.layouts } : null, Entries: Object.keys(S.entries).length ? { ...S.entries } : null });
  S.write = (b) => { S.viewId = b.ViewId ?? S.viewId; S.mode = b.Mode ?? S.mode; Object.assign(S.layouts, b.Layouts || {}); Object.assign(S.entries, b.Entries || {}); S.rev++; };
  S.client = () => async (method, path, body) => {
    if (method === 'GET') { return dto(); }
    S.puts.push(body);
    if (body.IfRev !== S.rev) { const e = new Error('conflict'); e.status = 409; e.state = dto(); throw e; }
    S.write(body); return dto();
  };
  return S;
}

test('another tab remembered a season (a different field): this tab\'s layout choice is retried on the current revision and saved, with no conflict message', async () => {
  const S = mapServer(); const conflicts = [];
  const prefs = createPrefs(S.client(), { onConflict: () => conflicts.push(1) });
  await prefs.load('f');
  S.write({ Entries: { flat: 'n1:2' } });             // the other tab
  await prefs.save('f', { layouts: { manual: 'grid' } }); await prefs.idle('f');
  assert.equal(S.layouts.manual, 'grid');
  assert.equal(S.entries.flat, 'n1:2', 'the other tab\'s choice is kept');
  assert.equal(conflicts.length, 0);
  assert.deepEqual(S.puts.map((p) => p.IfRev), [0, 1]);
});

test('another tab chose a layout for the SAME mode: it is not overwritten, nothing is retried and the conflict is reported', async () => {
  const S = mapServer(); const conflicts = [];
  const prefs = createPrefs(S.client(), { onConflict: (id, cur) => conflicts.push(cur) });
  await prefs.load('f');
  S.write({ Layouts: { manual: 'list' } });            // the other tab, newer, same mode
  await prefs.save('f', { layouts: { manual: 'grid' } }); await prefs.idle('f');
  assert.equal(S.layouts.manual, 'list');
  assert.equal(S.puts.length, 1);
  assert.equal(conflicts.length, 1);
  assert.deepEqual(conflicts[0].layouts, { manual: 'list' });
});

test('a refused write that includes the order or the mode is never retried (Phase 9.2 rule unchanged)', async () => {
  const S = mapServer(); const conflicts = [];
  const prefs = createPrefs(S.client(), { onConflict: () => conflicts.push(1) });
  await prefs.load('f');
  S.write({ Entries: { flat: 'x:1' } });
  await prefs.save('f', { mode: 'manual', layouts: { manual: 'grid' } }); await prefs.idle('f');
  assert.equal(S.mode, null); assert.equal(S.puts.length, 1); assert.equal(conflicts.length, 1);
});

test('retries are bounded when other writers keep changing unrelated fields', async () => {
  const S = mapServer(); const conflicts = [];
  const client = S.client();
  const prefs = createPrefs(async (m, p, b) => { if (m === 'PUT') { S.write({ Entries: { grouped: 'k' + S.rev } }); } return client(m, p, b); }, { onConflict: () => conflicts.push(1) });
  await prefs.load('f');
  await prefs.save('f', { layouts: { flat: 'list' } });
  for (let i = 0; i < 6; i++) { await prefs.idle('f'); await tick(); } // retries chain into new writes after the one in flight
  assert.ok(S.puts.length <= 3, `at most two retries (${S.puts.length} writes)`);
  assert.equal(conflicts.length, 1);
  assert.equal(S.layouts.flat, undefined);
});

test('Phase 9.4.1A: a remembered or requested mode that is hidden falls back to the configured default, and is used again when shown', () => {
  const views = [{ Id: 'a' }, { Id: 'b' }];
  const p = (q) => new URLSearchParams(q);
  const shown = ['flat', 'manual'];                                   // grouped and chronological hidden by an administrator
  const saved = { viewId: 'b', mode: 'chronological' };
  const hidden = effective({ views, params: p(''), saved, modes: shown, fallbackMode: 'manual' });
  assert.equal(hidden.mode, 'manual');                                // fell back to the default
  assert.equal(hidden.fromSaved.mode, false);
  assert.equal(hidden.view.Id, 'b');                                  // the remembered order is unaffected by mode visibility
  assert.equal(effective({ views, params: p('mode=grouped'), saved: null, modes: shown, fallbackMode: 'flat' }).mode, 'flat');   // a hidden mode in the URL
  assert.equal(effective({ views, params: p('mode=manual'), saved, modes: shown, fallbackMode: 'flat' }).mode, 'manual');
  const back = effective({ views, params: p(''), saved, modes: ['flat', 'grouped', 'manual', 'chronological'], fallbackMode: 'flat' });
  assert.equal(back.mode, 'chronological');                           // shown again: the saved choice applies without being re-made
  // a hidden order: the user-facing list no longer holds it, so the saved order falls back to the franchise default (first visible)
  assert.equal(effective({ views: [{ Id: 'a' }], params: p(''), saved: { viewId: 'b' }, modes: shown }).view.Id, 'a');
});
