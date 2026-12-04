// Franchise Organizer administration workspace (Phase 9.1), drawn into a container of the plugin's dashboard page:
// open({ container, message, onChange }). Left: every franchise (one Summaries request). Right: Overview, Members (read),
// Viewing orders (the existing editor, until 9.2), Appearance (draft with Save / Cancel) and Advanced (danger zone).
// Every write is one call to the existing Admin API; nothing about ordering or membership is decided here.
import { h, toast } from './dom.js';

const ADMIN = 'FranchiseOrganizer/Admin/';
const FR = ADMIN + 'Franchises';
const TABS = [['overview', 'Overview'], ['members', 'Members'], ['orders', 'Viewing orders'], ['appearance', 'Appearance'], ['advanced', 'Advanced']];
const dash = (id) => (id || '').replace(/-/g, '').toLowerCase();
const STATUS = { ok: 'In sync', warn: 'Needs attention', bad: 'Source missing' };
const KEY = 'foWorkspace';

const api = (method, path, body, etag, type) => ApiClient.ajax({
  type: method, url: ApiClient.getUrl(path), dataType: type || 'json', contentType: 'application/json',
  headers: etag ? { 'If-Match': etag } : undefined, data: body === undefined ? undefined : JSON.stringify(body) });
const icon = (name) => h('span', { class: 'material-icons foWsIcon', 'aria-hidden': 'true' }, name);
// A failed call, in words: the server's own explanation when it sent one (status plus detail), else the status alone.
async function explain(e) {
  let detail = '';
  try { const body = await e.clone().json(); detail = body.detail || body.Detail || body.title || ''; } catch { /* no body */ }
  return `Request failed${e && e.status ? ` (${e.status})` : ''}${detail ? `: ${detail}` : '.'}`;
}
const image = (id, kind, width) => ApiClient.getUrl(`Items/${id}/Images/${kind}`, { maxWidth: width });
const thumb = (id, name, w, hgt, kind = 'Primary') => h('div', { class: 'foWsThumb', style: `width:${w}px;height:${hgt}px` },
  id ? h('img', { src: image(id, kind, w * 2), alt: '', loading: 'lazy', width: w, height: hgt, onerror: (e) => e.target.replaceWith(h('span', { 'aria-hidden': 'true' }, (name || '?')[0])) }) : h('span', { 'aria-hidden': 'true' }, (name || '?')[0]));

function confirmDialog({ title, text, ok, typed }) {
  return new Promise((resolve) => {
    const input = typed ? h('input', { type: 'text', class: 'foInput', 'aria-label': `Type ${typed} to confirm`, placeholder: typed }) : null;
    const yes = h('button', { type: 'button', class: 'emby-button raised button-delete', disabled: !!typed, onclick: () => done(true) }, ok);
    input?.addEventListener('input', () => { yes.disabled = input.value !== typed; });
    const done = (v) => { bg.remove(); resolve(v); };
    const bg = h('div', { class: 'foWsModal', role: 'dialog', 'aria-modal': 'true', 'aria-label': title, onkeydown: (e) => { if (e.key === 'Escape') { done(false); } } },
      h('div', {}, h('h3', {}, title), h('p', {}, text), input, h('div', { class: 'foRowActions' }, yes, h('button', { type: 'button', class: 'emby-button raised', onclick: () => done(false) }, 'Cancel'))));
    document.body.append(bg);
    (input || yes).focus();
  });
}

export async function open(ctx) {
  const { container } = ctx;
  let list = [], libs = [], selected = null, tab = 'overview', filter = '', navOpen = false, banner = null;
  let detail = null, presentation = null, draft = null, base = null, names = {}, status = null;
  const saved = (() => { try { return JSON.parse(sessionStorage.getItem(KEY) || '{}'); } catch { return {}; } })();
  selected = saved.id || null;
  tab = TABS.some((t) => t[0] === saved.tab) ? saved.tab : 'overview';

  const isDirty = () => !!draft && JSON.stringify(draft) !== base;
  const remember = () => { try { sessionStorage.setItem(KEY, JSON.stringify({ id: selected, tab })); } catch { /* private mode */ } };
  // Announcements go to the workspace's own live region (never to a visible line, so nothing is said twice on screen).
  const live = h('div', { class: 'foWsLive foWsSr', role: 'status', 'aria-live': 'polite' });
  const say = (text) => { live.textContent = ''; setTimeout(() => { live.textContent = text; }, 30); };
  const fail = async (e) => { banner = { kind: 'fail', text: await explain(e) }; draw(); };

  const loadList = async () => {
    list = await api('GET', FR + '/Summaries');
    if (!list.some((f) => f.Id === selected)) { selected = list[0]?.Id || null; }
  };
  const loadOne = async () => {
    detail = presentation = draft = base = null;
    if (!selected) { return; }
    [detail, presentation] = await Promise.all([api('GET', `${FR}/${selected}`), api('GET', `${FR}/${selected}/Presentation`)]);
    const ids = [...new Set(detail.Sources.map((s) => s.ItemId).filter(Boolean))];
    names = {};
    if (ids.length) {
      const r = await ApiClient.getItems(ApiClient.getCurrentUserId(), { Ids: ids.join(','), Fields: 'ProductionYear' });
      for (const i of r.Items) { names[dash(i.Id)] = i; }
    }
    draft = draftOf(presentation);
    base = JSON.stringify(draft);
  };
  const draftOf = (p) => ({
    showInLibrary: p.ShowInLibrary, hideOriginals: p.HideOriginals, description: p.Description || '', sortName: p.SortName || '',
    poster: p.PosterItemId ? dash(p.PosterItemId) : '', backdrop: p.BackdropItemId ? dash(p.BackdropItemId) : '',
    libs: (p.DisplayLibraryIds || []).map(dash) });
  // Another administrator (or tab) changed the presentation settings first: fetch the latest, keep every field I changed, take the server's value for the rest.
  const reapply = async () => {
    try {
      const fresh = await api('GET', `${FR}/${selected}/Presentation`);
      const old = JSON.parse(base); const server = draftOf(fresh);
      const merged = {};
      for (const k of Object.keys(server)) { merged[k] = JSON.stringify(draft[k]) !== JSON.stringify(old[k]) ? draft[k] : server[k]; }
      presentation = fresh; draft = merged; base = JSON.stringify(server);
      banner = { kind: 'ok', text: 'Loaded the latest settings and kept your changes on top. Review them, then Save.' };
    } catch (e) { await fail(e); return; }
    draw();
  };
  const recheck = async () => {
    try { const r = await api('POST', ADMIN + 'Franchises/Settings/Recheck'); banner = r.Problem ? { kind: 'fail', text: r.Problem } : { kind: 'ok', text: 'The settings file is readable again.' }; await loadOne(); } catch (e) { await fail(e); return; }
    draw();
  };
  const reload = async () => {
    try {
      const [folders] = await Promise.all([libs.length ? libs : api('GET', 'Library/VirtualFolders'), loadList()]);
      if (!libs.length) { libs = (folders || []).filter((f) => f.ItemId && f.CollectionType !== 'boxsets' && f.CollectionType !== 'playlists'); }
      await loadOne();
      status = await api('GET', ADMIN + 'Reconciliation').catch(() => null);
    } catch (e) { fail(e); return; }
    draw();
  };

  const choose = async (id) => {
    if (id === selected) { navOpen = false; draw(); return; }
    if (isDirty() && !(await confirmDialog({ title: 'Discard unsaved changes?', text: `You have unsaved changes in “${detail.Name}”. Leave without saving?`, ok: 'Discard and switch' }))) { return; }
    selected = id; navOpen = false; banner = null; remember();
    await reload();
  };

  const save = async () => {
    // A save always carries the version it was based on (If-Match). Without one the settings were never read, so reload instead of guessing.
    if (!presentation?.Version) { banner = { kind: 'fail', text: 'These settings were not loaded completely. Reload and try again.' }; draw(); return; }
    const d = draft; const was = JSON.parse(base); const changed = (k) => JSON.stringify(d[k]) !== JSON.stringify(was[k]);
    // Only what changed travels (the two switches are always sent: they are required, and the version check protects against overwriting others).
    const body = { ShowInLibrary: d.showInLibrary, HideOriginals: d.hideOriginals && d.showInLibrary };
    if (changed('description')) { body.Description = d.description.trim(); }
    if (changed('sortName')) { body.SortName = d.sortName.trim(); }
    if (changed('libs')) { body.DisplayLibraryIds = libs.filter((l) => d.libs.includes(dash(l.ItemId))).map((l) => l.ItemId); }
    if (changed('poster') || changed('backdrop')) { body.ArtworkChosen = true; body.PosterItemId = d.poster || null; body.BackdropItemId = d.backdrop || null; }
    try {
      const result = await api('PUT', `${FR}/${selected}/Presentation`, body, presentation.Version);
      banner = { kind: 'ok', text: result.Warning ? `Saved. ${result.Warning}` : 'Saved.' };
      say('Saved.');
      await loadList(); await loadOne();
    } catch (e) {
      if (e && e.status === 412) {
        banner = { kind: 'conflict', text: 'These settings were changed elsewhere since you opened them. Nothing was saved and your changes are kept.',
          actions: [['Load latest and keep my changes', reapply], ['Discard my changes and reload', async () => { banner = null; await loadOne(); draw(); }]] };
        say('Save refused: the settings changed elsewhere.'); draw();
      } else {
        // A refused write (409) can mean the settings file became unreadable while this page was open: learn that now, keep the draft, disable Save and show the banner.
        if (e && e.status === 409) { try { const latest = await api('GET', `${FR}/${selected}/Presentation`); if (latest?.SettingsProblem) { presentation.SettingsProblem = latest.SettingsProblem; } } catch { /* the message below still explains */ } }
        await fail(e);
      }
      return;
    }
    draw();
  };

  // ---- tabs
  const stat = (n, label) => h('div', {}, h('b', {}, n), ' ', label);
  const sources = () => detail.Sources;
  const nameOf = (s) => (s.ItemId && names[dash(s.ItemId)]?.Name) || s.Reference?.Title || '(missing item)';
  const summary = () => list.find((f) => f.Id === selected);

  const overview = () => {
    const s = summary();
    const synced = status?.Report?.CompletedAt ? `Last reconciled ${new Date(status.Report.CompletedAt).toLocaleString()}.` : 'Not reconciled yet.';
    // Source counts only: an "episode" here is a standalone episode added on its own, not the episodes inside a series (those would cost a request per series).
    const counts = [[s.Series, 'series'], [s.Movies, 'movies'], [s.Episodes, 'standalone episodes'], [s.Views, 'viewing orders']].filter(([n, l]) => n > 0 || l === 'viewing orders');
    return h('div', { class: 'foWsOverviewGrid' },
      h('div', { class: 'foWsCard foWsOverview' }, thumb(s.ImageItemId, s.Name, 150, 225), h('div', {},
        h('p', {}, presentation.Description || 'No custom description: the first member’s own description is shown.'),
        h('div', { class: 'foWsStats' }, counts.map(([n, l]) => stat(n, l))),
        h('div', { class: 'foRowActions' },
          h('a', { class: 'emby-button raised button-submit', is: 'emby-linkbutton', href: `#/franchise?id=${detail.Id}` }, 'Open franchise'),
          detail.CollectionId ? h('a', { class: 'emby-button raised', is: 'emby-linkbutton', href: `#/details?id=${detail.CollectionId}&fo=native` }, 'Open native collection') : null))),
      h('div', { class: 'foWsStack' },
        h('div', { class: 'foWsCard' }, h('h3', {}, 'Where it appears'),
          h('p', {}, 'Card ', s.ShowInLibrary ? 'shown in: ' : 'not shown in any library. ',
            s.ShowInLibrary ? (s.DisplayLibraryIds.length ? s.DisplayLibraryIds.map((id) => h('span', { class: 'foWsChip' }, libs.find((l) => dash(l.ItemId) === dash(id))?.Name || 'a library that no longer exists')) : h('span', { class: 'foWsChip' }, 'automatic (every library holding a member)')) : ''),
          h('p', {}, 'Original entries: ', h('span', { class: `foWsChip ${s.HideOriginals ? 'ok' : ''}` }, s.HideOriginals ? 'hidden in listings' : 'visible'))),
        h('div', { class: 'foWsCard' }, h('h3', {}, 'Reconciliation'),
          h('p', {}, s.Unresolved ? `${s.Unresolved} source${s.Unresolved === 1 ? '' : 's'} missing or awaiting approval.` : 'Every source is in the library.'),
          h('p', { class: 'foHint' }, synced),
          presentation.Warning ? h('p', { class: 'foWarning' }, presentation.Warning) : null)));
  };

  const members = () => h('div', {},
    h('div', { class: 'foWsBanner' }, h('b', {}, 'Membership'), ' is what belongs to the franchise. A ', h('b', {}, 'viewing order'), ' decides which entries it shows and where. Adding and removing members is done in the Viewing orders tab until the new picker arrives.'),
    h('p', { class: 'foHint' }, `${sources().length} member${sources().length === 1 ? '' : 's'}`),
    h('div', { class: 'foWsGrid' }, sources().map((s) => {
      const item = s.ItemId ? names[dash(s.ItemId)] : null;
      return h('div', { class: 'foWsMember' }, thumb(s.ItemId, nameOf(s), 56, 80), h('div', {}, h('b', {}, nameOf(s)),
        h('small', {}, [item?.Type || s.Reference?.Kind, item?.ProductionYear].filter(Boolean).join(' · ')),
        h('span', { class: `foWsChip ${s.Status === 'Resolved' ? 'ok' : 'warn'}` }, s.Status === 'Resolved' ? 'in library' : s.Status === 'Missing' ? 'missing' : 'needs approval')));
    })));

  const orders = () => {
    const box = h('div', {}, h('p', {}, `${detail.Views.length} viewing order${detail.Views.length === 1 ? '' : 's'}: ${detail.Views.map((v) => v.Name).join(', ')}.`));
    const go = h('button', { type: 'button', class: 'emby-button raised button-submit', onclick: async () => {
      const slot = h('div', {}); box.append(slot);
      const link = document.getElementById('foStyle');
      if (!link) { document.head.append(h('link', { id: 'foStyle', rel: 'stylesheet', href: ApiClient.getUrl('FranchiseOrganizer/Client/franchise.css') })); }
      try { const editor = await import(ApiClient.getUrl('FranchiseOrganizer/Client/editor.js')); await editor.open({ franchise: { Id: detail.Id }, container: slot, onClose: () => { slot.remove(); reload(); } }); } catch { slot.textContent = 'The editor could not be loaded.'; }
      go.disabled = true;
    } }, 'Edit members and viewing orders');
    box.append(go);
    return box;
  };

  const appearance = () => {
    const d = draft;
    const touch = () => { draw(true); };
    const picks = (field, kind) => h('div', { class: 'foWsPicks', role: 'radiogroup', 'aria-label': kind }, [['', 'Automatic'], ...sources().filter((s) => s.ItemId && s.Status === 'Resolved' && String(s.Reference?.Kind) !== 'Episode' && names[dash(s.ItemId)]?.Type !== 'Episode').map((s) => [dash(s.ItemId), nameOf(s)])].map(([v, t]) =>
      h('label', { class: `foWsPick ${d[field] === v ? 'on' : ''}` }, v ? thumb(v, t, kind === 'Poster' ? 60 : 110, kind === 'Poster' ? 90 : 62, kind === 'Poster' ? 'Primary' : 'Backdrop') : h('div', { class: 'foWsThumb', style: `width:${kind === 'Poster' ? 60 : 110}px;height:${kind === 'Poster' ? 90 : 62}px` }, 'auto'),
        h('span', {}, t), h('input', { class: 'foWsSr', type: 'radio', name: field, checked: d[field] === v, onchange: () => { d[field] = v; touch(); } }))));
    return h('div', {},
      h('div', { class: 'foWsCard' }, h('h3', {}, 'Description'),
        h('textarea', { class: 'foInput foDescription', rows: 3, maxlength: 4000, 'aria-label': 'Description', oninput: (e) => { d.description = e.target.value; bar(); } }, d.description),
        h('p', { class: 'foHint' }, 'Left empty, the first member’s own description is shown. Stored in this plugin only.')),
      h('div', { class: 'foWsCard' }, h('h3', {}, 'Artwork from this franchise’s own members'), h('p', { class: 'foHint' }, 'Series and movies only. Nothing is uploaded and no media or metadata is written. The choice follows the member if its file is renamed or moved.'),
        h('b', {}, 'Poster'), picks('poster', 'Poster'), h('b', {}, 'Backdrop'), picks('backdrop', 'Backdrop')),
      h('div', { class: 'foWsCard' }, h('h3', {}, 'Library listings'),
        h('p', { class: 'foHint' }, 'Where the media lives is not the same as where the franchise card is shown.'),
        h('label', { class: 'foWsRow' }, h('input', { type: 'checkbox', checked: d.showInLibrary, onchange: (e) => { d.showInLibrary = e.target.checked; if (!d.showInLibrary) { d.hideOriginals = false; } touch(); } }), ' Show the franchise card in library listings'),
        h('label', { class: 'foWsRow' }, h('input', { type: 'checkbox', checked: d.hideOriginals, disabled: !d.showInLibrary, onchange: (e) => { d.hideOriginals = e.target.checked; touch(); } }), ' Hide the original entries (presentation only; shown again if the franchise page cannot be reached)'),
        h('div', { class: 'foSwitches foPlacement' }, h('strong', {}, 'Show the card in: '),
          libs.map((l) => h('label', {}, h('input', { type: 'checkbox', checked: d.libs.includes(dash(l.ItemId)), onchange: (e) => { const id = dash(l.ItemId); d.libs = e.target.checked ? [...d.libs, id] : d.libs.filter((x) => x !== id); touch(); } }), ` ${l.Name}`))),
        h('p', { class: 'foHint' }, 'None ticked = automatic: every library that holds a member.'),
        presentation.Warning ? h('p', { class: 'foWarning' }, presentation.Warning) : null,
        h('div', { class: 'foFormRow' }, h('label', { for: 'foWsSort' }, 'Sort name '), h('input', { id: 'foWsSort', class: 'foInput', type: 'text', maxlength: 200, placeholder: detail.Name, value: d.sortName, oninput: (e) => { d.sortName = e.target.value; bar(); } })),
        h('p', { class: 'foHint' }, 'Used for the card’s place in a library sorted by name. Empty = the franchise name.')));
  };

  const advanced = () => {
    const s = summary();
    return h('div', {},
      h('div', { class: 'foWsCard' }, h('h3', {}, 'This franchise'), h('div', { class: 'foRowActions' },
        h('button', { type: 'button', class: 'emby-button raised', onclick: async () => { try { await api('POST', `${FR}/${selected}/Sync`, undefined, undefined, 'text'); banner = { kind: 'ok', text: 'Collection re-projected.' }; await loadList(); await loadOne(); draw(); } catch (e) { fail(e); } } }, 'Reconcile this franchise'),
        h('button', { type: 'button', class: 'emby-button raised', onclick: async () => {
          const name = window.prompt('Franchise name', detail.Name);
          if (!name || !name.trim() || name.trim() === detail.Name) { return; }
          try { await api('PUT', `${FR}/${selected}`, { Name: name.trim(), Sources: detail.Sources.map((x) => ({ SourceId: x.SourceId })) }, detail.ETag, 'text'); await loadList(); await loadOne(); draw(); } catch (e) { fail(e); }
        } }, 'Rename'),
        null),
        h('p', { class: 'foHint' }, 'Troubleshooting: franchise id ', h('code', {}, detail.Id), ' · revision ', detail.Revision, ' · collection id ', h('code', {}, detail.CollectionId || 'none'))),
      h('div', { class: 'foWsDanger' }, h('h3', {}, 'Danger zone'),
        h('p', {}, 'Deleting removes this franchise and its collection. Series, movies, watched state and resume positions are not touched.'),
        h('button', { type: 'button', class: 'emby-button raised button-delete', onclick: async () => {
          if (!(await confirmDialog({ title: `Delete “${s.Name}”?`, text: 'Type the franchise name to confirm. A backup of the franchise definition is kept by the plugin.', ok: 'Delete franchise', typed: s.Name }))) { return; }
          try { await api('DELETE', `${FR}/${selected}?deleteCollection=true`, undefined, detail.ETag, 'text'); banner = { kind: 'ok', text: `“${s.Name}” deleted.` }; selected = null; await reload(); } catch (e) { fail(e); }
        } }, 'Delete franchise…')));
  };

  // ---- shell
  const bannerEl = (b, role) => b ? h('div', { class: `foWsBanner ${b.kind}`, role: role || (b.kind === 'fail' || b.kind === 'conflict' ? 'alert' : 'status') }, b.text, ...(b.actions || []).flatMap(([t, fn]) => [' ', h('button', { type: 'button', class: 'emby-button raised', onclick: fn }, t)])) : null;
  const problemEl = () => presentation?.SettingsProblem ? h('div', { class: 'foWsBanner fail', role: 'alert' }, h('b', {}, 'Settings file problem. '), presentation.SettingsProblem, ' ', h('button', { type: 'button', class: 'emby-button raised', onclick: recheck }, 'Recheck')) : null;
  const bar = () => { if (isDirty() && banner?.kind === 'ok') { banner = null; container.querySelector('.foWsBanner.ok')?.remove(); } const el = container.querySelector('.foWsSavebar'); if (el) { el.hidden = !isDirty(); } const t = container.querySelector('.foWsUnsaved'); if (t) { t.hidden = !isDirty(); } };
  function draw(keepScroll) {
    if (isDirty() && banner?.kind === 'ok') { banner = null; } // an old "Saved." must never sit beside "Unsaved changes"
    const panelScroll = keepScroll ? container.querySelector('.foWsPanel')?.scrollTop || 0 : 0;
    const shown = list.filter((f) => f.Name.toLowerCase().includes(filter.toLowerCase()));
    const nav = h('nav', { class: `foWsNav ${navOpen ? 'open' : ''}`, 'aria-label': 'Franchises' },
      h('input', { type: 'search', class: 'foInput', placeholder: 'Search franchises', 'aria-label': 'Search franchises', value: filter, oninput: (e) => { filter = e.target.value; const pos = e.target.selectionStart; draw(); const i = container.querySelector('.foWsNav input'); i.focus(); i.setSelectionRange(pos, pos); } }),
      h('small', { class: 'foHint' }, `${list.length} franchise${list.length === 1 ? '' : 's'} · A–Z`),
      h('ul', { class: 'foWsList', role: 'listbox', 'aria-label': 'Franchises' }, shown.map((f) => h('li', { role: 'option', tabindex: 0, class: 'foWsItem', 'aria-selected': String(f.Id === selected),
        onclick: () => choose(f.Id), onkeydown: (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); choose(f.Id); } } },
      thumb(f.ImageItemId, f.Name, 44, 62), h('div', {}, h('div', { class: 'foWsName' }, f.Name), h('small', {}, `${f.Sources} source${f.Sources === 1 ? '' : 's'}${f.Movies ? ` · ${f.Movies} film${f.Movies === 1 ? '' : 's'}` : ''}`)),
      h('span', { class: `foWsDot ${f.Status}`, role: 'img', 'aria-label': STATUS[f.Status], title: STATUS[f.Status] })))));
    let work;
    if (!detail) {
      work = h('main', { class: 'foWsWork' }, bannerEl(banner, 'status'), h('p', {}, list.length ? 'Select a franchise.' : 'No franchises yet. Create one below.'));
    } else {
      const s = summary(); const body = { overview, members, orders, appearance, advanced }[tab]();
      work = h('main', { class: 'foWsWork' },
        h('header', { class: 'foWsHead' }, h('h2', {}, s.Name, ' ', h('span', { class: 'foWsChip warn foWsUnsaved', hidden: !isDirty() }, 'unsaved')), h('span', { class: `foWsChip ${s.Status}` }, STATUS[s.Status])),
        h('div', { class: 'foTabs', role: 'tablist' }, TABS.map(([k, t]) => h('button', { type: 'button', class: `foTab ${k === tab ? 'foActive' : ''}`, role: 'tab', id: `foWsTab-${k}`, 'aria-selected': String(k === tab), tabindex: k === tab ? 0 : -1,
          onclick: () => { tab = k; if (banner?.kind === 'ok') { banner = null; } remember(); draw(); },
          onkeydown: (e) => { const i = TABS.findIndex((x) => x[0] === tab); const step = e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0; if (step) { tab = TABS[(i + step + TABS.length) % TABS.length][0]; remember(); draw(); container.querySelector(`#foWsTab-${tab}`).focus(); } } }, t))),
        h('div', { class: 'foWsPanel', role: 'tabpanel', 'aria-labelledby': `foWsTab-${tab}` }, problemEl(), bannerEl(banner), body),
        h('div', { class: 'foWsSavebar', role: 'region', 'aria-label': 'Unsaved changes', hidden: !isDirty() }, h('span', { class: 'foWsChip warn' }, icon('edit'), ' Unsaved changes'), h('span', { style: 'flex:1' }),
          h('button', { type: 'button', class: 'emby-button raised', onclick: () => { draft = JSON.parse(base); banner = null; draw(); } }, 'Cancel'),
          h('button', { type: 'button', class: 'emby-button raised button-submit', disabled: !!presentation?.SettingsProblem, onclick: save }, 'Save changes')));
    }
    container.replaceChildren(h('button', { type: 'button', class: 'emby-button raised foWsMobile', 'aria-expanded': String(navOpen), onclick: () => { navOpen = !navOpen; draw(); } }, icon('menu'), ` ${detail ? detail.Name : 'Franchises'}`), h('div', { class: 'foWsShell' }, nav, work), live);
    if (keepScroll) { const p = container.querySelector('.foWsPanel'); if (p) { p.scrollTop = panelScroll; } }
  }

  const leave = (e) => { if (isDirty()) { e.preventDefault(); e.returnValue = ''; } };
  window.addEventListener('beforeunload', leave);
  container.textContent = 'Loading…';
  await reload();
  return { reload, isDirty, close: () => window.removeEventListener('beforeunload', leave), toast };
}
