// Phase 9.2 performance: editor open, search, preview, DOM size, request counts, for the large and unusual fixtures. Writes screens92/perf.json.
import { resolve } from 'node:path';
import { writeFileSync } from 'node:fs';
import { session } from './bidi.mjs';
import { tools } from './lib92.mjs';
const [base, out] = process.argv.slice(2);
const res = {};
await session(base, resolve(out), async (env) => {
  const { js, waitFor, sleep } = env; const t = tools(env, base);
  await js(`(location.hash = '#/home', 1)`); await sleep(1500);
  await env.navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`); await waitFor(`!!document.querySelector('.foWsShell .foWsItem')`, 'workspace', 40000);
  await js(`(window.__reqs = 0, (() => { const o = XMLHttpRequest.prototype.open; XMLHttpRequest.prototype.open = function () { window.__reqs++; return o.apply(this, arguments); }; const f = window.fetch; window.fetch = function () { window.__reqs++; return f.apply(this, arguments); }; })(), 1)`);
  // runs `action` in the page and returns the milliseconds until `cond` holds (10 ms polling, performance.now)
  const timed = (action, cond, limit = 30000) => js(`new Promise((res) => { const t0 = performance.now(); (${action})(); const tick = () => { if (${cond}) { res(Math.round(performance.now() - t0)); } else if (performance.now() - t0 > ${limit}) { res(-1); } else { setTimeout(tick, 10); } }; tick(); })`);
  for (const name of ['Alpha Beta', 'Marathon Franchise', 'Pokémon', 'Year Franchise', 'Solo Films']) {
    await js(`(window.__reqs = 0, 1)`);
    await js(`(([...document.querySelectorAll('.foWsItem')].find((e) => e.textContent.includes(${JSON.stringify(name)}))).click(), 1)`);
    await waitFor(`document.querySelector('.foWsHead h2')?.textContent.includes(${JSON.stringify(name)})`, 'selected'); await sleep(700);
    // open: switch to another tab and back so the editor is built from a warm franchise (the page itself is loaded already)
    await t.click('#foWsTab-overview'); await sleep(300); await js(`(window.__reqs = 0, 1)`);
    const open = await timed(`() => document.querySelector('#foWsTab-orders').click()`, `!!document.querySelector('.foOrders .foSeqRow, .foOrders .foSeqEmpty')`);
    await sleep(800);
    const dom = await js(`document.querySelectorAll('.foOrders *').length`);
    const rows = await js(`document.querySelectorAll('.foOrders .foSeqRow').length`);
    const reqsOpen = await js(`window.__reqs`);
    await js(`(window.__reqs = 0, 1)`);
    const search = await timed(`() => { const i = document.querySelector('.foPickQ'); i.value = 'a'; i.dispatchEvent(new Event('input', { bubbles: true })); }`, `document.querySelectorAll('.foPickRow').length > 0`);
    await sleep(600); const reqsSearch = await js(`window.__reqs`); const results = await js(`document.querySelectorAll('.foPickRow').length`);
    await t.btnText('Clear', '.foPicker'); await sleep(300);
    let step = null;
    if (rows > 1) {
      await js(`(window.__reqs = 0, 1)`);
      const ms = await timed(`() => document.querySelector('.foSeqRow [aria-label^="Move "][aria-label$=" down"]:not([disabled])').click()`, `getComputedStyle(document.querySelector('.foOrdersBar')).display !== 'none' && !!document.querySelector('.foOrdersBar .foWsChip')`);
      await sleep(600); step = { ms, requests: await js(`window.__reqs`) };
    }
    await js(`(window.__reqs = 0, 1)`);
    const tl = await timed(`() => { const d = document.querySelector('.foOrders details'); d.open = true; d.dispatchEvent(new Event('toggle')); }`, `document.querySelectorAll('.foTlList li.foTl').length > 0`);
    const tlRows = await js(`document.querySelectorAll('.foTlList li.foTl').length`); const reqsTl = await js(`window.__reqs`);
    if (step) { await t.discard(); }
    await js(`(document.querySelector('.foOrders details').open = false, 1)`);
    res[name] = { openMs: open, domNodes: dom, rowsShown: rows, requestsOnOpen: reqsOpen, searchMs: search, searchResults: results, requestsPerSearch: reqsSearch, draftStepMs: step?.ms ?? null, draftStepRequests: step?.requests ?? null, timelinePreviewMs: tl, timelineRowsFirstPage: tlRows, timelineRequests: reqsTl };
    console.log(name, JSON.stringify(res[name]));
  }
});
writeFileSync(resolve(out, 'perf.json'), JSON.stringify(res, null, 2));
