// Browser checks for the 0.3.1.0 -> 0.3.1.1 rehearsal (headless Firefox, disposable instance, production-like "Anime" library).
// The franchise has "Hide originals" on and a custom description (set while 0.3.1.0 ran). Usage: node rehearse_0311.mjs <base> <outdir> <old|new>
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
const here = dirname(fileURLToPath(import.meta.url));
const { session } = await import(resolve(here, '../../research/phase0/bidi.mjs'));
const [base, out, mode] = process.argv.slice(2);
const DESCRIPTION = 'Pre-upgrade description (kept)';
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + `browser(${mode}) ` + m); if (!c) { fails++; } };

await session(base, resolve(out), async ({ js, waitFor, sleep, navigate, errors }) => {
  const library = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => r.Items.find(x => x.Name === 'Anime').Id)`);
  const LIB = `tv?topParentId=${library}&collectionType=tvshows`;
  const grid = `.page:not(.hide) .itemsContainer.vertical-wrap .card`;
  const names = () => js(`[...document.querySelectorAll('${grid}')].filter(c => c.style.display !== 'none').map(c => (c.dataset.foFranchise ? '*' : '') + (c.querySelector('.cardText bdi, .cardText')?.textContent || '').trim())`);
  const listing = async () => {
    await navigate(`${base}/web/#/home`); await sleep(1000);
    await js(`(location.hash = '#/${LIB}', 1)`);
    await waitFor(`document.querySelectorAll('${grid}').length > 0`, 'Anime listing'); await sleep(2500);
  };
  const cardsOk = async (label) => {
    const n = await names();
    ok(n.filter((x) => x.startsWith('*')).length === 1 && n.some((x) => /^\*Dragon Ball/.test(x)), `${label}: exactly one franchise card (${n.filter((x) => x.startsWith('*'))})`);
    ok(!n.some((x) => /^Dragon Ball (Z )?Kai$|^Dragon Ball Super$|^Dragonball Super$/.test(x)) && n.length >= 1, `${label}: the original series stay hidden (visible: ${n.filter((x) => !x.startsWith('*'))})`);
  };

  await listing();
  await cardsOk('Anime library');
  await js(`document.querySelector('${grid.replace(' .card', '')} [data-fo-franchise] a.foCardLink, .page:not(.hide) [data-fo-franchise] a.foCardLink').click()`);
  await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 3`, 'franchise page');
  await sleep(1500);
  ok((await js(`document.querySelector('.foOverview')?.textContent`)) === DESCRIPTION, 'the custom description is shown');
  if (mode === 'new') {
    for (const to of ['home', 'search', 'dashboard']) { // BUG-002: Jellyfin's router (pushState) leaves the franchise page
      await js(`(Dashboard.navigate('${to}'), true)`);
      await waitFor(`!document.getElementById('foApp')`, 'franchise page gone for ' + to);
      ok(await js(`location.hash.startsWith('#/${to}') && !document.body.classList.contains('foShown')`), `navigating to ${to} removes the franchise page`);
      await js(`(history.back(), 1)`); await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 3`, 'Back reopens');
    }
    // BUG-003, both production paths. The Watchlist (KefinTweaks) is entered by a hash write and left through Jellyfin's router.
    await js(`(Dashboard.navigate('home'), true)`); await waitFor(`!document.getElementById('foApp')`, 'left');
    await js(`(location.hash = '#/home?pageTab=watchlist', 1)`); await sleep(1500);
    await js(`(Dashboard.navigate('${LIB}'), true)`);
    await waitFor(`document.querySelectorAll('${grid}').length > 0`, 'Anime library after the Watchlist'); await sleep(2500);
    await cardsOk('franchise -> Watchlist -> Anime library');
    await js(`(location.hash = '#/home?pageTab=watchlist', 1)`); await sleep(1500);
    await js(`(Dashboard.navigate('${LIB}'), true)`);
    await waitFor(`document.querySelectorAll('${grid}').length > 0`, 'Anime library after the Watchlist'); await sleep(2500);
    await cardsOk('Anime library -> Watchlist -> Anime library');
  }
  ok(!errors.some((e) => /FranchiseOrganizer/.test(e)), 'no plugin console error');
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
