// Browser checks for the 0.3.1.1 -> 0.3.2.0 rehearsal (headless Firefox, disposable instance). Usage: node rehearse_0312.mjs <base> <outdir> <legacy|explicit|failopen>
//  legacy:   settings made under 0.3.1.1 (first franchise: hiding + description; second: defaults) behave exactly as before, automatic placement.
//  explicit: first franchise placed in Movies: card in Movies, none in Anime, its originals hidden in Anime; the second still automatic.
//  failopen: settings.json unreadable: cards in the libraries of their members, nothing hidden, no plugin console error.
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
const here = dirname(fileURLToPath(import.meta.url));
const { session } = await import(resolve(here, '../../research/phase0/bidi.mjs'));
const [base, out, mode] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + `browser(${mode}) ` + m); if (!c) { fails++; } };

await session(base, resolve(out), async ({ js, waitFor, sleep, errors }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const A = `tv?topParentId=${views.Anime}&collectionType=tvshows`, M = `movies?topParentId=${views.Movies}&collectionType=movies`;
  const call = (path) => js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), dataType:'json'})`);
  const fr = (await call('Admin/Franchises')).Items;
  const first = fr.find((f) => f.Name === 'Dragon Ball — Unified'), second = fr.find((f) => f.Name === 'Second Franchise');
  const memberNames = async (f) => { const d = await call(`Admin/Franchises/${f.Id}`); return Promise.all(d.Sources.map((s) => js(`ApiClient.getItem(ApiClient.getCurrentUserId(), '${s.ItemId}').then(i => i.Name)`))); };
  const list = async (target, label) => {
    await js(`(location.hash = '#/home', 1)`); await sleep(500);
    await js(`(location.hash = '#/${target}', 1)`);
    await waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length >= 1`, label);
    await sleep(3500);
    return js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none').map(c => (c.dataset.foFranchise ? '*' : '') + c.querySelector('.cardText').textContent.trim())`);
  };
  const stars = (l) => l.filter((x) => x.startsWith('*')).sort();
  const natives = (l) => l.filter((x) => !x.startsWith('*'));
  const m1 = await memberNames(first), m2 = await memberNames(second);
  const none = (l, names) => !natives(l).some((n) => names.includes(n));
  const all = (l, names) => names.every((n) => natives(l).includes(n));

  const anime = await list(A, 'Anime'); console.log('Anime:', JSON.stringify(anime));
  const movies = await list(M, 'Movies'); console.log('Movies:', JSON.stringify(movies));
  if (mode === 'legacy') {
    ok(JSON.stringify(stars(anime)) === JSON.stringify(['*Dragon Ball — Unified', '*Second Franchise'].sort()), 'Anime: one card per franchise (automatic placement, as before the upgrade)');
    ok(none(anime, m1), 'Anime: the first franchise\'s originals stay hidden (legacy setting kept)');
    ok(all(anime, m2), 'Anime: the second franchise\'s originals are shown (its default setting kept)');
    ok(stars(movies).length === 0, 'Movies: no franchise card (no member lives there)');
    await js(`(location.hash = '#/${A}', 1)`); await sleep(1000);
    await js(`[...document.querySelectorAll('.page:not(.hide) [data-fo-franchise]')].find(c => /Dragon Ball/.test(c.textContent)).querySelector('a.foCardLink').click()`);
    await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 3`, 'franchise page');
    ok((await js(`document.querySelector('.foOverview')?.textContent`)) === 'Pre-upgrade description (kept)', 'the franchise page shows the legacy description');
  } else if (mode === 'explicit') {
    ok(JSON.stringify(stars(movies)) === JSON.stringify(['*Dragon Ball — Unified']), 'Movies: the first franchise\'s card (explicit placement)');
    ok(JSON.stringify(stars(anime)) === JSON.stringify(['*Second Franchise']), 'Anime: no card for the first franchise any more; the second (automatic) keeps its card');
    ok(none(anime, m1), 'Anime: the first franchise\'s originals are STILL hidden although its card is in Movies (cross-library hiding)');
    ok(all(anime, m2), 'Anime: the second franchise\'s originals are shown');
    await js(`[...document.querySelectorAll('.page:not(.hide) [data-fo-franchise]')].find(c => /Dragon Ball/.test(c.textContent)).querySelector('a.foCardLink').click()`);
    await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 3`, 'franchise page from the Movies card');
    ok(true, 'the franchise page opens from the Movies card and lists its entries');
  } else {
    ok(JSON.stringify(stars(anime)) === JSON.stringify(['*Dragon Ball — Unified', '*Second Franchise'].sort()), 'Anime: cards for both (automatic fallback)');
    ok(all(anime, m1) && all(anime, m2), 'Anime: nothing hidden (fail open)');
  }
  ok(!errors.some((e) => /FranchiseOrganizer/.test(e)), 'no plugin console error');
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
