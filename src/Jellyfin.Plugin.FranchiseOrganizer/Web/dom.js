// Small DOM helpers shared by the franchise page and the dashboard editor. Text only, never innerHTML: names come from
// the library and from administrators.
export function h(tag, attrs, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v === undefined || v === null || v === false) { continue; }
    if (k === 'class') { e.className = v; } else if (k.startsWith('on')) { e.addEventListener(k.slice(2), v); } else { e.setAttribute(k, v === true ? '' : v); }
  }
  for (const kid of kids.flat()) { if (kid !== null && kid !== undefined && kid !== false) { e.append(kid.nodeType ? kid : document.createTextNode(String(kid))); } }
  return e;
}

// A Material icon (the font Jellyfin Web itself loads), always decorative: the control that holds it carries the accessible name.
export const icon = (name, extra = '') => h('span', { class: `material-icons foIc ${extra}`.trim(), 'aria-hidden': 'true' }, name);

// What Jellyfin Web's item menu reads from a card (its itemShortcuts, on a right-click inside an emby-itemscontainer): the original item's id, type and server.
// Only cards that open a Jellyfin item carry it.
export const itemData = (item, serverId = item?.ServerId || globalThis.ApiClient?.serverId()) =>
  (item?.Id ? { 'data-id': item.Id, 'data-serverid': serverId, 'data-type': item.Type, 'data-isfolder': String(!!item.IsFolder) } : {});

// The link to an item's details page in the form Jellyfin's own cards use (appRouter.getRouteUrl): '#/details?id=<Id>&serverId=<server>'.
export const itemHref = (item, serverId = item?.ServerId || globalThis.ApiClient?.serverId()) =>
  `#/details?id=${encodeURIComponent(item.Id)}${serverId ? `&serverId=${encodeURIComponent(serverId)}` : ''}`;

// Whether a click on an in-app link ('#/...') is a plain activation the page may hand to Jellyfin's router (T27, D-054): main button, no modifier (those open a new tab
// or window), not already handled, no target. Anything else keeps the browser's default.
export const routeClick = (e, href) => !!e && e.button === 0 && !e.ctrlKey && !e.metaKey && !e.shiftKey && !e.altKey && !e.defaultPrevented &&
  typeof href === 'string' && href.startsWith('#/');

// Navigates to an in-app route through Jellyfin's router (window.Emby.Page, its appRouter), the way its own links do, so the history entry carries the router's state
// and Back behaves as on Jellyfin's pages. Without the router: false, and the caller falls back to the plain link or hash.
export function routeTo(href) {
  const page = globalThis.Emby?.Page;
  if (!page || typeof page.show !== 'function') { return false; }
  page.show(href);
  return true;
}

// Where Jellyfin's visible header ends (T30): the largest bottom of the visible header boxes ({ top, bottom, visible }) that start in the top half of the viewport,
// rounded up; 0 when none is visible. A box above the viewport or a header placed lower down (a bottom bar) does not count.
export const headerBottom = (boxes, viewportHeight) =>
  Math.ceil(Math.max(0, ...(boxes || []).filter((b) => b && b.visible && b.bottom > 0 && b.top < viewportHeight / 2).map((b) => b.bottom)));

// "1 viewing order", "2 viewing orders": the count with its correctly inflected noun.
export const plural = (n, one, many = one + 's') => `${n} ${n === 1 ? one : many}`;

// The administrator's uploaded poster or backdrop of a franchise (served only to signed-in users who can see the franchise). The request carries the user's token in
// an Authorization header, never in a URL (a URL ends up in proxy logs and browser history), and the answer is shown through a local blob URL. The version changes
// with the image content, so a replaced image is fetched anew. Resolves to a blob URL, or null if there is no such image or it cannot be fetched.
// Since 0.7.0.0 the cache is bounded without ever revoking a blob URL that is still on screen: beyond CAP entries, the least recently used ones that no element of the page
// shows are revoked; one that is shown stays until it is not (the next sweep, on a later fetch or a page change). Concurrent requests for one image share one fetch.
const CAP = 40;
const FRESH = 15000;       // ms: a URL just handed out is not revoked yet (its caller may still be decoding it before it is shown)
const blobs = new Map();   // key -> { url, at }, least recently used first
const flying = new Map();  // key -> Promise of a blob URL
function shownUrls() {
  const out = new Set();
  if (typeof document === 'undefined') { return out; }
  for (const img of document.querySelectorAll('img[src^="blob:"]')) { out.add(img.getAttribute('src')); }
  for (const el of document.querySelectorAll('[style*="blob:"]')) { for (const m of el.getAttribute('style').matchAll(/blob:[^"')\s]+/g)) { out.add(m[0]); } }
  return out;
}
// Revokes cached blob URLs that nothing shows, oldest first, until at most `keep` remain (0: every unshown one). Returns how many were revoked.
export function sweepArtwork(keep = CAP) {
  if (blobs.size <= keep) { return 0; }
  const shown = shownUrls(); let revoked = 0;
  const now = Date.now();
  for (const [key, { url, at }] of blobs) {
    if (blobs.size <= keep) { break; }
    if (shown.has(url) || now - at < FRESH) { continue; }
    URL.revokeObjectURL(url); blobs.delete(key); revoked++;
  }
  return revoked;
}
export const artworkCacheSize = () => blobs.size;
export function artworkImage(franchiseId, slot, version) {
  const key = `${franchiseId}/${slot}/${version}`;
  if (blobs.has(key)) { const { url } = blobs.get(key); blobs.delete(key); blobs.set(key, { url, at: Date.now() }); return Promise.resolve(url); } // now the most recently used
  if (flying.has(key)) { return flying.get(key); }
  const p = (async () => {
    try {
      const res = await fetch(ApiClient.getUrl(`FranchiseOrganizer/Artwork/${franchiseId}/${slot}`, { v: version }), { headers: { Authorization: `MediaBrowser Token="${ApiClient.accessToken()}"` }, referrerPolicy: 'no-referrer' });
      if (!res.ok) { return null; }
      const url = URL.createObjectURL(await res.blob());
      blobs.set(key, { url, at: Date.now() });
      sweepArtwork();
      return url;
    } catch { return null; } finally { flying.delete(key); }
  })();
  flying.set(key, p);
  return p;
}

// Resolves to the url if the image decodes, else null (the caller then uses the automatic artwork).
export function loads(url) {
  return url ? new Promise((resolve) => { const probe = new Image(); probe.onload = () => resolve(url); probe.onerror = () => resolve(null); probe.src = url; }) : Promise.resolve(null);
}

export function toast(text) {
  const t = h('div', { class: 'foToast', role: 'status' }, text);
  document.body.append(t);
  setTimeout(() => t.remove(), 5000);
}

// A premiere or sort date is a calendar day, not a moment: the server sends it as midnight UTC. It is written in UTC so that no time zone behind UTC shows the day before.
export function formatDay(value, locale) {
  const d = value ? new Date(value) : null;
  return d && !Number.isNaN(d.getTime()) ? d.toLocaleDateString(locale, { year: 'numeric', month: 'short', day: 'numeric', timeZone: 'UTC' }) : null;
}
