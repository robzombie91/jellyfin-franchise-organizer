// Collection metadata (Appearance tab): Jellyfin's own Identify for the franchise's collection. The administrator searches the metadata providers (TMDB) for a
// collection, picks the match, and Jellyfin downloads its poster, backdrop and description onto the franchise's collection. Changes apply at once; they are
// not part of the settings draft.
import { h } from './dom.js';

const dash = (id) => (id || '').replace(/-/g, '').toLowerCase();

// Links to the provider's page for each provider ID it is known to have one for. Pure: tested in tests/web/collection.test.mjs.
export function providerLinks(ids) {
  const out = [];
  for (const [key, value] of Object.entries(ids || {})) {
    const v = String(value || '').trim();
    if (key.toLowerCase() === 'tmdb' && /^\d{1,12}$/.test(v)) { out.push({ label: `TMDB collection ${v}`, url: `https://www.themoviedb.org/collection/${v}` }); }
    else if (v) { out.push({ label: `${key} ${v}`, url: null }); }
  }
  return out;
}

// A provider's image URL, only when it is a plain https address (anything else is not shown). Pure.
export function safeImage(url) {
  try { const u = new URL(url); return u.protocol === 'https:' ? u.href : null; } catch { return null; }
}

// Why the matched collection's artwork or description is not what the franchise page shows, from the saved presentation settings. Pure.
export function usageNotes(presentation, status) {
  if (!presentation || !status?.Available) { return []; }
  const notes = [];
  const why = { member: 'taken from a franchise member', custom: 'an uploaded image' };
  if (why[presentation.PosterMode]) { notes.push(`The franchise page’s poster is ${why[presentation.PosterMode]}. Set the poster to Automatic to use the collection’s poster.`); }
  if (why[presentation.BackdropMode]) { notes.push(`The franchise page’s backdrop is ${why[presentation.BackdropMode]}. Set the backdrop to Automatic to use the collection’s backdrop.`); }
  if ((presentation.Description || '').trim()) { notes.push('The franchise has its own description (General tab), which is shown instead of the collection’s.'); }
  return notes;
}

// One line per search result: name, year and where it came from. Pure.
export function resultTitle(r) {
  return `${r.Name || 'Untitled'}${r.Year ? ` (${r.Year})` : ''}`;
}

export function createCollectionMetadata({ franchiseId, api, explain, confirm, presentation, onChanged }) {
  const base = `FranchiseOrganizer/Admin/Franchises/${franchiseId}/CollectionMetadata`;
  const el = h('div', { class: 'foWsCard foCollectionMeta' });
  let stamp = 0, status = null, error = null, busy = null, searching = false, results = null, query = null, year = '', replaceImages = true, open = false, gone = false;

  const draw = () => {
    if (gone) { return; }
    const head = [h('h3', {}, 'Collection metadata'),
      h('p', { class: 'foHint' }, 'Match this franchise’s collection to a collection on TMDB, the way Identify works on a collection you made yourself. Jellyfin downloads its poster, backdrop and description onto the franchise’s collection, and the franchise page shows them. The franchise keeps its own name. This applies right away and is not part of Save settings.')];
    if (!status) { el.replaceChildren(...head, error ? h('p', { class: 'foWarning', role: 'alert' }, error) : h('p', { class: 'foHint' }, 'Loading…')); return; }
    if (!status.Available) { el.replaceChildren(...head, h('p', { class: 'foWarning' }, status.Reason || 'The collection cannot be matched.')); return; }

    const links = providerLinks(status.ProviderIds);
    const matched = links.length > 0;
    const art = h('div', { class: 'foCmArt' },
      status.HasPoster ? h('img', { class: 'foCmPoster', alt: 'Collection poster', loading: 'lazy', src: ApiClient.getUrl(`Items/${dash(status.CollectionId)}/Images/Primary`, { maxWidth: 160, v: stamp }) }) : h('div', { class: 'foCmPoster empty' }, 'No poster'));
    const facts = h('div', { class: 'foCmFacts' },
      h('p', {}, h('strong', {}, matched ? 'Matched: ' : 'Not matched. '),
        matched ? links.flatMap((l, i) => [i ? ', ' : '', l.url ? h('a', { href: l.url, target: '_blank', rel: 'noopener noreferrer' }, l.label) : l.label]) : 'Jellyfin leaves the collection alone until you choose a match.'),
      matched ? h('p', { class: 'foHint' }, [status.HasPoster ? 'poster' : null, status.HasBackdrop ? 'backdrop' : null, status.Overview ? 'description' : null].filter(Boolean).join(' · ') || 'Nothing downloaded yet; try Refresh.') : null,
      status.Overview ? h('p', { class: 'foCmOverview' }, status.Overview) : null,
      usageNotes(presentation(), status).map((n) => h('p', { class: 'foHint foCmNote' }, n)),
      h('div', { class: 'foRowActions' },
        h('button', { type: 'button', class: 'emby-button raised', disabled: !!busy, 'aria-expanded': String(open), onclick: () => { open = !open; if (open && query === null) { query = status.SearchName || ''; } draw(); if (open) { el.querySelector('.foCmQuery')?.focus(); } } }, matched ? 'Change match…' : 'Find a match…'),
        matched ? h('button', { type: 'button', class: 'emby-button raised', disabled: !!busy, onclick: () => act('Refreshing…', () => api('POST', `${base}/Refresh`), 'Metadata downloaded again.') }, 'Refresh') : null,
        matched ? h('button', { type: 'button', class: 'emby-button raised', disabled: !!busy, onclick: forget }, 'Remove match') : null),
      busy ? h('p', { class: 'foHint', role: 'status' }, busy) : null,
      error ? h('p', { class: 'foWarning', role: 'alert' }, error) : null);

    el.replaceChildren(...head, h('div', { class: 'foCmStatus' }, art, facts), ...(open ? [searchUi()] : []));
  };

  const searchUi = () => {
    const run = async (e) => {
      e?.preventDefault();
      const name = (query || '').trim();
      if (!name) { error = 'Enter a name to search for.'; draw(); return; }
      searching = true; error = null; draw();
      try { results = await api('POST', `${base}/Search`, { Name: name, Year: /^\d{4}$/.test(year) ? Number(year) : null }); } catch (x) { error = await explain(x); results = null; }
      searching = false; draw();
      el.querySelector('.foCmResults')?.focus();
    };
    return h('div', { class: 'foCmSearch' },
      h('form', { class: 'foCmForm', role: 'search', onsubmit: run },
        h('label', {}, 'Name ', h('input', { class: 'foInput foCmQuery', type: 'search', maxlength: 200, value: query || '', oninput: (e) => { query = e.target.value; } })),
        h('label', {}, 'Year ', h('input', { class: 'foInput foCmYear', type: 'text', inputmode: 'numeric', maxlength: 4, size: 5, placeholder: 'any', value: year, oninput: (e) => { year = e.target.value.trim(); } })),
        h('button', { type: 'submit', class: 'emby-button raised button-submit', disabled: searching || !!busy }, searching ? 'Searching…' : 'Search')),
      h('label', { class: 'foWsRow' }, h('input', { type: 'checkbox', checked: replaceImages, onchange: (e) => { replaceImages = e.target.checked; } }), ' Replace images the collection already has'),
      results === null ? null : results.length === 0
        ? h('p', { class: 'foHint', role: 'status' }, 'No collections found. TMDB names collections like “The Avengers Collection”; try a shorter name or without the year.')
        : h('ul', { class: 'foCmResults', tabindex: '-1', 'aria-label': 'Search results' }, results.map((r) => {
          const src = safeImage(r.ImageUrl);
          return h('li', { class: 'foCmResult' },
            src ? h('img', { class: 'foCmThumb', src, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer', onerror: (e) => e.target.replaceWith(h('div', { class: 'foCmThumb empty' })) }) : h('div', { class: 'foCmThumb empty' }),
            h('div', { class: 'foCmText' },
              h('strong', {}, resultTitle(r)),
              h('small', { class: 'foHint' }, [r.Provider, ...providerLinks(r.ProviderIds).map((l) => l.label)].filter(Boolean).join(' · ')),
              r.Overview ? h('p', { class: 'foCmOverview clamp' }, r.Overview) : null),
            h('button', { type: 'button', class: 'emby-button raised', disabled: !!busy, 'aria-label': `Use ${resultTitle(r)}`, onclick: () => apply(r) }, 'Use this'));
        })));
  };

  const act = async (label, call, done) => {
    busy = label; error = null; draw();
    try { status = await call(); stamp++; busy = null; open = false; results = null; draw(); onChanged?.(done); } catch (x) { busy = null; error = await explain(x); draw(); }
  };
  const apply = (r) => act('Downloading metadata and images…', () => api('POST', `${base}/Apply`, { Match: r, ReplaceImages: replaceImages }), `Matched to ${resultTitle(r)}.`);
  const forget = async () => {
    if (!(await confirm({ title: 'Remove the match?', text: 'The collection’s TMDB match, description and images are removed, and Jellyfin leaves the collection alone again. The franchise and its members are not changed.', ok: 'Remove match' }))) { return; }
    act('Removing…', () => api('DELETE', base), 'Match removed.');
  };

  const load = async () => {
    try { status = await api('GET', base); error = null; } catch (x) { error = await explain(x); }
    draw();
  };
  draw();
  load();
  return { el, refresh: draw, reload: load, destroy: () => { gone = true; } };
}
