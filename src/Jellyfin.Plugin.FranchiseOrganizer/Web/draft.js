// The draft of a franchise's viewing orders (Phase 9.2). A draft is an ordered list of operations (steps, each one undo/redo unit) over the franchise as the
// server stored it. Nothing about ordering or validity is decided here: every change is checked, applied and rendered by the server's own engine through the
// draft Preview endpoint, and Save sends the same operations in one atomic request. This module holds no DOM and is tested on its own (tests/web/draft.test.mjs).

// IDs are written the way the server writes them (32 hex digits, no dashes), so an ID chosen here is the same string when the server sends it back.
export const uuid = () => (globalThis.crypto?.randomUUID ? globalThis.crypto.randomUUID()
  : 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => { const r = (Math.random() * 16) | 0; return (c === 'x' ? r : (r & 3) | 8).toString(16); })).replace(/-/g, '');

// ---- reading the document model (the shape the Admin API returns)
export const flatten = (view) => (view?.Nodes || []).flatMap((n) => (n.type === 'group' ? [n, ...n.Children] : [n]));
export const findNode = (view, id) => flatten(view).find((n) => n.Id === id) || null;
export const parentOf = (view, id) => (view?.Nodes || []).find((n) => n.type === 'group' && n.Children.some((c) => c.Id === id)) || null;
export const indexOf = (view, id) => { const p = parentOf(view, id); return (p ? p.Children : view.Nodes).findIndex((n) => n.Id === id); };
export const sectionOverride = (view, nodeId, season = null) => view.SectionOverrides.find((o) => o.Key.NodeId === nodeId && (o.Key.SeasonNumber ?? null) === season) || null;
export const entryOverrides = (view, nodeId) => view.EntryOverrides.filter((o) => o.Key.NodeId === nodeId);
export const sourceOf = (franchise, sourceId) => franchise.Sources.find((s) => s.SourceId === sourceId) || null;
export const sourceItemOf = (franchise, node) => sourceOf(franchise, node.SourceId)?.ItemId || null;

// "Hide" and friends replace a whole section override, so the other fields travel with it.
export const overrideOp = (view, nodeId, season, change) => {
  const o = sectionOverride(view, nodeId, season);
  return { Op: 'setOverride', ViewId: view.Id, NodeId: nodeId, SeasonNumber: season, DisplayName: o?.DisplayName ?? null, DisplayNumber: o?.DisplayNumber ?? null, Position: o?.Position ?? null, Hidden: !!o?.Hidden, ...change };
};

// The operations that move several entries together, keeping their relative order, to a place (a parent and an index counted without them).
export function moveOps(view, ids, parentId, index) {
  const order = flatten(view).filter((n) => ids.includes(n.Id)).map((n) => n.Id); // document order
  return order.map((id, i) => ({ Op: 'moveNode', ViewId: view.Id, NodeId: id, ParentGroupId: parentId ?? null, Index: index === null || index === undefined ? null : index + i }));
}

export function createDraft(api, initial, hooks = {}) {
  let base = initial;
  let steps = [];
  let cursor = 0;
  let result = null;            // the last structure preview: { Draft, Problems, Failures, Valid, ETag, Stale }
  let seq = 0;                  // answers older than the newest request are dropped
  let tseq = 0;
  let queue = Promise.resolve(); // pushes are validated one after the other, so two quick drops compose in order
  const changed = () => hooks.onChange?.();
  const ops = () => steps.slice(0, cursor).flatMap((s) => s.ops);
  const body = (extra) => ({ Operations: ops(), BaseETag: base.ETag, SkipInvalid: false, IncludeTimeline: false, ...extra });

  const refresh = async (extra) => {
    const mine = ++seq;
    let r;
    try { r = await api.preview(body(extra)); } catch (e) { if (mine === seq) { hooks.onError?.(e); } return null; }
    if (mine !== seq) { return null; }
    result = r;
    changed();
    return r;
  };

  const self = {
    get base() { return base; },
    get result() { return result; },
    get steps() { return steps.slice(0, cursor); },
    get doc() { return result?.Draft || base; },
    ops,
    isDirty: () => cursor > 0,
    canUndo: () => cursor > 0,
    canRedo: () => cursor < steps.length,
    undoLabel: () => (cursor > 0 ? steps[cursor - 1].label : ''),
    redoLabel: () => (cursor < steps.length ? steps[cursor].label : ''),
    // A step is accepted only if the server can apply it on top of everything before it; otherwise nothing changes and the reason is returned.
    push(label, newOps) {
      const run = async () => {
        const before = ops().length;
        const trial = [...steps.slice(0, cursor), { label, ops: newOps }];
        const mine = ++seq;
        let r;
        try { r = await api.preview({ ...body(), Operations: trial.flatMap((s) => s.ops) }); } catch (e) { hooks.onError?.(e); return { ok: false, message: 'The change could not be checked. Try again.' }; }
        const bad = r.Failures.find((f) => f.Index >= before) || r.Failures[0];
        if (bad || r.Problems.some((p) => p.Code === 'DocumentInvalid')) {
          return { ok: false, message: bad ? bad.Message : r.Problems.find((p) => p.Code === 'DocumentInvalid').Message };
        }
        steps = trial; cursor = trial.length;
        if (mine === seq) { result = r; changed(); } else { await refresh(); }
        return { ok: true };
      };
      const next = queue.then(run, run);
      queue = next.catch(() => {});
      return next;
    },
    async undo() { if (cursor > 0) { cursor--; changed(); await refresh(); } },
    async redo() { if (cursor < steps.length) { cursor++; changed(); await refresh(); } },
    async discard() { steps = []; cursor = 0; result = null; changed(); await refresh(); },
    refresh: () => refresh(),
    // A page of the timeline of the draft, by the server's own engine. Only the newest request's answer is returned.
    async timeline({ viewId, order, startIndex = 0, limit = 50 }) {
      const mine = ++tseq;
      const r = await api.preview(body({ ViewId: viewId, Order: order || null, StartIndex: startIndex, Limit: limit, IncludeTimeline: true }));
      return mine === tseq ? r : null;
    },
    // Writes every step in one request. The result says whether it was saved, or why not (412: someone saved first, the draft is kept).
    async save() {
      if (!cursor) { return { ok: true, empty: true }; }
      try {
        const saved = await api.save({ Operations: ops(), BaseETag: base.ETag }, base.ETag);
        base = saved.Franchise; steps = []; cursor = 0; result = null; changed();
        return { ok: true, saved };
      } catch (e) {
        if (e?.status === 412) { return { ok: false, conflict: true }; }
        return { ok: false, error: e };
      }
    },
    // After a conflict: the franchise as it is stored now, with my steps replayed on top. Steps that no longer apply are reported, never dropped silently.
    async rebase(latest) {
      base = latest;
      const r = await refresh({ SkipInvalid: true });
      return r ? { failures: r.Failures, steps: failedSteps(r.Failures) } : { failures: [], steps: [] };
    },
    // Removes the steps that cannot be applied any more (after the administrator has seen them listed).
    async dropFailed() {
      const bad = failedSteps(result?.Failures || []);
      steps = steps.filter((_, i) => !bad.some((b) => b.index === i)); cursor = Math.min(cursor, steps.length);
      changed();
      await refresh();
    }
  };

  function failedSteps(failures) {
    const out = [];
    let at = 0;
    steps.slice(0, cursor).forEach((s, index) => {
      const range = [at, at + s.ops.length - 1];
      at += s.ops.length;
      const hit = failures.filter((f) => f.Index >= range[0] && f.Index <= range[1]);
      if (hit.length) { out.push({ index, label: s.label, message: hit[0].Message }); }
    });
    return out;
  }
  return self;
}
