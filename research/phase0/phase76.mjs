// Phase 7.6 / BUG-004 browser acceptance (isolated). After run_phase74.sh <merged snapshot> + phase76.py. Usage: node phase76.mjs <base> <outdir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const O = resolve(out);

await session(base, O, async ({ js, waitFor, shot, navigate, sleep, errors }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const A = `tv?topParentId=${views.Anime}&collectionType=tvshows`, M = `movies?topParentId=${views.Movies}&collectionType=movies`;
  const call = (method, path, body) => js(`ApiClient.ajax({type:'${method}', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), dataType:'text'${body ? `, data: JSON.stringify(${JSON.stringify(body)}), contentType: 'application/json'` : ''}}).then(t => t ? JSON.parse(t) : null)`);
  const fid = async (n) => (await call('GET', 'Admin/Franchises')).Items.find((f) => f.Name === n).Id;
  const POK = await fid('Pokémon'), DIG = await fid('Digimon');
  const setP = (id, body) => call('PUT', `Admin/Franchises/${id}/Presentation`, body);
  const list = async (target, label) => {
    await js(`(location.hash = '#/home', 1)`); await sleep(500);
    await js(`(location.hash = '#/${target}', 1)`);
    await waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length >= 1`, label);
    await sleep(3500);
    return js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none').map(c => (c.dataset.foFranchise ? '*' : '') + c.querySelector('.cardText').textContent.trim())`);
  };
  const stars = (l) => l.filter((x) => x.startsWith('*')).sort();
  const natives = (l) => l.filter((x) => !x.startsWith('*'));

  // ---- A. explicit placement Anime; Pokémon hides, Digimon does not (state left by phase76.py)
  const pres = await call('GET', `Admin/Franchises/${POK}/Presentation`);
  ok(pres.HideOriginals && pres.DisplayLibraryIds.length === 1, 'precondition: Pokémon placed in one library with hiding on');
  let anime = await list(A, 'Anime');
  console.log('Anime:', JSON.stringify(anime));
  ok(JSON.stringify(stars(anime)) === JSON.stringify(['*Digimon', '*Pokémon']), 'Anime shows one Pokémon and one Digimon franchise card');
  ok(!natives(anime).some((n) => n.startsWith('Pokémon')), 'Pokémon originals (5 series) are hidden in Anime');
  ok(natives(anime).filter((n) => n.startsWith('Digimon')).length === 4 && natives(anime).includes('Unrelated Show'), 'Digimon originals (hiding off) and the unrelated show stay listed');
  await shot('76-01-anime-listing');
  let movies = await list(M, 'Movies');
  console.log('Movies:', JSON.stringify(movies));
  ok(stars(movies).length === 0, 'Movies shows NO franchise card');
  ok(natives(movies).length === 2 && natives(movies).includes('Unrelated Movie') && natives(movies).some((n) => n.startsWith('Digimon')), 'the 33 Pokémon films are hidden in Movies; Digimon: The Movie (hiding off) and the unrelated movie remain');
  await shot('76-02-movies-listing');

  // navigation between designated and secondary libraries
  for (const target of [A, M, A, M]) {
    const l = await list(target, 'nav');
    ok(target === A ? stars(l).length === 2 && !natives(l).some((n) => n.startsWith('Pokémon')) : stars(l).length === 0 && natives(l).length === 2, `navigation to ${target.startsWith('tv') ? 'Anime' : 'Movies'} keeps placement and hiding consistent`);
  }
  // Watchlist URL navigation then back
  await js(`(Dashboard.navigate('home?pageTab=watchlist'), true)`); await sleep(2500);
  movies = await list(M, 'Movies after watchlist');
  ok(stars(movies).length === 0 && natives(movies).length === 2, 'Movies after a Watchlist-URL visit: same state');

  // franchise page from the Anime card, then back to the listing
  await list(A, 'Anime');
  await js(`document.querySelector('.page:not(.hide) [data-fo-franchise] a.foCardLink').click()`);
  await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard,.foRow').length > 3`, 'franchise page');
  await sleep(1500); await shot('76-03-franchise-page');
  ok(true, 'franchise page opens from the Anime card');

  // ---- B. fail-open: replacement page unreachable / entries unavailable
  await list(A, 'Anime');
  await js(`(() => { window.__ajax = ApiClient.ajax.bind(ApiClient); ApiClient.ajax = (o) => /FranchiseOrganizer\\/PageInfo\\//.test(o.url) ? Promise.reject({ status: 500 }) : window.__ajax(o); return 1; })()`);
  movies = await list(M, 'Movies (replacement unreachable)');
  ok(natives(movies).length === 35 && stars(movies).length === 0, 'replacement unreachable: the 33 Pokémon films are shown again in Movies (fail open): ' + natives(movies).length);
  await shot('76-04-movies-fail-open');
  await js(`(ApiClient.ajax = window.__ajax, 1)`);
  await js(`(() => { window.__ajax = ApiClient.ajax.bind(ApiClient); ApiClient.ajax = (o) => /FranchiseOrganizer\\/LibraryEntries/.test(o.url) ? Promise.reject({ status: 500 }) : window.__ajax(o); return 1; })()`);
  anime = await list(A, 'Anime (entries unavailable)'); movies = await list(M, 'Movies (entries unavailable)');
  ok(stars(anime).length === 0 && natives(anime).length === 10 && natives(movies).length === 35, `entries unavailable: stock Jellyfin listings everywhere (Anime 10 series incl. the Pokémon originals, Movies 35): ${natives(anime).length}/${natives(movies).length}`);
  await js(`(ApiClient.ajax = window.__ajax, 1)`);

  // ---- C. HideOriginals off / ShowInLibrary off restore originals everywhere
  await setP(POK, { ShowInLibrary: true, HideOriginals: false });
  anime = await list(A, 'Anime'); movies = await list(M, 'Movies');
  ok(natives(movies).length === 35 && natives(anime).filter((n) => n.startsWith('Pokémon')).length === 5 && stars(anime).length === 2, 'HideOriginals off: all originals back in Anime and Movies, cards still only in Anime');
  await setP(POK, { ShowInLibrary: true, HideOriginals: true }); await setP(POK, { ShowInLibrary: false, HideOriginals: true });
  anime = await list(A, 'Anime'); movies = await list(M, 'Movies');
  ok(!stars(anime).includes('*Pokémon') && natives(movies).length === 35 && natives(anime).filter((n) => n.startsWith('Pokémon')).length === 5, 'ShowInLibrary off: no Pokémon card and every original visible (fail open) even with hiding stored on');
  await setP(POK, { ShowInLibrary: true, HideOriginals: true });

  // ---- D. legacy/automatic placement still puts cards in both libraries
  await setP(POK, { ShowInLibrary: true, HideOriginals: true, DisplayLibraryIds: [] }); await setP(DIG, { ShowInLibrary: true, HideOriginals: false, DisplayLibraryIds: [] });
  anime = await list(A, 'Anime'); movies = await list(M, 'Movies');
  ok(stars(anime).length === 2 && stars(movies).length === 2, 'automatic placement (legacy): the cards are in Anime AND Movies (membership decides)');
  ok(!natives(movies).some((n) => /^Pokémon/.test(n)) && natives(movies).length === 2, 'automatic placement with hiding: Pokémon films hidden in Movies by the Movies card');
  await shot('76-05-legacy-automatic-movies');
  await setP(POK, { ShowInLibrary: true, HideOriginals: true, DisplayLibraryIds: [views.Anime] }); await setP(DIG, { ShowInLibrary: true, HideOriginals: false, DisplayLibraryIds: [views.Anime] });

  // ---- E. dashboard selector
  await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
  await waitFor(`document.querySelectorAll('#foFranchises .foFranchiseRow').length >= 2`, 'dashboard');
  await sleep(800);
  const row = await js(`(() => { const r = [...document.querySelectorAll('#foFranchises .foFranchiseRow')].find(x => x.querySelector('h3').textContent === 'Pokémon'); const boxes = [...r.querySelectorAll('.foPlacement input[type=checkbox]')]; return { labels: [...r.querySelectorAll('.foPlacement label')].map(l => l.textContent.trim() + ':' + l.querySelector('input').checked), hint: [...r.querySelectorAll('.foHint')].map(h => h.textContent.slice(0, 80)) }; })()`);
  console.log(JSON.stringify(row));
  ok(row.labels.some((l) => l === 'Anime:true') && row.labels.some((l) => l === 'Movies:false'), 'dashboard: libraries listed with Anime ticked: ' + row.labels);
  ok(row.hint.some((h) => /every library list/.test(h)), 'dashboard explains that hiding applies across libraries');
  await js(`(() => { const r = [...document.querySelectorAll('#foFranchises .foFranchiseRow')].find(x => x.querySelector('h3').textContent === 'Pokémon'); r.scrollIntoView(); return 1; })()`); await sleep(300);
  await shot('76-06-dashboard-selector');
  await js(`(() => { const r = [...document.querySelectorAll('#foFranchises .foFranchiseRow')].find(x => x.querySelector('h3').textContent === 'Pokémon'); [...r.querySelectorAll('.foPlacement label')].find(l => l.textContent.trim() === 'Movies').querySelector('input').click(); return 1; })()`); await sleep(1200);
  ok((await call('GET', `Admin/Franchises/${POK}/Presentation`)).DisplayLibraryIds.length === 2, 'ticking Movies in the dashboard saves a second display library');
  await js(`(() => { const r = [...document.querySelectorAll('#foFranchises .foFranchiseRow')].find(x => x.querySelector('h3').textContent === 'Pokémon'); [...r.querySelectorAll('.foPlacement label')].find(l => l.textContent.trim() === 'Movies').querySelector('input').click(); return 1; })()`); await sleep(1200);
  ok((await call('GET', `Admin/Franchises/${POK}/Presentation`)).DisplayLibraryIds.length === 1, 'unticking returns to one library');
  console.log('JS errors:', JSON.stringify(errors.filter((e) => !/HLS|favicon|manifest|404/.test(e)).slice(0, 4)));
});

// ---- F. restricted users
for (const [user, expect] of [['animeonly', 'A'], ['movieonly', 'M'], ['bothlibs', 'B']]) {
  await session(base, O, async ({ js, waitFor, shot, sleep }) => {
    const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
    const list = async (target) => {
      await js(`(location.hash = '#/home', 1)`); await sleep(500);
      await js(`(location.hash = '#/${target}', 1)`);
      await waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length >= 1`, 'library');
      await sleep(3500);
      return js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none').map(c => (c.dataset.foFranchise ? '*' : '') + c.querySelector('.cardText').textContent.trim())`);
    };
    if (expect === 'A' || expect === 'B') {
      const a = await list(`tv?topParentId=${views.Anime}&collectionType=tvshows`);
      ok(a.includes('*Pokémon') && !a.some((n) => /^Pokémon/.test(n)), `${user}: Anime shows the Pokémon card and hides the originals`); await shot(`76-07-${user}-anime`);
    }
    if (expect === 'M' || expect === 'B') {
      const m = await list(`movies?topParentId=${views.Movies}&collectionType=movies`);
      if (expect === 'M') { ok(!m.some((n) => n.startsWith('*')) && m.length === 35, `${user}: no franchise card and ALL 35 movies (incl. the 33 Pokémon films) remain listed: ${m.length}`); await shot(`76-08-${user}-movies`); }
      else { ok(!m.some((n) => n.startsWith('*')) && m.length === 2, `${user}: Movies has no card and the Pokémon films are hidden (the franchise in Anime replaces them): ${m.length}`); }
    }
  }, { user });
}
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
