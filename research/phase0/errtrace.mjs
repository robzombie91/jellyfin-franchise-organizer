// Narrow investigation: capture the stack of the console ReferenceError during Play (isolated instance only).
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out, fid] = process.argv.slice(2);
await session(base, resolve(out), async ({ js, waitFor, navigate, sleep }) => {
  await navigate(`${base}/web/#/home`); await sleep(800);
  await js(`(() => { window.__errs = []; window.addEventListener('error', (e) => window.__errs.push({ t: 'error', m: e.message, f: e.filename, l: e.lineno, s: e.error && e.error.stack })); window.addEventListener('unhandledrejection', (e) => window.__errs.push({ t: 'rej', m: String(e.reason), s: e.reason && e.reason.stack })); const oe = console.error; console.error = (...a) => { window.__errs.push({ t: 'console', a: a.map((x) => (x && x.stack) || String(x)), s: new Error().stack }); oe(...a); }; return 1; })()`);
  await navigate(`${base}/web/#/franchise?id=${fid}&mode=manual`);
  await waitFor(`document.querySelectorAll('.foRow').length > 5`, 'rows');
  await js(`(() => { document.querySelector('.foRow .foPlay').click(); return 1; })()`);
  await sleep(6000);
  console.log(JSON.stringify(await js(`window.__errs`), null, 1));
  // control: the native Play button on a native episode page, same headless browser
  const ep = await js(`ApiClient.getItems(ApiClient.getCurrentUserId(), {Recursive: true, IncludeItemTypes: 'Episode', Limit: 1}).then(r => r.Items[0].Id)`);
  await js(`(window.__errs.length = 0, 1)`);
  await navigate(`${base}/web/#/details?id=${ep}`); await sleep(2500);
  await js(`(() => { const b = document.querySelector('.btnPlay, .mainDetailButtons .btnPlay'); b && b.click(); return !!b; })()`);
  await sleep(6000);
  console.log('NATIVE CONTROL', JSON.stringify(await js(`window.__errs`), null, 1));
});
