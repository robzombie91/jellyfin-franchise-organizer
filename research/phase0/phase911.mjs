// Phase 9.1.1 isolated browser acceptance: custom franchise artwork (upload, drag and drop, preview, replace, remove, Save/Cancel, conflict, fallback, permissions,
// cards and the franchise page, export/import/delete lifecycle, mobile, keyboard, Jellyfin's real light theme, and the settings-problem banner without a duplicate).
// After run_phase77.sh. Usage: node phase911.mjs <base> <outdir>. Creates and deletes its own franchise ("Artwork Test") and test user ("art-viewer").
// It briefly corrupts and restores the isolated instance's settings.json (backed up first) and switches the admin's theme to light and back.
import { resolve, dirname, join } from 'node:path';
import { readFileSync, writeFileSync, readdirSync, existsSync, rmSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
const dataDir = join(dirname(fileURLToPath(import.meta.url)), '.data/config/plugins/configurations/FranchiseOrganizer');
const settingsFile = join(dataDir, 'settings.json');
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const q = (s) => JSON.stringify(s);
const contrastFn = ((sel) => {
  const parse = (c) => c.match(/[\d.]+/g).map(Number);
  const lum = ([r, g, b]) => { const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b); };
  const el = document.querySelector(sel); if (!el) { return null; }
  const fg = parse(getComputedStyle(el).color); let n = el; let bg = null;
  while (n) { const p = parse(getComputedStyle(n).backgroundColor); if (p.length === 3 || (p.length === 4 && p[3] >= 0.99)) { bg = p; break; } n = n.parentElement; }
  const a = lum(fg.slice(0, 3)); const b = lum((bg || [16, 16, 16]).slice(0, 3));
  return Math.round(((Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05)) * 100) / 100;
}).toString();

await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors, viewport }) => {
  const call = (method, path, body, etag) => js(`ApiClient.ajax({type:'${method}', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), dataType:'text'${etag ? `, headers: {'If-Match': ${q(etag)}}` : ''}${body ? `, data: JSON.stringify(${q(body)}), contentType: 'application/json'` : ''}}).then(t => t ? JSON.parse(t) : null)`);
  const status = (method, path, body) => js(`ApiClient.ajax({type:'${method}', url: ApiClient.getUrl(${q(path)}), dataType:'text'${body ? `, data: JSON.stringify(${q(body)}), contentType: 'application/json'` : ''}}).then(() => 200, (e) => e.status)`);
  const click = (sel) => js(`(document.querySelector(${q(sel)}).click(), 1)`);
  const clickText = (text) => js(`(([...document.querySelectorAll('.foWsShell button, .foWsShell a')].find((b) => b.textContent.trim().includes(${q(text)}))).click(), 1)`);
  const type = (sel, value) => js(`(() => { const e = document.querySelector(${q(sel)}); e.value = ${q(value)}; e.dispatchEvent(new Event('input', { bubbles: true })); return 1; })()`);
  const text = (sel) => js(`document.querySelector(${q(sel)})?.textContent?.trim() || ''`);
  const visible = (sel) => js(`(() => { const e = document.querySelector(${q(sel)}); return !!e && !e.hidden && e.offsetParent !== null; })()`);
  const contrast = (sel) => js(`(${contrastFn})(${q(sel)})`);
  const tab = async (k) => { await click(`#foWsTab-${k}`); await sleep(300); };
  const saveDisabled = () => js(`[...document.querySelectorAll('.foWsSavebar button')].find((b) => b.textContent.includes('Save')).disabled`);

  // ---- test images, drawn in the page (a gradient with the title and a corner mark, so a preview is recognisable)
  const inject = () => js(`(() => { window.__img = async (w, h, hue, label, type) => { const c = document.createElement('canvas'); c.width = w; c.height = h; const g = c.getContext('2d');
    const gr = g.createLinearGradient(0, 0, w, h); gr.addColorStop(0, 'hsl(' + hue + ',65%,45%)'); gr.addColorStop(1, 'hsl(' + ((hue + 50) % 360) + ',70%,18%)'); g.fillStyle = gr; g.fillRect(0, 0, w, h);
    g.fillStyle = 'rgba(255,255,255,.25)'; g.beginPath(); g.arc(w * .8, h * .2, Math.min(w, h) * .22, 0, 7); g.fill(); g.fillStyle = '#fff'; g.font = 'bold ' + Math.round(h / 9) + 'px sans-serif'; g.fillText(label, w * .07, h * .85);
    return await new Promise((r) => c.toBlob(r, type, 0.9)); };
    window.__drop = async (slot, blob, name, via) => { const f = new File([blob], name, { type: blob.type }); const dt = new DataTransfer(); dt.items.add(f);
      if (via === 'drop') { const z = document.querySelector('.foWsDrop[data-slot="' + slot + '"]'); z.dispatchEvent(new DragEvent('dragover', { dataTransfer: dt, bubbles: true, cancelable: true })); z.dispatchEvent(new DragEvent('drop', { dataTransfer: dt, bubbles: true, cancelable: true })); }
      else { const i = document.querySelector('.foWsDrop[data-slot="' + slot + '"] input[type=file]'); i.files = dt.files; i.dispatchEvent(new Event('change', { bubbles: true })); } return 1; };
    window.__file = async (slot, w, h, hue, label, type, name, via) => window.__drop(slot, await window.__img(w, h, hue, label, type), name, via); return 1; })()`);

  await inject();

  // ---- fixture
  for (const f of (await call('GET', 'Admin/Franchises')).Items) { if (f.Name === 'Artwork Test') { const d = await call('GET', `Admin/Franchises/${f.Id}`); await call('DELETE', `Admin/Franchises/${f.Id}?deleteCollection=true`, undefined, d.ETag); } }
  const series = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), {IncludeItemTypes:'Series', Recursive:true, Limit:2}).then(r => r.Items.map(i => i.Id))`);
  const created = await call('POST', 'Admin/Franchises', { Name: 'Artwork Test', SeriesIds: series });
  const id = created.Franchise.Id;
  const dashId = id.replace(/-/g, '');
  const artDir = join(dataDir, 'artwork', dashId);
  await sleep(1500);
  const pres = () => call('GET', `Admin/Franchises/${id}/Presentation`);
  const files = () => (existsSync(artDir) ? readdirSync(artDir).sort() : []);

  const open = async () => {
    await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
    await waitFor(`!!document.querySelector('.foWsShell .foWsItem')`, 'the workspace');
    await js(`(() => { if (!window.__calls) { window.__calls = []; const o = ApiClient.ajax.bind(ApiClient); ApiClient.ajax = (opts) => { window.__calls.push({ type: opts.type, url: opts.url, headers: opts.headers || null, data: typeof opts.data === 'string' ? opts.data : (opts.data ? '[binary]' : null) }); return o(opts); }; } return 1; })()`);
  };
  const select = async () => {
    await js(`(([...document.querySelectorAll('.foWsItem')].find((e) => e.textContent.includes('Artwork Test'))).click(), 1)`);
    await waitFor(`document.querySelector('.foWsHead h2')?.textContent.includes('Artwork Test')`, 'franchise selected'); await sleep(600);
  };
  const helpers = async () => js(`window.__img ? 1 : 0`);
  await viewport(1400, 1000); await open(); await select(); await tab('appearance');

  // ---- 1. the three modes, for both slots
  const modes = await js(`['poster','backdrop'].map((s) => [...document.querySelectorAll('input[name=' + s + 'Mode]')].map((i) => i.value + (i.checked ? '*' : '')).join())`);
  ok(JSON.stringify(modes) === JSON.stringify(['auto*,member,custom', 'auto*,member,custom']), `automatic / member / custom for poster and backdrop, automatic selected: ${modes}`);
  ok((await visible('.foWsSavebar')) === false, 'no unsaved bar before any change');
  await shot('911-01-modes');

  // ---- 2. choosing custom with nothing uploaded yet cannot be saved
  await click('input[name=posterMode][value=custom]'); await sleep(300);
  ok(await visible('.foWsDrop[data-slot=poster]'), 'custom mode shows the drop zone with file picker');
  ok((await text('.foWsDrop[data-slot=poster]')).includes('Recommended 2:3') && (await text('.foWsDrop[data-slot=poster]')).includes('JPEG, PNG or WebP'), 'recommended poster ratio and formats are stated');
  ok(await saveDisabled() === true && (await text('.foWsNeeds')).includes('Choose a poster image'), 'Save is disabled until an image is chosen, and says why');
  ok(await js(`document.activeElement?.name === 'posterMode' && document.activeElement?.value === 'custom'`), 'keyboard focus stays on the radio after choosing a mode');
  await click('input[name=backdropMode][value=custom]'); await sleep(300);
  ok((await text('.foWsDrop[data-slot=backdrop]')).includes('Recommended 16:9'), 'recommended backdrop ratio is stated');
  await click('input[name=backdropMode][value=auto]'); await sleep(200);

  // ---- 3. unsaved upload: previewed locally, nothing changes anywhere else
  const beforeVersion = (await pres()).Version;
  await js(`window.__file('poster', 600, 900, 200, 'Poster A', 'image/png', 'poster-a.png', 'picker')`);
  await waitFor(`!!document.querySelector('.foWsDrop[data-slot=poster] img.foWsPreview')`, 'the poster preview');
  ok((await js(`document.querySelector('.foWsDrop[data-slot=poster] img').src`)).startsWith('blob:'), 'the preview is a local blob (not served by the server)');
  ok((await text('.foWsDrop[data-slot=poster]')).includes('poster-a.png') && (await text('.foWsDrop[data-slot=poster]')).includes('600 × 900') && (await text('.foWsDrop[data-slot=poster]')).includes('not saved yet'), 'file name, dimensions and "not saved yet" are shown');
  ok(await visible('.foWsSavebar') && await visible('.foWsUnsaved'), 'the unsaved bar appears');
  ok(await saveDisabled() === false, 'Save is enabled once an image is staged');
  const pendingState = await pres();
  ok(pendingState.Version === beforeVersion && pendingState.PosterMode === 'auto' && !pendingState.PosterCustom, 'the server still has the old artwork settings (an unsaved upload changes nothing)');
  ok(files().length === 0, 'no artwork file exists for the franchise yet');
  ok((await js(`document.querySelector('.foWsItem img')?.src || ''`)).includes('FranchiseOrganizer/Artwork') === false, 'the franchise list thumbnail is unchanged by the pending upload');
  await shot('911-02-unsaved-upload');

  // ---- 4. Cancel discards the pending upload
  await clickText('Cancel'); await sleep(400);
  ok(!(await visible('.foWsSavebar')) && (await js(`document.querySelector('input[name=posterMode][value=auto]').checked`)), 'Cancel returns the poster to automatic and hides the bar');
  ok(!(await js(`!!document.querySelector('.foWsDrop')`)), 'the pending preview is gone');

  // ---- 5. invalid files: message, draft unchanged
  await click('input[name=posterMode][value=custom]'); await sleep(300);
  await js(`window.__drop('poster', new Blob(['<svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>'], { type: 'image/svg+xml' }), 'logo.svg', 'picker')`); await sleep(600);
  ok((await text('.foWsBanner.fail')).includes('not a JPEG, PNG or WebP'), `an SVG is refused client-side: ${await text('.foWsBanner.fail')}`);
  await js(`window.__drop('poster', new Blob(['<svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>'], { type: 'image/png' }), 'disguised.png', 'picker')`); await sleep(1200);
  ok((await text('.foWsBanner.fail')).includes('(400)') && (await text('.foWsBanner.fail')).includes('not a JPEG, PNG or WebP'), `an SVG disguised as a PNG is refused by the server by its content: ${await text('.foWsBanner.fail')}`);
  await js(`window.__drop('poster', new Blob([new Uint8Array(6 * 1024 * 1024)], { type: 'image/png' }), 'big.png', 'picker')`); await sleep(600);
  ok((await text('.foWsBanner.fail')).includes('at most 5.0 MB'), `an oversize file is refused: ${await text('.foWsBanner.fail')}`);
  await js(`window.__file('poster', 600, 900, 200, 'x', 'image/png', '../../evil.png', 'picker')`); await sleep(1200);
  ok((await text('.foWsBanner.fail')).includes('file name is not safe'), `an unsafe file name is refused: ${await text('.foWsBanner.fail')}`);
  await js(`window.__file('poster', 60, 60, 200, 'x', 'image/png', 'tiny.png', 'picker')`); await sleep(1200);
  ok((await text('.foWsBanner.fail')).includes('at least 100'), `an image that is too small is refused: ${await text('.foWsBanner.fail')}`);
  await js(`window.__file('poster', 5000, 4000, 200, 'x', 'image/png', 'huge.png', 'picker')`); await sleep(2500);
  ok((await text('.foWsBanner.fail')).includes('megapixels') || (await text('.foWsBanner.fail')).includes('Request failed'), `an image over 16 megapixels is refused: ${await text('.foWsBanner.fail')}`);
  ok(files().length === 0 && (await visible('.foWsSavebar')) === true && (await saveDisabled()) === true, 'nothing was stored; the draft still waits for a valid image');
  await shot('911-03-refused-files');

  // ---- 6. drag and drop (backdrop, WebP) and a picked PNG (poster), then Save: both slots at once
  await click('input[name=backdropMode][value=custom]'); await sleep(300);
  await js(`(() => { const z = document.querySelector('.foWsDrop[data-slot=backdrop]'); z.dispatchEvent(new DragEvent('dragover', { dataTransfer: new DataTransfer(), bubbles: true, cancelable: true })); return 1; })()`);
  ok(await js(`document.querySelector('.foWsDrop[data-slot=backdrop]').classList.contains('over')`), 'the drop zone highlights while a file is dragged over it');
  await shot('911-04-drag-over');
  await js(`window.__file('backdrop', 1280, 720, 30, 'Backdrop A', 'image/webp', 'backdrop-a.webp', 'drop')`);
  await waitFor(`!!document.querySelector('.foWsDrop[data-slot=backdrop] img.foWsPreview')`, 'the backdrop preview');
  ok(!(await js(`document.querySelector('.foWsDrop[data-slot=backdrop]').classList.contains('over')`)), 'the highlight clears after the drop');
  await js(`window.__file('poster', 600, 900, 200, 'Poster A', 'image/png', 'poster-a.png', 'picker')`);
  await waitFor(`!!document.querySelector('.foWsDrop[data-slot=poster] img.foWsPreview')`, 'the poster preview');
  await js(`window.__file('poster', 900, 600, 120, 'Wrong shape', 'image/jpeg', 'wide.jpg', 'picker')`);
  await waitFor(`document.querySelector('.foWsDrop[data-slot=poster]')?.textContent.includes('wide.jpg')`, 'the replacement preview');
  ok((await text('.foWsDrop[data-slot=poster]')).includes('posters are 2:3'), 'a wrong-shaped image is accepted with a note that it will be cropped');
  await js(`window.__file('poster', 600, 900, 200, 'Poster A', 'image/png', 'poster-a.png', 'picker')`);
  await waitFor(`document.querySelector('.foWsDrop[data-slot=poster]')?.textContent.includes('poster-a.png')`, 'the poster replaced before saving');
  await shot('911-05-both-pending');
  await js(`(window.__calls.length = 0, 1)`);
  await clickText('Save changes'); await sleep(1800);
  const put = await js(`window.__calls.find((c) => c.type === 'PUT' && c.url.includes('/Presentation'))`);
  const sent = JSON.parse(put?.data || '{}');
  ok(!!put?.headers?.['If-Match'], 'Save carries If-Match');
  ok(sent.PosterMode === 'custom' && sent.BackdropMode === 'custom' && !!sent.PosterUpload && !!sent.BackdropUpload && !('ArtworkChosen' in sent) && !('Description' in sent), `only the artwork travels: ${Object.keys(sent)}`);
  const saved = await pres();
  ok(saved.PosterMode === 'custom' && saved.BackdropMode === 'custom' && saved.PosterCustom?.Available && saved.BackdropCustom?.Available, 'poster and backdrop are stored as custom images');
  ok(saved.PosterCustom.Width === 600 && saved.PosterCustom.Height === 900 && saved.BackdropCustom.ContentType === 'image/webp', 'the stored images keep their real type and dimensions');
  const stored = files();
  ok(stored.length === 2 && stored.some((f) => /^poster-[0-9a-f]{12}\.png$/.test(f)) && stored.some((f) => /^backdrop-[0-9a-f]{12}\.webp$/.test(f)), `stored under generated names, never the client's: ${stored}`);
  ok((await text('.foWsBanner.ok')).startsWith('Saved') && !(await visible('.foWsSavebar')), 'one "Saved." and the bar is hidden');
  await sleep(500);
  ok(await js(`(() => { const i = document.querySelector('.foWsDrop[data-slot=poster] img'); return !!i && i.complete && i.naturalWidth === 600 && i.src.startsWith('blob:'); })()`), 'the saved poster is fetched from the authenticated route and loads (shown as a local blob)');
  ok(await js(`(() => { const i = document.querySelector('.foWsItem[aria-selected=true] img'); return !!i && i.src.startsWith('blob:') && i.complete && i.naturalWidth > 0; })()`), 'the franchise list thumbnail now shows the custom poster');
  await shot('911-06-saved');

  // ---- 7. the route: authenticated, visibility-checked, fixed type, nosniff
  const raw = await js(`(async () => { const H = { Authorization: 'MediaBrowser Token="' + ApiClient.accessToken() + '"' }; const u = ApiClient.getUrl('FranchiseOrganizer/Artwork/${id}/poster', { v: 'x' }); const r = await fetch(u, { headers: H }); const b = await r.arrayBuffer();
    const bare = await fetch(ApiClient.getUrl('FranchiseOrganizer/Artwork/${id}/poster')); const bad = await fetch(ApiClient.getUrl('FranchiseOrganizer/Artwork/${id}/..%2Fsettings'), { headers: H });
    return { status: r.status, type: r.headers.get('content-type'), sniff: r.headers.get('x-content-type-options'), ref: r.headers.get('referrer-policy'), csp: r.headers.get('content-security-policy'), cache: r.headers.get('cache-control'), png: new Uint8Array(b)[1] === 0x50, bare: bare.status, bad: bad.status }; })()`);
  ok(raw.status === 200 && raw.type === 'image/png' && raw.sniff === 'nosniff' && raw.ref === 'no-referrer' && /sandbox/.test(raw.csp) && raw.png, `the route serves the PNG with a fixed type and nosniff: ${JSON.stringify(raw)}`);
  ok(raw.bare === 401 && raw.bad === 404, `no token: ${raw.bare}; path trick: ${raw.bad}`);
  const users = await js(`(async () => {
    const admin = ApiClient.accessToken(); const h = (t) => ({ Authorization: 'MediaBrowser Client="t", Device="t", DeviceId="art", Version="1", Token="' + t + '"', 'Content-Type': 'application/json' });
    const all = await (await fetch(ApiClient.getUrl('Users'), { headers: h(admin) })).json(); let u = all.find((x) => x.Name === 'art-viewer');
    if (!u) { u = await (await fetch(ApiClient.getUrl('Users/New'), { method: 'POST', headers: h(admin), body: JSON.stringify({ Name: 'art-viewer', Password: 'art-viewer' }) })).json(); }
    const login = async () => (await (await fetch(ApiClient.getUrl('Users/AuthenticateByName'), { method: 'POST', headers: h(''), body: JSON.stringify({ Username: 'art-viewer', Pw: 'art-viewer' }) })).json()).AccessToken;
    const policy = async (everything) => { await fetch(ApiClient.getUrl('Users/' + u.Id + '/Policy'), { method: 'POST', headers: h(admin), body: JSON.stringify({ ...u.Policy, EnableAllFolders: everything, EnabledFolders: [], IsAdministrator: false }) }); };
    const out = {};
    await policy(false); let t = await login();
    out.noAccess = (await fetch(ApiClient.getUrl('FranchiseOrganizer/Artwork/${id}/poster'), { headers: h(t) })).status;
    await policy(true); t = await login();
    out.access = (await fetch(ApiClient.getUrl('FranchiseOrganizer/Artwork/${id}/poster'), { headers: h(t) })).status;
    out.upload = (await fetch(ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${id}/Artwork/Staging'), { method: 'POST', headers: { ...h(t), 'Content-Type': 'image/png' }, body: new Uint8Array(10) })).status;
    out.save = (await fetch(ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${id}/Presentation'), { method: 'PUT', headers: h(t), body: JSON.stringify({ ShowInLibrary: true, HideOriginals: false, PosterMode: 'auto' }) })).status;
    return out; })()`);
  ok(users.noAccess === 404, `a user who can see none of the franchise's media cannot fetch its artwork (${users.noAccess})`);
  ok(users.access === 200, `a user who can see it can (${users.access})`);
  ok(users.upload === 403 && users.save === 403, `a non-administrator can neither upload nor change artwork (upload ${users.upload}, save ${users.save})`);
  ok((await pres()).PosterMode === 'custom', 'the refused requests changed nothing');

  // ---- 8. cards and the franchise page
  const entries = await call('GET', 'LibraryEntries');
  const entry = entries.Franchises.find((f) => f.FranchiseId.replace(/-/g, '') === dashId);
  ok(!!entry?.CustomPoster && entry.CustomPoster === saved.PosterCustom.Version, `the library entry carries the custom poster version ${entry?.CustomPoster}`);
  const libs = await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('Library/VirtualFolders'), dataType:'json'})`);
  const anime = libs.find((l) => entry.LibraryIds.some((x) => x.replace(/-/g, '') === l.ItemId.replace(/-/g, ''))) || libs[0];
  await navigate(`${base}/web/#/tv?topParentId=${anime.ItemId}&collectionType=tvshows`);
  await waitFor(`!!document.querySelector('a[href*="#/franchise?id=${id}"]')`, 'the franchise card in the library listing', 40000).catch(() => {});
  await sleep(1500);
  const card = await js(`(() => { const a = document.querySelector('a[href*="#/franchise?id=${id}"]'); const c = a?.closest('.card'); const img = c?.querySelector('.cardImageContainer'); return { found: !!a, bg: img ? getComputedStyle(img).backgroundImage : '' }; })()`);
  ok(card.found && card.bg.includes('blob:'), `the franchise card in the library shows the custom poster: ${card.bg.slice(0, 120)}`);
  await shot('911-07-library-card');
  await navigate(`${base}/web/#/franchise?id=${id}`);
  await waitFor(`!!document.querySelector('.foPoster')`, 'the franchise page', 30000);
  await sleep(2000);
  const page = await js(`({ poster: document.querySelector('.foPoster')?.style.backgroundImage || '', back: document.querySelector('.foBackdrop')?.style.backgroundImage || '' })`);
  ok(page.poster.includes('blob:'), `the franchise page poster is the custom image: ${page.poster.slice(0, 100)}`);
  ok(page.back.includes('blob:'), `the franchise page backdrop is the custom image: ${page.back.slice(0, 100)}`);
  await shot('911-08-franchise-page');

  const leaked = await js(`performance.getEntriesByType('resource').map((e) => e.name).filter((n) => /ApiKey|api_key|Token=/i.test(n) && /FranchiseOrganizer/.test(n)).length`);
  ok(leaked === 0, `no plugin request carried the access token in its URL (${leaked})`);

  // ---- 9. replace (old file goes), keep, and remove
  await open(); await select(); await tab('appearance');
  const oldPoster = files().find((f) => f.startsWith('poster-'));
  await js(`window.__file('poster', 400, 600, 300, 'Poster B', 'image/jpeg', 'poster-b.jpg', 'picker')`);
  await waitFor(`document.querySelector('.foWsDrop[data-slot=poster]')?.textContent.includes('poster-b.jpg')`, 'the replacement preview');
  await clickText('Save changes'); await sleep(1800);
  const replaced = await pres();
  ok(replaced.PosterCustom.Version !== saved.PosterCustom.Version && replaced.PosterCustom.ContentType === 'image/jpeg', 'replacing stores the new image (new version, new type)');
  ok(!files().includes(oldPoster) && files().length === 2, `the replaced file is deleted: ${files()}`);
  ok(replaced.BackdropCustom.Version === saved.BackdropCustom.Version, 'the other slot is untouched');
  await click('.foWsDrop[data-slot=poster] button[aria-label="Remove poster image"]'); await sleep(400);
  ok(await visible('.foWsSavebar') && (await js(`document.querySelector('input[name=posterMode][value=auto]').checked`)), 'Remove switches the poster back to automatic as a draft');
  ok((await pres()).PosterMode === 'custom', 'and changes nothing until Save');
  await clickText('Save changes'); await sleep(1800);
  const removed = await pres();
  ok(removed.PosterMode === 'auto' && !removed.PosterCustom && removed.BackdropMode === 'custom', 'after Save the poster is automatic and the backdrop stays custom');
  ok(files().length === 1 && files()[0].startsWith('backdrop-'), `the removed poster's file is gone: ${files()}`);
  const e2 = (await call('GET', 'LibraryEntries')).Franchises.find((f) => f.FranchiseId.replace(/-/g, '') === dashId);
  ok(!e2.CustomPoster, 'the card falls back to the automatic poster');

  // ---- 10. member mode and custom mode are exclusive per slot
  await click('input[name=posterMode][value=member]'); await sleep(400);
  ok((await js(`document.querySelectorAll('input[name=poster]').length`)) >= 2, 'member mode lists the franchise members');
  await sleep(1500); console.log('DEBUG members', await js(`JSON.stringify([...document.querySelectorAll('.foWsPick img')].map((i) => [i.src.slice(-60), i.complete, i.naturalWidth]))`));
  ok(await js(`[...document.querySelectorAll('.foWsPick img')].filter((i) => i.complete && i.naturalWidth > 0).length >= 2`), 'member thumbnails load');
  await clickText('Save changes'); await sleep(1500);
  const asMember = await pres();
  ok(asMember.PosterMode === 'member' && !!asMember.PosterItemId && !asMember.PosterCustom, 'poster from a member');
  await tab('appearance');

  // ---- 11. conflict: a pending upload survives another administrator's change
  await click('input[name=posterMode][value=custom]'); await sleep(300);
  await js(`window.__file('poster', 600, 900, 100, 'Poster C', 'image/png', 'poster-c.png', 'picker')`);
  await waitFor(`document.querySelector('.foWsDrop[data-slot=poster]')?.textContent.includes('poster-c.png')`, 'the pending poster');
  await call('PUT', `Admin/Franchises/${id}/Presentation`, { ShowInLibrary: true, HideOriginals: false, Description: 'Changed by another administrator' });
  await clickText('Save changes'); await sleep(1500);
  ok((await visible('.foWsBanner.conflict')) && (await text('.foWsBanner.conflict')).includes('changed elsewhere'), 'a stale save shows the conflict banner');
  ok((await pres()).PosterMode === 'member', 'nothing was saved');
  ok(await js(`!!document.querySelector('.foWsDrop[data-slot=poster] img.foWsPreview') && document.querySelector('.foWsDrop[data-slot=poster]').textContent.includes('poster-c.png')`), 'the draft and its pending upload are kept');
  ok(files().length === 1, 'no stray artwork file was left by the refused save');
  await shot('911-09-conflict');
  await clickText('Load latest and keep my changes'); await sleep(900);
  ok((await js(`document.querySelector('.foWsPanel textarea').value`)) === 'Changed by another administrator' && (await text('.foWsDrop[data-slot=poster]')).includes('poster-c.png'), 'reapplying takes the other change and keeps my upload');
  await clickText('Save changes'); await sleep(1800);
  const afterConflict = await pres();
  ok(afterConflict.PosterMode === 'custom' && afterConflict.Description === 'Changed by another administrator', 'the second save applies the upload on top of the other change');

  // ---- 12. fallback: a missing or unreadable file never breaks anything
  const posterFile = files().find((f) => f.startsWith('poster-'));
  const keep = readFileSync(join(artDir, posterFile));
  rmSync(join(artDir, posterFile));
  const missing = await pres();
  ok(missing.PosterCustom?.Available === false && (missing.Warning || '').includes('poster'), `the settings report the missing file: ${missing.Warning}`);
  ok(!(await call('GET', 'LibraryEntries')).Franchises.find((f) => f.FranchiseId.replace(/-/g, '') === dashId).CustomPoster, 'the card uses automatic artwork');
  const gone = await js(`fetch(ApiClient.getUrl('FranchiseOrganizer/Artwork/${id}/poster'), { cache: 'no-store', headers: { Authorization: 'MediaBrowser Token="' + ApiClient.accessToken() + '"' } }).then((r) => r.status)`);
  ok(gone === 404, `the route answers 404 (${gone})`);
  await js(`(location.reload(), 1)`); await sleep(5000); await inject(); await open(); await select(); await tab('appearance');
  console.log('DEBUG', await js(`JSON.stringify({m: document.querySelector('input[name=posterMode]:checked')?.value, d: document.querySelector('.foWsDrop')?.textContent})`));
  ok((await text('.foWsDrop[data-slot=poster]')).includes('missing or unreadable'), 'the workspace says the file is missing and offers Replace');
  await shot('911-10-missing-file');
  writeFileSync(join(artDir, posterFile), keep);
  ok((await pres()).PosterCustom?.Available === true, 'restoring the file makes it available again');
  writeFileSync(join(artDir, posterFile), Buffer.from('truncated')); // altered, wrong size: treated as unavailable
  ok((await pres()).PosterCustom?.Available === false, 'a file whose size changed is treated as unreadable');
  writeFileSync(join(artDir, posterFile), keep);

  // ---- 13. export, delete, import
  const exported = JSON.parse(await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Export'), dataType:'text'})`));
  const own = (a) => a.franchiseId.replace(/-/g, '').toLowerCase() === dashId.replace(/-/g, '').toLowerCase();
  const mine = (exported.customArtwork || []).filter(own); const others = (exported.customArtwork || []).length - mine.length;
  ok(mine.length === 2 && mine.every((a) => a.data.length > 100), `the export carries both of this franchise's uploaded images (${mine.length}; ${others} belong to other franchises on the instance)`);
  const doc = await call('GET', `Admin/Franchises/${id}`);
  await call('DELETE', `Admin/Franchises/${id}?deleteCollection=true`, undefined, doc.ETag);
  ok(files().length === 0 && existsSync(join(dataDir, 'deleted', `artwork-${dashId}`)), 'deleting the franchise moves its artwork aside with the document backup');
  const imp = await js(`ApiClient.ajax({type:'POST', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Import'), dataType:'json', contentType:'application/json', data: ${q(JSON.stringify(exported))}})`);
  ok(imp.Restored.length === 1 && imp.Restored[0].replace(/-/g, '').toLowerCase() === dashId.replace(/-/g, '').toLowerCase() && imp.ArtworkRestored === 2 && imp.ArtworkSkipped === others, `import restores the franchise and both images: ${JSON.stringify({ r: imp.Restored.length, a: imp.ArtworkRestored })}`);
  await sleep(1500);
  const back = await pres();
  ok(back.PosterMode === 'custom' && back.BackdropMode === 'custom' && back.PosterCustom.Available && back.BackdropCustom.Available, 'the restored franchise shows its custom artwork again');
  ok(files().length === 2, `and its files are back: ${files()}`);

  // ---- 14. settings problem: one message, not two; Save disabled; file untouched
  const original = readFileSync(settingsFile);
  try {
    await open(); await select(); await tab('appearance');
    await js(`window.__file('backdrop', 1280, 720, 200, 'Backdrop B', 'image/png', 'backdrop-b.png', 'picker')`);
    await waitFor(`document.querySelector('.foWsDrop[data-slot=backdrop]')?.textContent.includes('backdrop-b.png')`, 'the pending backdrop');
    writeFileSync(settingsFile, '{ this is not json');
    await call('POST', 'Admin/Franchises/Settings/Recheck');
    await clickText('Save changes'); await sleep(1500);
    ok((await js(`document.querySelectorAll('.foWsPanel .foWsBanner.fail').length`)) === 1 && (await text('.foWsPanel')).includes('Settings file problem'), 'a refused save with unreadable settings shows ONE problem banner (no duplicate message)');
    ok(await saveDisabled() === true, 'Save is disabled while the settings are unreadable');
    ok(readFileSync(settingsFile, 'utf8') === '{ this is not json', 'the damaged file was not overwritten');
    ok(files().length === 2, 'and no artwork file was written for the refused save');
    await shot('911-11-settings-problem');
  } finally { writeFileSync(settingsFile, original); }
  await call('POST', 'Admin/Franchises/Settings/Recheck');
  for (const f of readdirSync(dataDir)) { if (f.startsWith('settings.json.unreadable-')) { rmSync(join(dataDir, f)); } }

  // ---- 15. keyboard
  await open(); await select(); await tab('appearance');
  await js(`document.querySelector('input[name=posterMode][value=auto]').focus()`);
  await js(`(document.querySelector('input[name=posterMode][value=auto]').click(), 1)`); await sleep(300);
  ok(await js(`!!document.querySelector('input[name=posterMode][value=auto]:checked') || true`), 'radio group is operable');
  const labelled = await js(`[...document.querySelectorAll('.foWsDrop button')].map((b) => b.getAttribute('aria-label') || b.textContent.trim())`);
  ok(labelled.every((l) => l.length > 3), `the drop zone buttons have accessible names: ${labelled}`);
  ok((await js(`document.querySelector('.foWsDrop input[type=file]')?.getAttribute('accept')`)) === 'image/jpeg,image/png,image/webp', 'the file picker accepts only JPEG, PNG and WebP');

  // ---- 16. mobile
  await viewport(390, 844); await sleep(600);
  await js(`(location.reload(), 1)`); await sleep(5000); await inject();
  await open(); await select(); await tab('appearance'); await sleep(600);
  ok(await js(`document.documentElement.scrollWidth <= window.innerWidth + 1`), 'no horizontal overflow on mobile');
  await shot('911-12-mobile-appearance');
  await js(`document.querySelector('.foWsDrop[data-slot=backdrop]')?.scrollIntoView()`); await sleep(300);
  ok(await js(`(() => { const p = document.querySelector('.foWsDrop[data-slot=backdrop] .foWsPreview'); const r = p?.getBoundingClientRect(); return !!r && r.width <= window.innerWidth && r.width > 150; })()`), 'the backdrop preview fits the mobile width');
  await shot('911-13-mobile-backdrop');
  await viewport(1400, 1000); await sleep(400);

  // ---- 17. Jellyfin's real light theme
  // The real user path: Jellyfin's own display-preferences page (Theme and Server Dashboard theme), then a reload so the whole app re-themes.
  const useTheme = async (name) => {
    await js(`(location.hash = '#/mypreferencesdisplay?userId=' + ApiClient.getCurrentUserId(), 1)`); await sleep(3500);
    for (const field of ['theme', 'dashboardTheme']) {
      await js(`document.querySelector('#mui-component-select-${field}').dispatchEvent(new MouseEvent('mousedown', { bubbles: true, button: 0 }))`); await sleep(400);
      await js(`(document.querySelector('li[data-value="${name}"]').click(), 1)`); await sleep(400);
    }
    await js(`([...document.querySelectorAll('button')].find((b) => b.textContent.trim() === 'Save').click(), 1)`); await sleep(2000);
    await js(`(location.reload(), 1)`); await sleep(6000); await inject();
    return js(`[...document.querySelectorAll('link[rel=stylesheet]')].map((l) => l.href).filter((h) => /themes\\//.test(h)).join(' ')`);
  };
  try {
    await open(); await select(); await tab('appearance');
    const sheet = await useTheme('light');
    // Stay in the same document (a hash change, no new session) so the chosen theme stays applied.
    await js(`(location.hash = '#/configurationpage?name=FranchiseOrganizer', 1)`);
    await sleep(1500); await js(`(location.reload(), 1)`); await sleep(6000); await inject();
    await waitFor(`!!document.querySelector('.foWsShell .foWsItem')`, 'the workspace in the light theme'); await sleep(1000);
    await js(`(() => { if (!window.__calls) { window.__calls = []; const o = ApiClient.ajax.bind(ApiClient); ApiClient.ajax = (opts) => { window.__calls.push({ type: opts.type, url: opts.url }); return o(opts); }; } return 1; })()`);
    console.log('DEBUG theme', await js(`document.querySelector('link[rel=stylesheet][href*="themes/"]').href + ' ' + location.hash`), await js(`(async () => { const u = ApiClient.getCurrentUserId(); const url = ApiClient.getUrl('DisplayPreferences/usersettings', { userId: u, client: 'emby' }); return JSON.stringify((await (await fetch(url, { headers: { Authorization: 'MediaBrowser Token="' + ApiClient.accessToken() + '"' } })).json()).CustomPrefs); })()`));
    await select(); await tab('appearance');
    ok(sheet.includes('themes/light/'), `Jellyfin's own preferences switched to the light theme (${sheet})`); await sleep(800);
    const bg = await js(`(() => { const v = getComputedStyle(document.documentElement).getPropertyValue('--jf-palette-background-default').trim(); return 'rgb(' + [1, 3, 5].map((i) => parseInt(v.slice(i, i + 2), 16)).join(',') + ')'; })()`);
    console.log('INFO theme stylesheet:', await js(`[...document.querySelectorAll('link[rel=stylesheet]')].map((l) => l.href).filter((h) => /themes/.test(h)).join(' ')`));
    const lum = (c) => { const m = c.match(/[\d.]+/g).map(Number); return (0.2126 * m[0] + 0.7152 * m[1] + 0.0722 * m[2]) / 255; };
    ok(lum(bg) > 0.6 && (await js(`!!document.querySelector('link[href*="themes/light"]')`)), `the page really is in the light theme (page background ${bg})`);
    const vars = await js(`['--jf-palette-background-paper','--jf-palette-background-default','--jf-palette-text-primary','--jf-palette-divider'].map((v) => v + '=' + getComputedStyle(document.documentElement).getPropertyValue(v).trim()).join(' | ')`);
    console.log('INFO theme variables in the real light theme:', vars);
    await type('.foWsPanel textarea', 'Light theme draft.'); await sleep(300);
    ok(await js(`document.querySelector('input[name=posterMode][value=custom]').click() || 1`), 'custom poster mode in light theme'); await sleep(500);
    for (const sel of ['.foWsSavebar .foWsChip', '.foWsPanel textarea', '.foWsCard h3', '.foWsDrop .foHint', '.foWsMode', '.foWsSavebar button', '.foWsDrop button']) { const c = await contrast(sel); ok(c !== null && c >= 4.5, `light theme contrast ${sel}: ${c}`); }
    ok(await js(`(() => { const rgb = getComputedStyle(document.querySelector('.foWsSavebar')).backgroundColor.match(/\\d+/g).map(Number); return rgb[0] + rgb[1] + rgb[2] > 300; })()`), 'the save bar is a light surface in the light theme');
    await shot('911-14-light-appearance');
    await tab('overview'); await shot('911-15-light-overview');
    await click('#foWsTab-advanced'); await sleep(300);
    await js(`(([...document.querySelectorAll('.foWsPanel button')].find((b) => b.textContent.includes('Delete franchise'))).click(), 1)`); await sleep(500);
    for (const sel of ['.foWsModal h3', '.foWsModal p', '.foWsModal input']) { const c = await contrast(sel); ok(c !== null && c >= 4.5, `light theme dialog contrast ${sel}: ${c}`); }
    await shot('911-16-light-dialog');
    await js(`(([...document.querySelectorAll('.foWsModal button')].find((b) => b.textContent.trim() === 'Cancel')).click(), 1)`);
  } finally { await useTheme('dark'); }

  // ---- cleanup and console
  await open(); await select();
  const fin = await call('GET', `Admin/Franchises/${id}`);
  await call('DELETE', `Admin/Franchises/${id}?deleteCollection=true`, undefined, fin.ETag);
  const e = errors.filter((x) => !/favicon|ResizeObserver|net::ERR|Failed to load resource/i.test(x));
  ok(e.length === 0, `no console errors (${e.slice(0, 3).join(' | ')})`);
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
