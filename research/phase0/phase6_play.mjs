// Playback from the unified browser. Headless Firefox cannot decode Jellyfin's HLS stream in this environment (the
// native Play button fails identically: "HLS Error ... internalException"), so what is verified is the part this plugin
// owns: the browser's own session is told to play the ORIGINAL item (with the following timeline entries queued and the
// resume position), the server reports it as now playing, and progress stored on the original item shows in the browser.
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out, fid] = process.argv.slice(2);
let fails = 0; const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) fails++; };
await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep }) => {
  const rows = () => waitFor(`document.querySelectorAll('.foRow').length > 5`, 'rows');
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`); await rows();
  await js(`(() => { window.__cmd = []; const o = ApiClient.sendPlayCommand.bind(ApiClient); ApiClient.sendPlayCommand = (s, b) => { window.__cmd.push(b); return o(s, b); }; return 1; })()`);
  const href = await js(`(() => { const r = [...document.querySelectorAll('.foRow')].find(x => /S1:E4/.test(x.textContent)); const h = r.querySelector('.foName').getAttribute('href'); r.querySelector('.foPlay').click(); return h; })()`);
  const id = /id=([0-9a-f]{32})/.exec(href)[1];
  await waitFor(`ApiClient.getSessions({DeviceId: ApiClient.deviceId()}).then(s => s[0]?.NowPlayingItem?.Id?.replace(/-/g,'') === '${id}')`, 'server now-playing');
  ok(true, 'server reports the original item as now playing');
  const cmd = (await js(`window.__cmd`))[0];
  ok(cmd.ItemIds.split(',')[0] === id && cmd.ItemIds.split(',').length > 1, 'original id first, following timeline entries queued (' + cmd.ItemIds.split(',').length + ')');
  await shot('p6-playing');
  // resume position stored on the original item through Jellyfin's own user-data API
  await js(`(async () => { const u = ApiClient.getCurrentUserId(); await ApiClient.ajax({type:'DELETE', url: ApiClient.getUrl('Users/' + u + '/PlayedItems/${id}')}).catch(() => 0); const item = await ApiClient.getItem(u, '${id}');
    await ApiClient.ajax({type:'POST', url: ApiClient.getUrl('UserItems/${id}/UserData'), data: JSON.stringify({PlaybackPositionTicks: Math.floor(item.RunTimeTicks/3), Played:false}), contentType:'application/json'}); return 1; })()`);
  await navigate(`${base}/web/#/home`); await sleep(1000);
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`); await rows();
  ok(await js(`!![...document.querySelectorAll('.foRow')].find(x => /S1:E4/.test(x.textContent))?.querySelector('.foProgress')`), 'resume bar appears for the original item');
  await js(`(() => { window.__cmd = []; [...document.querySelectorAll('.foRow')].find(x => /S1:E4/.test(x.textContent)).querySelector('.foPlay').click(); return 1; })()`); await sleep(1500);
  const resume = (await js(`window.__cmd`))[0];
  ok(resume && resume.StartPositionTicks > 0, 'resume starts at the stored position (' + (resume && resume.StartPositionTicks) + ')');
  // mark watched natively, check the tick
  await js(`ApiClient.ajax({type:'POST', url: ApiClient.getUrl('Users/' + ApiClient.getCurrentUserId() + '/PlayedItems/${id}')}).then(() => 1)`);
  await navigate(`${base}/web/#/home`); await sleep(800); await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`); await rows();
  ok(await js(`!![...document.querySelectorAll('.foRow')].find(x => /S1:E4/.test(x.textContent))?.querySelector('.foPlayed')`), 'watched state shows after Jellyfin marks it played');
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED'); process.exit(fails ? 1 : 0);
