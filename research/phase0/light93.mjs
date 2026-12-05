// Phase 9.3: franchise page and episode browser in Jellyfin's real light theme (switched through its preferences page, restored to dark afterwards).
import { resolve } from 'node:path';
import { session } from './bidi.mjs';
const [base, out] = process.argv.slice(2);
let fails = 0; const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) fails++; };
await session(base, resolve(out), async ({ js, waitFor, shot, navigate, sleep, errors, viewport }) => {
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
  const lum = (c) => { const m = c.match(/[\d.]+/g).map(Number); const f = (v) => { v /= 255; return v <= .03928 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4; }; return .2126 * f(m[0]) + .7152 * f(m[1]) + .0722 * f(m[2]); };
  const ratio = (a, b) => { const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p); return (x + .05) / (y + .05); };
  try {
    const sheet = await useTheme('light');
    ok(sheet.includes('themes/light/'), `real light theme active (${sheet})`);
    const fr = Object.fromEntries((await js(`ApiClient.ajax({type:'GET', url: ApiClient.getUrl('FranchiseOrganizer/Admin/Franchises'), dataType:'json'})`)).Items.map((f) => [f.Name, f.Id]));
    await viewport(1400, 1000);
    await js(`(location.hash = '#/franchise?id=${fr['Alpha Beta']}', 1)`);
    await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'page', 40000); await sleep(1500);
    const sel = (q, p) => js(`getComputedStyle(document.querySelector(${JSON.stringify(q)})).${p}`);
    const pageBg = await js(`getComputedStyle(document.querySelector('.foApp')).backgroundColor`);
    ok(lum(pageBg) > .5, `franchise page background is light (${pageBg})`);
    for (const [q, label] of [['.foEpTitle', 'episode title'], ['.foSectionTitle', 'section heading'], ['.foChip:not([aria-selected=true])', 'season chip'], ['.foMode:not(.foOn)', 'mode button'], ['.foEpNum', 'episode number']]) {
      const col = await sel(q, 'color'); const bgc = await js(`(() => { let n = document.querySelector(${JSON.stringify(q)}); while (n) { const c = getComputedStyle(n).backgroundColor; const m = c.match(/[\\d.]+/g).map(Number); if (m.length === 3 || m[3] > .6) return c; n = n.parentElement; } return 'rgb(255,255,255)'; })()`);
      const r = ratio(col, bgc); ok(r >= 3, `${label} contrast ${r.toFixed(2)} (${col} on ${bgc})`);
    }
    await shot('93-10-light-desktop');
    await viewport(390, 844); await sleep(800); await shot('93-11-light-mobile');
    // From initial navigation at the phone width (a full page load there, not a resize afterwards): the light theme, the hero backdrop and the layout.
    await viewport(390, 844);
    await navigate(`${base}/web/#/franchise?id=${fr['Alpha Beta']}`);
    await waitFor(`!!document.querySelector('.foBrowser .foEp')`, 'mobile page after a fresh load', 60000); await sleep(2000);
    ok((await js(`[...document.querySelectorAll('link[rel=stylesheet]')].some((l) => /themes\\/light\\//.test(l.href))`)) && lum(await js(`getComputedStyle(document.querySelector('.foApp')).backgroundColor`)) > .5, 'mobile, fresh load: the real light theme is applied');
    ok(await js(`window.innerWidth <= 400`), `the viewport really is phone width (${await js(`window.innerWidth`)})`);
    const ov = await js(`(() => { const app = document.querySelector('.foApp'); const bad = []; for (const e of app.querySelectorAll('*')) { const r = e.getBoundingClientRect(); if (r.width > 0 && r.right > window.innerWidth + 1 && !e.closest('.foEpRow') && !e.closest('.foChips')) { bad.push(e.className || e.tagName); } } return { scroll: app.scrollWidth - app.clientWidth, bad: [...new Set(bad)].slice(0, 4) }; })()`);
    ok(ov.scroll <= 1 && ov.bad.length === 0, `mobile light: no horizontal overflow outside the episode row ${JSON.stringify(ov)}`);
    for (const [q, label] of [['.foItemName', 'franchise title'], ['.foMeta', 'meta line'], ['.foOverview', 'overview'], ['.foNextLabel', 'Next up label'], ['.foEpTitle', 'episode title'], ['.foSeasonSelect', 'season select']]) {
      const col = await sel(q, 'color');
      const bgc = await js(`(() => { let n = document.querySelector(${JSON.stringify(q)}); while (n) { const c = getComputedStyle(n).backgroundColor; const m = c.match(/[\\d.]+/g).map(Number); if (m.length === 3 || m[3] > .6) return c; n = n.parentElement; } return 'rgb(242,242,242)'; })()`);
      const r = ratio(col, bgc); ok(r >= 4.5, `mobile light: ${label} contrast ${r.toFixed(2)} (${col} on ${bgc})`);
    }
    await shot('93r-05-light-mobile-initial');
  } finally { await useTheme('dark'); }
  const e = errors.filter((x) => !/favicon|ResizeObserver|net::ERR|Failed to load resource/i.test(x));
  ok(e.length === 0, `no console errors (${e.slice(0, 3).join(' | ')})`);
});
console.log(fails ? `${fails} FAILED` : 'ALL PASSED'); process.exit(fails ? 1 : 0);
