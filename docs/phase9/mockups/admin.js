const $app = document.getElementById('app'), $live = document.getElementById('live'), $modals = document.getElementById('modals');
const announce = (t) => { $live.textContent = ''; setTimeout(() => { $live.textContent = t; }, 30); };
const demo = { conflict: false, failAdd: false, large: false };
const q = params();
let sel = q.get('f') || 'orion', tab = q.get('tab') || 'overview', search = '', navOpen = false, banner = null;
// ---- per-franchise draft (local, unsaved) with undo/redo
const store = {};
function seedTree(f) {
  if (f.id === 'orion') return [{ id: 'n1', kind: 'series', name: 'Orion Show', ref: 'orion-show' }, { id: 'n2', kind: 'series', name: 'Vega Show', ref: 'vega-show' },
    { id: 'g1', kind: 'group', name: 'Films', gkind: 'Category', children: [{ id: 'i1', kind: 'item', name: 'Orion Show: The Film', ref: 'orion-show-the-film', anchor: { series: 'orion-show', season: 2, ep: 5, place: 'after' } }, { id: 'i2', kind: 'item', name: 'Vega Origins', ref: 'vega-origins' }] }];
  return f.sources.map((s, i) => { const c = byId(s); return c.type === 'Series' ? { id: 'n' + i, kind: 'series', name: c.name, ref: c.id } : { id: 'i' + i, kind: 'item', name: c.name, ref: c.id }; });
}
function draftOf(id) {
  if (store[id]) return store[id];
  const f = franchises.find((x) => x.id === id);
  const d = { sources: [...f.sources], tree: seedTree(f), description: `${f.name}: a unified franchise built from existing media.`, hide: f.hide, show: true, libs: [...f.libs], sortName: '', poster: 'auto', backdrop: 'auto', overrides: {}, orderMode: 'manual', layout: 'Grouped', view: f.views[0] };
  store[id] = { d, base: JSON.stringify(d), hist: [JSON.stringify(d)], at: 0 }; return store[id];
}
const S = () => draftOf(sel);
const dirty = () => JSON.stringify(S().d) !== S().base;
function commit(msg) { const s = S(); s.hist = s.hist.slice(0, s.at + 1); s.hist.push(JSON.stringify(s.d)); s.at++; if (msg) announce(msg); render(); }
function undo(redo) { const s = S(), n = s.at + (redo ? 1 : -1); if (n < 0 || n >= s.hist.length) return; s.at = n; s.d = JSON.parse(s.hist[n]); announce(redo ? 'Redone' : 'Undone'); render(); }
// ---- helpers on the tree
const all = (tree) => tree.flatMap((n) => (n.kind === 'group' ? [n, ...n.children] : [n]));
function removeNode(tree, id) { for (let i = 0; i < tree.length; i++) { if (tree[i].id === id) return tree.splice(i, 1)[0]; if (tree[i].kind === 'group') { const k = tree[i].children.findIndex((c) => c.id === id); if (k >= 0) return tree[i].children.splice(k, 1)[0]; } } }
function moveNode(id, parent, index) {
  const { d } = S(); const node = all(d.tree).find((n) => n.id === id);
  if (parent && node.kind !== 'item') { announce('Only items can be placed in a group.'); return false; }
  if (node.kind === 'group' && parent) return false;
  removeNode(d.tree, id); const list = parent ? d.tree.find((n) => n.id === parent).children : d.tree; list.splice(Math.max(0, Math.min(index, list.length)), 0, node);
  commit(`Moved ${node.name} to position ${index + 1}${parent ? ' in ' + d.tree.find((n) => n.id === parent).name : ''}`); return true;
}
const posOf = (id) => { const { d } = S(); for (const [i, n] of d.tree.entries()) { if (n.id === id) return { parent: null, index: i, len: d.tree.length }; if (n.kind === 'group') { const k = n.children.findIndex((c) => c.id === id); if (k >= 0) return { parent: n.id, index: k, len: n.children.length }; } } };
// ---- confirm dialog (replaces window.confirm)
function confirmDialog({ title, text, ok = 'OK', danger, typed }) {
  return new Promise((res) => {
    const inp = typed ? el('input', { type: 'text', 'aria-label': `Type ${typed} to confirm`, placeholder: typed }) : null;
    const okb = el('button', { class: 'btn ' + (danger ? 'danger' : 'primary'), disabled: !!typed, onclick: () => done(true) }, ok);
    if (inp) inp.addEventListener('input', () => { okb.disabled = inp.value !== typed; });
    const bg = el('div', { class: 'modal-bg open', role: 'dialog', 'aria-modal': 'true', 'aria-label': title }, el('div', { class: 'modal', style: 'max-width:520px' },
      el('header', {}, el('h2', {}, title)), el('div', { class: 'body' }, el('p', {}, text), inp || ''), el('footer', {}, okb, el('button', { class: 'btn', onclick: () => done(false) }, 'Cancel'))));
    const done = (v) => { bg.remove(); res(v); }; $modals.append(bg); (inp || okb).focus();
  });
}
// ---- render
function render() {
  const f = franchises.find((x) => x.id === sel), s = S(), isDirty = dirty(); document.title = `${f.name} · Franchise Organizer (mockup)`;
  history.replaceState(null, '', `#f=${sel}&tab=${tab}${q.get('theme') ? '&theme=' + q.get('theme') : ''}`);
  const scroll = document.querySelector('.panel')?.scrollTop || 0;
  const counts = (fr) => { const srcs = fr.sources.map(byId); const eps = srcs.filter((c) => c.type === 'Series').reduce((a, c) => a + c.eps, 0); return { n: srcs.length, movies: srcs.filter((c) => c.type !== 'Series').length, eps }; };
  const list = el('ul', { class: 'fr-list', role: 'listbox', 'aria-label': 'Franchises' }, franchises.filter((x) => x.name.toLowerCase().includes(search.toLowerCase())).sort((a, b) => a.name.localeCompare(b.name)).map((x) => {
    const c = counts(x); return el('li', { class: 'fr', role: 'option', tabindex: 0, 'aria-selected': String(x.id === sel), onclick: () => choose(x.id), onkeydown: (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); choose(x.id); } } },
      el('div', { class: 'th' }, img(x.id, x.name[0], 44, 62)), el('div', {}, el('div', { class: 'nm' }, x.name), el('small', { class: 'muted' }, `${c.n} sources · ${c.movies} film${c.movies === 1 ? '' : 's'} · ${c.eps} eps`)),
      el('span', { class: 'dot ' + (x.status === 'ok' ? '' : x.status), title: { ok: 'In sync', warn: 'Needs attention', bad: 'Source missing' }[x.status], role: 'img', 'aria-label': { ok: 'In sync', warn: 'Needs attention', bad: 'Source missing' }[x.status] }));
  }));
  const nav = el('nav', { class: 'nav' + (navOpen ? ' open' : ''), 'aria-label': 'Franchises' }, el('div', { class: 'top' }, el('input', { type: 'search', placeholder: 'Search franchises', 'aria-label': 'Search franchises', value: search, oninput: (e) => { search = e.target.value; const pos = e.target.selectionStart; render(); const i = document.querySelector('.nav input'); i.focus(); i.setSelectionRange(pos, pos); } }),
    el('button', { class: 'btn primary', onclick: () => openPicker(true) }, '+ New franchise'), el('small', { class: 'muted' }, `${franchises.length} franchises · A–Z`)), list);
  const tabs = [['overview', 'Overview'], ['members', 'Members'], ['orders', 'Viewing orders'], ['appearance', 'Appearance'], ['advanced', 'Advanced']];
  const body = { overview, members, orders, appearance, advanced }[tab](f, s);
  const bar = el('div', { class: 'savebar', hidden: !isDirty, role: 'region', 'aria-label': 'Unsaved changes' }, el('span', { class: 'chip warn' }, '● Unsaved changes'),
    el('button', { class: 'btn', disabled: s.at === 0, onclick: () => undo(false) }, '↶ Undo'), el('button', { class: 'btn', disabled: s.at >= s.hist.length - 1, onclick: () => undo(true) }, '↷ Redo'),
    el('span', { style: 'flex:1' }), el('button', { class: 'btn', onclick: cancel }, 'Cancel'), el('button', { class: 'btn primary', onclick: save }, 'Save changes'));
  const demoBar = el('div', { class: 'row muted', style: 'padding:0 1.2em' }, el('small', {}, 'Demo controls:'), el('label', {}, el('input', { type: 'checkbox', checked: demo.conflict, onchange: (e) => { demo.conflict = e.target.checked; } }), ' next Save hits a stale ETag (412)'),
    el('label', {}, el('input', { type: 'checkbox', checked: demo.failAdd, onchange: (e) => { demo.failAdd = e.target.checked; } }), ' next picker Add fails'));
  const bn = banner && el('div', { class: 'banner ' + banner.kind, role: banner.kind === 'conflict' ? 'alert' : 'status' }, banner.text, ' ', ...(banner.actions || []));
  $app.replaceChildren(el('div', { class: 'mobsel' }, el('button', { class: 'btn', 'aria-expanded': String(navOpen), onclick: () => { navOpen = !navOpen; render(); } }, `☰ ${f.name}`), el('span', { class: 'dot ' + (f.status === 'ok' ? '' : f.status) })),
    el('div', { class: 'shell' }, nav, el('main', { class: 'work' }, el('header', {}, el('h1', {}, f.name, isDirty ? el('span', { class: 'chip warn', style: 'margin-left:.5em;font-size:12px' }, 'unsaved') : ''),
      el('span', { class: 'chip ' + (f.status === 'ok' ? 'ok' : f.status === 'warn' ? 'warn' : 'bad') }, { ok: 'In sync', warn: 'Needs attention', bad: 'Source missing' }[f.status]),
      el('a', { class: 'btn', href: 'franchise.html' + (f.movieOnly ? '#demo=movies' : '') }, 'Open franchise'), el('button', { class: 'btn', disabled: true, title: 'Opens the native Jellyfin collection' }, 'Open native collection')),
      el('div', { class: 'tabs', role: 'tablist' }, tabs.map(([k, t]) => el('button', { class: 'tab', role: 'tab', id: 'tab-' + k, 'aria-selected': String(k === tab), onclick: () => { tab = k; render(); }, onkeydown: (e) => { const i = tabs.findIndex((x) => x[0] === tab); if (e.key === 'ArrowRight') { tab = tabs[(i + 1) % tabs.length][0]; render(); document.getElementById('tab-' + tab).focus(); } if (e.key === 'ArrowLeft') { tab = tabs[(i + tabs.length - 1) % tabs.length][0]; render(); document.getElementById('tab-' + tab).focus(); } } }, t))),
      demoBar, el('div', { class: 'panel', role: 'tabpanel', 'aria-labelledby': 'tab-' + tab }, bn || '', body), bar)));
  const p = document.querySelector('.panel'); if (p) p.scrollTop = scroll;
}
async function choose(id) { if (id === sel) { navOpen = false; render(); return; } if (dirty() && !(await confirmDialog({ title: 'Discard unsaved changes?', text: `You have unsaved changes in "${franchises.find((x) => x.id === sel).name}". Leave without saving?`, ok: 'Discard and switch', danger: true }))) return; if (dirty()) { const s = S(); s.d = JSON.parse(s.base); s.hist = [s.base]; s.at = 0; } sel = id; navOpen = false; banner = null; render(); }
function cancel() { const s = S(); s.d = JSON.parse(s.base); s.hist = [s.base]; s.at = 0; banner = null; announce('Changes discarded'); render(); }
function save() {
  const s = S();
  if (demo.conflict) { demo.conflict = false; banner = { kind: 'conflict', text: 'Stale configuration: this franchise was changed elsewhere since you opened it (ETag mismatch). Your draft is kept.', actions: [el('button', { class: 'btn sm', onclick: () => { banner = { kind: 'recon', text: 'Reloaded the latest configuration; your draft was re-applied on top. Review, then Save again.' }; render(); } }, 'Reload and re-apply my draft'), el('button', { class: 'btn sm', onclick: () => { cancel(); } }, 'Discard my draft')] }; announce('Save failed: the franchise changed elsewhere'); render(); return; }
  s.base = JSON.stringify(s.d); s.hist = [s.base]; s.at = 0; banner = { kind: 'saved', text: 'Saved. ', actions: [el('span', { class: 'chip warn' }, 'Changes need reconciliation'), ' ', el('button', { class: 'btn sm', onclick: () => { banner = { kind: 'saved', text: 'Reconciled: in sync, 0 writes.' }; render(); } }, 'Reconcile now')] }; announce('Saved'); render();
}
// ---- tabs
function overview(f, s) {
  const srcs = s.d.sources.map(byId); const eps = srcs.filter((c) => c.type === 'Series').reduce((a, c) => a + c.eps, 0);
  return el('div', {}, el('div', { class: 'card overview' }, el('div', { class: 'poster' }, img(f.id, f.name[0], 180, 270, `${f.name} artwork`)), el('div', {},
    el('p', {}, s.d.description), el('div', { class: 'stats' }, [[srcs.length, 'sources'], [srcs.filter((c) => c.type !== 'Series').length, 'films'], [eps, 'episodes'], [f.views.length, 'viewing orders']].map(([n, t]) => el('div', {}, el('b', {}, n), t))))),
    el('div', { class: 'grid' }, el('div', { class: 'card' }, el('h3', {}, 'Where it appears'), el('p', {}, 'Card shown in: ', s.d.libs.length ? s.d.libs.map((l) => el('span', { class: 'chip' }, l)) : el('span', { class: 'chip' }, 'automatic (every library holding a member)')), el('p', {}, 'Original entries: ', el('span', { class: 'chip ' + (s.d.hide ? 'ok' : '') }, s.d.hide ? 'hidden in listings' : 'visible'))),
      el('div', { class: 'card' }, el('h3', {}, 'Reconciliation'), el('p', {}, el('span', { class: 'chip ' + (f.status === 'ok' ? 'ok' : f.status === 'warn' ? 'warn' : 'bad') }, f.status === 'ok' ? 'In sync' : f.note || 'Needs attention'), ' last run 2 minutes ago · 0 writes'), el('p', { class: 'muted' }, 'Collection members: ' + srcs.length))));
}
function members(f, s) {
  const srcs = s.d.sources.map(byId);
  return el('div', {}, el('div', { class: 'banner recon' }, el('b', {}, 'Membership'), ' is what belongs to the franchise. A ', el('b', {}, 'viewing order'), ' decides which of these entries it shows, and where (see the Viewing orders tab).'),
    el('div', { class: 'row' }, el('button', { class: 'btn primary', onclick: () => openPicker(false) }, '+ Add members'), el('span', { class: 'muted' }, `${srcs.length} members`)),
    el('div', { class: 'grid' }, srcs.map((c) => el('div', { class: 'mem' }, el('div', { class: 'th' }, img(c.id, c.name[0], 56, 80)), el('div', {}, el('b', {}, c.name), el('small', {}, `${c.type} · ${c.year} · ${c.lib}`), el('small', {}, c.type === 'Series' ? `${c.seasons} seasons · ${c.eps} episodes (all included)` : 'Standalone entry'), el('span', { class: 'chip ok' }, 'visible')),
      el('div', { class: 'acts' }, el('button', { class: 'btn sm', 'aria-label': `Remove ${c.name}`, onclick: () => { s.d.sources = s.d.sources.filter((x) => x !== c.id); commit(`Removed ${c.name}`); } }, 'Remove'))))));
}
function orders(f, s) {
  const { d } = s; const tree = d.tree;
  const nodeRow = (n, parentId) => {
    const p = posOf(n.id) || { index: 0, len: 1 }; const a = n.anchor;
    const li = el('li', {}, el('div', { class: 'node ' + (n.kind === 'group' ? 'group' : ''), tabindex: 0, 'data-id': n.id, draggable: 'true', role: 'group', 'aria-label': `${n.name}, position ${p.index + 1} of ${p.len}`,
      onkeydown: (e) => { if (e.altKey && e.key === 'ArrowUp') { e.preventDefault(); moveNode(n.id, p.parent, p.index - 1); refocus(n.id); } if (e.altKey && e.key === 'ArrowDown') { e.preventDefault(); moveNode(n.id, p.parent, p.index + 1); refocus(n.id); } },
      ondragstart: (e) => { e.dataTransfer.setData('text/plain', n.id); e.currentTarget.classList.add('dragging'); }, ondragend: (e) => { e.currentTarget.classList.remove('dragging'); clearDrops(); },
      ondragover: (e) => { e.preventDefault(); clearDrops(); const r = e.currentTarget.getBoundingClientRect(), y = (e.clientY - r.top) / r.height; e.currentTarget.classList.add(n.kind === 'group' && y > .3 && y < .7 ? 'drop-into' : y < .5 ? 'drop-before' : 'drop-after'); },
      ondrop: (e) => { e.preventDefault(); const id = e.dataTransfer.getData('text/plain'); const c = e.currentTarget.classList; const into = c.contains('drop-into'), before = c.contains('drop-before'); clearDrops(); if (id === n.id) return; if (into) moveNode(id, n.id, 9999); else { const t = posOf(n.id); moveNode(id, t.parent, t.index + (before ? 0 : 1)); } } },
      el('span', { class: 'grip', 'aria-hidden': 'true', title: 'Drag to reorder' }, '⋮⋮'),
      el('div', {}, el('b', {}, n.name), ' ', el('span', { class: 'chip' }, n.kind === 'group' ? n.gkind : n.kind), a ? el('div', { class: 'why' }, `Anchored ${a.place} ${byId(a.series).name} S${a.season}E${a.ep}`) : ''),
      el('div', { class: 'acts' },
        el('button', { class: 'btn sm', 'aria-label': `Move ${n.name} up`, disabled: p.index === 0, onclick: () => { moveNode(n.id, p.parent, p.index - 1); refocus(n.id); } }, '▲'), el('button', { class: 'btn sm', 'aria-label': `Move ${n.name} down`, disabled: p.index >= p.len - 1, onclick: () => { moveNode(n.id, p.parent, p.index + 1); refocus(n.id); } }, '▼'),
        el('select', { class: 'btn sm', 'aria-label': `Move ${n.name} to position`, onchange: (e) => { if (e.target.value) moveNode(n.id, p.parent, +e.target.value - 1); } }, el('option', { value: '' }, 'Move to…'), ...Array.from({ length: p.len }, (_, i) => el('option', { value: i + 1 }, `Position ${i + 1}`))),
        n.kind === 'item' ? el('button', { class: 'btn sm', onclick: () => openAnchor(n.id) }, a ? 'Anchor…' : 'Anchor…') : '')));
    if (n.kind === 'group') li.append(el('ul', { class: 'kids' }, n.children.map((c) => nodeRow(c, n.id))));
    return li;
  };
  const refocus = (id) => setTimeout(() => document.querySelector(`.node[data-id="${id}"]`)?.focus(), 30);
  const clearDrops = () => document.querySelectorAll('.drop-before,.drop-after,.drop-into').forEach((x) => x.classList.remove('drop-before', 'drop-after', 'drop-into'));
  const anchorPanel = el('div', { id: 'anchorPanel' });
  return el('div', {}, el('div', { class: 'row' },
    el('label', {}, 'Viewing order ', el('select', { onchange: (e) => { d.view = e.target.value; commit(); } }, f.views.map((v) => el('option', { selected: v === d.view }, v)))), el('button', { class: 'btn sm' }, 'Rename'), el('button', { class: 'btn sm' }, 'Copy'), el('button', { class: 'btn sm' }, 'Set as default'), el('button', { class: 'btn sm danger' }, 'Delete'),
    el('span', { style: 'flex:1' }), el('label', {}, 'Layout ', el('select', { onchange: (e) => { d.layout = e.target.value; commit(); } }, ['Grouped', 'Flat'].map((v) => el('option', { selected: v === d.layout }, v)))), el('label', {}, 'Order ', el('select', { onchange: (e) => { d.orderMode = e.target.value; commit(); } }, [['manual', 'Manual'], ['chrono', 'Chronological']].map(([k, v]) => el('option', { value: k, selected: k === d.orderMode }, v))))),
    el('div', { class: 'split' }, el('div', {}, el('h3', {}, 'Entries ', el('small', { class: 'muted' }, '(drag ⋮⋮, or Alt+↑/↓ on a focused row, or the buttons and “Move to…”)')), el('ul', { class: 'tree' }, tree.map((n) => nodeRow(n))), el('div', { class: 'row' }, el('button', { class: 'btn sm', onclick: () => { d.tree.push({ id: 'g' + Date.now(), kind: 'group', name: 'New group', gkind: 'Arc', children: [] }); commit('Group added'); } }, '+ Group'), el('button', { class: 'btn sm', onclick: () => openPicker(false) }, '+ Add entry')), anchorPanel),
      el('div', {}, el('h3', {}, 'Preview ', el('small', { class: 'muted' }, 'of the order above, including unsaved changes')), el('label', { class: 'row' }, el('input', { type: 'checkbox', checked: demo.large, onchange: (e) => { demo.large = e.target.checked; render(); } }), ' simulate a large franchise (1,297 entries)'), preview(d))));
}
function openAnchor(id) {
  const { d } = S(); const n = all(d.tree).find((x) => x.id === id); const a = { series: 'orion-show', season: 1, ep: 1, place: 'after', ...(n.anchor || {}) }; let filter = '';
  const panel = document.getElementById('anchorPanel'); const series = catalog.filter((c) => c.type === 'Series');
  const draw = () => { const sc = byId(a.series); const per = Math.ceil(sc.eps / sc.seasons); const eps = Array.from({ length: per }, (_, i) => i + 1).filter((e) => !filter || String(e).includes(filter) || `episode ${e}`.includes(filter.toLowerCase()));
    panel.replaceChildren(el('div', { class: 'card', role: 'dialog', 'aria-label': 'Choose the anchor episode' }, el('h3', {}, `Anchor “${n.name}”`), el('p', { class: 'muted' }, 'Pick a series, a season and an episode; the entry is placed before or after it. No numbers to type.'),
      el('div', { class: 'row' }, el('label', {}, 'Series ', el('select', { onchange: (e) => { a.series = e.target.value; a.season = 1; a.ep = 1; draw(); } }, series.map((c) => el('option', { value: c.id, selected: c.id === a.series }, c.name)))),
        el('label', {}, 'Season ', el('select', { onchange: (e) => { a.season = +e.target.value; draw(); } }, Array.from({ length: sc.seasons }, (_, i) => el('option', { value: i + 1, selected: i + 1 === a.season }, `Season ${i + 1}`)))), el('input', { type: 'search', placeholder: 'Find episode', 'aria-label': 'Find episode', value: filter, oninput: (e) => { filter = e.target.value; draw(); const i = panel.querySelector('input[type=search]'); i.focus(); i.setSelectionRange(99, 99); } })),
      el('div', { class: 'row', role: 'listbox', 'aria-label': 'Episodes' }, eps.slice(0, 14).map((e) => el('button', { class: 'btn sm', role: 'option', 'aria-selected': String(e === a.ep), style: e === a.ep ? 'outline:2px solid var(--accent)' : '', onclick: () => { a.ep = e; draw(); } }, `S${a.season}E${e}`))),
      el('div', { class: 'row' }, ['before', 'after'].map((p) => el('label', {}, el('input', { type: 'radio', name: 'pl', checked: a.place === p, onchange: () => { a.place = p; } }), ` ${p} the episode`))),
      el('div', { class: 'row' }, el('button', { class: 'btn primary sm', onclick: () => { n.anchor = { ...a }; panel.replaceChildren(); commit(`Anchored ${n.name} ${a.place} ${sc.name} S${a.season}E${a.ep}`); } }, 'Apply'), n.anchor ? el('button', { class: 'btn sm', onclick: () => { delete n.anchor; panel.replaceChildren(); commit('Anchor removed'); } }, 'Remove anchor') : '', el('button', { class: 'btn sm', onclick: () => panel.replaceChildren() }, 'Close')))); };
  draw(); panel.scrollIntoView({ block: 'nearest' });
}
// preview: a draft order rendered through a virtual list
function buildEntries(d) {
  if (demo.large) return Array.from({ length: 1297 }, (_, i) => ({ n: i + 1, title: `Episode ${i + 1}`, series: ['Orion Show', 'Vega Show', 'Nova Chronicles'][i % 3], se: `S${1 + Math.floor(i / 120)}E${(i % 120) + 1}`, type: 'Episode', date: `${1998 + Math.floor(i / 52)}-${String(1 + (i % 12)).padStart(2, '0')}-${String(1 + (i % 28)).padStart(2, '0')}` }));
  const out = []; const eps = (c) => Array.from({ length: c.eps }, (_, i) => { const per = Math.ceil(c.eps / c.seasons), s = 1 + Math.floor(i / per); return { title: `${c.name} episode ${i + 1}`, series: c.name, se: `S${s}E${(i % per) + 1}`, s, e: (i % per) + 1, type: 'Episode', date: `${c.year + s - 1}-${String(1 + (i % 12)).padStart(2, '0')}-${String(1 + ((i * 3) % 27)).padStart(2, '0')}`, ref: c.id } });
  const items = []; for (const n of d.tree) { if (n.kind === 'series') out.push(...eps(byId(n.ref))); else if (n.kind === 'item') items.push(n); else items.push(...n.children); }
  for (const it of items) { const c = byId(it.ref); const row = { title: it.name, series: c?.lib === 'Movies' ? 'Standalone' : '', se: '', type: c?.type || 'Movie', date: `${c?.year || 2000}-06-01`, anchor: it.anchor };
    if (it.anchor) { const at = out.findIndex((r) => r.ref === it.anchor.series && r.s === it.anchor.season && r.e === it.anchor.ep); if (at >= 0) { out.splice(at + (it.anchor.place === 'after' ? 1 : 0), 0, row); continue; } } out.push(row); }
  if (d.orderMode === 'chrono') out.sort((a, b) => a.date.localeCompare(b.date));
  return out.map((r, i) => ({ ...r, n: i + 1 }));
}
function preview(d) {
  const rows = buildEntries(d), H = 36; const box = el('div', { class: 'vlist', tabindex: 0, role: 'list', 'aria-label': `Preview, ${rows.length} entries` }); const inner = el('div', { style: `height:${rows.length * H}px;position:relative` }); box.append(inner);
  const info = el('div', { class: 'muted', style: 'margin-top:.4em;font-size:13px' });
  const draw = () => { const top = Math.floor(box.scrollTop / H), n = Math.ceil(box.clientHeight / H) + 4, from = Math.max(0, top - 2); inner.replaceChildren(...rows.slice(from, from + n).map((r, i) => el('div', { class: 'vrow', role: 'listitem', style: `top:${(from + i) * H}px` }, el('span', { class: 'muted' }, '#' + r.n), el('span', {}, r.title, r.anchor ? el('span', { class: 'badge', title: 'placed by its anchor' }, 'anchored') : '', r.se ? el('span', { class: 'muted' }, ` · ${r.series} ${r.se}`) : ''), el('span', { class: 'muted' }, r.date)))); info.textContent = `${rows.length.toLocaleString()} entries · ${inner.children.length} rows in the DOM (windowed) · ${d.orderMode === 'chrono' ? 'chronological: date order' : 'manual: your order'}`; };
  box.addEventListener('scroll', draw); setTimeout(draw, 0); return el('div', {}, box, info);
}
function appearance(f, s) {
  const { d } = s; const members = d.sources.map(byId); const names = catalog.map((c) => c.name).sort((a, b) => a.localeCompare(b)); const key = (d.sortName || f.name).replace(/^(the|a|an)\s+/i, '').toLowerCase(); const after = names.filter((n) => n.replace(/^(the|a|an)\s+/i, '').toLowerCase() <= key).pop(), before = names.find((n) => n.replace(/^(the|a|an)\s+/i, '').toLowerCase() > key);
  const picks = (field, type) => el('div', { class: 'row', role: 'radiogroup', 'aria-label': field }, [['auto', 'Automatic (first member)'], ...members.map((c) => [c.id, c.name])].map(([v, t]) => el('label', { style: 'display:grid;gap:.2em;text-align:center;cursor:pointer;width:' + (type === 'poster' ? '80px' : '140px') }, el('div', { style: `border-radius:4px;overflow:hidden;aspect-ratio:${type === 'poster' ? '2/3' : '16/9'};outline:${d[field] === v ? '3px solid var(--accent)' : '1px solid var(--line)'}` }, v === 'auto' ? el('div', { class: 'art muted', style: 'display:grid;place-items:center;font-size:12px' }, 'auto') : img(v + type, c0(v), 120, 180)),
    el('span', { class: 'muted', style: 'font-size:11px' }, t), el('input', { class: 'sr', type: 'radio', name: field, checked: d[field] === v, onchange: () => { d[field] = v; commit(); } }))));
  const c0 = (v) => (byId(v)?.name || '?')[0];
  return el('div', {}, el('div', { class: 'card' }, el('h3', {}, 'Description'), el('div', { class: 'field' }, el('textarea', { rows: 3, 'aria-label': 'Description', oninput: (e) => { d.description = e.target.value; markDirtyOnly(); } }, d.description), el('span', { class: 'hint' }, 'Empty = use the first member’s description.'))),
    el('div', { class: 'card' }, el('h3', {}, 'Artwork (from this franchise’s own members; nothing is uploaded or written to the media)'), el('b', {}, 'Poster'), picks('poster', 'poster'), el('b', {}, 'Backdrop'), picks('backdrop', 'backdrop')),
    el('div', { class: 'card' }, el('h3', {}, 'Library listings'), el('p', { class: 'muted' }, el('b', {}, 'Where the media lives'), ' (its library) is not the same as ', el('b', {}, 'where the franchise card is shown'), '. The card can appear in a library that holds none of the media, for example Movies for a mixed franchise.'),
      el('label', { class: 'row' }, el('input', { type: 'checkbox', checked: d.show, onchange: (e) => { d.show = e.target.checked; commit(); } }), ' Show the franchise card in library listings'),
      el('label', { class: 'row' }, el('input', { type: 'checkbox', checked: d.hide, onchange: (e) => { d.hide = e.target.checked; commit(); } }), ' Hide the original entries (presentation only; shown again if the franchise page cannot be reached)'),
      el('div', { class: 'field' }, el('label', {}, 'Display libraries'), el('div', { class: 'row' }, el('label', {}, el('input', { type: 'radio', name: 'dl', checked: !d.libs.length, onchange: () => { d.libs = []; commit(); } }), ' Automatic (every library holding a member)'), ...['Movies', 'Shows', 'Anime'].map((l) => el('label', {}, el('input', { type: 'checkbox', checked: d.libs.includes(l), onchange: (e) => { d.libs = e.target.checked ? [...d.libs, l] : d.libs.filter((x) => x !== l); commit(); } }), ' ' + l)))),
      el('div', { class: 'field' }, el('label', { for: 'sn' }, 'Sort name'), el('input', { id: 'sn', type: 'text', placeholder: f.name, value: d.sortName, oninput: (e) => { d.sortName = e.target.value; markDirtyOnly(); const p = document.getElementById('snp'); const k = (d.sortName || f.name).replace(/^(the|a|an)\s+/i, '').toLowerCase(); p.textContent = `Sorts between “${names.filter((n) => n.toLowerCase() <= k).pop() || '(start)'}” and “${names.find((n) => n.toLowerCase() > k) || '(end)'}”.`; } }), el('span', { class: 'hint', id: 'snp' }, `Sorts between “${after || '(start)'}” and “${before || '(end)'}”.`), el('span', { class: 'hint' }, 'Used for the card’s place in a library sorted by name (leading articles ignored).'))));
}
function markDirtyOnly() { const s = S(); s.hist = s.hist.slice(0, s.at + 1); s.hist.push(JSON.stringify(s.d)); s.at++; const bar = document.querySelector('.savebar'); if (bar) { bar.hidden = !dirty(); } document.querySelector('.work h1')?.setAttribute('data-dirty', dirty()); }
// ---- advanced: diagnostics, filename dates, danger zone
const MONTHS = { jan: 1, feb: 2, mar: 3, apr: 4, may: 5, jun: 6, jul: 7, aug: 8, sep: 9, oct: 10, nov: 11, dec: 12 };
function parseFilenameDate(name) {
  let m = /(\d{4})-(\d{2})-(\d{2})/.exec(name); if (m) return { date: `${m[1]}-${m[2]}-${m[3]}`, how: 'ISO date' };
  m = /\b([A-Za-z]{3})[a-z]*\.?\s+(\d{1,2}),\s*(\d{4})/.exec(name); if (m && MONTHS[m[1].toLowerCase()]) return { date: `${m[3]}-${String(MONTHS[m[1].toLowerCase()]).padStart(2, '0')}-${String(m[2]).padStart(2, '0')}`, how: 'Month D, YYYY' };
  m = /\b(\d{1,2})[.\/](\d{1,2})[.\/](\d{4})\b/.exec(name); if (m) return { ambiguous: true, how: `“${m[0]}” could be day/month or month/day` };
  return { unsupported: true, how: 'no date in the file name' };
}
const arena = Array.from({ length: 20 }, (_, i) => { const real = new Date(Date.UTC(2000, 10, 16 + 7 * i)); const mon = ['Jan.', 'Feb.', 'Mar.', 'Apr.', 'May', 'Jun.', 'Jul.', 'Aug.', 'Sep.', 'Oct.', 'Nov.', 'Dec.'][real.getUTCMonth()]; const s = i < 7 ? 2 : 3, e = i < 7 ? 46 + i : i - 6;
  const file = i === 12 ? `Arena Weekly - 3x06 - 02.03.2001.mkv` : i === 15 ? `Arena Weekly - 3x09 - special.mkv` : `Arena Weekly - ${s}x${String(e).padStart(2, '0')} - ${mon} ${String(real.getUTCDate()).padStart(2, '0')}, ${real.getUTCFullYear()}.mkv`;
  const bad = i < 15 && i !== 12; return { i, s, e, title: bad ? `RAW ${91 + i}` : `Arena episode ${i + 1}`, file, orig: i === 17 ? '' : bad ? `${1994 + Math.floor(i / 7)}-${String(1 + (i % 12)).padStart(2, '0')}-19` : real.toISOString().slice(0, 10), real: real.toISOString().slice(0, 10) }; });
function advanced(f, s) {
  const { d } = s; const isArena = f.id === 'arena'; const wrap = el('div', {});
  const ov = d.overrides; let picked = new Set(), previewing = false;
  const table = () => { const rows = arena.map((r) => { const p = parseFilenameDate(r.file); const o = ov[r.i]; const eff = o || r.orig;
    const flags = []; if (!r.orig) flags.push(['bad', 'missing date']); else if (r.orig < '1999' || r.title.startsWith('RAW')) flags.push(['warn', 'suspicious: outside the series run / title looks like another series']); if (o) flags.push(['ok', 'override']);
    const sug = p.date && p.date !== r.orig && !o ? p.date : null; return { r, p, o, eff, flags, sug }; });
    return el('div', {}, el('div', { class: 'row' }, el('b', {}, 'Warnings are advisory: nothing changes unless you approve it.'), el('span', { class: 'muted' }, `${rows.filter((x) => x.flags.some((f2) => f2[0] !== 'ok')).length} entries flagged · ${rows.filter((x) => x.sug).length} filename suggestions · ${Object.keys(ov).length} overrides`)),
      el('div', { class: 'row' }, el('button', { class: 'btn sm', onclick: () => { picked = new Set(rows.filter((x) => x.sug).map((x) => x.r.i)); previewing = true; redraw(); } }, 'Select all suggestions'), el('button', { class: 'btn sm', disabled: !picked.size, onclick: () => { previewing = !previewing; redraw(); } }, previewing ? 'Hide preview' : `Preview ${picked.size} selected`),
        el('button', { class: 'btn primary sm', disabled: !picked.size, onclick: () => { for (const i of picked) ov[i] = rows[i].sug; picked = new Set(); previewing = false; commit('Filename dates applied as overrides (unsaved)'); } }, 'Apply selected as overrides'), el('button', { class: 'btn sm', disabled: !Object.keys(ov).length, onclick: () => { d.overrides = {}; commit('All filename overrides reverted'); } }, 'Revert all overrides')),
      previewing && picked.size ? el('div', { class: 'banner recon' }, `Preview: ${picked.size} date(s) would change. Stored only in this franchise’s configuration; media, file names, NFOs and Jellyfin metadata are never touched. Chronological order will move ${picked.size} entries.`) : '',
      el('table', {}, el('thead', {}, el('tr', {}, ['', 'Episode', 'Jellyfin date', 'Effective', 'File name suggestion', 'Status', ''].map((h) => el('th', {}, h)))), el('tbody', {}, rows.map(({ r, p, o, eff, flags, sug }) => el('tr', {}, el('td', {}, sug ? el('input', { type: 'checkbox', 'aria-label': `Select ${r.title}`, checked: picked.has(r.i), onchange: (e) => { e.target.checked ? picked.add(r.i) : picked.delete(r.i); redraw(); } }) : ''),
        el('td', {}, `S${r.s}E${r.e} ${r.title}`, el('div', { class: 'muted' }, r.file)), el('td', {}, r.orig || '—'), el('td', {}, o ? el('b', {}, eff) : eff || '—'),
        el('td', {}, p.date ? (sug ? el('span', {}, el('b', {}, p.date), el('span', { class: 'muted' }, ` (${p.how})`)) : el('span', { class: 'muted' }, 'matches')) : el('span', { class: 'chip warn' }, p.ambiguous ? 'ambiguous: ' + p.how : 'unsupported: ' + p.how)),
        el('td', {}, flags.map(([k, t]) => el('span', { class: 'chip ' + k, style: 'margin:0 .2em .2em 0' }, t))), el('td', {}, el('input', { type: 'date', 'aria-label': `Date override for ${r.title}`, value: o || '', onchange: (e) => { e.target.value ? (ov[r.i] = e.target.value) : delete ov[r.i]; commit(); } }), o ? el('button', { class: 'btn sm', onclick: () => { delete ov[r.i]; commit(); } }, 'Clear') : '')))))); };
  const redraw = () => { slot.replaceChildren(table()); }; const slot = el('div', {}, table());
  return el('div', {}, el('div', { class: 'card' }, el('h3', {}, 'Metadata diagnostics and episode date overrides'), isArena ? slot : el('p', { class: 'muted' }, 'No entries need attention in this franchise. (Select “Arena Weekly Complete” to see a franchise with wrong dates: its Jellyfin dates were matched to another show’s records.)')),
    el('div', { class: 'card' }, el('h3', {}, 'Maintenance'), el('div', { class: 'row' }, el('button', { class: 'btn' }, 'Reconcile this franchise'), el('button', { class: 'btn' }, 'Export configuration'), el('button', { class: 'btn' }, 'Recover from backup…')), el('p', { class: 'muted' }, 'Troubleshooting: franchise id ', el('code', {}, 'ea6c…19f0'), ' · revision 14 · ETag "9b1d…" · collection id ', el('code', {}, '71ab…c3e2'))),
    el('div', { class: 'danger-zone' }, el('h3', { style: 'margin-top:0;color:var(--danger)' }, 'Danger zone'), el('p', {}, 'Deleting removes this franchise and its collection. Media, watched state and resume positions are not touched.'),
      el('button', { class: 'btn danger', onclick: async () => { const ok = await confirmDialog({ title: `Delete “${f.name}”?`, text: 'This cannot be undone from here (a backup exists). Type the franchise name to confirm.', ok: 'Delete franchise', danger: true, typed: f.name }); if (ok) { banner = { kind: 'saved', text: `(mockup) “${f.name}” would be deleted now.` }; render(); } } }, 'Delete franchise…')));
}
// ---- media picker (shared by "New franchise" and "Add members")
const ps = { query: '', type: 'All', lib: 'All', year: '', picked: new Map(), open: {}, scroll: 0, status: 'idle', results: [], rows: new Map() };
function openPicker(creating) {
  const s = S(); const added = () => new Set(creating ? [] : s.d.sources); const body = el('div', { class: 'body' }); const foot = el('footer', {}); const nameInput = creating ? el('input', { type: 'text', placeholder: 'Franchise name', 'aria-label': 'Franchise name', style: 'padding:.5em;background:var(--paper);border:1px solid var(--line);border-radius:4px' }) : null;
  const bg = el('div', { class: 'modal-bg open', role: 'dialog', 'aria-modal': 'true', 'aria-label': creating ? 'New franchise: choose media' : 'Add members' }, el('div', { class: 'modal' }, el('header', {}, el('h2', {}, creating ? 'New franchise' : `Add members to ${franchises.find((x) => x.id === sel).name}`), nameInput || '', el('button', { class: 'btn', 'aria-label': 'Close', onclick: () => { ps.scroll = body.scrollTop; bg.remove(); } }, '✕')), body, foot)); $modals.append(bg);
  let timer = 0;
  const run = (delay = 160) => { ps.status = 'loading'; draw(); clearTimeout(timer); timer = setTimeout(() => { const t = ps.query.toLowerCase(); ps.results = catalog.filter((c) => (!t || c.name.toLowerCase().includes(t)) && (ps.type === 'All' || (ps.type === 'Series' ? c.type === 'Series' : ps.type === 'Movie' ? c.type === 'Movie' : c.type === 'Short')) && (ps.lib === 'All' || c.lib === ps.lib) && (!ps.year || String(c.year) === ps.year)); ps.status = ps.results.length ? 'ok' : 'empty'; draw(); }, delay); };
  const sel_ = (k, label, opts) => el('select', { 'aria-label': label, onchange: (e) => { ps[k] = e.target.value; run(); } }, opts.map((o) => el('option', { selected: o === ps[k] }, o)));
  function draw() {
    const top = body.scrollTop || ps.scroll; const A = added();
    const filters = el('div', { class: 'filters' }, el('input', { type: 'search', placeholder: 'Search title', 'aria-label': 'Search title', value: ps.query, oninput: (e) => { ps.query = e.target.value; clearTimeout(timer); timer = setTimeout(() => run(), 200); } }), sel_('type', 'Media type', ['All', 'Series', 'Movie', 'Short']), sel_('lib', 'Library', ['All', 'Movies', 'Shows', 'Anime']), el('input', { type: 'text', inputmode: 'numeric', placeholder: 'Year', 'aria-label': 'Release year', size: 6, value: ps.year, onchange: (e) => { ps.year = e.target.value.trim(); run(); } }), el('button', { class: 'btn', onclick: () => { Object.assign(ps, { query: '', type: 'All', lib: 'All', year: '' }); run(); } }, 'Clear'));
    const list = ps.status === 'loading' ? el('p', { role: 'status', class: 'muted' }, 'Searching…') : ps.status === 'empty' ? el('p', { class: 'muted' }, 'No matches. Try another title or clear the filters.') : ps.status === 'error' ? el('div', { class: 'banner fail' }, 'Could not search. Your filters are kept. ', el('button', { class: 'btn sm', onclick: run }, 'Retry')) : ps.status === 'idle' ? el('p', { class: 'muted' }, 'Search a title, or just press Clear to list everything.') :
      ps.results.map((c) => { const isAdded = A.has(c.id); const key = 'all:' + c.id; const open = ps.open[c.id];
        return el('div', { class: 'res' + (isAdded ? ' added' : '') }, el('input', { type: 'checkbox', 'aria-label': `Select ${c.name}`, disabled: isAdded, checked: ps.picked.has(key), onchange: (e) => { e.target.checked ? ps.picked.set(key, { id: c.id, label: c.name }) : ps.picked.delete(key); foot.replaceChildren(...footer()); } }), el('div', { class: 'th' }, img(c.id, c.name[0], 64, 92)),
          el('div', {}, el('b', {}, c.name), el('div', { class: 'muted' }, `${c.type} · ${c.year} · ${c.lib}`, c.type === 'Series' ? ` · ${c.seasons} seasons, ${c.eps} episodes` : ''), isAdded ? el('span', { class: 'chip ok' }, '✓ Added') : ''),
          el('div', { class: 'go' }, c.type === 'Series' ? el('button', { class: 'btn sm', 'aria-expanded': String(!!open), onclick: () => { ps.open[c.id] = !open; ps.scroll = body.scrollTop; draw(); } }, open ? 'Hide seasons' : 'Seasons…') : ''),
          open ? el('div', { class: 'sub' }, Array.from({ length: c.seasons }, (_, i) => { const k = `s:${c.id}:${i + 1}`; return el('label', {}, el('input', { type: 'checkbox', checked: ps.picked.has(k), onchange: (e) => { e.target.checked ? ps.picked.set(k, { id: c.id, label: `${c.name} · Season ${i + 1}` }) : ps.picked.delete(k); foot.replaceChildren(...footer()); } }), `Season ${i + 1}`); }),
            el('div', { class: 'eps' }, 'Episodes: ', Array.from({ length: 4 }, (_, i) => { const k = `e:${c.id}:1:${i + 1}`; return el('label', { style: 'margin-right:.8em' }, el('input', { type: 'checkbox', checked: ps.picked.has(k), onchange: (e) => { e.target.checked ? ps.picked.set(k, { id: c.id, label: `${c.name} S1E${i + 1}` }) : ps.picked.delete(k); foot.replaceChildren(...footer()); } }), ` S1E${i + 1}`); }), '… (loaded on demand)')) : ''); });
    body.replaceChildren(filters, list); body.scrollTop = top; foot.replaceChildren(...footer());
  }
  const footer = () => [el('span', {}, `${ps.picked.size} selected`), ps.picked.size ? el('span', { class: 'muted', style: 'overflow:hidden;text-overflow:ellipsis;white-space:nowrap;max-width:40%' }, [...ps.picked.values()].map((v) => v.label).join(', ')) : '', el('span', { style: 'flex:1' }),
    el('label', { class: 'muted' }, el('input', { type: 'checkbox', checked: demo.failAdd, onchange: (e) => { demo.failAdd = e.target.checked; } }), ' demo: fail the next Add'), el('button', { class: 'btn', disabled: !ps.picked.size, onclick: () => { ps.picked = new Map(); draw(); } }, 'Clear selection'),
    el('button', { class: 'btn primary', disabled: !ps.picked.size, onclick: add }, creating ? 'Create franchise' : `Add ${ps.picked.size}`)];
  function add() {
    if (demo.failAdd) { demo.failAdd = false; const keep = body.scrollTop; body.prepend(el('div', { class: 'banner fail', role: 'alert' }, 'Add failed (the franchise changed). Your search, filters, selection and scroll position are kept. Try again.')); body.scrollTop = keep; return; }
    const ids = [...new Set([...ps.picked.values()].map((v) => v.id))];
    if (creating) { const nm = nameInput.value.trim() || 'New franchise'; franchises.push({ id: 'new' + Date.now(), name: nm, sources: ids, status: 'ok', libs: [], hide: false, views: ['Default'], movieOnly: ids.every((i) => byId(i).type !== 'Series') }); sel = franchises.at(-1).id; ps.picked = new Map(); bg.remove(); banner = { kind: 'saved', text: `Created “${nm}” with ${ids.length} source(s) (mockup).` }; render(); return; }
    for (const id of ids) if (!s.d.sources.includes(id)) { s.d.sources.push(id); const c = byId(id); s.d.tree.push(c.type === 'Series' ? { id: 'n' + Date.now() + id, kind: 'series', name: c.name, ref: id } : { id: 'i' + Date.now() + id, kind: 'item', name: c.name, ref: id }); }
    ps.picked = new Map(); commit(`Added ${ids.length} member(s)`); draw();   // the results, filters and scroll position stay; rows update in place ("Added")
  }
  if (ps.status === 'idle') run(0); else draw();
}
addEventListener('beforeunload', (e) => { if (dirty()) { e.preventDefault(); e.returnValue = ''; } });
themeBar(); render();
if (q.get('picker')) openPicker(false);
if (q.get('anchor')) setTimeout(() => openAnchor(q.get('anchor')), 50);
if (q.get('dirty') || q.get('conflict')) { const g = all(S().d.tree).find((n) => n.kind === 'group'); if (g) moveNode(g.children[g.children.length - 1].id, null, 0); if (q.get('conflict')) { demo.conflict = true; save(); } }
if (q.get('pick')) { const t = q.get('pick'); setTimeout(() => { const cb = document.querySelector('.res input[type=checkbox]'); }, 300); }
