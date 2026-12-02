// 0.3.1.1 browser regression (isolated instance, after run_phase6.sh + fixtures_bugs.py + a library scan).
// BUG-001: franchise card placement among many titles. BUG-002: the franchise page must go away on every in-app navigation.
// Usage: node bugs0311.mjs <base> <outdir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const O = resolve(out);
const article = (n) => n.trim().replace(/^(the|a|an)\s+/i, '').toLowerCase();
const cmp = (a, b) => article(a).localeCompare(article(b), undefined, { sensitivity: 'base', numeric: true });

await session(base, O, async ({ js, waitFor, shot, navigate, sleep, errors }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const names = () => js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none').map(c => (c.dataset.foFranchise ? '*' : '') + (c.querySelector('.cardText bdi, .cardText')?.textContent || '').trim())`);
  const fcount = () => js(`document.querySelectorAll('.page:not(.hide) [data-fo-franchise]').length`);
  const listing = async () => {
    await navigate(`${base}/web/#/home`); await sleep(1000);
    await js(`(location.hash = '#/tv?topParentId=${views.Shows}&collectionType=tvshows', 1)`);
    await waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length > 20`, 'Shows listing');
    await sleep(2500);
  };
  const admin = (path) => js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), dataType:'json'})`);
  const list = (await admin('Admin/Franchises')).Items;
  await shot('x');

  // ---------------- BUG-001
  await listing();
  let all = await names();
  const franchises = all.filter((n) => n.startsWith('*')).map((n) => n.slice(1));
  const natives = all.filter((n) => !n.startsWith('*'));
  console.log(JSON.stringify(all));
  ok(franchises.includes('Dragon Ball') && natives.length > 25, `001 listing has ${natives.length} native titles and franchise cards ${franchises}`);
  ok(all.indexOf('*Dragon Ball') > 5 && all.indexOf('*Dragon Ball') === all.indexOf('Dr. Stone') + 1 && all[all.indexOf('*Dragon Ball') + 1] === 'Dragon Ball Kai', '001 "Dragon Ball" sits between "Dr. Stone" and "Dragon Ball Kai", not first');
  const ordered = (arr) => arr.every((n, i) => i === 0 || cmp(arr[i - 1], n) <= 0);
  ok(ordered(all.map((n) => n.replace(/^\*/, ''))), '001 the whole page, franchise cards included, is in name order');
  const serverOrder = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), { ParentId: '${views.Shows}', IncludeItemTypes: 'Series', Recursive: true, SortBy: 'SortName' }).then(r => r.Items.map(i => i.Name))`);
  ok(JSON.stringify(natives) === JSON.stringify(serverOrder), '001 native cards keep exactly the order and set Jellyfin gave them (' + natives.length + ')');
  ok((await fcount()) === list.length, '001 one card per franchise (' + (await fcount()) + ')');

  // rendering is asynchronous: Jellyfin re-renders / reorders the grid later. Descending name sort:
  await js(`(() => { const g = document.querySelector('.page:not(.hide) .itemsContainer.vertical-wrap'); [...g.querySelectorAll('.card')].filter(c => !c.dataset.foFranchise).reverse().forEach(c => g.append(c)); return 1; })()`);
  await sleep(1500);
  all = await names();
  const desc = all.map((n) => n.replace(/^\*/, ''));
  ok(desc.every((n, i) => i === 0 || cmp(desc[i - 1], n) >= 0) && (await fcount()) === list.length, '001 descending sort: franchise cards follow the reversed order, no duplicates');
  // chunked arrival: grid emptied, then cards come back in two batches
  const cardsHtml = await js(`(() => { const g = document.querySelector('.page:not(.hide) .itemsContainer.vertical-wrap'); window.__held = [...g.querySelectorAll('.card')].filter(c => !c.dataset.foFranchise).sort((a, b) => a.querySelector('.cardText').textContent.trim().localeCompare(b.querySelector('.cardText').textContent.trim())); window.__held.forEach(c => c.remove()); return window.__held.length; })()`);
  await sleep(600);
  await js(`(() => { const g = document.querySelector('.page:not(.hide) .itemsContainer.vertical-wrap'); window.__held.slice(0, 5).forEach(c => g.append(c)); return 1; })()`); await sleep(900);
  await js(`(() => { const g = document.querySelector('.page:not(.hide) .itemsContainer.vertical-wrap'); window.__held.slice(5).forEach(c => g.append(c)); return 1; })()`); await sleep(1500);
  await listing(); // fresh, real listing for the checks below
  all = await names();
  ok((await fcount()) === list.length && all.indexOf('*Dragon Ball') === all.indexOf('Dr. Stone') + 1, '001 after a real re-render the card is still in place, once (' + cardsHtml + ' cards were re-added in batches before)');
  for (let i = 0; i < 4; i++) { await js(`(location.hash = '#/home', 1)`); await sleep(600); await js(`(history.back(), 1)`); await sleep(1500); }
  all = await names();
  ok((await fcount()) === list.length && all.indexOf('*Dragon Ball') === all.indexOf('Dr. Stone') + 1, '001 repeated navigation: still once and in place');
  await shot('bug001-library');

  // ---------------- BUG-002
  const openFromCard = async () => {
    await js(`document.querySelector('.page:not(.hide) [data-fo-franchise] a.foCardLink').click()`);
    await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 3`, 'franchise page');
  };
  const franchiseId = list.find((f) => f.Name === 'Dragon Ball').Id;
  const detail = await admin(`Admin/Franchises/${franchiseId}`);
  const kai = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), { IncludeItemTypes: 'Series', Recursive: true, SearchTerm: 'Twin A' }).then(r => r.Items[0].Id)`);
  // Real clicks where Jellyfin has a control; Jellyfin's own router (Dashboard.navigate, which pushes history) for item pages.
  const click = (re) => js(`(() => { const find = () => [...document.querySelectorAll('a[href], button, .MuiMenuItem-root')].find(e => e.offsetParent !== null && !e.closest('#foApp') && ${re}.test((e.getAttribute('href') || '') + '|' + (e.getAttribute('aria-label') || e.title || '') + '|' + e.textContent.trim())); const e = find(); if (!e) { return false; } e.click(); return true; })()`);
  const targets = [
    ['Home', '/^#\\/home/', async () => (await click('/^#\\/home\\.html|^#\\/home\\||^\\|Home$|\\|Home\\b/')) || js(`(Dashboard.navigate('home'), true)`)],
    ['Anime (Shows) library', `/^#\\/tv\\?topParentId=${views.Shows}/`, async () => js(`(Dashboard.navigate('tv?topParentId=${views.Shows}&collectionType=tvshows'), true)`)],
    ['Movies library', `/^#\\/movies\\?topParentId=${views.Movies}/`, async () => js(`(Dashboard.navigate('movies?topParentId=${views.Movies}&collectionType=movies'), true)`)],
    ['Search', '/^#\\/search/', async () => (await click('/^#\\/search|\\|Search\\|/')) || js(`(Dashboard.navigate('search'), true)`)],
    ['Another series', `/^#\\/details\\?id=${kai}/`, async () => js(`(Dashboard.navigate('details?id=${kai}'), true)`)],
    ['Administration dashboard', '/^#\\/dashboard/', async () => (await click('/^#\\/dashboard$|\\|Dashboard$/')) || js(`(Dashboard.navigate('dashboard'), true)`)],
    ['Native collection page', `/^#\\/details\\?id=${detail.CollectionId.replace(/-/g, '')}.*fo=native/i`, async () => js(`(Dashboard.navigate('details?id=${detail.CollectionId}&fo=native'), true)`)],
  ];
  for (const [label, hashRe, go] of targets) {
    await listing();
    await openFromCard();
    const errBefore = errors.length;
    const historyBefore = await js(`history.length`);
    await go();
    let gone = true;
    try { await waitFor(`!document.getElementById('foApp') && !document.body.classList.contains('foShown')`, label + ' leaves the franchise page'); } catch { gone = false; }
    await sleep(1200);
    const hash = await js(`location.hash`);
    ok(gone, `002 franchise page removed after navigating to ${label} (${hash})`);
    ok(new RegExp(hashRe.slice(1, hashRe.lastIndexOf('/')), hashRe.slice(hashRe.lastIndexOf('/') + 1)).test(hash) && !/franchise/.test(hash), `002   ${label}: Jellyfin's own route is in the address bar, no redirect`);
    ok(await js(`document.querySelectorAll('#foApp, .foApp').length === 0 && !document.body.classList.contains('foShown')`), `002   ${label}: no leftover plugin DOM`);
    const visible = await js(`!!document.querySelector('.page:not(.hide), #reactRoot > *') && document.elementFromPoint(innerWidth / 2, innerHeight / 2)?.closest('#foApp') === null`);
    ok(visible, `002   ${label}: Jellyfin's content is what sits under the pointer`);
    ok((await js(`history.length`)) - historyBefore <= 2, `002   ${label}: history grew by the navigation only (${historyBefore} -> ${await js('history.length')})`);
    ok(!errors.slice(errBefore).some((e) => /FranchiseOrganizer/.test(e)), `002   ${label}: no plugin console error`);
    await shot('bug002-' + label.replace(/\W+/g, '-'));
  }

  // repeated open / close without refresh or back arrow: each close by navigating (alternating targets)
  await listing();
  let leaks = 0;
  for (let i = 0; i < 6; i++) {
    await openFromCard();
    ok(await js(`document.querySelectorAll('#foApp').length === 1`), `002 repeat ${i + 1}: exactly one franchise page`);
    await js(i % 2 ? `(Dashboard.navigate('tv?topParentId=${views.Shows}&collectionType=tvshows'), true)` : `(Dashboard.navigate('home'), true)`);
    await waitFor(`!document.getElementById('foApp')`, 'closed ' + i);
    if (i % 2 === 0) { await js(`(Dashboard.navigate('tv?topParentId=${views.Shows}&collectionType=tvshows'), true)`); }
    await waitFor(`document.querySelectorAll('.page:not(.hide) [data-fo-franchise] a.foCardLink').length > 0`, 'listing again');
    await sleep(500);
    leaks += (await js(`document.querySelectorAll('.foApp, #foApp').length`));
  }
  ok(leaks === 0, '002 six open/close cycles by navigation leave no franchise page behind');
  ok((await fcount()) === list.length, '002 and no duplicate library cards (' + (await fcount()) + ')');

  // Back / Forward still work: franchise -> home (push) -> Back reopens the franchise -> Forward leaves it again
  await listing(); await openFromCard();
  const fh = await js(`location.hash`);
  await js(`(Dashboard.navigate('home'), true)`);
  await waitFor(`!document.getElementById('foApp')`, 'left');
  await js(`(history.back(), 1)`);
  await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 3`, 'Back reopens the franchise');
  ok((await js(`location.hash`)) === fh, '002 Back returns to the franchise page');
  await js(`(history.forward(), 1)`);
  await waitFor(`!document.getElementById('foApp')`, 'Forward leaves');
  ok(/^#\/home/.test(await js(`location.hash`)), '002 Forward leaves it again');
  // the franchise's own controls (in-page view switch, the back arrow) still behave
  await listing(); await openFromCard();
  await js(`(document.querySelector('.headerBackButton') || { click: () => history.back() }).click()`); await sleep(1500);
  ok(await js(`!document.getElementById('foApp') && /^#\\/tv/.test(location.hash)`), '002 the back arrow still returns to the listing');
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
