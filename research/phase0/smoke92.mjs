// Quick look at the new editor: opens the workspace, selects a franchise, opens Viewing orders and reports errors + the first rows.
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out, name = 'Alpha Beta'] = process.argv.slice(2);
await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors, viewport }) => {
  await viewport(1400, 1100);
  await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
  await waitFor(`!!document.querySelector('.foWsShell .foWsItem')`, 'workspace', 40000);
  await js(`(([...document.querySelectorAll('.foWsItem')].find((e) => e.textContent.includes(${JSON.stringify(name)}))).click(), 1)`);
  await sleep(1500);
  await js(`(document.querySelector('#foWsTab-orders').click(), 1)`);
  await waitFor(`!!document.querySelector('.foOrders .foSeqRow')`, 'editor rows', 20000);
  await sleep(1500);
  console.log(JSON.stringify(await js(`({ rows: document.querySelectorAll('.foSeqRow').length, titles: [...document.querySelectorAll('.foSeqRow > .foSeqMain .foSeqText b')].map((b) => b.textContent), chips: [...document.querySelectorAll('.foSeqChips .foWsChip')].map((c) => c.textContent).slice(0, 12) })`)));
  await shot('smoke');
  console.log('errors', JSON.stringify(errors.slice(0, 6)));
});
