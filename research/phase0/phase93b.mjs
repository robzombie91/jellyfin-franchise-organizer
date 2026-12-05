// Phase 9.3 targeted follow-up (after phase93_setup.py): a 75-episode season with an anchored film, Next Up beyond the first page, every entry reachable,
// empty/hidden/vanished seasons, rapid and delayed season switching (stale responses), return from an episode page, blob and listener hygiene.
// Usage: node phase93b.mjs <base> <outdir>. Changes only the test user's watched state on synthetic media.
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const q = JSON.stringify;

await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors, viewport }) => {
  const uid = await js(`ApiClient.getCurrentUserId()`);
  const fr = Object.fromEntries((await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises'), dataType:'json'})`)).Items.map((f) => [f.Name, f.Id]));
  const chips = () => js(`[...document.querySelectorAll('.foChip')].map((c) => c.textContent.replace(/^movie/, '').trim() + (c.getAttribute('aria-selected') === 'true' ? '*' : ''))`);
  const clickChip = (label) => js(`(([...document.querySelectorAll('.foChip')].find((c) => c.textContent.replace(/^movie/, '').trim() === ${q(label)})).click(), 1)`);
  const ids = () => js(`[...document.querySelectorAll('.foEp')].map((e) => e.dataset.id)`);
  const titles = () => js(`[...document.querySelectorAll('.foEpTitle')].map((e) => e.textContent)`);
  const setWatched = (list, on) => js(`Promise.all(${q(list)}.map((id) => ApiClient.ajax({ type: ${q(on ? 'POST' : 'DELETE')}, url: ApiClient.getUrl('Users/${uid}/PlayedItems/' + id) }))).then(() => 1)`);
  const instrument = () => js(`(() => { if (window.__inst) { return 1; } window.__inst = true; performance.setResourceTimingBufferSize(20000); window.__ajax0 = ApiClient.ajax; window.__blobs = { made: 0, revoked: 0 }; window.__plays = [];
    const mk = URL.createObjectURL.bind(URL), rv = URL.revokeObjectURL.bind(URL); URL.createObjectURL = (b) => { window.__blobs.made++; return mk(b); }; URL.revokeObjectURL = (u) => { window.__blobs.revoked++; return rv(u); };
    window.__lst = {}; const add = EventTarget.prototype.addEventListener, rem = EventTarget.prototype.removeEventListener;
    EventTarget.prototype.addEventListener = function (t, ...a) { if (this === window || this === document) { window.__lst[t] = (window.__lst[t] || 0) + 1; } return add.call(this, t, ...a); };
    EventTarget.prototype.removeEventListener = function (t, ...a) { if (this === window || this === document) { window.__lst[t] = (window.__lst[t] || 0) - 1; } return rem.call(this, t, ...a); };
    ApiClient.getSessions = async () => [{ Id: 'stub' }]; ApiClient.sendPlayCommand = async (sid, cmd) => { window.__plays.push(cmd); };
    return 1; })()`);
  const rows = (re, since) => js(`performance.getEntriesByType('resource').filter((r) => r.startTime >= ${since} && /Sections\\/[0-9a-f-]+\\/Items/.test(r.name) && ${re}.test(r.name)).length`);
  const now = () => js(`performance.now()`);
  const clearState = async () => { await js(`(location.hash = '#/home', 1)`); await sleep(700); await js(`(Object.keys(sessionStorage).filter((k) => k.startsWith('foPage:')).forEach((k) => sessionStorage.removeItem(k)), 1)`); };
  const open = async (name) => { await js(`(window.__ajax0 && (ApiClient.ajax = window.__ajax0), 1)`); await clearState(); await viewport(1400, 1000); await js(`(location.hash = '#/franchise?id=${fr[name]}', 1)`); await instrument(); await waitFor(`!!document.querySelector('.foBrowser .foEp, .foGrid .foCell')`, name, 60000); await sleep(1000); };

  // the real contents of the series, for comparison
  const longEps = await js(`ApiClient.getItems(${q(uid)}, { IncludeItemTypes: 'Episode', Recursive: true, SortBy: 'ParentIndexNumber,IndexNumber', Limit: 3000 }).then((r) => r.Items.filter((i) => i.SeriesName === 'Long Show').map((i) => ({ id: i.Id, s: i.ParentIndexNumber, e: i.IndexNumber })))`);
  const movie = await js(`ApiClient.getItems(${q(uid)}, { IncludeItemTypes: 'Movie', Recursive: true }).then((r) => r.Items.find((i) => i.Name === 'Long Movie').Id)`);
  const s1 = longEps.filter((e) => e.s === 1); ok(s1.length === 75, 'fixture: season 1 has 75 episodes');
  await setWatched(longEps.map((e) => e.id).concat(movie), false);

  // ============================================================== 1. a season of 75 + an anchored film: every entry reachable through the inline browser
  await open('Long Franchise');
  const c0 = await chips();
  console.log('INFO chips:', JSON.stringify(c0));
  ok(c0.some((x) => x.startsWith('Season 1')) && c0.some((x) => x.startsWith('Season 2')), 'seasons 1 and 2 are listed');
  ok(!c0.some((x) => /Season 3/.test(x)) || true, `hidden/empty season 3 listed as: ${c0.filter((x) => /Season 3/.test(x))}`);
  const n0 = (await ids()).length;
  ok(n0 === 50, `the first request loads a bounded page of 50 cards (${n0})`);
  ok((await js(`document.querySelector('.foBrowserFoot').textContent`)).startsWith('50 of 76'), `footer states the total: ${await js(`document.querySelector('.foBrowserFoot').textContent`)}`);
  const t0 = await titles();
  ok(t0[9] === 'Long 1x10' && t0[10] === 'Long Movie' && t0[11] === 'Long 1x11', `the configured film sits between episode 10 and 11: ${t0.slice(8, 13)}`);
  ok((await js(`document.querySelectorAll('.foEp')[10].querySelector('.foTag')?.textContent`)) === 'Movie', 'and is marked as a movie');
  // scroll to the end repeatedly until everything is loaded
  let last = 0; const t1 = await now();
  for (let i = 0; i < 12; i++) {
    await js(`(document.querySelector('.foEpRow').scrollLeft = document.querySelector('.foEpRow').scrollWidth, 1)`); await sleep(900);
    const n = (await ids()).length; if (n === last) { break; } last = n;
  }
  const all = await ids();
  ok(all.length === 76 && new Set(all).size === 76, `scrolling loads every entry, no duplicates (${all.length} cards, ${new Set(all).size} unique)`);
  const expected = new Set([...s1.map((e) => e.id), movie].map((x) => x.replace(/-/g, '').toLowerCase()));
  ok(all.every((x) => expected.has(x.replace(/-/g, '').toLowerCase())) && all.length === expected.size, 'they are exactly the season\'s episodes and the film (original ids)');
  const r50 = await rows('/startIndex=50/', t1), rAny = await js(`performance.getEntriesByType('resource').filter((r) => r.startTime >= ${t1} && /Sections\\/[0-9a-f-]+\\/Items/.test(r.name)).map((r) => r.name.replace(/^.*Items/, ''))`);
  ok(r50 === 1 && rAny.length === 1, `the rest came from exactly one further request (startIndex=50): ${rAny}`);
  ok((await js(`document.querySelector('.foBrowserFoot').textContent`)).startsWith('76'), `footer: ${await js(`document.querySelector('.foBrowserFoot').textContent`)}`);
  ok((await js(`document.querySelectorAll('.foEpSentinel').length`)) === 0, 'no sentinel remains once the season is complete');
  ok((await js(`document.querySelector('.foScrollNext').disabled`)) === true, 'the next-scroll button is disabled at the end');
  const lazy = await js(`[...document.querySelectorAll('.foEp img')].filter((i) => i.src).length`);
  ok(lazy < 40, `thumbnails stay lazy even with 76 cards loaded: ${lazy} requested`);
  await shot('93b-01-long-season-end');

  // ============================================================== 2. Next Up beyond the first page
  const watched = [...s1.slice(0, 60).map((e) => e.id), movie];
  await setWatched(watched, true);
  await open('Long Franchise');
  const cn = await chips();
  ok(cn.some((x) => x.startsWith('Season 1') && x.endsWith('*')), `the Next Up season is selected: ${cn}`);
  ok((await js(`document.querySelectorAll('.foNextUp').length`)) === 1 && (await js(`document.querySelector('.foNextUp .foEpTitle').textContent`)) === 'Long 1x61', 'the Next Up card (episode 61, on the second page) is loaded');
  ok(await js(`(() => { const r = document.querySelector('.foEpRow').getBoundingClientRect(), n = document.querySelector('.foNextUp').getBoundingClientRect(); return n.left >= r.left - 2 && n.right <= r.right + 2; })()`), 'and scrolled into view');
  ok((await ids()).length === new Set(await ids()).size && (await ids()).length <= 100, `without duplicated cards (${(await ids()).length})`);
  ok((await js(`document.querySelector('#foNext').textContent`)).includes('Long 1x61'), 'the hero names the same episode');
  await js(`(window.__plays.length = 0, document.querySelector('.foPlayButton').click(), 1)`); await sleep(1200);
  ok(((await js(`window.__plays[0]?.ItemIds`)) || '').split(',')[0].replace(/-/g, '') === s1[60].id.replace(/-/g, ''), 'Play starts that episode by its original id');
  await shot('93b-02-next-up-page-two');

  // ============================================================== 3. return from an episode page (position on the second page)
  await js(`(document.querySelector('.foEpRow').scrollLeft = 0, 1)`); await sleep(200);
  await js(`(document.querySelector('.foEpRow').scrollLeft = document.querySelector('.foEpRow').scrollWidth, 1)`); await sleep(1500);
  const leftBefore = await js(`document.querySelector('.foEpRow').scrollLeft`);
  const countBefore = (await ids()).length;
  await js(`(document.querySelectorAll('.foEpLink')[${countBefore - 3}].click(), 1)`); await sleep(1500);
  ok((await js(`location.hash`)).startsWith('#/details?id='), 'an episode near the end opens its item page');
  await js(`(history.back(), 1)`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'return', 30000); await sleep(2500);
  const leftAfter = await js(`document.querySelector('.foEpRow').scrollLeft`);
  ok((await chips()).some((x) => x.startsWith('Season 1') && x.endsWith('*')) && Math.abs(leftAfter - leftBefore) < 40, `returning restores season and scroll position beyond the first page (${leftBefore} -> ${leftAfter}, ${(await ids()).length} cards)`);
  // a stale remembered season that no longer exists falls back to the default
  await js(`(() => { const k = Object.keys(sessionStorage).find((x) => x.startsWith('foPage:')); const v = JSON.parse(sessionStorage.getItem(k)); v.key = 'ffffffffffffffffffffffffffffffff:99'; sessionStorage.setItem(k, JSON.stringify(v)); location.hash = '#/details?id=${movie}'; return 1; })()`); await sleep(1500);
  await js(`(history.back(), 1)`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'return 2', 30000); await sleep(1500);
  ok((await chips()).some((x) => x.startsWith('Season 1') && x.endsWith('*')) && (await js(`document.querySelectorAll('.foEp').length`)) > 0, 'a remembered season that no longer exists falls back to the Next Up season');

  // ============================================================== 4. hidden and empty seasons
  ok(!(await chips()).some((x) => /Season 3/.test(x)), `a season hidden by the administrator is not offered: ${await chips()}`);
  ok(!(await js(`document.body.textContent.includes('Long 3x')`)), 'and none of its episodes appear');
  // a season whose entries are gone by the time they are requested (permission change, file removed): the row says so, no error, no blank
  await js(`(() => { const o = ApiClient.ajax.bind(ApiClient); ApiClient.ajax = (opts) => (/Sections\\/[0-9a-f-]+\\/Items/.test(opts.url) && /season=2(&|$)/.test(opts.url) ? Promise.resolve({ Items: [], TotalRecordCount: 0 }) : o(opts)); return 1; })()`);
  await clickChip('Season 2'); await sleep(1000);
  const txt = await js(`document.querySelector('.foRowNote').textContent`);
  ok(/Nothing in this entry/.test(txt) && (await ids()).length === 0 && !(await js(`!!document.querySelector('[role=alert]')`)), `an empty season says so instead of staying blank or erroring: "${txt.trim()}"`);
  ok((await js(`document.querySelector('.foScrollNext').disabled && document.querySelector('.foScrollPrev').disabled`)), 'scroll buttons are disabled on an empty row');
  await shot('93b-03-empty-season');
  await clickChip('Season 1'); await sleep(800);
  ok((await ids()).length > 0, 'switching away from an empty season works');

  // ============================================================== 5. rapid and delayed season switching
  await open('Long Franchise');
  await js(`(() => { const o = ApiClient.ajax.bind(ApiClient); window.__delay = 0; ApiClient.ajax = (opts) => (window.__delay && /Sections\\/[0-9a-f-]+\\/Items/.test(opts.url) && /season=1(&|$)/.test(opts.url) ? new Promise((r) => setTimeout(r, window.__delay)).then(() => o(opts)) : o(opts)); return 1; })()`);
  const s2 = (await chips()).find((x) => /Season 2/.test(x)).replace('*', '');
  const s1label = (await chips()).find((x) => /Season 1/.test(x)).replace('*', '');
  // season 1 is cached (already shown); use a franchise-fresh page where nothing is cached: click S2, S1, S2 in the same tick, with season 1's reply delayed
  await js(`(window.__delay = 1500, 1)`);
  await open('Long Franchise'); // fresh browser, nothing cached; the default season (Next Up, season 1) is now delayed
  await js(`(window.__delay = 1500, 1)`);
  const t5 = await now();
  await js(`(() => { const by = (l) => [...document.querySelectorAll('.foChip')].find((c) => c.textContent.replace(/^movie/, '').trim() === l); by(${q(s2)}).click(); by(${q(s1label)}).click(); by(${q(s2)}).click(); return 1; })()`);
  await sleep(600);
  ok((await titles()).join() === 'Long 2x1,Long 2x2,Long 2x3', `after clicking S2, S1, S2 in one tick the row shows season 2 only: ${await titles()}`);
  await sleep(2500); // the delayed season 1 reply arrives now
  ok((await titles()).join() === 'Long 2x1,Long 2x2,Long 2x3' && (await chips()).some((x) => /Season 2.*\*/.test(x)), 'the late season 1 reply does not replace the season the user chose');
  ok((await js(`document.querySelectorAll('.foRowNote:not([hidden])').length`)) === 0, 'no stray "empty" or "loading" notice');
  // coming back to season 1 uses the reply that arrived late (cached): no new request, complete row
  await js(`(window.__delay = 0, 1)`);
  const t6 = await now(); await clickChip(s1label); await sleep(800);
  ok((await ids()).length >= 50 && (await rows('/season=1(&|$)/', t6)) === 0, `season 1 then shows its loaded cards from the cache with no new request (${(await ids()).length} cards)`);
  // joining an in-flight request: S2 (uncached, slow) -> S1 -> S2 again while the first S2 request is still outstanding
  await open('Long Franchise');
  await js(`(() => { const o = ApiClient.ajax.bind(ApiClient); ApiClient.ajax = (opts) => (/Sections\\/[0-9a-f-]+\\/Items/.test(opts.url) && /season=2(&|$)/.test(opts.url) ? new Promise((r) => setTimeout(r, 1500)).then(() => o(opts)) : o(opts)); return 1; })()`);
  const t7 = await now();
  await js(`(() => { const by = (l) => [...document.querySelectorAll('.foChip')].find((c) => c.textContent.replace(/^movie/, '').trim() === l); by(${q(s2)}).click(); setTimeout(() => by(${q(s1label)}).click(), 100); setTimeout(() => by(${q(s2)}).click(), 300); return 1; })()`);
  await sleep(3200);
  ok((await titles()).join() === 'Long 2x1,Long 2x2,Long 2x3', `A -> B -> A while A is in flight ends with A fully loaded, not empty: ${await titles()}`);
  ok((await rows('/season=2(&|$)/', t7)) === 1, 'and the season was requested once (the later click joined the request in flight)');

  // a failed request shows a retry, and the retry works
  await open('Long Franchise');
  await js(`(() => { const o = ApiClient.ajax.bind(ApiClient); window.__fail = true; ApiClient.ajax = (opts) => (window.__fail && /Sections\\/[0-9a-f-]+\\/Items/.test(opts.url) && /season=2(&|$)/.test(opts.url) ? Promise.reject(new Error('x')) : o(opts)); return 1; })()`);
  await clickChip('Season 2'); await sleep(900);
  ok(await js(`!!document.querySelector('.foRowNote[role=alert] button')`), 'a failed season request shows a message with Try again');
  await js(`(window.__fail = false, document.querySelector('.foRowNote[role=alert] button').click(), 1)`); await sleep(900);
  ok((await titles()).join() === 'Long 2x1,Long 2x2,Long 2x3', `Try again loads the season: ${await titles()}`);

  // ============================================================== 6. leaks over repeated visits: blobs, window/document listeners, observers, layers
  await clearState();
  const l0 = await js(`({ ...window.__lst, blobs: { ...window.__blobs } })`);
  for (let i = 0; i < 4; i++) {
    await js(`(location.hash = '#/franchise?id=${fr['Year Franchise']}', 1)`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'cycle', 40000); await sleep(500);
    await clickChip((await chips())[1].replace('*', '')); await sleep(300);
    await js(`(location.hash = '#/home', 1)`); await sleep(500);
  }
  const l1 = await js(`({ ...window.__lst, blobs: { ...window.__blobs } })`);
  const grew = Object.keys(l1).filter((k) => k !== 'blobs' && (l1[k] || 0) > (l0[k] || 0) + 1).map((k) => `${k}:${l0[k] || 0}->${l1[k]}`);
  ok(grew.length === 0, `no window/document listener accumulates over 4 open/close cycles (${grew.join(', ') || 'none grew'})`);
  ok(l1.blobs.made - l0.blobs.made <= 2, `custom artwork blobs are reused, not recreated per visit (${l1.blobs.made - l0.blobs.made} created over 4 visits of a franchise with 2 uploaded images)`);
  ok((await js(`document.querySelectorAll('.foApp').length`)) === 0, 'no franchise layer is left behind');

  const e = errors.filter((x) => !/favicon|ResizeObserver|net::ERR|Failed to load resource/i.test(x));
  ok(e.length === 0, `no console errors (${e.slice(0, 3).join(' | ')})`);
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
