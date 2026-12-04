// Browser checks for the 0.3.2.0 -> 0.3.2.1 rehearsal (headless Firefox, disposable instance, 285 synthetic films).
// Usage: node rehearse_0321.mjs <base> <outdir> <old|new|write>
//  old:   0.3.2.0 (before the upgrade, and after a rollback): the second franchise ("Second Franchise", card in Movies) is appended to page 1 (BUG-006 visible).
//  new:   0.3.2.1: exactly one card, on the page where its name sorts, between its alphabetical neighbours; the Anime card/hiding behave as before.
//  write: 0.3.2.1: movie-only creation from the form, the editor keeps its search while adding (creates "Rehearsal Movies").
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
const here = dirname(fileURLToPath(import.meta.url));
const { session } = await import(resolve(here, '../../research/phase0/bidi.mjs'));
const [base, out, mode] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + `browser(${mode}) ` + m); if (!c) { fails++; } };
const key = (n) => n.replace(/^\*/, '').trim().replace(/^(the|a|an)\s+/i, '').toLowerCase();
const cmp = (a, b) => a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true });

await session(base, resolve(out), async ({ js, waitFor, sleep, navigate, errors }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const M = `movies?topParentId=${views.Movies}&collectionType=movies`, A = `tv?topParentId=${views.Anime}&collectionType=tvshows`;
  const names = () => js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none').map(c => (c.dataset.foFranchise ? '*' : '') + c.querySelector('.cardText').textContent.trim())`);
  const range = () => js(`[...document.querySelectorAll('span')].map(e => e.children.length ? '' : e.textContent.trim()).find(t => /^\\d+\\s*[-\\u2013]\\s*\\d+\\D+\\d+$/.test(t)) || ''`);
  const turn = async (icon) => { const before = await range(); await js(`(([...document.querySelectorAll('button')].find(b => b.querySelector('svg[data-testid="${icon}"]'))).click(), 1)`); for (let i = 0; i < 40 && (await range()) === before; i++) { await sleep(250); } await sleep(3500); };
  const go = async (target) => {
    await js(`(location.hash = '#/home', 1)`); await sleep(500); await js(`(location.hash = '#/${target}', 1)`);
    await waitFor(`document.querySelectorAll('.page:not(.hide) .card[data-id]').length >= 1`, target); await sleep(3500);
    for (let i = 0; i < 6 && /^\\d+/.test(await range()) && !/^1\\s*[-\\u2013]/.test(await range()); i++) { await turn('NavigateBeforeIcon'); }
  };
  const pages = async () => { await go(M); const all = [await names()]; for (let i = 0; i < 2; i++) { await turn('NavigateNextIcon'); all.push(await names()); } return all; };

  if (mode === 'old' || mode === 'new') {
    const p = await pages();
    const where = p.map((l, i) => (l.includes('*Second Franchise') ? i + 1 : 0)).filter(Boolean);
    if (mode === 'old') {
      // 0.3.2.0 does not know there are more pages: every page gets the card appended to its end (BUG-006), so it is shown three times.
      console.log('INFO last cards per page:', JSON.stringify(p.map((l) => l.slice(-2))));
      ok(where.length === 3, `0.3.2.0 behaviour (BUG-006): the one franchise card is shown on EVERY page, not once (pages ${where})`);
    } else {
      ok(where.length === 1, `exactly one "Second Franchise" card across the 3 pages (on page ${where})`);
      const pg = p[where[0] - 1], at = pg.indexOf('*Second Franchise');
      ok(where[0] === 3 || where[0] === 2, `0.3.2.1: the card sits on page ${where[0]}, not at the end of page 1`);
      ok(at > 0 && at < pg.length - 1 && cmp(key(pg[at - 1]), 'second franchise') <= 0 && cmp(key(pg[at + 1]), 'second franchise') >= 0, `alphabetical neighbours: "${pg[at - 1]}" < Second Franchise < "${pg[at + 1]}"`);
      await turn('NavigateBeforeIcon'); await turn('NavigateBeforeIcon');
      ok((await names()).every((x) => !x.startsWith('*Second')), 'back on page 1: no card, nothing duplicated');
    }
    // the Anime library: the other franchise's card and hiding are as before
    await go(A);
    const a = await names();
    ok(a.filter((x) => x === '*Dragon Ball — Unified').length === 1 && !a.some((x) => /^Dragon Ball (Z )?Kai$|^Dragonball Super$/.test(x)), 'Anime: one Dragon Ball card, its originals still hidden');
    ok(!a.some((x) => x.startsWith('*Second')), 'Anime: no card for the franchise placed in Movies');
  }
  if (mode === 'write') {
    await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
    const page = '#franchiseOrganizerPage';
    await waitFor(`document.querySelectorAll('${page} #foFranchises .foFranchiseRow').length > 0`, 'list');
    const q = (id) => `document.querySelector('${page} #${id}')`;
    const type = (id, v) => js(`(() => { const e = ${q(id)}; e.value = ${JSON.stringify(v)}; e.dispatchEvent(new Event('input', {bubbles: true})); return 1; })()`);
    await js(`(${q('foNewBox')}.open = true, 1)`);
    await type('foNewName', 'Rehearsal Movies'); await type('foSearch', 'Hotel'); await js(`(${q('foSearchGo')}.click(), 1)`);
    await waitFor(`${q('foResults')}.querySelectorAll('li').length > 0`, 'results');
    await js(`([...${q('foResults')}.querySelectorAll('button')].find(b => b.textContent === 'Add').click(), 1)`); await sleep(400);
    ok((await js(`${q('foSearch')}.value`)) === 'Hotel' && /Added/.test(await js(`${q('foResults')}.textContent`)), 'the form finds movies and keeps the search after Add ("Added")');
    await js(`(${q('foCreate')}.click(), 1)`); await waitFor(`/Created/.test(${q('foMessage')}.textContent)`, 'created');
    const fr = (await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises'), dataType:'json'})`)).Items.find((f) => f.Name === 'Rehearsal Movies');
    ok(!!fr, 'a movie-only franchise was created from the form without any series');
    await js(`(() => { const row = [...document.querySelectorAll('${page} #foFranchises .foFranchiseRow')].find(r => r.textContent.includes('Rehearsal Movies')); [...row.querySelectorAll('button')].find(b => b.textContent.trim() === 'Edit').click(); return 1; })()`);
    await waitFor(`!!document.querySelector('.foPanelBody')`, 'editor');
    const search = async (t) => { await js(`(() => { const i = document.querySelector('.foPanel input[aria-label="Search the library"]'); i.value = ${JSON.stringify(t)}; i.dispatchEvent(new Event('input', {bubbles:true})); [...document.querySelectorAll('.foPanel button')].find(b => b.textContent === 'Search').click(); return 1; })()`); await waitFor(`document.querySelectorAll('.foPanel .foSearchResults li').length > 1`, 'results'); };
    await search('Nova');
    const nodes = () => js(`document.querySelectorAll('.foPanel .foNode').length`);
    const n0 = await nodes();
    for (const label of ['Nova Saga Beginning', 'Nova Saga End']) {
      await js(`(() => { const li = [...document.querySelectorAll('.foPanel .foSearchResults li')].find(l => l.textContent.includes(${JSON.stringify(label)})); [...li.querySelectorAll('button')].find(b => b.textContent === 'Add').click(); return 1; })()`); await sleep(2000);
    }
    ok((await nodes()) === n0 + 2 && (await js(`document.querySelector('.foPanel input[aria-label="Search the library"]').value`)) === 'Nova', 'the editor adds two films one after the other and keeps the query');
    ok(/Nova Saga Beginning[^|]*Added/.test(await js(`[...document.querySelectorAll('.foPanel .foSearchResults li')].map(l => l.textContent).join(' | ')`)), 'added films read "Added"');
  }
  ok(!errors.some((e) => /FranchiseOrganizer/.test(e)), 'no plugin console error');
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
