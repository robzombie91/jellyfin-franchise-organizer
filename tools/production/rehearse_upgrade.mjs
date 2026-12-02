// Browser checks for the upgrade rehearsal (headless Firefox, disposable instance). Usage: node rehearse_upgrade.mjs <base> <outdir> <read|edit>
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
const here = dirname(fileURLToPath(import.meta.url));
const { session } = await import(resolve(here, '../../research/phase0/bidi.mjs'));
const [base, out, mode] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + 'browser ' + m); if (!c) fails++; };

await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors }) => {
  const press = async (text, scope) => { const r = await js(`(() => { const b = [...document.querySelectorAll('${scope} button')].find(x => x.textContent.trim() === ${JSON.stringify(text)}); if (!b) return false; b.click(); return true; })()`); if (!r) throw new Error('no button ' + text); await sleep(1200); };
  const fid = await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises', {limit: 10}), dataType:'json'}).then(p => p.Items[0].Id)`);
  const cid = await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises/${fid}'), dataType:'json'}).then(f => f.CollectionId)`);

  await navigate(`${base}/web/#/details?id=${cid}`);
  await waitFor(`!!document.querySelector('a.foOpen')`, 'open button');
  ok(true, 'native collection page offers "Open unified franchise"');
  await shot('up-collection');
  await js(`document.querySelector('a.foOpen').click()`);
  await waitFor(`document.querySelectorAll('.foCard').length >= 2`, 'unified browser');
  ok(true, 'unified browser opens (' + await js(`document.querySelector('.foTab.foActive')?.textContent`) + ' view)');
  await js(`[...document.querySelectorAll('.foTab')].find(x => x.textContent.trim() === 'Seasons').click()`);
  await waitFor(`document.querySelectorAll('.foCard').length > 3`, 'flattened seasons');
  const series = await js(`[...new Set([...document.querySelectorAll('.foSub')].map(x => x.textContent))]`);
  ok(series.length >= 2, 'flattened seasons of both series side by side: ' + JSON.stringify(series.slice(0, 4)));
  await shot('up-seasons');
  await js(`[...document.querySelectorAll('.foTab')].find(x => x.textContent.trim() === 'Timeline').click()`);
  await waitFor(`document.querySelectorAll('.foRow').length > 5`, 'timeline');
  ok(await js(`document.querySelectorAll('.foPlayed').length >= 1`), 'watched indicator on a played episode');
  ok(await js(`document.querySelectorAll('.foProgress').length >= 1`), 'resume bar on a partly watched episode');
  ok(/(Next up|Resume)/.test(await js(`document.getElementById('foNext').textContent`)), 'next-unwatched offered');
  await js(`[...document.querySelectorAll('.foTab')].find(x => x.textContent.trim() === 'Chronological').click()`);
  await waitFor(`document.querySelectorAll('.foRow').length > 5`, 'chronological'); 
  ok(true, 'chronological timeline loads');
  await shot('up-timeline');

  // hiding is off: original series are listed and nothing is replaced
  await navigate(`${base}/web/#/home`); await sleep(1000);
  await navigate(`${base}/web/#/tv`); await sleep(5000);
  ok(await js(`document.querySelectorAll('[data-fo-replacement]').length === 0 && document.querySelectorAll('[data-fo-hidden]').length === 0`), 'hiding is off: no card replaced or hidden in Shows');
  await shot('up-shows');

  // Home Screen Sections page
  await navigate(`${base}/web/#/home`); await sleep(5000);
  ok(await js(`document.querySelectorAll('.homeSectionsContainer .section, .homeSectionsContainer .verticalSection').length > 0`), 'home page renders its sections');
  await shot('up-home');

  await navigate(`${base}/web/#/franchise?id=${fid}`);
  await waitFor(`!!document.querySelector('.foEdit')`, 'edit button');
  await js(`document.querySelector('.foEdit').click()`);
  await waitFor(`!!document.querySelector('.foPanelBody')`, 'editor panel');
  ok(await js(`document.querySelectorAll('.foPanel .foNodes > .foNode').length >= 2`), 'editor opens and lists the franchise entries');
  if (mode === 'edit') {
    await js(`(() => { document.querySelector('.foPanel [aria-label="New view name"]').value = 'Upgrade view'; return 1; })()`);
    await press('Create view', '.foPanel');
    await js(`(() => { const i = document.querySelector('.foPanel [aria-label="Search the library"]'); i.value = 'Saga Movie'; i.dispatchEvent(new KeyboardEvent('keydown', {key: 'Enter'})); return 1; })()`); await sleep(2000);
    const added = await js(`(() => { const b = [...document.querySelectorAll('.foPanel .foResults button')][0]; if (!b) return false; b.click(); return true; })()`); await sleep(1500);
    ok(added, 'editor can add a movie entry');
    const d = await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${fid}'), dataType:'json'})`);
    ok(d.Views.some((v) => v.Name === 'Upgrade view') && d.Views.some((v) => v.Nodes.some((n) => n.type === 'item')), 'edits persisted by the server');
    await shot('up-editor');
  }
  ok(errors.filter((e) => /FranchiseOrganizer/.test(e)).length === 0, 'no plugin console errors');
});
console.log(fails ? `${fails} FAILED` : 'browser checks passed');
process.exit(fails ? 1 : 0);
