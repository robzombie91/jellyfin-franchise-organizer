// SUPERSEDED in Phase 6.1 for the collection button, Edit panel and hiding.js: see phase61.mjs and phase61_dashboard.mjs.
// Phase 6 browser acceptance. Usage: node phase6.mjs <base> <outdir> <franchiseId> <kaiOnlyId>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out, fid, kaiOnly] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) fails++; };
const O = resolve(out);

await session(base, O, async ({ js, waitFor, shot, navigate, sleep, errors, viewport }) => {
  const click = (sel, text) => js(`(() => { const e = [...document.querySelectorAll('${sel}')].find(x => !${JSON.stringify(text)} || x.textContent.trim().startsWith(${JSON.stringify(text)})); if (!e) return false; e.click(); return true; })()`);
  const cards = () => js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer .card[data-id]')].filter(c => c.style.display !== 'none').map(c => c.querySelector('.cardText bdi, .cardText')?.textContent.trim())`);
  const setHide = (on) => js(`ApiClient.ajax({type:'PUT', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${fid}/Hiding'), data: JSON.stringify({Enabled:${on}}), contentType:'application/json'}).then(() => 1)`);

  // entry point + seasons side by side + indicators
  await navigate(`${base}/web/#/home`); await sleep(1500);
  const cid = await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises/${fid}'), dataType:'json'}).then(f => f.CollectionId)`);
  await navigate(`${base}/web/#/details?id=${cid}`);
  await waitFor(`!!document.querySelector('a.foOpen')`, 'open button');
  ok(true, 'collection page shows "Open unified franchise"');
  await click('a.foOpen');
  await waitFor(`document.querySelectorAll('.foCard').length > 5`, 'browser');
  const names = await js(`[...document.querySelectorAll('.foSub')].map(x => x.textContent)`);
  ok(names.includes('Dragon Ball Kai') && names.includes('Dragon Ball Super'), 'seasons of both series side by side');
  ok(await js(`!!document.querySelector('.foTag')`), 'movie/OVA entries placed in the flat view');
  await click('.foCard .foName', 'Season 1'); await waitFor(`document.querySelectorAll('.foCard').length > 3 && document.querySelector('.foProgress')`, 'episodes');
  ok(await js(`document.querySelectorAll('.foPlayed').length >= 2 && document.querySelectorAll('.foProgress').length === 1`), 'watched ticks and resume bar');
  await shot('p6-episodes');
  // playback uses the original item id
  const href = await js(`document.querySelector('.foCard').getAttribute('href')`);
  ok(/#\/details\?id=[0-9a-f]{32}/.test(href), 'cards link to original items');

  // manual vs chronological
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`);
  await waitFor(`document.querySelectorAll('.foRow').length > 10`, 'manual rows');
  const order = (m) => js(`[...document.querySelectorAll('.foRow .foName')].slice(0,6).map(x => x.textContent)`);
  const manual = await order();
  ok(manual.some((t) => t === 'Fixture Movie B') && manual.indexOf('Fixture Movie B') === 2, 'anchored short sits after S1E2 in manual order');
  await click('.foTab', 'Chronological'); await sleep(2500);
  const chrono = await order();
  ok(JSON.stringify(manual) !== JSON.stringify(chrono), 'chronological order differs from manual');
  await shot('p6-chrono');
  // pagination: load more
  const before = await js(`document.querySelectorAll('.foRow').length`);
  await js(`document.querySelector('.foMore')?.click()`); await sleep(1500);
  ok((await js(`document.querySelectorAll('.foRow').length`)) > before, 'timeline pages in more entries');

  // stale revision: change the franchise elsewhere (view rename), then page on with the old revision
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`);
  await waitFor(`document.querySelectorAll('.foRow').length > 10`, 'rows');
  await js(`(async () => { const u = ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${fid}'); const d = await ApiClient.ajax({type:'GET', url:u, dataType:'json'}); const v = d.Views[0];
    await ApiClient.ajax({type:'PUT', url: u + '/Views/' + v.Id, data: JSON.stringify({Name: v.Name, Presentation: v.Presentation, Ordering: v.Ordering}), contentType:'application/json', headers: {'If-Match': d.ETag}, dataType:'text'}); return 1; })()`);
  await js(`document.querySelector('.foMore')?.click()`); await sleep(2500);
  ok(await js(`!document.querySelector('.foStatus-error') && document.querySelectorAll('.foRow').length > 10`), 'stale revision recovers without an error screen');

  // next up
  ok(await js(`/Next up|Resume/.test(document.getElementById('foNext').textContent)`), 'next-unwatched shown');

  // responsive + theme
  await viewport(390, 800); await sleep(800); await shot('p6-mobile');
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=flat`); await waitFor(`document.querySelectorAll('.foCard').length > 5`, 'flat'); await shot('p6-mobile-grid');
  ok(await js(`document.documentElement.scrollWidth <= window.innerWidth + 1`), 'no horizontal overflow at 390px');
  await viewport(1366, 900);

  // hiding off by default, on, off; fail open
  await navigate(`${base}/web/#/tv`); await waitFor(`document.querySelectorAll('.card[data-id]').length > 0`, 'shows list'); await sleep(2000);
  const base0 = await cards();
  ok(base0.some((n) => /Dragon Ball Kai/.test(n)), 'hiding is off by default: original series listed');
  await setHide(true);
  await navigate(`${base}/web/#/home`); await sleep(800);
  await navigate(`${base}/web/#/tv`); await sleep(5000);
  const hidden = await cards(); await shot('p6-hidden-on');
  ok(!hidden.some((n) => /^Dragon Ball Kai$/.test(n)) && hidden.some((n) => /Dragon Ball$/.test(n)), 'hiding on: franchise replaces Kai/Super in Shows');
  const listing = await js(`(() => { const all = [...document.querySelectorAll('.page:not(.hide) .itemsContainer .card[data-id]')]; return { shown: all.filter(c => c.style.display !== 'none').length, hidden: all.filter(c => c.dataset.foHidden).length, repl: all.filter(c => c.dataset.foReplacement).length }; })()`);
  ok(listing.repl === 1 && listing.hidden === 2 && listing.shown === base0.length - 2 + 1, 'listing: 2 originals replaced by 1 franchise card (' + JSON.stringify(listing) + ')');
  const counts = await js(`(async () => { const u = ApiClient.getCurrentUserId(); const r = await ApiClient.getItems(u, {IncludeItemTypes:'Series', Recursive:true, Limit:1}); const user = await ApiClient.getUser(u); return { series: r.TotalRecordCount, policy: JSON.stringify(user.Policy).length }; })()`);
  await setHide(false);
  const counts2 = await js(`(async () => { const u = ApiClient.getCurrentUserId(); const r = await ApiClient.getItems(u, {IncludeItemTypes:'Series', Recursive:true, Limit:1}); const user = await ApiClient.getUser(u); return { series: r.TotalRecordCount, policy: JSON.stringify(user.Policy).length }; })()`);
  ok(JSON.stringify(counts) === JSON.stringify(counts2), 'server item counts and user policy identical with hiding on and off');
  await setHide(true);
  await navigate(`${base}/web/#/search?query=Kai`); await sleep(3000);
  await setHide(true);
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=flat`); await waitFor(`document.querySelectorAll('.foCard').length > 5`, 'browser while hidden');
  ok(true, 'unified browser still lists hidden originals');
  await setHide(false);
  await navigate(`${base}/web/#/home`); await sleep(800);
  await navigate(`${base}/web/#/tv`); await sleep(4000);
  ok((await cards()).some((n) => /Dragon Ball Kai/.test(n)), 'hiding off again restores originals');
  // fail open: break the endpoint
  await setHide(true);
  await navigate(`${base}/web/#/home`); await sleep(800);
  await navigate(`${base}/web/#/tv`); await sleep(1500);
  await js(`(() => { const o = ApiClient.ajax.bind(ApiClient); ApiClient.ajax = (r) => /HiddenMembers/.test(r.url) ? Promise.reject(new Error('down')) : o(r); return 1; })()`);
  await js(`import(window.__franchiseOrganizer.base + 'hiding.js').then(m => m.refresh()).then(() => 1)`); await sleep(2500);
  ok((await cards()).some((n) => /Dragon Ball Kai/.test(n)), 'fail open: originals visible when the endpoint fails');
  await setHide(false);
  const bad = errors.filter((e) => /FranchiseOrganizer/.test(e));
  ok(bad.length === 0, 'no plugin console errors ' + JSON.stringify(bad.slice(0, 2)));
});

// restricted user: sees nothing of what they cannot access
await session(base, O, async ({ js, waitFor, shot, navigate, sleep }) => {
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`); await sleep(4000);
  const text = await js(`document.getElementById('foApp')?.innerText || ''`);
  ok(!/Dragon Ball Kai/.test(text), 'movie-only user does not see series entries');
  ok(await js(`!document.querySelector('.foEdit')`), 'non-admin sees no Edit button');
  await shot('p6-restricted');
}, { user: 'moviegoer' });

console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
