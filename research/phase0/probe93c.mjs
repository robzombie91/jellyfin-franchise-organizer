import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
await session(base, resolve(out), async ({ js, waitFor, navigate, sleep }) => {
  const fr = Object.fromEntries((await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises'), dataType:'json'})`)).Items.map((f) => [f.Name, f.Id]));
  await js(`(location.hash = '#/franchise?id=${fr['Long Franchise']}', 1)`);
  await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'p', 40000); await sleep(1000);
  await js(`(document.querySelector('.foEpRow').scrollLeft = 1e6, 1)`); await sleep(1500);
  console.log(await js(`JSON.stringify(performance.getEntriesByType('resource').filter((r) => /Items/.test(r.name) && /Franchise/.test(r.name)).map((r) => r.name.replace(/^.*Franchise/, '').slice(-150)))`));
});
