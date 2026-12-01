// Browser check of the dashboard "Library scan required" notice.
// Usage: node notice.mjs <jellyfin-url> <shown|hidden> <output-dir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';

const [base, expected, outArg] = process.argv.slice(2);
let failed = 0;
const check = (name, ok, detail = '') => { failed += !ok; console.log(ok ? 'PASS' : 'FAIL', 'dashboard', name, ok ? '' : detail); };

await session(base, resolve(outArg), async ({ js, waitFor, shot, navigate, errors }) => {
  await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
  const page = '#franchiseOrganizerPage';
  await waitFor(`!!document.querySelector('${page} #foSummary')?.textContent`, 'summary');
  const state = await js(`(() => { const n = document.querySelector('${page} #foScanNotice');
    return { visible: !n.hidden && n.offsetParent !== null, text: n.innerText, link: n.querySelector('a')?.getAttribute('href'),
             list: document.querySelector('${page} #foList').innerText }; })()`);
  await shot(`notice-${expected}`);
  if (expected === 'shown') {
    check('notice visible with instructions', state.visible && /Library scan required/i.test(state.text)
      && state.text.includes('Scan All Libraries') && state.text.includes('First'), JSON.stringify(state));
    check('franchise not listed as InSync', state.list.includes('Library scan required') && !state.list.includes('InSync'), state.list);
    await js(`(document.querySelector('${page} #foScanNotice a').click(), true)`);
    await waitFor(`location.hash.startsWith('#/dashboard/libraries') && document.body.innerText.includes('Scan All Libraries')`, 'libraries page');
    check('link opens the Libraries page with the scan action', true);
  } else {
    check('notice cleared', !state.visible && state.list.includes('InSync'), JSON.stringify(state));
  }
  check('no console errors', errors.length === 0, JSON.stringify(errors.slice(0, 5)));
});
process.exit(failed ? 1 : 0);
