import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
await session(base, resolve(out), async ({ js }) => {
  const get = (p) => js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/${p}'), dataType:'json'})`);
  const POK = (await get('Admin/Franchises')).Items.find((f) => f.Name === 'Pokémon').Id;
  const V = (await get(`Admin/Franchises/${POK}`)).Views[0].Id;
  const src = (await get(`Franchises/${POK}/Sources`)).Items.find((s) => s.Item.Type === 'Series');
  const seasons = await get(`Franchises/${POK}/Sources/${src.SourceId}/Seasons`);
  const eps = await get(`Franchises/${POK}/Sources/${src.SourceId}/Seasons/${seasons.Items[0].Id}/Episodes`);
  const e0 = eps.Items[0];
  console.log('EPISODE', JSON.stringify(Object.keys(e0)), 'total', eps.TotalRecordCount, JSON.stringify(e0.UserData), JSON.stringify(e0.ImageTags), e0.ParentIndexNumber, e0.IndexNumber, e0.RunTimeTicks);
  const sec = await get(`Franchises/${POK}/Views/${V}/Sections`);
  console.log('SECTIONS', JSON.stringify(Object.keys(sec)), sec.Items.length, JSON.stringify(Object.keys(sec.Items[0])), JSON.stringify(sec.Items.slice(0, 2)).slice(0, 500));
  console.log('PALETTE', JSON.stringify(await js(`(() => { const cs = getComputedStyle(document.documentElement), o = {}; for (const k of ['--jf-palette-primary-main','--jf-palette-background-default','--jf-palette-background-paper','--jf-palette-text-primary','--jf-palette-text-secondary','--jf-palette-divider','--jf-palette-action-hover','--jf-palette-error-main']) o[k] = cs.getPropertyValue(k).trim(); return o; })()`)));
});
