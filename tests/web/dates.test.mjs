// Phase 9.4.2: planning bulk date corrections (never silently replacing the administrator's own dates), date-only input, and the draft's undo, redo and cancel.
import test from 'node:test';
import assert from 'node:assert/strict';
import { isDay, day, dateOp, plan, skippedText, ownDate } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/dates.js';
import { createDraft } from '../../src/Jellyfin.Plugin.FranchiseOrganizer/Web/draft.js';

const m = (id, over = {}) => ({ ItemId: id, NodeId: 'n', Season: 1, Episode: +id.slice(1), Suggested: null, Override: null, Correctable: true, ...over });

test('a typed date is a real calendar day, checked without any time zone', () => {
  for (const ok of ['2000-11-16', '2000-02-29', '2004-02-29', '1900-01-01', '2099-12-31']) { assert.equal(isDay(ok), true, ok); }
  for (const bad of ['2001-02-29', '1900-02-29', '2000-13-01', '1999-04-31', '16.11.2000', '2000-1-1', '', null, '1899-12-31', '2000-11-16T00:00:00Z']) { assert.equal(isDay(bad), false, String(bad)); }
});

test('an override is written as the calendar day at midnight, as the viewing-order editor writes it, and read back as the same day', () => {
  const op = dateOp('v', m('e4'), '2000-11-16');
  assert.deepEqual(op, { Op: 'setEntryOverride', ViewId: 'v', NodeId: 'n', Season: 1, Episode: 4, Date: '2000-11-16T00:00:00.000Z', Hidden: false });
  assert.equal(day(op.Date), '2000-11-16');
  assert.equal(day('2000-11-16'), '2000-11-16');
  assert.equal(dateOp('v', m('e4'), null).Date, null);   // a revert removes the override
  const item = dateOp('v', { NodeId: 'film', Season: null, Episode: null }, '1999-01-02');
  assert.equal(item.Season, null); assert.equal(item.Episode, null);
});

test('file-name dates: only correctable entries with a suggestion; your own dates are kept unless replacing was chosen', () => {
  const chosen = [m('e1', { Suggested: '2000-01-03' }), m('e2', { Suggested: '2000-01-10', Override: '1999-05-05' }), m('e3', { Correctable: false, Suggested: '2000-01-17' }),
    m('e4'), m('e5', { Suggested: '2000-01-31', Override: '2000-01-31' })];
  const keep = plan('suggest', 'v', chosen);
  assert.deepEqual(keep.ops.map((o) => [o.Episode, o.Date]), [[1, '2000-01-03T00:00:00.000Z']]);
  assert.deepEqual(keep.skipped, { uncorrectable: 1, overridden: 1, noSuggestion: 1, unchanged: 1 });
  assert.match(skippedText(keep.skipped), /1 entry kept your own date/);
  const replace = plan('suggest', 'v', chosen, { replace: true });
  assert.deepEqual(replace.ops.map((o) => o.Episode), [1, 2]);
});

test('one date for several entries, and reverting only the ones that have a date of yours', () => {
  const chosen = [m('e1'), m('e2', { Override: '1999-05-05' }), m('e3', { Correctable: false })];
  assert.deepEqual(plan('set', 'v', chosen, { date: '2001-01-01' }).ops.map((o) => o.Episode), [1]);
  assert.deepEqual(plan('set', 'v', chosen, { date: '2001-01-01', replace: true }).ops.map((o) => o.Episode), [1, 2]);
  const revert = plan('revert', 'v', chosen);
  assert.deepEqual(revert.ops.map((o) => [o.Episode, o.Date]), [[2, null]]);
  assert.deepEqual(revert.skipped, { uncorrectable: 1, overridden: 0, noSuggestion: 0, unchanged: 1 });
});

test('review fix: a chosen entry kept across filters is judged by the draft as it is now, not by the report it was chosen from', () => {
  // e1 was chosen while it had no date of yours; a later step gave it one. The selection still says Override: null.
  const view = { EntryOverrides: [{ Key: { NodeId: 'n', Season: 1, Episode: 1 }, Date: '1999-05-05T00:00:00.000Z', Hidden: false }, { Key: { NodeId: 'other', Season: 1, Episode: 2 }, Date: '1990-01-01T00:00:00Z', Hidden: false }] };
  const chosen = [m('e1', { Suggested: '2000-01-03' }), m('e2', { Suggested: '2000-01-10' })];
  const current = (x) => ownDate(view, x);
  assert.equal(current(chosen[0]), '1999-05-05'); assert.equal(current(chosen[1]), null);   // another node's override is not this entry's
  const keep = plan('suggest', 'v', chosen, { current });
  assert.deepEqual(keep.ops.map((o) => o.Episode), [2]);          // the date set in the draft is not replaced silently
  assert.equal(keep.skipped.overridden, 1);
  assert.deepEqual(plan('revert', 'v', chosen, { current }).ops.map((o) => [o.Episode, o.Date]), [[1, null]]);   // and it can be reverted
  assert.deepEqual(plan('revert', 'v', chosen).ops, []);           // (the stale report alone would have missed it)
  assert.equal(ownDate({ EntryOverrides: [{ Key: { NodeId: 'n', Season: 1, Episode: 1 }, Date: null, Hidden: true }] }, chosen[0]), null);   // hidden, no date
});

test('a bulk correction is one draft step: undo, redo and cancel restore exactly, and nothing is sent to Save before it is pressed', async () => {
  const sent = [];
  const api = { async preview(b) { sent.push(['preview', b.Operations.length]); return { ETag: '"r1"', Stale: false, Valid: true, Problems: [], Failures: [], Draft: { Id: 'f', ETag: '"r1"', Views: [] } }; },
    async save(b, etag) { sent.push(['save', b.Operations.length, etag]); return { Franchise: { Id: 'f', ETag: '"r2"', Views: [] } }; } };
  const d = createDraft(api, { Id: 'f', ETag: '"r1"', Views: [] });
  const fix = plan('suggest', 'v', [m('e1', { Suggested: '2000-01-03' }), m('e2', { Suggested: '2000-01-10' })]).ops;
  assert.equal((await d.push('Use file-name dates (2 entries)', fix)).ok, true);
  assert.equal((await d.push('Back to Jellyfin\'s date (1 entry)', plan('revert', 'v', [m('e1', { Override: '2000-01-03' })]).ops)).ok, true);
  assert.equal(d.ops().length, 3);
  await d.undo(); assert.equal(d.ops().length, 2); assert.equal(d.redoLabel(), 'Back to Jellyfin\'s date (1 entry)');
  await d.redo(); assert.equal(d.ops().length, 3);
  assert.equal(sent.filter((s) => s[0] === 'save').length, 0);
  await d.discard(); assert.equal(d.isDirty(), false); assert.equal(d.ops().length, 0);
  await d.push('again', fix);
  const r = await d.save();
  assert.equal(r.ok, true);
  assert.deepEqual(sent.filter((s) => s[0] === 'save'), [['save', 2, '"r1"']]);   // one atomic request, with the ETag the draft was made against
});
