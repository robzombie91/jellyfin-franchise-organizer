// Franchise Organizer web client: bootstrap. Injected into index.html by File Transformation (in memory).
// It must never break Jellyfin Web: every entry point is guarded, and it only reacts to its own route (#/franchise),
// to collection pages of franchises (one extra button) and, if the franchise asks for it, to library listing pages (hiding.js).
const BASE = new URL('.', import.meta.url).href;
const warn = (e) => console.warn('[FranchiseOrganizer]', e);
const guarded = (fn) => (...args) => { try { const r = fn(...args); if (r && r.catch) { r.catch(warn); } } catch (e) { warn(e); } };
const ready = () => window.ApiClient && ApiClient.getCurrentUserId && ApiClient.getCurrentUserId();
let modules = {};
const load = (name) => (modules[name] ??= import(BASE + name));

function style() {
  if (document.getElementById('foStyle')) { return; }
  const link = Object.assign(document.createElement('link'), { id: 'foStyle', rel: 'stylesheet', href: BASE + 'franchise.css' });
  document.head.appendChild(link);
}

const route = guarded(async () => {
  if (!ready()) { return; }
  const match = /^#\/franchise\?(.*)$/.exec(location.hash);
  if (match) {
    style();
    (await load('browser.js')).show(new URLSearchParams(match[1]));
  } else if (modules['browser.js']) {
    (await modules['browser.js']).hide();
  }
  collectionButton();
  (await load('hiding.js')).listings();
});

// A franchise's native collection page gets one button that opens the unified view.
let franchises = { at: 0, list: [] };
async function franchiseOf(collectionId) {
  if (Date.now() - franchises.at > 30000) {
    const page = await ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises', { limit: 200 }), dataType: 'json' });
    franchises = { at: Date.now(), list: page.Items };
  }
  return franchises.list.find((f) => f.CollectionId && f.CollectionId.replace(/-/g, '') === collectionId.replace(/-/g, ''));
}

const collectionButton = guarded(async () => {
  const id = /^#\/details\?id=([0-9a-f-]+)/i.exec(location.hash)?.[1];
  if (!id) { return; }
  const franchise = await franchiseOf(id).catch(() => undefined);
  if (!franchise) { return; }
  for (let i = 0; i < 30; i++) {
    const page = [...document.querySelectorAll('.itemDetailPage')].find((p) => !p.classList.contains('hide'));
    const bar = page?.querySelector('.mainDetailButtons');
    if (bar && page.querySelector('.detailPagePrimaryContainer')) {
      if (!bar.querySelector('.foOpen')) {
        style();
        const a = document.createElement('a');
        a.className = 'foOpen button-flat emby-button raised detailButton';
        a.href = `#/franchise?id=${franchise.Id}`;
        a.textContent = 'Open unified franchise';
        bar.prepend(a);
      }
      return;
    }
    await new Promise((r) => setTimeout(r, 200));
  }
});

if (!window.__franchiseOrganizer) {
  window.__franchiseOrganizer = { base: BASE };
  window.addEventListener('hashchange', route);
  document.addEventListener('viewshow', guarded(collectionButton));
  document.addEventListener('visibilitychange', guarded(() => document.visibilityState === 'visible' && modules['browser.js']?.then((m) => m.refreshNext())));
  const wait = setInterval(() => { if (ready()) { clearInterval(wait); route(); } }, 300);
  setTimeout(() => clearInterval(wait), 120000);
  if (window.Events && window.ApiClient) { try { Events.on(ApiClient, 'authenticated', () => setTimeout(route, 500)); } catch (e) { warn(e); } }
}
