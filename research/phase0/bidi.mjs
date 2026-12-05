// Headless Firefox over WebDriver BiDi, signed in to the isolated test instance. No npm packages.
import { spawn } from 'node:child_process';
import { mkdtempSync, writeFileSync, rmSync } from 'node:fs';
import { join } from 'node:path';

export async function session(base, out, run, opts = {}) {
const profile = mkdtempSync(join(out, 'ff-profile-'));
writeFileSync(join(profile, 'user.js'), [
  ['datareporting.policy.dataSubmissionEnabled', false],
  ['toolkit.telemetry.reportingpolicy.firstRun', false],
  ['app.normandy.enabled', false],
  ['browser.shell.checkDefaultBrowser', false],
  ...(opts.prefs || []),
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
    document.querySelector('#txtManualName').value = ${JSON.stringify(opts.user || 'test')};
    document.querySelector('#txtManualPassword').value = ${JSON.stringify(opts.pass || opts.user || 'test')};
    document.querySelector('.manualLoginForm button[type=submit]').click();
    return true; })()`);
  await waitFor(`location.hash.startsWith('#/home') && (${opts.user ? 'true' : "!!document.querySelector('.homeSectionsContainer .card')"})`, 'home page');
  const navigate = url => send('browsingContext.navigate', { context, url, wait: 'complete' });
  const viewport = (width, height) => send('browsingContext.setViewport', { context, viewport: { width, height } });
  await run({ js, waitFor, shot, navigate, sleep, errors, requests, viewport, send, context });
  await send('browser.close').catch(() => {});
} finally {
  firefox.kill();
  await sleep(1000);
  rmSync(profile, { recursive: true, force: true });
}
}
