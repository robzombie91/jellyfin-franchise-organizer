// Dashboard workspace. Settings, order drafts and date corrections have separate versioned saves.
import { BROWSE_MODES as MODE_LIST, h, toast, trapTab, plural, artworkImage, icon as glyph } from './dom.js';

const ADMIN = 'FranchiseOrganizer/Admin/';
const FR = ADMIN + 'Franchises';
const TABS = [['overview', 'General'], ['members', 'Content'], ['orders', 'Viewing Orders'], ['appearance', 'Appearance'], ['advanced', 'Maintenance']];
const dash = (id) => (id || '').replace(/-/g, '').toLowerCase();
const STATUS = { ok: 'In sync', warn: 'Needs attention', bad: 'Source missing' };
const KEY = 'foWorkspace';
const TYPES = ['image/jpeg', 'image/png', 'image/webp'];
const MAX_BYTES = 5 * 1024 * 1024;
const RATIO = { poster: 2 / 3, backdrop: 16 / 9 };
const megabytes = (n) => (n >= 1024 * 1024 ? `${(n / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`);

const api = (method, path, body, etag, type) => ApiClient.ajax({
  type: method, url: ApiClient.getUrl(path), dataType: type || 'json', contentType: 'application/json',
  headers: etag ? { 'If-Match': etag } : undefined, data: body === undefined ? undefined : JSON.stringify(body) });
const icon = (name) => glyph(name, 'foWsIcon');
// A failed call, in words: the server's own explanation when it sent one (status plus detail), else the status alone.
async function explain(e) {
  // Not an HTTP response (a script that failed to load, a bug): say what went wrong instead of a bare "Request failed".
  if (e instanceof Error && !e.status) { return `Something went wrong: ${e.message}`; }
  let detail = '';
  try { const body = await e.clone().json(); detail = body.detail || body.Detail || body.title || ''; } catch { /* no body */ }
  return `Request failed${e && e.status ? ` (${e.status})` : ''}${detail ? `: ${detail}` : '.'}`;
}
const image = (id, kind, width) => ApiClient.getUrl(`Items/${id}/Images/${kind}`, { maxWidth: width });
// A thumbnail: the administrator's uploaded image first when there is one (custom = [franchise id, slot, version], fetched with the user's token in a header),
// then the item's image, then the first letter.
const thumb = (id, name, w, hgt, kind = 'Primary', custom = null) => {
  const box = h('div', { class: 'foWsThumb', style: `width:${w}px;height:${hgt}px` });
  const letter = () => h('span', { 'aria-hidden': 'true' }, (name || '?')[0]);
  const fallback = id ? image(id, kind, w * 2) : null;
  if (!fallback && !custom) { box.append(letter()); return box; }
  const img = h('img', { alt: '', loading: 'lazy', width: w, height: hgt,
    onerror: (e) => { if (fallback && e.target.dataset.fell !== '1') { e.target.dataset.fell = '1'; e.target.src = fallback; } else { e.target.replaceWith(letter()); } } });
  box.append(img);
  if (custom) { artworkImage(...custom).then((url) => { if (url) { img.src = url; } else if (fallback) { img.dataset.fell = '1'; img.src = fallback; } else { img.replaceWith(letter()); } }); } else { img.src = fallback; }
  return box;
};

function confirmDialog({ title, text, ok, typed }) {
  return new Promise((resolve) => {
    const input = typed ? h('input', { type: 'text', class: 'foInput', 'aria-label': `Type ${typed} to confirm`, placeholder: typed }) : null;
    const yes = h('button', { type: 'button', class: 'emby-button raised button-delete', disabled: !!typed, onclick: () => done(true) }, ok);
    input?.addEventListener('input', () => { yes.disabled = input.value !== typed; });
    const opener = document.activeElement;
    const done = (v) => { bg.remove(); if (opener?.isConnected) { opener.focus(); } resolve(v); };
    const bg = h('div', { class: 'foWsModal', role: 'dialog', 'aria-modal': 'true', 'aria-label': title, onkeydown: (e) => { if (e.key === 'Escape') { e.stopPropagation(); done(false); } else { trapTab(e, bg); } } },
      h('div', {}, h('h3', {}, title), h('p', {}, text), input, h('div', { class: 'foRowActions' }, yes, h('button', { type: 'button', class: 'emby-button raised', onclick: () => done(false) }, 'Cancel'))));
    document.body.append(bg);
    (input || yes).focus();
  });
}

// Build the complete membership list expected by PUT. Never resolve an unchanged member again by item ID.
export function definitionUpdate(doc, { name = doc.Name, sourceId, itemId }) {
  const Sources = doc.Sources.map((s) => ({ SourceId: s.SourceId }));
  if (itemId && doc.Sources.some((s) => s.ItemId && dash(s.ItemId) === dash(itemId))) { return null; }
  if (sourceId) {
    const index = Sources.findIndex((s) => s.SourceId === sourceId);
    if (index < 0) { return null; }
    if (itemId) { Sources[index].ItemId = itemId; } else { Sources.splice(index, 1); }
  } else if (itemId) { Sources.push({ ItemId: itemId }); }
  return Sources.length && Sources.length <= 100 ? { Name: name, Sources } : null;
}

// Whether a click on a link takes the administrator away from this page (a plain left click on a link to another page). A link that opens elsewhere (new tab or
// window, download, modified click) or only moves within the page does not. Pure: tested in tests/web/workspace.test.mjs.
export function leavesPage(event, link, here) {
  if (!link || event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) { return false; }
  const target = link.getAttribute('target');
  if ((target && target !== '_self') || link.hasAttribute('download')) { return false; }
  const href = link.getAttribute('href');
  if (!href || href === '#' || href.startsWith('javascript:')) { return false; }
  return href !== here;
}

export async function open(ctx) {
  const { container } = ctx;
  let list = [], libs = [], selected = null, tab = 'overview', filter = '', navOpen = false, banner = null;
  let detail = null, presentation = null, draft = null, base = null, names = {}, status = null;
  // Pending (unsaved) uploads: a local preview and the server's staging token per slot. Nothing here is displayed anywhere but in the Appearance tab, and nothing
  // changes server-side until Save.
  let previews = {}, uploading = null;
  const dropPreviews = () => { for (const p of Object.values(previews)) { URL.revokeObjectURL(p.url); } previews = {}; };
  const saved = (() => { try { return JSON.parse(sessionStorage.getItem(KEY) || '{}'); } catch { return {}; } })();
  selected = saved.id || null;
  tab = TABS.some((t) => t[0] === saved.tab) ? saved.tab : 'overview';

  let showDates = saved.tab === 'dates' || !!saved.showDates;
  if (saved.tab === 'dates') { tab = 'orders'; }
  const isDirty = () => !!draft && JSON.stringify(draft) !== base;
  // General and Appearance share a settings draft. Orders and dates each have their own Save.
  const anyDirty = () => isDirty() || !!ordersEd?.isDirty() || !!datesEd?.isDirty();
  let ordersEd = null, ordersFor = null, ordersLoading = null;
  const dropOrders = () => { ordersEd?.destroy(); ordersEd = null; ordersFor = null; };
  // The date editor (Phase 9.4.2) has its own draft and Save, like the viewing-order editor; it is kept while the administrator visits other tabs.
  let datesEd = null, datesFor = null, datesLoading = null;
  const dropDates = () => { datesEd?.destroy(); datesEd = null; datesFor = null; };
  // The collection metadata card (Identify for the franchise's collection) acts at once and has no draft; it is kept per franchise so tab switches do not reload it.
  let metaEd = null, metaFor = null, metaLoading = null;
  const dropMeta = () => { metaEd?.destroy(); metaEd = null; metaFor = null; };
  const remember = () => { try { sessionStorage.setItem(KEY, JSON.stringify({ id: selected, tab, showDates })); } catch { /* private mode */ } };
  // Announcements go to the workspace's own live region (never to a visible line, so nothing is said twice on screen).
  const live = h('div', { class: 'foWsLive foWsSr', role: 'status', 'aria-live': 'polite' });
  const say = (text) => { live.textContent = ''; setTimeout(() => { live.textContent = text; }, 30); };
  // A drawing failure must not leave an empty page: show the franchise names on their own, with the reason.
  const safeDraw = () => {
    try { draw(); } catch (e) {
      console.error('Franchise Organizer: the workspace could not be drawn', e);
      container.replaceChildren(h('p', { class: 'foWarning' }, `The franchise could not be shown: ${e.message}`),
        h('ul', {}, list.map((f) => h('li', {}, f.Name))));
    }
  };
  const fail = async (e) => { banner = { kind: 'fail', text: await explain(e) }; safeDraw(); };

  const loadList = async () => {
    list = await api('GET', FR + '/Summaries');
    if (!list.some((f) => f.Id === selected)) { selected = list[0]?.Id || null; }
  };
  const loadOne = async () => {
    detail = presentation = draft = base = null; dropPreviews();
    if (ordersEd && (ordersFor !== selected || !ordersEd.isDirty())) { dropOrders(); }
    if (datesEd && (datesFor !== selected || !datesEd.isDirty())) { dropDates(); }
    dropMeta();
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
    posterMode: p.PosterMode || 'auto', poster: p.PosterItemId ? dash(p.PosterItemId) : '', posterUpload: '',
    backdropMode: p.BackdropMode || 'auto', backdrop: p.BackdropItemId ? dash(p.BackdropItemId) : '', backdropUpload: '',
    libs: (p.DisplayLibraryIds || []).map(dash), hiddenModes: [...(p.HiddenModes || [])], defaultMode: p.DefaultMode || '', inlineViewer: p.InlineViewer || 'all' });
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
    safeDraw();
  };

  const choose = async (id) => {
    if (id === selected) { navOpen = false; draw(); return; }
    if (anyDirty() && !(await confirmDialog({ title: 'Discard unsaved changes?', text: `You have unsaved changes in “${detail.Name}”. Leave without saving?`, ok: 'Discard and switch' }))) { return; }
    selected = id; navOpen = false; banner = null; remember();
    dropOrders(); dropDates();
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
    if (changed('hiddenModes') || changed('defaultMode')) { body.HiddenModes = d.hiddenModes; body.DefaultMode = d.defaultMode; }
    if (changed('inlineViewer')) { body.InlineViewer = d.inlineViewer; }
    if (changed('libs')) { body.DisplayLibraryIds = libs.filter((l) => d.libs.includes(dash(l.ItemId))).map((l) => l.ItemId); }
    // Each slot is its own choice: automatic, a franchise member, or an uploaded image (the staging token, or "custom" alone to keep the stored one).
    for (const slot of ['poster', 'backdrop']) {
      if (!(changed(slot + 'Mode') || changed(slot) || d[slot + 'Upload'])) { continue; }
      const name = slot[0].toUpperCase() + slot.slice(1);
      body[name + 'Mode'] = d[slot + 'Mode'];
      if (d[slot + 'Mode'] === 'member') { body[name + 'ItemId'] = d[slot]; }
      if (d[slot + 'Mode'] === 'custom' && d[slot + 'Upload']) { body[name + 'Upload'] = d[slot + 'Upload']; }
    }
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
        let known = false;
        if (e && e.status === 409) { try { const latest = await api('GET', `${FR}/${selected}/Presentation`); if (latest?.SettingsProblem) { presentation.SettingsProblem = latest.SettingsProblem; known = true; } } catch { /* the message below still explains */ } }
        if (known) { banner = null; draw(); } else { await fail(e); } // the settings-problem banner already says it; never the same text twice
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
    const counts = [[s.Series, 'series', 'series'], [s.Movies, 'movie', 'movies'], [s.Episodes, 'standalone episode', 'standalone episodes'], [s.Views, 'viewing order', 'viewing orders']].filter(([n, one]) => n > 0 || one === 'viewing order');
    return h('div', { class: 'foWsOverviewGrid' },
      h('div', { class: 'foWsCard foWsOverview' }, thumb(s.ImageItemId, s.Name, 150, 225, 'Primary', s.CustomPoster ? [s.Id, 'poster', s.CustomPoster] : null), h('div', {},
        h('p', {}, presentation.Description || 'No custom description: the first member’s own description is shown.'),
        h('div', { class: 'foWsStats' }, counts.map(([n, one, many]) => stat(n, n === 1 ? one : many))),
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

  // The franchise endpoint takes a complete list. Only the changed source gets an ItemId.
  const action = (label, onclick, disabled = false) => h('button', { type: 'button', class: 'emby-button raised', disabled, onclick }, label);
  const canEdit = () => {
    if (!anyDirty() && !uploading) { return true; }
    banner = { kind: 'fail', text: 'Save or cancel pending changes before editing the franchise name or sources.' };
    draw(); return false;
  };
  const commitDefinition = async (doc, change, message) => {
    if (doc !== detail) { banner = { kind: 'fail', text: 'Franchise changed. Review the current members before retrying.' }; draw(); return; }
    if (!canEdit()) { return; }
    const body = definitionUpdate(doc, change);
    if (!body || !doc.ETag) { banner = { kind: 'fail', text: 'Invalid or duplicate source. Check the current members and try again.' }; draw(); return; }
    container.inert = true;
    try {
      const result = await api('PUT', `${FR}/${doc.Id}`, body, doc.ETag);
      const projection = result.Projection;
      banner = projection && projection.Status !== 'InSync'
        ? { kind: 'warn', text: `${message} Collection status: ${projection.Status}. ${projection.Detail || ''}` }
        : { kind: 'ok', text: message };
      say(message); await reload();
    } catch (e) {
      if (e?.status === 412) {
        banner = { kind: 'fail', text: 'Another administrator saved first. The latest version has been loaded. Review it before retrying.' };
        await reload();
      } else { await fail(e); }
    } finally { container.inert = false; }
  };

  const nameField = () => {
    const edit = () => {
      if (!canEdit()) { return; }
      const doc = detail;
      const input = h('input', { type: 'text', value: doc.Name, class: 'foInput', 'aria-label': 'Franchise name', required: true, maxlength: 200 });
      const dialog = h('dialog', { class: 'foSourceDialog foWorkspace', 'aria-label': 'Rename franchise' });
      const submit = (event) => {
        event.preventDefault();
        const name = input.value.trim();
        if (!name) { input.focus(); return; }
        dialog.close();
        if (name !== doc.Name) { commitDefinition(doc, { name }, 'Franchise renamed.'); }
      };
      dialog.append(h('form', { onsubmit: submit }, h('h3', {}, 'Rename franchise'), input,
        h('div', { class: 'foRowActions' }, h('button', { class: 'emby-button raised button-submit', type: 'submit' }, 'Save name'),
          action('Cancel', () => dialog.close()))));
      dialog.addEventListener('close', () => dialog.remove(), { once: true });
      document.body.append(dialog); dialog.showModal();
      input.focus(); input.select();
    };
    return h('div', { class: 'foSourceRow' }, h('h3', {}, detail.Name), action('Rename', edit));
  };
  const findMedia = (source = null) => {
    if (!canEdit()) { return; }
    const doc = detail;
    const kind = source?.Reference?.Kind;
    const title = source ? `Relink ${nameOf(source)}` : 'Add media';
    const results = h('div', { class: 'foSourceResults', 'aria-live': 'polite' });
    const term = h('input', { type: 'search', class: 'foInput', 'aria-label': 'Library title', placeholder: 'Search by title' });
    const types = kind ? [kind] : ['Series', 'Movie', 'Episode'];
    const filterType = h('select', { class: 'foInput', 'aria-label': 'Media type' },
      kind ? null : h('option', { value: types.join(',') }, 'All types'), types.map((t) => h('option', { value: t }, t)));
    const dialog = h('dialog', { class: 'foSourceDialog foWorkspace', 'aria-label': title });
    let seq = 0;
    const row = (item) => {
      const id = item.ItemId || item.Id;
      const used = doc.Sources.some((s) => s.ItemId && dash(s.ItemId) === dash(id));
      const info = [item.SeriesName, item.Type || kind, item.ProductionYear, item.Path].filter(Boolean).join(' · ');
      const approve = async () => {
        dialog.close();
        const text = source
          ? `Use “${item.Name}” (${info || id}) for “${nameOf(source)}” in every viewing order? Existing placements and overrides will be kept.`
          : `Add “${item.Name}” to this franchise and every viewing order?`;
        if (await confirmDialog({ title, text, ok: source ? 'Approve replacement' : 'Add media' })) {
          await commitDefinition(doc, { sourceId: source?.SourceId, itemId: id }, source ? 'Source relinked.' : 'Member added.');
        }
      };
      return h('div', { class: 'foSourceRow' }, h('div', {}, h('strong', {}, item.Name), h('small', {}, info || id)),
        action(used ? 'Already linked' : source ? 'Review' : 'Add', approve, used));
    };
    const search = async (start = 0) => {
      const mine = ++seq;
      results.textContent = 'Searching…';
      try {
        const r = await ApiClient.getItems(ApiClient.getCurrentUserId(), { SearchTerm: term.value.trim(), Recursive: true,
          IncludeItemTypes: filterType.value, Fields: 'Path,ProductionYear,SeriesName', StartIndex: start, Limit: 20, EnableTotalRecordCount: true });
        if (mine !== seq || !dialog.open) { return; }
        results.replaceChildren(...r.Items.map(row));
        if (!r.Items.length) { results.textContent = 'No matching titles.'; }
        if (start) { results.append(action('Previous', () => search(start - 20))); }
        if (start + 20 < r.TotalRecordCount) { results.append(action('Next', () => search(start + 20))); }
      } catch (e) { if (mine === seq) { results.textContent = await explain(e); } }
    };
    dialog.append(h('h3', {}, title));
    if (source?.Reference?.Path) { dialog.append(h('p', {}, `Previous location: ${source.Reference.Path}`)); }
    if (source?.Candidates?.length) { dialog.append(h('h4', {}, 'Possible matches'), ...source.Candidates.map(row)); }
    if (!source || kind) {
      dialog.append(h('form', { class: 'foRowActions', onsubmit: (e) => { e.preventDefault(); search(); } },
        term, filterType, h('button', { class: 'emby-button raised', type: 'submit' }, 'Search')), results);
    }
    dialog.append(action('Cancel', () => dialog.close()));
    dialog.addEventListener('close', () => dialog.remove(), { once: true });
    document.body.append(dialog); dialog.showModal();
    if (!source) { search(); }
  };
  const remove = async (source) => {
    if (!canEdit()) { return; }
    const doc = detail;
    if (await confirmDialog({ title: `Remove “${nameOf(source)}”?`, text: 'This removes the member from every viewing order and clears its overrides and any placements anchored to it. Media files stay in your library.', ok: 'Remove member' })) {
      await commitDefinition(doc, { sourceId: source.SourceId }, 'Member removed.');
    }
  };
  const members = () => {
    const grid = h('div', { class: 'foWsGrid' });
    const search = h('input', { type: 'search', class: 'foInput', 'aria-label': 'Search members', placeholder: 'Search members' });
    const issues = h('input', { type: 'checkbox' });
    const render = () => {
      const matches = sources().filter((s) => (!issues.checked || s.Status !== 'Resolved') && nameOf(s).toLowerCase().includes(search.value.trim().toLowerCase()));
      grid.replaceChildren(...matches.map((s) => {
        const item = s.ItemId ? names[dash(s.ItemId)] : null;
        const ok = s.Status === 'Resolved';
        return h('div', { class: 'foWsMember' }, thumb(s.ItemId, nameOf(s), 56, 80), h('div', {}, h('b', {}, nameOf(s)),
          h('small', {}, [item?.Type || s.Reference?.Kind, item?.ProductionYear].filter(Boolean).join(' · ')),
          h('span', { class: `foWsChip ${ok ? 'ok' : 'warn'}` }, ok ? 'In library' : s.Status === 'Missing' ? 'Missing' : 'Needs approval'),
          h('div', { class: 'foRowActions' },
            action(ok ? 'Relink' : 'Review source', () => findMedia(s), !s.Reference && !s.Candidates?.length),
            action('Remove', () => remove(s), sources().length <= 1))));
      }));
      if (!matches.length) { grid.textContent = 'No matching members.'; }
    };
    search.addEventListener('input', render); issues.addEventListener('change', render); render();
    return h('div', {}, h('div', { class: 'foRowActions' }, search, h('label', {}, issues, ' Needs review'), action('Add media', () => findMedia(), sources().length >= 100)),
      h('p', { class: 'foHint' }, `${plural(sources().length, 'member')}. Changes here affect every viewing order. Use Viewing Orders to edit just one.`), grid);
  };


  // The visual viewing-order editor (orders.js). One editor per franchise, kept while the user visits other tabs, so its draft, its search and its picker survive.
  const orders = () => {
    const host = h('div', { class: 'foOrdersHost' });
    const id = selected;
    if (ordersEd && ordersFor === id) { host.append(ordersEd.el); return host; }
    host.append(h('p', {}, 'Loading the editor…'));
    (ordersLoading ||= import('./orders.js')).then((m) => {
      if (selected !== id || !host.isConnected && ordersEd) { return; }
      if (!ordersEd || ordersFor !== id) {
        ordersFor = id;
        ordersEd = m.createOrdersEditor({ franchiseId: id, detail, names, confirm: confirmDialog, say, explain,
          notify: () => { const t = container.querySelector('.foWsUnsaved'); if (t) { t.hidden = !anyDirty(); } },
          onSaved: (saved) => { detail = saved.Franchise; if (datesEd && !datesEd.isDirty()) { dropDates(); } loadList().then(() => draw(true)).catch(() => {}); } });
      }
      host.replaceChildren(ordersEd.el);
    }).catch(() => { ordersLoading = null; host.replaceChildren(h('p', { class: 'foWarn' }, 'The editor could not be loaded.')); });
    return host;
  };

  const dates = () => {
    const host = h('div', { class: 'foOrdersHost' });
    const id = selected;
    if (datesEd && datesFor === id) { host.append(datesEd.el); return host; }
    host.append(h('p', { role: 'status' }, 'Loading the date diagnostics…'));
    (datesLoading ||= import('./dates.js')).then((m) => {
      if (selected !== id) { return; }
      if (!datesEd || datesFor !== id) {
        datesFor = id;
        datesEd = m.createDatesEditor({ franchiseId: id, detail, confirm: confirmDialog, explain,
          notify: () => { const t = container.querySelector('.foWsUnsaved'); if (t) { t.hidden = !anyDirty(); } },
          onSaved: (saved) => { detail = saved.Franchise; if (ordersEd && !ordersEd.isDirty()) { dropOrders(); } loadList().then(() => draw(true)).catch(() => {}); } });
      }
      host.replaceChildren(datesEd.el);
    }).catch(() => { datesLoading = null; host.replaceChildren(h('p', { class: 'foWarn', role: 'alert' }, 'The date diagnostics could not be loaded.')); });
    return host;
  };

  // Loaded only when used, like the date editor, so it can never stop the workspace from drawing.
  const collectionMeta = () => {
    const host = h('div', { class: 'foCmHost' });
    const id = selected;
    if (metaEd && metaFor === id) { metaEd.refresh(); host.append(metaEd.el); return host; }
    host.append(h('div', { class: 'foWsCard' }, h('h3', {}, 'Collection metadata'), h('p', { class: 'foHint' }, 'Loading…')));
    (metaLoading ||= import('./collection.js')).then((m) => {
      if (selected !== id) { return; }
      if (!metaEd || metaFor !== id) {
        metaFor = id;
        metaEd = m.createCollectionMetadata({ franchiseId: id, api, explain, confirm: confirmDialog, presentation: () => presentation,
          onChanged: (text) => { say(text); loadList().then(() => draw(true)).catch(() => {}); } });
      }
      host.replaceChildren(metaEd.el);
    }).catch(() => { metaLoading = null; host.replaceChildren(h('p', { class: 'foWarn', role: 'alert' }, 'The collection metadata tools could not be loaded.')); });
    return host;
  };

  const orderTools = () => {
    const switchTo = (datesMode) => { showDates = datesMode; remember(); draw(); };
    const button = (label, datesMode, dirty) => h('button', { type: 'button', class: 'emby-button raised', 'aria-pressed': String(showDates === datesMode), onclick: () => switchTo(datesMode) }, label, dirty ? ' • Unsaved' : '');
    return h('div', { class: 'foOrderTools' }, h('div', { class: 'foRowActions', role: 'group', 'aria-label': 'Order tools' },
      button('Order editor', false, ordersEd?.isDirty()), button('Date diagnostics', true, datesEd?.isDirty())), showDates ? dates() : orders());
  };

  const settings = (general = false) => {
    const d = draft;
    const touch = () => { draw(true); };
    const eligible = () => sources().filter((s) => s.ItemId && s.Status === 'Resolved' && String(s.Reference?.Kind) !== 'Episode' && names[dash(s.ItemId)]);
    const picks = (field, kind) => h('div', { class: 'foWsPicks', role: 'radiogroup', 'aria-label': `${kind} member` }, eligible().map((s) => [dash(s.ItemId), nameOf(s)]).map(([v, t]) =>
      h('label', { class: `foWsPick ${d[field] === v ? 'on' : ''}` }, thumb(v, t, kind === 'Poster' ? 60 : 110, kind === 'Poster' ? 90 : 62, kind === 'Poster' ? 'Primary' : 'Backdrop'),
        h('span', {}, t), h('input', { class: 'foWsSr', type: 'radio', name: field, checked: d[field] === v, onchange: () => { d[field] = v; touch(); } }))));

    // Choose, preview and stage an uploaded image. Nothing is saved or displayed anywhere else until Save; a failed upload leaves the draft as it was.
    const upload = async (slot, file) => {
      const note = (text) => { banner = { kind: 'fail', text }; draw(true); };
      if (!TYPES.includes(file.type)) { note(`“${file.name}” is not a JPEG, PNG or WebP image.`); return; }
      if (file.size > MAX_BYTES) { note(`“${file.name}” is ${megabytes(file.size)}; at most ${megabytes(MAX_BYTES)} is accepted.`); return; }
      uploading = slot; banner = null; draw(true);
      try {
        // fetch, not ApiClient.ajax: the raw file must travel as the body untouched.
        const res = await fetch(ApiClient.getUrl(`${FR}/${selected}/Artwork/Staging`, { fileName: file.name }), { method: 'POST', body: file,
          headers: { Authorization: `MediaBrowser Token="${ApiClient.accessToken()}"`, 'Content-Type': file.type } });
        if (!res.ok) { throw res; }
        const result = await res.json();
        previews[slot]?.url && URL.revokeObjectURL(previews[slot].url);
        const ratio = result.Width / result.Height;
        const off = Math.abs(ratio / RATIO[slot] - 1) > 0.15;
        previews[slot] = { url: URL.createObjectURL(file), name: file.name, w: result.Width, h: result.Height, bytes: result.Bytes,
          warn: off ? `This image is ${result.Width} × ${result.Height}; ${slot === 'poster' ? 'posters are 2:3' : 'backdrops are 16:9'}, so it will be cropped to fit.` : null };
        d[slot + 'Upload'] = result.Token; d[slot + 'Mode'] = 'custom';
      } catch (e) { banner = { kind: 'fail', text: await explain(e) }; }
      uploading = null; draw(true);
    };
    const slotUi = (slot, kind) => {
      const mode = d[slot + 'Mode'];
      const Slot = slot[0].toUpperCase() + slot.slice(1);
      const stored = presentation[Slot + 'Custom'];
      const pending = previews[slot];
      const wide = slot === 'backdrop';
      const choose = (v) => {
        d[slot + 'Mode'] = v;
        if (v === 'member' && !d[slot]) { d[slot] = eligible().length ? dash(eligible()[0].ItemId) : ''; }
        touch();
        container.querySelector(`input[name="${slot}Mode"][value="${v}"]`)?.focus();
      };
      const input = h('input', { type: 'file', accept: TYPES.join(','), class: 'foWsSr', tabindex: '-1', 'aria-hidden': 'true', 'data-slot': slot, onchange: (e) => { const f = e.target.files[0]; e.target.value = ''; if (f) { upload(slot, f); } } });
      const url = pending ? pending.url : null; // a stored image is fetched below (token in a header, never in a URL)
      const has = !!(pending || stored);
      const meta = pending ? `${pending.name} · ${pending.w} × ${pending.h} · ${megabytes(pending.bytes)} · not saved yet`
        : stored ? `${stored.Width} × ${stored.Height} · ${megabytes(stored.Bytes)}${stored.Available ? '' : ' · the file is missing or unreadable (automatic artwork is shown)'}` : 'No image chosen yet.';
      const previewImg = (src) => h('img', { class: `foWsPreview ${wide ? 'wide' : 'tall'}`, src, alt: `${kind} preview`, onerror: (e) => e.target.replaceWith(h('div', { class: `foWsPreview empty ${wide ? 'wide' : 'tall'}` }, 'The image could not be loaded')) });
      const storedImg = () => {
        const slotBox = h('div', { class: `foWsPreview empty ${wide ? 'wide' : 'tall'}` }, 'Loading…');
        artworkImage(detail.Id, slot, stored.Version).then((u) => slotBox.replaceWith(u ? previewImg(u) : h('div', { class: `foWsPreview empty ${wide ? 'wide' : 'tall'}` }, 'The image could not be loaded')));
        return slotBox;
      };
      const stop = (e) => { e.preventDefault(); e.stopPropagation(); };
      const zone = h('div', { class: 'foWsDrop', 'data-slot': slot,
        ondragenter: (e) => { stop(e); zone.classList.add('over'); }, ondragover: (e) => { stop(e); zone.classList.add('over'); }, ondragleave: (e) => { stop(e); zone.classList.remove('over'); },
        ondrop: (e) => { stop(e); zone.classList.remove('over'); const f = e.dataTransfer?.files?.[0]; if (f) { upload(slot, f); } } },
        url ? previewImg(url) : (stored?.Available ? storedImg() : h('div', { class: `foWsPreview empty ${wide ? 'wide' : 'tall'}` }, 'No image')),
        h('div', { class: 'foWsDropText' },
          h('p', {}, uploading === slot ? 'Uploading…' : 'Drag an image here, or'),
          h('div', { class: 'foRowActions' },
            h('button', { type: 'button', class: 'emby-button raised', disabled: uploading === slot, 'aria-label': `${has ? 'Replace' : 'Choose'} ${kind.toLowerCase()} image`, onclick: () => input.click() }, has ? 'Replace…' : 'Choose file…'),
            has ? h('button', { type: 'button', class: 'emby-button raised', disabled: uploading === slot, 'aria-label': `Remove ${kind.toLowerCase()} image`,
              onclick: () => { if (previews[slot]) { URL.revokeObjectURL(previews[slot].url); delete previews[slot]; } d[slot + 'Upload'] = ''; d[slot + 'Mode'] = 'auto'; touch(); } }, 'Remove') : null),
          h('p', { class: 'foHint', 'aria-live': 'polite' }, meta),
          h('p', { class: 'foHint' }, `Recommended ${wide ? '16:9 (for example 1920 × 1080)' : '2:3 (for example 1000 × 1500)'}. JPEG, PNG or WebP, up to ${megabytes(MAX_BYTES)}.`),
          pending?.warn ? h('p', { class: 'foWarning' }, pending.warn) : null, input));
      return h('fieldset', { class: 'foWsSlot' }, h('legend', {}, kind),
        h('div', { class: 'foWsModes', role: 'radiogroup', 'aria-label': `${kind} source` },
          [['auto', 'Automatic'], ['member', 'From a franchise member'], ['custom', 'Custom image']].map(([v, t]) =>
            h('label', { class: 'foWsMode' }, h('input', { type: 'radio', name: `${slot}Mode`, value: v, checked: mode === v, onchange: () => choose(v) }), ` ${t}`))),
        mode === 'member' ? picks(slot, kind) : null,
        mode === 'custom' ? zone : null);
    };
    // Viewing modes: which of the franchise page's four modes users can choose. At least one stays enabled and the default is always an enabled mode. Presentation only:
    // it changes what the page offers, not who can see the franchise or play its items.
    const enabled = MODE_LIST.filter(([m]) => !d.hiddenModes.includes(m));
    const setMode = (m, on) => {
      const hidden = MODE_LIST.map(([k]) => k).filter((k) => (k === m ? !on : d.hiddenModes.includes(k)));
      if (hidden.length >= MODE_LIST.length) { return; }
      d.hiddenModes = hidden;
      if (d.defaultMode && hidden.includes(d.defaultMode)) { d.defaultMode = ''; }
      touch();
    };
    const modesCard = h('div', { class: 'foWsCard foModesCard' }, h('h3', {}, 'Viewing mode visibility'),
      h('p', { class: 'foHint' }, 'Choose which ways of browsing users see on this franchise’s page. Hidden modes are only left out of the page: nothing is deleted, remembered choices and layouts are kept, and a mode you show again works as before. This is not an access setting.'),
      h('div', { class: 'foWsModesList', role: 'group', 'aria-label': 'Viewing modes shown to users' }, MODE_LIST.map(([m, label]) => {
        const on = !d.hiddenModes.includes(m);
        return h('label', { class: 'foWsRow' }, h('input', { type: 'checkbox', 'data-mode': m, checked: on, disabled: on && enabled.length === 1, onchange: (e) => setMode(m, e.target.checked) }),
          ` ${label}`, on ? null : h('span', { class: 'foWsChip warn foHiddenChip' }, 'Hidden'));
      })),
      enabled.length === 1 ? h('p', { class: 'foHint' }, 'At least one mode must stay enabled.') : null,
      h('div', { class: 'foFormRow' }, h('label', { for: 'foWsDefaultMode' }, 'Default mode '),
        h('select', { id: 'foWsDefaultMode', class: 'foInput', onchange: (e) => { d.defaultMode = e.target.value; touch(); } },
          h('option', { value: '', selected: !d.defaultMode }, 'Automatic (Seasons when shown)'),
          enabled.map(([m, label]) => h('option', { value: m, selected: d.defaultMode === m }, label)))),
      h('p', { class: 'foHint' }, 'Shown to users who have not chosen a mode yet, or whose remembered mode is hidden.'));
    // Inline episode viewer: in which viewing modes the franchise page offers it (all / seasons = Seasons and Shows only / disabled). Presentation only, like the modes above.
    const VIEWER_LIST = [['all', 'All viewing modes'], ['seasons', 'Seasons and Shows only'], ['disabled', 'Disabled']];
    const viewerCard = h('div', { class: 'foWsCard foViewerCard' }, h('h3', {}, 'Inline episode viewer'),
      h('div', { class: 'foFormRow' }, h('label', { for: 'foWsInlineViewer' }, 'Inline episode viewer '),
        h('select', { id: 'foWsInlineViewer', class: 'foInput', 'aria-describedby': 'foWsInlineViewerHint', onchange: (e) => { d.inlineViewer = e.target.value; touch(); } },
          VIEWER_LIST.map(([v, label]) => h('option', { value: v, selected: d.inlineViewer === v }, label)))),
      h('p', { class: 'foHint', id: 'foWsInlineViewerHint' }, 'Where users can browse episodes inline on the franchise page; elsewhere episodes open on their own page. Nothing is deleted.'));
    if (!general) { return h('div', { class: 'foGeneral' }, h('div', { class: 'foWsCard' }, h('h3', {}, 'Artwork'), h('p', { class: 'foHint' }, 'Automatic, taken from one of this franchise’s own series or movies (it follows the member if its file is renamed or moved), or an image you upload. Uploads are kept by this plugin only; no media, metadata or library artwork is ever written.'),
        slotUi('poster', 'Poster'), slotUi('backdrop', 'Backdrop')), collectionMeta()); }
    return h('div', { class: 'foGeneral' },
      h('div', { class: 'foWsCard' }, nameField(),
        h('details', {}, h('summary', {}, 'Overview, links and sync status'), overview())),
      h('div', { class: 'foWsCard' }, h('h3', {}, 'Description'),
        h('textarea', { class: 'foInput foDescription', rows: 3, maxlength: 4000, 'aria-label': 'Description', oninput: (e) => { d.description = e.target.value; bar(); } }, d.description),
        h('p', { class: 'foHint' }, 'Left empty, the collection’s description is shown when it is matched on TMDB (Appearance tab), otherwise the first member’s own. Stored in this plugin only.')),
      h('div', { class: 'foWsCard' }, h('h3', {}, 'Library listings'),
        h('p', { class: 'foHint' }, 'Where the media lives is not the same as where the franchise card is shown.'),
        h('label', { class: 'foWsRow' }, h('input', { type: 'checkbox', checked: d.showInLibrary, onchange: (e) => { d.showInLibrary = e.target.checked; if (!d.showInLibrary) { d.hideOriginals = false; } touch(); } }), ' Show the franchise card in library listings'),
        h('label', { class: 'foWsRow' }, h('input', { type: 'checkbox', checked: d.hideOriginals, disabled: !d.showInLibrary, onchange: (e) => { d.hideOriginals = e.target.checked; touch(); } }), ' Hide the original entries (presentation only; shown again if the franchise page cannot be reached)'),
        h('div', { class: 'foSwitches foPlacement' }, h('strong', {}, 'Show the card in: '),
          libs.map((l) => h('label', {}, h('input', { type: 'checkbox', checked: d.libs.includes(dash(l.ItemId)), onchange: (e) => { const id = dash(l.ItemId); d.libs = e.target.checked ? [...d.libs, id] : d.libs.filter((x) => x !== id); touch(); } }), ` ${l.Name}`))),
        h('p', { class: 'foHint' }, 'None ticked = automatic: every library that holds a member.'),
        presentation.Warning ? h('p', { class: 'foWarning' }, presentation.Warning) : null,
        h('div', { class: 'foFormRow' }, h('label', { for: 'foWsSort' }, 'Sort name '), h('input', { id: 'foWsSort', class: 'foInput', type: 'text', maxlength: 200, placeholder: detail.Name, value: d.sortName, oninput: (e) => { d.sortName = e.target.value; bar(); } })),
        h('p', { class: 'foHint' }, 'Used for the card’s place in a library sorted by name. Empty = the franchise name.')), modesCard, viewerCard);
  };

  const advanced = () => {
    const s = summary();
    return h('div', {},
      h('div', { class: 'foWsCard' }, h('h3', {}, 'Template'),
        h('p', { class: 'foHint' }, 'Save this franchise’s titles and viewing orders as a template file, to reuse on another server or share with the community. Saved changes only: save or discard your edits first.'),
        h('div', { class: 'foRowActions' }, h('button', { type: 'button', class: 'emby-button raised', onclick: () => { if (anyDirty()) { banner = { kind: 'fail', text: 'Save or discard your changes first: a template is made from the saved franchise.' }; draw(); return; } // Loaded only when used, so the template tools can never stop the franchise list from loading.
  import('./templates.js').then((t) => t.openShare({ franchiseId: selected, name: s.Name })).catch(fail); } }, 'Save as template…'))),
      h('div', { class: 'foWsCard' }, h('h3', {}, 'This franchise'), h('div', { class: 'foRowActions' },
        h('button', { type: 'button', class: 'emby-button raised', onclick: async () => { if (!canEdit()) { return; } try { await api('POST', `${FR}/${selected}/Sync`, undefined, undefined, 'text'); banner = { kind: 'ok', text: 'Collection sync requested.' }; await loadList(); await loadOne(); draw(); } catch (e) { fail(e); } } }, 'Sync this franchise')),
        h('p', { class: 'foHint' }, 'Troubleshooting: franchise id ', h('code', {}, detail.Id), ' · revision ', detail.Revision, ' · collection id ', h('code', {}, detail.CollectionId || 'none'))),
      h('div', { class: 'foWsDanger' }, h('h3', {}, 'Danger zone'),
        h('p', {}, 'Deleting removes this franchise and its collection. Series, movies, watched state and resume positions are not touched.'),
        h('button', { type: 'button', class: 'emby-button raised button-delete', onclick: async () => {
          if (!canEdit()) { return; }
          if (!(await confirmDialog({ title: `Delete “${s.Name}”?`, text: 'Type the franchise name to confirm. A backup of the franchise definition is kept by the plugin.', ok: 'Delete franchise', typed: s.Name }))) { return; }
          try { await api('DELETE', `${FR}/${selected}?deleteCollection=true`, undefined, detail.ETag, 'text'); banner = { kind: 'ok', text: `“${s.Name}” deleted.` }; selected = null; await reload(); } catch (e) { fail(e); }
        } }, 'Delete franchise…')));
  };

  // ---- shell
  const bannerEl = (b, role) => b ? h('div', { class: `foWsBanner ${b.kind}`, role: role || (b.kind === 'fail' || b.kind === 'conflict' ? 'alert' : 'status') }, b.text, ...(b.actions || []).flatMap(([t, fn]) => [' ', h('button', { type: 'button', class: 'emby-button raised', onclick: fn }, t)])) : null;
  const problemEl = () => presentation?.SettingsProblem ? h('div', { class: 'foWsBanner fail', role: 'alert' }, h('b', {}, 'Settings file problem. '), presentation.SettingsProblem, ' ', h('button', { type: 'button', class: 'emby-button raised', onclick: recheck }, 'Recheck')) : null;
  // What still has to be chosen before the draft can be saved (an artwork slot set to a member or an upload that has none yet), or null.
  const missing = () => {
    if (!draft || !presentation) { return null; }
    for (const slot of ['poster', 'backdrop']) {
      if (draft[slot + 'Mode'] === 'custom' && !draft[slot + 'Upload'] && !presentation[slot[0].toUpperCase() + slot.slice(1) + 'Custom']) { return `Choose a ${slot} image, or pick another source for it.`; }
      if (draft[slot + 'Mode'] === 'member' && !draft[slot]) { return `Choose the member the ${slot} comes from.`; }
    }
    return uploading ? 'Uploading…' : null;
  };
  const bar = () => { if (isDirty() && banner?.kind === 'ok') { banner = null; container.querySelector('.foWsBanner.ok')?.remove(); } const el = container.querySelector('.foWsSavebar'); if (el) { el.hidden = !isDirty(); } const t = container.querySelector('.foWsUnsaved'); if (t) { t.hidden = !anyDirty(); } };
  function draw(keepScroll) {
    if (isDirty() && banner?.kind === 'ok') { banner = null; } // an old "Saved." must never sit beside "Unsaved changes"
    const panelScroll = keepScroll ? container.querySelector('.foWsPanel')?.scrollTop || 0 : 0;
    const shown = list.filter((f) => f.Name.toLowerCase().includes(filter.toLowerCase()));
    const nav = h('nav', { class: `foWsNav ${navOpen ? 'open' : ''}`, 'aria-label': 'Franchises' },
      h('input', { type: 'search', class: 'foInput', placeholder: 'Search franchises', 'aria-label': 'Search franchises', value: filter, oninput: (e) => { filter = e.target.value; const pos = e.target.selectionStart; draw(); const i = container.querySelector('.foWsNav input'); i.focus(); i.setSelectionRange(pos, pos); } }),
      h('small', { class: 'foHint' }, `${list.length} franchise${list.length === 1 ? '' : 's'} · A–Z`),
      h('ul', { class: 'foWsList', role: 'listbox', 'aria-label': 'Franchises' }, shown.map((f) => h('li', { role: 'option', tabindex: 0, class: 'foWsItem', 'aria-selected': String(f.Id === selected),
        onclick: () => choose(f.Id), onkeydown: (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); choose(f.Id); } } },
      thumb(f.ImageItemId, f.Name, 44, 62, 'Primary', f.CustomPoster ? [f.Id, 'poster', f.CustomPoster] : null), h('div', {}, h('div', { class: 'foWsName' }, f.Name), h('small', {}, `${f.Sources} source${f.Sources === 1 ? '' : 's'}${f.Movies ? ` · ${f.Movies} film${f.Movies === 1 ? '' : 's'}` : ''}`)),
      h('span', { class: `foWsDot ${f.Status}`, role: 'img', 'aria-label': STATUS[f.Status], title: STATUS[f.Status] })))));
    let work;
    if (!detail) {
      work = h('main', { class: 'foWsWork' }, bannerEl(banner, 'status'), h('p', {}, list.length ? 'Select a franchise.' : 'No franchises yet. Create one above.'));
    } else {
      const s = summary(); const body = { overview: () => settings(true), members, orders: orderTools, appearance: () => settings(), advanced }[tab]();
      work = h('main', { class: 'foWsWork' },
        h('header', { class: 'foWsHead' }, h('h2', {}, s.Name, ' ', h('span', { class: 'foWsChip warn foWsUnsaved', hidden: !anyDirty() }, 'unsaved')), s.Unresolved ? action(`${s.Unresolved} to review`, () => { tab = 'members'; remember(); draw(); }) : h('span', { class: `foWsChip ${s.Status}` }, STATUS[s.Status])),
        h('div', { class: 'foTabs', role: 'tablist' }, TABS.map(([k, t]) => h('button', { type: 'button', class: `foTab ${k === tab ? 'foActive' : ''}`, role: 'tab', id: `foWsTab-${k}`, 'aria-selected': String(k === tab), tabindex: k === tab ? 0 : -1,
          onclick: () => { tab = k; if (banner?.kind === 'ok') { banner = null; } remember(); draw(); },
          onkeydown: (e) => {
            // Arrow keys move between tabs (wrapping); Home and End go to the first and last, as in any tab list.
            const i = TABS.findIndex((x) => x[0] === tab);
            const to = e.key === 'ArrowRight' ? (i + 1) % TABS.length : e.key === 'ArrowLeft' ? (i - 1 + TABS.length) % TABS.length : e.key === 'Home' ? 0 : e.key === 'End' ? TABS.length - 1 : -1;
            if (to >= 0) { e.preventDefault(); tab = TABS[to][0]; remember(); draw(); container.querySelector(`#foWsTab-${tab}`).focus(); }
          } }, t))),
        h('div', { class: 'foWsPanel', role: 'tabpanel', 'aria-labelledby': `foWsTab-${tab}` }, problemEl(), bannerEl(banner), body),
        h('div', { class: 'foWsSavebar', role: 'region', 'aria-label': 'Unsaved changes', hidden: !isDirty() }, h('span', { class: 'foWsChip warn' }, icon('edit'), ' Unsaved settings'), h('span', { class: 'foHint foWsNeeds', role: 'status' }, missing() || ''), h('span', { style: 'flex:1' }),
          h('button', { type: 'button', class: 'emby-button raised', onclick: () => { draft = JSON.parse(base); dropPreviews(); banner = null; draw(); } }, 'Cancel'),
          h('button', { type: 'button', class: 'emby-button raised button-submit', disabled: !!presentation?.SettingsProblem || !!missing(), onclick: save }, 'Save settings')));
    }
    container.replaceChildren(h('button', { type: 'button', class: 'emby-button raised foWsMobile', 'aria-expanded': String(navOpen), onclick: () => { navOpen = !navOpen; draw(); } }, icon('menu'), ` ${detail ? detail.Name : 'Franchises'}`), h('div', { class: 'foWsShell' }, nav, work), live);
    if (keepScroll) { const p = container.querySelector('.foWsPanel'); if (p) { p.scrollTop = panelScroll; } }
  }

  // Unsaved changes are protected when the tab closes (beforeunload) and when a link moves to another dashboard page, which happens without unloading anything.
  // Both guards stop on their own once this workspace is no longer on the page, so a workspace left behind never asks about changes nobody can see.
  const detach = () => { window.removeEventListener('beforeunload', leave); document.removeEventListener('click', guard, true); };
  const leave = (e) => { if (!container.isConnected) { detach(); return; } if (anyDirty()) { e.preventDefault(); e.returnValue = ''; } };
  const guard = async (e) => {
    if (!container.isConnected) { detach(); return; }
    const link = e.target?.closest?.('a[href]');
    if (!anyDirty() || !leavesPage(e, link, location.hash) || link.closest('.foWsModal, dialog')) { return; }
    e.preventDefault(); e.stopImmediatePropagation();
    const name = detail?.Name ? `“${detail.Name}”` : 'this franchise';
    if (await confirmDialog({ title: 'Leave without saving?', text: `You have unsaved changes in ${name}. They are lost if you leave this page.`, ok: 'Leave without saving' })) {
      detach(); link.click();
    }
  };
  window.addEventListener('beforeunload', leave);
  document.addEventListener('click', guard, true);
  container.textContent = 'Loading…';
  await reload();
  return { reload, isDirty: anyDirty, close: () => { detach(); dropOrders(); dropDates(); dropMeta(); }, toast };
}
