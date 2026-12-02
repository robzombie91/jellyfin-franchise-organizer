// Browser checks for the 0.3.0.0 -> 0.3.1.1 rehearsal (headless Firefox, disposable instance). Usage: node rehearse_031.mjs <base> <outdir> <read|edit>
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
const here = dirname(fileURLToPath(import.meta.url));
const { session } = await import(resolve(here, '../../research/phase0/bidi.mjs'));
const [base, out, mode] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + 'browser ' + m); if (!c) fails++; };

await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors }) => {
  const api = (method, path, body) => js(`ApiClient.ajax({type:'${method}', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), ${body ? `data: JSON.stringify(${JSON.stringify(body)}), contentType:'application/json',` : ''} dataType:'text'}).then(t => t ? JSON.parse(t) : null)`);
  const f = (await api('GET', 'Admin/Franchises')).Items[0];
  const fid = f.Id, name = f.Name;
  const cid = (await api('GET', `Admin/Franchises/${fid}`)).CollectionId;
  const library = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => r.Items.find(x => x.CollectionType === 'tvshows').Id)`);
  const cards = () => js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none').map(c => (c.querySelector('.cardText bdi, .cardText')?.textContent || '').trim())`);
  const shows = async () => {
    await navigate(`${base}/web/#/home`); await sleep(1000);
    await js(`(location.hash = '#/tv?topParentId=${library}&collectionType=tvshows', 1)`);
    await waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length > 0`, 'library list');
    await sleep(2500);
  };

  await shows();
  let names = await cards();
  await shot('r31-library');
  ok(names.filter((n) => n === name).length === 1, 'the franchise card appears once in its library list');
  ok(names.length >= 3, 'the original series are still listed (' + names.length + ' cards)');
  ok(await js(`document.querySelectorAll('[data-fo-hidden]').length === 0`), 'original-item hiding is off by default');
  await js(`document.querySelector('[data-fo-franchise] a.foCardLink').click()`);
  await waitFor(`document.querySelectorAll('.foCard').length > 3`, 'unified seasons');
  ok(await js(`location.hash.startsWith('#/franchise')`) && (await js(`[...new Set([...document.querySelectorAll('.foSub')].map(x => x.textContent))]`)).length >= 2, 'clicking the card opens the unified seasons of both series directly');
  ok(await js(`!!document.querySelector('.foPoster.defaultCardBackground .material-icons') && !document.querySelector('.foBackdrop')`), 'no artwork in these fixtures: native placeholder, no backdrop');
  await shot('r31-franchise');
  // 0.3.1.1 (BUG-002): Jellyfin's router (pushState) leaves the franchise page; the page must not stay as the main content
  for (const to of ['home', 'search', 'dashboard']) {
    await js(`(Dashboard.navigate('${to}'), true)`);
    await waitFor(`!document.getElementById('foApp')`, 'franchise page gone after navigating to ' + to);
    ok(await js(`location.hash.startsWith('#/${to}') && !document.body.classList.contains('foShown')`), 'navigating to ' + to + ' removes the franchise page and shows Jellyfin\'s own page');
    await js(`(history.back(), 1)`); await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 3`, 'Back reopens the franchise');
  }
  await navigate(`${base}/web/#/home`); await sleep(800);
  await js(`(location.hash = '#/details?id=${cid}', 1)`);
  await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 3`, 'collection URL shows the franchise');
  ok(true, 'the native collection URL shows the unified franchise page');
  await js(`(history.back(), 1)`); await sleep(1200);
  ok(await js(`!document.getElementById('foApp')`), 'Back leaves the franchise page');
  await js(`(location.hash = '#/details?id=${cid}&fo=native', 1)`); await sleep(3000);
  ok(await js(`!document.getElementById('foApp')`), 'fo=native shows the native collection');

  await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
  await waitFor(`document.querySelectorAll('#foFranchises .foFranchiseRow').length === 1`, 'dashboard');
  ok(await js(`document.querySelectorAll('#foFranchises input[type=checkbox]').length === 2 && !!document.querySelector('#foFranchises textarea')`), 'the dashboard lists the franchise with its switches and description');
  await shot('r31-dashboard');
  await navigate(`${base}/web/#/home`); await sleep(5000);
  ok(await js(`document.querySelectorAll('.homeSectionsContainer .section, .homeSectionsContainer .verticalSection').length > 0`), 'Home Screen Sections: the home page renders its sections');

  if (mode === 'edit') {
    // all through the dashboard
    const row = `document.querySelector('#foFranchises .foFranchiseRow')`;
    const dash = async () => { await navigate(`${base}/web/#/home`); await sleep(600); await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`); await waitFor(`document.querySelectorAll('#foFranchises .foFranchiseRow').length === 1`, 'dashboard'); };
    await dash();
    await js(`(() => { const t = ${row}.querySelector('textarea'); t.value = 'Rehearsal description.'; [...${row}.querySelectorAll('button')].find(b => b.textContent === 'Save description').click(); return 1; })()`); await sleep(1200);
    await js(`(() => { ${row}.querySelectorAll('input[type=checkbox]')[1].click(); return 1; })()`); await sleep(1200);
    await shows();
    names = await cards();
    ok(names.includes(name) && !names.some((n) => /Kai/.test(n)) && names.length >= 2, 'hiding on (dashboard): the card replaces the franchise\'s series in the list (' + names.length + ' cards)');
    await js(`document.querySelector('[data-fo-franchise] a.foCardLink').click()`);
    await waitFor(`!!document.querySelector('.foOverview')`, 'overview');
    ok((await js(`document.querySelector('.foOverview').textContent`)) === 'Rehearsal description.', 'the custom description shows on the franchise page');
    await dash();
    await js(`(() => { ${row}.querySelectorAll('input[type=checkbox]')[1].click(); return 1; })()`); await sleep(1200);
    await shows();
    names = await cards();
    ok(names.some((n) => /Kai/.test(n)) && await js(`document.querySelectorAll('[data-fo-hidden]').length === 0`), 'hiding off again restores the originals at once');
    await dash();
    await js(`(() => { [...${row}.querySelectorAll('button')].find(b => b.textContent === 'Edit').click(); return 1; })()`);
    await waitFor(`!!document.querySelector('#foEditor .foPanelBody')`, 'editor');
    await js(`(() => { document.querySelector('#foEditor [aria-label="New view name"]').value = 'Upgrade view'; [...document.querySelectorAll('#foEditor button')].find(b => b.textContent === 'Create view').click(); return 1; })()`); await sleep(1800);
    const d = await api('GET', `Admin/Franchises/${fid}`);
    ok(d.Views.some((v) => v.Name === 'Upgrade view'), 'a view created in the dashboard editor is stored');
    await shot('r31-editor');
    // library card off
    await dash();
    await js(`(() => { ${row}.querySelectorAll('input[type=checkbox]')[0].click(); return 1; })()`); await sleep(1200);
    await shows();
    ok(!(await cards()).includes(name), '"Show in library" off removes the card');
    await dash();
    await js(`(() => { ${row}.querySelectorAll('input[type=checkbox]')[0].click(); return 1; })()`); await sleep(1200);
  }
  ok(errors.filter((e) => /FranchiseOrganizer/.test(e)).length === 0, 'no plugin console errors');
});
console.log(fails ? `${fails} FAILED` : 'browser checks passed');
process.exit(fails ? 1 : 0);
