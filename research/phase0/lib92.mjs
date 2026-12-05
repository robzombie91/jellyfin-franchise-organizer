// Helpers shared by the Phase 9.2 browser scripts (mobile, themes, performance).
export function tools(env, base) {
  const { js, waitFor, navigate, sleep, send, context } = env;
  const q = JSON.stringify;
  const t = {};
  t.api = (method, path, body, etag) => js(`ApiClient.ajax({ type: ${q(method)}, url: ApiClient.getUrl(${q('FranchiseOrganizer/' + path)}), dataType: 'text', contentType: 'application/json', headers: ${etag ? q({ 'If-Match': etag }) : 'undefined'}, data: ${body === undefined ? 'undefined' : q(JSON.stringify(body))} }).then((x) => x ? JSON.parse(x) : null)`);
  t.titles = () => js(`[...document.querySelectorAll('.foOrders .foSeqList[data-list=""] > .foSeqRow > .foSeqMain .foSeqText b')].map((b) => b.textContent)`);
  t.waitTitles = (a) => waitFor(`JSON.stringify([...document.querySelectorAll('.foOrders .foSeqList[data-list=""] > .foSeqRow > .foSeqMain .foSeqText b')].map((b) => b.textContent)) === ${q(JSON.stringify(a))}`, `order ${a}`, 10000);
  t.visible = (sel) => js(`(() => { const e = document.querySelector(${q(sel)}); return !!e && e.offsetParent !== null && getComputedStyle(e).display !== 'none'; })()`);
  t.click = (sel) => js(`(document.querySelector(${q(sel)}).click(), 1)`);
  t.btnText = (txt, root = 'body') => js(`(([...document.querySelectorAll(${q(root + ' button')})].find((b) => b.textContent.trim().endsWith(${q(txt)}) && !b.disabled)).click(), 1)`);
  t.openEditor = async (name) => {
    await js(`(location.hash = '#/home', 1)`); await sleep(1200);
    await navigate(`${base}/web/#/configurationpage?name=FranchiseOrganizer`);
    await waitFor(`!!document.querySelector('.foWsShell .foWsItem')`, 'workspace', 40000);
    if (await js(`!!document.querySelector('.foWsMobile') && getComputedStyle(document.querySelector('.foWsMobile')).display !== 'none'`)) { await t.click('.foWsMobile'); await sleep(300); }
    await js(`(([...document.querySelectorAll('.foWsItem')].find((e) => e.textContent.includes(${q(name)}))).click(), 1)`);
    await waitFor(`document.querySelector('.foWsHead h2')?.textContent.includes(${q(name)})`, 'selected'); await sleep(500);
    await t.click('#foWsTab-orders'); await waitFor(`!!document.querySelector('.foOrders .foSeqList')`, 'editor', 20000); await sleep(800);
  };
  t.handleOf = (title) => js(`(() => { const r = [...document.querySelectorAll('.foSeqRow')].find((x) => x.dataset.title === ${q(title)}).querySelector('.foHandle').getBoundingClientRect(); return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2) }; })()`);
  t.rowRect = (title) => js(`(() => { const r = [...document.querySelectorAll('.foSeqRow')].find((x) => x.dataset.title === ${q(title)}).getBoundingClientRect(); return { x: Math.round(r.left + r.width / 2), y: Math.round(r.top + r.height / 2), top: Math.round(r.top), bottom: Math.round(r.bottom) }; })()`);
  t.drag = async (from, to, type = 'mouse') => {
    const steps = []; const n = 8;
    for (let i = 1; i <= n; i++) { steps.push({ type: 'pointerMove', x: Math.round(from.x + (to.x - from.x) * i / n), y: Math.round(from.y + (to.y - from.y) * i / n), duration: 40, origin: 'viewport' }); }
    await send('input.performActions', { context, actions: [{ type: 'pointer', id: 'p1', parameters: { pointerType: type }, actions: [{ type: 'pointerMove', x: from.x, y: from.y, origin: 'viewport' }, { type: 'pointerDown', button: 0 }, ...steps, { type: 'pause', duration: 120 }, { type: 'pointerUp', button: 0 }] }] });
  };
  t.overflow = () => js(`({ doc: document.documentElement.scrollWidth, win: innerWidth, body: document.body.scrollWidth })`);
  t.discard = async () => { if (await t.visible('.foOrdersBar')) { await t.btnText('Cancel', '.foOrdersBar'); await waitFor(`!!document.querySelector('.foWsModal')`, 'dialog'); await t.btnText('Discard changes', '.foWsModal'); await sleep(400); } };
  return t;
}
