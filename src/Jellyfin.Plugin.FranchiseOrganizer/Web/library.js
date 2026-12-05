// Franchise cards in Jellyfin Web's library listings, and optional hiding of the originals (presentation only).
//
// The server never filters anything: it tells this script, per user, which franchises have a member in which library
// (GET FranchiseOrganizer/LibraryEntries). On a library's listing page (#/tv, #/movies, #/list with a library id) a card
// built from a native card is inserted into the grid and links straight to #/franchise?id=. If a franchise hides its
// originals, their cards are hidden in the card's own listing and, once the replacement page is confirmed reachable,
// in every other library listing too (the server only offers hiding to users who can open a library showing the card). Nothing else is touched: not item pages, search, home rows,
// playback, nor any request. Anything that goes wrong leaves the stock listing as Jellyfin drew it.
import { keyOf, sortKeyOf, detectOrder, placement, placementByKey } from './order.js';
import { artworkImage } from './dom.js';
const LISTING = /^#\/(movies|tv|list)(\?|$|\/)/;
const dash = (id) => (id || '').replace(/-/g, '').toLowerCase();
let observer = null;
let data = null;
let busy = false;
let reachable = new Set(); // franchises whose replacement page answered for this user just now (needed before hiding in a library without the card)

const api = (path) => ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('FranchiseOrganizer/' + path), dataType: 'json' });
const libraryId = () => dash(new URLSearchParams(location.hash.split('?')[1] || '').get('topParentId') || new URLSearchParams(location.hash.split('?')[1] || '').get('parentId'));
const nameOf = (card) => (card.querySelector('.cardText bdi, .cardText')?.textContent || '').trim();
const natives = (container) => [...container.querySelectorAll('.card[data-id]')].filter((c) => !c.dataset.foFranchise);

// The paged, vertically wrapping grid of the active library page, not the horizontal rows of other tabs.
function grids() {
  return [...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap')].filter((c) => c.offsetParent !== null && natives(c).length > 0);
}

function build(template, entry) {
  const c = template.cloneNode(true);
  for (const a of [...c.attributes]) { if (/^data-(?!fo-)/.test(a.name)) { c.removeAttribute(a.name); } }
  c.dataset.foFranchise = entry.FranchiseId;
  c.removeAttribute('data-fo-hidden');
  c.style.display = '';
  c.classList.remove('card-hoverable');
  // Jellyfin's delegated handlers act on .itemAction / data-id: none of them may see this card. A plain link does the work.
  c.querySelectorAll('.cardOverlayContainer, .indicators, .cardIndicators, .innerCardFooter, .cardOverlayButton, .cardProgressBar, .playedIndicator').forEach((e) => e.remove());
  c.querySelectorAll('[data-id], [data-action]').forEach((e) => { e.removeAttribute('data-id'); e.removeAttribute('data-action'); e.classList.remove('itemAction'); });
  const href = '#/franchise?id=' + entry.FranchiseId;
  const scalable = c.querySelector('.cardScalable') || c;
  const link = Object.assign(document.createElement('a'), { className: 'foCardLink', href });
  link.setAttribute('aria-label', entry.Name);
  scalable.append(link);
  const texts = c.querySelectorAll('.cardText');
  texts.forEach((t, i) => {
    t.querySelectorAll('a').forEach((a) => { a.setAttribute('href', href); });
    const target = t.querySelector('bdi') || t.querySelector('a') || t;
    target.textContent = i === 0 ? entry.Name : 'Franchise';
  });
  const image = c.querySelector('.cardImageContainer');
  if (image) {
    // Start from Jellyfin's own placeholder (theme background and icon), whatever the template card looked like.
    image.style.backgroundImage = '';
    image.classList.remove('coveredImage', 'lazy', 'lazy-hidden', 'blurhashed');
    for (const a of ['data-src', 'data-blurhash']) { image.removeAttribute(a); } // Jellyfin's lazy loader would otherwise paint the template's artwork
    image.replaceChildren(); // the template's lazy-loaded <img> and blurhash wrapper carry its artwork
    const content = c.querySelector('.cardContent');
    if (content && !/defaultCardBackground\d/.test(content.className)) { content.classList.add('defaultCardBackground', 'defaultCardBackground' + (1 + ([...entry.Name].reduce((n, ch) => n + ch.charCodeAt(0), 0) % 5))); }
    {
      const icon = Object.assign(document.createElement('span'), { className: 'material-icons cardImageIcon', textContent: template.dataset.type === 'Movie' ? 'movie' : 'tv' });
      icon.setAttribute('aria-hidden', 'true');
      image.append(icon);
    }
    // An uploaded poster (if the administrator chose one) first; if it cannot be loaded the automatic or member image below is used instead.
    const itemUrl = ApiClient.getImageUrl(entry.ImageItemId, { type: 'Primary', maxHeight: 500, quality: 90 });
    const paint = (url, onFail) => {
      const probe = new Image();
      probe.onload = () => { image.style.backgroundImage = `url("${url}")`; image.classList.add('coveredImage'); image.querySelector('.cardImageIcon')?.remove(); };
      if (onFail) { probe.onerror = onFail; }
      probe.src = url;
    };
    if (entry.CustomPoster) { artworkImage(entry.FranchiseId, 'poster', entry.CustomPoster).then((url) => (url ? paint(url, () => paint(itemUrl)) : paint(itemUrl))); } else { paint(itemUrl); }
  }
  return c;
}

// Jellyfin Web 12.4's library pages are React pages: the Previous/Next buttons and the "1-100 of 285" range sit in the toolbar outside the
// page element and carry no btnPreviousPage/btnNextPage class (BUG-006). Older pages keep those classes. Icons are locale independent.
function pagesAround() {
  const buttons = [...document.querySelectorAll('button')].filter((b) => !b.closest('.card') && b.offsetParent !== null);
  const flag = (legacy, icon) => {
    const b = document.querySelector('.page:not(.hide) ' + legacy) || buttons.find((x) => x.querySelector(`svg[data-testid="${icon}"]`));
    return !!b && !b.disabled;
  };
  const range = [...document.querySelectorAll('span')].map((e) => e.children.length ? null : /^(\d+)\s*[-\u2013]\s*(\d+)\D+(\d+)$/.exec(e.textContent.trim())).find(Boolean);
  return { previous: flag('.btnPreviousPage', 'NavigateBeforeIcon'), next: flag('.btnNextPage', 'NavigateNextIcon'), start: range ? Number(range[1]) : null };
}

// A card that would sit at the top of page 2+ depends on the last item of the previous page: fetched once per page (one item), then the placement reruns.
const KINDS = { movies: 'Movie', tv: 'Series' };
const neighbours = new Map(); // `${library}|${start}|${order}` -> key of the previous page's last item, or null when it cannot be told
function requestNeighbour(library, start, order) {
  const id = `${library}|${start}|${order}`;
  if (neighbours.has(id)) { return; }
  neighbours.set(id, null);
  const kind = KINDS[location.hash.slice(2).split(/[?/]/)[0]];
  if (!kind || !library || !start || start < 2) { return; }
  ApiClient.getItems(ApiClient.getCurrentUserId(), { ParentId: library, IncludeItemTypes: kind, Recursive: true, SortBy: 'SortName', SortOrder: order === 'desc' ? 'Descending' : 'Ascending', Fields: 'SortName', StartIndex: start - 2, Limit: 1, EnableTotalRecordCount: false })
    .then((r) => { neighbours.set(id, r.Items?.[0] ? sortKeyOf(r.Items[0].SortName, r.Items[0].Name) : null); apply(); }, () => {});
}

// Jellyfin orders a listing by SortName, which differs from the visible title (forced sort titles such as "MCU 0001", dropped articles, padded
// numbers; BUG-006 in production). Cards carry only the title, so the SortNames of the page's items are fetched once (one request per page, cached
// by item id). Until they are known a new card is not placed; if the request fails the card is not placed alphabetically at all (visible titles are not
// Jellyfin's order): it is shown once, first on the first page.
const sortKeys = new Map(); // item id -> key of its SortName, or null when the lookup failed
const asking = new Set();
function requestSortNames(cards) {
  const ids = cards.map((c) => c.dataset.id).filter((id) => id && !sortKeys.has(id) && !asking.has(id));
  if (!ids.length) { return; }
  ids.forEach((id) => asking.add(id));
  const fallback = () => { for (const c of cards) { if (ids.includes(c.dataset.id) && !sortKeys.has(c.dataset.id)) { sortKeys.set(c.dataset.id, null); } } };
  ApiClient.getItems(ApiClient.getCurrentUserId(), { Ids: ids.join(','), Fields: 'SortName', EnableTotalRecordCount: false })
    .then((r) => { for (const i of r.Items || []) { sortKeys.set(i.Id, sortKeyOf(i.SortName, i.Name)); } fallback(); }, fallback)
    .finally(() => { ids.forEach((id) => asking.delete(id)); apply(); });
}

/** Index among the native cards before which the franchise card goes, or null when it belongs on another page, or undefined while the sort names load. */
function targetIndex(cards, entry) {
  if (cards.some((c) => !sortKeys.has(c.dataset.id))) { requestSortNames(cards); return undefined; }
  const keys = cards.map((c) => sortKeys.get(c.dataset.id));
  if (keys.some((k) => k === null)) { return pagesAround().previous ? null : 0; }
  const pages = pagesAround();
  const order = detectOrder(keys);
  const id = `${libraryId()}|${pages.start}|${order}`;
  const result = placementByKey(keys, sortKeyOf(entry.SortName, entry.Name), pages, neighbours.has(id) ? neighbours.get(id) : undefined);
  if (result.needsBefore && pages.start) { requestNeighbour(libraryId(), pages.start, order); }
  return result.index;
}

function insertAt(card, cards, index) {
  if (index < cards.length) { cards[index].before(card); } else { cards[cards.length - 1].after(card); }
}

// Number of native cards in front of a card, in document order.
const nativesBefore = (card, cards) => cards.filter((c) => c.compareDocumentPosition(card) & Node.DOCUMENT_POSITION_FOLLOWING).length;

function apply() {
  if (busy || !data || !LISTING.test(location.hash)) { return; }
  busy = true;
  try {
    const library = libraryId();
    const entries = library ? (data.Franchises || []).filter((f) => f.LibraryIds.some((l) => dash(l) === library)) : [];
    const wanted = new Map(entries.map((f) => [f.FranchiseId, f]));
    const owner = new Map();
    for (const f of entries) { if (f.HideOriginals) { for (const m of f.MemberIds) { if (!owner.has(dash(m))) { owner.set(dash(m), f); } } } }
    // Other libraries: hide the originals of franchises placed elsewhere, but only while their replacement page is confirmed reachable.
    for (const f of data.Franchises || []) {
      if (f.HideOriginals && !wanted.has(f.FranchiseId) && reachable.has(f.FranchiseId)) { for (const m of f.MemberIds) { if (!owner.has(dash(m))) { owner.set(dash(m), f); } } }
    }
    for (const container of grids()) {
      // Reconcile: drop cards of franchises that no longer apply, never double up.
      const seen = new Set();
      for (const c of container.querySelectorAll('[data-fo-franchise]')) {
        const id = c.dataset.foFranchise;
        if (!wanted.has(id) || seen.has(id)) { c.remove(); } else { seen.add(id); }
      }
      const cards = natives(container);
      const elsewhere = new Set(); // cards that belong on another page of this listing: their originals are hidden here too
      for (const f of entries) {
        const index = targetIndex(cards, f);
        const existing = [...container.querySelectorAll('[data-fo-franchise]')].find((c) => c.dataset.foFranchise === f.FranchiseId);
        if (index === undefined) { if (existing) { seen.add(f.FranchiseId); } continue; } // sort names still loading
        if (index === null) { existing?.remove(); seen.delete(f.FranchiseId); elsewhere.add(f.FranchiseId); continue; } // belongs on another page
        if (existing) {
          // Rendering is asynchronous (cards arrive, the sort or the page changes): put an already placed card right if it is not.
          if (nativesBefore(existing, cards) !== index) { insertAt(existing, cards, index); }
        } else { insertAt(build(cards[0], f), cards, index); }
        seen.add(f.FranchiseId);
      }
      for (const card of cards) {
        const f = owner.get(dash(card.dataset.id));
        if (f && (seen.has(f.FranchiseId) || elsewhere.has(f.FranchiseId) || !wanted.has(f.FranchiseId)) && !card.dataset.foHidden) { card.dataset.foHidden = '1'; card.style.display = 'none'; }
      }
    }
  } catch (e) {
    console.warn('[FranchiseOrganizer] library cards failed; showing the stock listing', e);
    restore();
  } finally { busy = false; }
}

/** Confirms, for this user, that the franchise pages that would replace originals in this library really answer. Anything else: no hiding here. */
async function probe(entries) {
  const ok = new Set();
  await Promise.all(entries.map((f) => api('PageInfo/' + f.FranchiseId).then(() => ok.add(f.FranchiseId), () => {})));
  reachable = ok;
}

/** Puts every card back as Jellyfin drew it. */
export function restore() {
  for (const c of document.querySelectorAll('[data-fo-franchise]')) { c.remove(); }
  for (const c of document.querySelectorAll('[data-fo-hidden]')) { c.style.display = ''; c.removeAttribute('data-fo-hidden'); }
}

function stop() {
  observer?.disconnect();
  observer = null;
}

/** Called on every navigation. Does nothing off the library listing pages. */
export async function listings() {
  if (!LISTING.test(location.hash)) { stop(); return; }
  sortKeys.clear(); // sort titles can be edited between visits: ask again on every navigation
  try {
    data = await api('LibraryEntries').catch(() => ({ Franchises: [] }));
    if (!LISTING.test(location.hash)) { return; }
    if (!(data.Franchises || []).length) { stop(); restore(); return; }
    const here = libraryId();
    await probe((data.Franchises || []).filter((f) => f.HideOriginals && f.MemberIds.length && !f.LibraryIds.some((l) => dash(l) === here)));
    if (!LISTING.test(location.hash)) { return; }
    apply();
    if (!observer) {
      let timer = 0;
      observer = new MutationObserver(() => { clearTimeout(timer); timer = setTimeout(apply, 150); });
      observer.observe(document.body, { childList: true, subtree: true });
    }
  } catch (e) {
    console.warn('[FranchiseOrganizer] library cards unavailable; showing the stock listing', e);
    stop();
    restore();
  }
}

/** After a setting changed: forget the answer and start again. */
export async function refresh() {
  neighbours.clear();
  sortKeys.clear();
  stop();
  restore();
  data = null;
  await listings();
}
