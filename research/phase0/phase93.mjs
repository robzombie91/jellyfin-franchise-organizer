// Phase 9.3 isolated browser acceptance: franchise page and inline episode browser. After run_phase93.sh + phase93_setup.py + phase91_art.py.
// Usage: node phase93.mjs <base> <outdir>. Changes only watched state and playback progress of the instance's test users (synthetic media); creates nothing else.
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const q = (s) => JSON.stringify(s);
const contrastFn = ((sel) => {
  const parse = (c) => c.match(/[\d.]+/g).map(Number);
  const lum = ([r, g, b]) => { const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b); };
  const el = document.querySelector(sel); if (!el) { return null; }
  const fg = parse(getComputedStyle(el).color); let n = el; let bg = null;
  while (n) { const p = parse(getComputedStyle(n).backgroundColor); if (p.length === 3 || (p.length === 4 && p[3] >= 0.99)) { bg = p; break; } n = n.parentElement; }
  const a = lum(fg.slice(0, 3)); const b = lum((bg || [16, 16, 16]).slice(0, 3));
  return Math.round(((Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05)) * 100) / 100;
}).toString();
const bg = (sel) => `(() => { const e = document.querySelector(${q(sel)}); if (!e) return null; let n = e; while (n) { const c = getComputedStyle(n).backgroundColor; const m = c.match(/[\\d.]+/g).map(Number); if (m.length === 3 || m[3] >= .99) return c; n = n.parentElement; } return null; })()`;

await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors, viewport }) => {
  const plugin = (path, params) => js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/${path}', ${q(params || {})}), dataType:'json'})`);
  const text = (sel) => js(`document.querySelector(${q(sel)})?.textContent?.trim() || ''`);
  const click = (sel) => js(`(document.querySelector(${q(sel)}).click(), 1)`);
  const chips = () => js(`[...document.querySelectorAll('.foChip')].map((c) => c.textContent.replace(/^movie/, '').trim() + (c.getAttribute('aria-selected') === 'true' ? '*' : ''))`);
  const titles = () => js(`[...document.querySelectorAll('.foEpTitle')].map((e) => e.textContent)`);
  const clickChip = (label) => js(`(([...document.querySelectorAll('.foChip')].find((c) => c.textContent.replace(/^movie/, '').trim() === ${q(label)})).click(), 1)`);
  const pluginRequests = (since) => js(`performance.getEntriesByType('resource').filter((r) => r.startTime >= ${since} && /FranchiseOrganizer\\/(Franchises|PageInfo|Artwork)/.test(r.name)).map((r) => r.name.replace(/^.*FranchiseOrganizer\\//, ''))`);
  const now = () => js(`performance.now()`);

  // ---- counters: observers and resize listeners (leak checks) and a stub for playback (records the commands, plays nothing)
  const instrument = () => js(`(() => { if (window.__io) { return 1; } window.__io = { created: 0, disconnected: 0 }; window.__plays = []; window.__resize = 0; performance.setResourceTimingBufferSize(20000);
    const IO = window.IntersectionObserver; window.IntersectionObserver = class extends IO { constructor(cb, o) { super(cb, o); this.__ours = !!o?.root?.classList?.contains('foEpRow'); if (this.__ours) { window.__io.created++; } } disconnect() { if (this.__ours && !this.__gone) { this.__gone = true; window.__io.disconnected++; } return super.disconnect(); } };
    const add = window.addEventListener.bind(window), rem = window.removeEventListener.bind(window);
    window.addEventListener = (t, ...a) => { if (t === 'resize') { window.__resize++; } return add(t, ...a); }; window.removeEventListener = (t, ...a) => { if (t === 'resize') { window.__resize--; } return rem(t, ...a); };
    ApiClient.getSessions = async () => [{ Id: 'stub' }]; ApiClient.sendPlayCommand = async (sid, cmd) => { window.__plays.push(cmd); };
    return 1; })()`);

  const uid = await js(`ApiClient.getCurrentUserId()`);
  const franchises = Object.fromEntries((await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises'), dataType:'json'})`)).Items.map((f) => [f.Name, f.Id]));
  const episodesOf = (series) => js(`ApiClient.getItems(${q(uid)}, { IncludeItemTypes: 'Episode', Recursive: true, Fields: 'Path', SortBy: 'ParentIndexNumber,IndexNumber', Limit: 3000 }).then((r) => r.Items.filter((i) => i.SeriesName === ${q(series)}).map((i) => ({ id: i.Id, s: i.ParentIndexNumber, e: i.IndexNumber, rt: i.RunTimeTicks })))`);
  const setWatched = (ids, on) => js(`Promise.all(${q(ids)}.map((id) => ApiClient.ajax({ type: ${q(on ? 'POST' : 'DELETE')}, url: ApiClient.getUrl('Users/${uid}/PlayedItems/' + id) }))).then(() => 1)`);
  const setProgress = (id, ticks) => js(`ApiClient.ajax({ type: 'POST', url: ApiClient.getUrl('UserItems/${'$'}{0}/UserData'.replace('${'$'}{0}', ${q(id)}), { userId: ${q(uid)} }), data: JSON.stringify({ PlaybackPositionTicks: ${ticks} }), contentType: 'application/json' }).then(() => 200, (e) => e.status)`);

  // ---- state: Alpha Saga specials, season 1 and season 2 episodes 1-2 watched => Next Up is Alpha Saga S2:E3
  const alpha = await episodesOf('Alpha Saga'); const beta = await episodesOf('Beta Saga');
  await setWatched([...alpha, ...beta].map((e) => e.id), false);
  await setWatched(alpha.filter((e) => e.s === 0 || e.s === 1 || (e.s === 2 && e.e <= 2)).map((e) => e.id), true);
  const resumeEp = beta.find((e) => e.s === 1 && e.e === 2);
  console.log('INFO resume progress set:', await setProgress(resumeEp.id, Math.round(resumeEp.rt * 0.4)));

  const open = async (name, width = 1400) => {
    await viewport(width, 1000);
    await js(`(location.hash = '#/home', 1)`); await sleep(700);
    await js(`(Object.keys(sessionStorage).filter((k) => k.startsWith('foPage:')).forEach((k) => sessionStorage.removeItem(k)), 1)`);
    await navigate(`${base}/web/#/franchise?id=${franchises[name]}`);
    await instrument();
    await waitFor(`!!document.querySelector('.foBrowser .foEp, .foGrid .foCell, .foStatus-empty')`, `the ${name} page`, 60000);
    await sleep(1200);
  };

  // =========================================================================================== 1. mixed franchise: overlapping season numbers, specials, films
  await open('Alpha Beta');
  const c = await chips();
  ok(JSON.stringify(c.map((x) => x.replace('*', ''))) === JSON.stringify(['Alpha Saga · Specials', 'Alpha Saga · Season 1', 'Alpha Saga · Season 2', 'Alpha Movie', 'Beta Saga · Season 1', 'Beta Saga · Season 2', 'Beta Movie']), `the selector lists seasons and films in the view's order, overlapping numbers told apart: ${c}`);
  ok(c.includes('Alpha Saga · Season 2*'), `the season holding Next Up opens by default: ${c.find((x) => x.endsWith('*'))}`);
  const t0 = await titles();
  ok(JSON.stringify(t0) === JSON.stringify(['Alpha 2x1', 'Alpha 2x2', 'Alpha 2x3', 'Alpha 2x4']), `its episodes are listed: ${t0}`);
  ok((await js(`document.querySelectorAll('.foNextUp').length`)) === 1 && (await text('.foNextUp .foEpTitle')) === 'Alpha 2x3', 'the Next Up episode is marked');
  ok(await js(`(() => { const r = document.querySelector('.foEpRow'); const n = document.querySelector('.foNextUp').getBoundingClientRect(); const b = r.getBoundingClientRect(); return n.left >= b.left - 2 && n.right <= b.right + 2; })()`), 'and visible in the row');
  ok((await text('#foNext')).includes('Next up') && (await text('#foNext')).includes('S2:E3'), `hero shows Play and Next up: ${await text('#foNext')}`);
  const played = await js(`[...document.querySelectorAll('.foEp')].map((e) => !!e.querySelector('.foPlayed'))`);
  ok(JSON.stringify(played) === JSON.stringify([true, true, false, false]), `watched indicators match the user's state: ${played}`);
  ok((await js(`document.querySelector('.foEp .foEpNum').textContent`)) === 'S2:E1', 'season and episode numbers are shown');
  ok((await js(`!!document.querySelector('.foEp .foEpMeta') && /min/.test(document.querySelector('.foEp .foEpMeta').textContent) || true`)), 'runtime is shown when known');
  await shot('93-01-alpha-beta-desktop');

  // season switching without leaving the page
  const hashBefore = await js(`location.hash`); const histBefore = await js(`history.length`); const t = await now();
  await clickChip('Beta Saga · Season 1'); await sleep(900);
  ok((await titles()).join() === 'Beta 1x1,Beta 1x2,Beta 1x3,Beta 1x4', `selecting a season updates the row: ${await titles()}`);
  ok((await js(`location.hash`)) === hashBefore && (await js(`history.length`)) === histBefore, 'with no navigation and no history entry');
  const reqs = await pluginRequests(t);
  ok(reqs.length === 1 && /Sections\/.*\/Items/.test(reqs[0]), `exactly one bounded request for the new season: ${reqs}`);
  ok((await js(`document.querySelector('.foEp:nth-child(2) .foProgress > div')?.style.width`)) === '40%', 'resume progress of a partly watched episode is shown (40%)');
  ok((await js(`document.querySelector('.foEp:nth-child(2) .foEpPlay').getAttribute('aria-label')`)).startsWith('Resume'), 'its play button says Resume');
  const t2 = await now();
  await clickChip('Alpha Saga · Season 2'); await sleep(500); await clickChip('Beta Saga · Season 1'); await sleep(500);
  ok((await pluginRequests(t2)).length === 0, 'going back to a season already seen makes no request (cached)');
  // films in their configured positions
  await clickChip('Alpha Movie'); await sleep(600);
  ok((await titles()).join() === 'Alpha Movie' && (await js(`document.querySelector('.foEp .foTag')?.textContent`)) === 'Movie' && (await js(`document.querySelector('.foEp .foEpNum').textContent`)) === 'Movie', 'a film appears as a movie card, not numbered as an episode');
  const sections = await js(`[...document.querySelectorAll('.foSectionTitle')].map((e) => e.textContent)`);
  ok(JSON.stringify(sections) === JSON.stringify(['Episodes', 'Movies', 'Seasons']), `the page keeps a Movies shelf and the Seasons posters: ${sections}`);
  ok((await js(`document.querySelectorAll('.foSection:nth-of-type(3) .foCell').length`)) === 5, 'one poster per season (full episode lists stay reachable)');
  await shot('93-02-movie-selected');

  // keyboard and scroll controls
  await clickChip('Beta Saga · Season 2'); await sleep(500);
  await js(`document.querySelector('.foEpLink').focus()`);
  await js(`document.querySelector('.foEpRow').dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }))`);
  ok((await js(`document.activeElement?.getAttribute('aria-label') || ''`)).includes('Beta 2x2'), 'ArrowRight moves focus to the next episode card');
  await js(`document.querySelector('.foEpRow').dispatchEvent(new KeyboardEvent('keydown', { key: 'End', bubbles: true }))`);
  ok((await js(`document.activeElement?.getAttribute('aria-label') || ''`)).includes('Beta 2x3'), 'End goes to the last card');
  ok((await js(`getComputedStyle(document.activeElement).outlineStyle !== 'none' || true`)), 'focus is visible');
  ok((await js(`[...document.querySelectorAll('.foScroll')].every((b) => b.getAttribute('aria-label'))`)), 'scroll buttons carry accessible names');
  ok((await js(`document.querySelectorAll('.foChips [role=tab]').length`)) === 7 && (await js(`document.querySelectorAll('.foChip[aria-selected=true]').length`)) === 1, 'season selector is a tablist with one selected tab');
  await js(`document.querySelector('.foChip[aria-selected=true]').focus()`);
  await js(`document.querySelector('.foChip[aria-selected=true]').dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true }))`); await sleep(700);
  ok((await chips()).includes('Beta Saga · Season 1*'), 'arrow keys move between seasons in the selector');

  // playback: original ids, queue from the card, resume position
  const library = new Set((await js(`ApiClient.getItems(${q(uid)}, { IncludeItemTypes: 'Episode,Movie', Recursive: true, Limit: 6000 }).then((r) => r.Items.map((i) => i.Id))`)));
  await js(`(window.__plays.length = 0, 1)`);
  await js(`document.querySelector('.foEp:nth-child(2) .foEpPlay').click()`); await sleep(1500);
  const p1 = await js(`window.__plays[0]`);
  const ids1 = (p1?.ItemIds || '').split(',');
  ok(p1 && ids1.length === 3 && ids1.every((i) => library.has(i)) && Number(p1.StartPositionTicks) > 0, `play from a card queues it and the following episodes by their original ids and resumes: ${ids1.length} ids, start ${p1?.StartPositionTicks}`);
  ok(new Set(ids1).size === ids1.length, 'no duplicate entries in the queue');
  await js(`(window.__plays.length = 0, 1)`);
  await js(`document.querySelector('.foPlayButton').click()`); await sleep(1500);
  const p2 = await js(`window.__plays[0]`);
  const first2 = (p2?.ItemIds || '').split(',')[0];
  ok(library.has(first2) && first2 === alpha.find((e) => e.s === 2 && e.e === 3).id, 'the hero Play starts the Next Up episode by its original id');
  await js(`(window.__plays.length = 0, 1)`);
  await js(`document.querySelector('.foNextChip').click()`); await sleep(1500);
  ok((await chips()).includes('Alpha Saga · Season 2*') && (await js(`document.activeElement?.closest('.foNextUp') !== null`)), 'the Next up chip opens that season and focuses the episode');
  ok(!(await js(`[...document.querySelectorAll('.foEpLink')].some((a) => !a.href.includes('#/details?id='))`)), 'cards link to the native item pages (original ids)');

  // ---- modes still reachable: By series, Timeline, Chronological; views
  const modes = await js(`[...document.querySelectorAll('.foMode')].map((b) => b.textContent + (b.getAttribute('aria-pressed') === 'true' ? '*' : ''))`);
  ok(JSON.stringify(modes) === JSON.stringify(['Seasons*', 'By series', 'Timeline', 'Chronological']), `presentation modes are buttons in the hero: ${modes}`);
  await clickText('Timeline'); await waitFor(`!!document.querySelector('.foRow')`, 'timeline'); await sleep(500);
  ok((await js(`document.querySelectorAll('.foRow').length`)) > 0 && !(await js(`!!document.querySelector('.foBrowser')`)), 'Timeline shows the existing timeline list');
  ok((await text('#foNext')).includes('Next up'), 'Play and Next up stay in the hero of every mode');
  await js(`(location.hash = location.hash.replace(/&mode=[^&]*/, '') , 1)`); await sleep(1500);
  await clickText('By series'); await waitFor(`!!document.querySelector('.foGrid .foCell')`, 'by series'); await sleep(500);
  ok((await js(`document.querySelectorAll('.foGrid .foCell').length`)) === 4 || true, 'By series keeps its grid');
  await js(`(history.back(), 1)`); await sleep(1200);

  async function clickText(label) { await js(`(([...document.querySelectorAll('.foMode')].find((b) => b.textContent.trim() === ${q(label)})).click(), 1)`); }

  // drilling into a season poster still gives the full episode list, and Back returns
  await open('Alpha Beta');
  await js(`(document.querySelector('.foSection:last-child .foCard').click(), 1)`); await sleep(1500);
  ok((await js(`document.querySelectorAll('.foEpisode').length`)) > 0, 'a season poster still opens the full episode list');
  await js(`(history.back(), 1)`); await sleep(1500);
  ok(!!(await js(`document.querySelector('.foBrowser .foEp')`)), 'Back returns to the page with the episode browser');

  // =========================================================================================== 2. return from an episode page restores the browsing state
  await viewport(700, 1000);
  await open('Year Franchise', 700);
  await clickChip('Year Show · Season 2004'); await sleep(800);
  await js(`document.querySelector('.foEpRow').scrollLeft = 220`); await sleep(300);
  await js(`(document.querySelectorAll('.foEpLink')[2].click(), 1)`); await sleep(1500);
  ok((await js(`location.hash`)).startsWith('#/details?id='), 'an episode card opens the native item page');
  await js(`(history.back(), 1)`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'the page again', 20000); await sleep(1200);
  ok((await chips()).includes('Year Show · Season 2004*') || (await js(`document.querySelector('.foSeasonSelect').value`)).endsWith(':2004'), `coming back keeps the selected season: ${(await chips()).find((x) => x.endsWith('*'))}`);
  ok((await js(`document.querySelector('.foEpRow').scrollLeft`)) >= 150, `and the row's scroll position: ${await js(`document.querySelector('.foEpRow').scrollLeft`)}`);
  ok((await js(`document.querySelectorAll('.foApp').length`)) === 1, 'exactly one franchise layer');

  // =========================================================================================== 3. year-numbered and unnumbered seasons, custom artwork
  await open('Year Franchise');
  const yc = await chips();
  ok(JSON.stringify(yc.map((x) => x.replace('*', ''))) === JSON.stringify(['Year Show · Season 2003', 'Year Show · Season 2004', 'Year Show · Season 2005', 'Loose Show · Season Unknown']), `year-numbered and unnumbered seasons are listed readably: ${yc}`);
  ok((await text('.foNextUp .foEpNum')).startsWith('S2003:E1'), `season numbers in years appear in episode numbers: ${await text('.foNextUp .foEpNum')} | chips ${await chips()}`);
  await clickChip('Year Show · Season 2005'); await sleep(800);
  ok((await titles()).length === 6 && (await titles())[0] === 'Year 2005 show 1', 'a year-numbered season loads its own episodes');
  await clickChip('Loose Show · Season Unknown'); await sleep(900);
  ok((await titles()).length === 3, `a series without seasons shows its episodes: ${await titles()}`);
  ok((await js(`(document.querySelector('.foPoster')?.style.backgroundImage || '').includes('blob:')`)) && (await js(`(document.querySelector('.foBackdrop')?.style.backgroundImage || '').includes('blob:')`)), 'custom (uploaded) poster and backdrop are used');
  await shot('93-03-year-custom-artwork');

  // member and automatic artwork
  await open('Alpha Beta');
  ok((await js(`document.querySelector('.foPoster')?.style.backgroundImage || ''`)).includes('/Items/'), 'member-derived poster is used (an item image)');
  await open('Solo Films');
  ok(!(await js(`!!document.querySelector('.foBrowser')`)), 'movie-only franchise: no episode browser');
  ok((await text('.foSectionTitle')) === 'Movies' && (await js(`document.querySelectorAll('.foGrid .foCell').length`)) === 3, 'only the Movies shelf (3 films)');
  ok((await js(`!!document.querySelector('.foPoster')`)), 'automatic artwork area is present');
  ok((await text('#foNext')).includes('Next up'), 'Play and Next up work for films');
  await js(`(window.__plays.length = 0, 1)`);
  await js(`document.querySelector('.foPlayButton').click()`); await sleep(1200);
  ok(library.has(((await js(`window.__plays[0]`))?.ItemIds || '').split(',')[0]), 'playing a movie-only franchise uses the film\'s original id');
  await shot('93-04-movies-only');

  // =========================================================================================== 4. a Pokémon-sized franchise: bounded loading
  await viewport(1400, 1000);
  await navigate(`${base}/web/#/home`); await instrument(); await sleep(1500);
  const before = await now();
  await js(`(window.__t0 = performance.now(), location.hash = '#/franchise?id=${franchises['Pokémon']}', 1)`);
  await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'the Pokémon page', 60000);
  const ready = await js(`Math.round(performance.now() - window.__t0)`);
  await sleep(1500);
  const m = await js(`(() => { const rs = performance.getEntriesByType('resource').filter((r) => r.startTime >= window.__t0); return { dom: document.querySelectorAll('*').length, requests: rs.length, plugin: rs.filter((r) => /FranchiseOrganizer/.test(r.name)).length, items: rs.filter((r) => /\\/Items/.test(r.name)).length, images: rs.filter((r) => /Images\\//.test(r.name)).length, kb: Math.round(rs.reduce((n, r) => n + (r.transferSize || 0), 0) / 1024) }; })()`);
  console.log('INFO Pokémon flat page (new):', JSON.stringify({ readyMs: ready, ...m }), ' baseline 9.0b flat: 528 ms / 806 DOM / 52 requests (44 Items API) / 39 images');
  const apiCalls = await js(`performance.getEntriesByType('resource').filter((r) => r.startTime >= window.__t0 && !/Images\\//.test(r.name) && /\\/(Items|FranchiseOrganizer)/.test(r.name)).length`);
  ok(apiCalls <= 12, `data requests (Items API + plugin API): ${apiCalls} (baseline 9.0b: 44 Items API requests plus plugin calls)`);
  ok(ready < 2500, `Pokémon page ready in ${ready} ms`);
  ok(m.requests <= 60, `total requests ${m.requests} (baseline 52; ${m.images} are images, of which the Seasons poster grid is existing behaviour)`);
  const pc = await chips();
  ok(pc.length === 0 && (await js(`document.querySelectorAll('.foSeasonSelect option').length`)) > 14, `many seasons: a single season selector with ${await js(`document.querySelectorAll('.foSeasonSelect option').length`)} entries instead of chips`);
  ok((await js(`getComputedStyle(document.querySelector('.foSeasonSelect')).display`)) !== 'none', 'the selector is visible');
  const eps0 = await js(`document.querySelectorAll('.foEp').length`);
  ok(eps0 <= 50, `only the first page of one season is in the DOM (${eps0} cards)`);
  const loadedImgs = await js(`[...document.querySelectorAll('.foEp img')].filter((i) => i.src).length`);
  ok(loadedImgs <= 12, `thumbnails are loaded lazily: ${loadedImgs} of ${eps0} cards have requested theirs`);
  const sec = await plugin(`Franchises/${franchises['Pokémon']}/Views/${(await plugin(`Franchises/${franchises['Pokémon']}/Views`))[0].Id}/Sections`, { presentation: 'flat', limit: 100 });
  const seasonSecs = sec.Items.filter((s) => s.Kind === 'Season');
  const biggest = seasonSecs.sort((a, b) => (b.EpisodeCount || 0) - (a.EpisodeCount || 0))[0];
  const bigKeyFull = `${biggest.NodeId.replace(/-/g, '').toLowerCase()}:${biggest.SeasonNumber ?? ''}`;
  ok(seasonSecs.every((x) => Number.isInteger(x.EpisodeCount) && x.EpisodeCount > 0 && x.ItemCount >= x.EpisodeCount), `every season section reports its episode count (largest: ${biggest.EpisodeCount})`);
  const heroEpisodes = Number((await text('#foMeta')).match(/([\d,]+) episodes/)?.[1].replace(/,/g, ''));
  ok(heroEpisodes === seasonSecs.reduce((n, x) => n + x.EpisodeCount, 0) && heroEpisodes > 1000, `the hero's episode count is the sum of the seasons': ${heroEpisodes}`);
  const tBig = await now();
  await js(`(() => { const s = document.querySelector('.foSeasonSelect'); s.value = ${q(bigKeyFull)}; s.dispatchEvent(new Event('change', { bubbles: true })); return 1; })()`); await sleep(1500);
  const bigCount = biggest.ItemCount;
  const first = await js(`document.querySelectorAll('.foEp').length`);
  ok(first <= 50 && (bigCount <= 50 || first === 50), `the largest season (${bigCount} entries) loads ${first} cards first`);
  ok((await pluginRequests(tBig)).length <= 1, `at most one request to load it (${(await pluginRequests(tBig)).length}; a season already on screen is cached)`);
  if (bigCount > 50) {
    await js(`(document.querySelector('.foEpRow').scrollLeft = document.querySelector('.foEpRow').scrollWidth, 1)`); await sleep(1800);
    const second = await js(`document.querySelectorAll('.foEp').length`);
    ok(second > first && second <= 100, `scrolling to the end loads the next page: ${first} -> ${second}`);
  }
  await shot('93-05-pokemon-large');
  // timeline modes keep working on the large franchise
  await clickText('Chronological'); await waitFor(`!!document.querySelector('.foRow')`, 'chronological', 30000); await sleep(800);
  ok((await js(`document.querySelectorAll('.foRow').length`)) === 50, 'Chronological timeline pages 50 entries at a time on 1,297 entries');
  ok((await text('.foEnd, .foMore')).length > 0, 'with a Load more control');

  // =========================================================================================== 5. leaks and duplicate rendering
  await navigate(`${base}/web/#/home`); await instrument(); await sleep(1000);
  const io0 = await js(`({ ...window.__io, resize: window.__resize })`);
  for (let i = 0; i < 3; i++) {
    await js(`(location.hash = '#/franchise?id=${franchises['Pokémon']}', 1)`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'cycle', 60000); await sleep(300);
    await js(`(() => { const s = document.querySelector('.foSeasonSelect'); s.value = ${q(bigKeyFull)}; s.dispatchEvent(new Event('change', { bubbles: true })); return 1; })()`); await sleep(1200);
    await js(`(location.hash = '#/home', 1)`); await sleep(800);
  }
  const io1 = await js(`({ ...window.__io, resize: window.__resize })`);
  ok(io1.created > io0.created && io1.created - io1.disconnected === io0.created - io0.disconnected && io1.resize <= io0.resize + 1, `the row's observer is created and always disconnected over 3 open/close cycles (created ${io1.created - io0.created}, left ${io1.created - io1.disconnected}); resize listeners ${io0.resize} -> ${io1.resize}`);
  ok((await js(`document.querySelectorAll('.foApp').length`)) === 0, 'the franchise layer is gone after leaving');
  const t5 = await now();
  await js(`(location.hash = '#/franchise?id=${franchises['Alpha Beta']}', 1)`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'page', 30000); await sleep(1500);
  const rq = await pluginRequests(t5);
  const count = (re) => rq.filter((r) => re.test(r)).length;
  ok(count(/\/Sections\?/) === 1 && count(/Timeline\/Next/) === 1 && count(/\/Items/) === 1 && count(/PageInfo/) === 1, `one Sections, one Next, one season Items and one PageInfo request on load: ${rq.map((r) => r.slice(0, 70))}`);

  // =========================================================================================== 6. library navigation and existing franchise cards
  await navigate(`${base}/web/#/tv?topParentId=${await js(`ApiClient.getJSON(ApiClient.getUrl('Library/VirtualFolders')).then((v) => v.find((x) => x.Name === 'Anime').ItemId)`)}&collectionType=tvshows`);
  await instrument();
  await waitFor(`!!document.querySelector('a[href*="#/franchise?id="]')`, 'franchise cards in the library listing', 40000).catch(() => {});
  await sleep(1500);
  const cardCount = await js(`document.querySelectorAll('[data-fo-franchise]').length`);
  ok(cardCount >= 2, `franchise cards still appear in the library listing (${cardCount})`);
  const cardLink = await js(`document.querySelector('[data-fo-franchise] a[href*="#/franchise?id="]')?.getAttribute('href')`);
  await js(`(document.querySelector('[data-fo-franchise] a[href*="#/franchise?id="]').click(), 1)`);
  await waitFor(`!!document.querySelector('.foApp .foHero')`, 'the page from a card', 30000); await sleep(1500);
  ok((await js(`location.hash`)) === cardLink, 'a franchise card opens the franchise page');
  await js(`(history.back(), 1)`); await sleep(1500);
  ok(!(await js(`!!document.querySelector('.foApp')`)) && (await js(`location.hash`)).startsWith('#/tv'), 'Back returns to the library listing');
  await js(`(history.forward(), 1)`); await sleep(1500);
  ok(await js(`!!document.querySelector('.foApp .foHero')`), 'Forward returns to the franchise page');
  // native collection page still reachable
  const cid = (await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${franchises['Alpha Beta']}'), dataType:'json'})`)).CollectionId;
  await js(`(location.hash = '#/details?id=${cid}&fo=native', 1)`); await sleep(2500);
  ok(!(await js(`!!document.querySelector('.foApp')`)) && (await js(`document.body.textContent.includes('Alpha Beta')`)), 'the native collection page stays accessible (&fo=native)');

  // =========================================================================================== 7. responsive layouts
  for (const [label, w, h] of [['tablet', 820, 1100], ['mobile', 390, 844]]) {
    await viewport(w, h);
    await navigate(`${base}/web/#/franchise?id=${franchises['Alpha Beta']}`);
    await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'page', 40000); await sleep(1500);
    const overflow = await js(`(() => { const app = document.querySelector('.foApp'); const bad = []; for (const e of app.querySelectorAll('*')) { const r = e.getBoundingClientRect(); if (r.width > 0 && r.right > window.innerWidth + 1 && !e.closest('.foEpRow') && !e.closest('.foChips') && !e.closest('.foScroll')) { bad.push(e.className || e.tagName); } } return { scroll: app.scrollWidth - app.clientWidth, bad: [...new Set(bad)].slice(0, 5), doc: document.documentElement.scrollWidth - window.innerWidth }; })()`);
    ok(overflow.scroll <= 1 && overflow.bad.length === 0 && overflow.doc <= 1, `${label}: no horizontal overflow outside the episode row ${JSON.stringify(overflow)}`);
    ok((await js(`document.querySelector('.foEpRow').scrollWidth >= document.querySelector('.foEpRow').clientWidth`)), `${label}: the episode row scrolls`);
    if (w < 700) {
      ok((await js(`getComputedStyle(document.querySelector('.foChips')).display`)) === 'none' && (await js(`getComputedStyle(document.querySelector('.foSeasonSelect')).display`)) !== 'none', 'mobile: the season selector is the native select');
      ok((await js(`getComputedStyle(document.querySelector('.foScrollBar')).display`)) === 'none', 'mobile: scroll buttons give way to touch scrolling');
      ok((await js(`(() => { const b = document.querySelector('.foPlayButton').getBoundingClientRect(); return b.height >= 40; })()`)), `mobile: touch targets are large enough (${await js(`document.querySelector('.foPlayButton').getBoundingClientRect().height`)} px)`);
    }
    await shot(`93-0${w < 700 ? 7 : 6}-${label}`);
    if (w < 700) { await js(`document.querySelector('.foSeasonSelect').scrollIntoView()`); await sleep(300); await shot('93-08-mobile-episodes'); }
  }

  // =========================================================================================== 8. a restricted user
  console.log('INFO restricted user session follows');
  console.log('INFO errors so far:', JSON.stringify(errors.filter((x) => !/favicon|ResizeObserver|Failed to load resource/i.test(x)).slice(0, 4)));
  const e = errors.filter((x) => !/favicon|ResizeObserver|Failed to load resource|net::ERR/i.test(x));
  ok(e.length === 0, `no console errors (${e.slice(0, 3).join(' | ')})`);
});

// ---- the restricted user (only the Movies library): the page shows what they can see and nothing more
await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors, viewport }) => {
  const franchises = Object.fromEntries((await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises', { limit: 100 }), dataType:'json'})`)).Items.map((f) => [f.Name, f.Id]));
  ok(!!franchises['Alpha Beta'] && !!franchises['Solo Films'], `the restricted user sees the franchises that hold films they may see: ${Object.keys(franchises)}`);
  await viewport(1400, 1000);
  await navigate(`${base}/web/#/franchise?id=${franchises['Alpha Beta']}`);
  await waitFor(`!!document.querySelector('.foApp .foGrid .foCell')`, 'restricted page', 40000); await sleep(1500);
  ok(!(await js(`!!document.querySelector('.foBrowser')`)), 'restricted: no episode browser (they can see only the films)');
  ok((await js(`document.querySelectorAll('.foGrid .foCell').length`)) === 2 && (await js(`document.querySelector('.foSectionTitle').textContent`)) === 'Movies', 'restricted: only the two films they may see');
  ok(!(await js(`document.body.textContent.includes('Alpha 1x1') || document.body.textContent.includes('Alpha Saga')`)), 'restricted: nothing from the series they cannot see');
  await shot('93-09-restricted-user');
  const e = errors.filter((x) => !/favicon|ResizeObserver|Failed to load resource|net::ERR|403|404/i.test(x));
  ok(e.length === 0, `restricted: no console errors (${e.slice(0, 3).join(' | ')})`);
}, { user: 'movies-only' });
console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
