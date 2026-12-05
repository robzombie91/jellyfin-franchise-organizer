// The signed-in user's saved view of a franchise (Phase 9.2): which viewing order and which presentation mode. Kept on the server (per user, per franchise), so it follows
// the user across sessions and devices. Saved only when the user chooses something; what the page picks by itself (a default, a fallback) is never written.
//
// Concurrency is the server's. Every saved choice carries a revision counted by the server; a write or a reset names the revision it is based on (ifRev) and is refused with
// 409 and the current state when that is not the current one. No clock is compared, so tabs and devices with different clocks behave the same. Within a page, writes of one
// franchise go out one at a time and a change made while one is on its way is merged into the next. After a 409 the client adopts the server's state, drops what it still
// had waiting and does NOT retry: the choice that was accepted first stays, and the user can choose again (that write then carries the current revision).
// Tested on its own (tests/web/prefs.test.mjs).

export function createPrefs(request, hooks = {}) {
  const state = new Map(); // franchise -> { flying: Promise|null, pending: {viewId?, mode?}|null, rev: number|null }
  const of = (id) => { let s = state.get(id); if (!s) { s = { flying: null, pending: null, rev: null }; state.set(id, s); } return s; };
  const path = (id) => `FranchiseOrganizer/Preferences/${id}`;
  const shape = (p) => (p ? { viewId: p.ViewId || null, mode: p.Mode || null, stale: !!p.Stale, rev: p.Rev || 0 } : null);
  const adopt = (s, p) => { if (p && typeof p.Rev === 'number') { s.rev = p.Rev; } };
  // The server's current state after a refusal (it is in the 409 body; if that could not be read, ask).
  const authoritative = async (id, e) => e?.state ?? await request('GET', path(id)).catch(() => null);

  const flush = (id, s) => {
    if (s.flying || !s.pending) { return s.flying; }
    const change = s.pending; s.pending = null;
    s.flying = (async () => {
      try {
        const r = await request('PUT', path(id), { ViewId: change.viewId ?? null, Mode: change.mode ?? null, IfRev: s.rev ?? 0 });
        adopt(s, r);
        return r;
      } catch (e) {
        if (e?.status === 409) {
          const current = await authoritative(id, e);
          adopt(s, current);
          s.pending = null;   // what was still waiting was chosen against a revision that is gone: it is not applied on top of someone else's newer choice
          hooks.onConflict?.(id, shape(current));
        }
        return null;          // any other failure: the choice is just not remembered
      } finally { s.flying = null; if (s.pending) { flush(id, s); } }
    })();
    return s.flying;
  };

  return {
    // { viewId, mode, stale, rev } or null (nothing saved, or the server could not be asked). The revision is remembered for the writes that follow.
    async load(id) {
      const s = of(id);
      try {
        const p = await request('GET', path(id));
        if (!s.flying) { adopt(s, p); }
        if (!p || (!p.ViewId && !p.Mode && !p.Stale)) { return null; }
        return shape(p);
      } catch { return null; }
    },
    revision: (id) => of(id).rev,
    // Remembers a choice. Either field may be given; the other keeps its saved value.
    save(id, change) {
      const s = of(id);
      s.pending = { ...(s.pending || {}), ...Object.fromEntries(Object.entries(change).filter(([, v]) => v)) };
      return (s.flying || Promise.resolve()).then(() => flush(id, s));
    },
    // "Reset saved view": forgets both. Anything still waiting to be written is dropped first. { ok, conflict, state }: after a conflict nothing was reset and state is what is saved now.
    async reset(id) {
      const s = of(id); s.pending = null;
      await s.flying;
      try {
        const r = await request('DELETE', `${path(id)}?ifRev=${s.rev ?? 0}`);
        adopt(s, r);
        return { ok: true };
      } catch (e) {
        if (e?.status === 409) {
          const current = await authoritative(id, e);
          adopt(s, current);   // the caller of reset says what happened (it has the user's attention); onConflict is for writes
          return { ok: false, conflict: true, state: shape(current) };
        }
        return { ok: false };
      }
    },
    idle: (id) => of(id).flying ?? Promise.resolve()
  };
}

// What to show: the URL's explicit choice, else the saved one when it is still valid, else the franchise's default (its first order) and the safe default mode.
export function effective({ views, params, saved, modes, fallbackMode = 'flat' }) {
  const wantedView = params.get('view');
  const wantedMode = params.get('mode');
  const viewOk = (id) => id && views.find((v) => v.Id === id);
  const view = viewOk(wantedView) || (wantedView ? null : viewOk(saved?.viewId)) || viewOk(wantedView) || views[0];
  const mode = modes.includes(wantedMode) ? wantedMode : (!wantedMode && modes.includes(saved?.mode) ? saved.mode : fallbackMode);
  return { view: view || views[0], mode, fromSaved: { view: !wantedView && !!viewOk(saved?.viewId), mode: !wantedMode && modes.includes(saved?.mode) } };
}
