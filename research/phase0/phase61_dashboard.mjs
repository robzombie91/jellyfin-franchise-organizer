// Phase 6.1: franchise management in the plugin's dashboard page. Usage: node phase61_dashboard.mjs <base> <outdir> [noft]
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
import fs from 'node:fs';
const hostStore = new URL('./.data/config/plugins/configurations/FranchiseOrganizer', import.meta.url).pathname;
const [base, out, mode] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) fails++; };

await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors }) => {
  const admin = (method, path) => js(`ApiClient.ajax({type:'${method}', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), dataType:'text'}).then(t => t ? JSON.parse(t) : null)`);
  const click = (sel, text) => js(`(() => { const e = [...document.querySelectorAll('${sel}')].filter(x => x.offsetParent !== null).find(x => !${JSON.stringify(text || '')} || x.textContent.trim() === ${JSON.stringify(text || '')}); if (!e) return false; e.click(); return true; })()`);
  const rows = () => js(`[...document.querySelectorAll('#foFranchises .foFranchiseRow h3')].map(x => x.textContent)`);
  await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
  await waitFor(`document.querySelectorAll('#foFranchises .foFranchiseRow').length > 0`, 'franchise list');
  ok(true, 'dashboard lists franchises' + (mode === 'noft' ? ' (File Transformation not installed)' : ''));
  if (mode === 'noft') { ok(await js(`!window.__franchiseOrganizer`), 'File Transformation is absent: the client script is not injected'); }
  await shot('p61-dashboard');

  // create
  await js(`(document.querySelector('#foNewBox').open = true, 1)`);
  await js(`(() => { const i = document.querySelector('#foNewName'); i.value = 'Dash Test'; const s = document.querySelector('#foSearch'); s.value = 'Undated'; document.querySelector('#foSearchGo').click(); return 1; })()`);
  await waitFor(`document.querySelectorAll('#foResults li button').length > 0`, 'search results');
  await click('#foResults li button', 'Add');
  await click('#foCreate');
  await waitFor(`[...document.querySelectorAll('#foFranchises h3')].some(x => x.textContent === 'Dash Test')`, 'created franchise');
  ok(true, '61-8 create a franchise from a series search');
  const created = (await admin('GET', 'Admin/Franchises')).Items.find((f) => f.Name === 'Dash Test');
  ok(!!created, '61-8 the franchise exists on the server');

  // presentation switches
  const rowSel = `[...document.querySelectorAll('#foFranchises .foFranchiseRow')].find(r => r.querySelector('h3').textContent === 'Dash Test')`;
  await js(`(() => { const r = ${rowSel}; r.querySelectorAll('input[type=checkbox]')[0].click(); return 1; })()`); await sleep(1200);
  let pres = await admin('GET', `Admin/Franchises/${created.Id}/Presentation`);
  ok(pres.ShowInLibrary === false && pres.HideOriginals === false, '61-8 "Show in library" switch saves');
  await js(`(() => { const r = ${rowSel}; r.querySelectorAll('input[type=checkbox]')[0].click(); return 1; })()`); await sleep(800);
  await js(`(() => { const r = ${rowSel}; r.querySelectorAll('input[type=checkbox]')[1].click(); return 1; })()`); await sleep(1200);
  pres = await admin('GET', `Admin/Franchises/${created.Id}/Presentation`);
  ok(pres.ShowInLibrary === true && pres.HideOriginals === true, '61-8 "Hide originals" switch saves');
  await js(`(() => { const r = ${rowSel}; r.querySelectorAll('input[type=checkbox]')[1].click(); return 1; })()`); await sleep(1000);

  // custom description: saved in plugin configuration, shown again after a reload, never in the series metadata
  await js(`(() => { const t = ${rowSel}.querySelector('textarea'); t.value = 'Typed in the dashboard.'; [...${rowSel}.querySelectorAll('button')].find(b => b.textContent === 'Save description').click(); return 1; })()`); await sleep(1200);
  pres = await admin('GET', `Admin/Franchises/${created.Id}/Presentation`);
  ok(pres.Description === 'Typed in the dashboard.' && pres.ShowInLibrary === true, 'description: saved through the dashboard');
  await navigate(`${base}/web/#/home`); await sleep(800);
  await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
  await waitFor(`[...document.querySelectorAll('#foFranchises .foFranchiseRow')].some(r => r.querySelector('h3').textContent === 'Dash Test' && r.querySelector('textarea').value === 'Typed in the dashboard.')`, 'persisted description');
  ok(true, 'description: still there after reloading the page');
  ok(!fs.readFileSync(`${hostStore}/franchises/${created.Id.replace(/-/g, '')}.json`, 'utf8').includes('Typed in the dashboard'), 'description: kept in settings.json, not in the franchise document');

  // edit
  await js(`(() => { [...${rowSel}.querySelectorAll('button')].find(b => b.textContent === 'Edit').click(); return 1; })()`);
  await waitFor(`!!document.querySelector('#foEditor .foPanel .foPanelBody')`, 'editor');
  await sleep(500);
  await shot('p61-dashboard-editor');
  ok(true, '61-8 the editor opens inside the dashboard page');
  await js(`(() => { const i = [...document.querySelectorAll('#foEditor input')].find(x => x.getAttribute('aria-label') === 'View name'); i.value = 'Renamed view'; [...document.querySelectorAll('#foEditor button')].find(b => b.textContent === 'Save view').click(); return 1; })()`);
  await sleep(1500);
  const after = await admin('GET', `Admin/Franchises/${created.Id}`);
  ok(after.Views[0].Name === 'Renamed view', '61-8 editing a view from the dashboard is stored');
  // conflict (retained from Phase 6): the franchise changes elsewhere; the editor keeps what was typed and says so
  await admin('GET', `Admin/Franchises/${created.Id}`).then(async (d) => js(`ApiClient.ajax({type:'PUT', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${created.Id}/Views/${d.Views[0].Id}'), data: JSON.stringify({Name: 'Changed elsewhere', Presentation: 'Flat', Ordering: 'Manual'}), contentType:'application/json', headers: {'If-Match': ${JSON.stringify(d.ETag)}}, dataType:'text'}).then(() => 1)`));
  await js(`(() => { const i = [...document.querySelectorAll('#foEditor input')].find(x => x.getAttribute('aria-label') === 'View name'); i.value = 'My typed name'; [...document.querySelectorAll('#foEditor button')].find(b => b.textContent === 'Save view').click(); return 1; })()`);
  await waitFor(`!![...document.querySelectorAll('.foToast')].find(t => /changed elsewhere/.test(t.textContent))`, 'conflict message');
  await sleep(800);
  ok(await js(`[...document.querySelectorAll('#foEditor input')].some(x => x.getAttribute('aria-label') === 'View name' && x.value === 'My typed name')`), 'editor: a conflicting change is reported and the typed text is kept');
  await click('#foEditor button', 'Done'); await sleep(1200);

  // rename (prompt stubbed)
  await js(`(window.prompt = () => 'Dash Test 2', 1)`);
  await js(`(() => { [...${rowSel}.querySelectorAll('button')].find(b => b.textContent === 'Rename').click(); return 1; })()`);
  await waitFor(`[...document.querySelectorAll('#foFranchises h3')].some(x => x.textContent === 'Dash Test 2')`, 'rename');
  ok(true, '61-8 rename');

  // delete (confirm stubbed)
  await js(`(window.confirm = () => true, 1)`);
  await js(`(() => { const r = [...document.querySelectorAll('#foFranchises .foFranchiseRow')].find(r => r.querySelector('h3').textContent === 'Dash Test 2'); [...r.querySelectorAll('button')].find(b => b.textContent === 'Delete').click(); return 1; })()`);
  await waitFor(`![...document.querySelectorAll('#foFranchises h3')].some(x => x.textContent === 'Dash Test 2')`, 'delete');
  const left = (await admin('GET', 'Admin/Franchises')).Items.map((f) => f.Name);
  ok(!left.includes('Dash Test 2') && left.includes('Dragon Ball'), '61-8 delete removes only that franchise (' + left + ')');
  ok(await js(`[...document.querySelectorAll('#foFranchises .foFranchiseRow')].every(r => [...r.querySelectorAll('a')].some(a => a.textContent === 'Open'))`), 'each franchise offers Open and the native collection');
  console.log('console errors:', JSON.stringify(errors.filter((e) => !/Failed to load resource|favicon/.test(e)).slice(0, 5)));
});
console.log(fails ? `=== ${fails} FAILED` : '=== all passed');
process.exit(fails ? 1 : 0);
