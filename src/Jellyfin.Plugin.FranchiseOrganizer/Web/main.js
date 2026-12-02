// Franchise Organizer web client: bootstrap. Injected into index.html by File Transformation (in memory).
// It must never break Jellyfin Web: every entry point is guarded. It reacts to its own route (#/franchise), sends the
// native collection page of a franchise to it (once, replacing that history entry), and adds franchise cards to library
// listing pages (library.js). Management lives in the plugin's dashboard page, not here.
const BASE = new URL('.', import.meta.url).href;
const warn = (e) => console.warn('[FranchiseOrganizer]', e);
const guarded = (fn) => (...args) => { try { const r = fn(...args); if (r && r.catch) { r.catch(warn); } } catch (e) { warn(e); } };
const ready = () => window.ApiClient && ApiClient.getCurrentUserId && ApiClient.getCurrentUserId();
const modules = {};
const load = (name) => (modules[name] ??= import(BASE + name));
const dash = (id) => (id || '').replace(/-/g, '').toLowerCase();

function style() {
  if (document.getElementById('foStyle')) { return; }
  const link = Object.assign(document.createElement('link'), { id: 'foStyle', rel: 'stylesheet', href: BASE + 'franchise.css' });
  document.head.appendChild(link);
}

// Collection ID -> franchise ID, for the redirect. Kept for a short time; a stale answer only means one native page view.
let franchises = { at: 0, list: [], pending: null };
function refreshFranchises() {
  franchises.pending ??= ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises', { limit: 200 }), dataType: 'json' })
    .then((page) => { franchises = { at: Date.now(), list: page.Items, pending: null }; })
    .catch((e) => { franchises.pending = null; warn(e); });
  return franchises.pending;
}
const franchiseOf = (collectionId) => franchises.list.find((f) => f.CollectionId && dash(f.CollectionId) === dash(collectionId));

// A franchise's collection page (from Collections, search, home rows, links) opens the unified franchise page instead.
// The history entry is replaced, so Back returns to where the user came from and cannot loop; &fo=native keeps the native page.
async function redirect() {
  const match = /^#\/details\?(.*)$/.exec(location.hash);
  if (!match) { return false; }
  const params = new URLSearchParams(match[1]);
  const id = params.get('id');
  if (!id || params.get('fo') === 'native') { return false; }
  if (!franchises.at) { await refreshFranchises(); } else if (Date.now() - franchises.at > 30000) { refreshFranchises(); }
  const franchise = franchiseOf(id);
  if (!franchise || !/^#\/details\?/.test(location.hash)) { return false; }
  history.replaceState(history.state, '', `#/franchise?id=${franchise.Id}`);
  return true;
}

const route = guarded(async () => {
  if (!ready()) { return; }
  if (await redirect().catch(() => false)) { /* fall through: the hash is now the franchise page */ }
  const match = /^#\/franchise\?(.*)$/.exec(location.hash);
  if (match) {
    style();
    (await load('browser.js')).show(new URLSearchParams(match[1]));
  } else if (modules['browser.js']) {
    (await modules['browser.js']).hide();
  }
  style();
  (await load('library.js')).listings();
});

if (!window.__franchiseOrganizer) {
  window.__franchiseOrganizer = { base: BASE };
  window.addEventListener('hashchange', route);
  window.addEventListener('popstate', route);
  document.addEventListener('visibilitychange', guarded(() => document.visibilityState === 'visible' && modules['browser.js']?.then((m) => m.refreshNext())));
  const wait = setInterval(() => { if (ready()) { clearInterval(wait); refreshFranchises(); route(); } }, 300);
  setTimeout(() => clearInterval(wait), 120000);
  if (window.Events && window.ApiClient) { try { Events.on(ApiClient, 'authenticated', () => setTimeout(route, 500)); } catch (e) { warn(e); } }
}
