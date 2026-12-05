// The unified franchise browser: a page of our own (#/franchise?id=...) drawn over Jellyfin Web's content area, using
// Jellyfin's own item data, images and watched state. All ordering comes from the plugin's API; nothing is computed here.
const PAGE = 50;
const state = { params: null, franchise: null, views: null, source: null, next: null, token: 0 };
let root;
let onResize = null;
let placeTimer = 0;

const api = (path, params) => ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('FranchiseOrganizer/' + path, params), dataType: 'json' });
const TICKS = 10000000;

import { h, toast, artworkImage, loads } from './dom.js';
export { h, toast };

// ---- hash state: the hash is the single source of truth, so Back and reload work
function go(changes, replace) {
  const p = new URLSearchParams(state.params);
  for (const [k, v] of Object.entries(changes)) { v === null || v === undefined ? p.delete(k) : p.set(k, v); }
  const hash = '#/franchise?' + p.toString();
  if (replace) { history.replaceState(null, '', hash); } else { location.hash = hash; } // either way the route watcher shows it
}

// Everything the franchise page started is stopped here: in-flight loads (their token is stale, so their results are dropped),
// the lazy-loading observer, the resize listener and the layout timer. Safe to call at any time, also twice.
export function hide() {
  state.token++;
  state.franchise = null; // data is fetched again on the next visit: views may have changed meanwhile
  state.sentinel?.disconnect();
  state.sentinel = null;
  state.timeline = null;
  if (onResize) { window.removeEventListener('resize', onResize); onResize = null; }
  clearTimeout(placeTimer);
  if (root) { root.remove(); root = null; }
  document.getElementById('foApp')?.remove();
  document.body.classList.remove('foShown');
}

function mount() {
  if (root && root.isConnected) { return root; }
  root = h('div', { class: 'foApp', id: 'foApp' });
  // Colours come from whatever the active theme paints: the first opaque background from the body outwards.
  const opaque = (c) => c && c !== 'transparent' && !/^rgba\(.*,\s*0\)$/.test(c);
  const paint = [document.body, document.querySelector('.backgroundContainer'), document.documentElement].map((e) => e && getComputedStyle(e));
  root.style.setProperty('--fo-bg', paint.find((c) => c && opaque(c.backgroundColor))?.backgroundColor || '#101010');
  root.style.setProperty('--fo-fg', getComputedStyle(document.documentElement).color);
  // Below Jellyfin's header. It may not be laid out yet on a first load, so measure again shortly after.
  const place = () => { const header = document.querySelector('.skinHeader'); const bottom = header ? header.getBoundingClientRect().bottom : 0; if (root) { root.style.top = (bottom > 20 ? bottom : 64) + 'px'; } };
  place();
  placeTimer = setTimeout(place, 800);
  onResize = place;
  window.addEventListener('resize', onResize);
  document.body.append(root);
  document.body.classList.add('foShown');
  return root;
}

export async function show(params) {
  state.params = params;
  const token = ++state.token;
  const app = mount();
  const id = params.get('id');
  try {
    if (!state.franchise || state.franchise.Id !== id) {
      app.replaceChildren(status('loading', 'Loading franchise…'));
      const [franchise, views] = await Promise.all([api('Franchises/' + id), api(`Franchises/${id}/Views`)]);
      if (token !== state.token) { return; }
      state.franchise = franchise;
      state.views = views;
      state.source = await sourceItem(franchise);
      if (token !== state.token) { return; }
    }
    const view = state.views.find((v) => v.Id === params.get('view')) || state.views[0];
    if (!view) { app.replaceChildren(status('empty', 'This franchise has no views.')); return; }
    state.view = view;
    await render(token, view);
  } catch (e) {
    if (token !== state.token) { return; }
    state.franchise = null;
    const gone = e?.status === 404 || e?.status === 403;
    app.replaceChildren(status('error', gone ? 'This franchise is not available to you.' : 'The franchise could not be loaded.', () => show(params)));
  }
}

function status(kind, text, retry) {
  return h('div', { class: 'foStatus foStatus-' + kind, role: kind === 'error' ? 'alert' : 'status' },
    kind === 'loading' ? h('div', { class: 'foSpinner' }) : null, h('p', {}, text),
    retry ? h('button', { is: 'emby-button', class: 'raised emby-button', onclick: retry }, 'Try again') : null);
}

// ---- layout: a native series page. Artwork and overview come from the franchise's collection if it has them,
// otherwise from its first series; nothing is written anywhere.
async function sourceItem(franchise) {
  const user = ApiClient.getCurrentUserId();
  const info = await api('PageInfo/' + franchise.Id).catch(() => null);
  if (!info) { return {}; }
  const one = (id) => (id ? ApiClient.getItem(user, id).catch(() => null) : null);
  const [poster, backdrop] = await Promise.all([one(info.PosterItemId), one(info.BackdropItemId)]);
  // The administrator's uploaded images win when they load; otherwise the item images above are used.
  const [customPoster, customBackdrop] = await Promise.all([
    info.CustomPoster ? artworkImage(franchise.Id, 'poster', info.CustomPoster).then(loads) : null,
    info.CustomBackdrop ? artworkImage(franchise.Id, 'backdrop', info.CustomBackdrop).then(loads) : null]);
  // The first accessible member's own description, never a join of several. A custom description wins.
  const members = info.MemberIds?.length ? (await ApiClient.getItems(user, { Ids: info.MemberIds.join(','), Fields: 'Overview' }).catch(() => ({ Items: [] }))).Items : [];
  const ordered = info.MemberIds.map((id) => members.find((m) => m.Id.replace(/-/g, '') === id.replace(/-/g, ''))).filter(Boolean);
  return {
    customPoster,
    customBackdrop,
    poster: poster?.ImageTags?.Primary ? poster : null,
    backdrop: backdrop?.BackdropImageTags?.length ? backdrop : null,
    overview: info.Description || ordered.find((m) => m.Overview)?.Overview || null,
    rating: ordered.find((m) => m.OfficialRating)?.OfficialRating || null };
}

const MODES = [['flat', 'Seasons'], ['grouped', 'By series'], ['manual', 'Timeline'], ['chronological', 'Chronological']];

function years(items) {
  const ys = items.map((i) => i?.ProductionYear).filter(Boolean);
  if (!ys.length) { return null; }
  const a = Math.min(...ys), z = Math.max(...ys);
  return a === z ? String(a) : `${a} - ${z}`;
}

// Jellyfin's own placeholder: a theme-coloured card background with a Material icon, as native cards without artwork.
const placeholderClass = (name) => 'defaultCardBackground defaultCardBackground' + (1 + ([...String(name)].reduce((n, c) => n + c.charCodeAt(0), 0) % 5));
const placeholderIcon = (icon) => h('span', { class: 'material-icons cardImageIcon foIcon', 'aria-hidden': 'true' }, icon);

function header(view, mode) {
  const src = state.source || {};
  const poster = src.customPoster || (src.poster ? ApiClient.getImageUrl(src.poster.Id, { type: 'Primary', maxHeight: 600, tag: src.poster.ImageTags.Primary, quality: 90 }) : null);
  const backdrop = src.customBackdrop || (src.backdrop ? ApiClient.getImageUrl(src.backdrop.Id, { type: 'Backdrop', maxWidth: 1600, tag: src.backdrop.BackdropImageTags[0], quality: 80 }) : null);
  const choose = (changes) => go({ ...changes, node: null, season: null, from: null });
  return h('div', { class: 'foHero' },
    backdrop ? h('div', { class: 'foBackdrop', style: `background-image:url("${backdrop}")` }) : null,
    h('div', { class: 'foHeroInner' },
      h('div', { class: 'foPoster' + (poster ? '' : ' foNoPoster ' + placeholderClass(state.franchise.Name)), style: poster ? `background-image:url("${poster}")` : null }, poster ? null : placeholderIcon('tv')),
      h('div', { class: 'foInfo foHeroText' },
        h('h1', { class: 'itemName foItemName' }, h('bdi', {}, state.franchise.Name)),
        h('div', { class: 'itemMiscInfo foMeta', id: 'foMeta' }, src.rating ? h('span', { class: 'mediaInfoItem mediaInfoOfficialRating' }, src.rating) : null),
        h('div', { class: 'foActions' },
          h('div', { id: 'foNext', class: 'foNext' }),
          h('label', { class: 'foSelect' }, h('span', {}, 'Show as'),
            h('select', { class: 'emby-select-withcolor foSelectBox', 'aria-label': 'Show as', onchange: (e) => choose({ mode: e.target.value }) },
              MODES.map(([m, label]) => h('option', { value: m, selected: m === mode }, label)))),
          state.views.length > 1 ? h('label', { class: 'foSelect' }, h('span', {}, 'View'),
            h('select', { class: 'emby-select-withcolor foSelectBox', 'aria-label': 'View', onchange: (e) => choose({ view: e.target.value }) },
              state.views.map((v) => h('option', { value: v.Id, selected: v.Id === view.Id }, v.Name)))) : null),
        src.overview ? h('p', { class: 'overview foOverview' }, src.overview) : null)));
}

async function render(token, view) {
  const p = state.params;
  const mode = MODES.some(([m]) => m === p.get('mode')) ? p.get('mode') : 'flat';
  const app = root;
  const body = h('div', { class: 'foBody' });
  const head = header(view, mode);
  if (p.get('node') && mode !== 'manual' && mode !== 'chronological') { head.classList.add('foCompact'); }
  app.replaceChildren(head, body);
  app.scrollTop = 0;
  refreshNext();

  if (mode === 'manual' || mode === 'chronological') { await renderTimeline(token, body, view, mode); }
  else if (p.get('node')) { await renderItems(token, body, view); }
  else { await renderSections(token, body, view, mode === 'flat'); }
}

function meta(parts) {
  const slot = document.getElementById('foMeta');
  if (!slot) { return; }
  for (const old of slot.querySelectorAll('.foMetaItem')) { old.remove(); }
  slot.prepend(...parts.filter(Boolean).map((t) => h('span', { class: 'mediaInfoItem foMetaItem' }, t)));
}

// ---- cards
function imageOf(item, height) {
  if (!item) { return null; }
  const tag = item.ImageTags?.Primary;
  if (tag) { return ApiClient.getImageUrl(item.Id, { type: 'Primary', maxHeight: height, tag, quality: 90 }); }
  if (item.SeriesPrimaryImageTag && item.SeriesId) { return ApiClient.getImageUrl(item.SeriesId, { type: 'Primary', maxHeight: height, tag: item.SeriesPrimaryImageTag, quality: 90 }); }
  return null;
}

const label = (item) => {
  if (!item) { return ''; }
  if (item.Type === 'Episode') { return (item.ParentIndexNumber != null && item.IndexNumber != null ? `S${item.ParentIndexNumber}:E${item.IndexNumber}${item.IndexNumberEnd ? '–' + item.IndexNumberEnd : ''} · ` : '') + item.Name; }
  return item.Name;
};

function progress(item) {
  const ud = item?.UserData;
  if (!ud || ud.Played || !ud.PlaybackPositionTicks || !item.RunTimeTicks) { return null; }
  return Math.min(100, Math.round((ud.PlaybackPositionTicks / item.RunTimeTicks) * 100));
}

function badges(item) {
  const ud = item?.UserData;
  const out = [];
  if (ud?.Played && item.Type !== 'Series' && item.Type !== 'Season') { out.push(h('span', { class: 'foBadge foPlayed', title: 'Watched' }, '✓')); }
  else if (ud?.UnplayedItemCount > 0) { out.push(h('span', { class: 'foBadge foCount', title: ud.UnplayedItemCount + ' unwatched' }, ud.UnplayedItemCount)); }
  return out;
}

function card({ item, title, subtitle, href, onclick, wide, tag, play }) {
  const url = imageOf(item, wide ? 300 : 450);
  const pct = progress(item);
  const media = h('div', { class: 'foImage' + (wide ? ' foWide' : '') + (url ? '' : ' ' + placeholderClass(title || item?.Name || '?')), style: url ? `background-image:url("${url}")` : null },
    url ? null : placeholderIcon(item?.Type === 'Movie' ? 'movie' : item?.Type === 'Episode' ? 'videocam' : 'tv'), badges(item),
    pct !== null ? h('div', { class: 'foProgress', title: pct + '% watched' }, h('div', { style: `width:${pct}%` })) : null,
    tag ? h('span', { class: 'foTag' }, tag) : null);
  const link = h('a', { class: 'foCard', href: href || '#', onclick: onclick ? (e) => { e.preventDefault(); onclick(e); } : null }, media,
    h('div', { class: 'foText' }, h('div', { class: 'foName', title }, title), subtitle ? h('div', { class: 'foSub' }, subtitle) : null));
  return h('div', { class: 'foCell' + (wide ? ' foCellWide' : '') }, link, play ? playButton(play) : null);
}

function playButton(play) {
  return h('button', { class: 'foPlay emby-button', title: play.resume ? 'Resume' : 'Play', 'aria-label': play.resume ? 'Resume' : 'Play', onclick: (e) => { e.stopPropagation(); play.run(); } }, '▶');
}

// ---- playback: through this browser's own Jellyfin session, so the native player, watched state and resume are used
export async function playItems(ids, startTicks) {
  try {
    const sessions = await ApiClient.getSessions({ DeviceId: ApiClient.deviceId() });
    const session = sessions?.[0];
    if (!session) { throw new Error('no session'); }
    await ApiClient.sendPlayCommand(session.Id, { ItemIds: ids.join(','), PlayCommand: 'PlayNow', StartPositionTicks: startTicks || 0 });
  } catch (e) {
    console.warn('[FranchiseOrganizer] play command failed, opening the item instead', e);
    location.hash = '#/details?id=' + ids[0];
  }
}

const resumeTicks = (item) => (progress(item) !== null ? item.UserData.PlaybackPositionTicks : 0);
const playOne = (item) => ({ resume: progress(item) !== null, run: () => playItems([item.Id], resumeTicks(item)) });

// ---- paging with revisions: a 412 means something changed since the first page, so start again from the top
async function paged(path, params, token, onPage) {
  let revision = null;
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      let start = 0, total = Infinity, first = true;
      while (start < total) {
        const page = await api(path, { ...params, startIndex: start, limit: 100, ...(revision ? { ifRevision: revision } : {}) });
        if (token !== state.token) { return; }
        revision = page.Revision || revision;
        total = page.TotalRecordCount;
        onPage(page.Items, first);
        first = false;
        start += 100;
        if (!page.Items.length) { break; }
      }
      return;
    } catch (e) {
      if (e?.status !== 412) { throw e; }
      toast('The franchise changed, so the list was reloaded.');
      revision = null;
    }
  }
  throw new Error('The franchise keeps changing');
}

// ---- sections (grouped series, or flat seasons)
async function renderSections(token, body, view, flat) {
  body.replaceChildren(status('loading', 'Loading…'));
  const grid = h('div', { class: 'foGrid' });
  const all = [];
  await paged(`Franchises/${state.franchise.Id}/Views/${view.Id}/Sections`, { presentation: flat ? 'flat' : 'grouped' }, token, (items, first) => {
    if (first) { grid.replaceChildren(); }
    all.push(...items);
  });
  if (token !== state.token) { return; }
  for (const s of all) { grid.append(sectionCard(s, view)); }
  const seasons = all.filter((s) => s.Kind === 'Season').length;
  const total = all.reduce((n, s) => n + (s.Item?.ChildCount || 0), 0);
  meta([years(all.map((s) => s.Item)), seasons ? `${seasons} season${seasons === 1 ? '' : 's'}` : null, flat && total ? `${total} episodes` : null]);
  body.replaceChildren(all.length ? h('div', { class: 'foSection' }, h('h2', { class: 'sectionTitle foSectionTitle' }, all.every((s) => s.Kind === 'Item') ? (all.every((s) => s.Category === 'Movie') ? 'Movies' : 'Entries') : flat ? 'Seasons' : 'Series'), grid) : status('empty', 'Nothing in this view is available to you.'));
}

const KIND = { Movie: 'Movie', Special: 'Special', Ova: 'OVA', Short: 'Short', Featurette: 'Featurette', Other: 'Other' };

function sectionCard(s, view) {
  const item = s.Item;
  const sub = s.Kind === 'Season' ? item?.SeriesName : s.Kind === 'Group' ? `${s.ItemCount} item${s.ItemCount === 1 ? '' : 's'}` : s.Kind === 'Item' ? KIND[s.Category] : null;
  const title = s.Name || item?.Name || 'Untitled';
  const drill = () => go({ node: s.NodeId, season: s.SeasonNumber ?? null, from: null });
  if (s.Kind === 'Item') {
    return card({ item, title, subtitle: sub, href: '#/details?id=' + item.Id, tag: KIND[s.Category], play: item ? playOne(item) : null });
  }
  return card({ item, title: s.Number != null && s.Kind === 'Season' && s.Number !== item?.IndexNumber ? `${title}` : title, subtitle: sub, onclick: drill, href: '#/franchise?' + state.params });
}

// ---- items of one section: seasons of a series, episodes of a season, a group's items
async function renderItems(token, body, view) {
  const node = state.params.get('node');
  const season = state.params.get('season');
  body.replaceChildren(status('loading', 'Loading…'));
  const list = [];
  await paged(`Franchises/${state.franchise.Id}/Views/${view.Id}/Sections/${node}/Items`, season !== null ? { season } : {}, token, (items) => list.push(...items));
  if (token !== state.token) { return; }
  if (!list.length) { body.replaceChildren(status('empty', 'Nothing here is available to you.')); return; }
  const up = h('button', { class: 'foCrumb emby-button', onclick: () => history.back() }, '‹ Back');
  const seasons = list.every((i) => i.Type === 'Season' || i.Type === 'Series');
  if (seasons) {
    body.replaceChildren(up, h('div', { class: 'foGrid' }, list.map((i) => card({
      item: i, title: i.Name, subtitle: i.SeriesName,
      onclick: () => (i.IndexNumber != null ? go({ node, season: i.IndexNumber }) : (location.hash = '#/details?id=' + i.Id)), href: '#/details?id=' + i.Id }))));
    return;
  }
  const ids = list.map((i) => i.Id);
  body.replaceChildren(up, h('div', { class: 'foEpisodes' }, list.map((i, n) => episodeRow(i, ids, n))));
}

// An episode as a native-style list entry: thumbnail with progress, number and title, runtime, play.
function episodeRow(i, ids, n) {
  const minutes = i.RunTimeTicks && i.RunTimeTicks >= 30 * TICKS ? Math.max(1, Math.round(i.RunTimeTicks / TICKS / 60)) + ' min' : null;
  const thumb = card({ item: i, title: '', wide: true, href: '#/details?id=' + i.Id }).querySelector('.foImage');
  return h('div', { class: 'listItem foEpisode' },
    h('a', { class: 'foThumb', href: '#/details?id=' + i.Id, 'aria-label': i.Name }, thumb),
    h('div', { class: 'listItemBody foInfo' },
      h('a', { class: 'foName listItemBodyText', href: '#/details?id=' + i.Id }, label(i)),
      h('div', { class: 'foSub' }, [i.Type === 'Episode' ? null : i.Type, minutes, i.UserData?.Played ? '✓ watched' : null].filter(Boolean).join(' · ')),
      i.Overview ? h('div', { class: 'foOverviewLine' }, i.Overview) : null),
    playButton({ resume: progress(i) !== null, run: () => playItems(ids.slice(n), resumeTicks(i)) }));
}

// ---- timelines
async function renderTimeline(token, body, view, order) {
  const franchise = state.franchise.Id;
  const base = `Franchises/${franchise}/Views/${view.Id}/Timeline`;
  const list = h('div', { class: 'foList' });
  const foot = h('div', { class: 'foFoot' });
  body.replaceChildren(status('loading', 'Loading timeline…'));
  let from = Math.max(0, parseInt(state.params.get('from') || '0', 10) || 0);
  let top = from, next = from, total = Infinity, revision = null, busy = false;

  async function load(start, prepend) {
    for (let attempt = 0; attempt < 3; attempt++) {
      try {
        const page = await api(base, { order, startIndex: start, limit: PAGE, ...(revision ? { ifRevision: revision } : {}) });
        if (token !== state.token) { return null; }
        revision = page.Revision || revision;
        total = page.TotalRecordCount;
        return page;
      } catch (e) {
        if (e?.status !== 412) { throw e; }
        // Stale: the franchise or the library changed. Keep nothing from before and restart this window.
        toast('The franchise changed, so the timeline was reloaded.');
        revision = null; list.replaceChildren(); top = from; next = from; start = from; prepend = false;
      }
    }
    throw new Error('The timeline keeps changing');
  }

  const rows = (items, ids) => items.map((e) => timelineRow(e, ids));
  async function more() {
    if (busy || next >= total) { return; }
    busy = true;
    try {
      const page = await load(next, false);
      if (!page) { return; }
      list.append(...rows(page.Items, null));
      next = page.StartIndex + PAGE;
      // Entries the user cannot see are not counted, so a short page that ends the list also ends the loop.
      if (!page.Items.length) { next = total; }
      updateFoot();
    } catch (e) { foot.replaceChildren(status('error', 'Could not load more.', () => { busy = false; more(); })); }
    finally { busy = false; }
  }
  async function earlier() {
    const start = Math.max(0, top - PAGE);
    const page = await load(start, true);
    if (!page) { return; }
    list.prepend(...rows(page.Items, null));
    top = start;
    updateFoot();
  }
  function updateFoot() {
    foot.replaceChildren(
      next < total ? h('button', { class: 'emby-button raised foMore', onclick: more }, `Load more (${Math.min(next, total)} of ${total})`) : h('div', { class: 'foEnd' }, `${total} entries`));
    head.replaceChildren(top > 0 ? h('button', { class: 'emby-button raised foMore', onclick: earlier }, 'Show earlier entries') : '');
  }
  const head = h('div', { class: 'foFoot' });

  const first = await load(from, false);
  if (!first) { return; }
  if (!first.Items.length && total === 0) { body.replaceChildren(status('empty', 'Nothing in this timeline is available to you.')); return; }
  list.append(...rows(first.Items, null));
  next = first.StartIndex + PAGE;
  body.replaceChildren(h('div', { class: 'foNote' }, order === 'chronological' ? 'In date order. Entries without a date come last.' : 'In the order this view sets.'), head, list, foot);
  updateFoot();
  const sentinel = new IntersectionObserver((hits) => { if (hits.some((x) => x.isIntersecting)) { more(); } }, { rootMargin: '600px' });
  sentinel.observe(foot);
  state.sentinel?.disconnect();
  state.sentinel = sentinel;
  state.timeline = { base, order, revision: () => revision, reveal: async (index) => { if (index < top || index >= next) { go({ from: Math.max(0, index - 5) }); } else { list.children[index - top]?.scrollIntoView({ block: 'center' }); } } };
}

function timelineRow(e) {
  const item = e.Item;
  const when = e.Date ? new Date(e.Date).toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' }) : null;
  const source = { Inherited: 'date taken from neighbouring episodes', Override: 'date set by an administrator', None: '' }[e.DateSource];
  const row = h('div', { class: 'foRow', 'data-index': e.Index },
    h('div', { class: 'foIndex' }, e.Index + 1),
    h('a', { class: 'foThumb', href: '#/details?id=' + item.Id }, card({ item, title: '', wide: true, href: '#/details?id=' + item.Id }).querySelector('.foImage')),
    h('div', { class: 'foInfo' },
      h('a', { class: 'foName', href: '#/details?id=' + item.Id }, label(item)),
      h('div', { class: 'foSub' }, [item.SeriesName || (e.Category ? KIND[e.Category] : item.Type), when ? ' · ' + when : '', source ? h('span', { class: 'foSource', title: source }, e.DateSource === 'Override' ? ' (set)' : e.DateSource === 'Inherited' ? ' (inherited)' : '') : ''])),
    playButton({ resume: progress(item) !== null, run: () => playFrom(e) }));
  return row;
}

// Plays an entry and queues the next ones in the same timeline.
async function playFrom(entry) {
  const order = state.params.get('mode') === 'chronological' ? 'chronological' : 'manual';
  try {
    const page = await api(`Franchises/${state.franchise.Id}/Views/${state.view.Id}/Timeline`, { order, startIndex: entry.Index, limit: 50 });
    await playItems(page.Items.map((x) => x.Item.Id), resumeTicks(page.Items[0].Item));
  } catch (e) { playItems([entry.Item.Id], resumeTicks(entry.Item)); }
}

// ---- "next up" in the franchise, from the existing API: the Play / Resume button of the page
export async function refreshNext() {
  const slot = document.getElementById('foNext');
  if (!slot || !state.franchise || !state.view) { return; }
  const order = state.params.get('mode') === 'chronological' ? 'chronological' : 'manual';
  try {
    const next = await ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl(`FranchiseOrganizer/Franchises/${state.franchise.Id}/Views/${state.view.Id}/Timeline/Next`, { order }), dataType: 'json' });
    if (!next || !next.Item) { slot.replaceChildren(h('span', { class: 'foSub' }, 'All watched')); return; }
    state.next = next;
    const resume = progress(next.Item) !== null;
    slot.replaceChildren(
      h('button', { class: 'raised button-submit emby-button foPlayButton', title: resume ? 'Resume' : 'Play the next unwatched entry', onclick: () => playFrom(next) }, '▶ ', resume ? 'Resume' : 'Play'),
      h('span', { class: 'foSub foNextInfo' }, label(next.Item)));
  } catch (e) { slot.replaceChildren(); }
}
