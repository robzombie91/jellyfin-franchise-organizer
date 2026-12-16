// A stand-in for api.github.com, preloaded with --import. State lives in the JSON file named by FAKE_GITHUB_STATE:
// { perms: {login: permission}, fail: [regex on "METHOD /path", ...], failFrom: {regex: n}, issues: {number: {number, user, body, labels, state, comments, reactions}} }
import { readFileSync, writeFileSync } from 'node:fs';
const file = process.env.FAKE_GITHUB_STATE;
let next = 1;
globalThis.fetch = async (url, init = {}) => {
  const st = JSON.parse(readFileSync(file, 'utf8'));
  const u = new URL(url); const m = init.method || 'GET'; const body = init.body ? JSON.parse(init.body) : null; const p = u.pathname;
  st.log = st.log || []; st.log.push(`${m} ${p}`);
  const reply = (status, out) => { writeFileSync(file, JSON.stringify(st, null, 1)); return new Response(status === 204 ? null : JSON.stringify(out), { status, headers: { 'content-type': 'application/json' } }); };
  // fail: regexes matched against "METHOD /path"; failFrom: {regex: n} fails that request from its n-th call on.
  st.calls = st.calls || {};
  for (const [f, n] of Object.entries(st.failFrom || {})) { if (new RegExp(f).test(`${m} ${p}`) && (st.calls[f] = (st.calls[f] || 0) + 1) >= n) { return reply(502, { message: 'Bad gateway' }); } }
  if ((st.fail || []).some((f) => new RegExp(f).test(`${m} ${p}`))) { return reply(502, { message: 'Bad gateway' }); }
  const iss = st.issues[+(/\/issues\/(\d+)/.exec(p)?.[1] || 0)];
  const page1 = (x) => (u.searchParams.get('page') === '1' ? x : []);
  if (m === 'POST' && /\/repos\/[^/]+\/[^/]+\/labels$/.test(p)) { return reply(201, {}); }
  if (m === 'GET' && /\/repos\/[^/]+\/[^/]+\/issues$/.test(p)) { return reply(200, page1(Object.values(st.issues).filter((i) => i.state === 'open' && i.labels.some((l) => l.name === u.searchParams.get('labels'))))); }
  if (m === 'POST' && /\/issues\/\d+\/labels$/.test(p)) { for (const l of body.labels) { if (!iss.labels.some((x) => x.name === l)) { iss.labels.push({ name: l }); } } return reply(200, iss.labels); }
  if (m === 'DELETE' && /\/issues\/\d+\/labels\//.test(p)) { iss.labels = iss.labels.filter((l) => l.name !== decodeURIComponent(p.split('/').pop())); return reply(200, []); }
  if (m === 'PATCH' && /\/issues\/\d+$/.test(p)) { Object.assign(iss, body); return reply(200, iss); }
  if (m === 'GET' && /\/issues\/\d+\/comments$/.test(p)) { return reply(200, page1(iss.comments)); }
  if (m === 'GET' && /\/issues\/\d+\/reactions$/.test(p)) { return reply(200, page1(iss.reactions || [])); }
  if (m === 'POST' && /\/issues\/\d+\/comments$/.test(p)) { const c = { id: Date.now() * 100 + next++, user: { login: 'github-actions[bot]', type: 'Bot' }, body: body.body, created_at: new Date().toISOString() }; iss.comments.push(c); return reply(201, c); }
  if (m === 'PATCH' && /\/issues\/comments\//.test(p)) { const id = +p.split('/').pop(); for (const i of Object.values(st.issues)) { const c = i.comments.find((x) => x.id === id); if (c) { c.body = body.body; return reply(200, c); } } return reply(404, {}); }
  if (m === 'GET' && /\/permission$/.test(p)) { return reply(200, { permission: st.perms[decodeURIComponent(p.split('/').at(-2))] || 'read' }); }
  return reply(404, { message: `not faked: ${m} ${p}` });
};
