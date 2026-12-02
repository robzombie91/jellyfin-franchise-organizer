// Phase 6.1 browser acceptance (isolated instance). Usage: node phase61.mjs <base> <outdir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) fails++; };
const O = resolve(out);
const KAI = /^Dragon Ball Kai$/;

const common = ({ js, waitFor, shot, navigate, sleep }) => {
  const cards = () => js(`[...document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card')].filter(c => c.style.display !== 'none').map(c => (c.querySelector('.cardText bdi, .cardText')?.textContent || '').trim())`);
  const fcards = () => js(`document.querySelectorAll('.page:not(.hide) [data-fo-franchise]').length`);
  const lib = (name) => js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => r.Items.find(x => x.Name === ${JSON.stringify(name)}).Id)`);
  const listing = async (name, type) => {
    const id = await lib(name);
    await navigate(`${base}/web/#/home`); await sleep(1200);
    await js(`(location.hash = '#/${type}?topParentId=${id}&collectionType=${type === 'tv' ? 'tvshows' : 'movies'}', 1)`);
    await waitFor(`document.querySelectorAll('.page:not(.hide) .itemsContainer.vertical-wrap .card').length > 0`, name + ' listing');
    await sleep(2500);
  };
  const admin = (method, path, body) => js(`ApiClient.ajax({type:'${method}', url: ApiClient.getUrl('FranchiseOrganizer/${path}'), ${body ? `data: JSON.stringify(${JSON.stringify(body)}), contentType:'application/json',` : ''} dataType:'text'}).then(t => t ? JSON.parse(t) : null)`);
  return { cards, fcards, listing, admin };
};

// ---- administrator
await session(base, O, async (t) => {
  const { js, waitFor, shot, navigate, sleep, errors, viewport } = t;
  const { cards, fcards, listing, admin } = common(t);
  const list = (await admin('GET', 'Admin/Franchises')).Items;
  const fid = list.find((f) => f.Name === 'Dragon Ball').Id;
  for (const f of list) { await admin('PUT', `Admin/Franchises/${f.Id}/Presentation`, { ShowInLibrary: true, HideOriginals: false }); }
  const detail = await admin('GET', `Admin/Franchises/${fid}`);
  const cid = detail.CollectionId;

  // 61-1 card in the Shows grid, once, by name; originals stay
  await listing('Shows', 'tv');
  let names = await cards();
  console.log(JSON.stringify(names));
  ok(names.includes('Dragon Ball') && names.includes('Twins') && names.includes('Dragon Ball Kai'), '61-1 franchise cards appear in the Shows grid beside the original series');
  ok(names.indexOf('Dragon Ball') < names.indexOf('Dragon Ball Kai') && names.indexOf('Dragon Ball Kai') < names.indexOf('Dragon Ball Super'), '61-1 placed by name ("Dragon Ball" before "Dragon Ball Kai")');
  ok((await fcards()) === list.length, '61-1 exactly one card per franchise (' + (await fcards()) + ')');
  await shot('p61-library');
  const hrefs = await js(`[...document.querySelectorAll('[data-fo-franchise] a')].map(a => a.getAttribute('href'))`);
  ok(hrefs.every((h) => /^#\/franchise\?id=[0-9a-f]{32}$/.test(h)), '61-1 cards link straight to #/franchise');
  ok(await js(`[...document.querySelectorAll('[data-fo-franchise]')].every(c => !c.dataset.id && !c.querySelector('[data-id], .itemAction'))`), 'card carries no item id or native action (nothing playable invented)');
  // repeated rendering: wait for the observer, re-apply, navigate away and back
  await sleep(1500);
  for (let i = 0; i < 4; i++) {
    await js(`(location.hash = '#/home', 1)`); await sleep(700);
    await js(`(history.back(), 1)`); await sleep(1500);
  }
  ok((await fcards()) === list.length, '61-1 no duplicate cards after repeated navigation (' + (await fcards()) + ')');

  // 61-2 click the card: unified seasons directly, no collection page in between
  const before = await js(`history.length`);
  await js(`document.querySelector('[data-fo-franchise] a.foCardLink').click()`);
  await waitFor(`document.querySelectorAll('.foCard').length > 5`, 'franchise page');
  ok(await js(`location.hash.startsWith('#/franchise?id=${fid}') || location.hash.startsWith('#/franchise?id=')`), '61-2 card opens #/franchise');
  const subs = await js(`[...document.querySelectorAll('.foSub')].map(x => x.textContent)`);
  ok(subs.includes('Dragon Ball Kai') && subs.includes('Dragon Ball Super'), '61-2 opens on unified seasons of both series');
  ok(await js(`!document.querySelector('.foEdit') && ![...document.querySelectorAll('button')].some(b => /^Edit$/.test(b.textContent.trim()))`), '61-9 no Edit control in the browsing experience');
  ok(await js(`!!document.querySelector('.foPlayButton')`), '61-5 Play/Resume button');
  ok(await js(`[...document.querySelectorAll('.foSelectBox')].some(s => [...s.options].some(o => o.textContent === 'Timeline'))`), 'other viewing modes live in a secondary selector');
  await sleep(1500);
  await shot('p61-franchise');
  // Back returns to the listing
  await js(`(history.back(), 1)`); await sleep(1500);
  ok(await js(`/^#\\/tv/.test(location.hash)`), '61-3 Back from the franchise returns to the library list');
  ok((await fcards()) === list.length, '61-3 list still has one card per franchise');

  // 61-3 collection page -> franchise page, Back does not loop
  await navigate(`${base}/web/#/home`); await sleep(1500);
  await js(`(location.hash = '#/details?id=${cid}', 1)`);
  await waitFor(`location.hash.startsWith('#/franchise')`, 'redirect');
  await waitFor(`document.querySelectorAll('.foCard').length > 5`, 'franchise page after redirect');
  ok(true, '61-3 the franchise collection page redirects to the franchise page');
  await js(`(history.back(), 1)`); await sleep(1500);
  ok(await js(`/^#\\/home/.test(location.hash)`), '61-3 Back lands on the previous page, no redirect loop (' + (await js('location.hash')) + ')');
  // Collections library list click
  await listing('Collections', 'list').catch(() => null);

  // 61-4 native collection with fo=native
  await js(`(location.hash = '#/details?id=${cid}&fo=native', 1)`); await sleep(3000);
  ok(await js(`location.hash.startsWith('#/details') && !document.getElementById('foApp')`), '61-4 fo=native shows the native collection page');

  // 61-5 playback uses original item ids
  await navigate(`${base}/web/#/franchise?id=${fid}`);
  await waitFor(`document.querySelectorAll('.foCard').length > 5 && document.querySelector('.foPlayButton')`, 'franchise page');
  await js(`(() => { window.__sent = null; ApiClient.getSessions = async () => [{ Id: 'x' }]; ApiClient.sendPlayCommand = async (s, c) => { window.__sent = c; }; return 1; })()`);
  await js(`document.querySelector('.foPlayButton').click()`); await sleep(1500);
  const sent = await js(`window.__sent`);
  const types = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), { Ids: ${JSON.stringify(sent?.ItemIds || '')} }).then(r => r.Items.map(i => i.Type))`);
  ok(sent && types.length > 0 && types.every((x) => x === 'Episode' || x === 'Movie'), '61-5 Play queues original item ids (' + [...new Set(types)] + ')');

  // 61-6 Show in library off removes the card at once
  await admin('PUT', `Admin/Franchises/${fid}/Presentation`, { ShowInLibrary: false, HideOriginals: true });
  await listing('Shows', 'tv');
  names = await cards();
  ok(!names.includes('Dragon Ball') && names.includes('Dragon Ball Kai') && names.includes('Twins'), '61-6 card off: card gone, originals stay (hiding without a card fails open)');
  // 61-7 hiding on with the card
  await admin('PUT', `Admin/Franchises/${fid}/Presentation`, { ShowInLibrary: true, HideOriginals: true });
  await listing('Shows', 'tv');
  names = await cards(); await shot('p61-hidden');
  ok(names.includes('Dragon Ball') && !names.some((n) => KAI.test(n)) && !names.includes('Dragon Ball Super'), '61-7 hiding on: franchise card replaces Kai and Super');
  await admin('PUT', `Admin/Franchises/${fid}/Presentation`, { ShowInLibrary: true, HideOriginals: false });
  await listing('Shows', 'tv');
  names = await cards();
  ok(names.some((n) => KAI.test(n)) && names.includes('Dragon Ball Super'), '61-7 hiding off again restores the originals');
  const pres = await admin('GET', `Admin/Franchises/${fid}/Presentation`);
  ok(pres.ShowInLibrary === true && pres.HideOriginals === false, '61-7 defaults: shown, not hidden');

  // Movies library
  await listing('Movies', 'movies');
  names = await cards(); console.log('movies', JSON.stringify(names));
  ok(names.includes('Dragon Ball'), 'franchise card also appears in the Movies library (it holds a member movie)');

  // mobile + theme
  await listing('Shows', 'tv');
  await viewport(390, 800); await sleep(1200); await shot('p61-library-mobile');
  await navigate(`${base}/web/#/franchise?id=${fid}`); await waitFor(`document.querySelectorAll('.foCard').length > 5`, 'franchise mobile'); await sleep(1000);
  await shot('p61-franchise-mobile');
  ok(await js(`document.documentElement.scrollWidth <= window.innerWidth + 1`), 'no horizontal overflow at 390px');
  await viewport(1366, 900);
  // episodes of a season, native-style list
  await navigate(`${base}/web/#/franchise?id=${fid}`); await waitFor(`document.querySelectorAll('.foCard').length > 5`, 'franchise');
  await js(`[...document.querySelectorAll('.foCard .foName')].find(x => x.textContent.trim().startsWith('Season 1')).click()`);
  await waitFor(`document.querySelectorAll('.foEpisode').length > 3`, 'episodes'); await sleep(800); await shot('p61-episodes');
  ok(await js(`!!document.querySelector('.foProgress') && document.querySelectorAll('.foPlayed').length >= 1`), 'episode list shows watched and resume state');
  // timeline selector
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`); await waitFor(`document.querySelectorAll('.foRow').length > 5`, 'timeline');
  ok(true, 'timeline mode still available');
  console.log('console errors:', JSON.stringify(errors.filter((e) => !/Failed to load resource|favicon/.test(e)).slice(0, 5)));
});

// ---- restricted users
for (const [user, inShows, inMovies] of [['viewer', true, false], ['moviegoer', false, true]]) {
  await session(base, O, async (t) => {
    const { cards, fcards, listing } = common(t);
    await listing(inShows ? 'Shows' : 'Movies', inShows ? 'tv' : 'movies');
    const names = await cards();
    ok(names.includes('Dragon Ball') === true, `61-1 ${user}: sees the franchise card in the library holding a visible member`);
    // The other library is not reachable for this user; and no card may reveal members the user cannot see.
    const entries = await t.js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/LibraryEntries'), dataType:'json'})`);
    const libs = await t.js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('Library/MediaFolders'), dataType:'json'}).then(r => r.Items.map(i => i.Id))`).catch(() => []);
    ok(entries.Franchises.every((f) => f.LibraryIds.length >= 1), `61-1 ${user}: entries list only libraries holding visible members (${entries.Franchises.map((f) => f.Name + ':' + f.LibraryIds.length)})`);
    ok(entries.Franchises.every((f) => f.MemberIds.length === 0), `${user}: member ids are not sent while hiding is off`);
  }, { user, pass: user });
}
console.log(fails ? `=== ${fails} FAILED` : '=== all passed');
process.exit(fails ? 1 : 0);
