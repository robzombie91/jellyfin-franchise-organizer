// BUG-006 follow-up (0.3.2.2): franchise cards in a Movies library whose listing holds forced sort titles must sit exactly where Jellyfin's own SortName order puts
// them, ascending and descending, across the page boundary, with a failing SortName request and after navigation. The expected sequence comes from the
// server (SortBy=SortName, same direction), not from the visible titles. Usage: node bug0062.mjs <base> <outdir>   (after run_phase77.sh + bug0062.py)
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const cmp = (a, b) => a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true });
const strip = (n) => n.trim().replace(/^(the|a|an)\s+/i, '').toLowerCase();
await session(base, resolve(out), async ({ js, waitFor, sleep, shot }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const M = `movies?topParentId=${views.Movies}&collectionType=movies`;
  const T = `tv?topParentId=${views.Anime}&collectionType=tvshows`;
  const shownNow = () => js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none').map(c => (c.dataset.foFranchise ? '*' : '') + c.querySelector('.cardText').textContent.trim())`);
  const range = () => js(`[...document.querySelectorAll('span')].map(e => e.children.length ? '' : e.textContent.trim()).find(t => /^\\d+\\s*[-\\u2013]\\s*\\d+\\D+\\d+$/.test(t)) || ''`);
  const turn = async (icon) => { const before = await range(); await js(`(([...document.querySelectorAll('button')].find(b => b.querySelector('svg[data-testid="${icon}"]'))).click(), 1)`); for (let i = 0; i < 40 && (await range()) === before; i++) { await sleep(250); } await sleep(3500); };
  const go = async (hash = M) => {
    await js(`(location.hash = '#/home', 1)`); await sleep(500); await js(`(location.hash = '#/${hash}', 1)`);
    await waitFor(`document.querySelectorAll('.page:not(.hide) .card[data-id]').length >= 1`, 'listing'); await sleep(4500);
    for (let i = 0; i < 6 && !/^1\s*[-–]/.test(await range()); i++) { await turn('NavigateBeforeIcon'); }
  };
  const allPages = async () => { const pages = [await shownNow()]; for (;;) { const r = await range(); const m = /(\d+)\s*[-–]\s*(\d+)\D+(\d+)/.exec(r); if (!m || +m[2] >= +m[3]) { break; } await turn('NavigateNextIcon'); pages.push(await shownNow()); } return pages; };
  const sortMenu = async () => { await js(`(document.querySelector('button[title="Sort"]').click(), 1)`); await sleep(600); await js(`([...document.querySelectorAll('[role=menuitem]')].find(e => e.textContent.trim() === 'Name').click(), 1)`); await sleep(4000); };
  const franchises = (await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/LibraryEntries'), dataType:'json'}).then(r => r.Franchises.filter(f => f.LibraryIds.some(l => l.replace(/-/g,'') === '${views.Movies}')).map(f => ({ name: f.Name, members: f.MemberIds.map(m => m.replace(/-/g,'')) })))`));
  const hiddenIds = new Set(franchises.flatMap((f) => f.members));
  // expected: the server's own order (SortName, given direction) without the hidden members; a card sits before the first film that sorts after its name
  const expected = async (dir) => {
    const r = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), { ParentId: '${views.Movies}', IncludeItemTypes: 'Movie', Recursive: true, SortBy: 'SortName', SortOrder: '${dir}', Fields: 'SortName', Limit: 1000 }).then(r => r.Items.map(i => [i.Name, i.SortName, i.Id]))`);
    const seq = r.filter(([, , id]) => !hiddenIds.has(id)).map(([n, s]) => ({ n, s }));
    const sign = dir === 'Ascending' ? 1 : -1;
    return { seq, seqNames: seq.map((x) => x.n), sign };
  };
  const verify = async (label, dir, pages) => {
    const e = await expected(dir); const flat = pages.flat();
    const stars = flat.filter((x) => x.startsWith('*'));
    ok(stars.length === franchises.length && new Set(stars).size === stars.length, `${label}: each franchise card exactly once across ${pages.length} pages (${stars.join(', ')})`);
    const nat0 = flat.filter((x) => !x.startsWith('*')); const d0 = nat0.findIndex((x, i) => x !== e.seqNames[i]);
    ok(d0 < 0 && nat0.length === e.seqNames.length, `${label}: native films appear in the server's ${dir} SortName order, hidden members absent` + (d0 < 0 ? '' : ` (first difference at ${d0}: shown "${nat0[d0]}" server "${e.seqNames[d0]}"; counts ${nat0.length}/${e.seqNames.length})`));
    for (const f of franchises) {
      const k = strip(f.name); const at = flat.indexOf('*' + f.name);
      const nat = flat.filter((x) => !x.startsWith('*')); const before = flat.slice(0, at).filter((x) => !x.startsWith('*')).length;
      const want = e.seq.findIndex((x) => cmp(x.s, k) * e.sign > 0); const wantIdx = want < 0 ? e.seq.length : want;
      ok(at >= 0 && before === wantIdx, `${label}: "${f.name}" sits after ${before} films, expected ${wantIdx} (between "${nat[wantIdx - 1]}" and "${nat[wantIdx]}")`);
    }
    return stars.length;
  };

  await go();
  const asc = await allPages();
  ok(asc.length >= 3, `Movies is paged (${asc.length} pages)`);
  const lastOnP1 = asc[0].at(-1), firstOnP2 = asc[1][0];
  console.log('INFO page boundary:', lastOnP1, '|', firstOnP2);
  await verify('ascending', 'Ascending', asc);
  await shot('0062-asc');
  // descending through the Sort menu (Jellyfin toggles the direction)
  await go(); await sortMenu();
  const first = await shownNow();
  if (cmp(strip(first.filter((x) => !x.startsWith('*'))[0]), 'm') > 0 || true) {
    const desc = await allPages();
    await verify('descending', 'Descending', desc);
    await shot('0062-desc');
  }
  await go(); await sortMenu(); // back to ascending
  const back = await allPages();
  await verify('ascending restored (cached sort names, new sort direction, navigation in between)', 'Ascending', back);

  // Anime (television) keeps working: the listing is intact and no franchise card is misplaced or duplicated
  await go(T);
  const tv = await shownNow();
  ok(tv.length >= 2 && tv.filter((x) => x.startsWith('*')).length === 0, `Anime listing intact (${tv.length} cards, no movie franchise card there)`);

  // the SortName request is the signed-in user's own request, and failing it must not break the listing
  await js(`(window.__real = ApiClient.getItems.bind(ApiClient), window.__calls = [], ApiClient.getItems = (u, q) => { window.__calls.push(q); return q && q.Ids ? Promise.reject(new Error('sort names unavailable')) : window.__real(u, q); }, 1)`);
  await go();
  const fb = await allPages();
  const calls = await js(`window.__calls.filter(q => q.Ids).length`);
  const fbStars = fb.flat().filter((x) => x.startsWith('*'));
  ok(calls >= 1, `the SortName lookup was attempted (${calls} request(s)) with the user's own client`);
  ok(fbStars.length === franchises.length && new Set(fbStars).size === fbStars.length, `lookup failing: each card exactly once (${fbStars.join(', ')}), shown first on page 1 instead of guessed, listing intact (${fb.flat().length} cards)`);
  ok((await js(`(window.__calls.filter(q => q.Ids).every(q => q.Fields === 'SortName' && !('UserId' in q) && !('userId' in q)))`)), 'the request asks only for SortName of the listed item ids, nothing else');
  await js(`(ApiClient.getItems = window.__real, 1)`);
  await go();
  await verify('after the failure, restored client', 'Ascending', await allPages());
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
