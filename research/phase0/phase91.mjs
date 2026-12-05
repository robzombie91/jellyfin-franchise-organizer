// Phase 9.1 isolated browser acceptance of the administration workspace (five tabs, Save/Cancel, If-Match, conflict, artwork, display libraries,
// custom sort name, keyboard, mobile). After run_phase77.sh (Anime = /media/tv, Movies = /media/movies). Usage: node phase91.mjs <base> <outdir>
// Creates and deletes its own franchise ("Workspace Test"); nothing else is changed.
import { resolve, dirname, join } from 'node:path';
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { session } from './bidi.mjs';
const [base, out, settingsArg] = process.argv.slice(2);
const settingsFile = settingsArg || join(dirname(fileURLToPath(import.meta.url)), '.data/config/plugins/configurations/FranchiseOrganizer/settings.json');
// WCAG contrast ratio of an element's text against its first opaque background (runs in the page).
const contrastFn = ((sel) => {
  const parse = (c) => c.match(/[\d.]+/g).map(Number);
  const lum = ([r, g, b]) => { const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b); };
  const el = document.querySelector(sel); if (!el) { return null; }
  const fg = parse(getComputedStyle(el).color); let n = el; let bg = null;
  while (n) { const p = parse(getComputedStyle(n).backgroundColor); if (p.length === 3 || (p.length === 4 && p[3] >= 0.99)) { bg = p; break; } n = n.parentElement; }
  const a = lum(fg.slice(0, 3)); const b = lum((bg || [16, 16, 16]).slice(0, 3));
  return Math.round(((Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05)) * 100) / 100;
}).toString();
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
  const contrast = (sel) => js(`(${contrastFn})(${q(sel)})`);
  const count = (t) => js(`[...document.querySelectorAll('.foWsShell *')].filter((e) => !e.children.length && e.textContent.trim() === ${q(t)}).length`);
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
  ok(!(await text('.foWsPanel')).includes('Open franchise') && (await text('.foWsPanel')).includes('Reconcile this franchise'), 'Advanced keeps franchise maintenance only (no open links)');
  await tab('overview');
  ok((await text('.foWsPanel')).includes('Open franchise') && (await text('.foWsPanel')).includes('Open native collection'), 'Overview holds Open franchise and Open native collection');
  ok(!/\bepisodes\b/.test((await text('.foWsStats')).replace(/standalone episodes/g, '')), 'Overview: no bare "episodes" count (standalone episodes only)');
  ok(await js(`(() => { const n = document.querySelector('#foNewBox'), f = document.querySelector('#foFranchises'); return !!(n.compareDocumentPosition(f) & Node.DOCUMENT_POSITION_FOLLOWING) && n.getBoundingClientRect().height > 0; })()`), 'New franchise is a visible button above the franchise list');
  ok(await js(`!document.querySelector('#foPluginMgmt').open && !document.querySelector('.foHelp').open`), 'Plugin management and Help are collapsed by default');
  await sleep(1200); await shot('91-01-overview');
  // keyboard: ArrowRight/ArrowLeft move between tabs
  await js(`(document.querySelector('#foWsTab-overview').focus(), document.querySelector('#foWsTab-overview').click(), 1)`);
  await js(`(document.querySelector('#foWsTab-overview').dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true })), 1)`); await sleep(300);
  ok(await js(`document.querySelector('#foWsTab-members').getAttribute('aria-selected') === 'true' && document.activeElement.id === 'foWsTab-members'`), 'keyboard: ArrowRight moves to the next tab and keeps focus on the tab strip');

  // ---- 2. unsaved state, Cancel, Save with If-Match and changed fields only
  await tab('appearance');
  ok(!(await visible('.foWsSavebar')), 'no unsaved bar before any change');
  await type('.foWsPanel textarea', 'Typed in the workspace.'); await type('#foWsSort', 'Zzz Workspace Sort');
  ok(await visible('.foWsSavebar') && await visible('.foWsUnsaved'), 'unsaved indicator and save bar appear after editing');
  ok((await count('Saved.')) === 0, 'while unsaved, no "Saved." message is shown (the indicators cannot contradict)');
  for (const sel of ['.foWsSavebar .foWsChip', '.foWsSavebar button', '#foWsSort', '.foWsPanel textarea', '.foWsCard h3']) { const c = await contrast(sel); ok(c !== null && c >= 4.5, `dark theme contrast ${sel}: ${c}`); }
  ok(await js(`getComputedStyle(document.querySelector('.foWsSavebar')).backgroundColor !== 'rgb(255, 255, 255)'`), 'save bar is not white in the dark theme');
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
  ok((await text('.foWsBanner')).startsWith('Saved') && !(await visible('.foWsSavebar')) && (await count('Saved.')) === 1, 'one saved banner (no duplicate message), bar hidden');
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
  await js(`(document.querySelector('input[name=posterMode][value=member]').click(), 1)`); await sleep(300);
  await js(`(document.querySelector('input[name=backdropMode][value=member]').click(), 1)`); await sleep(300);
  const members = await js(`[...document.querySelectorAll('input[name=poster]')].length`);
  ok(members >= 2, `poster choices: ${members} member(s) (series and movies only)`);
  await sleep(800);
  const loaded = await js(`[...document.querySelectorAll('.foWsPick img')].filter((i) => i.complete && i.naturalWidth > 0).length`);
  ok(loaded >= 4, `representative artwork: ${loaded} poster/backdrop thumbnails loaded`);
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
  for (const sel of ['.foWsModal h3', '.foWsModal p', '.foWsModal input', '.foWsModal button.button-delete']) { const c = await contrast(sel); ok(c !== null && c >= 4.5, `dialog contrast ${sel}: ${c}`); }
  ok(await js(`getComputedStyle(document.querySelector('.foWsModal > div')).backgroundColor !== 'rgb(255, 255, 255)'`), 'dialog is not white in the dark theme');
  await shot('91-10-delete-confirm');
  // light theme: a theme that sets Jellyfin's palette variables restyles the dialog, bar and inputs
  await js(`(() => { const r = document.documentElement.style; r.setProperty('--jf-palette-background-default', '#f5f5f5'); r.setProperty('--jf-palette-background-paper', '#ffffff'); r.setProperty('--jf-palette-text-primary', '#111111'); r.setProperty('--jf-palette-text-secondary', 'rgba(0,0,0,.65)'); r.setProperty('--jf-palette-divider', 'rgba(0,0,0,.2)'); r.setProperty('--jf-palette-primary-main', '#0070a0'); document.body.style.background = '#f5f5f5'; document.body.style.color = '#111'; return 1; })()`); await sleep(300);
  for (const sel of ['.foWsModal h3', '.foWsModal p', '.foWsModal input']) { const c = await contrast(sel); ok(c !== null && c >= 4.5, `light theme dialog contrast ${sel}: ${c}`); }
  ok(await js(`getComputedStyle(document.querySelector('.foWsModal > div')).backgroundColor === 'rgb(255, 255, 255)'`), 'light theme: the dialog follows the theme (light surface)');
  await shot('91-11-light-delete-confirm');
  await js(`(document.querySelector('.foWsModal input').value = 'Workspace Test', document.querySelector('.foWsModal input').dispatchEvent(new Event('input')), 1)`);
  ok(await js(`document.querySelector('.foWsModal button.button-delete').disabled === false`), 'typing the name enables it');
  await js(`(([...document.querySelectorAll('.foWsModal button')].find((b) => b.textContent.trim() === 'Cancel')).click(), 1)`); // keep the franchise for the mobile pass
  await tab('appearance'); await type('.foWsPanel textarea', 'Light theme draft.'); await sleep(300);
  for (const sel of ['.foWsSavebar .foWsChip', '#foWsSort', '.foWsPanel textarea']) { const c = await contrast(sel); ok(c !== null && c >= 4.5, `light theme contrast ${sel}: ${c}`); }
  await shot('91-12-light-unsaved');
  await js(`(() => { const r = document.documentElement.style; for (const k of ['background-default', 'background-paper', 'text-primary', 'text-secondary', 'divider', 'primary-main']) { r.removeProperty('--jf-palette-' + k); } document.body.style.background = ''; document.body.style.color = ''; return 1; })()`);
  await clickText('Cancel'); await sleep(300);
  // plugin management: separate, collapsible
  await js(`(document.querySelector('#foPluginMgmt > summary').click(), document.querySelector('#foPluginMgmt').scrollIntoView(), 1)`); await sleep(500);
  ok((await text('#foPluginMgmt')).includes('Reconcile now') && (await text('#foPluginMgmt')).includes('Export') && (await text('#foPluginMgmt')).includes('Clean up collections'), 'Plugin management holds reconcile-all, export/import and uninstall cleanup');
  await shot('91-13-plugin-management');
  await js(`(document.querySelector('#foPluginMgmt > summary').click(), window.scrollTo(0, 0), 1)`);

  // ---- 6. mobile
  await viewport(390, 844); await open(); await sleep(1500);
  ok(await visible('.foWsMobile'), 'mobile: the franchise selector button is shown');
  await shot('91-14-mobile-closed');
  await click('.foWsMobile'); await sleep(400); await shot('91-15-mobile-nav-open');
  await js(`(([...document.querySelectorAll('.foWsItem')].find((e) => e.textContent.includes('Workspace Test'))).click(), 1)`); await sleep(1200);
  await tab('overview'); await shot('91-16-mobile-overview');
  const mh = await js(`document.documentElement.scrollHeight`); ok(mh < 2000, `mobile overview page height ${mh}px (collapsed help and plugin management)`);
  for (const [k, f] of [['appearance', '91-17-mobile-appearance'], ['orders', '91-18-mobile-orders'], ['advanced', '91-19-mobile-advanced']]) { await tab(k); await shot(f); }
  const overflow = await js(`document.documentElement.scrollWidth <= window.innerWidth + 1`);
  ok(overflow, 'mobile: no horizontal page overflow');
  await viewport(1400, 900);

  // ---- corrupted settings.json: warning banner, Save disabled, the file untouched; restored afterwards
  await viewport(1400, 900);
  const original = readFileSync(settingsFile);
  try {
    writeFileSync(settingsFile, '{ this is not json');
    const re = await call('POST', 'Admin/Franchises/Settings/Recheck');
    ok(!!re.Problem && re.Problem.includes('Recheck'), 'Recheck reports the unreadable file with recovery steps');
    // 1) a workspace that is already open (stale: it loaded before the file broke): a refused save must reveal the problem, keep the draft and disable Save
    await tab('appearance'); await type('.foWsPanel textarea', 'cannot be saved'); await sleep(200);
    await js(`([...document.querySelectorAll('.foWsSavebar button')].find((b) => b.textContent.includes('Save')).click(), 1)`);
    await waitFor(`!!document.querySelector('.foWsPanel .foWsBanner.fail')`, 'the refusal banner');
    ok((await text('.foWsPanel')).includes('Settings file problem'), 'stale workspace: a refused save shows the settings problem banner');
    ok(await js(`[...document.querySelectorAll('.foWsSavebar button')].find((b) => b.textContent.includes('Save')).disabled === true`), 'stale workspace: Save is disabled after the refusal');
    ok((await js(`document.querySelector('.foWsPanel textarea').value`)) === 'cannot be saved', 'stale workspace: the draft is kept');
    // 2) a fresh load (leave the page and come back; the same URL would not reload the single-page route)
    await navigate(`${base}/web/#/dashboard`); await sleep(800);
    await open();
    await js(`(([...document.querySelectorAll('.foWsItem')].find((e) => e.textContent.includes('Workspace Test'))).click(), 1)`); await sleep(1200); await tab('appearance');
    ok(await visible('.foWsBanner.fail') && (await text('.foWsPanel')).includes('Settings file problem'), 'the settings problem banner is shown in the workspace');
    await type('.foWsPanel textarea', 'cannot be saved');
    ok(await js(`[...document.querySelectorAll('.foWsSavebar button')].find((b) => b.textContent.includes('Save')).disabled === true`), 'Save is disabled while the file is unreadable');
    ok(readFileSync(settingsFile, 'utf8') === '{ this is not json', 'the damaged file was not overwritten');
    ok(((await call('GET', 'Health')).SettingsProblem || '').length > 0, 'Health reports the problem');
    await shot('91-20-settings-problem');
  } finally {
    writeFileSync(settingsFile, original);
  }
  const fixed = await call('POST', 'Admin/Franchises/Settings/Recheck');
  // the server omits null properties, so "no problem" arrives as absent: both null and undefined mean cleared; Health must agree
  ok(fixed.Problem == null && !((await call('GET', 'Health')).SettingsProblem), 'after the file is restored, Recheck clears the problem');
  // the open workspace still shows the banner until the user chooses its own Recheck button (the same URL would not reload the page)
  await js(`([...document.querySelectorAll('.foWsBanner.fail button')].find((b) => b.textContent.includes('Recheck')).click(), 1)`);
  await waitFor(`!document.querySelector('.foWsShell').textContent.includes('Settings file problem')`, 'the banner to clear after Recheck');
  ok(!(await text('.foWsShell')).includes('Settings file problem'), 'banner gone after recovery');
  ok(await js(`[...document.querySelectorAll('.foWsSavebar button')].find((b) => b.textContent.includes('Save')).disabled === false`), 'Save is enabled again after recovery');

  // ---- cleanup and console
  const d = await call('GET', `Admin/Franchises/${id}`);
  await call('DELETE', `Admin/Franchises/${id}?deleteCollection=true`, undefined, d.ETag);
  const real = errors.filter((e) => !/favicon|manifest|ResizeObserver/i.test(e));
  ok(real.length === 0, `no console errors (${real.slice(0, 3).join(' | ')})`);
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
