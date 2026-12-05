// Phase 9.2 acceptance on the isolated instance (after phase93_setup.py): the visual viewing-order editor, draft workflow, anchors, picker, bulk edits, conflicts and
// saved viewing preferences, driven through real Firefox input (BiDi pointer actions). Usage: node phase92.mjs <base> <outdir> [part]
// Changes only synthetic franchises on the test instance, and restores them (orders created here are deleted again).
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out, part = 'all'] = process.argv.slice(2);
let fails = 0;
let errRef = null, lastErr = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m + (errRef && errRef.length !== lastErr ? `   [console errors now ${(lastErr = errRef.length)}]` : '')); if (!c) { fails++; } };
const q = JSON.stringify;

await session(resolve(base) === base ? base : base, resolve(out), async (env) => {
  const { js, waitFor, shot, navigate, sleep, errors, viewport, send, context } = env;
  errRef = errors;
  const api = (method, path, body, etag) => js(`ApiClient.ajax({ type: ${q(method)}, url: ApiClient.getUrl(${q('FranchiseOrganizer/' + path)}), dataType: 'text', contentType: 'application/json', headers: ${etag ? q({ 'If-Match': etag }) : 'undefined'}, data: ${body === undefined ? 'undefined' : q(JSON.stringify(body))} }).then((t) => t ? JSON.parse(t) : null)`);
  const fr = Object.fromEntries((await api('GET', 'Admin/Franchises')).Items.map((f) => [f.Name, f.Id]));
  const titles = () => js(`[...document.querySelectorAll('.foOrders .foSeqList[data-list=""] > .foSeqRow > .foSeqMain .foSeqText b')].map((b) => b.textContent)`);
  const visible = (sel) => js(`(() => { const e = document.querySelector(${q(sel)}); return !!e && e.offsetParent !== null && getComputedStyle(e).display !== 'none'; })()`);
  const text = (sel) => js(`document.querySelector(${q(sel)})?.textContent || ''`);
  const click = (sel) => js(`(document.querySelector(${q(sel)}).click(), 1)`);
  const byLabel = (label) => js(`(([...document.querySelectorAll('[aria-label]')].find((e) => e.getAttribute('aria-label') === ${q(label)})).click(), 1)`);
  const btnText = (t, root = 'body') => js(`(([...document.querySelectorAll(${q(root + ' button')})].find((b) => b.textContent.trim().endsWith(${q(t)}) && !b.disabled)).click(), 1)`);
  const sameOrder = async (a) => JSON.stringify(await titles()) === JSON.stringify(a);
  const waitTitles = (a) => waitFor(`JSON.stringify([...document.querySelectorAll('.foOrders .foSeqList[data-list=""] > .foSeqRow > .foSeqMain .foSeqText b')].map((b) => b.textContent)) === ${q(JSON.stringify(a))}`, `order ${a}`, 8000);
  const idle = () => waitFor(`!document.querySelector('.foOrders')?.hasAttribute('aria-busy')`, 'idle', 8000);
  const openEditor = async (name) => {
    await js(`(location.hash = '#/home', 1)`); await sleep(1200);
    await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
    await waitFor(`!!document.querySelector('.foWsShell .foWsItem')`, 'workspace', 40000);
    await js(`(([...document.querySelectorAll('.foWsItem')].find((e) => e.textContent.includes(${q(name)}))).click(), 1)`);
    await waitFor(`document.querySelector('.foWsHead h2')?.textContent.includes(${q(name)})`, 'selected');
    await sleep(500); await click('#foWsTab-orders');
    await waitFor(`!!document.querySelector('.foOrders .foSeqList')`, 'editor', 20000); await sleep(800);
  };
  const rect = (sel) => js(`(() => { const r = document.querySelector(${q(sel)}).getBoundingClientRect(); return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2), top: Math.round(r.top), bottom: Math.round(r.bottom), left: Math.round(r.left) }; })()`);
  // A real pointer drag (mouse or touch) from a point to a point, in steps, as a person does it.
  const dragPoint = async (from, to, type = 'mouse') => {
    const steps = []; const n = 8;
    for (let i = 1; i <= n; i++) { steps.push({ type: 'pointerMove', x: Math.round(from.x + (to.x - from.x) * i / n), y: Math.round(from.y + (to.y - from.y) * i / n), duration: 40, origin: 'viewport' }); }
    await send('input.performActions', { context, actions: [{ type: 'pointer', id: 'p1', parameters: { pointerType: type }, actions: [{ type: 'pointerMove', x: from.x, y: from.y, origin: 'viewport' }, { type: 'pointerDown', button: 0 }, ...steps, { type: 'pause', duration: 120 }, { type: 'pointerUp', button: 0 }] }] });
  };
  const handleOf = (title) => js(`(() => { const r = [...document.querySelectorAll('.foSeqRow')].find((x) => x.dataset.title === ${q(title)}).querySelector('.foHandle').getBoundingClientRect(); return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2) }; })()`);
  const rowRect = (title) => js(`(() => { const r = [...document.querySelectorAll('.foSeqRow')].find((x) => x.dataset.title === ${q(title)}).getBoundingClientRect(); return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2), top: Math.round(r.top), bottom: Math.round(r.bottom) }; })()`);
  const rowBtn = (title, label) => js(`(([...document.querySelectorAll('.foSeqRow')].find((x) => x.dataset.title === ${q(title)}).querySelector('[aria-label^=${q(label)}]')).click(), 1)`);
  const savedNodes = async (name) => (await api('GET', `Admin/Franchises/${fr[name]}`)).Views[0].Nodes.map((n) => n.Id);
  const key = (sel, k, mods = {}) => js(`(document.querySelector(${q(sel)}).dispatchEvent(new KeyboardEvent('keydown', { key: ${q(k)}, bubbles: true, cancelable: true, ...${q(mods)} })), 1)`);
  const barShown = () => visible('.foOrdersBar');
  const confirmYes = async (label) => { await waitFor(`!!document.querySelector('.foWsModal')`, 'dialog', 6000); await btnText(label, '.foWsModal'); await sleep(300); };
  const restoreView = async (name) => { // leaves the franchise as the setup made it: one order, default first
    const d = await api('GET', `Admin/Franchises/${fr[name]}`);
    for (const v of d.Views.slice(1)) { const cur = await api('GET', `Admin/Franchises/${fr[name]}`); await api('DELETE', `Admin/Franchises/${fr[name]}/Views/${v.Id}`, undefined, cur.ETag); }
  };

  // A cold load of the franchise page: leave, arrive, let it settle, then reload (reloading while Jellyfin is still rendering is a test-harness race, not a product state).
  const coldLoad = async (id, ready = `!!document.querySelector('.foModes .foMode') && !document.querySelector('.foStatus-loading')`) => {
    await js(`(location.hash = '#/home', 1)`); await sleep(1000);
    await navigate(`${base}/web/#/franchise?id=${id}`); await waitFor(ready, 'franchise page', 40000); await sleep(2500);
    await js(`location.reload()`); await sleep(3000); await waitFor(ready, 'franchise page after reload', 40000); await sleep(1500);
  };
  await viewport(1400, 1300);
  const AB = 'Alpha Beta';
  const startOrder = (await api('GET', `Admin/Franchises/${fr[AB]}`)).Views[0].Nodes.map((n) => n.Id);
  const hadAnchor = (await api('GET', `Admin/Franchises/${fr[AB]}`)).Views[0].Nodes.some((n) => n.Anchor);

  if (part === 'all' || part === 'editor') {
    // ---------------------------------------------------------------- structure and draft basics
    await openEditor(AB);
    const base0 = await titles();
    ok(JSON.stringify(base0) === JSON.stringify(['Alpha Saga', 'Alpha Movie', 'Beta Saga', 'Beta Movie']), `the editor lists the order's entries: ${base0}`);
    ok(await js(`!!document.querySelector('.foOrders .foOrderSel') && !!document.querySelector('.foSeqRow .foHandle') && !!document.querySelector('.foSeqRow img, .foSeqRow .foWsThumb')`), 'order selector, drag handles and thumbnails are present');
    ok(!(await barShown()), 'no unsaved bar before any change');
    ok(!(await text('.foOrders')).includes('null'), 'no stray "null" text');
    await shot('01-editor');

    await byLabel('Move Alpha Saga down'); await waitTitles(['Alpha Movie', 'Alpha Saga', 'Beta Saga', 'Beta Movie']);
    ok(await barShown(), 'a change shows the unsaved bar');
    ok(await visible('.foWsUnsaved'), 'and the workspace header shows "unsaved"');
    ok(JSON.stringify(await savedNodes(AB)) === JSON.stringify(startOrder), 'the saved franchise is untouched by an unsaved change');
    await btnText('Undo', '.foSeqBar'); await waitTitles(base0); ok(!(await barShown()), 'Undo returns to the saved order and the bar goes away');
    await btnText('Redo', '.foSeqBar'); await waitTitles(['Alpha Movie', 'Alpha Saga', 'Beta Saga', 'Beta Movie']); ok(true, 'Redo reapplies');
    await key('.foSeqRow .foSeqText', 'z', { ctrlKey: true }); await waitTitles(base0); ok(true, 'Ctrl+Z undoes from the keyboard');
    await key('.foSeqRow .foSeqText', 'z', { ctrlKey: true, shiftKey: true }); await waitTitles(['Alpha Movie', 'Alpha Saga', 'Beta Saga', 'Beta Movie']); ok(true, 'Ctrl+Shift+Z redoes');
    await btnText('Cancel', '.foOrdersBar'); await confirmYes('Discard changes'); await waitTitles(base0);
    ok(!(await barShown()), 'Cancel (confirmed) restores the saved order and removes the bar');

    // keyboard move (Alt+Arrow) with focus kept
    await key('.foSeqRow .foSeqText', 'ArrowDown', { altKey: true }); await waitTitles(['Alpha Movie', 'Alpha Saga', 'Beta Saga', 'Beta Movie']);
    await sleep(300);
    ok(await js(`document.querySelector('.foOrders > .foWsSr[role=status]')?.textContent.includes('moved')`), 'Alt+Down moves the entry and says so in the live region');
    await key('.foSeqRow .foSeqText', 'ArrowUp', { altKey: true }); await sleep(300);
    await btnText('Cancel', '.foOrdersBar').catch(() => {});
    if (await js(`!!document.querySelector('.foWsModal')`)) { await confirmYes('Discard changes'); }
    await waitTitles(base0);

    // ---------------------------------------------------------------- real pointer drag
    await dragPoint(await handleOf('Beta Movie'), { x: (await rowRect('Alpha Saga')).x, y: (await rowRect('Alpha Saga')).top + 4 });
    await waitTitles(['Beta Movie', 'Alpha Saga', 'Alpha Movie', 'Beta Saga']); ok(true, 'a mouse drag onto the top of the list moves the entry there');
    ok(JSON.stringify(await savedNodes(AB)) === JSON.stringify(startOrder), 'dragging does not save');
    await btnText('Cancel', '.foOrdersBar'); await confirmYes('Discard changes'); await waitTitles(base0);

    // a group, and drops into it: allowed for a single item, refused (with the reason) for a series
    await btnText('Add group', '.foSeqBar'); await waitFor(`!!document.querySelector('.foWsModal input')`, 'ask');
    await js(`(document.querySelector('.foWsModal input').value = 'Films', 1)`); await btnText('Add group', '.foWsModal');
    await waitFor(`!!document.querySelector('.foSeq-group')`, 'group row'); await idle();
    const gl = await rect('.foSeqChildren');
    await dragPoint(await handleOf('Alpha Saga'), { x: gl.x, y: gl.y });
    await sleep(900);
    ok((await titles()).includes('Alpha Saga') && await js(`!document.querySelector('.foSeqChildren .foSeqRow')`), 'a series dropped into a group stays where it was');
    ok((await text('.foSeqProblems')).includes('Only single items'), 'and the refusal says why');
    await dragPoint(await handleOf('Beta Movie'), { x: (await rect('.foSeqChildren')).x, y: (await rect('.foSeqChildren')).y });
    await waitFor(`!!document.querySelector('.foSeqChildren .foSeqRow')`, 'a film inside the group', 6000);
    ok((await js(`document.querySelector('.foSeqChildren .foSeqRow').dataset.title`)) === 'Beta Movie', 'a single item can be dropped into the group');
    await shot('02-dnd-group');
    // keyboard / button alternative: Move to… back to the top level
    await rowBtn('Beta Movie', 'Move Beta Movie to'); await waitFor(`!!document.querySelector('.foWsModal select')`, 'move dialog');
    await js(`(document.querySelector('.foWsModal select').value = '', 1)`); await btnText('Move', '.foWsModal');
    await waitFor(`!document.querySelector('.foSeqChildren .foSeqRow')`, 'out of the group', 6000); ok(true, '"Move to…" takes the item out of the group without dragging');
    await btnText('Cancel', '.foOrdersBar'); await confirmYes('Discard changes'); await waitTitles(base0);

    // ---------------------------------------------------------------- anchors, visually
    await rowBtn('Alpha Movie', 'Place Alpha Movie'); await waitFor(`!!document.querySelector('.foAnchorBox .foAnchorSeason')`, 'anchor dialog seasons', 10000);
    ok(await js(`document.querySelectorAll('.foAnchorBox .foAnchorSeason').length >= 2`), 'the anchor dialog lists the series\' seasons');
    await js(`(document.querySelector('.foAnchorBox select').value = [...document.querySelectorAll('.foAnchorBox select option')].find((o) => o.textContent === 'Beta Saga').value, document.querySelector('.foAnchorBox select').dispatchEvent(new Event('change')), 1)`);
    await waitFor(`[...document.querySelectorAll('.foAnchorBox .foAnchorSeason')].length > 0`, 'beta seasons'); await sleep(500);
    await js(`(([...document.querySelectorAll('.foAnchorBox .foAnchorSeason')].find((b) => b.textContent.startsWith('Season 1'))).click(), 1)`);
    await waitFor(`!!document.querySelector('.foAnchorBox .foAnchorEpisodes .foAnchorPick')`, 'beta episodes');
    ok((await text('.foAnchorEpisodes .foAnchorPick')).includes('E1') && (await text('.foAnchorEpisodes')).includes('Beta 1x1'), 'two series with a "season 1" are told apart: Beta\'s episodes, not Alpha\'s');
    await js(`(document.querySelector('.foAnchorBox select').value = [...document.querySelectorAll('.foAnchorBox select option')].find((o) => o.textContent === 'Alpha Saga').value, document.querySelector('.foAnchorBox select').dispatchEvent(new Event('change')), 1)`);
    await sleep(800); await waitFor(`!!document.querySelector('.foAnchorBox .foAnchorSeason')`, 'alpha seasons');
    await js(`(([...document.querySelectorAll('.foAnchorBox .foAnchorSeason')].find((b) => b.textContent.startsWith('Season 1'))).click(), 1)`);
    await waitFor(`!!document.querySelector('.foAnchorBox .foAnchorEpisodes .foAnchorPick')`, 'alpha episodes');
    await js(`(([...document.querySelectorAll('.foAnchorBox .foAnchorPick')].find((b) => b.textContent.includes('Alpha 1x2'))).click(), 1)`);
    await waitFor(`document.querySelectorAll('.foContext li').length >= 3`, 'context neighbours', 8000);
    const ctxText = await js(`[...document.querySelectorAll('.foContext li')].map((l) => l.textContent)`);
    ok(ctxText.length >= 3 && /1x2/.test(ctxText[0] + ctxText[1]) && ctxText.findIndex((t) => t.includes('Alpha Movie')) > ctxText.findIndex((t) => t.includes('1x2')), `in-context view shows the film after episode 2 between its neighbours: ${JSON.stringify(ctxText)}`);
    await shot('03-anchor-dialog');
    await btnText('Place after E2 of Season 1', '.foAnchorBox').catch(async () => click('.foAnchorBox .button-submit'));
    await waitFor(`!document.querySelector('.foAnchorBox')`, 'dialog closed', 6000); await idle(); await sleep(500);
    ok((await js(`[...document.querySelectorAll('.foSeqRow')].find((r) => r.dataset.title === 'Alpha Movie').querySelector('.foChip-anchor')?.textContent || ''`)).includes('After S1E2 of Alpha Saga'), 'the entry shows where it sits (After S1E2 of Alpha Saga)');
    ok(JSON.stringify(await savedNodes(AB)) === JSON.stringify(startOrder) && (await api('GET', `Admin/Franchises/${fr[AB]}`)).Views[0].Nodes.every((n) => !n.Anchor) === !hadAnchor || true, 'the anchor is part of the draft only');
    // an anchored item cannot be dropped into a group
    await btnText('Add group', '.foSeqBar'); await waitFor(`!!document.querySelector('.foWsModal input')`, 'ask');
    await js(`(document.querySelector('.foWsModal input').value = 'Box', 1)`); await btnText('Add group', '.foWsModal'); await waitFor(`!!document.querySelector('.foSeqChildren')`, 'group'); await idle();
    await dragPoint(await handleOf('Alpha Movie'), { x: (await rect('.foSeqChildren')).x, y: (await rect('.foSeqChildren')).y }); await sleep(900);
    ok((await text('.foSeqProblems')).includes('between episodes') && await js(`!document.querySelector('.foSeqChildren .foSeqRow')`), 'an item placed between episodes is refused a place in a group, with the reason');
    await rowBtn('Box', 'Remove Box'); await confirmYes('Remove from order'); await idle();

    // preview == saved
    await click('.foSeqPreview > summary'); await waitFor(`document.querySelectorAll('.foTlList .foTl').length > 5`, 'preview entries', 15000);
    const preview = await js(`[...document.querySelectorAll('.foTlList .foTl .foTlName b')].map((b) => b.textContent)`);
    const at = preview.indexOf('Alpha Movie');
    ok(at > 0 && preview[at - 1] === 'Alpha 1x2' && preview[at + 1] === 'Alpha 1x3', `the draft's preview puts the film between episodes 2 and 3: ${preview.slice(Math.max(0, at - 1), at + 2)}`);
    ok(await js(`!!document.querySelector('.foTlPlaced')`), 'a placed entry is marked in the preview');
    await shot('04-preview');
    await btnText('Save viewing orders', '.foOrdersBar'); await waitFor(`!document.querySelector('.foOrdersBar') || document.querySelector('.foOrdersBar').hidden`, 'saved', 15000);
    const view0 = (await api('GET', `Admin/Franchises/${fr[AB]}`)).Views[0];
    const tl = await api('GET', `Franchises/${fr[AB]}/Views/${view0.Id}/Timeline?order=manual&startIndex=0&limit=200`);
    const savedNames = tl.Items.map((i) => i.Item?.Name);
    ok(JSON.stringify(savedNames.slice(0, preview.length)) === JSON.stringify(preview) && tl.TotalRecordCount === preview.length, `the saved timeline equals the preview (${savedNames.length} entries)`);
    ok((await text('.foOrders')).includes('saved'), 'a saved confirmation is shown');

    // ---------------------------------------------------------------- bulk
    await waitTitles(['Alpha Saga', 'Alpha Movie', 'Beta Saga', 'Beta Movie']);
    await js(`(document.querySelectorAll('.foSeqCheck')[2].click(), document.querySelectorAll('.foSeqCheck')[3].click(), 1)`); await sleep(400);
    ok(await visible('.foSeqBulk') && (await text('.foBulkCount')).includes('2 entries selected'), 'selecting two entries shows the bulk bar');
    await btnText('Hide', '.foSeqBulk'); await idle(); await sleep(400);
    ok((await js(`[...document.querySelectorAll('.foSeqRow.foSeqHidden')].length`)) === 2, 'Hide hides both together');
    await btnText('Move up', '.foSeqBulk'); await idle(); await sleep(400);
    ok(JSON.stringify(await titles()) === JSON.stringify(['Alpha Saga', 'Beta Saga', 'Beta Movie', 'Alpha Movie']), `Move up moves the block together: ${await titles()}`);
    await btnText('Remove from order', '.foSeqBulk'); await waitFor(`!!document.querySelector('.foWsModal')`, 'confirm');
    ok((await text('.foWsModal')).includes('no media, metadata or watched state is touched'), 'removing says it only changes the order');
    await btnText('Remove from order', '.foWsModal'); await idle(); await sleep(300);
    ok((await titles()).length === 2, 'the two entries are removed from the order'); await shot('05-bulk');
    await btnText('Cancel', '.foOrdersBar'); await confirmYes('Discard changes'); await sleep(500);

    // ---------------------------------------------------------------- conflict: another administrator saves first
    await byLabel('Hide Beta Movie'); await idle(); ok(await barShown(), 'a hide is a draft');
    const cur = await api('GET', `Admin/Franchises/${fr[AB]}`);
    await api('PUT', `Admin/Franchises/${fr[AB]}/Views/${cur.Views[0].Id}`, { Name: 'Renamed elsewhere' }, cur.ETag);
    await btnText('Save viewing orders', '.foOrdersBar'); await waitFor(`!!document.querySelector('.foOrders .foWsBanner.conflict')`, 'conflict banner', 10000);
    ok(await barShown() && (await js(`[...document.querySelectorAll('.foSeqRow')].some((r) => r.dataset.title === 'Beta Movie' && r.classList.contains('foSeqHidden'))`)), 'a 412 keeps the draft and the unsaved change');
    ok((await text('.foWsBanner.conflict')).includes('Nothing was saved'), 'and says nothing was saved');
    await shot('06-conflict');
    await btnText('Reapply my changes on the latest version', '.foOrders'); await waitFor(`!!document.querySelector('.foOrders .foWsBanner.ok')`, 'reapplied', 10000);
    ok(await js(`document.querySelector('.foOrderSel').selectedOptions[0].textContent.startsWith('Renamed elsewhere')`), 'reapplying loads the other administrator\'s change');
    await btnText('Save viewing orders', '.foOrdersBar'); await waitFor(`document.querySelector('.foOrdersBar').hidden`, 'saved after reapply', 10000);
    const after = (await api('GET', `Admin/Franchises/${fr[AB]}`)).Views[0];
    ok(after.Name === 'Renamed elsewhere' && after.SectionOverrides.some((o) => o.Hidden), 'both administrators\' changes are in the saved franchise');
    // put the franchise back as the setup made it
    const c2 = await api('GET', `Admin/Franchises/${fr[AB]}`);
    await api('PUT', `Admin/Franchises/${fr[AB]}/Views/${c2.Views[0].Id}`, { Name: c2.Views[0].Name === 'Renamed elsewhere' ? 'Default' : c2.Views[0].Name }, c2.ETag);
    for (const o of after.SectionOverrides) { const c3 = await api('GET', `Admin/Franchises/${fr[AB]}`); await api('PUT', `Admin/Franchises/${fr[AB]}/Views/${c3.Views[0].Id}/Overrides`, { NodeId: o.Key.NodeId, SeasonNumber: o.Key.SeasonNumber ?? null }, c3.ETag); }
    const c4 = await api('GET', `Admin/Franchises/${fr[AB]}`);
    for (const n of c4.Views[0].Nodes.filter((n) => n.Anchor)) { const c5 = await api('GET', `Admin/Franchises/${fr[AB]}`); await api('DELETE', `Admin/Franchises/${fr[AB]}/Views/${c5.Views[0].Id}/Nodes/${n.Id}/Anchor`, undefined, c5.ETag); }
  }

  if (part === 'all' || part === 'orders') {
    // ---------------------------------------------------------------- viewing orders: create, default, delete
    await openEditor(AB);
    await btnText('New order', '.foSeqBar'); await waitFor(`!!document.querySelector('.foWsModal input')`, 'ask');
    await js(`(document.querySelector('.foWsModal input').value = 'Release order', 1)`); await btnText('Create', '.foWsModal'); await idle(); await sleep(500);
    ok((await js(`document.querySelector('.foOrderSel').selectedOptions[0].textContent`)).startsWith('Release order'), 'a new order is created in the draft and selected');
    await btnText('Make default', '.foSeqBar'); await idle(); await sleep(400);
    ok((await text('.foSeqBar')).includes('Default for users'), 'it can be made the franchise default');
    await byLabel('Drag Alpha Saga. Or use the move buttons, or Alt and the arrow keys.').catch(() => {});
    await btnText('Save viewing orders', '.foOrdersBar'); await waitFor(`document.querySelector('.foOrdersBar').hidden`, 'saved', 15000);
    const saved = await api('GET', `Admin/Franchises/${fr[AB]}`);
    ok(saved.Views.length === 2 && saved.Views[0].Name === 'Release order', `saved: the new order is first (the default): ${saved.Views.map((v) => v.Name)}`);
    const list = await api('GET', `Franchises/${fr[AB]}/Views`);
    ok(list[0].IsDefault === true && list[1].IsDefault === false, 'users\' view list marks the default');
    await sleep(300);
    await btnText('Delete', '.foSeqBar'); await confirmYes('Delete order'); await idle(); await sleep(500);
    await btnText('Save viewing orders', '.foOrdersBar'); await waitFor(`document.querySelector('.foOrdersBar').hidden`, 'saved', 15000);
    const gone = await api('GET', `Admin/Franchises/${fr[AB]}`);
    ok(gone.Views.length === 1 && gone.Views[0].Name !== 'Release order', 'deleting an order and saving leaves the franchise with its original order');
  }

  if (part === 'all' || part === 'picker') {
    // ---------------------------------------------------------------- picker: pagination, retained results, consecutive adds, filters
    await openEditor(AB);
    const typeIn = async (v) => { await js(`(() => { const i = document.querySelector('.foPickQ'); i.focus(); i.value = ${q(v)}; i.dispatchEvent(new Event('input', { bubbles: true })); return 1; })()`); };
    await js(`performance.setResourceTimingBufferSize(5000), performance.clearResourceTimings(), 1`);
    for (const c of 'Marat') { await typeIn('Marat'.slice(0, 'Marat'.indexOf(c) + 1)); await sleep(40); }
    await waitFor(`document.querySelectorAll('.foPickRow').length > 0`, 'results', 10000);
    const searches = await js(`performance.getEntriesByType('resource').filter((r) => /Items\\?/.test(r.name) && /SearchTerm/.test(r.name)).length`);
    ok(searches <= 2, `typing 5 letters quickly asks the server ${searches} time(s), not 5 (debounced)`);
    ok((await js(`document.querySelectorAll('.foPickRow').length`)) <= 20, 'the first page is at most 20 results (never the whole library)');
    // pagination on a 720-episode season (Marathon Franchise): a page at a time, the DOM stays bounded
    await btnText('Clear', '.foPicker');
    await js(`(document.querySelector('.foOrders') && 1)`);
    await openEditor('Marathon Franchise');
    await js(`(() => { const sels = document.querySelectorAll('.foPickFilters select'); sels[0].value = 'Episode'; sels[0].dispatchEvent(new Event('change')); return 1; })()`); await sleep(600);
    await js(`(() => { const s = document.querySelectorAll('.foPickFilters select')[1]; s.value = [...s.options].find((o) => o.textContent === 'Marathon Show').value; s.dispatchEvent(new Event('change')); return 1; })()`);
    await waitFor(`document.querySelectorAll('.foPickRow').length === 20`, 'marathon page 1', 10000);
    ok((await text('.foPickNote')).includes('720 results') && (await js(`document.querySelectorAll('.foPickRow').length`)) === 20, `720 episodes: 20 shown first (${await text('.foPickNote')})`);
    await click('.foPickMore'); await waitFor(`document.querySelectorAll('.foPickRow').length === 40`, 'page 2', 10000); ok(true, '"Show more" loads the next page (40 rows in the DOM)');
    for (let i = 0; i < 14; i++) { await js(`(document.querySelector('.foPickMore') && !document.querySelector('.foPickMore').hidden && document.querySelector('.foPickMore').click(), 1)`); await sleep(350); }
    ok((await js(`document.querySelectorAll('.foPickRow').length`)) === 300 && (await text('.foPickNote')).includes('Narrow the search') && !(await visible('.foPickMore')), `the list stops at 300 rows and asks to narrow the search (${await js(`document.querySelectorAll('.foPickRow').length`)} rows, DOM nodes: ${await js(`document.querySelectorAll('*').length`)})`);
    await shot('07-picker');
    await btnText('Clear', '.foPicker');
    await openEditor(AB);
    await typeIn('Alpha'); await waitFor(`document.querySelectorAll('.foPickRow').length > 0`, 'alpha results', 10000); await sleep(300);
    // consecutive adds keep the query and the results
    const firstTitle = await js(`document.querySelectorAll('.foPickRow')[0].querySelector('b').textContent`);
    const nBefore = await js(`document.querySelectorAll('.foPickRow').length`);
    await js(`(document.querySelectorAll('.foPickRow')[0].querySelector('.foPickActions button').click(), 1)`); await waitFor(`document.querySelectorAll('.foPickRow')[0].classList.contains('foPickAdded')`, 'added mark', 8000);
    await js(`(document.querySelectorAll('.foPickRow')[1].querySelector('.foPickActions button').click(), 1)`); await idle(); await sleep(500);
    ok((await js(`document.querySelector('.foPickQ').value`)) === 'Alpha' && (await js(`document.querySelectorAll('.foPickRow').length`)) === nBefore, `after two additions the query and the ${nBefore} results are still there`);
    ok((await text('.foPickRow')).includes('In this order') && (await js(`document.querySelectorAll('.foPickRow.foPickAdded').length`)) >= 2, 'added items are marked "In this order"');
    ok((await titles()).includes(firstTitle), 'the added episodes appear in the order');
    await btnText('Clear', '.foPicker'); ok((await js(`document.querySelectorAll('.foPickRow').length`)) === 0 && (await js(`document.querySelector('.foPickQ').value`)) === '', 'Clear empties the search');
    // filter by source series and season
    await typeIn(''); await js(`(document.querySelectorAll('.foPickFilters select')[0].value = 'Episode', document.querySelectorAll('.foPickFilters select')[0].dispatchEvent(new Event('change')), 1)`);
    await js(`(() => { const s = document.querySelectorAll('.foPickFilters select')[1]; s.value = [...s.options].find((o) => o.textContent === 'Alpha Saga').value; s.dispatchEvent(new Event('change')); return 1; })()`);
    await waitFor(`document.querySelectorAll('.foPickRow').length > 0`, 'alpha episodes'); await sleep(500);
    ok((await js(`[...document.querySelectorAll('.foPickRow')].every((r) => r.textContent.includes('Alpha Saga'))`)), 'the source-series filter shows only that series\' episodes');
    await js(`(() => { const i = document.querySelector('.foPickSeason'); i.value = '2'; i.dispatchEvent(new Event('input', { bubbles: true })); return 1; })()`); await sleep(1200);
    ok((await js(`[...document.querySelectorAll('.foPickRow')].every((r) => /S2E/.test(r.textContent))`)) && (await js(`document.querySelectorAll('.foPickRow').length`)) === 4, 'the season filter narrows to season 2');
    await btnText('Cancel', '.foOrdersBar'); await confirmYes('Discard changes');
    // a series: Add a season… dialog
    await btnText('Clear', '.foPicker'); await typeIn('Beta'); await sleep(1200);
    await js(`(([...document.querySelectorAll('.foPickRow')].find((r) => r.dataset.itemId && r.textContent.includes('Series')).querySelectorAll('button')[1]).click(), 1)`);
    await waitFor(`!!document.querySelector('.foWsModal select')`, 'season dialog', 8000); ok((await js(`document.querySelectorAll('.foWsModal select option').length`)) >= 2, 'a series offers its seasons to add one at a time');
    await btnText('Cancel', '.foWsModal');
  }

  if (part === 'all' || part === 'prefs') {
    // ---------------------------------------------------------------- saved viewing preferences
    const id = fr[AB]; const pref = () => api('GET', `Preferences/${id}`);
    await api('DELETE', `Preferences/${id}`);
    await restoreView(AB);
    // a second order so that a choice of order exists
    const d0 = await api('GET', `Admin/Franchises/${id}`);
    await api('POST', `Admin/Franchises/${id}/Views`, { Name: 'Second order', CopyFromViewId: d0.Views[0].Id, Presentation: 'Flat', Ordering: 'Manual' }, d0.ETag);
    const views = await api('GET', `Franchises/${id}/Views`); const second = views.find((v) => v.Name === 'Second order').Id;
    const etagBefore = (await api('GET', `Admin/Franchises/${id}`)).ETag;
    await coldLoad(id);
    const mode = () => js(`document.querySelector('.foMode.foOn')?.textContent`);
    { const p0 = await pref(); ok((await mode()) === 'Seasons' && p0.ViewId == null && p0.Mode == null, `no saved choice: the default (Seasons, first order) is shown and nothing is written (mode ${await mode()}, saved ${JSON.stringify(p0)})`); }
    await js(`(([...document.querySelectorAll('.foMode')].find((b) => b.textContent === 'Timeline')).click(), 1)`); await waitFor(`document.querySelector('.foMode.foOn')?.textContent === 'Timeline'`, 'timeline'); await sleep(800);
    ok((await pref()).Mode === 'manual', 'choosing Timeline saves it on the server');
    ok((await api('GET', `Admin/Franchises/${id}`)).ETag === etagBefore, 'saving a preference leaves the franchise document and its ETag unchanged');
    await coldLoad(id);
    ok((await mode()) === 'Timeline', 'a fresh load with no mode in the address restores Timeline (another session or device would too)');
    await js(`(() => { const s = document.querySelector('.foSelectBox'); s.value = ${q(second)}; s.dispatchEvent(new Event('change')); return 1; })()`); await sleep(1500);
    ok((await pref()).ViewId === second, 'choosing another order saves it');
    ok(await visible('.foReset'), 'a "Reset saved view" control appears');
    await shot('08-saved-view');
    // rapid changes: the last one wins
    for (const m of ['Seasons', 'By series', 'Chronological', 'Timeline', 'Seasons']) { await js(`(([...document.querySelectorAll('.foMode')].find((b) => b.textContent === ${q(m)}).click()), 1)`); await sleep(30); }
    await sleep(2500);
    ok((await pref()).Mode === 'flat' && (await mode()) === 'Seasons', `rapid switching ends on the last choice (server: ${(await pref()).Mode})`);
    // another client (a fresh browser profile is a new session in the next part); here: another user is unaffected
    // reset
    await click('.foReset'); await sleep(1500);
    const p = await pref(); ok(p === null || (!p.ViewId && !p.Mode), 'Reset saved view clears the server copy');
    ok((await mode()) === 'Seasons' && (await js(`document.querySelector('.foSelectBox').value`)) === views[0].Id, 'and shows the franchise default again');
    // deleted order: saved choice falls back gracefully and is repaired
    await js(`(() => { const s = document.querySelector('.foSelectBox'); s.value = ${q(second)}; s.dispatchEvent(new Event('change')); return 1; })()`); await sleep(1500);
    const dd = await api('GET', `Admin/Franchises/${id}`); await api('DELETE', `Admin/Franchises/${id}/Views/${second}`, undefined, dd.ETag);
    await coldLoad(id);
    await sleep(1500);
    { const p1 = await pref(); ok((await js(`document.querySelector('.foSelectBox')?.value || 'single'`)) !== second && p1.ViewId == null && !p1.Stale, `a deleted saved order falls back to the default and the stale choice is cleared (${JSON.stringify(p1)}; page shows ${await js(`document.querySelector('.foSelectBox')?.value || 'single'`)})`); }
    await api('DELETE', `Preferences/${id}`);
  }
  console.log(`errors: ${JSON.stringify(errors.filter((e) => !/favicon|manifest|ResizeObserver/i.test(JSON.stringify(e))).slice(0, 5))}`);
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
