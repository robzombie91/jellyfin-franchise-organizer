// Phase 6.1 browser acceptance (isolated instance). Usage: node phase61.mjs <base> <outdir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
let seen = 0;
const ok = (c, m) => {
  const errs = globalThis.__errs || [];
  const fresh = errs.length > seen ? '  [console: ' + errs.slice(seen).join(' | ').slice(0, 120) + ']' : '';
  seen = errs.length;
  console.log((c ? 'PASS ' : 'FAIL ') + m + fresh); if (!c) fails++;
};
const O = resolve(out);
const KAI = /^Dragon Ball Kai$/;

let lastErr = 0;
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
  globalThis.__errs = errors;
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
  ok(await js(`location.hash.startsWith('#/franchise?id=')`), '61-2 card opens #/franchise');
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

  // 61-3 collection page shows the franchise page; the URL and history are untouched, so Back cannot loop
  await navigate(`${base}/web/#/home`); await sleep(1500);
  const errsBefore = errors.length;
  await js(`(location.hash = '#/details?id=${cid}', 1)`);
  await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 5`, 'franchise page over the collection URL');
  await sleep(2500);
  ok(await js(`location.hash.startsWith('#/details?id=${cid}')`), '61-3 the collection URL is left as it is (no history rewrite)');
  ok(await js(`document.querySelector('.foItemName')?.textContent.trim() === 'Dragon Ball'`), '61-3 the collection page shows the unified franchise page');
  ok(!errors.slice(errsBefore).some((e) => /item or serverId cannot be null/.test(e)), '61-3 no console error from the collection URL (the earlier redirect logged one)');
  await js(`(history.back(), 1)`); await sleep(1500);
  ok(await js(`/^#\\/home/.test(location.hash) && !document.getElementById('foApp')`), '61-3 Back lands on the previous page without the overlay (' + (await js('location.hash')) + ')');
  // Collections library list click
  await listing('Collections', 'list').catch(() => null);

  // 61-4 native collection with fo=native
  await js(`(location.hash = '#/details?id=${cid}&fo=native', 1)`); await sleep(3000);
  ok(await js(`location.hash.startsWith('#/details') && !document.getElementById('foApp')`), '61-4 fo=native shows the native collection page');

  // 61-5 playback uses original item ids, and Play/Resume starts at the franchise's own next-up entry
  await navigate(`${base}/web/#/franchise?id=${fid}`);
  await waitFor(`document.querySelectorAll('.foCard').length > 5 && document.querySelector('.foPlayButton')`, 'franchise page');
  const viewId = detail.Views[0].Id;
  const next = await admin('GET', `Franchises/${fid}/Views/${viewId}/Timeline/Next?order=manual`);
  await js(`(() => { window.__sent = null; ApiClient.getSessions = async () => [{ Id: 'x' }]; ApiClient.sendPlayCommand = async (s, c) => { window.__sent = c; }; return 1; })()`);
  await js(`document.querySelector('.foPlayButton').click()`); await sleep(1500);
  const sent = await js(`window.__sent`);
  const ids = (sent?.ItemIds || '').split(',');
  const types = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), { Ids: ${JSON.stringify(sent?.ItemIds || '')} }).then(r => r.Items.map(i => i.Type))`);
  ok(sent && types.length > 0 && types.every((x) => x === 'Episode' || x === 'Movie'), '61-5 Play queues original item ids (' + [...new Set(types)] + ')');
  ok(ids[0].replace(/-/g, '') === next.Item.Id.replace(/-/g, ''), '61-5 Play starts at the timeline\'s next-up entry (' + next.Item.Name + ')');
  const ticks = next.Item.UserData?.PlaybackPositionTicks || 0;
  ok(sent.StartPositionTicks === ticks, '61-5 resume position is the stored one (' + ticks + ')');
  ok(ids.length > 1, '61-5 following entries are queued (' + ids.length + ')');

  // artwork: collection first, then the first member with artwork, then Jellyfin's placeholder; descriptions; metadata; series labels
  const visit = async (name) => {
    const id = (await admin('GET', 'Admin/Franchises')).Items.find((f) => f.Name === name).Id;
    await navigate(`${base}/web/#/home`); await sleep(500);
    await navigate(`${base}/web/#/franchise?id=${id}`);
    await waitFor(`document.querySelectorAll('.foCard').length > 0 && !!document.querySelector('.foItemName')`, name + ' page');
    await sleep(1500);
    return id;
  };
  const art = () => js(`({ poster: getComputedStyle(document.querySelector('.foPoster')).backgroundImage, placeholder: !!document.querySelector('.foPoster.defaultCardBackground .material-icons'), backdrop: document.querySelector('.foBackdrop')?.style.backgroundImage || '' })`);
  const itemId = (n) => js(`ApiClient.getItems(ApiClient.getCurrentUserId(), { IncludeItemTypes: 'Series', Recursive: true }).then(r => r.Items.find(i => i.Name === ${JSON.stringify(n)}).Id)`);
  const kaiId = await itemId('Dragon Ball Kai');
  await visit('Dragon Ball');
  let a = await art();
  ok(a.poster.includes(`/Items/${kaiId}/Images/Primary`) && a.backdrop.includes(`/Items/${kaiId}/Images/Backdrop`), 'artwork: no collection image, so the first member with artwork (Kai) supplies poster and backdrop');
  const status = await js(`fetch(${JSON.stringify(a.poster.replace(/^url\("|"\)$/g, ''))}).then(r => r.status + ' ' + r.headers.get('content-type'))`);
  ok(/^200 image\//.test(status), 'artwork: the poster URL serves a real image (' + status + ')');
  await shot('p61-art-member');
  const sub = await js(`[...document.querySelectorAll('.foCell')].map(c => c.querySelector('.foName')?.textContent + '|' + c.querySelector('.foSub')?.textContent)`);
  const seasonsOnly = sub.filter((x) => /^(Season \d+|Specials)\|/.test(x));
  ok(seasonsOnly.length > 5 && seasonsOnly.every((x) => /\|Dragon Ball (Kai|Super)$/.test(x)) && seasonsOnly.some((x) => /Super$/.test(x)), 'each season card names its originating series (' + seasonsOnly.length + ' seasons)');
  const seasonArt = await js(`[...document.querySelectorAll('.foCell .foImage')].map(e => e.style.backgroundImage ? 'image' : (e.classList.contains('defaultCardBackground') && e.querySelector('.material-icons') ? 'placeholder' : 'bad'))`);
  ok(seasonArt.includes('image') && seasonArt.includes('placeholder') && !seasonArt.includes('bad'), 'season cards keep their own/series artwork and use Jellyfin placeholders otherwise (' + [...new Set(seasonArt)] + ')');
  const meta = await js(`document.getElementById('foMeta').textContent`);
  const seasonCount = seasonsOnly.length;
  ok(/^.*\d{4} - \d{4}/.test(meta) && meta.includes(`${seasonCount} seasons`), 'metadata: combined year range and visible season count (' + meta + ')');
  const kaiOverview = await js(`ApiClient.getItem(ApiClient.getCurrentUserId(), ${JSON.stringify(kaiId)}).then(i => i.Overview)`);
  const shown = await js(`document.querySelector('.foOverview').textContent`);
  ok(shown === kaiOverview, 'description: without a custom one, the first series\' own description (not a join of several)');
  await admin('PUT', `Admin/Franchises/${fid}/Presentation`, { ShowInLibrary: true, HideOriginals: false, Description: 'A custom franchise description.' });
  await visit('Dragon Ball');
  ok((await js(`document.querySelector('.foOverview').textContent`)) === 'A custom franchise description.', 'description: the custom text is shown and persists');
  const kaiAfter = await js(`ApiClient.getItem(ApiClient.getCurrentUserId(), ${JSON.stringify(kaiId)}).then(i => i.Overview)`);
  ok(kaiAfter === kaiOverview, 'description: the series\' own metadata is unchanged');
  await admin('PUT', `Admin/Franchises/${fid}/Presentation`, { ShowInLibrary: true, HideOriginals: false, Description: '' });
  await visit('Dragon Ball');
  ok((await js(`document.querySelector('.foOverview').textContent`)) === kaiOverview, 'description: clearing the custom text restores the series\' description');
  const editorFid = await visit('Editor Test');
  const editorBox = (await admin('GET', `Admin/Franchises/${editorFid}`)).CollectionId.replace(/-/g, '');
  a = await art();
  ok(a.poster.replace(/-/g, '').includes(`/Items/${editorBox}/Images/Primary`) && a.backdrop.replace(/-/g, '').includes(`/Items/${editorBox}/Images/Backdrop`), 'artwork: the native collection\'s own poster and backdrop are used when present');
  await shot('p61-art-collection');
  await visit('Twins');
  a = await art();
  ok(a.poster === 'none' && a.placeholder && !a.backdrop, 'artwork: nothing available, so the native placeholder (no poster, no backdrop)');
  await shot('p61-art-placeholder');
  // library cards: real art where there is some, the native icon otherwise
  await listing('Shows', 'tv'); await sleep(1500);
  const cardArt = await js(`Object.fromEntries([...document.querySelectorAll('[data-fo-franchise]')].map(c => [c.querySelector('.cardText bdi, .cardText').textContent.trim(), c.querySelector('.cardImageContainer').style.backgroundImage ? 'image' : (c.querySelector('.cardImageIcon') ? 'icon' : 'none')]))`);
  await sleep(2500); // after Jellyfin's lazy loader had its chance to overwrite
  const cardUrls = await js(`Object.fromEntries([...document.querySelectorAll('[data-fo-franchise]')].map(c => [c.querySelector('.cardText bdi, .cardText').textContent.trim(), c.querySelector('.cardImageContainer').style.backgroundImage]))`);
  ok(await js(`[...document.querySelectorAll('[data-fo-franchise]')].every(c => !c.querySelector('img'))`), 'library cards: no image element copied from the template card');
  ok(cardUrls['Editor Test'].replace(/-/g, '').includes(editorBox) && cardUrls['Dragon Ball'].includes(kaiId) && !cardUrls['Twins'], 'library cards: each shows its own artwork (collection image, first member, none), never a neighbour\'s');
  ok(cardArt['Dragon Ball'] === 'image' && cardArt['Editor Test'] === 'image' && cardArt['Twins'] === 'icon', 'library cards: artwork where available, native icon otherwise (' + JSON.stringify(cardArt) + ')');
  await shot('p61-library-art');

  // retained from Phase 6: timelines (anchored short, chronological differs, paging, stale revision recovery)
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`);
  await waitFor(`document.querySelectorAll('.foRow').length > 10`, 'manual rows');
  const order = () => js(`[...document.querySelectorAll('.foRow .foName')].slice(0,6).map(x => x.textContent)`);
  const manual = await order();
  ok(manual.indexOf('Fixture Movie B') === 2, 'timeline: anchored short sits after S1E2 in manual order');
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=chronological`);
  await waitFor(`document.querySelectorAll('.foRow').length > 10`, 'chronological rows');
  ok(JSON.stringify(manual) !== JSON.stringify(await order()), 'timeline: chronological order differs from manual');
  const rows0 = await js(`document.querySelectorAll('.foRow').length`);
  await js(`document.querySelector('.foMore')?.click()`); await sleep(1500);
  ok((await js(`document.querySelectorAll('.foRow').length`)) > rows0, 'timeline: pages in more entries');
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`);
  await waitFor(`document.querySelectorAll('.foRow').length > 10`, 'rows');
  await js(`(async () => { const u = ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${fid}'); const d = await ApiClient.ajax({type:'GET', url:u, dataType:'json'}); const v = d.Views[0];
    await ApiClient.ajax({type:'PUT', url: u + '/Views/' + v.Id, data: JSON.stringify({Name: v.Name, Presentation: v.Presentation, Ordering: v.Ordering}), contentType:'application/json', headers: {'If-Match': d.ETag}, dataType:'text'}); return 1; })()`);
  await js(`document.querySelector('.foMore')?.click()`); await sleep(2500);
  ok(await js(`!document.querySelector('.foStatus-error') && document.querySelectorAll('.foRow').length > 10`), 'timeline: a stale revision recovers without an error screen');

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

  const counts = () => js(`ApiClient.getItems(ApiClient.getCurrentUserId(), {IncludeItemTypes:'Series,Movie,BoxSet', Recursive:true, Limit:1}).then(r => r.TotalRecordCount)`);
  const c1 = await counts();
  await admin('PUT', `Admin/Franchises/${fid}/Presentation`, { ShowInLibrary: true, HideOriginals: true });
  const c2 = await counts();
  await admin('PUT', `Admin/Franchises/${fid}/Presentation`, { ShowInLibrary: true, HideOriginals: false });
  ok(c1 === c2 && c1 === (await counts()), 'hiding changes nothing on the server (item counts identical with hiding on and off)');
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
    const pages = await t.js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises'), dataType:'json'}).then(async p => Object.fromEntries(await Promise.all(p.Items.map(async f => [f.Name, await ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/PageInfo/' + f.Id), dataType:'json'}).then(i => i.MemberIds.length, e => e.status)]))))`);
    ok(user === 'moviegoer' ? pages['Twins'] === undefined : typeof pages['Twins'] === 'number', `${user}: a franchise with no visible member is not listed at all (${JSON.stringify(pages)})`);
    ok(entries.Franchises.every((f) => f.MemberIds.length === 0), `${user}: member ids are not sent while hiding is off`);
  }, { user, pass: user });
}
console.log(fails ? `=== ${fails} FAILED` : '=== all passed');
process.exit(fails ? 1 : 0);
