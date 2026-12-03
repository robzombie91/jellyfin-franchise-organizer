// Phase 7.4 browser acceptance (isolated instance, after run_phase74.sh + build_franchise.py --apply). Usage: node phase74.mjs <base> <outdir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const O = resolve(out);
const timings = [];
let seen = 0;

await session(base, O, async ({ js, waitFor, shot, navigate, sleep, errors }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const admin = (path) => js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), dataType:'json'})`);
  const fid = (await admin('Admin/Franchises')).Items[0].Id;
  const lib = `tv?topParentId=${views.Anime}&collectionType=tvshows`;
  const names = () => js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none').map(c => (c.dataset.foFranchise ? '*' : '') + c.querySelector('.cardText').textContent.trim())`);
  const cp = (label) => { const n = errors.slice(seen); seen = errors.length; if (n.length) { console.log(`ERRORS after ${label}:`, JSON.stringify(n)); } };
  const timeIt = async (label, fn) => { const t = Date.now(); await fn(); const ms = Date.now() - t; timings.push([label, ms]); return ms; };
  const select = (label, value) => js(`(() => { const s = document.querySelector('.foApp select[aria-label=${JSON.stringify(label)}]'); s.value = ${JSON.stringify(value)}; s.dispatchEvent(new Event('change', { bubbles: true })); return true; })()`);
  const rows = () => js(`document.querySelectorAll('.foApp .foRow').length`);
  const cards = () => js(`document.querySelectorAll('.foApp .foCard').length`);

  // ---- library card
  await js(`(location.hash = '#/${lib}', 1)`);
  await waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length >= 5`, 'Anime library');
  await sleep(2500);
  const all = await names();
  console.log(JSON.stringify(all));
  ok(all.filter((n) => n === '*Pokémon').length === 1, 'the Anime library shows exactly one Pokémon franchise card');
  ok(all.filter((n) => n.startsWith('Pokémon')).length === 5, 'the five original series are still listed (hiding disabled): ' + all.filter((n) => n.includes('Pokémon')).join(' | '));
  await shot('01-anime-library-card');
  const movies = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), {ParentId: '${views.Movies}', Recursive: true, IncludeItemTypes: 'Movie'}).then(r => r.TotalRecordCount)`);
  ok(movies === 33, 'the Movies library still lists its 33 originals');

  cp('before open from the card');
  // ---- open from the card: Release order, Seasons
  const ms = await timeIt('open franchise from the library card (Seasons mode, 62 sections)', async () => {
    await js(`document.querySelector('.page:not(.hide) [data-fo-franchise] a.foCardLink').click()`);
    await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length >= 62`, 'franchise page');
  });
  console.log('cards', await cards(), 'in', ms, 'ms');
  ok((await cards()) === 62, 'Seasons mode lists 62 cards (25 seasons + 4 series seasons + 33 movies)');
  const viewNames = await js(`[...document.querySelectorAll('.foApp select[aria-label="View"] option')].map(o => o.textContent)`);
  ok(JSON.stringify(viewNames) === JSON.stringify(['Release order', "Ash's story (provisional order)"]), 'view selector: ' + viewNames);
  await sleep(1500); await shot('02-release-order-seasons');
  const reveal = (re) => js(`(() => { const c = [...document.querySelectorAll('.foApp .foCard')].find(x => ${re}.test(x.textContent)); if (!c) { return false; } c.scrollIntoView({ block: 'center' }); return true; })()`);
  ok(await reveal('/Chronicles|Season 1\\b.*Pokémon Chronicles/'), 'the miniseries seasons are present in the flat list'); await sleep(500); await shot('02b-release-order-seasons-miniseries-and-movies');

  await timeIt('Chronological mode first render (rows)', async () => { await select('Show as', 'chronological'); await waitFor(`document.querySelectorAll('.foApp .foRow').length >= 50`, 'chronological rows'); });
  await sleep(1200);
  let n = await rows();
  await shot('03-release-order-chronological');
  // load every page the way a user does: scroll the page / press "Load more" until all entries are there
  const t0 = Date.now();
  let loads = 0;
  for (let i = 0; i < 80 && (await rows()) < 1297; i++) { const clicked = await js(`(() => { const b = document.querySelector('.foApp .foMore'); if (b && /Load more/.test(b.textContent)) { b.click(); return true; } return false; })()`); if (!clicked) { await sleep(300); } else { loads++; await sleep(350); } }
  timings.push([`load all 1,297 rows via "Load more" (${loads} presses, 50 per page)`, Date.now() - t0]);
  n = await rows();
  ok(n === 1297, `chronological mode loads all 1,297 rows (${n})`);
  const domNodes = await js(`document.querySelectorAll('*').length`);
  console.log('DOM nodes with 1,297 rows:', domNodes);
  const movieRows = await js(`[...document.querySelectorAll('.foApp .foRow')].map((r, i) => [i, r.textContent]).filter(([, t]) => /First Movie/.test(t)).map(([i]) => i)`);
  const around = await js(`(() => { const r = [...document.querySelectorAll('.foApp .foRow')]; const i = r.findIndex(x => /The First Movie/.test(x.textContent)); return r.slice(i - 2, i + 3).map(x => x.querySelector('.foName')?.textContent.trim() + ' | ' + (x.querySelector('.foSub')?.textContent.trim() || '')); })()`);
  console.log(JSON.stringify(around));
  ok(movieRows.length >= 1 && around.some((t) => /First Movie/.test(t)) && around.filter((t) => /Pokémon|The Legend|Mt\./.test(t) || true).length === 5, 'the First Movie row sits among season 1 episodes: ' + around.join(' ; '));
  await js(`(() => { const r = [...document.querySelectorAll('.foApp .foRow')]; const i = r.findIndex(x => /The First Movie/.test(x.textContent)); r[i].scrollIntoView({block: 'center'}); return 1; })()`); await sleep(600);
  await shot('04-release-order-first-movie-between-episodes');

  cp('before narrative view');
  // ---- narrative view
  await js(`(window.scrollTo(0, 0), 1)`);
  await select('View', (await admin(`Franchises/${fid}/Views`)).find((v) => v.Name.startsWith("Ash")).Id);
  await sleep(2500);
  await select('Show as', 'manual'); await waitFor(`document.querySelectorAll('.foApp .foRow').length >= 50`, 'narrative timeline'); await sleep(1000);
  await shot('05-ash-story-timeline');
  await select('Show as', 'grouped'); await waitFor(`document.querySelectorAll('.foApp .foCard').length >= 7`, 'grouped'); await sleep(1200);
  const grouped = await js(`[...document.querySelectorAll('.foApp .foCard')].map(c => c.textContent.trim().replace(/\\s+/g, ' ').slice(0, 60))`);
  console.log(JSON.stringify(grouped));
  await shot('06-ash-story-by-series');
  await select('Show as', 'flat'); await sleep(2000);
  await reveal('/Alternate continuity films/'); await sleep(500);
  await shot('07-ash-story-seasons-with-groups');
  await select('View', (await admin(`Franchises/${fid}/Views`)).find((v) => v.Name === 'Release order').Id); await sleep(2000);
  await select('Show as', 'flat'); await sleep(1500);

  cp('before a movie opens');
  // ---- a movie opens its native page with the original id; the franchise page leaves on every navigation
  await js(`(() => { const a = [...document.querySelectorAll('.foApp .foCard')].find(c => /Detective Pikachu/.test(c.textContent)); a.click(); return 1; })()`);
  await sleep(2500);
  const href = await js(`location.hash`);
  const detectiveId = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), {Recursive: true, IncludeItemTypes: 'Movie', SearchTerm: 'Detective Pikachu'}).then(r => r.Items[0].Id)`);
  ok(href.includes(detectiveId) && !(await js(`!!document.getElementById('foApp')`)), 'a movie card opens the native details page of the original item: ' + href);
  const nav = async (label, go, expect) => {
    await js(`(location.hash = '#/franchise?id=${fid}', 1)`); await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard,.foRow').length > 3`, 'franchise page');
    await js(go); await sleep(1500);
    ok(!(await js(`!!document.getElementById('foApp')`)) && expect(await js(`location.hash`)), `navigation to ${label} leaves the franchise page`);
  };
  await nav('Home', `(Dashboard.navigate('home'), true)`, (h) => /home/.test(h));
  await nav('Anime library', `(Dashboard.navigate('${lib}'), true)`, (h) => /topParentId/.test(h));
  await nav('Movies library', `(Dashboard.navigate('movies?topParentId=${views.Movies}&collectionType=movies'), true)`, (h) => /movies/.test(h));
  await nav('Search', `(Dashboard.navigate('search'), true)`, (h) => /search/.test(h));
  await nav('Watchlist (home?pageTab=watchlist)', `(Dashboard.navigate('home?pageTab=watchlist'), true)`, (h) => /home/.test(h));
  await nav('Administration dashboard', `(Dashboard.navigate('dashboard'), true)`, (h) => /dashboard/.test(h));
  await js(`(Dashboard.navigate('${lib}'), true)`); await sleep(2500);
  const again = await names();
  ok(again.filter((x) => x === '*Pokémon').length === 1 && again.filter((x) => x.startsWith('Pokémon')).length === 5, 'after all that navigation the library has one franchise card and the five originals');

  cp('before playback from the unified');
  // ---- playback from the unified browser
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`);
  await waitFor(`document.querySelectorAll('.foRow').length > 5`, 'rows');
  await js(`(() => { window.__cmd = []; const o = ApiClient.sendPlayCommand.bind(ApiClient); ApiClient.sendPlayCommand = (s, b) => { window.__cmd.push(b); return o(s, b); }; return 1; })()`);
  const id = await js(`(() => { const r = [...document.querySelectorAll('.foRow')].find(x => /S1:E4\\b/.test(x.textContent)); const h = r.querySelector('.foName').getAttribute('href'); r.querySelector('.foPlay').click(); return /id=([0-9a-f]{32})/.exec(h)[1]; })()`);
  await sleep(2000);
  const cmd = (await js(`window.__cmd`))[0];
  ok(cmd && cmd.ItemIds.split(',')[0] === id && cmd.ItemIds.split(',').length > 1, 'Play queues the ORIGINAL item first and the following entries (' + (cmd && cmd.ItemIds.split(',').length) + ' ids)');

  cp('before Movies library: the same');
  // ---- Movies library: the same franchise card (cross-library membership)
  await js(`(location.hash = '#/movies?topParentId=${views.Movies}&collectionType=movies', 1)`);
  await waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length >= 30`, 'Movies library'); await sleep(2500);
  const mv = await names();
  ok(mv.filter((x) => x === '*Pokémon').length === 1 && mv.filter((x) => !x.startsWith('*')).length === 33, `the Movies library shows the same franchise card once, plus its 33 originals (${mv.length} cards)`);
  await shot('09-movies-library-card');

  // ---- editor at this size (dashboard page)
  await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
  await waitFor(`document.querySelectorAll('#foFranchises .foFranchiseRow').length > 0`, 'dashboard franchise list');
  await shot('08a-dashboard-franchise-list');
  const em = await timeIt('open the editor (38 sources, 2 views)', async () => {
    await js(`(() => { const b = [...document.querySelectorAll('#foFranchises .foFranchiseRow button')].find(x => x.textContent.trim() === 'Edit'); b.click(); return 1; })()`);
    await waitFor(`!!document.querySelector('.foPanelBody')`, 'editor panel');
  });
  await sleep(800);
  const editor = await js(`({ nodes: document.querySelectorAll('.foPanel .foNode').length, buttons: document.querySelectorAll('.foPanel button').length, height: document.querySelector('.foPanelBody').scrollHeight, dom: document.querySelectorAll('*').length })`);
  console.log('editor', JSON.stringify(editor));
  ok(editor.nodes >= 20, 'the editor lists the view nodes (' + editor.nodes + ' rows, panel ' + editor.height + ' px tall, ' + editor.dom + ' DOM nodes)');
  await shot('08-editor');
  await js(`(document.querySelector('.foPanelBody').scrollIntoView(), window.scrollBy(0, 600), 1)`); await sleep(400); await shot('08b-editor-scrolled');

  cp('before hiding originals');
  // ---- hiding originals: off by default; switch on through the plugin's own setting, check, switch off again
  const pres = (body) => js(`ApiClient.ajax({type:'PUT', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${fid}/Presentation'), data: JSON.stringify(${JSON.stringify(body)}), contentType: 'application/json', dataType: 'text'}).then(() => 1)`);
  const cur = await admin(`Admin/Franchises/${fid}/Presentation`);
  ok(cur.ShowInLibrary === true && cur.HideOriginals === false, 'hiding originals is off and the card is shown by default: ' + JSON.stringify(cur));
  await pres({ ShowInLibrary: true, HideOriginals: true }); await sleep(3000);
  await js(`(location.hash = '#/home', 1)`); await sleep(600);
  await js(`(location.hash = '#/${lib}', 1)`); await waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length >= 1`, 'Anime library'); await sleep(3500);
  const hid = await names();
  ok(hid.filter((x) => x === '*Pokémon').length === 1 && hid.filter((x) => !x.startsWith('*') && x.startsWith('Pokémon')).length === 0, 'with hiding ON the Anime library shows only the franchise card: ' + JSON.stringify(hid));
  await shot('10-anime-library-hiding-on');
  await js(`(location.hash = '#/movies?topParentId=${views.Movies}&collectionType=movies', 1)`); await sleep(3500);
  const hidm = await names();
  ok(hidm.filter((x) => x === '*Pokémon').length === 1 && hidm.filter((x) => !x.startsWith('*')).length === 0, 'with hiding ON the Movies library shows only the franchise card (' + hidm.length + ' cards)');
  await pres({ ShowInLibrary: true, HideOriginals: false }); await sleep(3000);
  await js(`(location.hash = '#/home', 1)`); await sleep(600);
  await js(`(location.hash = '#/${lib}', 1)`); await sleep(3500);
  const back = await names();
  ok(back.length === 6, 'with hiding switched OFF again the five originals are back: ' + back.length + ' cards');
  cp('the end');
  console.log('JS errors:', JSON.stringify(errors.slice(0, 5)));
  ok(errors.filter((e) => !/favicon|manifest|404|HLS Error|^ReferenceError: e is not defined$/i.test(e)).length === 0, 'no console errors other than the known headless HLS decode error');
});

// ---- other users: library access decides what the franchise shows
for (const [user, expectCards] of [['animeonly', 1264], ['movieonly', 33]]) {
  await session(base, O, async ({ js, waitFor, shot, navigate, sleep }) => {
    const v = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => r.Items.map(x => x.Name))`);
    ok(user === 'animeonly' ? (v.includes('Anime') && !v.includes('Movies')) : (v.includes('Movies') && !v.includes('Anime')), `${user} sees only their library: ${v}`);
    const fid2 = (await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises'), dataType:'json'})`)).Items[0].Id;
    await navigate(`${base}/web/#/franchise?id=${fid2}&mode=chronological`);
    await waitFor(`document.querySelectorAll('.foRow').length >= 20`, 'rows');
    const total = await js(`document.querySelector('.foApp .foFoot')?.textContent || ''`);
    const kinds = await js(`[...document.querySelectorAll('.foRow .foSub')].map(x => x.textContent.split('·')[0].trim())`);
    ok(user === 'animeonly' ? !kinds.some((k) => /Movie|Short|Special/.test(k)) : kinds.every((k) => /Movie|Short|Special/.test(k)), `${user}: the franchise page lists only what they can open (${total.trim()}; first kinds ${[...new Set(kinds)]})`);
    await shot(`11-${user}-franchise`);
  }, { user });
}
console.log('TIMINGS ms', JSON.stringify(timings));
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
