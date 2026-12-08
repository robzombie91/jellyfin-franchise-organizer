// The unified franchise browser: a page of our own (#/franchise?id=...) drawn over Jellyfin Web's content area, using
// Jellyfin's own item data, images and watched state. All ordering comes from the plugin's API; nothing is computed here.
const PAGE = 50;
// The user's saved choice of viewing order and mode (server side, per user and franchise). Written only when the user chooses; see prefs.js.
// The server refuses a write or a reset that is based on an old revision with 409 and the current state in the body; prefs.js adopts that state and does not retry.
const prefsRequest = (method, path, body) => ApiClient.ajax({ type: method, url: ApiClient.getUrl(path), dataType: 'json', contentType: 'application/json', data: body === undefined ? undefined : JSON.stringify(body) })
  .catch(async (e) => {
    if (e?.status !== 409) { throw e; }
    let current = null;
    try { current = await e.json(); } catch { /* prefs.js asks the server instead */ }
    throw Object.assign(new Error('The saved view was changed elsewhere.'), { status: 409, state: current });
  });
// Another window or device saved a choice first: what is saved is now what the server says. What is on screen is left as the user chose it; the next visit shows the saved choice.
const prefsClient = createPrefs(prefsRequest, { onConflict: (id, current) => {
  if (state.franchise?.Id !== id) { return; }
  state.saved = savedFrom(current);
  toast('Your saved view was changed in another window or on another device, and that choice was kept. Choose again to replace it.');
} });
// What the server holds for the user and franchise, as the page keeps it: the order and mode, and (0.6.1.0) the layout per mode and the inline browser's entry per mode.
const savedFrom = (c) => (c && (c.viewId || c.mode || c.layouts || c.entries) ? { viewId: c.viewId, mode: c.mode, stale: c.stale, layouts: c.layouts, entries: c.entries } : null);
// List or grid for each mode. Defaults keep what 0.6.0.0 showed: cards in the inline browsers, rows in the timelines.
const LAYOUT_DEFAULT = { flat: 'grid', grouped: 'grid', manual: 'list', chronological: 'list' };
// Layouts a surface offers: List, Grid or Carousel everywhere (timelines, the shelf of a movie-only franchise and, since 0.7.0.0, the inline episode browsers).
const WIDE = ['list', 'grid', 'carousel'];
// The inline episode browser's layout is remembered apart from the timeline's, under "inline.<mode>" (0.7.0.0). Before that, Seasons and By series kept it under the mode
// itself, where "grid" meant the sideways row (now Carousel), and Timeline and Chronological always showed the row: those are the defaults until the user chooses again.
const inlineLayoutOf = (mode) => {
  const v = state.saved?.layouts?.['inline.' + mode];
  if (WIDE.includes(v)) { return v; }
  return (mode === 'flat' || mode === 'grouped') && state.saved?.layouts?.[mode] === 'list' ? 'list' : 'carousel';
};
const layoutOf = (mode, choices = WIDE) => {
  const pick = (v) => (choices.includes(v) ? v : v === 'grid' && choices.includes('carousel') ? 'carousel' : null);
  return pick(state.saved?.layouts?.[mode]) || pick(LAYOUT_DEFAULT[mode]) || choices[0];
};
const state = { saved: null, mode: 'flat', params: null, franchise: null, views: null, source: null, next: null, nextFor: null, browser: null, token: 0 };
// Only a return (Back/Forward, which is how the player and an item page give the page back) restores the remembered season and scroll; any new navigation, also to a
// link or a hash written by script, opens the Next Up season. popstate cannot tell them apart (a link click and a hash write fire it too), so the Navigation API's
// navigation type is used; a browser without it falls back to "a popstate just happened".
let navType = null;
let popAt = 0;
if (window.navigation?.addEventListener) { window.navigation.addEventListener('navigate', (e) => { navType = e.navigationType; }); } else { window.addEventListener('popstate', () => { popAt = Date.now(); }); }
let root;
let onResize = null;
let placeTimer = 0;

const api = (path, params) => ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('FranchiseOrganizer/' + path, params), dataType: 'json' });
const TICKS = 10000000;

import { h, toast, icon, plural, artworkImage, sweepArtwork, loads, formatDay } from './dom.js';
let sweepTimer = 0; const FRESH_SWEEP = 20000;
import { createEpisodeBrowser } from './episodes.js';
import { readState, writeState, isStandalone, episodeNumber } from './seasons.js';
import { createPrefs, effective } from './prefs.js';
import * as Nav from './navigate.js';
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
  remember();
  state.browser?.destroy();
  state.browser = null;
  state.next = null; state.nextFor = null;
  state.token++;
  state.franchise = null; // data is fetched again on the next visit: views may have changed meanwhile
  state.sentinel?.disconnect();
  state.sentinel = null;
  state.lazy?.disconnect();
  state.lazy = null;
  state.timeline = null;
  clearTimeout(sweepTimer); sweepTimer = setTimeout(() => sweepArtwork(0), FRESH_SWEEP); // the page's uploaded artwork, once nothing shows it any more
  if (onResize) { window.removeEventListener('resize', onResize); onResize = null; }
  clearTimeout(placeTimer);
  if (root) { root.remove(); root = null; }
  document.getElementById('foApp')?.remove();
  document.body.classList.remove('foShown');
}

// What is kept for coming back (from the player, or Back): the selected season, the row's and the page's scroll position. Session only; never sent anywhere.
function remember() {
  state.timeline?.save?.();
  if (!state.franchise || !state.view || !root || !state.browser) { return; }
  writeState(sessionStorage, state.franchise.Id, state.browserPage, { key: state.browser.key(), left: state.browser.left(), top: root.scrollTop });
}

// The session-state key of a page's inline browser: the Seasons page keeps the key it always had, By series its own.
const pageKey = (view, mode) => (mode === 'flat' ? view.Id : `${view.Id}.${mode}`);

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

// Jellyfin's router does not know the #/franchise route and titles the browser tab "Page not found" there. While the franchise page is shown the tab carries the franchise's
// name (set after Jellyfin's own title, which it sets when the route mounts); Jellyfin sets its own title again whenever it navigates to another page.
function titleTab() {
  const name = state.franchise?.Name;
  if (name && root) { document.title = name; }
}

export async function show(params) {
  state.params = params;
  state.returning = window.navigation?.addEventListener ? navType === 'traverse' : Date.now() - popAt < 3000;
  const token = ++state.token;
  const app = mount();
  const id = params.get('id');
  try {
    if (!state.franchise || state.franchise.Id !== id) {
      app.replaceChildren(status('loading', 'Loading franchise…'));
      const [franchise, views, saved] = await Promise.all([api('Franchises/' + id), api(`Franchises/${id}/Views`), prefsClient.load(id)]);
      if (token !== state.token) { return; }
      state.franchise = franchise;
      state.views = views;
      state.saved = saved;
      if (saved?.stale) { // the saved order was deleted: clear what is left of it, keep the saved mode
        const keep = { mode: saved.mode, layouts: saved.layouts, entries: saved.entries };
        const any = keep.mode || keep.layouts || keep.entries;
        state.saved = any ? { viewId: null, stale: false, ...keep } : null;
        prefsClient.reset(id).then((r) => r.ok && any && prefsClient.save(id, keep));
      }
      state.source = await sourceItem(franchise);
      if (token !== state.token) { return; }
    }
    titleTab();
    const chosen = effective({ views: state.views, params, saved: state.saved, modes: shownModes().map(([m]) => m), fallbackMode: fallbackMode() });
    const view = chosen.view;
    state.mode = chosen.mode;
    if (!view) { app.replaceChildren(status('empty', 'This franchise has no views.')); return; }
    state.view = view;
    await render(token, view);
    if (token === state.token) { titleTab(); setTimeout(() => token === state.token && titleTab(), 600); }
  } catch (e) {
    if (token !== state.token) { return; }
    state.franchise = null;
    const gone = e?.status === 404 || e?.status === 403;
    app.replaceChildren(status('error', gone ? 'This franchise is not available to you.' : 'The franchise could not be loaded.', () => show(params)));
  }
}

// "Reset saved view": the user's own choice for this franchise is forgotten and the franchise's default is shown.
async function resetSaved() {
  const id = state.franchise?.Id;
  if (!id) { return; }
  const result = await prefsClient.reset(id);
  if (result.conflict) { // someone else chose after this page last read it: nothing was reset; show what is saved now
    state.saved = savedFrom(result.state);
    toast('Your saved view was changed in another window or on another device, so it was not reset. Reset again to forget the current choice.');
    show(state.params);
    return;
  }
  if (!result.ok) { toast('Your saved view could not be reset.'); return; }
  state.saved = null;
  const before = location.hash;
  go({ view: null, mode: null, node: null, season: null, from: null });
  if (location.hash === before) { show(state.params); }
  toast('Saved view reset. Showing the default view.');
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
  const members = info.MemberIds?.length ? (await ApiClient.getItems(user, { Ids: info.MemberIds.join(','), Fields: 'Overview,Genres' }).catch(() => ({ Items: [] }))).Items : [];
  const ordered = info.MemberIds.map((id) => members.find((m) => m.Id.replace(/-/g, '') === id.replace(/-/g, ''))).filter(Boolean);
  return {
    customPoster,
    customBackdrop,
    poster: poster?.ImageTags?.Primary ? poster : null,
    backdrop: backdrop?.BackdropImageTags?.length ? backdrop : null,
    overview: info.Description || ordered.find((m) => m.Overview)?.Overview || null,
    rating: ordered.find((m) => m.OfficialRating)?.OfficialRating || null,
    genres: [...new Set(ordered.flatMap((m) => m.Genres || []))].slice(0, 4) };
}

const MODES = [['flat', 'Seasons'], ['grouped', 'By series'], ['manual', 'Timeline'], ['chronological', 'Chronological']];

// The modes an administrator left enabled for this franchise (Appearance > Viewing modes; a presentation choice, not access control). A remembered mode that is hidden is neither used
// nor forgotten (it applies again if the mode is shown again); the page then opens in the configured default, else the first shown mode. The server never lets all four be hidden.
function shownModes() {
  const hidden = state.franchise?.HiddenModes || [];
  const shown = MODES.filter(([m]) => !hidden.includes(m));
  return shown.length ? shown : MODES;
}
function fallbackMode() {
  const shown = shownModes().map(([m]) => m);
  const wanted = state.franchise?.DefaultMode;
  return wanted && shown.includes(wanted) ? wanted : shown.includes('flat') ? 'flat' : shown[0];
}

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
  // A choice made by the user is remembered (and only that: what the page picks by itself is not).
  const choose = (changes) => {
    const fresh = { ...(changes.view ? { viewId: changes.view } : {}), ...(changes.mode ? { mode: changes.mode } : {}) };
    if (Object.keys(fresh).length) { state.saved = { viewId: null, mode: null, ...(state.saved || {}), ...fresh }; prefsClient.save(state.franchise.Id, fresh); }
    go({ ...changes, node: null, season: null, from: null });
  };
  const overview = src.overview ? h('p', { class: 'overview foOverview foClamp', id: 'foOverview' }, src.overview) : null;
  const more = overview && src.overview.length > 260 ? h('button', { type: 'button', class: 'foLink emby-button', 'aria-expanded': 'false', 'aria-controls': 'foOverview',
    onclick: (e) => { const open = overview.classList.toggle('foClamp') === false; e.target.textContent = open ? 'Show less' : 'Show more'; e.target.setAttribute('aria-expanded', String(open)); } }, 'Show more') : null;
  return h('div', { class: 'foHero' },
    backdrop ? h('div', { class: 'foBackdrop', style: `background-image:url("${backdrop}")` }) : null,
    h('div', { class: 'foHeroInner' },
      h('div', { class: 'foPoster' + (poster ? '' : ' foNoPoster ' + placeholderClass(state.franchise.Name)), style: poster ? `background-image:url("${poster}")` : null }, poster ? null : placeholderIcon('tv')),
      h('div', { class: 'foInfo foHeroText' },
        h('h1', { class: 'itemName foItemName' }, h('bdi', {}, state.franchise.Name)),
        h('div', { class: 'itemMiscInfo foMeta', id: 'foMeta' }, src.rating ? h('span', { class: 'mediaInfoItem mediaInfoOfficialRating' }, src.rating) : null,
          src.genres?.length ? h('span', { class: 'mediaInfoItem foGenres' }, src.genres.join(', ')) : null),
        h('div', { class: 'foActions' }, h('div', { id: 'foNext', class: 'foNext' })),
        h('div', { class: 'foModes', role: 'group', 'aria-label': 'Show as' },
          shownModes().length > 1 ? shownModes().map(([m, label]) => h('button', { type: 'button', class: 'foMode emby-button' + (m === mode ? ' foOn' : ''), 'aria-pressed': String(m === mode), onclick: () => m !== mode && choose({ mode: m }) }, label)) : null,
          state.views.length > 1 ? h('label', { class: 'foSelect' }, h('span', {}, 'View'),
            h('select', { class: 'emby-select-withcolor foSelectBox', 'aria-label': 'View', onchange: (e) => choose({ view: e.target.value }) },
              state.views.map((v) => h('option', { value: v.Id, selected: v.Id === view.Id }, v.Name)))) : null,
          state.saved ? h('button', { type: 'button', class: 'foLink emby-button foReset', title: 'Forget the view and mode you chose for this franchise and show its default', onclick: resetSaved }, 'Reset saved view') : null),
        overview, more)));
}

async function render(token, view) {
  remember(); // before the old content goes: the season and scroll positions of the page being left
  const p = state.params;
  const mode = state.mode;
  const app = root;
  const body = h('div', { class: 'foBody' });
  const head = header(view, mode);
  if (p.get('node') && mode !== 'manual' && mode !== 'chronological') { head.classList.add('foCompact'); }
  app.replaceChildren(head, body);
  const back = !state.browser && state.returning && (mode === 'flat' || mode === 'grouped') && !p.get('node') ? readState(sessionStorage, state.franchise.Id, pageKey(view, mode)) : null;
  app.scrollTop = 0; // a remembered vertical position is applied once the content exists (renderFlat); before that the page is only "Loading…" and could not scroll
  state.browser?.destroy(); state.browser = null;
  state.sentinel?.disconnect(); state.sentinel = null; state.timeline = null; // a timeline's observers, when this render shows another mode
  state.lazy?.disconnect(); state.lazy = null;
  refreshNext();

  if (mode === 'manual' || mode === 'chronological') { await renderTimeline(token, body, view, mode); }
  else if (!p.get('node') && mode === 'flat') { await renderFlat(token, body, view, back); }
  else if (p.get('node')) { await renderItems(token, body, view); }
  else { await renderSections(token, body, view, back); }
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
  if (ud?.Played && item.Type !== 'Series' && item.Type !== 'Season') { out.push(h('span', { class: 'foBadge foPlayed', title: 'Watched' }, icon('check'), h('span', { class: 'foSr' }, 'Watched'))); }
  else if (ud?.UnplayedItemCount > 0) { out.push(h('span', { class: 'foBadge foCount', title: ud.UnplayedItemCount + ' unwatched' }, ud.UnplayedItemCount)); }
  return out;
}

// Artwork that is a poster (2:3): films, series, collections, seasons. In a 16:9 frame (timeline cards and rows, where films stand between episodes) it is shown whole,
// at its own proportions, never cropped or stretched; the frame keeps every card the same size, so the sequence and the play buttons line up.
const POSTER_TYPES = new Set(['Movie', 'Series', 'BoxSet', 'Season', 'Trailer']);
const isPoster = (item) => POSTER_TYPES.has(item?.Type);

function card({ item, title, subtitle, href, onclick, wide, tag, play }) {
  const fit = wide && isPoster(item);
  const url = imageOf(item, fit ? 450 : wide ? 300 : 450);
  const pct = progress(item);
  const media = h('div', { class: 'foImage' + (wide ? ' foWide' : '') + (fit ? ' foPosterFit' : '') + (url ? '' : ' ' + placeholderClass(title || item?.Name || '?')), style: url ? `background-image:url("${url}")` : null },
    url ? null : placeholderIcon(item?.Type === 'Movie' ? 'movie' : item?.Type === 'Episode' ? 'videocam' : 'tv'), badges(item),
    pct !== null ? h('div', { class: 'foProgress', title: pct + '% watched' }, h('div', { style: `width:${pct}%` })) : null,
    tag ? h('span', { class: 'foTag' }, tag) : null);
  const link = h('a', { class: 'foCard', href: href || '#', onclick: onclick ? (e) => { e.preventDefault(); onclick(e); } : null }, media,
    h('div', { class: 'foText' }, h('div', { class: 'foName', title }, title), subtitle ? h('div', { class: 'foSub' }, subtitle) : null));
  return h('div', { class: 'foCell' + (wide ? ' foCellWide' : '') }, link, play ? playButton(play) : null);
}

// The accessible name says what plays ("Play S1:E3 · Title"), as on the inline cards; the tooltip stays short.
function playButton(play) {
  const verb = play.resume ? 'Resume' : 'Play';
  return h('button', { type: 'button', class: 'foPlay emby-button', title: verb, 'aria-label': play.name ? `${verb} ${play.name}` : verb, onclick: (e) => { e.stopPropagation(); play.run(); } }, icon('play_arrow'));
}

// ---- playback: through this browser's own Jellyfin session, so the native player, watched state and resume are used
export async function playItems(ids, startTicks) {
  if (!ids?.length || !ids[0]) { toast('Nothing to play.'); return; }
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
const playOne = (item) => ({ resume: progress(item) !== null, name: label(item), run: () => playItems([item.Id], resumeTicks(item)) });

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

// ---- layout control: List and Grid, compact, for one viewing mode. A choice is applied at once (no request) and remembered by the server for this user, franchise and mode.
const LAYOUT_DEFS = [['list', 'view_list', 'List layout'], ['grid', 'grid_view', 'Grid layout'], ['carousel', 'view_carousel', 'Carousel layout']];
function layoutControl(mode, onChange, choices = WIDE, current = layoutOf(mode, choices)) {
  const defs = LAYOUT_DEFS.filter(([l]) => choices.includes(l));
  const buttons = defs.map(([l, ic, text]) => h('button', { type: 'button', class: 'foLayoutBtn emby-button' + (l === current ? ' foOn' : ''), 'aria-pressed': String(l === current), 'aria-label': text, title: text, onclick: () => pick(l) }, icon(ic)));
  function pick(l) {
    if (l === current) { return; }
    current = l;
    buttons.forEach((b, n) => { const on = defs[n][0] === l; b.classList.toggle('foOn', on); b.setAttribute('aria-pressed', String(on)); });
    state.saved = { viewId: null, mode: null, ...(state.saved || {}), layouts: { ...(state.saved?.layouts || {}), [mode]: l } };
    prefsClient.save(state.franchise.Id, { layouts: { [mode]: l } });
    onChange(l);
  }
  return h('div', { class: 'foLayoutControl', role: 'group', 'aria-label': mode.startsWith('inline.') ? 'Episode layout' : 'Layout' }, buttons);
}

// The inline episode browser of a mode (Seasons or By series), fed by the flat sections. Where it opens: the position remembered for a return, else the entry this user
// last chose here (saved on the server), else the entry holding Next Up.
// In Timeline and Chronological (`beside`), the same browser sits above the timeline as a companion: a series selector when there is more than one series, its own List/Grid/
// Carousel control (remembered apart from the timeline's), the season remembered under the timeline's mode. It never changes the timeline.
function inlineBrowser(token, view, mode, sections, next, back, beside = false) {
  const chosen = state.saved?.entries?.[mode];
  let browser = null;
  const control = layoutControl('inline.' + mode, (l) => browser?.setLayout(l), WIDE, inlineLayoutOf(mode));
  const manySeries = new Set(sections.filter((s) => s.Kind === 'Season').map((s) => s.NodeId)).size > 1;
  browser = createEpisodeBrowser({
    franchiseId: state.franchise.Id, viewId: view.Id, sections, next, mode: beside ? (manySeries ? 'grouped' : 'flat') : mode,
    layout: inlineLayoutOf(mode), layoutControl: control, scroller: () => root, wantTop: back?.top || 0,
    saved: back || (chosen ? { key: chosen, left: 0, top: 0 } : null),
    load: (path, params) => api(path, params), play: (ids, ticks) => playItems(ids, ticks),
    isLive: () => token === state.token,
    onSelect: (key) => { state.saved = { viewId: null, mode: null, ...(state.saved || {}), entries: { ...(state.saved?.entries || {}), [mode]: key } }; prefsClient.save(state.franchise.Id, { entries: { [mode]: key } }); },
    onScroll: () => {}, onError: (text) => toast(text), openItem: (id) => { location.hash = '#/details?id=' + id; },
    // The page's height changes when the cards arrive; a remembered vertical position is applied after that, not before.
    onReady: () => { if (back?.top) { restoreTop(token, back.top); } } });
  if (browser) { state.browser = browser; state.browserPage = pageKey(view, mode); }
  return browser;
}

// The sideways-scroll arrows of a carousel (hidden in the other layouts, and on touch screens by the stylesheet).
function scrollTools(target) {
  const by = (dir) => target.scrollBy({ left: dir * Math.max(200, target.clientWidth * 0.85), behavior: window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
  const btn = (cls, name, ic, dir) => h('button', { type: 'button', class: `foScroll ${cls} emby-button`, 'aria-label': name, onclick: () => by(dir) }, icon(ic));
  const el = h('div', { class: 'foScrollBar' }, btn('foScrollPrev', 'Scroll left', 'chevron_left', -1), btn('foScrollNext', 'Scroll right', 'chevron_right', 1));
  el.hidden = true;
  return { el, show: (on) => { el.hidden = !on; } };
}

// A film in the List layout of a shelf (the same artwork, name, kind and Play as the cards).
function shelfRow(s, n) {
  const item = s.Item; const href = '#/details?id=' + item.Id;
  return h('div', { class: 'foRow', 'data-index': n },
    h('div', { class: 'foIndex' }, n + 1),
    h('a', { class: 'foThumb', href }, card({ item, title: '', wide: true, href }).querySelector('.foImage')),
    h('div', { class: 'foInfo' }, h('a', { class: 'foName', href }, s.Name || item.Name || 'Untitled'), h('div', { class: 'foSub' }, KIND[s.Category] || '')),
    playButton(playOne(item)));
}

// The shelf of a franchise that has no inline episode browser (only films and specials): Grid (posters), List or Carousel, remembered per mode like every other layout.
function shelfSection(mode, title, sections, view) {
  let layout = layoutOf(mode);
  const box = h('div', {});
  const tools = scrollTools(box);
  const control = layoutControl(mode, (l) => { layout = l; draw(); });
  function draw() {
    box.className = layout === 'list' ? 'foShelfList' : layout === 'carousel' ? 'foGrid foShelfCarousel' : 'foGrid';
    box.replaceChildren(...sections.map((s, n) => (layout === 'list' ? shelfRow(s, n) : sectionCard(s, view))));
    tools.show(layout === 'carousel');
  }
  draw();
  return h('div', { class: 'foSection' }, h('div', { class: 'foNoteRow' }, h('h2', { class: 'sectionTitle foSectionTitle' }, title), h('div', { class: 'foBrowserTools' }, control, tools.el)), box);
}

// ---- By series: the inline episode browser (series selector, then that series' seasons), then the series as cards (the way to a series' seasons page)
async function renderSections(token, body, view, back) {
  body.replaceChildren(status('loading', 'Loading…'));
  const grid = h('div', { class: 'foGrid' });
  const all = [];
  const flatAll = [];
  const nextEntry = nextFor(view, 'manual');
  const base = `Franchises/${state.franchise.Id}/Views/${view.Id}/Sections`;
  await Promise.all([
    paged(base, { presentation: 'grouped' }, token, (items, first) => { if (first) { grid.replaceChildren(); } all.push(...items); }),
    paged(base, { presentation: 'flat' }, token, (items) => flatAll.push(...items))]);
  const next = await nextEntry.catch(() => null);
  if (token !== state.token) { return; }
  for (const s of all) { grid.append(sectionCard(s, view)); }
  const seasons = flatAll.filter((s) => s.Kind === 'Season').length;
  meta([years(all.map((s) => s.Item)), seasons ? `${seasons} season${seasons === 1 ? '' : 's'}` : null]);
  if (!all.length) { body.replaceChildren(status('empty', 'Nothing in this view is available to you.')); return; }
  const parts = [];
  const browser = inlineBrowser(token, view, 'grouped', flatAll, next, back);
  if (browser) { parts.push(h('div', { class: 'foSection' }, h('h2', { class: 'sectionTitle foSectionTitle' }, 'Episodes'), browser.el)); }
  const only = all.every((s) => s.Kind === 'Item');
  const heading = only ? (all.every((s) => s.Category === 'Movie') ? 'Movies' : 'Entries') : 'Series';
  parts.push(!browser && only ? shelfSection('grouped', heading, all, view) : h('div', { class: 'foSection' }, h('h2', { class: 'sectionTitle foSectionTitle' }, heading), grid));
  body.replaceChildren(...parts);
  state.sections = all;
  if (back?.top && !browser) { restoreTop(token, back.top); }
  refreshNext();
}

// The default page of a franchise: the inline episode browser (season selector + one row of episode cards), then the movies and specials, then the
// seasons as posters (the way to the full episode list of a season). One Sections request feeds all three; Timeline/Next is shared with the Play button.
async function renderFlat(token, body, view, back) {
  body.replaceChildren(status('loading', 'Loading…'));
  const all = [];
  const nextEntry = nextFor(view, 'manual');
  await paged(`Franchises/${state.franchise.Id}/Views/${view.Id}/Sections`, { presentation: 'flat' }, token, (items) => all.push(...items));
  const next = await nextEntry.catch(() => null);
  if (token !== state.token) { return; }
  const seasons = all.filter((s) => s.Kind === 'Season');
  const standalone = all.filter(isStandalone);
  const groups = all.filter((s) => s.Kind === 'Group');
  const total = seasons.reduce((n, s) => n + (s.EpisodeCount ?? s.ItemCount ?? s.Item?.ChildCount ?? 0), 0);
  meta([years(all.map((s) => s.Item)), seasons.length ? plural(seasons.length, 'season') : null, total ? plural(total, 'episode') : null, standalone.length ? plural(standalone.length, standalone.every((s) => s.Category === 'Movie') ? 'movie' : 'movie or special', standalone.every((s) => s.Category === 'Movie') ? 'movies' : 'movies and specials') : null]);
  if (!all.length) { body.replaceChildren(status('empty', 'Nothing in this view is available to you.')); return; }
  const parts = [];
  const browser = inlineBrowser(token, view, 'flat', all, next, back);
  if (browser) { parts.push(h('div', { class: 'foSection' }, h('h2', { class: 'sectionTitle foSectionTitle' }, 'Episodes'), browser.el)); }
  if (standalone.length) {
    const heading = standalone.every((s) => s.Category === 'Movie') ? 'Movies' : 'Movies and specials';
    parts.push(!browser && !seasons.length && !groups.length && standalone.every((s) => s.Kind === 'Item') ? shelfSection('flat', heading, standalone, view)
      : h('div', { class: 'foSection' }, h('h2', { class: 'sectionTitle foSectionTitle' }, heading), h('div', { class: 'foGrid' }, standalone.map((s) => sectionCard(s, view)))));
  }
  if (groups.length) { parts.push(h('div', { class: 'foSection' }, h('h2', { class: 'sectionTitle foSectionTitle' }, 'Groups'), h('div', { class: 'foGrid' }, groups.map((s) => sectionCard(s, view))))); }
  if (seasons.length) { parts.push(h('div', { class: 'foSection' }, h('h2', { class: 'sectionTitle foSectionTitle' }, 'Seasons'), h('div', { class: 'foGrid' }, seasons.map((s) => sectionCard(s, view))))); }
  body.replaceChildren(...parts);
  state.sections = all;
  if (back?.top && !browser) { restoreTop(token, back.top); }
  refreshNext();
}

// The page's vertical position after a return: applied when the content has been laid out, and once more shortly after (images and the Movies shelf settle),
// unless the user has scrolled meanwhile.
function restoreTop(token, top) {
  let applied = null;
  const apply = () => { if (token !== state.token || !root || (applied !== null && Math.abs(root.scrollTop - applied) > 4)) { return; } root.scrollTop = top; applied = root.scrollTop; };
  requestAnimationFrame(apply);
  setTimeout(apply, 500);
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
  const up = h('button', { class: 'foCrumb emby-button', onclick: () => history.back() }, icon('arrow_back'), ' Back');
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
      h('div', { class: 'foSub' }, [i.Type === 'Episode' ? null : i.Type, minutes, i.UserData?.Played ? 'Watched' : null].filter(Boolean).join(' · ')),
      i.Overview ? h('div', { class: 'foOverviewLine' }, i.Overview) : null),
    playButton({ resume: progress(i) !== null, name: label(i), run: () => playItems(ids.slice(n), resumeTicks(i)) }));
}

// ---- timelines
// Timeline and Chronological (Phase 9.4.1B): a window of the timeline is rendered, never the whole of it. Pages are fetched as the user nears either end (List and Grid:
// the page scrolls; Carousel: the row scrolls), with Load more / Show earlier entries kept as fallbacks. At most MAX_RENDERED entries stay in the page; the far end is
// dropped (and fetched again when the user comes back), keeping what is on screen still. Search and jump work on the server's outline of the whole order, so a distant
// entry is reached by loading the page around it, not every page before it. Indexes, order and item IDs are the server's; Play always queues from the server.
const MAX_RENDERED = 300;
const LEAD = 10; // entries loaded before a jump target, so it has context above it
const tlKey = (view, mode) => `fo.tl.${state.franchise?.Id}.${view.Id}.${mode}`;
function readTimeline(view, mode) { try { return JSON.parse(sessionStorage.getItem(tlKey(view, mode)) || 'null'); } catch { return null; } }

async function renderTimeline(token, body, view, order) {
  const franchise = state.franchise.Id;
  const base = `Franchises/${franchise}/Views/${view.Id}/Timeline`;
  let layout = layoutOf(order);
  const shape = () => 'foList' + (layout === 'grid' ? ' foListGrid' : layout === 'carousel' ? ' foListCarousel' : '');
  const list = h('div', { class: shape() });
  const loaded = []; // the rendered window, in order: a layout change redraws from this, with no request
  const lazy = lazyArt();
  state.lazy?.disconnect(); state.lazy = lazy;
  const foot = h('div', { class: 'foFoot' });
  const head = h('div', { class: 'foFoot' });
  const counter = h('div', { class: 'foTlCount', role: 'status', 'aria-live': 'polite' });
  body.replaceChildren(status('loading', 'Loading timeline…'));
  const back = state.returning && !state.params.get('from') ? readTimeline(view, state.mode) : null;
  // Coming back: the page around the entry that was first on screen (not the old window's top, which may be far above it after scrolling).
  const from = back ? Math.max(0, (Number.isInteger(back.at) ? back.at - LEAD : back.top | 0)) : Math.max(0, parseInt(state.params.get('from') || '0', 10) || 0);
  let top = from, next = from, total = Infinity, revision = null, busy = null, failed = false, retry = null, gen = 0, autoRun = 0;
  let outline = null, outlineLoad = null;
  const live = () => token === state.token;

  // One page. A stale revision (the franchise or library changed) restarts the window where it is; the caller drops what it asked for.
  async function load(start) {
    try {
      const page = await api(base, { order, startIndex: start, limit: PAGE, ...(revision ? { ifRevision: revision } : {}) });
      if (!live()) { return null; }
      revision = page.Revision || revision;
      total = page.TotalRecordCount;
      return page;
    } catch (e) {
      if (e?.status !== 412 || !live()) { throw e; }
      toast('The franchise changed, so the timeline was reloaded.');
      revision = null; outline = null; outlineLoad = null;
      setTimeout(() => live() && reset(top), 0);
      return null;
    }
  }

  const items = () => [...list.children].filter((el) => el.dataset.index !== undefined);
  const rows = (entries) => { const els = entries.map((e) => (layout === 'list' ? timelineRow(e) : timelineCard(e))); lazy.watch(els); return els; };
  const pos = (el) => (layout === 'carousel' ? el.getBoundingClientRect().left : el.getBoundingClientRect().top);
  const keepStill = (el, before) => { const d = pos(el) - before; if (!d) { return; } if (layout === 'carousel') { list.scrollLeft += d; } else if (root) { root.scrollTop += d; } };
  const lastIndex = () => (loaded.length ? loaded[loaded.length - 1].Index : top - 1);

  // The carousel's own ends (the page's head and foot are not in its scroll direction).
  const startMark = h('div', { class: 'foEpSentinel', 'aria-hidden': 'true' });
  const endMark = h('div', { class: 'foEpSentinel', 'aria-hidden': 'true' });
  const rowObs = new IntersectionObserver((hits) => { for (const x of hits) { if (x.isIntersecting) { if (x.target === endMark) { more(true); } else { earlier(true); } } } }, { root: list, rootMargin: '0px 600px 0px 600px' });
  // Released by the next render or hide() even if this render is abandoned before it finishes (replaced below by the full set once the page is shown).
  state.sentinel = { disconnect() { rowObs.disconnect(); state.cleanup?.abort(); } };
  function marks() {
    rowObs.disconnect(); startMark.remove(); endMark.remove();
    if (layout !== 'carousel') { return; }
    list.prepend(startMark); list.append(endMark);
    rowObs.observe(startMark); rowObs.observe(endMark);
  }
  const appendEls = (els) => (endMark.isConnected ? endMark.before(...els) : list.append(...els));
  const prependEls = (els) => (startMark.isConnected ? startMark.after(...els) : list.prepend(...els));

  // How many of the first n entries may go: in a grid whole rows only, so the entries that stay keep their columns.
  function droppable(n, fromStart) {
    if (layout === 'grid' && fromStart) { const across = Math.max(1, getComputedStyle(list).gridTemplateColumns.split(' ').length); n -= n % across; }
    return Math.max(0, n);
  }
  // Focus never falls out of the list with a dropped entry: it moves to the nearest entry that stays (without scrolling), so the keyboard keeps its place.
  function keepFocus(gone, stay) {
    if (!stay || !gone.some((el) => el.contains(document.activeElement))) { return; }
    (stay.querySelector('a[href], button') || stay).focus({ preventScroll: true });
  }
  function dropStart(n) {
    const kids = items(); n = droppable(n, true); if (!n) { return; }
    const keep = kids[n]; const before = keep ? pos(keep) : 0;
    keepFocus(kids.slice(0, n), keep);
    for (const el of kids.slice(0, n)) { lazy.forget(el); el.remove(); }
    loaded.splice(0, n); top = loaded[0]?.Index ?? top;
    if (keep) { keepStill(keep, before); }
  }
  function dropEnd(n) {
    const kids = items(); n = droppable(n, false); if (!n) { return; }
    keepFocus(kids.slice(-n), kids[kids.length - n - 1]);
    for (const el of kids.slice(-n)) { lazy.forget(el); el.remove(); }
    loaded.splice(-n); next = lastIndex() + 1;
  }

  async function more(auto) {
    if (busy || next >= total || (auto && failed)) { return; }
    busy = 'end'; failed = false; retry = () => more(); updateFoot();
    const g = gen;
    try {
      const page = await load(next);
      if (!page || g !== gen) { return; }
      const fresh = page.Items.filter((e) => e.Index > lastIndex()); // never a duplicate, never out of order
      loaded.push(...fresh);
      appendEls(rows(fresh));
      next = Math.max(next, page.StartIndex + PAGE);
      if (!page.Items.length) { next = total; } // a short page that ends the list ends the loop
      if (loaded.length > MAX_RENDERED) { dropStart(loaded.length - MAX_RENDERED); }
    } catch { if (g === gen) { failed = true; } }
    finally { if (g === gen) { busy = null; updateFoot(); } }
    if (auto && g === gen && !failed) { followUp(); }
  }
  async function earlier(auto) {
    if (busy || top <= 0 || (auto && failed)) { return; } // after a failure only the Retry button asks again
    busy = 'start'; failed = false; retry = () => earlier(); updateFoot();
    const g = gen;
    try {
      const start = Math.max(0, top - PAGE);
      const page = await load(start);
      if (!page || g !== gen) { return; }
      const fresh = page.Items.filter((e) => e.Index < top);
      const keep = items()[0]; const before = keep ? pos(keep) : 0;
      loaded.unshift(...fresh);
      prependEls(rows(fresh));
      top = fresh.length ? fresh[0].Index : start;
      if (keep) { keepStill(keep, before); }
      if (loaded.length > MAX_RENDERED) { dropEnd(loaded.length - MAX_RENDERED); }
    } catch { if (g === gen) { failed = true; } }
    finally { if (g === gen) { busy = null; updateFoot(); } }
  }
  // An automatic load whose trigger is still in range asks again, a few times at most until the user scrolls: opening the page never fetches the whole franchise.
  function followUp() {
    if (autoRun >= 2 || next >= total) { return; }
    const near = layout === 'carousel' ? endMark.isConnected && endMark.getBoundingClientRect().left < list.getBoundingClientRect().right + 600
      : foot.getBoundingClientRect().top < window.innerHeight + 600;
    if (near) { autoRun++; more(true); }
  }

  // Jump: show the window around an index (no page in between is loaded), then bring the entry into view and mark it briefly.
  async function reset(start) {
    const g = ++gen; busy = 'jump'; failed = false; retry = () => reset(start); updateFoot();
    try {
      const page = await load(Math.max(0, start));
      if (!page || g !== gen) { return false; }
      loaded.length = 0; loaded.push(...page.Items);
      top = page.Items[0]?.Index ?? page.StartIndex; next = page.StartIndex + PAGE;
      lazy.reset();
      list.replaceChildren(...rows(loaded));
      marks();
      return true;
    } catch { if (g === gen) { failed = true; } return false; }
    finally { if (g === gen) { busy = null; updateFoot(); } }
  }
  function reveal(index, flash = true, block = 'center') {
    const el = list.querySelector(`[data-index="${index}"]`);
    if (!el) { return false; }
    el.scrollIntoView({ block, inline: block === 'start' ? 'start' : 'center' });
    if (flash) {
      el.classList.remove('foFlash'); void el.offsetWidth; el.classList.add('foFlash');
      setTimeout(() => el.classList.remove('foFlash'), 2200);
      if (!el.hasAttribute('tabindex')) { el.setAttribute('tabindex', '-1'); }
      el.focus({ preventScroll: true });
    }
    return true;
  }
  async function jumpTo(index, flash = true) {
    if (!(index >= 0) || index >= total) { return; }
    if (index >= top && index <= lastIndex() && reveal(index, flash)) { return; }
    if (await reset(Math.max(0, index - LEAD)) && live()) { reveal(index, flash); }
  }

  function updateFoot() {
    const shown = loaded.length ? `${top + 1}–${lastIndex() + 1}` : '0';
    counter.textContent = Number.isFinite(total) ? `Showing ${shown} of ${total}` : '';
    foot.replaceChildren(
      failed ? status('error', 'Could not load more.', () => { failed = false; (retry || more)(); })
        : busy === 'end' || busy === 'jump' ? h('div', { class: 'foEnd foLoading' }, 'Loading…')
        : next < total ? h('button', { type: 'button', class: 'emby-button raised foMore', onclick: () => more() }, `Load more (${lastIndex() + 1} of ${total})`)
        : h('div', { class: 'foEnd' }, `End of the ${order === 'chronological' ? 'chronological list' : 'timeline'} · ${total} entries`));
    head.replaceChildren(top > 0 ? (busy === 'start' ? h('div', { class: 'foEnd foLoading' }, 'Loading…') : h('button', { type: 'button', class: 'emby-button raised foMore', onclick: () => earlier() }, 'Show earlier entries')) : '');
  }

  // ---- the navigation bar: search, series, season, position, Next Up, beginning. The outline is fetched once, after the first page, and again if the timeline changed.
  const getOutline = () => {
    if (outline && outline.Revision === revision) { return Promise.resolve(outline); }
    outlineLoad ??= api(`${base}/Outline`, { order }).then((o) => { outlineLoad = null; if (!live()) { return null; } outline = o; fillJumps(); return o; }, () => { outlineLoad = null; return null; });
    return outlineLoad;
  };
  const results = h('ul', { class: 'foTlResults', role: 'listbox', 'aria-label': 'Search results', hidden: true });
  const say = h('span', { class: 'foSr', role: 'status', 'aria-live': 'polite' });
  const closeResults = () => { results.hidden = true; results.replaceChildren(); };
  const pick = (e) => { closeResults(); jumpTo(e.Index); };
  const searchBox = h('input', { type: 'search', class: 'foInput foTlSearch', placeholder: 'Search this order: title, series, S01E15…', 'aria-label': 'Search this viewing order', autocomplete: 'off',
    oninput: () => { clearTimeout(searchBox._t); searchBox._t = setTimeout(runSearch, 150); },
    onkeydown: (e) => { if (e.key === 'ArrowDown' && !results.hidden) { e.preventDefault(); results.querySelector('button')?.focus(); } else if (e.key === 'Escape') { closeResults(); } else if (e.key === 'Enter') { e.preventDefault(); runSearch(true); } } });
  async function runSearch(first) {
    const q = searchBox.value.trim();
    if (!q) { closeResults(); say.textContent = ''; return; }
    const o = await getOutline();
    if (!o || searchBox.value.trim() !== q) { if (!o) { say.textContent = 'Search is not available right now.'; } return; }
    const found = Nav.search(o.Entries, q, 30);
    if (first && found.items.length) { pick(found.items[0]); return; }
    results.replaceChildren(...found.items.map((e) => h('li', { role: 'none' }, h('button', { type: 'button', role: 'option', class: 'foTlResult', onclick: () => pick(e),
      onkeydown: (ev) => { const all = [...results.querySelectorAll('button')]; const i = all.indexOf(ev.currentTarget);
        if (ev.key === 'ArrowDown') { ev.preventDefault(); all[i + 1]?.focus(); } else if (ev.key === 'ArrowUp') { ev.preventDefault(); (all[i - 1] || searchBox).focus(); } else if (ev.key === 'Escape') { closeResults(); searchBox.focus(); } } }, Nav.describe(e)))),
      found.more ? h('li', { class: 'foHint' }, `${found.more} more: refine the search`) : '', found.items.length ? '' : h('li', { class: 'foHint' }, 'No match in this order.'));
    results.hidden = false;
    say.textContent = found.items.length ? `${found.items.length + found.more} matches` : 'No match';
  }
  const seriesSel = h('select', { class: 'foInput foTlSeries', 'aria-label': 'Jump to a series', onfocus: () => getOutline(), onchange: (e) => { const v = e.target.value; fillSeasons(); if (v !== '') { jumpTo(Number(v)); } } },
    h('option', { value: '' }, 'Series…'));
  const seasonSel = h('select', { class: 'foInput foTlSeason', 'aria-label': 'Jump to a season', onfocus: () => getOutline(), onchange: (e) => { if (e.target.value !== '') { jumpTo(Number(e.target.value)); } } },
    h('option', { value: '' }, 'Season…'));
  function fillJumps() {
    if (!outline) { return; }
    const keep = seriesSel.value;
    seriesSel.replaceChildren(h('option', { value: '' }, 'Series…'), ...Nav.seriesList(outline.Entries).map((s) => h('option', { value: s.index, 'data-series': s.label, selected: String(s.index) === keep }, s.label)));
    fillSeasons();
  }
  function fillSeasons() {
    const series = seriesSel.selectedOptions[0]?.dataset.series || null;
    seasonSel.replaceChildren(h('option', { value: '' }, 'Season…'), ...(outline ? Nav.seasonList(outline.Entries, series) : []).map((s) => h('option', { value: s.index }, s.label)));
  }
  const posBox = h('input', { type: 'number', class: 'foInput foTlPos', min: 1, inputmode: 'numeric', placeholder: '#', 'aria-label': 'Go to position', onkeydown: (e) => { if (e.key === 'Enter') { e.preventDefault(); goPos(); } } });
  const goPos = () => { const i = Nav.positionIndex(posBox.value, total); if (i === null) { toast(`Enter a position from 1 to ${total}.`); return; } jumpTo(i); };
  const btn = (text, title, fn, ic) => h('button', { type: 'button', class: 'emby-button raised foTlBtn', title, 'aria-label': title, onclick: fn }, ic ? icon(ic) : '', text);
  const nav = h('div', { class: 'foTlNav', role: 'search', 'aria-label': 'Find in this timeline' },
    h('div', { class: 'foTlFind' }, searchBox, results, say),
    seriesSel, seasonSel,
    h('span', { class: 'foTlGo' }, posBox, btn('Go', 'Go to the position', goPos)),
    btn('Next up', 'Jump to Next Up', async () => { const n = await nextFor(view, order); if (!live()) { return; } if (n && n.Index >= 0) { jumpTo(n.Index); } else { toast('Everything here is watched.'); } }, 'skip_next'),
    btn('Beginning', 'Back to the beginning', async () => { await jumpTo(0, false); if (live()) { body.scrollIntoView({ block: 'start' }); } }, 'vertical_align_top'),
    counter);
  document.addEventListener('pointerdown', (e) => { if (!nav.contains(e.target)) { closeResults(); } }, { signal: cleanup().signal });

  // The inline episode browser shown above the timeline: its sections and Next Up are asked for alongside the first page.
  const companion = [];
  const companionReady = paged(`Franchises/${franchise}/Views/${view.Id}/Sections`, { presentation: 'flat' }, token, (items) => companion.push(...items)).then(() => true, () => false);
  const companionNext = nextFor(view, order).catch(() => null);
  let first = await load(from);
  if (first && !first.Items.length && from > 0 && total > 0) { first = await load(0); } // a remembered window beyond a timeline that has since become shorter
  if (!first) { return; }
  if (!first.Items.length && total === 0) { body.replaceChildren(status('empty', 'Nothing in this timeline is available to you.')); return; }
  loaded.push(...first.Items);
  top = first.Items[0]?.Index ?? from;
  list.append(...rows(first.Items));
  next = first.StartIndex + PAGE;
  // List, Grid or Carousel: the same entries in the same order; the first entry the user can see stays where it is (at the top of the page nothing moves).
  const tools = scrollTools(list);
  const control = layoutControl(order, (l) => {
    const kids = items();
    const rect = (el) => el.getBoundingClientRect();
    const firstSeen = layout === 'carousel' ? kids.find((el) => rect(el).right > rect(list).left + 1) : kids.find((el) => rect(el).bottom > (root ? rect(root).top : 0) + 1);
    const at = firstSeen?.dataset.index; const before = firstSeen ? rect(firstSeen).top : undefined;
    layout = l;
    list.className = shape();
    tools.show(l === 'carousel');
    lazy.reset();
    list.replaceChildren(...rows(loaded));
    marks();
    const el = at !== undefined ? list.querySelector(`[data-index="${at}"]`) : null;
    if (l === 'carousel') { list.scrollLeft = el ? Math.max(0, el.offsetLeft - list.offsetLeft) : 0; }
    else if (el && root && before !== undefined) { root.scrollTop += rect(el).top - before; }
    pageObs.unobserve(foot); pageObs.observe(foot); pageObs.unobserve(head); pageObs.observe(head); // the page's own triggers count again (or stop, in a carousel)
  }, WIDE);
  tools.show(layout === 'carousel');
  const [haveSections, nextUp] = await Promise.all([companionReady, companionNext]);
  if (!live()) { return; }
  const browser = haveSections ? inlineBrowser(token, view, order, companion, nextUp, null, true) : null;
  body.replaceChildren(h('div', { class: 'foNoteRow' }, h('div', { class: 'foNote' }, order === 'chronological' ? 'In date order. Entries without a date come last.' : 'In the order this view sets.'), h('div', { class: 'foBrowserTools' }, control, tools.el)),
    browser ? h('div', { class: 'foSection foCompanion' }, h('h2', { class: 'sectionTitle foSectionTitle' }, 'Episodes'), browser.el) : '',
    browser ? h('h2', { class: 'sectionTitle foSectionTitle' }, order === 'chronological' ? 'Chronological' : 'Timeline') : '', nav, head, list, foot);
  updateFoot();
  marks();
  const pageObs = new IntersectionObserver((hits) => { if (layout === 'carousel') { return; } for (const x of hits) { if (x.isIntersecting) { if (x.target === foot) { more(true); } else { earlier(true); } } } }, { rootMargin: '600px' });
  pageObs.observe(foot); pageObs.observe(head);
  // The scroll position itself is the trigger (throttled to one check per frame); the observers above are a second path. Either way more() and earlier()
  // ignore a call while a page is on its way, so no page is ever asked for twice.
  let ticking = false;
  const nearEnds = () => {
    ticking = false;
    if (!live() || busy) { return; }
    if (layout === 'carousel') {
      const r = list.getBoundingClientRect();
      if (endMark.isConnected && endMark.getBoundingClientRect().left < r.right + 600) { more(true); }
      else if (startMark.isConnected && top > 0 && startMark.getBoundingClientRect().right > r.left - 600) { earlier(true); }
      return;
    }
    if (foot.getBoundingClientRect().top < window.innerHeight + 600) { more(true); }
    else if (top > 0 && head.getBoundingClientRect().bottom > -600) { earlier(true); }
  };
  const onScroll = () => { autoRun = 0; if (!ticking) { ticking = true; requestAnimationFrame(nearEnds); } };
  root?.addEventListener('scroll', onScroll, { passive: true }); list.addEventListener('scroll', onScroll, { passive: true });
  window.addEventListener('scroll', onScroll, { passive: true, signal: state.cleanup?.signal });
  state.sentinel?.disconnect();
  state.sentinel = { disconnect() { pageObs.disconnect(); rowObs.disconnect(); root?.removeEventListener('scroll', onScroll); state.cleanup?.abort(); } };
  if (browser) { refreshNext(); } // the hero's "Next up" now opens the season in the inline browser
  setTimeout(() => live() && getOutline(), 400); // fills the series and season lists; search waits for it if typed sooner
  // What is kept for coming back from the player: the window and the first entry on screen.
  const firstOnScreen = () => { const kids = items(); const r = (el) => el.getBoundingClientRect(); const el = layout === 'carousel' ? kids.find((x) => r(x).right > r(list).left + 1) : kids.find((x) => r(x).bottom > (root ? r(root).top : 0) + 1); return el ? Number(el.dataset.index) : top; };
  state.timeline = { base, order, revision: () => revision, reveal: (index) => jumpTo(index), jump: jumpTo, save: () => { try { sessionStorage.setItem(tlKey(view, state.mode), JSON.stringify({ top, at: firstOnScreen() })); } catch { /* storage full or off */ } } };
  if (back && Number.isInteger(back.at)) { requestAnimationFrame(() => live() && reveal(back.at, false, 'start')); }
}

// Listeners of the current timeline that live on the document: removed with it.
function cleanup() { state.cleanup?.abort(); state.cleanup = new AbortController(); return state.cleanup; }

// Artwork of timeline entries is fetched when the entry is within a screen of the view: a 50-entry page costs a handful of image requests, in both layouts.
function lazyArt() {
  const obs = new IntersectionObserver((hits) => {
    for (const x of hits) { if (x.isIntersecting) { const el = x.target; if (el.dataset.bg) { el.style.backgroundImage = el.dataset.bg; delete el.dataset.bg; } obs.unobserve(el); } }
  }, { rootMargin: '600px 0px' });
  return {
    watch(els) { for (const el of els) { for (const im of el.querySelectorAll('.foImage')) { if (im.style.backgroundImage) { im.dataset.bg = im.style.backgroundImage; im.style.backgroundImage = ''; obs.observe(im); } } } },
    forget(el) { for (const im of el.querySelectorAll('.foImage')) { obs.unobserve(im); } },
    reset() { obs.disconnect(); },
    disconnect() { obs.disconnect(); } };
}

// What kind of entry this is, when it is not an episode: a movie, special, OVA... (episodes carry their number instead).
const kindOf = (e) => (e.Item?.Type === 'Episode' && !e.Category ? null : (e.Category ? KIND[e.Category] : e.Item?.Type) || null);

// The grid form of a timeline entry: the same artwork, number, title, series, date, watched mark and progress, and the same Play (queue from this entry) as the row.
function timelineCard(e) {
  const item = e.Item;
  const when = formatDay(e.Date);
  const poster = isPoster(item); // films and series: a native 2:3 card; episodes: 16:9 (0.7.0.1)
  const cell = card({ item, title: label(item), subtitle: [item.SeriesName, when].filter(Boolean).join(' · '), href: '#/details?id=' + item.Id, wide: !poster, tag: kindOf(e), play: { resume: progress(item) !== null, name: label(item), run: () => playFrom(e) } });
  cell.dataset.index = e.Index;
  cell.classList.add('foTlCard');
  if (poster) { cell.classList.add('foCellPoster'); }
  return cell;
}

function timelineRow(e) {
  const item = e.Item;
  const when = formatDay(e.Date);
  const source = { Inherited: 'date taken from neighbouring episodes', Override: 'date set by an administrator', None: '' }[e.DateSource];
  const row = h('div', { class: 'foRow', 'data-index': e.Index },
    h('div', { class: 'foIndex' }, e.Index + 1),
    h('a', { class: 'foThumb', href: '#/details?id=' + item.Id }, card({ item, title: '', wide: true, href: '#/details?id=' + item.Id }).querySelector('.foImage')),
    h('div', { class: 'foInfo' },
      h('a', { class: 'foName', href: '#/details?id=' + item.Id }, label(item)),
      h('div', { class: 'foSub' }, [kindOf(e) && item.SeriesName ? h('span', { class: 'foKindPill' }, kindOf(e)) : '', kindOf(e) && item.SeriesName ? ' ' : '', item.SeriesName || kindOf(e) || item.Type, when ? ' · ' + when : '', source ? h('span', { class: 'foSource', title: source }, e.DateSource === 'Override' ? ' (set)' : e.DateSource === 'Inherited' ? ' (inherited)' : '') : ''])),
    playButton({ resume: progress(item) !== null, name: label(item), run: () => playFrom(e) }));
  return row;
}

// Plays an entry and queues the next ones in the same timeline.
async function playFrom(entry, again) {
  const order = state.mode === 'chronological' ? 'chronological' : 'manual';
  try {
    const page = await api(`Franchises/${state.franchise.Id}/Views/${state.view.Id}/Timeline`, { order, startIndex: entry.Index, limit: 50 });
    if (!page.Items?.length) { throw new Error('the timeline returned nothing'); }
    await playItems(page.Items.map((x) => x.Item.Id), again ? 0 : resumeTicks(page.Items[0].Item));
  } catch (e) {
    // The queue could not be built. A known entry still plays on its own; with none (Watch again) there is nothing valid to open, so the user is told and can retry.
    if (entry.Item?.Id) { playItems([entry.Item.Id], again ? 0 : resumeTicks(entry.Item)); } else { toast('Could not start playback. Check the connection and try again.'); }
  }
}

// ---- "next up" in the franchise, from the existing API: the Play / Resume button of the page. One request per view and order, shared with the episode browser.
function nextFor(view, order) {
  const key = `${view.Id}:${order}`;
  if (state.nextFor?.key !== key) {
    // "Everything is watched" is 204 No Content: an empty body is not JSON, so it is read as text (a parse error would have left the hero empty, as in 0.4.1.0).
    state.nextFor = { key, promise: ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl(`FranchiseOrganizer/Franchises/${state.franchise.Id}/Views/${view.Id}/Timeline/Next`, { order }), dataType: 'text' }).then((body) => (body ? JSON.parse(body) : null)) };
  }
  return state.nextFor.promise;
}

export async function refreshNext(fresh) {
  const slot = document.getElementById('foNext');
  if (!slot || !state.franchise || !state.view) { return; }
  const order = state.mode === 'chronological' ? 'chronological' : 'manual';
  if (fresh) { state.nextFor = null; }
  const token = state.token;
  try {
    const next = await nextFor(state.view, order);
    if (token !== state.token) { return; }
    if (!next || !next.Item) {
      state.next = null;
      if (fresh) { state.browser?.refresh(null); }
      slot.replaceChildren(h('button', { type: 'button', class: 'raised emby-button foPlayButton', onclick: () => playFrom({ Index: 0, Item: {} }, true) }, icon('replay'), ' Watch again'), h('span', { class: 'foSub' }, 'Everything is watched'));
      return;
    }
    state.next = next;
    if (fresh) { state.browser?.refresh(next); }
    const resume = progress(next.Item) !== null;
    const where = [episodeNumber(next.Item), next.Item.Name].filter(Boolean).join(' · ');
    const inline = !!state.browser;
    slot.replaceChildren(
      h('button', { type: 'button', class: 'raised button-submit emby-button foPlayButton', title: resume ? 'Resume' : 'Play the next unwatched entry', onclick: () => playFrom(next) }, icon('play_arrow'), h('span', {}, resume ? ' Resume' : ' Play')),
      h(inline ? 'button' : 'a', { class: 'foNextChip emby-button', ...(inline ? { type: 'button', onclick: () => state.browser?.jumpToNext() } : { href: '#/details?id=' + next.Item.Id }), 'aria-label': 'Next up: ' + where },
        h('span', { class: 'foNextLabel' }, 'Next up'), h('span', { class: 'foNextInfo' }, where || label(next.Item))));
  } catch (e) { if (token === state.token) { slot.replaceChildren(); } }
}
