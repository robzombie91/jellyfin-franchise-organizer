import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
await session(base, resolve(out), async ({ js, waitFor, sleep }) => {
  const views = await js(`ApiClient.getUserViews({}, ApiClient.getCurrentUserId()).then(r => Object.fromEntries(r.Items.map(x => [x.Name, x.Id])))`);
  const fr = (await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises'), dataType:'json'})`)).Items; const POK = fr.find((f) => f.Name === 'Pokémon').Id;
  // TV listing: sort key name
  await js(`(location.hash = '#/tv?topParentId=${views.Anime}&collectionType=tvshows', 1)`);
  await waitFor(`document.querySelectorAll('.page:not(.hide) .card[data-id]').length >= 1`, 'tv'); await sleep(2500);
  await js(`(document.querySelector('button[title="Sort"]').click(), 1)`); await sleep(600);
  await js(`([...document.querySelectorAll('[role=menuitem]')].find(e => e.textContent.trim() === 'Name').click(), 1)`); await sleep(2000);
  console.log('TV KEYS', JSON.stringify(await js(`Object.keys(localStorage).filter(k => / - /.test(k))`)));
  // theme variables and the plugin page colours
  console.log('ROOT VARS', JSON.stringify(await js(`(() => { const o = {}; for (const el of [document.documentElement, document.body]) { const cs = getComputedStyle(el); for (const p of cs) if (p.startsWith('--')) o[p] = cs.getPropertyValue(p).trim().slice(0, 40); } return o; })()`)));
  console.log('BODY', JSON.stringify(await js(`(() => { const cs = getComputedStyle(document.body); return { bg: cs.backgroundColor, color: cs.color, font: cs.fontFamily.slice(0, 60) }; })()`)));
  await js(`(location.hash = '#/franchise?id=${POK}', 1)`); await waitFor(`!!document.getElementById('foApp') && document.querySelectorAll('.foCard').length > 3`, 'franchise'); await sleep(2500);
  console.log('PLUGIN COLORS', JSON.stringify(await js(`(() => { const a = getComputedStyle(document.getElementById('foApp')), b = getComputedStyle(document.body); const btn = document.querySelector('#foApp .emby-button, #foApp button'); return { appBg: a.backgroundColor, appColor: a.color, bodyBg: b.backgroundColor, btnBg: btn && getComputedStyle(btn).backgroundColor, foBgVar: a.getPropertyValue('--fo-bg') }; })()`)));
  console.log('ICONS', JSON.stringify(await js(`(() => { const els = [...document.querySelectorAll('#foApp .material-icons, #foApp [class*=icon], #foApp svg, #foApp .foPlay')]; return { count: els.length, sample: els.slice(0, 6).map(e => ({ tag: e.tagName, cls: String(e.className.baseVal ?? e.className).slice(0, 50), text: (e.textContent || '').trim().slice(0, 12), font: getComputedStyle(e).fontFamily.slice(0, 40) })) , materialFont: [...document.fonts].map(f => f.family + ':' + f.status).filter(x => /icon/i.test(x)) }; })()`)));
  // episode and season API shapes needed by the inline browser
  const sid = (await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises/${POK}/Sources'), dataType:'json'})`)).Items.find((s) => s.Item.Type === 'Series');
  const seasons = await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises/${POK}/Sources/${sid.SourceId}/Seasons'), dataType:'json'})`);
  console.log('SEASON SHAPE', JSON.stringify(Object.keys(seasons)), JSON.stringify(Object.keys(seasons.Items[0])), JSON.stringify(Object.keys(seasons.Items[0].Item || {}).slice(0, 40)));
  const s0 = seasons.Items[0];
  const eps = await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises/${POK}/Sources/${sid.SourceId}/Seasons/${s0.Item?.Id || s0.SeasonId}/Episodes'), dataType:'json'})`);
  const e0 = eps.Items[0]; console.log('EPISODE SHAPE', JSON.stringify(Object.keys(e0)), JSON.stringify(Object.keys(e0.Item || e0)).slice(0, 600), JSON.stringify(e0.Item?.UserData || e0.UserData), JSON.stringify(e0.Item?.ImageTags || e0.ImageTags));
  const sec = await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Franchises/${POK}/Views/${(await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${POK}'), dataType:'json'})`)).Views[0].Id}/Sections'), dataType:'json'})`);
  console.log('SECTIONS', JSON.stringify(Object.keys(sec)), JSON.stringify(Object.keys(sec.Items[0])), sec.Items.length);
});
