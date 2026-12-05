// Phase 9.2: phone-sized layout, touch drag, no horizontal overflow, target sizes. Usage: node phase92b.mjs <base> <outdir>
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
import { tools } from './lib92.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0; const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
await session(base, resolve(out), async (env) => {
  const { js, waitFor, shot, sleep, errors, viewport } = env; const t = tools(env, base);
  for (const [w, h, label] of [[390, 844, 'phone'], [820, 1180, 'tablet']]) {
    await viewport(w, h);
    await t.openEditor('Alpha Beta');
    const o = await t.overflow();
    ok(o.doc <= o.win + 1 && o.body <= o.win + 1, `${label} ${w}px: no horizontal overflow (document ${o.doc}, window ${o.win})`);
    const small = await js(`[...document.querySelectorAll('.foSeqBtn, .foHandle')].filter((b) => b.offsetParent && (b.getBoundingClientRect().width < 38 || b.getBoundingClientRect().height < 38)).length`);
    ok(small === 0, `${label}: every row button and handle is at least 38px square (${small} smaller)`);
    ok(await t.visible('.foOrderSel') && await t.visible('.foSeqRow'), `${label}: the order selector and the rows are visible`);
    await shot(`10-${label}-editor`);
    if (label === 'phone') {
      // touch drag: the handle reorders, the rest of the row still scrolls the page
      const first = await t.titles();
      await js(`([...document.querySelectorAll('.foSeqRow')].find((x) => x.dataset.title === 'Alpha Movie').scrollIntoView({ block: 'center' }), 1)`); await sleep(400);
      const hnd = await t.handleOf('Beta Movie'); const top = await t.rowRect('Alpha Saga');
      await t.drag(hnd, { x: top.x, y: top.top + 4 }, 'touch');
      await sleep(1200);
      const after = await t.titles();
      ok(after[0] === 'Beta Movie', `touch drag on the handle moves the entry (${first} -> ${after})`);
      await t.discard();
      // the same without dragging: the move button
      await js(`(([...document.querySelectorAll('[aria-label]')].find((e) => e.getAttribute('aria-label') === 'Move Alpha Saga down')).click(), 1)`);
      await t.waitTitles(['Alpha Movie', 'Alpha Saga', 'Beta Saga', 'Beta Movie']); ok(true, 'phone: the move buttons work without dragging');
      await shot('11-phone-unsaved');
      await t.discard();
      // picker and anchor dialog on a phone
      await js(`(document.querySelector('.foPickQ').scrollIntoView(), 1)`);
      await js(`(() => { const i = document.querySelector('.foPickQ'); i.value = 'Alpha'; i.dispatchEvent(new Event('input', { bubbles: true })); return 1; })()`);
      await waitFor(`document.querySelectorAll('.foPickRow').length > 0`, 'results', 10000); await sleep(600);
      const o2 = await t.overflow(); ok(o2.doc <= o2.win + 1, `phone: the picker with results has no horizontal overflow (${o2.doc} vs ${o2.win})`);
      await shot('12-phone-picker');
      await t.btnText('Clear', '.foPicker');
      await js(`(([...document.querySelectorAll('.foSeqRow')].find((x) => x.dataset.title === 'Alpha Movie').querySelector('[aria-label^="Place Alpha Movie"]')).click(), 1)`);
      await waitFor(`!!document.querySelector('.foAnchorBox .foAnchorSeason')`, 'anchor dialog', 10000); await sleep(500);
      await js(`(([...document.querySelectorAll('.foAnchorBox .foAnchorSeason')].find((b) => b.textContent.startsWith('Season 1'))).click(), 1)`);
      await waitFor(`!!document.querySelector('.foAnchorEpisodes .foAnchorPick')`, 'episodes');
      await js(`(([...document.querySelectorAll('.foAnchorBox .foAnchorPick')].find((b) => b.textContent.includes('Alpha 1x2'))).click(), 1)`);
      await waitFor(`document.querySelectorAll('.foContext li').length >= 3`, 'context'); await sleep(300);
      const box = await js(`(() => { const r = document.querySelector('.foAnchorBox').getBoundingClientRect(); return { l: r.left, r: r.right, w: innerWidth }; })()`);
      ok(box.l >= -1 && box.r <= box.w + 1, `phone: the anchor dialog fits the screen (${Math.round(box.l)}..${Math.round(box.r)} of ${box.w})`);
      await shot('13-phone-anchor'); await t.btnText('Cancel', '.foAnchorBox');
    }
  }
  console.log('errors:', JSON.stringify(errors.slice(0, 3)));
}, { prefs: [['dom.w3c_touch_events.enabled', 1], ['apz.allow_zooming', false]] });
console.log(fails ? `${fails} FAILED` : 'ALL PASSED'); process.exit(fails ? 1 : 0);
