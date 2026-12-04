// (plain script, no modules, so the files open straight from disk) // Synthetic data for the Phase 9 mockups. Nothing here comes from a real library.
const hash = (s) => [...s].reduce((a, c) => (a * 31 + c.charCodeAt(0)) >>> 0, 7);
/** A generated placeholder image (SVG data URI): gradient from the seed, a large label. */
function art(seed, label = '', w = 200, h = 300) {
  const a = hash(seed) % 360, b = (a + 50) % 360;
  const svg = `<svg xmlns='http://www.w3.org/2000/svg' width='${w}' height='${h}' viewBox='0 0 ${w} ${h}'><defs><linearGradient id='g' x1='0' y1='0' x2='1' y2='1'><stop offset='0' stop-color='hsl(${a},55%,38%)'/><stop offset='1' stop-color='hsl(${b},60%,18%)'/></linearGradient></defs><rect width='100%' height='100%' fill='url(#g)'/><circle cx='${w * .75}' cy='${h * .3}' r='${Math.min(w, h) * .28}' fill='hsl(${b},70%,60%)' fill-opacity='.25'/><text x='50%' y='56%' text-anchor='middle' font-family='sans-serif' font-size='${Math.min(w, h) * .26}' fill='white' fill-opacity='.85'>${label.replace(/[<&>]/g, '')}</text></svg>`;
  return 'data:image/svg+xml;utf8,' + encodeURIComponent(svg);
}
const el = (tag, props = {}, ...kids) => { const e = document.createElement(tag); for (const [k, v] of Object.entries(props)) { if (k === 'class') e.className = v; else if (k.startsWith('on')) e.addEventListener(k.slice(2), v); else if (v === true) e.setAttribute(k, ''); else if (v !== false && v != null) e.setAttribute(k, v); } for (const kid of kids.flat()) e.append(kid?.nodeType ? kid : document.createTextNode(kid ?? '')); return e; };
const img = (seed, label, w, h, alt = '') => el('img', { class: 'art', src: art(seed, label, w, h), alt, width: w, height: h });
function themeBar(extra = '') {
  const bar = el('div', { class: 'demo' }, el('b', {}, 'Phase 9 mockup'), 'synthetic data, no server', ' Theme: ',
    el('select', { 'aria-label': 'Theme', onchange: (e) => { document.documentElement.dataset.theme = e.target.value; } }, el('option', { value: 'dark' }, 'Jellyfin dark (default)'), el('option', { value: 'light' }, 'Light'), el('option', { value: 'violet' }, 'Custom violet')));
  document.body.prepend(bar); const q = new URLSearchParams(location.hash.slice(1)); if (q.get('theme')) { document.documentElement.dataset.theme = q.get('theme'); bar.querySelector('select').value = q.get('theme'); } return bar;
}
const params = () => new URLSearchParams(location.hash.slice(1));
// ---- catalog of the fictional library (used by the picker, the franchises and the editor)
const SH = (name, year, lib, seasons, eps) => ({ id: name.toLowerCase().replace(/\W+/g, '-'), name, year, type: 'Series', lib, seasons, eps });
const catalog = [
  SH('Orion Show', 2010, 'Shows', 3, 24), SH('Vega Show', 2012, 'Shows', 2, 20), SH('Nova Chronicles', 2015, 'Anime', 4, 26), SH('Arena Weekly', 2000, 'Shows', 2, 20),
  SH('Quasar Academy', 2018, 'Anime', 2, 12), SH('Harbor Lights', 2005, 'Shows', 5, 22), SH('Kilo Tales', 2021, 'Anime', 1, 13), SH('Echo Valley', 1998, 'Shows', 3, 18),
  ...['Nova Saga: Beginning', 'Nova Saga: Return', 'Nova Saga: End', 'Orion Show: The Film', 'Vega Origins', 'Arena Special 2001', 'Quasar Shorts', 'Harbor Lights: Reunion', 'Delta Force', 'Zulu Dawn', 'Mango 10', 'Echo Valley: Finale', 'Kilo Tales OVA']
    .map((n, i) => ({ id: n.toLowerCase().replace(/\W+/g, '-'), name: n, year: 1999 + ((i * 7) % 24), type: i % 5 === 4 ? 'Short' : 'Movie', lib: 'Movies' })),
];
const franchises = [
  { id: 'orion', name: 'Orion Universe', sources: ['orion-show', 'vega-show', 'orion-show-the-film', 'vega-origins'], status: 'ok', libs: ['Shows'], hide: true, views: ['Default', 'Chronological watch'] },
  { id: 'nova', name: 'Nova Saga', sources: ['nova-saga-beginning', 'nova-saga-return', 'nova-saga-end'], status: 'ok', libs: ['Movies'], hide: true, views: ['Default'], movieOnly: true },
  { id: 'arena', name: 'Arena Weekly Complete', sources: ['arena-weekly', 'arena-special-2001'], status: 'warn', libs: [], hide: false, views: ['Default'] },
  { id: 'harbor', name: 'Harbor Lights', sources: ['harbor-lights', 'harbor-lights-reunion'], status: 'ok', libs: [], hide: false, views: ['Default'] },
  { id: 'quasar', name: 'Quasar Collection', sources: ['quasar-academy', 'quasar-shorts'], status: 'bad', libs: ['Anime'], hide: true, views: ['Default'], note: '1 source missing from the library' },
  { id: 'echo', name: 'Echo Valley', sources: ['echo-valley', 'echo-valley-finale'], status: 'ok', libs: [], hide: false, views: ['Default'] },
];
const byId = (id) => catalog.find((c) => c.id === id);
