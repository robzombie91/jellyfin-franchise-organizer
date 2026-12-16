// Community template collection (D-053, Phase 9.5): the checks and summaries the repository's workflow runs.
// Pure functions only; the scripts beside this file do the GitHub I/O. Nothing here runs code from a submission:
// a template is data, parsed with a strict JSON reader and checked against the same rules as the plugin.

export const FORMAT = 'franchise-organizer-template';
export const INDEX_FORMAT = 'franchise-organizer-template-index';
export const MAX_BYTES = 1024 * 1024; // the same as TemplateReader.MaxBytes
export const MAX_TITLES = 100;
export const MAX_ORDERS = 20;
export const MAX_NODES = 500;
export const MAX_DETAILS = 5000;
export const MAX_NAME = 200;
export const MAX_DESCRIPTION = 2000;
const MIN_SEASON = -1000, MAX_SEASON = 9999, MAX_EPISODE = 99999;
const PROVIDERS = ['Tmdb', 'Tvdb', 'Imdb'];
const KINDS = ['series', 'movie', 'episode'];
const CATEGORIES = ['movie', 'special', 'ova', 'short', 'featurette', 'other'];
const GROUP_KINDS = ['category', 'arc', 'era', 'virtualSeason'];
const KEY = /^[A-Za-z0-9_-]{1,40}$/;

// ---- strict JSON: standard JSON, plus no duplicate keys (JSON.parse keeps the last one silently)
export function parseStrict(text, { integers = false } = {}) {
  let i = 0;
  const fail = (why) => { throw new Error(`${why} at character ${i}`); };
  const ws = () => { while (i < text.length && ' \t\n\r'.includes(text[i])) { i++; } };
  const value = () => {
    ws();
    const c = text[i];
    if (c === '{') {
      i++; const out = {}; const seen = new Set(); ws();
      if (text[i] === '}') { i++; return out; }
      for (;;) {
        ws(); if (text[i] !== '"') { fail('expected a property name'); }
        const key = string();
        if (seen.has(key)) { fail(`duplicate property "${key}"`); }
        seen.add(key); ws(); if (text[i] !== ':') { fail('expected ":"'); } i++;
        Object.defineProperty(out, key, { value: value(), enumerable: true, writable: true, configurable: true });
        ws(); if (text[i] === ',') { i++; continue; } if (text[i] === '}') { i++; return out; } fail('expected "," or "}"');
      }
    }
    if (c === '[') {
      i++; const out = []; ws();
      if (text[i] === ']') { i++; return out; }
      for (;;) { out.push(value()); ws(); if (text[i] === ',') { i++; continue; } if (text[i] === ']') { i++; return out; } fail('expected "," or "]"'); }
    }
    if (c === '"') { return string(); }
    const m = /^(-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?|true|false|null)/.exec(text.slice(i, i + 400));
    if (!m) { fail('unexpected character'); }
    // Every number in a template is a whole number, and the plugin reads them as integers: 1.0 or 1e0 would be
    // accepted here but refused by the plugin, so they are refused here too.
    if (integers && /[.eE]/.test(m[0]) && !/^(?:true|false|null)$/.test(m[0])) { fail('numbers must be whole numbers, like 3 (not 3.0 or 3e0)'); }
    i += m[0].length;
    return JSON.parse(m[0]);
  };
  const string = () => {
    const start = i; i++;
    while (i < text.length && text[i] !== '"') { if (text[i] === '\\') { i++; } i++; }
    if (i >= text.length) { fail('unterminated string'); }
    i++;
    return JSON.parse(text.slice(start, i));
  };
  const out = value(); ws();
  if (i !== text.length) { fail('unexpected content after the template'); }
  return out;
}

const isInt = (n) => Number.isInteger(n);
const text = (v, max, multiline = false, allowEmpty = false) => typeof v === 'string' && (allowEmpty || v.trim().length > 0) && v.length <= max
  && ![...v].some((c) => { const code = c.charCodeAt(0); return (code < 32 || (code >= 127 && code < 160)) && !(multiline && (c === '\n' || c === '\r' || c === '\t')); });
const only = (o, allowed) => Object.keys(o).find((k) => !allowed.includes(k));
const validId = (provider, value) => typeof value === 'string' && (provider === 'Imdb' ? /^tt[0-9]{5,12}$/.test(value) : /^[0-9]{1,12}$/.test(value));
const validEpisode = (s, e) => isInt(s) && s >= MIN_SEASON && s <= MAX_SEASON && isInt(e) && e >= 0 && e <= MAX_EPISODE;
const validDate = (d) => { if (typeof d !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(d)) { return false; } const t = new Date(`${d}T00:00:00Z`); return !Number.isNaN(t.getTime()) && t.toISOString().slice(0, 10) === d && t.getUTCFullYear() >= 1900 && t.getUTCFullYear() <= 2200; };
const validRange = (a, b) => (a === undefined || (isInt(a) && a >= 0 && a <= MAX_EPISODE)) && (b === undefined || (isInt(b) && b >= 0 && b <= MAX_EPISODE)) && (a === undefined || b === undefined || a <= b);
const isObj = (o) => o !== null && typeof o === 'object' && !Array.isArray(o);

const ENTRY_KEYS = ['series', 'season', 'number', 'first', 'last', 'item', 'category', 'anchor', 'group', 'kind', 'items', 'name', 'seasonNames', 'hidden', 'hiddenSeasons', 'date', 'dates', 'hiddenEpisodes'];

// The same rules as TemplateReader.Validate in the plugin. Returns the first problem, or null.
export function validateTemplate(t) {
  if (!isObj(t) || t.format !== FORMAT) { return 'This is not a franchise template.'; }
  const extra = only(t, ['format', 'templateVersion', 'name', 'description', 'titles', 'orders']);
  if (extra) { return `Unknown property "${extra}".`; }
  if (t.templateVersion !== 1) { return `Template version ${t.templateVersion} is not supported.`; }
  if (!text(t.name, MAX_NAME)) { return `name: 1 to ${MAX_NAME} characters, no control characters.`; }
  if (t.description !== undefined && !text(t.description, MAX_DESCRIPTION, true, true)) { return `description: up to ${MAX_DESCRIPTION} characters, no control characters.`; }
  if (!Array.isArray(t.titles) || t.titles.length === 0 || t.titles.length > MAX_TITLES) { return `titles: 1 to ${MAX_TITLES} are needed.`; }
  if (!Array.isArray(t.orders) || t.orders.length === 0 || t.orders.length > MAX_ORDERS) { return `orders: 1 to ${MAX_ORDERS} are needed.`; }
  const kinds = new Map();
  for (const [i, title] of t.titles.entries()) {
    const at = `titles[${i}]`;
    if (!isObj(title)) { return `${at}: empty.`; }
    const x = only(title, ['key', 'kind', 'title', 'year', 'ids']); if (x) { return `${at}: unknown property "${x}".`; }
    if (typeof title.key !== 'string' || !KEY.test(title.key)) { return `${at}.key: 1 to 40 letters, digits, '-' or '_'.`; }
    if (kinds.has(title.key)) { return `${at}.key: "${title.key}" is used twice.`; }
    if (!KINDS.includes(title.kind)) { return `${at}.kind: series, movie or episode.`; }
    if (title.title !== undefined && !text(title.title, MAX_NAME)) { return `${at}.title: 1 to ${MAX_NAME} characters, no control characters.`; }
    if (title.year !== undefined && !(isInt(title.year) && title.year >= 1800 && title.year <= 2200)) { return `${at}.year: between 1800 and 2200.`; }
    if (!isObj(title.ids)) { return `${at}.ids: required (it may be empty).`; }
    for (const [provider, value] of Object.entries(title.ids)) {
      if (!PROVIDERS.includes(provider)) { return `${at}.ids: "${provider}" is not a supported provider (Tmdb, Tvdb, Imdb).`; }
      if (!validId(provider, value)) { return `${at}.ids.${provider}: "${value}" is not a valid ${provider} ID.`; }
    }
    kinds.set(title.key, title.kind);
  }
  for (const [o, order] of t.orders.entries()) {
    const at = `orders[${o}]`;
    if (!isObj(order)) { return `${at}: empty.`; }
    const x = only(order, ['name', 'presentation', 'ordering', 'hidden', 'entries']); if (x) { return `${at}: unknown property "${x}".`; }
    if (!text(order.name, MAX_NAME)) { return `${at}.name: 1 to ${MAX_NAME} characters.`; }
    if (!['grouped', 'flat'].includes(order.presentation)) { return `${at}.presentation: grouped or flat.`; }
    if (order.ordering !== undefined && !['manual', 'chronological'].includes(order.ordering)) { return `${at}.ordering: manual or chronological.`; }
    if (order.hidden !== undefined && typeof order.hidden !== 'boolean') { return `${at}.hidden: true or false.`; }
    if (order.hidden && o === 0) { return `${at}.hidden: the first order is the default and cannot be hidden.`; }
    if (!Array.isArray(order.entries)) { return `${at}.entries: required.`; }
    let count = 0, details = 0;
    const seen = new Set();
    const item = (e, where) => {
      const y = only(e, ['item', 'category', 'anchor', 'date', 'name', 'hidden']); if (y) { return `${where}: an item entry has only item, category, anchor, date, name and hidden.`; }
      if (!kinds.has(e.item)) { return `${where}: no title has the key "${e.item}".`; }
      if (kinds.get(e.item) === 'series') { return `${where}: "${e.item}" is a series; use a series or season entry.`; }
      if (e.category !== undefined && !CATEGORIES.includes(e.category)) { return `${where}.category: movie, special, ova, short, featurette or other.`; }
      if (e.date !== undefined && !validDate(e.date)) { return `${where}.date: "${e.date}" is not a date (YYYY-MM-DD, 1900 to 2200).`; }
      if (e.name !== undefined && !text(e.name, MAX_NAME)) { return `${where}.name: 1 to ${MAX_NAME} characters.`; }
      if (e.hidden !== undefined && typeof e.hidden !== 'boolean') { return `${where}.hidden: true or false.`; }
      if (e.anchor !== undefined) {
        const a = e.anchor;
        if (!isObj(a) || only(a, ['series', 'season', 'episode', 'placement'])) { return `${where}.anchor: series, season, episode and placement only.`; }
        if (!kinds.has(a.series)) { return `${where}.anchor: no title has the key "${a.series}".`; }
        if (kinds.get(a.series) !== 'series') { return `${where}.anchor: "${a.series}" is not a series.`; }
        if (!validEpisode(a.season, a.episode)) { return `${where}.anchor: a season and episode number are required.`; }
        if (a.placement !== undefined && !['after', 'before'].includes(a.placement)) { return `${where}.anchor.placement: after or before.`; }
      }
      if (seen.has(`item:${e.item}`)) { return `${where}: "${e.item}" is already in this order.`; }
      seen.add(`item:${e.item}`);
      return null;
    };
    for (const [n, e] of order.entries.entries()) {
      const where = `${at}.entries[${n}]`;
      if (!isObj(e)) { return `${where}: empty.`; }
      const y = only(e, ENTRY_KEYS); if (y) { return `${where}: unknown property "${y}".`; }
      count++;
      if (e.group !== undefined) {
        if (only(e, ['group', 'kind', 'items', 'hidden'])) { return `${where}: a group entry has only group, kind, items and hidden.`; }
        if (!text(e.group, MAX_NAME)) { return `${where}.group: a name of 1 to ${MAX_NAME} characters.`; }
        if (!GROUP_KINDS.includes(e.kind)) { return `${where}.kind: category, arc, era or virtualSeason.`; }
        if (e.hidden !== undefined && typeof e.hidden !== 'boolean') { return `${where}.hidden: true or false.`; }
        if (!Array.isArray(e.items)) { return `${where}.items: required (it may be empty).`; }
        for (const [c, child] of e.items.entries()) {
          count++;
          if (!isObj(child) || child.item === undefined) { return `${where}.items[${c}]: a group holds item entries only.`; }
          const p = item(child, `${where}.items[${c}]`); if (p) { return p; }
        }
        continue;
      }
      if (e.kind !== undefined || e.items !== undefined) { return `${where}: kind and items belong to group entries.`; }
      const shapes = ['series', 'season', 'item'].filter((k) => e[k] !== undefined).length;
      if (shapes !== 1) { return `${where}: exactly one of series, season, item or group is needed.`; }
      if (e.item !== undefined) { const p = item(e, where); if (p) { return p; } continue; }
      const key = e.series ?? e.season;
      if (!kinds.has(key)) { return `${where}: no title has the key "${key}".`; }
      if (kinds.get(key) !== 'series') { return `${where}: "${key}" is a ${kinds.get(key)}, not a series.`; }
      if (e.category !== undefined || e.anchor !== undefined || e.date !== undefined) { return `${where}: category, anchor and date belong to item entries.`; }
      if (e.hidden !== undefined && typeof e.hidden !== 'boolean') { return `${where}.hidden: true or false.`; }
      let onlySeason = null;
      if (e.series !== undefined) {
        if (e.number !== undefined || e.first !== undefined || e.last !== undefined) { return `${where}: number, first and last belong to season entries.`; }
        if (e.name !== undefined) { return `${where}.name: a series entry names its seasons with seasonNames.`; }
        if (seen.has(`series:${key}`)) { return `${where}: the series "${key}" is already in this order.`; }
        seen.add(`series:${key}`);
        if (e.seasonNames !== undefined) {
          if (!isObj(e.seasonNames)) { return `${where}.seasonNames: an object of season number to name.`; }
          for (const [s, name] of Object.entries(e.seasonNames)) {
            if (!/^-?\d+$/.test(s) || +s < MIN_SEASON || +s > MAX_SEASON) { return `${where}.seasonNames: "${s}" is not a season number.`; }
            if (!text(name, MAX_NAME)) { return `${where}.seasonNames.${s}: 1 to ${MAX_NAME} characters.`; }
          }
        }
        if (e.hiddenSeasons !== undefined) {
          if (!Array.isArray(e.hiddenSeasons)) { return `${where}.hiddenSeasons: a list of season numbers.`; }
          const hs = new Set();
          for (const s of e.hiddenSeasons) { if (!isInt(s) || s < MIN_SEASON || s > MAX_SEASON || hs.has(s)) { return `${where}.hiddenSeasons: ${s} is not a season number, or is listed twice.`; } hs.add(s); }
        }
      } else {
        if (e.seasonNames !== undefined || e.hiddenSeasons !== undefined) { return `${where}: seasonNames and hiddenSeasons belong to series entries; a season entry uses name and hidden.`; }
        if (!isInt(e.number) || e.number < MIN_SEASON || e.number > MAX_SEASON) { return `${where}.number: a season number is required.`; }
        if (!validRange(e.first, e.last)) { return `${where}: first and last need numbers from 0 to ${MAX_EPISODE}, and first cannot come after last.`; }
        if (e.name !== undefined && !text(e.name, MAX_NAME)) { return `${where}.name: 1 to ${MAX_NAME} characters.`; }
        const k = `season:${key}:${e.number}:${e.first ?? ''}:${e.last ?? ''}`;
        if (seen.has(k)) { return `${where}: this season with the same range is already in this order.`; }
        seen.add(k);
        onlySeason = e.number;
      }
      if (e.dates !== undefined && !Array.isArray(e.dates)) { return `${where}.dates: a list.`; }
      if (e.hiddenEpisodes !== undefined && !Array.isArray(e.hiddenEpisodes)) { return `${where}.hiddenEpisodes: a list.`; }
      const eps = new Set();
      for (const d of e.dates ?? []) {
        if (!isObj(d) || only(d, ['season', 'episode', 'date']) || !validEpisode(d.season, d.episode)) { return `${where}.dates: a season and episode number are required.`; }
        if (onlySeason !== null && d.season !== onlySeason) { return `${where}.dates: season ${d.season} is not season ${onlySeason}.`; }
        if (!validDate(d.date)) { return `${where}.dates: "${d.date}" is not a date (YYYY-MM-DD, 1900 to 2200).`; }
        if (eps.has(`${d.season}/${d.episode}`)) { return `${where}.dates: S${d.season}E${d.episode} is listed twice.`; }
        eps.add(`${d.season}/${d.episode}`); details++;
      }
      const hidden = new Set();
      for (const d of e.hiddenEpisodes ?? []) {
        if (!isObj(d) || only(d, ['season', 'episode']) || !validEpisode(d.season, d.episode)) { return `${where}.hiddenEpisodes: a season and episode number are required.`; }
        if (onlySeason !== null && d.season !== onlySeason) { return `${where}.hiddenEpisodes: season ${d.season} is not season ${onlySeason}.`; }
        if (hidden.has(`${d.season}/${d.episode}`)) { return `${where}.hiddenEpisodes: S${d.season}E${d.episode} is listed twice.`; }
        hidden.add(`${d.season}/${d.episode}`); details++;
      }
    }
    if (count > MAX_NODES) { return `${at}: at most ${MAX_NODES} entries.`; }
    if (details > MAX_DETAILS) { return `${at}: at most ${MAX_DETAILS} date corrections and hidden episodes.`; }
  }
  return null;
}

// Reads a template from text: size, strict JSON, then the rules. Returns { template } or { problem }.
// Community policy, on top of the format rules: the shared collection carries no links or e-mail addresses, so a
// template cannot be used to advertise or to send people elsewhere. Applies to every text in the template.
const LINK = /\b(?:https?|ftp):\/\/|\bwww\.[a-z0-9-]+\.|\b[a-z0-9-]+\.(?:com|net|org|io|xyz|ru|cn|top|link|click|info|biz|me|tv|gg|co|ly|to|cc)\/\S|[\w.+-]+@[a-z0-9-]+(?:\.[a-z0-9-]+)*\.[a-z]{2,}/i;
export function policyProblem(template) {
  const found = [];
  const walk = (value, at) => {
    if (typeof value === 'string') { if (LINK.test(value)) { found.push(at); } return; }
    if (Array.isArray(value)) { value.forEach((v, i) => walk(v, `${at}[${i}]`)); return; }
    if (value && typeof value === 'object') { for (const [k, v] of Object.entries(value)) { walk(v, at ? `${at}.${k}` : k); } }
  };
  walk(template, '');
  return found.length ? `Links and e-mail addresses are not allowed in community templates (found in ${found.slice(0, 3).join(', ')}${found.length > 3 ? ', …' : ''}). Put them in a comment on the issue instead.` : null;
}

// A template for the community collection: the format rules, then the community policy.
export function readCommunityTemplate(raw) {
  const result = readTemplate(raw);
  if (result.problem) { return result; }
  const problem = policyProblem(result.template);
  return problem ? { problem } : result;
}

export function readTemplate(raw) {
  if (Buffer.byteLength(raw, 'utf8') > MAX_BYTES) { return { problem: `The template is larger than ${MAX_BYTES / 1024 / 1024} MB.` }; }
  let template;
  try { template = parseStrict(raw, { integers: true }); } catch (e) { return { problem: `The template is not valid JSON: ${e.message}.` }; }
  // Never throws: one malformed submission must not break the checks of the others that compare against it.
  let problem;
  try { problem = validateTemplate(template); } catch (e) { problem = `The template could not be checked: ${e.message}.`; }
  return problem ? { problem } : { template };
}

// The template JSON in a submission issue: the issue form's "Template" field (a ```json block), else the first ```json block, else the whole body.
export function extractTemplate(body) {
  const text = (body || '').replace(/\r\n/g, '\n');
  const section = /^###[ \t]*Template[ \t]*\n+([\s\S]*?)(?=\n###\s|(?![\s\S]))/m.exec(text); // exactly "Template", not "Template link"
  const from = section ? section[1] : text;
  const fenced = /```(?:json)?\s*\n([\s\S]*?)\n```/.exec(from);
  const raw = (fenced ? fenced[1] : from).trim();
  return raw.startsWith('{') ? raw : null;
}

// ---- large templates, submitted as a link to a GitHub gist (an issue holds at most 65,536 characters)

const NO_RESPONSE = /^_No response_$/;
const GIST = /^https:\/\/gist\.github\.com\/(?:([A-Za-z0-9](?:[A-Za-z0-9-]{0,38}))\/)?([0-9a-f]{20,32})(?:\/([0-9a-f]{40}))?\/?$/;

// The "Template link" field of the form: null when empty, else the gist's ID (and a revision, when the link names one).
export function extractGistLink(body) {
  const text = (body || '').replace(/\r\n/g, '\n');
  const section = /^###[ \t]*Template link[^\n]*\n+([\s\S]*?)(?=\n###\s|(?![\s\S]))/m.exec(text);
  const value = section ? section[1].trim() : '';
  if (!value || NO_RESPONSE.test(value)) { return null; }
  const match = GIST.exec(value.split(/\s/)[0].replace(/[#?].*$/, ''));
  if (!match) { return { problem: 'The template link must be a GitHub gist, like https://gist.github.com/your-name/0123456789abcdef0123.' }; }
  return { user: match[1] || null, id: match[2], revision: match[3] || null };
}

// The template file of a gist, as GitHub's API returns it (GET /gists/{id}, or /gists/{id}/{revision} when pinned).
export function gistTemplate(gist, submitter, pinned = null) {
  if (!gist || typeof gist !== 'object') { return { problem: 'The gist was not found. Check the link, and that the gist was not deleted.' }; }
  if (gist.owner?.login && submitter && gist.owner.login.toLowerCase() !== String(submitter).toLowerCase()) {
    return { problem: `The gist belongs to ${gist.owner.login}. Submit a gist of your own.` };
  }
  const files = Object.values(gist.files || {});
  if (files.length !== 1) { return { problem: `The gist must hold exactly one file, the template; it holds ${files.length}.` }; }
  const [file] = files;
  if (!/\.json$/i.test(file.filename || '')) { return { problem: 'The gist\'s file must be a .json file (the template as saved by the plugin).' }; }
  if (file.truncated || (file.size ?? 0) > MAX_BYTES || typeof file.content !== 'string') { return { problem: `The template in the gist is larger than ${MAX_BYTES / 1024 / 1024} MB.` }; }
  const revision = pinned || gist.history?.[0]?.version;
  if (!/^[0-9a-f]{40}$/.test(revision || '')) { return { problem: 'The gist\'s revision could not be read.' }; }
  return { content: file.content, revision };
}

// The file a template is published as: stable per submission issue.
export function slugFor(name, issue) {
  const base = String(name).toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 60).replace(/-$/, '') || 'template';
  return `${base}-${issue}`;
}

// ---- spam and duplicates

// Unapproved submissions one person may have open at once; more are closed with an explanation (maintainers are exempt).
export const MAX_PENDING = 3;
// Two templates are possible duplicates when this share of the smaller one's titles is also in the other (or their names match).
export const DUPLICATE_SHARE = 0.8;

const normName = (name) => String(name || '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/[^a-z0-9]+/g, ' ').trim();
// One title's identities: kind with each provider ID. Two titles are the same title when they share any of them.
const titleIds = (title) => Object.entries(title.ids || {}).map(([provider, id]) => `${title.kind}:${provider.toLowerCase()}:${String(id).toLowerCase()}`);

// How much two templates overlap: titles of the smaller one found in the other, and whether their names are the same.
export function overlap(a, b) {
  const [small, large] = a.titles.length <= b.titles.length ? [a, b] : [b, a];
  const known = new Set(large.titles.flatMap(titleIds));
  const shared = small.titles.filter((t) => titleIds(t).some((id) => known.has(id))).length;
  const sameName = normName(a.name) !== '' && normName(a.name) === normName(b.name);
  return { shared, of: small.titles.length, sameName };
}

// Templates (published or submitted) that a new one may duplicate. others: [{ issue, name, published, template }]; the result lists them, best match first.
export function findDuplicates(template, others) {
  return others
    .map((o) => ({ ...o, ...overlap(template, o.template) }))
    .filter((o) => o.sameName || (o.shared > 0 && o.shared / o.of >= DUPLICATE_SHARE))
    .sort((x, y) => (y.shared / y.of) - (x.shared / x.of) || Number(y.published) - Number(x.published) || x.issue - y.issue);
}

// The canonical bytes of a published template (the index records their SHA-256).
export const canonical = (template) => `${JSON.stringify(template, null, 2)}\n`;

const RATE = /(?:^|\s)\/rate\s+([1-5])(?:\s*\/\s*5)?\b/i;
const clip = (s, n) => (s.length <= n ? s : `${s.slice(0, n - 1).trimEnd()}…`);
// Plain text for a review excerpt: code blocks, images, links' targets and markup characters left out; the plugin shows it as text anyway.
export function plain(markdown) {
  return markdown.replace(/```[\s\S]*?```/g, ' ').replace(/!\[[^\]]*\]\([^)]*\)/g, ' ').replace(/\[([^\]]*)\]\([^)]*\)/g, '$1')
    .replace(/<[^>]*>/g, ' ').replace(/https?:\/\/\S+/g, ' ').replace(/[#>*_`~|]/g, '').replace(RATE, ' ').replace(/\s+/g, ' ').trim();
}

// Votes, ratings and reviews of one published template, from its submission issue.
// Votes: one per GitHub user (👍 or 👎; a user with both counts for neither), the submitter's own left out.
// Ratings: "/rate N" in a comment, the latest per user, the submitter's own left out. Reviews: comments with at least 20 characters of text.
export function summarize({ submitter, reactions = [], comments = [] }) {
  const isBot = (u) => !u || u.type === 'Bot' || /\[bot\]$/.test(u.login);
  const votes = new Map();
  for (const r of reactions) {
    if (isBot(r.user) || r.user.login === submitter || !['+1', '-1'].includes(r.content)) { continue; }
    const v = votes.get(r.user.login) ?? new Set(); v.add(r.content); votes.set(r.user.login, v);
  }
  let up = 0, down = 0;
  for (const v of votes.values()) { if (v.size === 1) { if (v.has('+1')) { up++; } else { down++; } } }
  const ratings = new Map();
  const reviews = [];
  for (const c of [...comments].sort((a, b) => a.created_at.localeCompare(b.created_at))) {
    if (isBot(c.user) || c.user.login === submitter) { continue; }
    const m = RATE.exec(c.body || '');
    if (m) { ratings.set(c.user.login, +m[1]); }
    const body = plain(c.body || '');
    if (body.length >= 20) { reviews.push({ author: c.user.login, rating: m ? +m[1] : undefined, text: clip(body, 500), date: c.created_at }); }
  }
  const values = [...ratings.values()];
  return {
    votesUp: up, votesDown: down,
    rating: values.length ? Math.round((values.reduce((a, b) => a + b, 0) / values.length) * 10) / 10 : undefined,
    ratings: values.length, reviews: reviews.length,
    latestReviews: reviews.slice(-3).reverse()
  };
}

// The index the plugin reads.
// The fields summarize() contributes to an index entry.
export const SUMMARY_KEYS = ['votesUp', 'votesDown', 'rating', 'ratings', 'reviews', 'latestReviews'];

// A template's votes and reviews when GitHub could not be read: the previous index entry's, so a temporary API failure
// does not reset them; null if there is none for that template and issue (then the caller decides).
export function previousSummary(previousIndex, slug, issue) {
  const entry = previousIndex?.templates?.find?.((t) => t.slug === slug && t.issue === issue);
  if (!entry) { return null; }
  return Object.fromEntries(SUMMARY_KEYS.filter((k) => entry[k] !== undefined).map((k) => [k, entry[k]]));
}

export function buildIndex(entries, now = new Date()) {
  const templates = entries.map((e) => ({
    slug: e.slug, name: e.template.name, ...(e.template.description ? { description: clip(e.template.description, MAX_DESCRIPTION) } : {}),
    titles: e.template.titles.length, orders: e.template.orders.length, sha256: e.sha256, issue: e.issue,
    ...e.summary, ...(e.submitter ? { submitter: e.submitter } : {}), ...(e.approvedAt ? { approvedAt: e.approvedAt } : {})
  })).sort((a, b) => a.slug.localeCompare(b.slug));
  return { format: INDEX_FORMAT, indexVersion: 1, generatedAt: now.toISOString(), templates };
}
