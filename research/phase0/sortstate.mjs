import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
await session(base, resolve(out), async ({ js, waitFor, sleep }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const dump = (label) => js(`Object.fromEntries(Object.keys(localStorage).filter(k => !/^(jellyfin_credentials|_deviceId|appStorage)/.test(k)).map(k => [k, localStorage.getItem(k).slice(0, 300)]))`).then((d) => console.log(label, JSON.stringify(d)));
  await js(`(location.hash = '#/movies?topParentId=${views.Movies}&collectionType=movies', 1)`);
  await waitFor(`document.querySelectorAll('.page:not(.hide) .card[data-id]').length >= 1`, 'movies'); await sleep(3000);
  await dump('BEFORE');
  await js(`(document.querySelector('button[title="Sort"]').click(), 1)`); await sleep(600);
  await js(`([...document.querySelectorAll('[role=menuitem]')].find(e => e.textContent.trim() === 'Name').click(), 1)`); await sleep(2500);
  await dump('AFTER name toggle');
  await js(`(document.querySelector('button[title="Sort"]').click(), 1)`); await sleep(600);
  await js(`([...document.querySelectorAll('[role=menuitem]')].find(e => /Release Date/i.test(e.textContent)).click(), 1)`); await sleep(2500);
  await dump('AFTER release date');
});
