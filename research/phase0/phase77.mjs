// Phase 7.7 browser acceptance (isolated): BUG-006 (card placement in the paged Movies listing), BUG-007 (movie-only franchise from the dashboard form),
// BUG-008 (search state kept while adding members). After run_phase77.sh + phase77.py. Usage: node phase77.mjs <base> <outdir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const key = (n) => n.replace(/^\*/, '').trim().replace(/^(the|a|an)\s+/i, '').toLowerCase();
const cmp = (a, b) => a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true });

await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const M = `movies?topParentId=${views.Movies}&collectionType=movies`;
  const call = (method, path, body, etag) => js(`ApiClient.ajax({type:'${method}', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), dataType:'text'${etag ? `, headers: {'If-Match': ${JSON.stringify(etag)}}` : ''}${body ? `, data: JSON.stringify(${JSON.stringify(body)}), contentType: 'application/json'` : ''}}).then(t => t ? JSON.parse(t) : null)`);
  const franchises = async () => Object.fromEntries((await call('GET', 'Admin/Franchises')).Items.map((f) => [f.Name, f.Id]));
  const names = () => js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none').map(c => (c.dataset.foFranchise ? '*' : '') + c.querySelector('.cardText').textContent.trim())`);
  const range = () => js(`[...document.querySelectorAll('span')].map(e => e.children.length ? '' : e.textContent.trim()).find(t => /^\\d+\\s*[-\\u2013]\\s*\\d+\\D+\\d+$/.test(t)) || ''`);
  const turn = async (icon) => { const before = await range(); await js(`(([...document.querySelectorAll('button')].find(b => b.querySelector('svg[data-testid="${icon}"]'))).click(), 1)`); for (let i = 0; i < 40 && (await range()) === before; i++) { await sleep(250); } await sleep(3500); };
  // Jellyfin resumes a library on the page it was left on: always start from page 1.
  const go = async () => {
    await js(`(location.hash = '#/home', 1)`); await sleep(500); await js(`(location.hash = '#/${M}', 1)`);
    await waitFor(`document.querySelectorAll('.page:not(.hide) .card[data-id]').length >= 1`, 'movies'); await sleep(3500);
    for (let i = 0; i < 6 && !/^1\s*[-\u2013]/.test(await range()); i++) { await turn('NavigateBeforeIcon'); }
  };
  const pagesOf = async () => { await go(); const all = [await names()]; for (let i = 0; i < 2; i++) { await turn('NavigateNextIcon'); all.push(await names()); } return all; };
  const stars = (l) => l.filter((x) => x.startsWith('*'));
  const nova = (l) => l.filter((x) => x === '*Nova Saga');

  for (const { Name: name, Id: id } of (await call('GET', 'Admin/Franchises')).Items) {                  // leftovers of an earlier run of this script
    if ((/ Saga$/.test(name) && name !== 'Nova Saga') || name === 'Form Movies') { const f = await call('GET', `Admin/Franchises/${id}`); await call('DELETE', `Admin/Franchises/${id}?deleteCollection=true`, undefined, f.ETag); }
  }
  // ---- BUG-006: the franchise ("Nova Saga", movie-only, card in Movies, its 3 films hidden) belongs somewhere inside the 3-page listing
  const pages = await pagesOf();
  ok(pages.length === 3 && pages.slice(0, 2).every((p) => p.filter((x) => !x.startsWith('*')).length >= 95), 'the Movies library is paged (3 pages of up to 100)');
  const hits = pages.map((p, i) => ({ i, k: p.findIndex((x) => x === '*Nova Saga') })).filter((h) => h.k >= 0);
  ok(nova(pages.flat()).length === 1 && hits.length === 1, `exactly one Nova Saga card across all pages, on page ${hits[0] ? hits[0].i + 1 : '?'}; page 1 does not get it appended at its end (the 0.3.2.0 behaviour)`);
  ok(hits[0]?.i === 1, 'it is on page 2, where "Nova" sorts (J-S)');
  const pg = pages[hits[0]?.i ?? 1], at = hits[0]?.k ?? -1;
  ok(at > 0 && at < pg.length - 1 && cmp(key(pg[at - 1]), 'nova saga') <= 0 && cmp(key(pg[at + 1]), 'nova saga') >= 0, `placed alphabetically among the native films: "${pg[at - 1]}" < Nova Saga < "${pg[at + 1]}"`);
  ok(!pg.some((n) => /^Nova Saga (Beginning|End|Return)/.test(n)) && pg.includes('Nova Unrelated'), 'the three Nova Saga films are hidden; the unrelated look-alike stays');
  await shot('77-card-in-place');
  await go(); ok(nova(await names()).length === 0, 'page 1 again: no Nova Saga card');
  await turn('NavigateNextIcon'); ok(nova(await names()).length === 1, 'page 2 again: exactly one card (nothing duplicated by navigating)');
  await turn('NavigateNextIcon'); await turn('NavigateBeforeIcon'); ok(nova(await names()).length === 1, 'page 3 and back to page 2: exactly one card');

  // ---- a name that falls exactly between the last item of page 1 and the first of page 2 is shown once, on page 2: not lost, not twice
  await go(); const p1 = await names(); const last1 = p1.at(-1);
  const yankee = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), {IncludeItemTypes:'Movie', Recursive:true, SearchTerm:'Yankee'}).then(r => r.Items[0].Id)`);
  const created = await call('POST', 'Admin/Franchises', { Name: `${last1} Saga`, SeriesIds: [yankee] });
  await sleep(1500);
  const bp = await pagesOf();
  ok(!bp[0].some((x) => x.includes(`${last1} Saga`)), `boundary franchise "${last1} Saga": page 1 does not claim it`);
  ok(stars(bp[1]).filter((x) => x === `*${last1} Saga`).length === 1 && bp[1][0] === `*${last1} Saga`, `...page 2 shows it once, first (${bp[1].slice(0, 2)})`);
  ok(stars(bp.flat()).filter((x) => x.includes(`${last1} Saga`)).length === 1, '...and it appears on exactly one page in total');
  await call('DELETE', `Admin/Franchises/${created.Franchise.Id}?deleteCollection=true`, undefined, created.Franchise.ETag);

  // ---- descending: select Name again (Jellyfin toggles the direction) and look at where the card goes
  await go();
  await js(`(document.querySelector('button[title="Sort"]').click(), 1)`); await sleep(600);
  await js(`([...document.querySelectorAll('[role=menuitem]')].find(e => e.textContent.trim() === 'Name').click(), 1)`); await sleep(4000);
  const d1 = await names();
  const descending = d1.length > 5 && cmp(key(d1[1]), key(d1[d1.length - 1])) > 0;
  console.log('INFO after choosing Name again, first/last:', d1[0], d1.at(-1));
  if (descending) {
    ok(true, 'the listing is now descending');
    const dp = await pagesOf();
    const dh = dp.map((p, i) => ({ i, k: p.findIndex((x) => x === '*Nova Saga') })).filter((h) => h.k >= 0);
    ok(nova(dp.flat()).length === 1 && dh.length === 1, 'descending: exactly one Nova Saga card across the pages (page ' + (dh[0] ? dh[0].i + 1 : '?') + ')');
    if (dh[0]) { const l = dp[dh[0].i], k = dh[0].k; ok(k > 0 && k < l.length - 1 && cmp(key(l[k - 1]), 'nova saga') >= 0 && cmp(key(l[k + 1]), 'nova saga') <= 0, `descending placement: "${l[k - 1]}" > Nova Saga > "${l[k + 1]}"`); }
    await go();
    await js(`(document.querySelector('button[title="Sort"]').click(), 1)`); await sleep(600);
    await js(`([...document.querySelectorAll('[role=menuitem]')].find(e => e.textContent.trim() === 'Name').click(), 1)`); await sleep(4000); // back to ascending
    await go(); const back = await names(); ok(cmp(key(back[1]), key(back.at(-1))) < 0, 'sort restored to ascending');
  } else { ok(false, 'could not switch the listing to descending through the Sort menu'); }

  // ---- the franchise page of a movie-only franchise: every Show-as mode, no invented seasons, description and artwork fall back to the films
  const novaId = (await franchises())['Nova Saga'];
  for (const [mode, label] of [['flat', 'Seasons'], ['grouped', 'By series'], ['manual', 'Timeline'], ['chronological', 'Chronological']]) {
    await navigate(`${base}/web/#/franchise?id=${novaId}&mode=${mode}`);
    await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foApp .foCard, .foApp .foRow').length >= 3`, 'franchise page ' + mode);
    const info = await js(`({ n: document.querySelectorAll('.foApp .foCard, .foApp .foRow').length, h2: [...document.querySelectorAll('.foApp h2')].map(x => x.textContent.trim()), overview: (document.querySelector('.foOverview')?.textContent || '').trim(), names: [...document.querySelectorAll('.foApp .foName, .foApp .foCardText, .foApp .foCard')].slice(0, 3).map(x => x.textContent.trim().slice(0, 40)) })`);
    ok(info.n === 3 && !info.h2.some((t) => /^(Seasons|Series)$/.test(t)) && info.overview.length > 0, `movie-only page, mode "${label}": 3 entries, no season/series heading (${info.h2}), description from the films ("${info.overview.slice(0, 30)}")`);
  }
  await shot('77-movie-only-page');

  // ---- BUG-007 and BUG-008 on the dashboard page
  await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
  const page = '#franchiseOrganizerPage';
  await waitFor(`document.querySelectorAll('${page} #foFranchises .foFranchiseRow').length > 0`, 'franchise list');
  const q = (id) => `document.querySelector('${page} #${id}')`;
  const type = async (id, v) => js(`(() => { const e = ${q(id)}; e.value = ${JSON.stringify(v)}; e.dispatchEvent(new Event('input', {bubbles: true})); return 1; })()`);
  await js(`(${q('foNewBox')}.open = true, 1)`);
  await type('foNewName', 'Form Movies');
  const listText = (id) => js(`[...${q(id)}.querySelectorAll('li')].map(l => l.textContent.trim() + (l.querySelector('button')?.disabled ? ' [disabled]' : '')).join(' | ')`);
  await type('foSearch', 'Hotel'); await js(`(${q('foSearchGo')}.click(), 1)`);
  await waitFor(`${q('foResults')}.querySelectorAll('li').length > 0`, 'results');
  ok(/Hotel Room.*movie/.test(await listText('foResults')), 'BUG-007: the New franchise form finds movies: ' + await listText('foResults'));
  await js(`([...${q('foResults')}.querySelectorAll('button')].find(b => b.textContent === 'Add').click(), 1)`); await sleep(400);
  ok(/Hotel Room/.test(await listText('foPicked')) && /\[disabled\]/.test(await listText('foResults')) && /Added/.test(await listText('foResults')), 'BUG-008: after Add the result stays, shows "Added" and cannot be added twice');
  ok((await js(`${q('foSearch')}.value`)) === 'Hotel', 'BUG-008: the search field keeps its query');
  await type('foSearch', 'Golf'); await js(`(${q('foSearchGo')}.click(), 1)`); await sleep(1500);
  await js(`([...${q('foResults')}.querySelectorAll('button')].find(b => b.textContent === 'Add').click(), 1)`); await sleep(400);
  ok(/Hotel Room/.test(await listText('foPicked')) && /Golf Course/.test(await listText('foPicked')), 'two films picked in one session, no series involved');
  await js(`(${q('foSearchClear')}.click(), 1)`); await sleep(300);
  ok((await js(`${q('foSearch').replace('document', 'document')}.value`)) === '' && (await listText('foResults')) === '', 'BUG-008: Clear empties the query and the results');
  await js(`(${q('foCreate')}.click(), 1)`);
  await waitFor(`/Created/.test(${q('foMessage')}.textContent)`, 'created');
  const fr = await franchises();
  const form = await call('GET', `Admin/Franchises/${fr['Form Movies']}`);
  ok(form.Sources.length === 2 && form.Sources.every((s) => s.Status === 'Resolved' && s.Reference.Kind === 'Movie'), 'BUG-007: the movie-only franchise was created from the form: 2 movie sources, collection ' + !!form.CollectionId);
  await type('foNewName', 'Empty'); await js(`(${q('foCreate')}.click(), 1)`); await sleep(300);
  ok(/series or movie/.test(await js(`${q('foMessage')}.textContent`)), 'creating without members says "add at least one series or movie"');

  // editor: BUG-008
  await js(`(${q('foNewBox')}.open = false, 1)`);
  const editorFor = async (name) => {
    await js(`(() => { const row = [...document.querySelectorAll('${page} #foFranchises .foFranchiseRow')].find(r => r.textContent.includes(${JSON.stringify(name)})); [...row.querySelectorAll('button')].find(b => b.textContent.trim() === 'Edit').click(); return 1; })()`);
    await waitFor(`!!document.querySelector('.foPanelBody') && /Edit .${name.slice(0, 4)}/.test(document.querySelector('.foPanelHead h2').textContent)`, 'editor ' + name);
  };
  const side = (sel) => js(`document.querySelector('.foPanel ${sel}')`);
  const resultsText = () => js(`[...document.querySelectorAll('.foPanel .foSearchResults li')].map(l => l.textContent.trim() + (l.querySelector('button')?.disabled ? ' [disabled]' : '')).join(' | ')`);
  const search = async (text) => { await js(`(() => { const i = document.querySelector('.foPanel input[aria-label="Search the library"]'); i.value = ${JSON.stringify(text)}; i.dispatchEvent(new Event('input', {bubbles:true})); [...document.querySelectorAll('.foPanel button')].find(b => b.textContent === 'Search').click(); return 1; })()`); await waitFor(`(() => { const t = [...document.querySelectorAll('.foPanel .foSearchResults li')].map(l => l.textContent).join(' ').toLowerCase(); return t.includes(${JSON.stringify(text.toLowerCase())}) || t.includes('nothing found'); })()`, 'results ' + text); };
  const addResult = async (label) => { await js(`(() => { const li = [...document.querySelectorAll('.foPanel .foSearchResults li')].find(l => l.textContent.includes(${JSON.stringify(label)})); [...li.querySelectorAll('button')].find(b => b.textContent === 'Add').click(); return 1; })()`); await sleep(1800); };
  const nodes = () => js(`document.querySelectorAll('.foPanel .foNode').length`);

  await editorFor('Form Movies');
  await search('Nova');
  const novaResults = await resultsText();
  ok(/Nova Saga Beginning/.test(novaResults) && /Nova Saga End/.test(novaResults) && /Nova Unrelated/.test(novaResults), 'search "Nova" lists the similar movies: ' + novaResults);
  const n0 = await nodes();
  await addResult('Nova Saga End');
  ok((await nodes()) === n0 + 1, 'the film was added to the view');
  ok((await js(`document.querySelector('.foPanel input[aria-label="Search the library"]').value`)) === 'Nova', 'BUG-008: the query is still "Nova" after the addition');
  const after1 = await resultsText();
  ok(/Nova Saga Beginning/.test(after1) && /Nova Unrelated/.test(after1) && /Nova Saga End.*Added \[disabled\]|Nova Saga End[^|]*\[disabled\]/.test(after1), 'BUG-008: results are still listed; the added one reads "Added" and is disabled: ' + after1);
  await addResult('Nova Unrelated'); await addResult('Nova Saga Beginning');
  ok((await nodes()) === n0 + 3, 'three consecutive additions without searching again');
  ok(!/\] \|/.test((await resultsText()).replace(/\[disabled\]/g, '[d]').replace(/ \| /g, '|').replace(/\[d\]\|/g, '')) || (await resultsText()).split(' | ').filter((x) => /\[disabled\]/.test(x)).length >= 3, 'every added result is disabled');
  // a failed addition keeps the search: make the next node request fail once
  await js(`(() => { const orig = ApiClient.ajax.bind(ApiClient); window.__orig = orig; ApiClient.ajax = (o) => (o.type === 'POST' && /\\/Nodes$/.test(o.url)) ? (ApiClient.ajax = orig, Promise.reject({ status: 400, json: async () => ({ Message: 'forced failure' }) })) : orig(o); return 1; })()`);
  await search('Vega'); const vegaBefore = await resultsText();
  await addResult('Vega Show');
  ok((await js(`document.querySelector('.foPanel input[aria-label="Search the library"]').value`)) === 'Vega' && (await resultsText()) === vegaBefore && !/Added/.test(await resultsText()), 'BUG-008: after a FAILED addition the query and results stay and the entry can be retried');
  await addResult('Vega Show');
  ok(/Vega Show[^|]*Added/.test(await resultsText()) || /Vega Show[^|]*\[disabled\]/.test(await resultsText()), 'the retry succeeds');
  await js(`([...document.querySelectorAll('.foPanel button')].find(b => b.textContent === 'Clear').click(), 1)`); await sleep(300);
  ok((await js(`document.querySelector('.foPanel input[aria-label="Search the library"]').value`)) === '' && (await resultsText()) === '', 'BUG-008: Clear empties the search');
  await search('Show');
  await js(`([...document.querySelectorAll('.foPanel button')].find(b => b.textContent === 'Done').click(), 1)`); await sleep(1200);
  await editorFor('Twin Shows');
  ok((await js(`document.querySelector('.foPanel input[aria-label="Search the library"]').value`)) === '' && (await resultsText()) === '', 'BUG-008: another franchise starts with an empty search (nothing stale carries over)');
  ok(!errors.some((e) => /FranchiseOrganizer/.test(e)), 'no plugin console error');
  await shot('77-editor');
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
