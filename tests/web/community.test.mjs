import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { readTemplate, parseStrict, extractTemplate, extractGistLink, gistTemplate, slugFor, canonical, summarize, buildIndex, plain, MAX_BYTES, overlap, findDuplicates, MAX_PENDING, DUPLICATE_SHARE, policyProblem, readCommunityTemplate } from '../../tools/templates/lib.mjs';

const dir = new URL('../templates/', import.meta.url);
const files = (kind) => readdirSync(new URL(`${kind}/`, dir)).map((f) => [f, readFileSync(new URL(`${kind}/${f}`, dir), 'utf8')]);

test('the workflow accepts the same templates as the plugin', () => {
  for (const [name, text] of files('valid')) { assert.equal(readTemplate(text).problem, undefined, name); }
});

test('the workflow refuses the same templates as the plugin', () => {
  for (const [name, text] of files('invalid')) { assert.ok(readTemplate(text).problem, `${name} should be refused`); }
});

test('strict JSON refuses duplicate keys, comments and trailing commas', () => {
  assert.throws(() => parseStrict('{"a":1,"a":2}'), /duplicate property "a"/);
  assert.throws(() => parseStrict('{"a":1 /* x */}'));
  assert.throws(() => parseStrict('{"a":[1,],}'));
  assert.throws(() => parseStrict('{"a":1} trailing'));
  assert.deepEqual(parseStrict('{"__proto__": {"x": 1}, "b": [true, null, -1.5e2, "é\\n"]}'), JSON.parse('{"__proto__": {"x": 1}, "b": [true, null, -1.5e2, "é\\n"]}'));
  assert.equal(Object.prototype.x, undefined);
});

test('the template is found in the issue form, a plain block or the bare body', () => {
  const form = '### Template\n\n```json\n{"format":"x"}\n```\n\n### Notes for users\n\n```json\n{"other":1}\n```';
  assert.equal(extractTemplate(form), '{"format":"x"}');
  assert.equal(extractTemplate('Here:\n```\n{"a":1}\n```'), '{"a":1}');
  assert.equal(extractTemplate('  {"a":1}  '), '{"a":1}');
  assert.equal(extractTemplate('no template'), null);
});

test('slugs are stable per issue and safe as file names', () => {
  assert.equal(slugFor('Star Trek: The Next Generation (Café)', 42), 'star-trek-the-next-generation-cafe-42');
  assert.equal(slugFor('../../etc', 7), 'etc-7');
  assert.equal(slugFor('***', 3), 'template-3');
  assert.match(slugFor('x'.repeat(300), 12), /^[a-z0-9-]{1,100}$/);
});

test('votes count once per user, ratings take each user’s latest, the submitter and bots are left out', () => {
  const u = (login, type = 'User') => ({ login, type });
  const s = summarize({
    submitter: 'author',
    reactions: [{ user: u('a'), content: '+1' }, { user: u('b'), content: '+1' }, { user: u('b'), content: '-1' }, { user: u('c'), content: '-1' }, { user: u('author'), content: '+1' }, { user: u('bot', 'Bot'), content: '+1' }, { user: u('d'), content: 'heart' }],
    comments: [
      { user: u('a'), body: '/rate 2', created_at: '2026-12-01T00:00:00Z' },
      { user: u('a'), body: 'Worked well after I fixed my TVDB ordering. /rate 4', created_at: '2026-12-02T00:00:00Z' },
      { user: u('c'), body: 'Season 3 is in the wrong place for my cut of the show, sadly. /rate 2', created_at: '2026-12-03T00:00:00Z' },
      { user: u('author'), body: '/rate 5 obviously, I made it and it is great', created_at: '2026-12-04T00:00:00Z' },
      { user: u('github-actions[bot]', 'Bot'), body: 'Published as x. Lots of text here to count.', created_at: '2026-12-05T00:00:00Z' },
      { user: u('e'), body: 'ok', created_at: '2026-12-06T00:00:00Z' }
    ]
  });
  assert.equal(s.votesUp, 1);
  assert.equal(s.votesDown, 1);
  assert.equal(s.ratings, 2);
  assert.equal(s.rating, 3);
  assert.equal(s.reviews, 2);
  assert.deepEqual(s.latestReviews.map((r) => [r.author, r.rating]), [['c', 2], ['a', 4]]);
  assert.equal(s.latestReviews[1].text, 'Worked well after I fixed my TVDB ordering.');
});

test('review excerpts are plain text', () => {
  assert.equal(plain('**Great** <img src=x onerror=alert(1)> [link](https://evil.example) ![i](x.png) ```code``` https://x.y/z done'), 'Great link done');
});

test('the index lists templates with their checksum, counts and summary', () => {
  const text = readFileSync(new URL('valid/example-saga.json', dir), 'utf8');
  const { template } = readTemplate(text);
  const index = buildIndex([{ slug: 'example-saga-12', template, issue: 12, submitter: 'fan', approvedAt: '2026-12-14T00:00:00Z', sha256: 'a'.repeat(64), summary: { votesUp: 2, votesDown: 0, rating: 4.5, ratings: 2, reviews: 1, latestReviews: [] } }], new Date('2026-12-16T00:00:00Z'));
  assert.deepEqual(index, {
    format: 'franchise-organizer-template-index', indexVersion: 1, generatedAt: '2026-12-16T00:00:00.000Z',
    templates: [{ slug: 'example-saga-12', name: 'Example Saga', description: template.description, titles: 4, orders: 2, sha256: 'a'.repeat(64), issue: 12, votesUp: 2, votesDown: 0, rating: 4.5, ratings: 2, reviews: 1, latestReviews: [], submitter: 'fan', approvedAt: '2026-12-14T00:00:00Z' }]
  });
  assert.equal(canonical(template), `${JSON.stringify(template, null, 2)}\n`);
});

test('a large template can be linked as a gist, and only a gist', () => {
  const form = (template, link) => `### Template\n\n${template}\n\n### Template link\n\n${link}\n\n### Notes for users\n\n_No response_`;
  assert.equal(extractGistLink(form('_No response_', '_No response_')), null);
  assert.equal(extractTemplate(form('_No response_', 'https://gist.github.com/fan/0123456789abcdef0123')), null); // the link is not taken for a template
  assert.deepEqual(extractGistLink(form('_No response_', 'https://gist.github.com/fan/0123456789abcdef0123')), { user: 'fan', id: '0123456789abcdef0123', revision: null });
  assert.deepEqual(extractGistLink(form('', `https://gist.github.com/0123456789abcdef0123456789abcdef/${'a'.repeat(40)}`)), { user: null, id: '0123456789abcdef0123456789abcdef', revision: 'a'.repeat(40) });
  assert.equal(extractGistLink(form('', 'https://gist.github.com/fan/0123456789abcdef0123#file-x-json')).id, '0123456789abcdef0123');
  for (const bad of ['https://evil.example/fan/0123456789abcdef0123', 'http://gist.github.com/fan/0123456789abcdef0123', 'https://gist.github.com.evil.example/fan/0123456789abcdef0123', 'https://gist.github.com/fan/../../x', 'https://gist.githubusercontent.com/fan/0123456789abcdef0123/raw']) {
    assert.match(extractGistLink(form('', bad)).problem, /must be a GitHub gist/, bad);
  }
  assert.equal(extractTemplate(form('```json\n{"a":1}\n```', '_No response_')), '{"a":1}');
});

test('a gist must be the submitter’s own, with one JSON file within the size limit', () => {
  const rev = 'b'.repeat(40);
  const gist = (files, owner = 'fan') => ({ owner: { login: owner }, history: [{ version: rev }], files });
  const one = { 'saga.franchise-template.json': { filename: 'saga.franchise-template.json', size: 10, truncated: false, content: '{}' } };
  assert.deepEqual(gistTemplate(gist(one), 'Fan'), { content: '{}', revision: rev });
  assert.equal(gistTemplate(gist(one), 'fan', 'c'.repeat(40)).revision, 'c'.repeat(40)); // a pinned revision is the one asked for
  assert.match(gistTemplate(gist(one, 'someone-else'), 'fan').problem, /belongs to someone-else/);
  assert.match(gistTemplate(gist({ ...one, 'b.json': one['saga.franchise-template.json'] }), 'fan').problem, /exactly one file/);
  assert.match(gistTemplate(gist({ 'x.txt': { ...one['saga.franchise-template.json'], filename: 'x.txt' } }), 'fan').problem, /\.json file/);
  assert.match(gistTemplate(gist({ 'x.json': { ...one['saga.franchise-template.json'], truncated: true } }), 'fan').problem, /larger than 1 MB/);
  assert.match(gistTemplate(null, 'fan').problem, /not found/);
});

test('a template of up to 1 MB is accepted, a larger one is not', () => {
  const text = readFileSync(new URL('valid/example-saga.json', dir), 'utf8');
  assert.equal(MAX_BYTES, 1024 * 1024); // the same as TemplateReader.MaxBytes
  assert.equal(readTemplate(text + ' '.repeat(MAX_BYTES - Buffer.byteLength(text))).problem, undefined);
  assert.match(readTemplate(text + ' '.repeat(MAX_BYTES - Buffer.byteLength(text) + 1)).problem, /larger than 1 MB/);
});

// ---- spam and duplicates

const tpl = (name, ...titles) => ({ name, titles: titles.map(([kind, ids], i) => ({ key: `t${i}`, kind, title: `T${i}`, ids })) });
const saga = tpl('Example Saga', ['series', { Tvdb: '70001' }], ['movie', { Tmdb: '20002', Imdb: 'tt0200002' }], ['series', { Tvdb: '70003' }], ['movie', { Tmdb: '20004' }], ['movie', { Tmdb: '20005' }]);

test('titles are the same when they share any provider ID of the same kind', () => {
  const other = tpl('Saga, story order', ['movie', { Imdb: 'TT0200002' }], ['series', { Tvdb: '70001' }], ['movie', { Tvdb: '70003' }]);
  assert.deepEqual(overlap(saga, other), { shared: 2, of: 3, sameName: false }); // Tvdb 70003 as a movie is not the series 70003
});

test('a template mostly made of an earlier one is a possible duplicate; a small overlap is not', () => {
  const near = tpl('Saga (watch order)', ['series', { Tvdb: '70001' }], ['movie', { Tmdb: '20002' }], ['series', { Tvdb: '70003' }], ['movie', { Tmdb: '20004' }], ['movie', { Tmdb: '99999' }]);
  const crossover = tpl('Shared Universe', ['series', { Tvdb: '70001' }], ['series', { Tvdb: '80001' }], ['series', { Tvdb: '80002' }], ['series', { Tvdb: '80003' }], ['series', { Tvdb: '80004' }]);
  const found = findDuplicates(saga, [
    { issue: 4, name: crossover.name, published: true, template: crossover },
    { issue: 7, name: near.name, published: false, template: near }
  ]);
  assert.deepEqual(found.map((f) => [f.issue, f.shared, f.of]), [[7, 4, 5]]);
  assert.equal(DUPLICATE_SHARE, 0.8);
});

test('the same name is a possible duplicate even with different titles, and the closest match comes first', () => {
  const renamed = tpl('example  SAGA!', ['series', { Tvdb: '1' }]);
  const copy = tpl('Copy', ...saga.titles.map((t) => [t.kind, t.ids]));
  const found = findDuplicates(saga, [{ issue: 2, name: renamed.name, published: true, template: renamed }, { issue: 9, name: 'Copy', published: false, template: copy }]);
  assert.deepEqual(found.map((f) => [f.issue, f.sameName]), [[9, false], [2, true]]);
  assert.equal(MAX_PENDING, 3);
});

test('community policy refuses links and e-mail addresses anywhere in a template, not ordinary titles', () => {
  for (const name of ['Star Wars', 'Dr. Stone', 'Mr.Robot', 'S.H.I.E.L.D.', 'Ghost in the Shell 2.0', 'Vol.2', 'Episode 9.5']) {
    assert.equal(policyProblem({ name }), null, name);
  }
  for (const name of ['Visit https://example.test', 'www.example.com', 'write to me@example.com', 'cheap.com/deals']) {
    assert.match(policyProblem({ name }) || '', /not allowed/, name);
  }
  const deep = policyProblem({ name: 'Fine', orders: [{ name: 'Order', entries: [{ name: 'see http://x.test' }] }] });
  assert.match(deep, /orders\[0\]\.entries\[0\]\.name/);
});

test('every valid example passes the community policy, and a link in one is refused', () => {
  const dir = new URL('../templates/valid/', import.meta.url);
  for (const file of readdirSync(dir).filter((f) => f.endsWith('.json'))) {
    const raw = readFileSync(new URL(file, dir), 'utf8');
    assert.ok(readCommunityTemplate(raw).template, file);
    const t = JSON.parse(raw);
    t.description = 'More at https://example.test';
    assert.match(readCommunityTemplate(JSON.stringify(t)).problem, /description/, file);
  }
});


test('a malformed list or a group flag is a problem, never a crash', () => {
  const base = JSON.parse(readFileSync(new URL('../templates/valid/example-saga.json', import.meta.url), 'utf8'));
  const withEntry = (change) => { const t = structuredClone(base); change(t.orders[0].entries); return JSON.stringify(t); };
  assert.match(readTemplate(withEntry((e) => { e[3].dates = {}; })).problem, /dates: a list/);
  assert.match(readTemplate(withEntry((e) => { e[3].hiddenEpisodes = 5; })).problem, /hiddenEpisodes: a list/);
  assert.match(readTemplate(withEntry((e) => { e[4].hidden = 'yes'; })).problem, /hidden: true or false/);
});

test('numbers must be whole numbers, as the plugin reads them', () => {
  const raw = readFileSync(new URL('../templates/valid/example-saga.json', import.meta.url), 'utf8');
  for (const bad of ['"number": 1.0', '"number": 1e0']) {
    assert.match(readTemplate(raw.replace('"number": 1', bad)).problem, /whole numbers/, bad);
  }
  assert.ok(readTemplate(raw).template);
});
