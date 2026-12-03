// BUG-006 reproduction: where does a movie-only franchise card land in the Movies listing? Usage: node repro_bug006.mjs <base> <outdir>
import { session } from './bidi.mjs';
import { resolve } from 'node:path';
const [base, out] = process.argv.slice(2);
await session(base, resolve(out), async ({ js, waitFor, sleep, shot }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const M = `movies?topParentId=${views.Movies}&collectionType=movies`;
  await js(`(location.hash = '#/home', 1)`); await sleep(500);
  await js(`(location.hash = '#/${M}', 1)`);
  await waitFor(`document.querySelectorAll('.page:not(.hide) .card[data-id]').length >= 1`, 'movies');
  await sleep(4000);
  const info = await js(`(() => { const cs = [...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none');
    return { names: cs.map(c => (c.dataset.foFranchise ? '*' : '') + c.querySelector('.cardText').textContent.trim()), texts: cs.slice(0, 3).map(c => c.querySelector('.cardText').outerHTML),
      tabs: [...document.querySelectorAll('.page:not(.hide) .emby-tab-button')].map(t => t.textContent.trim()), next: !!document.querySelector('.page:not(.hide) .btnNextPage:not([disabled])'), sortbtn: !!document.querySelector('.page:not(.hide) .btnSort') }; })()`);
  const i = info.names.findIndex((n) => n.startsWith('*')); console.log('count', info.names.length, 'franchise at', i, 'neighbours', JSON.stringify(info.names.slice(Math.max(0, i - 2), i + 3)), 'first', info.names.slice(0, 3), 'last', info.names.slice(-2), 'next', info.next);
  await shot('77-movies');
});
