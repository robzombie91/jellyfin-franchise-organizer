// Phase 9.0b: performance baselines of the CURRENT (0.3.2.2) interface in the isolated instance. Read-only except PUT Presentation with unchanged values.
// Usage: node perf9.mjs <base> <outdir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
const stat = (a) => { const s = [...a].sort((x, y) => x - y); return { n: s.length, min: Math.round(s[0]), median: Math.round(s[Math.floor(s.length / 2)]), max: Math.round(s.at(-1)) }; };
const res = {};
await session(base, resolve(out), async ({ js, waitFor, sleep, navigate }) => {
  const admin = (p) => js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/${p}'), dataType:'json'})`);
  const fr = (await admin('Franchises')).Items; const id = (n) => fr.find((f) => f.Name === n)?.Id;
  const POK = id('Pokémon'), DIG = id('Digimon');
  const timeit = (expr, n = 7) => js(`(async () => { const t = []; for (let i = 0; i < ${n}; i++) { const s = performance.now(); await (${expr}); t.push(performance.now() - s); } return t; })()`).then(stat);
  const ajax = (p, q = '') => `ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/${p}'${q}), dataType:'json'})`;
  // --- API latencies (browser to server, ms)
  res.api = {
    adminList: await timeit(ajax('Admin/Franchises')),
    adminDetailPokemon: await timeit(ajax(`Admin/Franchises/${POK}`)),
    adminDetailDigimon: await timeit(ajax(`Admin/Franchises/${DIG}`)),
    libraryEntries: await timeit(ajax('LibraryEntries')),
  };
  const dp = await admin(`Franchises/${POK}`); const v = dp.Views[0].Id;
  for (const [label, order, limit] of [['manual50', 'manual', 50], ['chrono50', 'chronological', 50], ['chrono200', 'chronological', 200]]) {
    res.api['timelinePokemon_' + label] = await timeit(ajax(`Franchises/${POK}/Views/${v}/Timeline`, `, {order:'${order}', startIndex: 0, limit: ${limit}}`));
  }
  res.api.timelinePokemonDeepPage = await timeit(ajax(`Franchises/${POK}/Views/${v}/Timeline`, `, {order:'chronological', startIndex: 1250, limit: 50}`));
  res.api.sectionsPokemon = await timeit(ajax(`Franchises/${POK}/Views/${v}/Sections`));
  res.api.searchSeriesMovies = await timeit(`ApiClient.getItems(ApiClient.getCurrentUserId(), { SearchTerm: 'pok', IncludeItemTypes: 'Series,Movie', Recursive: true, Limit: 20 })`);
  const pres = await admin(`Franchises/${POK}/Presentation`);
  res.api.savePresentationUnchanged = await timeit(`ApiClient.ajax({type:'PUT', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${POK}/Presentation'), data: JSON.stringify({ShowInLibrary:${pres.ShowInLibrary}, HideOriginals:${pres.HideOriginals}}), contentType:'application/json'})`, 5);
  res.counts = { franchises: fr.length, pokemonSources: dp.Sources.length, timelineTotal: (await js(ajax(`Franchises/${POK}/Views/${v}/Timeline`, `, {order:'chronological', limit: 1}`))).TotalRecordCount };

  // --- page measurements
  const page = async (label, hash, ready, settle = 3000) => {
    await js(`(location.hash = '#/home', 1)`); await sleep(800);
    await js(`(performance.clearResourceTimings(), window.__t0 = performance.now(), location.hash = '${hash}', 1)`);
    await waitFor(ready, label); const tReady = await js(`performance.now() - window.__t0`);
    await sleep(settle);
    const m = await js(`(() => { const r = performance.getEntriesByType('resource');
      return { readyMs: 0, dom: document.getElementsByTagName('*').length, requests: r.length, foApi: r.filter(x => x.name.includes('FranchiseOrganizer')).length, itemsApi: r.filter(x => /\\/Items|\\/Shows/.test(x.name)).length,
        images: r.filter(x => /\\/Images\\//.test(x.name)).length, imageBytes: Math.round(r.filter(x => /\\/Images\\//.test(x.name)).reduce((a, x) => a + (x.transferSize || 0), 0) / 1024), totalKB: Math.round(r.reduce((a, x) => a + (x.transferSize || 0), 0) / 1024),
        cards: document.querySelectorAll('.foCard,.foRow,.card').length, jsHeapMB: performance.memory ? Math.round(performance.memory.usedJSHeapSize / 1048576) : null }; })()`);
    m.readyMs = Math.round(tReady); res.pages = res.pages || {}; res.pages[label] = m;
  };
  await page('adminPage', '#/configurationpage?name=FranchiseOrganizer', `document.querySelectorAll('#foFranchises *').length > 3`);
  await page('franchisePokemon_flat', `#/franchise?id=${POK}`, `!!document.getElementById('foApp') && document.querySelectorAll('.foCard,.foRow').length > 3`);
  await page('franchisePokemon_chrono', `#/franchise?id=${POK}&mode=chronological`, `document.querySelectorAll('.foRow').length >= 50`);
  await page('franchiseDigimon_flat', `#/franchise?id=${DIG}`, `!!document.getElementById('foApp') && document.querySelectorAll('.foCard,.foRow').length > 3`);
  // timeline fully scrolled (all 1,297 rows): DOM growth
  await js(`(location.hash = '#/franchise?id=${POK}&mode=chronological', 1)`); await sleep(2500);
  const grown = await js(`(async () => { const t = performance.now(); for (let i = 0; i < 40; i++) { const b = [...document.querySelectorAll('.foMore')].find(x => /Load more/.test(x.textContent)); if (!b) break; b.click(); await new Promise(r => setTimeout(r, 400)); } return { ms: Math.round(performance.now() - t), rows: document.querySelectorAll('.foRow').length, dom: document.getElementsByTagName('*').length, images: document.querySelectorAll('.foRow .foImage, .foRow img').length }; })()`);
  res.pages.pokemonTimelineFullyLoaded = grown;
  // Admin editor open on the large franchise
  await js(`(location.hash = '#/configurationpage?name=FranchiseOrganizer', 1)`); await sleep(2500);
  await js(`(window.__t1 = performance.now(), [...document.querySelectorAll('#foFranchises button, #foFranchises a')].find(b => /edit|manage|open/i.test(b.textContent))?.click(), 1)`);
  await sleep(4000);
  res.pages.adminEditorOpen = await js(`({ dom: document.getElementsByTagName('*').length, panel: !!document.querySelector('.foPanel'), panelDom: document.querySelector('.foPanel')?.getElementsByTagName('*').length || 0 })`);
});
console.log(JSON.stringify(res, null, 1));
