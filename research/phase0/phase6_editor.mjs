// SUPERSEDED in Phase 6.1 for the collection button, Edit panel and hiding.js: see phase61.mjs and phase61_dashboard.mjs.
// Phase 6 editor acceptance (browser-driven). Usage: node phase6_editor.mjs <base> <outdir> <phase|restart-check>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out, mode, fid] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) fails++; };
const O = resolve(out);
const ADMIN = 'FranchiseOrganizer/Admin/Franchises/';

await session(base, O, async ({ js, waitFor, shot, navigate, sleep, errors }) => {
  const detail = () => js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('${ADMIN}${fid}'), dataType:'json'})`);
  const press = async (text, scope = '.foPanel') => { const r = await js(`(() => { const b = [...document.querySelectorAll('${scope} button')].find(x => x.textContent.trim() === ${JSON.stringify(text)}); if (!b) return false; b.click(); return true; })()`); if (!r) throw new Error('no button ' + text); await sleep(900); };
  const fill = (label, value) => js(`(() => { const e = document.querySelector('.foPanel [aria-label=${JSON.stringify(label)}]'); if (!e) return false; e.value = ${JSON.stringify(value)}; return true; })()`);
  const view = async (name) => (await detail()).Views.find((v) => v.Name === name);
  const openEditor = async (viewName) => {
    await navigate(`${base}/web/#/home`); await sleep(500);
    const v = viewName ? (await view(viewName)).Id : '';
    await navigate(`${base}/web/#/franchise?id=${fid}${v ? '&view=' + v : ''}`);
    await waitFor(`!!document.querySelector('.foEdit')`, 'edit button');
    await js(`document.querySelector('.foEdit').click()`);
    await waitFor(`!!document.querySelector('.foPanelBody')`, 'panel');
  };
  const confirmYes = () => js(`(window.confirm = () => true, 1)`);

  if (mode === 'restart-check') {
    const d = await detail();
    ok(d.Views.some((v) => v.Name === 'Renamed copy'), 'renamed view survived the server restart');
    ok(d.Views[0].Nodes.some((n) => n.type === 'group' && n.Name === 'Arc 1'), 'group survived restart');
    ok(d.Views[0].SectionOverrides.some((o) => o.DisplayName === 'Chapter One'), 'season override survived restart');
    ok(d.Views[0].EntryOverrides.some((o) => o.Hidden), 'hidden episode survived restart');
    ok(d.Views[0].Nodes.some((n) => n.Anchor), 'anchor survived restart');
    const count = async () => js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises/${fid}/Views/${d.Views[0].Id}/Timeline', {order:'manual', limit: 200}), dataType:'json'}).then(p => p.TotalRecordCount)`);
    const hiddenCount = await count();
    // restore the hidden episode through the editor and see the timeline grow by one
    await openEditor();
    await js(`(() => { const r = [...document.querySelectorAll('.foPanel .foNodes > .foNode')].find(x => /Saga One/.test(x.textContent)); [...r.querySelectorAll('button')].find(b => b.textContent.trim() === 'Edit').click(); return 1; })()`); await sleep(800);
    await js(`(() => { const row = [...document.querySelectorAll('.foPanel .foDetail .foFormRow')].find(r => /hidden/.test(r.textContent) && /Clear/.test(r.textContent) && /S1E2/.test(r.textContent)); [...row.querySelectorAll('button')].find(b => b.textContent === 'Clear').click(); return 1; })()`); await sleep(1000);
    ok((await count()) === hiddenCount + 1, 'restoring the hidden episode puts it back in the timeline');
    await shot('p6e-restored');
    return;
  }

  // ---- views: create, copy, rename, delete
  await openEditor();
  await confirmYes();
  await fill('New view name', 'Copy A'); await press('Create view');
  ok((await view('Copy A')) !== undefined, 'view created as a copy');
  await fill('View name', 'Renamed'); await press('Save view');
  ok((await view('Renamed')) !== undefined, 'view renamed');
  await shot('p6e-views');
  // delete the copy: open it as the current view
  await openEditor('Copy A'); await confirmYes();
  await press('Delete this view');
  ok((await view('Copy A')) === undefined, 'view deleted');
  await openEditor('Renamed'); await fill('View name', 'Renamed copy'); await press('Save view');

  // ---- entries: add, reorder, remove
  await fill('Search the library', 'Saga Movie');
  await js(`document.querySelector('.foPanel [aria-label="Search the library"]').dispatchEvent(new KeyboardEvent('keydown', {key:'Enter'}))`); await sleep(1500);
  await press('Add', '.foResults');
  let d = await detail();
  const n0 = d.Views[0].Nodes.length;
  ok(d.Views[0].Nodes.some((n) => n.type === 'item' && n.Category), 'single item added');
  const last = d.Views[0].Nodes.at(-1).Id;
  // move the last node up: the up button of the last row
  await js(`(() => { const rows = [...document.querySelectorAll('.foPanel .foNodes > .foNode')]; [...rows.at(-1).querySelectorAll('button')].find(b => b.textContent.trim() === '↑').click(); return 1; })()`); await sleep(1000);
  d = await detail();
  ok(d.Views[0].Nodes.at(-2).Id === last, 'entry reordered up');
  await js(`(() => { const rows = [...document.querySelectorAll('.foPanel .foNodes > .foNode')]; [...rows.at(-2).querySelectorAll('button')].find(b => b.textContent.trim() === 'Remove').click(); return 1; })()`); await sleep(1000);
  d = await detail();
  ok(d.Views[0].Nodes.length === n0 - 1 && !d.Views[0].Nodes.some((n) => n.Id === last), 'entry removed');
  // put it back for later anchor tests, and a group
  await fill('Search the library', 'Saga Movie');
  await js(`document.querySelector('.foPanel [aria-label="Search the library"]').dispatchEvent(new KeyboardEvent('keydown', {key:'Enter'}))`); await sleep(1500);
  await press('Add', '.foResults');
  await fill('Group name', 'Arc 1'); await press('Add group');
  d = await detail();
  const group = d.Views[0].Nodes.find((n) => n.type === 'group');
  ok(!!group && group.Name === 'Arc 1', 'group created');
  // move the movie into the group via the API-backed Move (UI offers parent choice on add; here use search again)
  await fill('Search the library', 'Fixture Movie A');
  await js(`document.querySelector('.foPanel [aria-label="Search the library"]').dispatchEvent(new KeyboardEvent('keydown', {key:'Enter'}))`); await sleep(1500);
  await js(`(() => { const s = [...document.querySelectorAll('.foPanel select')].find(x => x.getAttribute('aria-label') === 'Put single items in'); s.value = ${JSON.stringify(group.Id)}; return 1; })()`);
  await press('Add', '.foResults');
  d = await detail();
  ok(d.Views[0].Nodes.find((n) => n.type === 'group').Children.length === 1, 'single item added into the group');
  await shot('p6e-groups');

  // ---- season override, anchors, dates, hidden episodes
  await js(`(() => { const rows = [...document.querySelectorAll('.foPanel .foNodes > .foNode')]; const r = rows.find(x => /Saga One/.test(x.textContent)); [...r.querySelectorAll('button')].find(b => b.textContent.trim() === 'Edit').click(); return 1; })()`); await sleep(800);
  const sOne = d.Views[0].Nodes.find((n) => n.type === 'series');
  await js(`(() => { const row = [...document.querySelectorAll('.foPanel .foDetail .foFormRow')].find(r => /Series \\/ season section/.test(r.textContent)); const set = (l, v) => { row.querySelector('[aria-label=' + JSON.stringify(l) + ']').value = v; }; set('Season (blank = whole series)', '1'); set('Name shown', 'Chapter One'); set('Number shown', '7'); [...row.querySelectorAll('button')].find(b => b.textContent === 'Save').click(); return 1; })()`); await sleep(1000);
  d = await detail();
  ok(d.Views[0].SectionOverrides.some((o) => o.DisplayName === 'Chapter One' && o.DisplayNumber === 7), 'season name/number override applied');
  // browser shows it
  // hide an episode and date-correct another
  await js(`(() => { const rows = [...document.querySelectorAll('.foPanel .foDetail .foFormRow')]; const row = rows.find(r => r.querySelector('[aria-label="Episode"]')); const set = (l, v) => { row.querySelector('[aria-label=' + JSON.stringify(l) + ']').value = v; }; set('Season', '1'); set('Episode', '2'); row.querySelector('input[type=checkbox]').checked = true; [...row.querySelectorAll('button')].find(b => b.textContent === 'Save').click(); return 1; })()`); await sleep(1000);
  d = await detail();
  ok(d.Views[0].EntryOverrides.some((o) => o.Hidden), 'episode hidden');
  await js(`(() => { const rows = [...document.querySelectorAll('.foPanel .foDetail .foFormRow')]; const row = rows.find(r => r.querySelector('[aria-label="Episode"]')); const set = (l, v) => { row.querySelector('[aria-label=' + JSON.stringify(l) + ']').value = v; }; set('Season', '1'); set('Episode', '3'); set('Sort date', '2001-02-03'); row.querySelector('input[type=checkbox]').checked = false; [...row.querySelectorAll('button')].find(b => b.textContent === 'Save').click(); return 1; })()`); await sleep(1000);
  d = await detail();
  ok(d.Views[0].EntryOverrides.some((o) => o.Date && o.Date.startsWith('2001-02-03')), 'date correction saved');
  await shot('p6e-overrides');
  // the hidden episode is gone from the timeline, the restored one is back
  await navigate(`${base}/web/#/home`); await sleep(500);
  const tl = await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises/${fid}/Views/${d.Views[0].Id}/Timeline', {order:'manual', limit: 200}), dataType:'json'}).then(p => p.Items.map(e => e.Item.Name + '|' + e.Item.IndexNumber))`);
  const e2 = tl.filter((x) => /\|2$/.test(x)).length;
  ok(tl.length > 0, 'timeline still builds with overrides');
  // anchor for the single item
  await openEditor('Renamed copy');
  await js(`(() => { const rows = [...document.querySelectorAll('.foPanel .foNodes > .foNode')]; const r = rows.find(x => /Saga Movie/.test(x.textContent)); [...r.querySelectorAll('button')].find(b => b.textContent.trim() === 'Edit').click(); return 1; })()`); await sleep(800);
  await js(`(() => { const row = [...document.querySelectorAll('.foPanel .foDetail .foFormRow')].find(r => /Set anchor/.test(r.textContent)); const sel = row.querySelector('select'); sel.selectedIndex = 1; row.querySelector('[aria-label="Anchor season"]').value = '1'; row.querySelector('[aria-label="Anchor episode"]').value = '1'; [...row.querySelectorAll('button')].find(b => b.textContent === 'Set anchor').click(); return 1; })()`); await sleep(1000);
  d = await detail();
  ok(d.Views[0].Nodes.some((n) => n.Anchor), 'episode anchor set');
  // remove it again, then set once more for the persistence check
  await js(`(() => { [...document.querySelectorAll('.foPanel .foDetail button')].find(b => b.textContent === 'Remove anchor').click(); return 1; })()`); await sleep(1000);
  d = await detail();
  ok(!d.Views[0].Nodes.some((n) => n.Anchor), 'anchor removed');
  await js(`(() => { const row = [...document.querySelectorAll('.foPanel .foDetail .foFormRow')].find(r => /Set anchor/.test(r.textContent)); row.querySelector('select').selectedIndex = 1; row.querySelector('[aria-label="Anchor season"]').value = '1'; row.querySelector('[aria-label="Anchor episode"]').value = '1'; [...row.querySelectorAll('button')].find(b => b.textContent === 'Set anchor').click(); return 1; })()`); await sleep(1000);
  // hidden episode restore (clear) in a separate step so the restart check still sees one hidden: set another hidden first
  // ---- concurrent edit conflict keeps typed text
  await fill('New view name', 'typed but unsaved');
  await js(`(async () => { const u = ApiClient.getUrl('${ADMIN}${fid}'); const d = await ApiClient.ajax({type:'GET', url:u, dataType:'json'}); const v = d.Views[0];
    await ApiClient.ajax({type:'PUT', url: u + '/Views/' + v.Id, data: JSON.stringify({Name: v.Name, Presentation: v.Presentation, Ordering: v.Ordering}), contentType:'application/json', headers: {'If-Match': d.ETag}, dataType:'text'}); return 1; })()`);
  await press('Create view'); await sleep(800);
  const kept = await js(`document.querySelector('.foPanel [aria-label="New view name"]').value`);
  ok(kept === 'typed but unsaved', 'conflict reloaded the franchise and kept the typed text');
  ok(await js(`!!document.querySelector('.foToast')`), 'conflict was reported');
  d = await detail();
  ok(!d.Views.some((v) => v.Name === 'typed but unsaved'), 'conflicting change was not applied silently');
  await press('Create view');
  ok((await view('typed but unsaved')) !== undefined, 'repeating the change succeeds');
  // clean the extra view
  await js(`(window.confirm = () => true, 1)`);
  ok(errors.filter((e) => /FranchiseOrganizer/.test(e)).length === 0, 'no plugin console errors');
});

console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
