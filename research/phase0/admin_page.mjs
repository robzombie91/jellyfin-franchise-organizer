// Browser check of the dashboard page. Needs at least one franchise. It runs cleanup and resume.
// Usage: node admin_page.mjs <jellyfin-url> <output-dir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';

const [base, outArg] = process.argv.slice(2);
let failed = 0;
const check = (name, ok, detail = '') => { failed += !ok; console.log(ok ? 'PASS' : 'FAIL', name, ok ? '' : detail); };

await session(base, resolve(outArg), async ({ js, waitFor, shot, navigate, errors }) => {
  const evil = '<img src=x onerror="window.__xss=1">';
  const created = await js(`ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('Items', { Recursive: true, IncludeItemTypes: 'Series', Limit: 1 }), dataType: 'json' })
    .then(r => ApiClient.ajax({ type: 'POST', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises'), contentType: 'application/json', dataType: 'json',
      data: JSON.stringify({ Name: ${JSON.stringify(evil)}, SeriesIds: [r.Items[0].Id] }) })).then(r => r.Franchise.Id)`);

  await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
  const page = '#franchiseOrganizerPage';
  const text = id => js(`document.querySelector('${page} #${id}').textContent`);
  const click = id => js(`(document.querySelector('${page} #${id}').click(), true)`);
  const message = (id, pattern) => waitFor(`${pattern}.test(document.querySelector('${page} #foMessage').textContent)`, id);

  await waitFor(`!!document.querySelector('${page} #foSummary')?.textContent`, 'summary');
  await click('foReconcile');
  await message('reconcile', '/^Reconciled\\./');
  check('reconcile button', (await text('foSummary')).startsWith('Last reconciled'), await text('foSummary'));
  const list = await text('foList');
  check('franchise states listed', list.includes('InSync'), list.slice(0, 300));
  check('names are shown as text', list.includes(evil) && await js(`!window.__xss && !document.querySelector('${page} #foList img')`), list.slice(0, 300));
  await shot('admin');

  await js(`(window.__saved = [], HTMLAnchorElement.prototype.click = function () { window.__saved.push(this.download); }, true)`);
  await click('foExport');
  await message('export', '/^Export downloaded/');
  check('export button', await js(`window.__saved.includes('franchise-organizer-export.json')`));

  await js(`ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Export'), dataType: 'text' }).then(t => {
    const data = new DataTransfer(); data.items.add(new File([t], 'e.json'));
    const input = document.querySelector('${page} #foImport'); input.files = data.files; input.dispatchEvent(new Event('change')); return true; })`);
  await message('import', '/^Restored 0, skipped/');
  check('import button', true);

  await js(`(window.confirm = () => false, true)`);
  await click('foCleanup');
  check('declined cleanup does nothing', !(await text('foSummary')).includes('suspended'));
  await js(`(window.confirm = () => true, true)`);
  await click('foCleanup');
  await message('cleanup', '/Removed/');
  await waitFor(`document.querySelector('${page} #foSummary').textContent.includes('suspended')`, 'suspended');
  check('cleanup button', true);
  await click('foResume');
  await message('resume', '/^Resumed/');
  await waitFor(`!document.querySelector('${page} #foSummary').textContent.includes('suspended')`, 'resumed');
  check('resume button', true);

  await js(`ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${created}'), dataType: 'json' })
    .then(f => fetch(ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises/${created}', { deleteCollection: true }),
      { method: 'DELETE', headers: { 'If-Match': f.ETag, Authorization: 'MediaBrowser Token="' + ApiClient.accessToken() + '"' } })).then(r => r.status)`)
    .then(code => check('test franchise removed', code === 204, code));
  check('no console errors', errors.length === 0, JSON.stringify(errors.slice(0, 5)));
});
process.exit(failed ? 1 : 0);
