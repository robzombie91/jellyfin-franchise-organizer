import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out, name, w] = process.argv.slice(2);
await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors, viewport }) => {
  await viewport(Number(w || 1400), 1000);
  const fr = (await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises'), dataType:'json'})`)).Items;
  const f = fr.find((x) => x.Name === name);
  await navigate(`${base}/web/#/franchise?id=${f.Id}`);
  await waitFor(`!!document.querySelector('.foBrowser, .foGrid')`, 'page', 40000);
  await sleep(3000);
  await shot('probe-' + name.replace(/\W/g, '_'));
  console.log(await js(`JSON.stringify({chips: [...document.querySelectorAll('.foChip')].map((c) => c.textContent + (c.classList.contains('foOn') ? '*' : '')), select: document.querySelector('.foSeasonSelect')?.value, eps: [...document.querySelectorAll('.foEp')].length, titles: [...document.querySelectorAll('.foEpTitle')].slice(0, 4).map((e) => e.textContent), next: document.querySelector('#foNext')?.textContent, meta: document.querySelector('#foMeta')?.textContent, sections: [...document.querySelectorAll('.foSectionTitle')].map((e) => e.textContent), requests: performance.getEntriesByType('resource').filter((r) => /FranchiseOrganizer/.test(r.name)).length})`));
  console.log('errors', JSON.stringify(errors));
});
