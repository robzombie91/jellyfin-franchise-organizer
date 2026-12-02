// Optional hiding of a franchise's original series and movies in Jellyfin Web's library listings (presentation only).
//
// The server never filters anything: it only tells this script, per user, which items a franchise with hiding switched
// on stands in for (GET FranchiseOrganizer/HiddenMembers). Here, on the library listing pages only (#/movies, #/tv,
// #/list), a card of such an item is replaced by the franchise's collection card (the first one, if the item belongs to
// several franchises) and the other member cards are hidden. Nothing else is touched: not item pages, search, home rows,
// playback, the franchise browser itself, nor any request. Anything that goes wrong leaves the original cards visible.
const LISTING = /^#\/(movies|tv|list)(\?|$|\/)/;
const dash = (id) => (id || '').replace(/-/g, '').toLowerCase();
let observer = null;
let data = null;
let boxes = new Map();
let busy = false;

const api = (path) => ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('FranchiseOrganizer/' + path), dataType: 'json' });

async function fetchHidden() {
  data = await api('HiddenMembers').catch(() => ({ Franchises: [] }));
  return data.Franchises || [];
}

// The collection item to show for each franchise; a franchise whose collection cannot be read is not used (fail open).
async function collectionItems(franchises) {
  const fresh = new Map();
  await Promise.all(franchises.map(async (f) => {
    const have = boxes.get(dash(f.CollectionId));
    if (have) { fresh.set(dash(f.CollectionId), have); return; }
    const item = await ApiClient.getItem(ApiClient.getCurrentUserId(), f.CollectionId).catch(() => null);
    if (item && item.Id) { fresh.set(dash(f.CollectionId), item); }
  }));
  boxes = fresh;
}

function cardsOf(container) { return [...container.querySelectorAll('.card[data-id]:not([data-fo-replacement])')]; }

function replacement(template, box, franchise) {
  const c = template.cloneNode(true);
  c.dataset.foReplacement = franchise.FranchiseId;
  c.removeAttribute('data-fo-hidden');
  c.style.display = '';
  c.dataset.id = box.Id;
  c.dataset.type = 'BoxSet';
  c.dataset.mediatype = '';
  for (const a of c.querySelectorAll('[href]')) { a.setAttribute('href', '#/details?id=' + box.Id); }
  for (const e of c.querySelectorAll('[data-id]')) { e.dataset.id = box.Id; }
  for (const e of c.querySelectorAll('[data-type]')) { e.dataset.type = 'BoxSet'; }
  c.querySelectorAll('.cardOverlayContainer, .cardIndicators, .innerCardFooter, .cardOverlayButton').forEach((e) => e.remove());
  const image = c.querySelector('.cardImageContainer');
  const tag = box.ImageTags && box.ImageTags.Primary;
  if (image) {
    image.style.backgroundImage = tag ? `url("${ApiClient.getImageUrl(box.Id, { type: 'Primary', maxHeight: 500, tag, quality: 90 })}")` : '';
    if (!tag) { image.classList.remove('coveredImage'); }
  }
  const texts = c.querySelectorAll('.cardText');
  texts.forEach((t, i) => {
    const target = t.querySelector('bdi') || t.querySelector('a') || t;
    target.textContent = i === 0 ? box.Name : 'Franchise';
  });
  return c;
}

function apply() {
  if (busy || !data || !LISTING.test(location.hash)) { return; }
  busy = true;
  try {
    const owner = new Map();
    for (const f of data.Franchises) {
      if (!boxes.has(dash(f.CollectionId))) { continue; }
      for (const m of f.MemberIds) { if (!owner.has(dash(m))) { owner.set(dash(m), f); } }
    }
    for (const container of document.querySelectorAll('.page:not(.hide) .itemsContainer')) {
      const placed = new Set([...container.querySelectorAll('[data-fo-replacement]')].map((c) => c.dataset.foReplacement));
      for (const card of cardsOf(container)) {
        const f = owner.get(dash(card.dataset.id));
        if (!f || card.dataset.foHidden) { continue; }
        if (!placed.has(f.FranchiseId)) {
          const made = replacement(card, boxes.get(dash(f.CollectionId)), f);
          card.before(made);
          placed.add(f.FranchiseId);
        }
        card.dataset.foHidden = '1';
        card.style.display = 'none';
      }
    }
  } catch (e) {
    console.warn('[FranchiseOrganizer] hiding failed; showing the originals', e);
    restore();
  } finally { busy = false; }
}

/** Puts every card back as Jellyfin drew it. */
export function restore() {
  for (const c of document.querySelectorAll('[data-fo-replacement]')) { c.remove(); }
  for (const c of document.querySelectorAll('[data-fo-hidden]')) { c.style.display = ''; c.removeAttribute('data-fo-hidden'); }
}

function stop() {
  observer?.disconnect();
  observer = null;
}

/** Called on every navigation. Does nothing off the library listing pages. */
export async function listings() {
  if (!LISTING.test(location.hash)) { stop(); return; }
  try {
    const franchises = await fetchHidden();
    if (!LISTING.test(location.hash)) { return; }
    if (!franchises.length) { stop(); restore(); return; }
    await collectionItems(franchises);
    apply();
    if (!observer) {
      let timer = 0;
      observer = new MutationObserver(() => { clearTimeout(timer); timer = setTimeout(apply, 150); });
      observer.observe(document.body, { childList: true, subtree: true });
    }
  } catch (e) {
    console.warn('[FranchiseOrganizer] hiding unavailable; showing the originals', e);
    stop();
    restore();
  }
}

/** After the setting changed: forget the answer and start again. */
export async function refresh() {
  stop();
  restore();
  data = null;
  await listings();
}
