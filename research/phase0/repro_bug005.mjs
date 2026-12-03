// Phase 7.6 BUG-005: does the rendered franchise page show the movie in every "Show as" mode? Usage: node repro_bug005.mjs <base> <outdir> <franchiseId> <title>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out, fid, title] = process.argv.slice(2);
await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep }) => {
  const find = (sel) => js(`[...document.querySelectorAll('${sel}')].map((e) => e.textContent.replace(/\\s+/g, ' ').trim()).filter((t) => t.includes(${JSON.stringify(title)})).length`);
  for (const mode of ['flat', 'grouped', 'manual', 'chronological']) {
    await navigate(`${base}/web/#/home`); await sleep(500);
    await navigate(`${base}/web/#/franchise?id=${fid}&mode=${mode}`);
    await waitFor(`document.querySelectorAll('.foCard,.foRow').length > 2`, 'content'); await sleep(1500);
    let rows = await js(`document.querySelectorAll('.foRow').length`), presses = 0;
    for (let i = 0; i < 40; i++) { const c = await js(`(() => { const b = document.querySelector('.foApp .foMore'); if (b && /Load more/.test(b.textContent)) { b.click(); return true; } return false; })()`); if (!c) { break; } presses++; await sleep(500); }
    const total = await js(`document.querySelectorAll('.foRow').length`);
    console.log(mode.padEnd(14), 'cards', await js(`document.querySelectorAll('.foCard').length`), 'rows before', rows, 'rows after', total, 'Load-more presses', presses, '| matching rows', await find('.foRow'), '| matching cards', await find('.foCard'));
    await shot(`bug005-${mode}`);
  }
});
