// BUG-003 regression (isolated instance, after run_phase6.sh + fixtures_bugs.py). Production reports that going
//   (A) unified franchise -> Watchlist -> Anime library   and   (B) Anime library -> Watchlist -> Anime library
// drops the franchise card and shows the three original series until a refresh. The Watchlist there is a tab of the library page
// added by KefinTweaks (a "pageTab" parameter written with history.replaceState, history methods wrapped, tab contents hidden);
// JS Injector is never installed here (project rule), so three stand-ins reproduce what the plugin does:
//   tab   = a real tab of Jellyfin's library page (the Suggestions tab), clicked and clicked back
//   param = KefinTweaks' way: history bridge + replaceState(...&pageTab=watchlist), the grid hidden behind its own panel
//   path  = the Watchlist on another route (#/home?pageTab=watchlist), entered and left by Jellyfin's router (pushState)
//   hash  = the same route entered by a hash write (hashchange fires), left by the router
// Usage: node bug003.mjs <base> <outdir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const soft = (p) => p.catch((e) => console.log('NOTE ' + e.message));
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };

await session(base, resolve(out), async ({ js, waitFor, sleep, errors }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const admin = (method, path, body) => js(`ApiClient.ajax({type:'${method}', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), ${body ? `data: JSON.stringify(${JSON.stringify(body)}), contentType:'application/json',` : ''} dataType:'text'}).then(t => t ? JSON.parse(t) : null)`);
  const list = (await admin('GET', 'Admin/Franchises')).Items;
  const dragon = list.find((f) => f.Name === 'Dragon Ball');
  for (const f of list) { await admin('PUT', `Admin/Franchises/${f.Id}/Presentation`, { ShowInLibrary: true, HideOriginals: f.Id === dragon.Id }); }
  const LIB = `tv?topParentId=${views.Shows}&collectionType=tvshows`;
  const state = () => js(`(() => { const cs = [...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')]; const vis = cs.filter(c => c.offsetParent !== null || c.style.display === 'none' ? c.style.display !== 'none' : true);
    return { franchise: cs.filter(c => c.dataset.foFranchise).map(c => c.querySelector('.cardText').textContent.trim()), shown: cs.filter(c => !c.dataset.foFranchise && c.style.display !== 'none').map(c => c.querySelector('.cardText').textContent.trim()) }; })()`);
  const good = async (label) => {
    await sleep(2500); // the plugin's observer debounce plus Jellyfin's own rendering
    const s = await state().catch(() => ({ franchise: [], shown: [] }));
    const kai = s.shown.filter((n) => /^Dragon Ball (Kai|Super)$/.test(n));
    ok(s.franchise.length === list.length && new Set(s.franchise).size === list.length, `${label}: one card per franchise (${s.franchise})`);
    ok(kai.length === 0, `${label}: the hidden originals stay hidden (visible originals: ${kai})`);
    ok(s.shown.indexOf('Dr. Stone') >= 0 && (await js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].map(c => c.dataset.foFranchise ? '*' : c.querySelector('.cardText').textContent.trim())`)).join().includes('Dr. Stone,*,'), `${label}: Dragon Ball still sits after Dr. Stone`);
  };
  const library = async () => {
    await js(`(location.hash = '#/${LIB}', 1)`);
    await waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length > 20`, 'library');
    await sleep(2500);
  };
  const KEFIN = `(() => { if (window.__kt) { return 1; } window.__kt = 1; for (const m of ['pushState', 'replaceState']) { const o = history[m]; history[m] = function (...a) { const r = o.apply(this, a); window.dispatchEvent(new Event('kt-view')); return r; }; } return 1; })()`;
  const watchlist = {
    // returns once the Watchlist is what the user sees
    tab: async () => { await js(`(() => { [...document.querySelectorAll('li.MuiMenuItem-root')].find(e => e.textContent.trim() === 'Suggestions').click(); return 1; })()`); await sleep(1500); },
    param: async () => {
      if (!(await js(`!!document.querySelector('.page:not(.hide) .itemsContainer.vertical-wrap')`))) { // coming from the franchise page: the Watchlist tab is entered by navigation
        await js(`(Dashboard.navigate('${LIB}&pageTab=watchlist'), true)`);
        await soft(waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length > 20`, 'library page behind the Watchlist')); await sleep(1500);
      }
      await js(KEFIN); await js(`(() => { const g = document.querySelector('.page:not(.hide) .itemsContainer.vertical-wrap'); const panel = document.createElement('div'); panel.id = 'ktWatchlist'; panel.textContent = 'Watchlist'; g.parentElement.append(panel); g.style.display = 'none'; history.replaceState(null, '', '#/${LIB}&pageTab=watchlist'); return 1; })()`); await sleep(1500); },
    path: async () => { await js(`(Dashboard.navigate('home?pageTab=watchlist'), true)`); await sleep(2500); },
    hash: async () => { await js(`(location.hash = '#/home?pageTab=watchlist', 1)`); await sleep(2500); },
  };
  const back = {
    // leaving the Watchlist for the Anime library, as the user does with Jellyfin's own navigation (router pushState)
    tab: async () => { await js(`(() => { [...document.querySelectorAll('li.MuiMenuItem-root')].find(e => e.textContent.trim() === 'Shows').click(); return 1; })()`); },
    param: async () => { await js(`(Dashboard.navigate('${LIB}'), true)`); },
    path: async () => { await js(`(Dashboard.navigate('${LIB}'), true)`); },
    hash: async () => { await js(`(Dashboard.navigate('${LIB}'), true)`); },
  };
  for (const kind of ['tab', 'param', 'path', 'hash']) {
    for (const from of ['library', 'franchise']) {
      const label = `${from} -> Watchlist(${kind}) -> library`;
      await js(`(location.hash = '#/home', 1)`); await sleep(600);
      await library();
      if (from === 'franchise') {
        await js(`document.querySelector('.page:not(.hide) [data-fo-franchise] a.foCardLink').click()`);
        await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 3`, 'franchise page');
        if (kind === 'tab') { // the library page's own tabs are under the overlay: Jellyfin's header tabs stay reachable
          await js(`(Dashboard.navigate('${LIB}'), true)`); await soft(waitFor(`!document.getElementById('foApp')`, 'left')); await sleep(2500);
        }
      }
      await watchlist[kind]();
      if (from === 'franchise' && kind !== 'tab') { ok(!(await js(`!!document.getElementById('foApp')`)), `${label}: the franchise page is gone while the Watchlist shows`); }
      await back[kind]();
      await soft(waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length > 20`, 'library again'));
      await js(`(() => { document.getElementById('ktWatchlist')?.remove(); const g = document.querySelector('.page:not(.hide) .itemsContainer.vertical-wrap'); if (g) { g.style.display = ''; } return 1; })()`);
      await good(label);
      ok(!errors.some((e) => /FranchiseOrganizer/.test(e)), `${label}: no plugin console error`);
    }
  }
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
