// The signed-in user's saved view of a franchise (Phase 9.2): which viewing order and which presentation mode. Kept on the server (per user, per franchise), so it follows
// the user across sessions and devices. Saved only when the user chooses something; what the page picks by itself (a default, a fallback) is never written.
// Writes of one franchise go out one at a time and a change made while one is on its way is merged into the next, so an older choice can never land after a newer one;
// each carries a sequence number, so even a late request is ignored by the server. Tested on its own (tests/web/prefs.test.mjs).

export function createPrefs(request, clock = () => Date.now()) {
  const state = new Map(); // franchise -> { flying: Promise|null, pending: {viewId?, mode?}|null, last: number }
  const of = (id) => { let s = state.get(id); if (!s) { s = { flying: null, pending: null, last: 0 }; state.set(id, s); } return s; };
  const path = (id) => `FranchiseOrganizer/Preferences/${id}`;
  const stamp = (s) => { s.last = Math.max(s.last + 1, clock()); return s.last; };

  const flush = (id, s) => {
    if (s.flying || !s.pending) { return s.flying; }
    const change = s.pending; s.pending = null;
    s.flying = (async () => {
      try { return await request('PUT', path(id), { ViewId: change.viewId ?? null, Mode: change.mode ?? null, Seq: stamp(s) }); }
      catch { return null; }   // a failed save is not an error for viewing: the choice just is not remembered
      finally { s.flying = null; if (s.pending) { flush(id, s); } }
    })();
    return s.flying;
  };

  return {
    // { viewId, mode, stale } or null (nothing saved, or the server could not be asked).
    async load(id) {
      try {
        const p = await request('GET', path(id));
        if (!p || (!p.ViewId && !p.Mode && !p.Stale)) { return null; }
        return { viewId: p.ViewId || null, mode: p.Mode || null, stale: !!p.Stale };
      } catch { return null; }
    },
    // Remembers a choice. Either field may be given; the other keeps its saved value.
    save(id, change) {
      const s = of(id);
      s.pending = { ...(s.pending || {}), ...Object.fromEntries(Object.entries(change).filter(([, v]) => v)) };
      const done = (s.flying || Promise.resolve()).then(() => flush(id, s));
      return done;
    },
    // "Reset saved view": forgets both. Anything still waiting to be written is dropped first.
    async reset(id) {
      const s = of(id); s.pending = null;
      await s.flying;
      try { await request('DELETE', path(id)); return true; } catch { return false; }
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
