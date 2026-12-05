import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
await session(base, resolve(out), async ({ js, waitFor, navigate, sleep }) => {
  const fr = Object.fromEntries((await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises'), dataType:'json'})`)).Items.map((f) => [f.Name, f.Id]));
  await navigate(`${base}/web/#/franchise?id=${fr['Year Franchise']}`);
  await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'p', 40000); await sleep(1500);
  console.log(await js(`JSON.stringify({nu: document.querySelectorAll('.foNextUp').length, num: document.querySelector('.foNextUp .foEpNum')?.textContent, first: document.querySelector('.foEpNum')?.textContent})`));
  await navigate(`${base}/web/#/home`); await sleep(1500);
  await js(`(window.__t0 = performance.now(), location.hash = '#/franchise?id=${fr['Pokémon']}', 1)`);
  await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'p', 60000); await sleep(2500);
  console.log(await js(`JSON.stringify(Object.entries(performance.getEntriesByType('resource').filter((r) => r.startTime >= window.__t0).reduce((m, r) => { const k = r.name.replace(/^https?:\\/\\/[^/]+/, '').replace(/[0-9a-f]{32}/g, 'ID').replace(/\\?.*/, ''); m[k] = (m[k] || 0) + 1; return m; }, {})))`));
});
