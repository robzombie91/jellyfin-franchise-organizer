// Phase 9.3 review-remediation acceptance (after phase93_setup.py): one scenario per finding. Usage: node phase93c.mjs <base> <outdir>.
// H1 hidden episodes, M1 refresh on return, M2 vertical scroll restore, M3 touch layout (hover disabled), M4 anchored/group Next Up, L1 Next Up far into a season,
// L2 restricted-user pagination, L4 fresh navigation vs Back, L5 deep playback, L6 playback failure, L7 counts, L8 semantics, groups, scroll controls, light theme mobile.
// Changes only the test users' watched state and progress on synthetic media.
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const q = JSON.stringify;
const hex = (id) => (id || '').replace(/-/g, '').toLowerCase();

const tools = ({ js, waitFor, sleep, viewport }) => {
  const t = {};
  t.plugin = (path, params) => js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/${path}', ${q(params || {})}), dataType:'json'})`);
  t.chips = () => js(`[...document.querySelectorAll('.foChip')].map((c) => c.textContent.replace(/^(movie|folder)/, '').trim() + (c.getAttribute('aria-selected') === 'true' ? '*' : ''))`);
  t.clickChip = (label) => js(`(([...document.querySelectorAll('.foChip')].find((c) => c.textContent.replace(/^(movie|folder)/, '').trim() === ${q(label)})).click(), 1)`);
  t.ids = () => js(`[...document.querySelectorAll('.foEp')].map((e) => e.dataset.id)`);
  t.titles = () => js(`[...document.querySelectorAll('.foEpTitle')].map((e) => e.textContent)`);
  t.now = () => js(`performance.now()`);
  t.instrument = () => js(`(() => { if (window.__inst) { return 1; } window.__inst = true; performance.setResourceTimingBufferSize(20000); window.__ajax0 = ApiClient.ajax; window.__plays = [];
    ApiClient.getSessions = async () => [{ Id: 'stub' }]; ApiClient.sendPlayCommand = async (sid, cmd) => { window.__plays.push(cmd); }; return 1; })()`);
  t.itemRequests = (since) => js(`performance.getEntriesByType('resource').filter((r) => r.startTime >= ${since} && /Sections\\/[0-9a-f-]+\\/Items/.test(r.name)).map((r) => r.name.replace(/^.*Items\\?/, ''))`);
  t.go = async (hash, ready = `!!document.querySelector('.foBrowser .foEp, .foGrid .foCell')`) => { await js(`(window.__ajax0 && (ApiClient.ajax = window.__ajax0), location.hash = '#/home', 1)`); await sleep(600); await js(`(Object.keys(sessionStorage).filter((k) => k.startsWith('foPage:')).forEach((k) => sessionStorage.removeItem(k)), 1)`); await js(`(location.hash = ${q(hash)}, 1)`); await t.instrument(); await waitFor(ready, hash, 60000); await sleep(1500); };
  return t;
};

await session(base, resolve(out), async (env) => {
  const { js, waitFor, shot, sleep, errors, viewport } = env;
  const t = tools(env);
  const uid = await js(`ApiClient.getCurrentUserId()`);
  const fr = Object.fromEntries((await t.plugin('Admin/Franchises')).Items.map((f) => [f.Name, f.Id]));
  const seriesEps = (name) => js(`ApiClient.getItems(${q(uid)}, { IncludeItemTypes: 'Episode', Recursive: true, SortBy: 'ParentIndexNumber,IndexNumber', Limit: 2000, Fields: 'Path' }).then((r) => r.Items.filter((i) => i.SeriesName === ${q(name)}).map((i) => ({ id: i.Id, s: i.ParentIndexNumber, e: i.IndexNumber, name: i.Name })))`);
  const movie = (name) => js(`ApiClient.getItems(${q(uid)}, { IncludeItemTypes: 'Movie', Recursive: true }).then((r) => r.Items.find((i) => i.Name === ${q(name)}).Id)`);
  const setWatched = (list, on) => js(`(async () => { const ids = ${q(list)}; for (let i = 0; i < ids.length; i += 60) { await Promise.all(ids.slice(i, i + 60).map((id) => ApiClient.ajax({ type: ${q(on ? 'POST' : 'DELETE')}, url: ApiClient.getUrl('Users/${uid}/PlayedItems/' + id) }))); } return 1; })()`);
  const setProgress = (id, pct) => js(`ApiClient.getItem(${q(uid)}, ${q(id)}).then((it) => ApiClient.ajax({ type: 'POST', url: ApiClient.getUrl('UserItems/' + ${q(id)} + '/UserData', { userId: ${q(uid)} }), data: JSON.stringify({ PlaybackPositionTicks: Math.round(it.RunTimeTicks * ${pct}) }), contentType: 'application/json' })).then(() => 200, (e) => e.status)`);
  const centred = () => js(`(() => { const r = document.querySelector('.foEpRow').getBoundingClientRect(), n = document.querySelector('.foNextUp')?.getBoundingClientRect(); return !!n && n.left >= r.left - 2 && n.right <= r.right + 2; })()`);

  const trim = await seriesEps('Trim Show'); const trimMovie = await movie('Trim Movie'); const trimExtra = await movie('Trim Extra');
  const T = (s, e) => trim.find((x) => x.s === s && x.e === e).id;
  const everything = [...trim.map((e) => e.id), trimMovie, trimExtra];
  await viewport(1400, 1000);

  // ============================================================== H1 + L7 + groups: hidden episodes, counts, the group
  await setWatched(everything, false);
  await t.go(`#/franchise?id=${fr['Trim Franchise']}`);
  const chips0 = await t.chips();
  console.log('INFO chips:', JSON.stringify(chips0));
  ok(chips0.length === 3 && chips0[0].startsWith('Season 1') && chips0[2].startsWith('Extras'), `selector: two seasons and the group ${chips0}`);
  const season1 = await t.titles();
  ok(JSON.stringify(season1) === JSON.stringify(['Trim 1x1', 'Trim 1x2', 'Trim Movie', 'Trim 1x3', 'Trim 1x5', 'Trim 1x6']), `H1: season with an anchored film omits the hidden episode 1x4: ${season1}`);
  await t.clickChip('Season 2'); await sleep(900);
  const season2 = await t.titles();
  ok(JSON.stringify(season2) === JSON.stringify(['Trim 2x1', 'Trim 2x3', 'Trim 2x4', 'Trim 2x5']), `H1: season without an anchor omits the hidden episode 2x2: ${season2}`);
  ok((await js(`document.querySelector('.foBrowserFoot').textContent`)).startsWith('4 '), 'its footer counts 4');
  // the play queue from the first card holds exactly what is listed
  await js(`(window.__plays.length = 0, document.querySelector('.foEp .foEpPlay').click(), 1)`); await sleep(1200);
  const q2 = (await js(`window.__plays[0]?.ItemIds`) || '').split(',').map(hex);
  ok(JSON.stringify(q2) === JSON.stringify([T(2, 1), T(2, 3), T(2, 4), T(2, 5)].map(hex)), 'H1: the queue from the first card is the listed episodes, original ids, no hidden one');
  // the timeline and the full season list agree
  await js(`(location.hash = '#/franchise?id=${fr['Trim Franchise']}&mode=manual', 1)`); await sleep(2500);
  const tlText = await js(`document.querySelector('.foBody').textContent`);
  ok(!tlText.includes('Trim 1x4') && !tlText.includes('Trim 2x2') && tlText.includes('Trim 1x3') && tlText.includes('Trim 2x3'), 'H1: the Timeline view omits the same episodes');
  await t.go(`#/franchise?id=${fr['Trim Franchise']}`);
  ok(/(?<!\d)9 episodes/.test(await js(`document.querySelector('#foMeta').textContent`)), `L7: Trim hero counts 9 episodes (5 + 4; the anchored film is not an episode, the hidden ones are not counted): ${await js(`document.querySelector('#foMeta').textContent`)}`);
  const trimSecs = (await t.plugin(`Franchises/${fr['Trim Franchise']}/Views/${(await t.plugin(`Franchises/${fr['Trim Franchise']}/Views`))[0].Id}/Sections`, { presentation: 'flat' })).Items;
  ok(JSON.stringify(trimSecs.filter((s) => s.Kind === 'Season').map((s) => [s.ItemCount, s.EpisodeCount])) === JSON.stringify([[6, 5], [4, 4]]), `L7: sections report entries and episodes: ${JSON.stringify(trimSecs.filter((s) => s.Kind === 'Season').map((s) => [s.ItemCount, s.EpisodeCount]))}`);
  ok((await js(`[...document.querySelectorAll('.foSectionTitle')].map((e) => e.textContent)`)).includes('Groups'), 'groups: a Groups shelf is on the page (they were dropped from the flat page before)');
  await t.clickChip('Extras'); await sleep(900);
  ok((await t.titles()).join() === 'Trim Extra' && (await js(`document.querySelector('.foEp .foTag')?.textContent`)) === 'Movie', 'groups: selecting the group lists its entries inline (a film-type item)');

  // ============================================================== M4: Next Up that is an anchored film, a group entry, and a repeated season number
  await setWatched([T(1, 1), T(1, 2)], true);
  await t.go(`#/franchise?id=${fr['Trim Franchise']}`);
  ok((await t.chips()).includes('Season 1*') && (await js(`document.querySelector('.foNextUp .foEpTitle')?.textContent`)) === 'Trim Movie', `M4: Next Up is the anchored film: its host season opens and the film is marked (${await t.chips()})`);
  ok(await centred(), 'M4: and the film card is on screen');
  await t.clickChip('Season 2'); await sleep(800);
  await js(`(document.querySelector('.foNextChip').click(), 1)`); await sleep(1800);
  ok((await t.chips()).includes('Season 1*') && (await js(`document.activeElement?.closest('.foNextUp') !== null`)), 'M4: the Next up button goes back to the host season and focuses the film');
  await setWatched([...trim.map((e) => e.id).filter((id) => id !== T(1, 4) && id !== T(2, 2)), trimMovie], true);
  await t.go(`#/franchise?id=${fr['Trim Franchise']}`);
  ok((await t.chips()).includes('Extras*') && (await js(`document.querySelector('.foNextUp .foEpTitle')?.textContent`)) === 'Trim Extra', `M4: Next Up inside a group opens the group (${await t.chips()})`);
  await setWatched(everything, false);

  const alpha = await seriesEps('Alpha Saga'); const beta = await seriesEps('Beta Saga');
  await setWatched([...alpha, ...beta].map((e) => e.id), false);
  const alphaMovie = await movie('Alpha Movie');
  await setWatched([...alpha, ...beta.filter((e) => e.s === 1)].map((e) => e.id).concat(alphaMovie), true);
  await t.go(`#/franchise?id=${fr['Alpha Beta']}`);
  ok((await t.chips()).includes('Beta Saga · Season 2*') && (await js(`document.querySelector('.foNextUp .foEpTitle')?.textContent`)) === 'Beta 2x1', `M4: with season numbers repeated across series the right series' season opens (${(await t.chips()).find((x) => x.endsWith('*'))})`);
  ok(/(?<!\d)17 episodes/.test(await js(`document.querySelector('#foMeta').textContent`)), `L7: Alpha Beta hero counts 17 episodes: ${await js(`document.querySelector('#foMeta').textContent`)}`);
  await shot('93r-01-alpha-beta-desktop');

  // ============================================================== L1 + L5: a 720-episode season, Next Up at 651, playback deep inside it
  const marathon = await seriesEps('Marathon Show');
  ok(marathon.length === 720, 'fixture: 720 episodes');
  await setWatched(marathon.slice(0, 650).map((e) => e.id), true);
  const tm = await t.now();
  await t.go(`#/franchise?id=${fr['Marathon Franchise']}`);
  const reqs = await t.itemRequests(tm);
  const limits = reqs.map((r) => Number(r.match(/limit=(\d+)/)?.[1])); const starts = reqs.map((r) => Number(r.match(/startIndex=(\d+)/)?.[1]));
  ok((await js(`document.querySelector('.foNextUp .foEpTitle')?.textContent`)) === 'Marathon 651' && await centred(), 'L1: Next Up (episode 651, beyond any fixed 600-entry window) is loaded and centred');
  ok(reqs.length <= 6 && Math.max(...limits) <= 200 && new Set(starts).size === starts.length, `L1: bounded requests, none repeated: ${reqs.length} requests, starts ${starts}, limits ${limits}`);
  const loaded = (await t.ids()).length;
  ok(loaded === 700 && new Set(await t.ids()).size === 700, `L1: exactly the pages that reach it are loaded (${loaded} of 720), no duplicates`);
  ok((await js(`document.querySelector('.foBrowserFoot').textContent`)).startsWith('700 of 720'), 'footer: 700 of 720');
  // all 720 reachable by scrolling
  for (let i = 0; i < 4; i++) { await js(`(document.querySelector('.foEpRow').scrollLeft = 1e7, 1)`); await sleep(1200); }
  const all720 = await t.ids();
  ok(all720.length === 720 && new Set(all720).size === 720 && all720.map(hex).join() === marathon.map((e) => hex(e.id)).join(), `L1: scrolling to the end reaches all 720 in order (${all720.length})`);
  // L5: play from card 100 and from card 700 (original ids, the season's own order, at most 300; short at the end)
  await js(`(window.__plays.length = 0, document.querySelectorAll('.foEp .foEpPlay')[99].click(), 1)`); await sleep(2500);
  const pa = (await js(`window.__plays[0]?.ItemIds`) || '').split(',').map(hex);
  ok(pa.length === 300 && pa[0] === hex(marathon[99].id) && pa[299] === hex(marathon[398].id) && new Set(pa).size === 300, `L5: from card 100 the queue is episodes 100-399 (${pa.length} ids)`);
  await js(`(window.__plays.length = 0, document.querySelectorAll('.foEp .foEpPlay')[700].click(), 1)`); await sleep(2500);
  const pb = (await js(`window.__plays[0]?.ItemIds`) || '').split(',').map(hex);
  ok(pb.length === 20 && pb[0] === hex(marathon[700].id) && pb[19] === hex(marathon[719].id), `L5: from card 701 the queue is the 20 episodes to the season's end (${pb.length})`);
  // a card beyond the first page, with only 50 loaded: open the season fresh, jump straight to the end, play from there is covered above; and from a card past 300
  await t.go(`#/franchise?id=${fr['Marathon Franchise']}`);
  await js(`(window.__plays.length = 0, document.querySelectorAll('.foEp .foEpPlay')[600].click(), 1)`); await sleep(2500);
  const pc = (await js(`window.__plays[0]?.ItemIds`) || '').split(',').map(hex);
  ok(pc.length === 120 && pc[0] === hex(marathon[600].id), `L5: from card 601, deeper than the 300 initial window, the queue starts at that card (${pc.length} ids)`);
  await setWatched(marathon.map((e) => e.id), false);

  // ============================================================== M1: refresh on return
  await setWatched([...alpha, ...beta].map((e) => e.id), false);
  await setWatched(alpha.filter((e) => e.s === 0 || e.s === 1).map((e) => e.id), true);
  await t.go(`#/franchise?id=${fr['Alpha Beta']}`);
  await t.clickChip('Alpha Saga · Season 2'); await sleep(900);
  const n2 = await js(`document.querySelector('.foNextUp .foEpTitle')?.textContent`);
  await js(`(document.querySelector('.foEpRow').scrollLeft = 120, 1)`); await sleep(300);
  const leftBefore = await js(`document.querySelector('.foEpRow').scrollLeft`);
  const hero0 = await js(`document.querySelector('#foNext').textContent`);
  const alphaS2 = alpha.filter((e) => e.s === 2);
  await setWatched([alphaS2[0].id], true);
  await setProgress(alphaS2[2].id, 0.5);
  await js(`(document.dispatchEvent(new Event('visibilitychange')), 1)`); await sleep(2500);
  const hero1 = await js(`document.querySelector('#foNext').textContent`);
  ok(n2 === 'Alpha 2x1' && /2x1/.test(hero0) && /2x2/.test(hero1) && /Resume|Play/.test(hero1), `M1: the hero's Next Up moves after watching elsewhere: "${hero0}" -> "${hero1}"`);
  ok((await js(`document.querySelector('.foNextUp .foEpTitle')?.textContent`)) === 'Alpha 2x2' && (await js(`!!document.querySelector('.foEp:nth-child(1) .foPlayed')`)), 'M1: the card marks update: 2x1 shows watched, 2x2 is the Next up card');
  ok((await js(`document.querySelector('.foEp:nth-child(3) .foProgress > div')?.style.width`)) === '50%', 'M1: resume progress appears on the partly watched card (50%)');
  ok((await t.chips()).includes('Alpha Saga · Season 2*') && Math.abs((await js(`document.querySelector('.foEpRow').scrollLeft`)) - leftBefore) < 8, `M1: the selected season and the row's scroll position are kept (${leftBefore} -> ${await js(`document.querySelector('.foEpRow').scrollLeft`)})`);
  await setWatched(alphaS2.map((e) => e.id), false);

  // ============================================================== L4 + M2: fresh navigation versus Back; vertical position
  await t.go(`#/franchise?id=${fr['Alpha Beta']}`);
  await t.clickChip('Beta Saga · Season 2'); await sleep(900);
  await js(`(location.hash = '#/home', 1)`); await sleep(900);
  await js(`(location.hash = '#/franchise?id=${fr['Alpha Beta']}', 1)`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'fresh visit', 30000); await sleep(1500);
  ok((await t.chips()).includes('Alpha Saga · Season 2*') || (await t.chips()).includes('Alpha Saga · Specials*'), `L4: a fresh visit through a hash write opens the Next Up season, not the one left behind (${(await t.chips()).find((x) => x.endsWith('*'))})`);
  await js(`(() => { const a = document.createElement('a'); a.href = '#/home'; document.body.append(a); a.click(); return 1; })()`); await sleep(800);
  await js(`(() => { const a = document.createElement('a'); a.href = '#/franchise?id=${fr['Alpha Beta']}'; document.body.append(a); a.click(); return 1; })()`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'anchor visit', 30000); await sleep(1200);
  const defaultSel = (await t.chips()).find((x) => x.endsWith('*'));
  await t.clickChip('Beta Saga · Season 2'); await sleep(800);
  await js(`(() => { const a = document.createElement('a'); a.href = '#/home'; document.body.append(a); a.click(); return 1; })()`); await sleep(800);
  await js(`(() => { const a = document.createElement('a'); a.href = '#/franchise?id=${fr['Alpha Beta']}'; document.body.append(a); a.click(); return 1; })()`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'anchor visit 2', 30000); await sleep(1200);
  ok((await t.chips()).find((x) => x.endsWith('*')) === defaultSel, `L4: a fresh visit through a link click also opens the default (${defaultSel}), not the remembered season`);
  // Back from an episode page restores
  await t.clickChip('Beta Saga · Season 2'); await sleep(800);
  await js(`(document.querySelectorAll('.foEpLink')[1].click(), 1)`); await sleep(1500);
  await js(`(history.back(), 1)`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'back', 30000); await sleep(1800);
  ok((await t.chips()).includes('Beta Saga · Season 2*'), 'L4: Back from an episode page still restores the selected season');

  // ============================================================== L6: playback failure
  await setWatched(everything.concat(alpha.map((e) => e.id), beta.map((e) => e.id)), true);
  await t.go(`#/franchise?id=${fr['Trim Franchise']}`);
  ok((await js(`document.querySelector('#foNext').textContent`)).includes('Watch again'), 'with everything watched the hero offers Watch again');
  await js(`(() => { const o = ApiClient.ajax.bind(ApiClient); ApiClient.ajax = (opts) => (/Timeline\\?|Timeline&|\\/Timeline$/.test(opts.url) && !/Next/.test(opts.url) ? Promise.reject(new Error('offline')) : o(opts)); window.__hash = location.hash; return 1; })()`);
  await js(`(document.querySelector('.foPlayButton').click(), 1)`); await sleep(1500);
  ok((await js(`location.hash`)) === (await js(`window.__hash`)) && !(await js(`location.hash.includes('undefined')`)), 'L6: a failed Watch again does not navigate to an undefined item');
  ok((await js(`[...document.querySelectorAll('.foToast')].some((t) => /Could not start playback/.test(t.textContent))`)), 'L6: the user is told, and can retry');
  await js(`(window.__plays.length = 0, ApiClient.ajax = window.__ajax0, document.querySelector('.foPlayButton').click(), 1)`); await sleep(1500);
  ok(((await js(`window.__plays[0]?.ItemIds`)) || '').split(',').length >= 1 && !(await js(`window.__plays[0]?.ItemIds`) || '').includes('undefined'), 'L6: and the retry plays from the start by original ids');
  await setWatched(everything.concat(alpha.map((e) => e.id), beta.map((e) => e.id)), false);

  // ============================================================== L8: semantics and scroll controls on desktop
  await setWatched([...alpha, ...beta.filter((e) => e.s === 1)].map((e) => e.id), true);
  await t.go(`#/franchise?id=${fr['Alpha Beta']}`);
  const sem = await js(`(() => { const tabs = [...document.querySelectorAll('[role=tab]')]; const panel = document.querySelector('[role=tabpanel]'); const list = document.querySelector('[role=list]');
    return { tabs: tabs.length, selected: tabs.filter((x) => x.getAttribute('aria-selected') === 'true').length, controls: tabs.every((x) => document.getElementById(x.getAttribute('aria-controls')) === panel), labelledBy: document.getElementById(panel.getAttribute('aria-labelledby'))?.getAttribute('aria-selected'),
      listChildren: [...list.children].every((c) => c.getAttribute('role') === 'listitem'), noticeInsideList: !!list.querySelector('.foRowNote'), tabindex: tabs.filter((x) => x.tabIndex === 0).length }; })()`);
  ok(sem.tabs === 7 && sem.selected === 1 && sem.controls && sem.labelledBy === 'true' && sem.tabindex === 1, `L8: tabs control the panel, the panel is labelled by the selected tab (${JSON.stringify(sem)})`);
  ok(sem.listChildren && !sem.noticeInsideList, 'L8: the episode list contains only list items; notices are outside it');
  await t.clickChip('Alpha Saga · Season 1'); await sleep(900);
  const geo = await js(`(() => { const rects = (sel) => [...document.querySelectorAll(sel)].map((e) => e.getBoundingClientRect()); const hit = (a, b) => !(a.right <= b.left || a.left >= b.right || a.bottom <= b.top || a.top >= b.bottom);
    const eps = rects('.foEp'), btns = rects('.foScroll'); const badge = [...document.querySelectorAll('.foEp')].map((e) => [e.querySelector('.foBadge')?.getBoundingClientRect(), e.querySelector('.foEpPlay').getBoundingClientRect()]).filter(([b]) => b);
    return { scrollOverCards: btns.some((b) => eps.some((e) => hit(b, e))), badgePlayOverlap: badge.some(([b, p]) => hit(b, p)), badges: badge.length }; })()`);
  ok(!geo.scrollOverCards, 'scroll controls: they sit beside the selector and cover no card');
  ok(geo.badges > 0 && !geo.badgePlayOverlap, `M3: the play button and the watched mark do not overlap on any of ${geo.badges} watched cards (desktop geometry)`);
  await shot('93r-02-controls-desktop');
  await setWatched([...alpha, ...beta].map((e) => e.id).concat(alphaMovie), false);

  const e = errors.filter((x) => !/favicon|ResizeObserver|net::ERR|Failed to load resource/i.test(x));
  ok(e.length === 0, `no console errors in the admin session (${e.slice(0, 3).join(' | ')})`);
});

// ================================================================== M3 + M2 on a touch device: hover disabled, coarse pointer, phone width
await session(base, resolve(out), async (env) => {
  const { js, waitFor, shot, sleep, errors, viewport } = env;
  const t = tools(env);
  const uid = await js(`ApiClient.getCurrentUserId()`);
  const fr = Object.fromEntries((await t.plugin('Admin/Franchises')).Items.map((f) => [f.Name, f.Id]));
  const eps = (name) => js(`ApiClient.getItems(${q(uid)}, { IncludeItemTypes: 'Episode', Recursive: true, Limit: 2000 }).then((r) => r.Items.filter((i) => i.SeriesName === ${q(name)}).map((i) => i.Id))`);
  const watched = [...(await eps('Alpha Saga')), ...(await eps('Beta Saga')).slice(0, 4)];
  await js(`Promise.all(${q(watched)}.map((id) => ApiClient.ajax({ type: 'POST', url: ApiClient.getUrl('Users/${uid}/PlayedItems/' + id) }))).then(() => 1)`);
  await viewport(390, 844);
  ok(await js(`matchMedia('(hover: none)').matches && matchMedia('(pointer: coarse)').matches && !matchMedia('(hover: hover)').matches`), 'touch emulation: hover is disabled and the primary pointer is coarse');
  await t.go(`#/franchise?id=${fr['Alpha Beta']}`);
  await js(`(() => { const s = document.querySelector('.foSeasonSelect'); s.value = [...s.options].find((o) => /Alpha Saga · Season 1/.test(o.textContent)).value; s.dispatchEvent(new Event('change', { bubbles: true })); return 1; })()`); await sleep(1000);
  const m = await js(`(() => { const rects = (e) => e.getBoundingClientRect(); const hit = (a, b) => !(a.right <= b.left || a.left >= b.right || a.bottom <= b.top || a.top >= b.bottom);
    const cards = [...document.querySelectorAll('.foEp')].map((e) => ({ badge: e.querySelector('.foBadge'), play: e.querySelector('.foEpPlay') }));
    return { overlap: cards.some((c) => c.badge && hit(rects(c.badge), rects(c.play))), visible: cards.every((c) => getComputedStyle(c.play).opacity === '1'), size: Math.min(...cards.map((c) => rects(c.play).width)), badges: cards.filter((c) => c.badge).length,
      pills: Math.min(...[...document.querySelectorAll('.foMode')].map((b) => rects(b).height)), play: rects(document.querySelector('.foPlayButton')).height, select: rects(document.querySelector('.foSeasonSelect')).height, scrollBar: getComputedStyle(document.querySelector('.foScrollBar')).display }; })()`);
  ok(m.badges > 0 && !m.overlap, `M3: on touch the always-visible play button never covers the watched mark (${m.badges} watched cards)`);
  ok(m.visible && m.size >= 44, `M3: the play button is visible without hover and ${Math.round(m.size)} px wide`);
  ok(m.pills >= 43.5 && m.play >= 43.5 && m.select >= 43.5, `L8: touch targets are at least 44 px (mode pills ${Math.round(m.pills)}, Play ${Math.round(m.play)}, season select ${Math.round(m.select)})`);
  ok(m.scrollBar === 'none', 'the arrow controls give way to touch scrolling');
  await shot('93r-03-touch-mobile');
  // M2: the vertical position survives a visit to an episode page
  await js(`(document.querySelector('.foApp').scrollTop = 520, 1)`); await sleep(300);
  const before = await js(`document.querySelector('.foApp').scrollTop`);
  await js(`(document.querySelector('.foEpLink').click(), 1)`); await sleep(1500);
  await js(`(history.back(), 1)`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'back', 30000); await sleep(2000);
  const after = await js(`document.querySelector('.foApp').scrollTop`);
  ok(before > 300 && Math.abs(after - before) < 12, `M2: the page's vertical position is restored after the content renders (${before} -> ${after})`);
  // and a fresh visit starts at the top
  await js(`(() => { const a = document.createElement('a'); a.href = '#/home'; document.body.append(a); a.click(); return 1; })()`); await sleep(700);
  await js(`(() => { const a = document.createElement('a'); a.href = '#/franchise?id=${fr['Alpha Beta']}'; document.body.append(a); a.click(); return 1; })()`); await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'fresh', 30000); await sleep(1500);
  ok((await js(`document.querySelector('.foApp').scrollTop`)) === 0, 'M2/L4: a fresh visit starts at the top');
  await shot('93r-04-mobile-hero');
  await js(`Promise.all(${q(watched)}.map((id) => ApiClient.ajax({ type: 'DELETE', url: ApiClient.getUrl('Users/${uid}/PlayedItems/' + id) }))).then(() => 1)`);
  const e = errors.filter((x) => !/favicon|ResizeObserver|net::ERR|Failed to load resource/i.test(x));
  ok(e.length === 0, `no console errors in the touch session (${e.slice(0, 3).join(' | ')})`);
}, { prefs: [['ui.primaryPointerCapabilities', 1], ['ui.allPointerCapabilities', 1]] });

// ================================================================== L2: a user who cannot see some episodes (blocked tag) pages a curated season without repeats or gaps
await session(base, resolve(out), async (env) => {
  const { js, waitFor, shot, sleep, errors, viewport } = env;
  const t = tools(env);
  const fr = Object.fromEntries((await t.plugin('Franchises', { limit: 100 })).Items.map((f) => [f.Name, f.Id]));
  ok(!!fr['Trim Franchise'], 'the limited user sees the Trim franchise');
  const views = await t.plugin(`Franchises/${fr['Trim Franchise']}/Views`); const v = views[0].Id;
  const secs = (await t.plugin(`Franchises/${fr['Trim Franchise']}/Views/${v}/Sections`, { presentation: 'flat' })).Items.filter((s) => s.Kind === 'Season');
  const s1 = secs[0];
  ok(s1.ItemCount === 4 && s1.EpisodeCount === 3 && secs[1].ItemCount === 4, `L2/L7: counts are the limited user's own (season 1: ${s1.ItemCount} entries, ${s1.EpisodeCount} episodes; hidden 1x4 and blocked 1x3, 1x6 are not counted)`);
  const expected = ['Trim 1x1', 'Trim 1x2', 'Trim Movie', 'Trim 1x5'];
  for (const size of [1, 2, 3, 50]) {
    const names = []; let start = 0; let total = 0;
    for (;;) { const page = await t.plugin(`Franchises/${fr['Trim Franchise']}/Views/${v}/Sections/${s1.NodeId}/Items`, { season: s1.SeasonNumber, startIndex: start, limit: size }); total = page.TotalRecordCount; names.push(...page.Items.map((i) => i.Name)); start += size; if (!page.Items.length || names.length >= total) { break; } }
    ok(JSON.stringify(names) === JSON.stringify(expected) && total === 4, `L2: pages of ${size} give exactly the visible entries, once each (${names})`);
  }
  await viewport(1400, 1000);
  await t.go(`#/franchise?id=${fr['Trim Franchise']}`);
  ok(JSON.stringify(await t.titles()) === JSON.stringify(expected), `the limited user's inline season shows only what they can see: ${await t.titles()}`);
  ok(/(?<!\d)7 episodes/.test(await js(`document.querySelector('#foMeta').textContent`)), `L7: and the hero counts 7 episodes for them: ${await js(`document.querySelector('#foMeta').textContent`)}`);
  const e = errors.filter((x) => !/favicon|ResizeObserver|net::ERR|Failed to load resource|40[34]/i.test(x));
  ok(e.length === 0, `no console errors for the limited user (${e.slice(0, 3).join(' | ')})`);
}, { user: 'limited' });

console.log(fails ? `${fails} FAILED` : 'ALL PASSED');
process.exit(fails ? 1 : 0);
