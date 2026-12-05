// Pokémon franchise page load time. Usage: node perf93.mjs <base> <outdir> cold|warm
// cold: a fresh browser session (empty HTTP cache) opened at the page. warm: the same session leaves for #/home and returns five times.
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out, mode] = process.argv.slice(2);
await session(base, resolve(out), async ({ js, waitFor, sleep }) => {
  const fr = Object.fromEntries((await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises'), dataType:'json'})`)).Items.map((f) => [f.Name, f.Id]));
  const load = async () => {
    await js(`(location.hash = '#/home', 1)`); await sleep(1200);
    await js(`(performance.setResourceTimingBufferSize(20000), performance.clearResourceTimings(), window.__t0 = performance.now(), window.__rd = 0, new MutationObserver((m, o) => { if (document.querySelector('.foBrowser .foEp')) { window.__rd = performance.now(); o.disconnect(); } }).observe(document.body, { childList: true, subtree: true }), location.hash = '#/franchise?id=${fr['Pokémon']}', 1)`);
    await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'page', 60000);
    const r = await js(`({ ms: Math.round(window.__rd - window.__t0), req: performance.getEntriesByType('resource').length, dom: document.querySelectorAll('*').length })`);
    await sleep(800); return r;
  };
  const runs = [];
  if (mode === 'cold') { await sleep(1000); runs.push(await load()); } else { await load(); for (let i = 0; i < 5; i++) { runs.push(await load()); } }
  console.log('RUNS', mode, JSON.stringify(runs));
});
