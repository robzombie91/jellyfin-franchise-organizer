// Browser smoke check for the isolated test instance, using headless Firefox over WebDriver BiDi.
// No npm packages. Usage: node browser.mjs <jellyfin-url> <boxset-id> <output-dir>
import { spawn } from 'node:child_process';
import { mkdtempSync, writeFileSync, rmSync } from 'node:fs';
import { join, resolve } from 'node:path';

const [base, boxSetId, outArg] = process.argv.slice(2);
const out = resolve(outArg);
const profile = mkdtempSync(join(out, 'ff-profile-'));
writeFileSync(join(profile, 'user.js'), [
  ['datareporting.policy.dataSubmissionEnabled', false],
  ['toolkit.telemetry.reportingpolicy.firstRun', false],
  ['app.normandy.enabled', false],
  ['browser.shell.checkDefaultBrowser', false],
].map(([k, v]) => `user_pref("${k}", ${v});`).join('\n'));

const firefox = spawn('firefox', ['--headless', '--window-size=1600,1400', '--no-remote', '--profile', profile, '--remote-debugging-port', '9229']);
const sleep = ms => new Promise(r => setTimeout(r, ms));
let ws, seq = 0;
const pending = new Map(), errors = [], requests = [];

async function connect() {
  for (let i = 0; i < 60; i++) {
    const s = new WebSocket('ws://127.0.0.1:9229/session');
    if (await new Promise(r => { s.onopen = () => r(true); s.onerror = () => r(false); })) return s;
    await sleep(500);
  }
  throw new Error('Firefox did not start');
}
function send(method, params = {}) {
  const id = ++seq;
  ws.send(JSON.stringify({ id, method, params }));
  return new Promise((res, rej) => pending.set(id, { res, rej, method }));
}

try {
  ws = await connect();
  ws.onmessage = ({ data }) => {
    const m = JSON.parse(data);
    if (m.id) {
      const p = pending.get(m.id); pending.delete(m.id);
      m.type === 'error' ? p.rej(new Error(`${p.method}: ${m.error}: ${m.message}`)) : p.res(m.result);
    } else if (m.method === 'log.entryAdded' && m.params.level === 'error') errors.push(m.params.text);
    else if (m.method === 'network.responseCompleted' && m.params.request.url.includes('FtProbe'))
      requests.push(`${m.params.response.status} ${m.params.request.url}`);
  };
  await send('session.new', { capabilities: {} });
  await send('session.subscribe', { events: ['log.entryAdded', 'network.responseCompleted'] });
  const { contexts: [{ context }] } = await send('browsingContext.getTree');

  const js = async expression => {
    const r = await send('script.evaluate', { expression: `(async () => JSON.stringify(await (${expression})))()`, target: { context }, awaitPromise: true });
    if (r.type === 'exception') throw new Error(r.exceptionDetails.text);
    return r.result.value === undefined ? undefined : JSON.parse(r.result.value);
  };
  const waitFor = async (expression, label) => {
    for (let i = 0; i < 60; i++) {
      if (await js(expression).catch(() => false)) return;
      await sleep(500);
    }
    await shot('failure');
    throw new Error(`timed out waiting for ${label}`);
  };
  const shot = async name => {
    const { data } = await send('browsingContext.captureScreenshot', { context, origin: 'document' });
    writeFileSync(join(out, `${name}.png`), Buffer.from(data, 'base64'));
  };

  await send('browsingContext.navigate', { context, url: `${base}/web/`, wait: 'complete' });
  await waitFor(`!!document.querySelector('#txtManualName') && document.querySelector('#txtManualName').offsetParent !== null
    || (document.querySelector('.btnManual')?.click(), false)`, 'login form');
  await js(`(() => {
    document.querySelector('#txtManualName').value = 'test';
    document.querySelector('#txtManualPassword').value = 'test';
    document.querySelector('.manualLoginForm button[type=submit]').click();
    return true; })()`);
  await waitFor(`location.hash.startsWith('#/home') && !!document.querySelector('.homeSectionsContainer .card')`, 'home page');
  await shot('home');
  const probe = await js(`({ ftProbe: document.documentElement.dataset.ftProbe ?? null,
    scriptTags: document.querySelectorAll('script[src*=FtProbe]').length,
    apiClient: typeof window.ApiClient, dashboard: typeof window.Dashboard, events: typeof window.Events })`);

  await send('browsingContext.navigate', { context, url: `${base}/web/#/details?id=${boxSetId}`, wait: 'complete' });
  await waitFor(`document.querySelectorAll('.page:not(.hide) .card').length >= 4`, 'collection cards');
  await sleep(2000);
  await shot('boxset');
  const boxset = await js(`(() => {
    const page = [...document.querySelectorAll('.itemDetailPage')].find(p => !p.classList.contains('hide'));
    return [...page.querySelectorAll('.verticalSection')].filter(s => s.offsetParent && s.querySelector('.card'))
      .map(s => ({ heading: s.querySelector('h2')?.textContent.trim(),
        cards: [...s.querySelectorAll('.card')].map(c => ({ type: c.querySelector('[data-type]')?.dataset.type ?? c.dataset.type,
          text: [...c.querySelectorAll('.cardText')].map(t => t.textContent.trim()).filter(Boolean).join(' | ') })) }));
  })()`);
  console.log(JSON.stringify({ probe, requests, boxset, errors: errors.slice(0, 10) }, null, 1));
  await send('browser.close').catch(() => {});
} finally {
  firefox.kill();
  await sleep(1000);
  rmSync(profile, { recursive: true, force: true });
}
