// The inline episode browser of the franchise page: a season selector and one horizontally scrolling row of episode cards, drawn from the flat sections the page
// already fetched. Selecting a season loads that season's episodes only (one bounded request per page of 50, cached); nothing else on the page is redrawn.
// Everything it starts (observers, in-flight loads) is stopped by destroy(). Playback always uses the original item ids.
import { h, icon } from './dom.js';
import { entryKey, entryLabel, seriesCount, isSeason, isStandalone, chooseDefault, episodeNumber, runtime, progressPercent, CATEGORY, TICKS } from './seasons.js';

const PAGE = 50;
const MAX_QUEUE = 300; // the most entries queued when playing from a card
const dash = (id) => (id || '').replace(/-/g, '').toLowerCase();

const imageUrl = (item, height) => {
  if (item?.ImageTags?.Primary) { return ApiClient.getImageUrl(item.Id, { type: 'Primary', maxHeight: height, tag: item.ImageTags.Primary, quality: 85 }); }
  if (item?.ParentThumbImageTag && item.ParentThumbItemId) { return ApiClient.getImageUrl(item.ParentThumbItemId, { type: 'Thumb', maxHeight: height, tag: item.ParentThumbImageTag, quality: 85 }); }
  if (item?.SeriesPrimaryImageTag && item.SeriesId) { return ApiClient.getImageUrl(item.SeriesId, { type: 'Primary', maxHeight: height, tag: item.SeriesPrimaryImageTag, quality: 85 }); }
  return null;
};

// ctx: { franchiseId, viewId, sections, next (Timeline/Next entry or null), saved ({key,left}|null), load(path, params) -> Promise, play(ids, ticks), isLive() -> bool, onSelect(key), onScroll(left) }
export function createEpisodeBrowser(ctx) {
  const entries = ctx.sections.filter((s) => isSeason(s) || isStandalone(s));
  if (!entries.length || !entries.some(isSeason)) { return null; } // movie-only: the page shows its Movies shelf instead
  const multi = seriesCount(ctx.sections) > 1;
  const nextId = ctx.next?.Item ? dash(ctx.next.Item.Id) : null;
  const byKey = new Map(entries.map((s) => [entryKey(s), s]));
  const cache = new Map(); // key -> { items, total, loading }
  let current = null, generation = 0, observer = null, lazy = null, scrollQueued = false, destroyed = false;
  const holdsNext = (section) => !!ctx.next && dash(section.NodeId) === dash(ctx.next.NodeId) && (section.SeasonNumber ?? null) === (ctx.next.SeasonNumber ?? null);

  const select = h('select', { class: 'emby-select-withcolor foSeasonSelect', 'aria-label': 'Season', onchange: (e) => choose(e.target.value) },
    entries.map((s) => h('option', { value: entryKey(s) }, entryLabel(s, multi))));
  const chips = entries.length <= 14 ? h('div', { class: 'foChips', role: 'tablist', 'aria-label': 'Seasons' }, entries.map((s) => chip(s))) : null;
  function chip(s) {
    return h('button', { type: 'button', role: 'tab', class: 'foChip' + (isStandalone(s) ? ' foChipItem' : ''), 'data-key': entryKey(s), 'aria-selected': 'false', tabindex: '-1',
      onclick: () => choose(entryKey(s)), onkeydown: chipKeys }, isStandalone(s) ? icon('movie') : null, entryLabel(s, multi));
  }
  function chipKeys(e) {
    const all = [...chips.children]; const i = all.indexOf(e.currentTarget);
    const to = { ArrowRight: i + 1, ArrowLeft: i - 1, Home: 0, End: all.length - 1 }[e.key];
    if (to === undefined) { return; }
    e.preventDefault(); const t = all[(to + all.length) % all.length]; t.focus(); choose(t.dataset.key, true);
  }

  const row = h('div', { class: 'foEpRow', role: 'list', tabindex: '-1', 'aria-label': 'Episodes', onkeydown: rowKeys });
  const prev = h('button', { type: 'button', class: 'foScroll foScrollPrev emby-button', 'aria-label': 'Scroll episodes left', onclick: () => by(-1) }, icon('chevron_left'));
  const nextBtn = h('button', { type: 'button', class: 'foScroll foScrollNext emby-button', 'aria-label': 'Scroll episodes right', onclick: () => by(1) }, icon('chevron_right'));
  const foot = h('div', { class: 'foBrowserFoot foHint', 'aria-live': 'polite' });
  const root = h('section', { class: 'foBrowser', 'aria-label': 'Episodes' },
    h('div', { class: 'foBrowserHead' }, chips, select), h('div', { class: 'foRowWrap' }, prev, row, nextBtn), foot);

  const reduce = () => window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
  const by = (dir) => row.scrollBy({ left: dir * Math.max(200, row.clientWidth * 0.85), behavior: reduce() ? 'auto' : 'smooth' });
  function updateArrows() {
    prev.disabled = row.scrollLeft <= 2;
    nextBtn.disabled = row.scrollLeft + row.clientWidth >= row.scrollWidth - 2;
    scrollQueued = false;
  }
  row.addEventListener('scroll', () => { ctx.onScroll?.(row.scrollLeft); if (!scrollQueued) { scrollQueued = true; requestAnimationFrame(updateArrows); } }, { passive: true });
  function rowKeys(e) {
    const links = [...row.querySelectorAll('.foEpLink')]; const i = links.indexOf(document.activeElement);
    const to = { ArrowRight: i + 1, ArrowLeft: i - 1, Home: 0, End: links.length - 1 }[e.key];
    if (to === undefined || i < 0) { return; }
    e.preventDefault(); links[Math.max(0, Math.min(links.length - 1, to))]?.focus();
  }

  // ---- data: one page at a time, cached per entry
  async function fetchPage(section, start) {
    if (isStandalone(section)) { return { items: section.Item ? [section.Item] : [], total: section.Item ? 1 : 0 }; }
    const params = { startIndex: start, limit: PAGE, ...(section.SeasonNumber != null ? { season: section.SeasonNumber } : {}) };
    const page = await ctx.load(`Franchises/${ctx.franchiseId}/Views/${ctx.viewId}/Sections/${section.NodeId}/Items`, params);
    return { items: page.Items || [], total: page.TotalRecordCount ?? (page.Items || []).length };
  }
  // One request per entry at a time: asking again while a page is in flight (rapid A -> B -> A, or the sentinel firing twice) joins that request instead of
  // being told "nothing more", which would have painted a half-loaded season as empty.
  function more(key) {
    const c = cache.get(key); const section = byKey.get(key);
    if (!c || c.items.length >= c.total) { return Promise.resolve(false); }
    if (c.pending) { return c.pending; }
    c.pending = (async () => {
      try {
        const page = await fetchPage(section, c.items.length);
        if (destroyed || !ctx.isLive()) { return false; }
        c.items.push(...page.items); c.total = page.items.length ? page.total : c.items.length; // a short page ends the list
        return page.items.length > 0;
      } finally { c.pending = null; }
    })();
    return c.pending;
  }

  // ---- rendering
  function cardOf(item, index, key) {
    const pct = progressPercent(item);
    const num = episodeNumber(item);
    const mins = runtime(item);
    const kind = item.Type === 'Episode' ? null : (CATEGORY[byKey.get(key)?.Category] || (item.Type === 'Movie' ? 'Movie' : item.Type));
    const src = imageUrl(item, 260);
    const name = item.Name || 'Untitled';
    const origin = item.SeriesName && (multi || item.Type !== 'Episode') ? item.SeriesName : null;
    const resume = pct !== null;
    const spoken = [num, name, kind, mins ? `${mins} minutes` : null, item.UserData?.Played ? 'watched' : null, resume ? `${pct}% watched` : null].filter(Boolean).join(', ');
    const thumb = h('div', { class: 'foEpImage' },
      src ? h('img', { 'data-src': src, alt: '', decoding: 'async', onerror: (e) => e.target.replaceWith(icon(item.Type === 'Movie' ? 'movie' : 'videocam', 'foEpIcon')) }) : icon(item.Type === 'Movie' ? 'movie' : 'videocam', 'foEpIcon'),
      item.UserData?.Played ? h('span', { class: 'foBadge foPlayed', title: 'Watched' }, icon('check'), h('span', { class: 'foSr' }, 'Watched')) : null,
      kind ? h('span', { class: 'foTag' }, kind) : null,
      pct !== null ? h('div', { class: 'foProgress', title: `${pct}% watched` }, h('div', { style: `width:${pct}%` })) : null);
    const isNext = nextId && dash(item.Id) === nextId;
    return h('div', { class: 'foEp' + (isNext ? ' foNextUp' : ''), role: 'listitem', 'data-id': item.Id },
      h('a', { class: 'foEpLink', href: '#/details?id=' + item.Id, 'aria-label': spoken }, thumb,
        h('div', { class: 'foEpText' },
          h('div', { class: 'foEpNum' }, num || (kind || ''), isNext ? h('span', { class: 'foNextTag' }, ' · Next up') : null),
          h('div', { class: 'foEpTitle', title: name }, name),
          h('div', { class: 'foEpMeta' }, [mins ? `${mins} min` : null, origin].filter(Boolean).join(' · ')))),
      h('button', { type: 'button', class: 'foEpPlay emby-button', 'aria-label': `${resume ? 'Resume' : 'Play'} ${[num, name].filter(Boolean).join(' ')}`, title: resume ? 'Resume' : 'Play',
        onclick: () => playFrom(key, index) }, icon('play_arrow')));
  }

  function paint(key) {
    const c = cache.get(key);
    const have = row.querySelectorAll('.foEp').length;
    row.querySelector('.foEpSentinel')?.remove(); row.querySelector('.foEpEmpty')?.remove();
    const added = c.items.slice(have).map((item, n) => cardOf(item, have + n, key));
    row.append(...added);
    // Thumbnails load only when their card is within a screen of the row's visible part (and once): a 50-card page costs a handful of image requests, not fifty.
    lazy ??= new IntersectionObserver((hits) => { for (const x of hits) { if (x.isIntersecting) { const img = x.target; img.src = img.dataset.src; lazy.unobserve(img); } } }, { root: row, rootMargin: '0px 480px 0px 480px' });
    for (const img of row.querySelectorAll('img[data-src]:not([src])')) { lazy.observe(img); }
    if (!c.items.length) { row.append(h('div', { class: 'foEpEmpty foHint' }, 'Nothing in this entry is available to you.')); }
    if (c.items.length < c.total) {
      const s = h('div', { class: 'foEpSentinel', 'aria-hidden': 'true' });
      row.append(s);
      observer?.disconnect();
      observer = new IntersectionObserver((hits) => { if (hits.some((x) => x.isIntersecting) && key === current) { fill(key); } }, { root: row, rootMargin: '0px 600px 0px 600px' });
      observer.observe(s);
    } else { observer?.disconnect(); }
    const shown = c.items.length;
    foot.textContent = c.total ? `${shown < c.total ? `${shown} of ${c.total}` : c.total} ${byKey.get(key)?.Kind === 'Item' ? 'entry' : c.total === 1 ? 'entry' : 'entries'}` : '';
    requestAnimationFrame(updateArrows);
  }
  async function fill(key) {
    const g = generation;
    try { if (await more(key) && g === generation && key === current) { paint(key); } } catch { if (g === generation) { foot.textContent = 'Could not load more. Scroll back to try again.'; } }
  }

  async function show(key, restoreLeft) {
    const g = ++generation;
    current = key;
    observer?.disconnect();
    lazy?.disconnect(); lazy = null; // the old season's cards are gone; their pending thumbnails are dropped
    for (const o of select.options) { o.selected = o.value === key; }
    chips?.querySelectorAll('.foChip').forEach((b) => { const on = b.dataset.key === key; b.setAttribute('aria-selected', String(on)); b.tabIndex = on ? 0 : -1; b.classList.toggle('foOn', on); });
    chips?.querySelector('.foChip.foOn')?.scrollIntoView?.({ block: 'nearest', inline: 'nearest' });
    row.replaceChildren(h('div', { class: 'foEpSkeleton foHint' }, 'Loading…'));
    row.scrollLeft = 0;
    if (!cache.has(key)) { cache.set(key, { items: [], total: Infinity, pending: null }); }
    try {
      const c = cache.get(key);
      if (!c.items.length) { await more(key); if (!(c.total >= 0) || c.total === Infinity) { c.total = c.items.length; } }
      if (g !== generation || destroyed || !ctx.isLive()) { return; }
      row.replaceChildren(); paint(key);
      // Next Up in this season may be past the first page: load pages (bounded) until it is on screen.
      const wantsNext = nextId && holdsNext(byKey.get(key));
      let target = wantsNext ? row.querySelector(`.foEp[data-id="${ctx.next.Item.Id}"]`) : null;
      for (let guard = 0; wantsNext && !target && c.items.length < c.total && guard < 12 && !restoreLeft; guard++) { if (!(await more(key)) || g !== generation) { break; } paint(key); target = row.querySelector(`.foEp[data-id="${ctx.next.Item.Id}"]`); }
      // Returning to a position beyond the first page: load the pages that make it reachable (bounded), then scroll.
      for (let guard = 0; restoreLeft && row.scrollWidth < restoreLeft + row.clientWidth && c.items.length < c.total && guard < 12; guard++) { if (!(await more(key)) || g !== generation) { break; } paint(key); }
      if (g !== generation || destroyed) { return; }
      if (restoreLeft) { row.scrollLeft = restoreLeft; } else if (target) { row.scrollLeft = Math.max(0, target.offsetLeft - row.clientWidth / 2 + target.clientWidth / 2 - row.offsetLeft); }
      updateArrows();
    } catch (e) {
      if (g !== generation) { return; }
      cache.delete(key);
      row.replaceChildren(h('div', { class: 'foEpEmpty foHint', role: 'alert' }, 'Could not load this season. ', h('button', { type: 'button', class: 'emby-button foLink', onclick: () => show(key) }, 'Try again')));
    }
  }
  function choose(key, keepFocus) {
    if (!byKey.has(key) || key === current) { return; }
    ctx.onSelect?.(key);
    show(key);
    void keepFocus;
  }

  // ---- playback from a card: that entry and the ones after it in the season (bounded), original ids only
  async function playFrom(key, index) {
    const c = cache.get(key);
    try { while (c.items.length < Math.min(c.total, MAX_QUEUE) && await more(key)) { /* load the rest, up to the bound */ } } catch { /* play what is loaded */ }
    const queue = c.items.slice(index, MAX_QUEUE + index).filter((i) => i.Type === 'Episode' || i.Type === 'Movie' || i.Type === 'Video' || i.MediaType === 'Video');
    if (!queue.length) { return; }
    const first = queue[0]; const p = progressPercent(first);
    ctx.play(queue.map((i) => i.Id), p !== null ? first.UserData.PlaybackPositionTicks : 0);
  }

  const start = chooseDefault(entries, ctx.next, ctx.saved?.key);
  show(start, ctx.saved && ctx.saved.key === start ? ctx.saved.left : 0);
  return {
    el: root,
    key: () => current,
    left: () => row.scrollLeft,
    // The Next Up entry's season is opened and its card focused (the hero's "Next up" button).
    async jumpToNext() {
      if (!ctx.next) { return; }
      const hit = entries.find((s) => dash(s.NodeId) === dash(ctx.next.NodeId) && (s.SeasonNumber ?? null) === (ctx.next.SeasonNumber ?? null)) || entries.find((s) => dash(s.NodeId) === dash(ctx.next.NodeId));
      if (hit && entryKey(hit) !== current) { choose(entryKey(hit)); await new Promise((r) => setTimeout(r, 50)); }
      root.scrollIntoView({ block: 'nearest', behavior: reduce() ? 'auto' : 'smooth' });
      for (let i = 0; i < 20 && !row.querySelector('.foNextUp'); i++) { await new Promise((r) => setTimeout(r, 100)); }
      row.querySelector('.foNextUp .foEpLink')?.focus({ preventScroll: false });
    },
    destroy() { destroyed = true; generation++; observer?.disconnect(); observer = null; lazy?.disconnect(); lazy = null; },
  };
}
export { TICKS };
