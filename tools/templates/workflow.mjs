// The community template workflow's steps (.github/workflows/community-templates.yml). Usage: node workflow.mjs <check|publish|unpublish|index|announce|announce-failed>
// Environment: GITHUB_TOKEN, GITHUB_REPOSITORY, GITHUB_EVENT_PATH, CATALOG (a checkout of the templates branch).
// Submissions are data: they are parsed and checked, never run. Only a maintainer's "approved" label publishes one.
import { readFileSync, writeFileSync, existsSync, mkdirSync, readdirSync, rmSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { join } from 'node:path';
import { readTemplate, readCommunityTemplate, extractTemplate, extractGistLink, gistTemplate, slugFor, canonical, summarize, buildIndex, previousSummary, findDuplicates, MAX_PENDING } from './lib.mjs';

const repo = process.env.GITHUB_REPOSITORY;
const token = process.env.GITHUB_TOKEN;
const catalog = process.env.CATALOG || 'catalog';
const event = process.env.GITHUB_EVENT_PATH ? JSON.parse(readFileSync(process.env.GITHUB_EVENT_PATH, 'utf8')) : {};
const MARK = '<!-- franchise-template-check -->';
const LABELS = {
  'template-submission': ['0e8a16', 'A franchise template submitted to the community collection'],
  'template-valid': ['1d76db', 'The submitted template passed the automatic checks'],
  'template-invalid': ['d93f0b', 'The submitted template has a problem to fix'],
  approved: ['0e8a16', 'Maintainer: publish this template'],
  published: ['5319e7', 'Published in the community collection'],
  removed: ['b60205', 'Maintainer: take this template out of the collection'],
  'possible-duplicate': ['fbca04', 'Much of this template is already published or submitted'],
  'too-many-pending': ['c5def5', 'Closed: the submitter already has several templates waiting for review']
};

// RETRY=1: the step is being redone after another run pushed first. Files are rewritten; GitHub is only read.
const retry = process.env.RETRY === '1';

async function gh(method, path, body) {
  if (retry && method !== 'GET') { return null; }
  const res = await fetch(`https://api.github.com${path}`, {
    method,
    headers: { authorization: `Bearer ${token}`, accept: 'application/vnd.github+json', 'x-github-api-version': '2022-11-28', 'user-agent': 'franchise-templates-workflow', ...(body ? { 'content-type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined
  });
  if (res.status === 204) { return null; }
  const data = await res.json().catch(() => null);
  if (!res.ok && !(method === 'POST' && res.status === 422)) { throw new Error(`${method} ${path}: ${res.status} ${data?.message ?? ''}`); }
  return data;
}

async function all(path) {
  const out = [];
  for (let page = 1; page <= 20; page++) {
    const batch = await gh('GET', `${path}${path.includes('?') ? '&' : '?'}per_page=100&page=${page}`);
    if (!Array.isArray(batch)) { throw new Error(`GET ${path}: not a list`); }
    out.push(...batch);
    if (batch.length < 100) { break; }
  }
  return out;
}

const issue = event.issue;
const hasLabel = (name) => (issue?.labels || []).some((l) => l.name === name);
const isSubmission = () => issue && !issue.pull_request && (hasLabel('template-submission') || /###\s*Template/.test(issue.body || ''));
const ensureLabels = () => Promise.all(Object.entries(LABELS).map(([name, [color, description]]) => gh('POST', `/repos/${repo}/labels`, { name, color, description })));
const addLabels = (labels) => gh('POST', `/repos/${repo}/issues/${issue.number}/labels`, { labels });
const removeLabel = (name) => (hasLabel(name) ? gh('DELETE', `/repos/${repo}/issues/${issue.number}/labels/${encodeURIComponent(name)}`).catch(() => null) : null);
const comment = (body) => gh('POST', `/repos/${repo}/issues/${issue.number}/comments`, { body });

const VERSION = /<!-- template-version: ([0-9a-f]{12}) -->/;
const versionOf = (template) => createHash('sha256').update(canonical(template)).digest('hex').slice(0, 12);

// The version the bot's check comment last recorded as passing, if any.
async function checkedVersion() {
  const comments = await all(`/repos/${repo}/issues/${issue.number}/comments`);
  const mine = comments.find((c) => c.user?.type === 'Bot' && (c.body || '').startsWith(MARK));
  return VERSION.exec(mine?.body || '')?.[1] || null;
}

async function upsertCheckComment(body) {
  const comments = await all(`/repos/${repo}/issues/${issue.number}/comments`);
  const mine = comments.find((c) => c.user?.type === 'Bot' && (c.body || '').startsWith(MARK));
  const text = `${MARK}\n${body}`;
  return mine ? gh('PATCH', `/repos/${repo}/issues/comments/${mine.id}`, { body: text }) : comment(text);
}

// The submitted template: pasted into the form, or a gist linked from it. A gist is read at one revision: the check
// records the revision it read (in its comment, which only the bot and maintainers can edit) and publishing uses that
// revision, so what is published is what was checked and reviewed, even if the gist changes afterwards.
const PIN = /<!-- gist-revision: ([0-9a-f]{40}) -->/;
const gistUrl = (link, revision) => `https://gist.github.com/${link.id}/${revision}`;

async function submitted({ pinned = false, of = issue } = {}) {
  const pasted = extractTemplate(of.body);
  const link = extractGistLink(of.body);
  if (link?.problem) { return { problem: link.problem }; }
  if (pasted && link) { return { problem: 'The issue has both a pasted template and a template link. Keep one: edit the issue and empty the other field.' }; }
  if (!link) { return pasted ? { raw: pasted } : { problem: 'No template was found. Paste the template into the Template field as a JSON block, or, for a large one, put a link to a gist in the Template link field.' }; }
  let revision = link.revision;
  if (pinned) {
    const comments = await all(`/repos/${repo}/issues/${issue.number}/comments`);
    const check = comments.find((c) => c.user?.type === 'Bot' && (c.body || '').startsWith(MARK));
    revision = PIN.exec(check?.body || '')?.[1];
    if (!revision) { return { problem: 'The gist has not been checked yet. Edit the issue (any change) to run the check, then approve again.' }; }
  }
  const gist = await gh('GET', `/gists/${link.id}${revision ? `/${revision}` : ''}`).catch(() => null);
  const file = gistTemplate(gist, of.user?.login, revision);
  return file.problem ? file : { raw: file.content, gist: { url: gistUrl(link, file.revision), revision: file.revision } };
}

const submissionsFile = () => join(catalog, 'submissions.json');
const readSubmissions = () => (existsSync(submissionsFile()) ? JSON.parse(readFileSync(submissionsFile(), 'utf8')) : {});
const writeSubmissions = (s) => writeFileSync(submissionsFile(), `${JSON.stringify(Object.fromEntries(Object.entries(s).sort(([a], [b]) => a.localeCompare(b))), null, 2)}\n`);
const quote = (s) => String(s).replace(/[`@<>]/g, (c) => `\\${c}`); // no mentions or markup from submissions in bot comments

const isMaintainer = async (login) => {
  if (!login) { return false; }
  const permission = await gh('GET', `/repos/${repo}/collaborators/${encodeURIComponent(login)}/permission`).catch(() => null);
  return ['admin', 'maintain', 'write'].includes(permission?.permission);
};
const openSubmissions = () => all(`/repos/${repo}/issues?state=open&labels=template-submission`)
  .then((list) => list.filter((i) => !i.pull_request && i.number !== issue.number));

// Too many submissions waiting at once: a new or reopened one is closed with the reason. Returns true when it was closed.
async function overLimit() {
  const action = event.action;
  if (action !== 'opened' && action !== 'reopened') { return false; }
  if (action === 'reopened' && await isMaintainer(event.sender?.login)) { await removeLabel('too-many-pending'); return false; } // a maintainer let it through
  const author = issue.user?.login;
  if (await isMaintainer(author)) { return false; }
  const waiting = (await openSubmissions()).filter((i) => i.user?.login === author && !(i.labels || []).some((l) => l.name === 'published'));
  if (waiting.length < MAX_PENDING) { return false; }
  await addLabels(['too-many-pending']);
  await comment(`Thank you! You already have ${waiting.length} templates waiting for review (${waiting.map((i) => `#${i.number}`).join(', ')}), and at most ${MAX_PENDING} can wait at once, so this one is closed for now. Once one of them is published or closed, open a new submission, or ask a maintainer to reopen this one.`);
  await gh('PATCH', `/repos/${repo}/issues/${issue.number}`, { state: 'closed', state_reason: 'not_planned' });
  return true;
}

// Published templates and other open submissions this one may duplicate, for the maintainer to judge (a story-order and a
// release-order version of one franchise can both be worth keeping).
async function duplicates(template) {
  const others = [];
  const submissions = readSubmissions();
  for (const [slug, s] of Object.entries(submissions)) {
    if (s.issue === issue.number) { continue; }
    const path = join(catalog, 'templates', `${slug}.json`);
    const read = existsSync(path) ? readTemplate(readFileSync(path, 'utf8')) : {};
    if (read.template) { others.push({ issue: s.issue, name: read.template.name, published: true, template: read.template }); }
  }
  const publishedIssues = new Set(others.map((o) => o.issue));
  let gists = 0;
  for (const other of await openSubmissions().catch(() => [])) {
    if (publishedIssues.has(other.number)) { continue; }
    if (extractGistLink(other.body) && ++gists > 30) { continue; } // keep the number of gist reads bounded
    const source = await submitted({ of: other }).catch(() => ({ problem: 'unreadable' }));
    const read = source.problem ? source : readCommunityTemplate(source.raw);
    if (read.template) { others.push({ issue: other.number, name: read.template.name, published: false, template: read.template }); }
  }
  return findDuplicates(template, others);
}

async function check() {
  if (!isSubmission()) { console.log('Not a template submission.'); return; }
  // Closed for having too many waiting: edits wait until a maintainer reopens it.
  if (issue.state === 'closed' && hasLabel('too-many-pending')) { console.log('Closed for too many pending submissions.'); return; }
  await ensureLabels();
  if (!hasLabel('template-submission')) { await addLabels(['template-submission']); }
  if (await overLimit()) { return; }
  const source = await submitted();
  const result = source.problem ? source : readCommunityTemplate(source.raw);
  const from = source.gist ? `\n\nChecked from the gist at revision [\`${source.gist.revision.slice(0, 7)}\`](${source.gist.url}); this exact revision is what gets published. If you change the gist, edit this issue (any change) so the new revision is checked.\n<!-- gist-revision: ${source.gist.revision} -->` : '';
  const after = hasLabel('published') ? '\n\n_Edited after publishing: the published version is unchanged until a maintainer approves the new one (remove and add the `approved` label)._' : '';
  if (result.problem) {
    await upsertCheckComment(`❌ **This template has a problem.** Edit the issue to fix it; it is checked again on every edit.\n\n> ${quote(result.problem)}${after}`);
    await addLabels(['template-invalid']); await removeLabel('template-valid');
  } else {
    const t = result.template;
    // A version code of the checked content, so a maintainer can tell whether what they reviewed is what gets
    // published. A change after an earlier passing check is announced in a new comment, which notifies maintainers.
    const version = versionOf(t);
    const before = await checkedVersion();
    if (before && before !== version) {
      await comment(`🔄 **The template changed** since it was last checked (version \`${before}\` → \`${version}\`). Maintainers: review the new version before approving.`);
    }
    const dupes = await duplicates(t);
    const similar = dupes.length ? `\n\n⚠️ **Possible duplicate.** Much of this template is already in:\n${dupes.slice(0, 5).map((d) => `- #${d.issue} “${quote(d.name)}” (${d.published ? 'published' : 'waiting for review'}): ${d.sameName ? 'the same name' : ''}${d.sameName && d.shared ? ', ' : ''}${d.shared ? `${d.shared} of ${d.of} titles in common` : ''}`).join('\n')}\n\nIf it adds something (another viewing order, more titles, corrections), say so in a comment; a maintainer decides.` : '';
    await upsertCheckComment(`✅ **The template passed the automatic checks:** “${quote(t.name)}”, ${t.titles.length} title(s), ${t.orders.length} viewing order(s). Version \`${version}\`.\n<!-- template-version: ${version} -->${similar}\n\nA maintainer reviews it next. Anyone can already try it: save the JSON${source.gist ? ' from the gist' : ' above'} and use **Apply a template file** in the plugin.${from}${after}`);
    await addLabels(['template-valid', ...(dupes.length ? ['possible-duplicate'] : [])]); await removeLabel('template-invalid');
    if (!dupes.length) { await removeLabel('possible-duplicate'); }
  }
}

async function publish() {
  if (event.label?.name !== 'approved' || !isSubmission()) { console.log('Nothing to publish.'); return; }
  await ensureLabels();
  const sender = event.sender?.login;
  const permission = await gh('GET', `/repos/${repo}/collaborators/${encodeURIComponent(sender)}/permission`).catch(() => null);
  if (!['admin', 'maintain', 'write'].includes(permission?.permission)) {
    await removeLabel('approved');
    await comment('Only a maintainer can approve a template.');
    return;
  }
  const source = await submitted({ pinned: true });
  const result = source.problem ? source : readCommunityTemplate(source.raw);
  if (result.problem) {
    await removeLabel('approved');
    await comment(`Not published: ${quote(result.problem)}`);
    return;
  }
  const checked = await checkedVersion();
  if (checked !== versionOf(result.template)) {
    await removeLabel('approved');
    await comment(`Not published: the template${checked ? ` changed after the version that was checked (\`${checked}\`)` : ' has not passed the automatic check yet'}. Wait for the check comment, review that version, then add \`approved\` again.`);
    return;
  }
  const submissions = readSubmissions();
  const existing = Object.keys(submissions).find((s) => submissions[s].issue === issue.number);
  const slug = existing || slugFor(result.template.name, issue.number);
  mkdirSync(join(catalog, 'templates'), { recursive: true });
  writeFileSync(join(catalog, 'templates', `${slug}.json`), canonical(result.template));
  submissions[slug] = { issue: issue.number, submitter: issue.user?.login, approvedAt: new Date().toISOString(), approvedBy: sender, ...(source.gist ? { gist: source.gist.url } : {}) };
  writeSubmissions(submissions);
  await index({ fresh: slug });
  // Announced only once the catalog is pushed (see update-catalog.sh): until then nothing is published.
  later({ outcome: 'published', slug, version: versionOf(result.template) });
}

async function unpublish() {
  if (event.label?.name !== 'removed' || !issue) { return; }
  const permission = await gh('GET', `/repos/${repo}/collaborators/${encodeURIComponent(event.sender?.login)}/permission`).catch(() => null);
  if (!['admin', 'maintain', 'write'].includes(permission?.permission)) { await removeLabel('removed'); return; }
  const submissions = readSubmissions();
  for (const [slug, s] of Object.entries(submissions)) {
    if (s.issue !== issue.number) { continue; }
    rmSync(join(catalog, 'templates', `${slug}.json`), { force: true });
    delete submissions[slug];
  }
  writeSubmissions(submissions);
  await index();
  later({ outcome: 'unpublished' });
}

// ---- announcements, made after the catalog push (update-catalog.sh): "announce" when the templates branch holds the
// change, "announce-failed" when it could not be pushed. The pending announcement is a file outside the catalog.

function later(what) {
  const file = process.env.ANNOUNCE_FILE;
  if (!file) { throw new Error('ANNOUNCE_FILE is not set: publishing must run through update-catalog.sh.'); }
  writeFileSync(file, JSON.stringify({ ...what, issue: issue.number }));
}

function pending() {
  const file = process.env.ANNOUNCE_FILE;
  if (!file || !existsSync(file)) { return null; }
  const what = JSON.parse(readFileSync(file, 'utf8'));
  rmSync(file, { force: true });
  return what.issue === issue?.number ? what : null;
}

const ANNOUNCED = /<!-- announced: ([^ ]+) -->/;

// The latest announcement on the issue, so that a re-run of the same job does not announce twice.
async function lastAnnouncement() {
  const comments = await all(`/repos/${repo}/issues/${issue.number}/comments`);
  const mine = comments.filter((c) => c.user?.type === 'Bot' && ANNOUNCED.test(c.body || ''));
  return mine.length ? ANNOUNCED.exec(mine.at(-1).body)[1] : null;
}

async function announce() {
  const what = pending();
  if (!what) { console.log('Nothing to announce.'); return; }
  const key = what.outcome === 'published' ? `published:${what.slug}:${what.version}` : 'unpublished';
  // Labels first: they record what is now true even if the rest fails.
  if (what.outcome === 'published') { await addLabels(['published']); await removeLabel('approved'); } else { await removeLabel('published'); }
  // A re-run: do not comment again. If the comments cannot be read, announcing twice is better than not at all.
  const said = await lastAnnouncement().then((last) => last === key, () => false);
  if (what.outcome === 'published') {
    if (said) { console.log('Already announced.'); return; }
    await comment(`📦 **Published** as \`${what.slug}\` (version \`${what.version}\`). Every server can now find it under **Templates → Browse community templates**.\n\nTo vote, react 👍 or 👎 to the first post. To review, comment with your experience, and add \`/rate 1\`–\`/rate 5\` to rate it. The collection's counts update within a day.\n<!-- announced: ${key} -->`);
  } else {
    if (said) { console.log('Already announced.'); return; }
    await comment(`Taken out of the community collection.\n<!-- announced: ${key} -->`);
  }
}

async function announceFailed() {
  // Without a pending announcement the step itself stopped; the label that started it says what was asked.
  const what = pending() ?? ({ approved: { outcome: 'published' }, removed: { outcome: 'unpublished' } })[event.label?.name];
  if (!what || !issue) { return; }
  if (what.outcome === 'published') {
    await removeLabel('approved');
    await comment('⚠️ **Not published:** the community collection could not be updated (the templates branch did not accept the change). Nothing was published. Add `approved` again to retry.');
  } else {
    await removeLabel('removed');
    await comment('⚠️ **Not taken out:** the community collection could not be updated, so the template is still published. Add `removed` again to retry.');
  }
}

async function index({ fresh = null } = {}) {
  const submissions = readSubmissions();
  const file = join(catalog, 'index.json');
  let previous = null;
  try { previous = existsSync(file) ? JSON.parse(readFileSync(file, 'utf8')) : null; } catch { previous = null; }
  const entries = [];
  let unread = 0;
  for (const [slug, s] of Object.entries(submissions)) {
    const path = join(catalog, 'templates', `${slug}.json`);
    if (!existsSync(path)) { continue; }
    const bytes = readFileSync(path);
    const { template, problem } = readTemplate(bytes.toString('utf8'));
    if (problem) { console.log(`Skipping ${slug}: ${problem}`); continue; }
    // A failed request is not an empty one: the votes and reviews already in the index are kept rather than reset.
    let summary;
    try {
      const [reactions, comments] = await Promise.all([all(`/repos/${repo}/issues/${s.issue}/reactions`), all(`/repos/${repo}/issues/${s.issue}/comments`)]);
      summary = summarize({ submitter: s.submitter, reactions, comments });
    } catch (e) {
      unread++;
      summary = previousSummary(previous, slug, s.issue);
      // Only the template being published right now has no votes to lose; for any other, writing zeros could wipe them.
      if (!summary && slug !== fresh) { throw new Error(`Votes and reviews of ${slug} could not be read (${e.message}) and the index has none to keep; not updating the index.`); }
      console.log(`::warning::Votes and reviews of ${slug} could not be read (${e.message}); ${summary ? 'keeping the previous ones' : 'none recorded yet'}.`);
      summary ??= summarize({ submitter: s.submitter });
    }
    entries.push({ slug, template, issue: s.issue, submitter: s.submitter, approvedAt: s.approvedAt, sha256: createHash('sha256').update(bytes).digest('hex'), summary });
  }
  for (const f of existsSync(join(catalog, 'templates')) ? readdirSync(join(catalog, 'templates')).filter((f) => f.endsWith('.json')) : []) {
    if (!submissions[f.slice(0, -5)]) { rmSync(join(catalog, 'templates', f)); } // only approved templates stay
  }
  if (unread) { console.log(`${unread} template(s) kept their previous votes and reviews.`); }
  const next = buildIndex(entries);
  const strip = (i) => JSON.stringify({ ...i, generatedAt: null });
  if (existsSync(file) && strip(JSON.parse(readFileSync(file, 'utf8'))) === strip(next)) { console.log('Index unchanged.'); return; }
  writeFileSync(file, `${JSON.stringify(next, null, 2)}\n`);
  console.log(`Index written: ${next.templates.length} template(s).`);
}

const step = { check, publish, unpublish, index, announce, 'announce-failed': announceFailed }[process.argv[2]];
if (!step) { console.error('Usage: node workflow.mjs <check|publish|unpublish|index|announce|announce-failed>'); process.exit(2); }
await step();
