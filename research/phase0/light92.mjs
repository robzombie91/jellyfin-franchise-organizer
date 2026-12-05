// Phase 9.2: the editor, picker, anchor dialog and saved-view controls in Jellyfin's real light theme (switched through its preferences page, restored to dark).
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
import { tools } from './lib92.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0; const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) { fails++; } };
const lum = (c) => { const m = c.match(/[\d.]+/g).map(Number); const f = (v) => { v /= 255; return v <= .03928 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4; }; return .2126 * f(m[0]) + .7152 * f(m[1]) + .0722 * f(m[2]); };
const ratio = (a, b) => { const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p); return (x + .05) / (y + .05); };
await session(base, resolve(out), async (env) => {
  const { js, waitFor, shot, sleep, errors, viewport, navigate } = env; const t = tools(env, base);
  const useTheme = async (name) => {
    await js(`(location.hash = '#/mypreferencesdisplay?userId=' + ApiClient.getCurrentUserId(), 1)`); await sleep(3500);
    for (const field of ['theme', 'dashboardTheme']) {
      await js(`document.querySelector('#mui-component-select-${field}').dispatchEvent(new MouseEvent('mousedown', { bubbles: true, button: 0 }))`); await sleep(400);
      await js(`(document.querySelector('li[data-value="${name}"]').click(), 1)`); await sleep(400);
    }
    await js(`([...document.querySelectorAll('button')].find((b) => b.textContent.trim() === 'Save').click(), 1)`); await sleep(2000);
    await js(`(location.reload(), 1)`); await sleep(6000);
    return js(`[...document.querySelectorAll('link[rel=stylesheet]')].map((l) => l.href).filter((h) => /themes\\//.test(h)).join(' ')`);
  };
  const colours = (sel) => js(`(() => { const e = document.querySelector(${JSON.stringify(sel)}); if (!e) { return null; } const fg = getComputedStyle(e).color; let n = e, bg = 'rgba(0, 0, 0, 0)'; while (n) { const c = getComputedStyle(n).backgroundColor; const m = c.match(/[\\d.]+/g); if (m && (m.length < 4 || Number(m[3]) > .9)) { bg = c; break; } n = n.parentElement; } return { fg, bg }; })()`);
  try {
    const sheet = await useTheme('light'); ok(sheet.includes('themes/light/'), `real light theme active (${sheet})`);
    await viewport(1400, 1300);
    await t.openEditor('Alpha Beta'); await sleep(800);
    await js(`(([...document.querySelectorAll('[aria-label]')].find((e) => e.getAttribute('aria-label') === 'Move Alpha Saga down')).click(), 1)`); await t.waitTitles(['Alpha Movie', 'Alpha Saga', 'Beta Saga', 'Beta Movie']);
    await js(`(() => { const i = document.querySelector('.foPickQ'); i.value = 'Alpha'; i.dispatchEvent(new Event('input', { bubbles: true })); return 1; })()`); await waitFor(`document.querySelectorAll('.foPickRow').length > 0`, 'results', 10000); await sleep(500);
    for (const [sel, label, min] of [['.foSeqRow .foSeqText b', 'entry title', 4.5], ['.foSeqRow .foSeqText small', 'entry subtitle', 3], ['.foSeqChips .foWsChip', 'chip', 3], ['.foSeqBar .foBtn', 'toolbar button', 3], ['.foSeqBar .foInput', 'order selector', 4.5], ['.foOrdersBar .foWsChip', 'unsaved chip', 3], ['.foPickQ', 'search box', 4.5], ['.foPickRow b', 'result title', 4.5], ['.foPickRow small', 'result detail', 3], ['.foSeqHelp', 'help text', 3]]) {
      const c = await colours(sel); if (!c) { ok(false, `${label}: not found`); continue; }
      const r = ratio(c.fg, c.bg); ok(r >= min, `${label}: contrast ${r.toFixed(1)}:1 (${c.fg} on ${c.bg})`);
    }
    await shot('20-light-editor');
    await js(`(([...document.querySelectorAll('.foSeqRow')].find((x) => x.dataset.title === 'Alpha Movie').querySelector('[aria-label^="Place Alpha Movie"]')).click(), 1)`);
    await waitFor(`!!document.querySelector('.foAnchorBox .foAnchorSeason')`, 'anchor dialog', 10000); await sleep(400);
    await js(`(([...document.querySelectorAll('.foAnchorBox .foAnchorSeason')].find((b) => b.textContent.startsWith('Season 1'))).click(), 1)`); await waitFor(`!!document.querySelector('.foAnchorEpisodes .foAnchorPick')`, 'eps');
    await js(`(([...document.querySelectorAll('.foAnchorBox .foAnchorPick')].find((b) => b.textContent.includes('Alpha 1x2'))).click(), 1)`); await waitFor(`document.querySelectorAll('.foContext li').length >= 3`, 'ctx');
    for (const [sel, label, min] of [['.foAnchorBox h3', 'dialog title', 4.5], ['.foAnchorEpisodes .foAnchorPick', 'episode choice', 4.5], ['.foContextInserted b', 'inserted item', 4.5], ['.foAnchorBox .foHint', 'dialog hint', 3]]) {
      const c = await colours(sel); const r = ratio(c.fg, c.bg); ok(r >= min, `${label}: contrast ${r.toFixed(1)}:1 (${c.fg} on ${c.bg})`);
    }
    await shot('21-light-anchor'); await t.btnText('Cancel', '.foAnchorBox'); await t.discard();
    // saved-view controls on the franchise page
    const id = (await t.api('GET', 'Admin/Franchises')).Items.find((f) => f.Name === 'Alpha Beta').Id;
    await t.api('PUT', `Preferences/${id}`, { Mode: 'manual', IfRev: (await t.api('GET', `Preferences/${id}`)).Rev });
    await js(`(location.hash = '#/home', 1)`); await sleep(1000); await navigate(`${base}/web/#/franchise?id=${id}`); await waitFor(`!!document.querySelector('.foReset')`, 'reset control', 40000); await sleep(1500);
    const rc = await colours('.foReset'); ok(ratio(rc.fg, rc.bg) >= 3, `"Reset saved view": contrast ${ratio(rc.fg, rc.bg).toFixed(1)}:1 (${rc.fg} on ${rc.bg})`);
    await shot('22-light-saved-view'); await t.api('DELETE', `Preferences/${id}?ifRev=${(await t.api('GET', `Preferences/${id}`)).Rev}`);
  } finally {
    const back = await useTheme('dark'); ok(back.includes('themes/dark/'), `dark theme restored (${back})`);
  }
  console.log('errors:', JSON.stringify(errors.filter((e) => !/favicon/.test(JSON.stringify(e))).slice(0, 3)));
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED'); process.exit(fails ? 1 : 0);
