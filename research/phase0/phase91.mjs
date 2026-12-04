// Phase 9.1 isolated browser acceptance of the administration workspace (five tabs, Save/Cancel, If-Match, conflict, artwork, display libraries,
// custom sort name, keyboard, mobile). After run_phase77.sh (Anime = /media/tv, Movies = /media/movies). Usage: node phase91.mjs <base> <outdir>
// Creates and deletes its own franchise ("Workspace Test"); nothing else is changed.
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const q = (s) => JSON.stringify(s);

await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors, viewport }) => {
  const call = (method, path, body, etag) => js(`ApiClient.ajax({type:'${method}', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), dataType:'text'${etag ? `, headers: {'If-Match': ${q(etag)}}` : ''}${body ? `, data: JSON.stringify(${q(body)}), contentType: 'application/json'` : ''}}).then(t => t ? JSON.parse(t) : null)`);
  const click = (sel) => js(`(document.querySelector(${q(sel)}).click(), 1)`);
  const clickText = (text) => js(`(([...document.querySelectorAll('.foWsShell button, .foWsShell a')].find((b) => b.textContent.trim().includes(${q(text)}))).click(), 1)`);
  const type = (sel, value) => js(`(() => { const e = document.querySelector(${q(sel)}); e.value = ${q(value)}; e.dispatchEvent(new Event('input', { bubbles: true })); return 1; })()`);
  const text = (sel) => js(`document.querySelector(${q(sel)})?.textContent?.trim() || ''`);
  const visible = (sel) => js(`(() => { const e = document.querySelector(${q(sel)}); return !!e && !e.hidden && e.offsetParent !== null; })()`);
  const tab = async (k) => { await click(`#foWsTab-${k}`); await sleep(300); };

  // ---- fixture: one franchise of two Anime series
  for (const f of (await call('GET', 'Admin/Franchises')).Items) { if (f.Name === 'Workspace Test') { const d = await call('GET', `Admin/Franchises/${f.Id}`); await call('DELETE', `Admin/Franchises/${f.Id}?deleteCollection=true`, undefined, d.ETag); } }
  const series = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), {IncludeItemTypes:'Series', Recursive:true, Limit:2}).then(r => r.Items.map(i => i.Id))`);
  const created = await call('POST', 'Admin/Franchises', { Name: 'Workspace Test', SeriesIds: series });
  const id = created.Franchise.Id;
  await sleep(1500);
  const pres = () => call('GET', `Admin/Franchises/${id}/Presentation`);

  // ---- record every plugin call the page makes (method, url, headers, body)
  const open = async () => {
    await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
    await waitFor(`!!document.querySelector('.foWsShell .foWsItem')`, 'the workspace');
    await js(`(() => { if (!window.__calls) { window.__calls = []; const o = ApiClient.ajax.bind(ApiClient); ApiClient.ajax = (opts) => { window.__calls.push({ type: opts.type, url: opts.url, headers: opts.headers || null, data: opts.data || null }); return o(opts); }; } return 1; })()`);
  };
  await viewport(1400, 900); await open();
  await js(`(([...document.querySelectorAll('.foWsItem')].find((e) => e.textContent.includes('Workspace Test'))).click(), 1)`);
  await waitFor(`document.querySelector('.foWsHead h2')?.textContent.includes('Workspace Test')`, 'franchise selected'); await sleep(800);

  // ---- 1. five tabs, in order, with a screenshot of each
  const names = await js(`[...document.querySelectorAll('.foTab')].map((e) => e.textContent.trim())`);
  ok(JSON.stringify(names) === JSON.stringify(['Overview', 'Members', 'Viewing orders', 'Appearance', 'Advanced']), `five tabs: ${names}`);
  const shots = { overview: '91-01-overview', members: '91-02-members', orders: '91-03-viewing-orders', appearance: '91-04-appearance', advanced: '91-05-advanced' };
  for (const [k, file] of Object.entries(shots)) {
    await tab(k);
    ok(await js(`document.querySelector('#foWsTab-${k}').getAttribute('aria-selected') === 'true' && !!document.querySelector('.foWsPanel')?.textContent.trim()`), `tab ${k} renders`);
    await shot(file);
  }
  ok((await text('.foWsPanel')).includes('Danger zone'), 'Advanced: danger zone present');
  // keyboard: ArrowRight/ArrowLeft move between tabs
  await js(`(document.querySelector('#foWsTab-overview').focus(), document.querySelector('#foWsTab-overview').click(), 1)`);
  await js(`(document.querySelector('#foWsTab-overview').dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true })), 1)`); await sleep(300);
  ok(await js(`document.querySelector('#foWsTab-members').getAttribute('aria-selected') === 'true' && document.activeElement.id === 'foWsTab-members'`), 'keyboard: ArrowRight moves to the next tab and keeps focus on the tab strip');

  // ---- 2. unsaved state, Cancel, Save with If-Match and changed fields only
  await tab('appearance');
  ok(!(await visible('.foWsSavebar')), 'no unsaved bar before any change');
  await type('.foWsPanel textarea', 'Typed in the workspace.'); await type('#foWsSort', 'Zzz Workspace Sort');
  ok(await visible('.foWsSavebar') && await visible('.foWsUnsaved'), 'unsaved indicator and save bar appear after editing');
  await shot('91-06-unsaved');
  await clickText('Cancel'); await sleep(400);
  ok(!(await visible('.foWsSavebar')) && (await js(`document.querySelector('#foWsSort').value`)) === '', 'Cancel restores the saved values and hides the bar');
  await type('.foWsPanel textarea', 'Typed in the workspace.'); await type('#foWsSort', 'Zzz Workspace Sort');
  const before = await pres();
  await js(`(window.__calls.length = 0, 1)`);
  await clickText('Save changes'); await sleep(1200);
  const put = await js(`window.__calls.find((c) => c.type === 'PUT' && c.url.includes('/Presentation'))`);
  ok(put && put.headers && put.headers['If-Match'] === before.Version, `the save sends If-Match = the version it read (${put?.headers?.['If-Match']})`);
  const sent = put ? JSON.parse(put.data) : {};
  ok(sent.Description === 'Typed in the workspace.' && sent.SortName === 'Zzz Workspace Sort' && !('DisplayLibraryIds' in sent) && !('ArtworkChosen' in sent), `only changed fields travel: ${Object.keys(sent)}`);
  const after = await pres();
  ok(after.Description === 'Typed in the workspace.' && after.SortName === 'Zzz Workspace Sort' && after.Version !== before.Version, 'saved on the server, new version');
  ok((await text('.foWsBanner')).startsWith('Saved') && !(await visible('.foWsSavebar')), 'saved banner, bar hidden');
  const le = await call('GET', 'LibraryEntries'); const entry = (le.Franchises || le.Items || le).find((f) => f.FranchiseId === id);
  ok(entry?.SortName === 'Zzz Workspace Sort', 'the library entry carries the custom sort name');

  // ---- 3. conflict: another session changes the settings; this draft is kept, then re-applied on top
  await type('.foWsPanel textarea', 'My draft after the other admin.');
  await call('PUT', `Admin/Franchises/${id}/Presentation`, { ShowInLibrary: true, HideOriginals: false, Description: 'Changed by another administrator.' }); // no If-Match: an older caller
  await js(`(window.__calls.length = 0, 1)`);
  await clickText('Save changes'); await sleep(1200);
  ok(await visible('.foWsBanner.conflict'), 'stale save: the conflict banner appears');
  ok((await js(`document.querySelector('.foWsPanel textarea').value`)) === 'My draft after the other admin.', 'the unsaved draft is preserved');
  ok((await pres()).Description === 'Changed by another administrator.', 'the other administrator\'s change was not overwritten');
  await shot('91-07-conflict');
  await clickText('Load latest and keep my changes'); await sleep(900);
  ok((await js(`document.querySelector('.foWsPanel textarea').value`)) === 'My draft after the other admin.' && await visible('.foWsSavebar'), 'reload keeps my change on top and still shows unsaved');
  await clickText('Save changes'); await sleep(1200);
  ok((await pres()).Description === 'My draft after the other admin.', 'after reloading, the save goes through');

  // ---- 4. artwork (from members only), display libraries
  const members = await js(`[...document.querySelectorAll('input[name=poster]')].length`);
  ok(members >= 2, `poster choices: automatic + ${members - 1} member(s) (series and movies only)`);
  await js(`(document.querySelectorAll('input[name=poster]')[1].click(), 1)`); await sleep(300);
  const libName = await js(`document.querySelector('.foPlacement label')?.textContent.trim()`);
  await js(`(document.querySelector('.foPlacement input').click(), 1)`); await sleep(300);
  await shot('91-08-artwork-and-libraries');
  await js(`(window.__calls.length = 0, 1)`);
  await clickText('Save changes'); await sleep(1500);
  const a = await pres();
  ok(!!a.PosterItemId && series.some((s) => s.replace(/-/g, '') === a.PosterItemId.replace(/-/g, '')), 'poster saved and returned as one of the franchise\'s own series');
  ok((a.DisplayLibraryIds || []).length === 1, `display library "${libName}" saved`);
  const put2 = await js(`window.__calls.find((c) => c.type === 'PUT' && c.url.includes('/Presentation'))`);
  ok(put2?.headers?.['If-Match'] === (await pres()).Version || !!put2?.headers?.['If-Match'], 'artwork/library save also carries If-Match');
  const bad = await js(`ApiClient.ajax({type:'PUT', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${id}/Presentation'), dataType:'text', contentType:'application/json', data: JSON.stringify({ShowInLibrary:true, HideOriginals:false, ArtworkChosen:true, PosterItemId:'ffffffff-ffff-ffff-ffff-ffffffffffff'})}).then(() => 200, (e) => e.status)`);
  ok(bad === 400, `an item outside the franchise is refused (${bad})`);

  // ---- 5. Overview shows the placement; Advanced: delete needs the typed name
  await tab('overview'); ok((await text('.foWsPanel')).includes(libName.trim()), 'overview lists the chosen display library'); await shot('91-09-overview-after');
  await tab('advanced'); await clickText('Delete franchise'); await sleep(400);
  ok(await js(`document.querySelector('.foWsModal button.button-delete').disabled === true`), 'delete is disabled until the franchise name is typed');
  await shot('91-10-delete-confirm');
  await js(`(document.querySelector('.foWsModal input').value = 'Workspace Test', document.querySelector('.foWsModal input').dispatchEvent(new Event('input')), 1)`);
  ok(await js(`document.querySelector('.foWsModal button.button-delete').disabled === false`), 'typing the name enables it');
  await js(`(([...document.querySelectorAll('.foWsModal button')].find((b) => b.textContent.trim() === 'Cancel')).click(), 1)`); // keep the franchise for the mobile pass

  // ---- 6. mobile
  await viewport(390, 844); await open(); await sleep(1500);
  ok(await visible('.foWsMobile'), 'mobile: the franchise selector button is shown');
  await shot('91-11-mobile-closed');
  await click('.foWsMobile'); await sleep(400); await shot('91-12-mobile-nav-open');
  await js(`(([...document.querySelectorAll('.foWsItem')].find((e) => e.textContent.includes('Workspace Test'))).click(), 1)`); await sleep(1200);
  for (const [k, f] of [['appearance', '91-13-mobile-appearance'], ['orders', '91-14-mobile-orders'], ['advanced', '91-15-mobile-advanced']]) { await tab(k); await shot(f); }
  const overflow = await js(`document.documentElement.scrollWidth <= window.innerWidth + 1`);
  ok(overflow, 'mobile: no horizontal page overflow');
  await viewport(1400, 900);

  // ---- cleanup and console
  const d = await call('GET', `Admin/Franchises/${id}`);
  await call('DELETE', `Admin/Franchises/${id}?deleteCollection=true`, undefined, d.ETag);
  const real = errors.filter((e) => !/favicon|manifest|ResizeObserver/i.test(e));
  ok(real.length === 0, `no console errors (${real.slice(0, 3).join(' | ')})`);
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
