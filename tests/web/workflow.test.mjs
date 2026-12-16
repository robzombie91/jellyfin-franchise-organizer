// The community template workflow end to end: workflow.mjs and update-catalog.sh against a fake GitHub API
// (fixtures/fake-github.mjs) and a local git repository standing in for the templates branch.
import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, writeFileSync, existsSync, rmSync, chmodSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../../', import.meta.url));
const workflow = join(root, 'tools/templates/workflow.mjs');
const updater = join(root, 'tools/templates/update-catalog.sh');
const fake = new URL('./fixtures/fake-github.mjs', import.meta.url).href;
const sample = JSON.parse(readFileSync(new URL('../templates/valid/example-saga.json', import.meta.url), 'utf8'));
const body = (t) => `### Template\n\n\`\`\`json\n${JSON.stringify(t)}\n\`\`\`\n\n### Template link\n\n_No response_\n`;
const gitEnv = { GIT_AUTHOR_NAME: 't', GIT_AUTHOR_EMAIL: 't@example.test', GIT_COMMITTER_NAME: 't', GIT_COMMITTER_EMAIL: 't@example.test', GIT_CONFIG_NOSYSTEM: '1', HOME: tmpdir() };

function git(cwd, ...args) {
  const r = spawnSync('git', args, { cwd, env: { ...process.env, ...gitEnv }, encoding: 'utf8' });
  assert.equal(r.status, 0, `git ${args.join(' ')}: ${r.stderr}`);
  return r.stdout.trim();
}

function setup() {
  const dir = mkdtempSync(join(tmpdir(), 'fo-workflow-'));
  const origin = join(dir, 'origin.git');
  const seed = join(dir, 'seed');
  git(dir, 'init', '-q', '--bare', '-b', 'templates', origin);
  git(dir, 'init', '-q', '-b', 'templates', seed);
  writeFileSync(join(seed, 'README.md'), 'catalog\n');
  git(seed, 'add', '-A'); git(seed, 'commit', '-q', '-m', 'seed'); git(seed, 'push', '-q', origin, 'templates');
  const catalog = join(dir, 'catalog');
  git(dir, 'clone', '-q', '-b', 'templates', origin, catalog);
  const state = join(dir, 'state.json');
  writeFileSync(state, JSON.stringify({ perms: { maint: 'admin' }, issues: { 30: { number: 30, user: { login: 'bob' }, body: body(sample), labels: [{ name: 'template-submission' }], state: 'open', comments: [], reactions: [] } } }));
  const ctx = { dir, origin, seed, catalog, state };
  ctx.read = () => JSON.parse(readFileSync(state, 'utf8'));
  ctx.write = (change) => { const s = ctx.read(); change(s); writeFileSync(state, JSON.stringify(s)); };
  ctx.issue = () => ctx.read().issues[30];
  ctx.labels = () => ctx.issue().labels.map((l) => l.name);
  ctx.comments = (re) => ctx.issue().comments.filter((c) => re.test(c.body));
  ctx.event = (action, sender, label) => {
    if (label) { ctx.write((s) => { if (!s.issues[30].labels.some((l) => l.name === label)) { s.issues[30].labels.push({ name: label }); } }); }
    const file = join(dir, 'event.json');
    writeFileSync(file, JSON.stringify({ action, issue: ctx.issue(), sender: { login: sender }, ...(label ? { label: { name: label } } : {}) }));
    return file;
  };
  ctx.run = (command, args, eventFile, extra = {}) => spawnSync(command, args, {
    cwd: dir,
    encoding: 'utf8',
    env: { ...process.env, ...gitEnv, GITHUB_REPOSITORY: 'o/r', GITHUB_TOKEN: 'x', GITHUB_EVENT_PATH: eventFile, CATALOG: catalog, FAKE_GITHUB_STATE: state, NODE_OPTIONS: `--import ${fake}`, RETRY_DELAY: '0', RETRY_JITTER: '1', RUNNER_TEMP: dir, ...extra }
  });
  ctx.check = () => { const r = ctx.run('node', [workflow, 'check'], ctx.event('opened', 'bob')); assert.equal(r.status, 0, r.stderr); };
  ctx.update = (step, label, extra) => ctx.run('bash', [updater, step], ctx.event('labeled', 'maint', label), extra);
  ctx.originFiles = () => git(dir, '--git-dir', origin, 'ls-tree', '-r', '--name-only', 'templates').split('\n');
  ctx.refuse = (on) => {
    const hook = join(origin, 'hooks', 'pre-receive');
    if (on) { writeFileSync(hook, '#!/bin/sh\necho refused >&2\nexit 1\n'); chmodSync(hook, 0o755); } else { rmSync(hook, { force: true }); }
  };
  ctx.done = () => rmSync(dir, { recursive: true, force: true });
  return ctx;
}

test('a template is announced as published only after the templates branch holds it', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  const r = c.update('publish', 'approved');
  assert.equal(r.status, 0, r.stderr + r.stdout);
  assert.ok(c.originFiles().some((f) => /^templates\/.+\.json$/.test(f)), 'the template is on the branch');
  assert.equal(c.comments(/Published/).length, 1);
  assert.ok(c.labels().includes('published'));
  assert.ok(!c.labels().includes('approved'));
});

test('a refused push publishes nothing, says so, and removes approved for a retry', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  c.refuse(true);
  const r = c.update('publish', 'approved');
  assert.equal(r.status, 1);
  assert.equal(c.comments(/Published/).length, 0);
  assert.equal(c.comments(/Not published:\*\* the community collection could not be updated/).length, 1);
  assert.ok(!c.labels().includes('published'));
  assert.ok(!c.labels().includes('approved'));
  assert.deepEqual(c.originFiles(), ['README.md']);

  c.refuse(false); // the maintainer adds approved again
  assert.equal(c.update('publish', 'approved').status, 0);
  assert.equal(c.comments(/Published/).length, 1);
  assert.ok(c.labels().includes('published'));
});

test('a re-run that changes nothing corrects the labels without announcing twice', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  assert.equal(c.update('publish', 'approved').status, 0);
  const again = c.update('publish', 'approved'); // the same job re-run (it only refreshes approvedAt)
  assert.equal(again.status, 0, again.stderr);
  assert.equal(c.comments(/Published/).length, 1);
  assert.ok(!c.labels().includes('approved'));
  assert.ok(c.labels().includes('published'));

  assert.equal(c.update('unpublish', 'removed').status, 0);
  const unchanged = c.update('unpublish', 'removed'); // nothing left to take out
  assert.equal(unchanged.status, 0, unchanged.stderr);
  assert.match(unchanged.stdout, /Nothing changed/);
  assert.equal(c.comments(/Taken out/).length, 1);
});

test('losing a race to another push retries from its result and announces once', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  writeFileSync(join(c.seed, 'other.txt'), 'another run\n'); // pushed after the catalog was checked out
  git(c.seed, 'add', '-A'); git(c.seed, 'commit', '-q', '-m', 'other'); git(c.seed, 'push', '-q', c.origin, 'templates');
  const r = c.update('publish', 'approved');
  assert.equal(r.status, 0, r.stderr);
  const files = c.originFiles();
  assert.ok(files.includes('other.txt') && files.some((f) => f.startsWith('templates/')));
  assert.equal(c.comments(/Published/).length, 1);
});

test('taking a template out is announced only after the push, and a refused push leaves it published', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  assert.equal(c.update('publish', 'approved').status, 0);
  c.refuse(true);
  assert.equal(c.update('unpublish', 'removed').status, 1);
  assert.equal(c.comments(/Taken out/).length, 0);
  assert.equal(c.comments(/Not taken out/).length, 1);
  assert.ok(c.labels().includes('published'));
  assert.ok(!c.labels().includes('removed'));
  assert.ok(c.originFiles().some((f) => f.startsWith('templates/')));

  c.refuse(false);
  assert.equal(c.update('unpublish', 'removed').status, 0);
  assert.equal(c.comments(/Taken out/).length, 1);
  assert.ok(!c.labels().includes('published'));
  assert.ok(!c.originFiles().some((f) => f.startsWith('templates/')));
});

test('publishing outside update-catalog.sh is refused rather than announced early', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  const r = c.run('node', [workflow, 'publish'], c.event('labeled', 'maint', 'approved'));
  assert.notEqual(r.status, 0);
  assert.match(r.stderr, /ANNOUNCE_FILE is not set/);
  assert.equal(c.comments(/Published/).length, 0);
});

test('votes and reviews survive a failed GitHub request, and a successful empty one clears them', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  c.write((s) => { s.issues[30].reactions = [{ user: { login: 'ann' }, content: '+1' }, { user: { login: 'joe' }, content: '+1' }]; });
  assert.equal(c.update('publish', 'approved').status, 0);
  git(c.catalog, 'pull', '-q');
  const votes = () => JSON.parse(readFileSync(join(c.catalog, 'index.json'), 'utf8')).templates[0].votesUp;
  assert.equal(votes(), 2);

  c.write((s) => { s.fail = ['/reactions$']; });
  const failed = c.update('index', null);
  assert.equal(failed.status, 0, failed.stderr);
  assert.match(failed.stdout, /keeping the previous ones/);
  git(c.catalog, 'pull', '-q');
  assert.equal(votes(), 2, 'a failed request does not reset the votes');

  c.write((s) => { s.fail = []; s.issues[30].reactions = []; });
  assert.equal(c.update('index', null).status, 0);
  git(c.catalog, 'pull', '-q');
  assert.equal(votes(), 0, 'an empty answer is a real answer');
  assert.ok(!existsSync(join(c.dir, 'announce.json')));
});

test('a retry that stops short after losing a race is reported as not published, not announced', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  writeFileSync(join(c.seed, 'other.txt'), 'another run\n');
  git(c.seed, 'add', '-A'); git(c.seed, 'commit', '-q', '-m', 'other'); git(c.seed, 'push', '-q', c.origin, 'templates');
  c.write((s) => { s.failFrom = { 'GET .*/permission$': 2 }; }); // the redone step cannot confirm the maintainer
  const r = c.update('publish', 'approved');
  assert.equal(r.status, 1, r.stdout + r.stderr);
  assert.equal(c.comments(/Published/).length, 0);
  assert.equal(c.comments(/Not published:\*\* the community collection could not be updated/).length, 1);
  assert.ok(!c.labels().includes('published') && !c.labels().includes('approved'));
  assert.ok(!c.originFiles().some((f) => f.startsWith('templates/')));
});

test('a step that fails outright is reported on the issue and its label removed', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  c.write((s) => { s.fail = ['GET .*/issues/30/comments$']; }); // publish cannot read the checked version
  const r = c.update('publish', 'approved');
  assert.notEqual(r.status, 0);
  assert.equal(c.comments(/Not published:\*\* the community collection could not be updated/).length, 1);
  assert.ok(!c.labels().includes('approved'));
  assert.deepEqual(c.originFiles(), ['README.md']);
});

test('after a successful push the labels are set even if the comments cannot be read', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  c.write((s) => { s.failFrom = { 'GET .*/issues/30/comments$': 2 }; }); // publish reads them once; announce cannot
  const r = c.update('publish', 'approved');
  assert.equal(r.status, 0, r.stdout + r.stderr);
  assert.ok(c.labels().includes('published') && !c.labels().includes('approved'));
  assert.equal(c.comments(/Published/).length, 1);
});

test('the index is not rewritten with zeros when votes cannot be read and there is nothing to keep', (t) => {
  const c = setup(); t.after(c.done);
  c.check();
  c.write((s) => { s.issues[30].reactions = [{ user: { login: 'ann' }, content: '+1' }]; });
  assert.equal(c.update('publish', 'approved').status, 0);
  git(c.catalog, 'pull', '-q');
  git(c.seed, 'pull', '-q', c.origin, 'templates');
  writeFileSync(join(c.seed, 'index.json'), '{ broken'); // the previous index is unreadable
  git(c.seed, 'add', '-A'); git(c.seed, 'commit', '-q', '-m', 'break'); git(c.seed, 'push', '-q', c.origin, 'HEAD:templates');
  git(c.catalog, 'pull', '-q');
  c.write((s) => { s.fail = ['/reactions$']; });
  const r = c.update('index', null);
  assert.notEqual(r.status, 0);
  assert.match(r.stdout + r.stderr, /not updating the index/);
  assert.equal(git(c.dir, '--git-dir', c.origin, 'show', 'templates:index.json'), '{ broken');
});
