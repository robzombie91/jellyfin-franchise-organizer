// Keeps the plugin's version in step across the files that carry it, with CHANGELOG.md as the one place release
// notes are written.
//
//   node tools/release/set-version.mjs check
//       Fails, listing every problem, unless the project file, meta.json and build.yaml agree on the version,
//       build.yaml's changelog starts with it, CHANGELOG.md has a "## <version> — <date>" heading, and manifest.json
//       lists nothing newer. Reads only; run by CI on every push.
//
//   node tools/release/set-version.mjs bump <a.b.c.d> [--summary "<one line>"]
//       Before building: sets <Version> in the project file, "version" in meta.json, and version and changelog in
//       build.yaml. Write the CHANGELOG.md section first: the summary defaults to its first paragraph.
//
//   node tools/release/set-version.mjs manifest <a.b.c.d> [--summary "<one line>"] [--timestamp <ISO 8601>]
//       After packaging packages/<version>/: adds the version as the first manifest.json entry, with the zip's MD5
//       (or updates that entry if it is already first, after a rebuild).
//
// Edits only the version lines it names and leaves the rest of each file as it was. packages/<version>/release-notes.md
// and SHA256SUMS stay as they are made today; verify-release.mjs still checks the whole candidate.
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = fileURLToPath(new URL('../../', import.meta.url));
const REPO = 'robzombie91/jellyfin-franchise-organizer';
const PROJECT = 'src/Jellyfin.Plugin.FranchiseOrganizer';
export const FILES = {
  project: `${PROJECT}/Jellyfin.Plugin.FranchiseOrganizer.csproj`,
  meta: `${PROJECT}/meta.json`,
  yaml: 'build.yaml',
  changelog: 'CHANGELOG.md',
  manifest: 'manifest.json',
};

const VERSION = /^\d+\.\d+\.\d+\.\d+$/;
const PATTERNS = {
  project: /<Version>([^<]*)<\/Version>/,
  meta: /("version"\s*:\s*")([^"]*)(")/,
  yamlVersion: /^(version: ")([^"]*)(")$/m,
  yamlChangelog: /^changelog: "(.*)"$/m,
};

export function compareVersions(a, b) {
  const x = a.split('.').map(Number);
  const y = b.split('.').map(Number);
  for (let i = 0; i < 4; i++) { if (x[i] !== y[i]) { return x[i] < y[i] ? -1 : 1; } }
  return 0;
}

const escapeRegex = (s) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
const yamlQuote = (s) => s.replace(/\\/g, '\\\\').replace(/"/g, '\\"');

// Plain text for build.yaml and the manifest: no Markdown emphasis or code marks, one line.
export function plain(markdown) {
  return markdown.replace(/\*\*|__|`/g, '').replace(/\[([^\]]*)\]\([^)]*\)/g, '$1').replace(/\s+/g, ' ').trim();
}

// The CHANGELOG.md section of a version: its date and its first paragraph (the summary above the bullet list).
export function changelogEntry(changelog, version) {
  const lines = changelog.split(/\r?\n/);
  const heading = new RegExp(`^## ${escapeRegex(version)} — (\\d{4}-\\d{2}-\\d{2})\\s*$`);
  const start = lines.findIndex((l) => heading.test(l));
  if (start < 0) { return null; }
  const date = heading.exec(lines[start])[1];
  const paragraph = [];
  for (const line of lines.slice(start + 1)) {
    if (line.startsWith('## ')) { break; }
    if (!line.trim()) { if (paragraph.length) { break; } continue; }
    if (/^\s*([-*+]|\d+\.)\s/.test(line) || line.startsWith('#')) { break; }
    paragraph.push(line.trim());
  }
  return { date, summary: plain(paragraph.join(' ')) };
}

function files(dir) {
  const read = (key) => readFileSync(join(dir, FILES[key]), 'utf8');
  return {
    read,
    write: (key, text) => writeFileSync(join(dir, FILES[key]), text),
    has: (path) => existsSync(join(dir, path)),
    bytes: (path) => readFileSync(join(dir, path)),
  };
}

// The version each file carries (null where it cannot be found).
export function versions(dir = ROOT) {
  const { read } = files(dir);
  const yaml = read('yaml');
  return {
    project: PATTERNS.project.exec(read('project'))?.[1] ?? null,
    meta: JSON.parse(read('meta')).version ?? null,
    yaml: PATTERNS.yamlVersion.exec(yaml)?.[2] ?? null,
  };
}

export function check(dir = ROOT) {
  const problems = [];
  const { read } = files(dir);
  const found = versions(dir);
  for (const [where, v] of Object.entries(found)) {
    if (v === null) { problems.push(`${FILES[where]}: no version found`); }
  }
  if (problems.length) { return problems; }
  const version = found.project;
  if (found.meta !== version || found.yaml !== version) {
    problems.push(`versions disagree: project file ${found.project}, meta.json ${found.meta}, build.yaml ${found.yaml}`);
    return problems;
  }
  if (!VERSION.test(version)) { problems.push(`version "${version}" is not a.b.c.d`); }
  const changelog = PATTERNS.yamlChangelog.exec(read('yaml'))?.[1] ?? '';
  if (!changelog.startsWith(`${version}: `)) { problems.push(`build.yaml changelog does not start with "${version}: "`); }
  if (!changelogEntry(read('changelog'), version)) { problems.push(`CHANGELOG.md has no "## ${version} — <date>" heading`); }
  const newest = JSON.parse(read('manifest'))[0]?.versions?.[0]?.version;
  if (newest && VERSION.test(newest) && VERSION.test(version) && compareVersions(newest, version) > 0) {
    problems.push(`manifest.json already lists ${newest}, newer than ${version}`);
  }
  return problems;
}

export function bump(version, { summary, dir = ROOT } = {}) {
  if (!VERSION.test(version)) { throw new Error(`"${version}" is not a.b.c.d`); }
  const { read, write } = files(dir);
  const current = versions(dir).project;
  if (current && VERSION.test(current) && compareVersions(version, current) < 0) {
    throw new Error(`${version} is older than the current version ${current}`);
  }
  const entry = changelogEntry(read('changelog'), version);
  if (!entry) { throw new Error(`write the CHANGELOG.md section first: no "## ${version} — <date>" heading`); }
  const line = plain(summary ?? entry.summary);
  if (!line) { throw new Error(`the CHANGELOG.md section of ${version} has no summary paragraph above its list; pass --summary`); }

  const replace = (key, pattern, by) => {
    const text = read(key);
    if (!pattern.test(text)) { throw new Error(`${FILES[key]}: version line not found`); }
    const next = text.replace(pattern, by);
    if (next !== text) { write(key, next); return true; }
    return false;
  };
  const changed = [];
  if (replace('project', PATTERNS.project, () => `<Version>${version}</Version>`)) { changed.push(FILES.project); }
  if (replace('meta', PATTERNS.meta, (_, a, __, c) => `${a}${version}${c}`)) { changed.push(FILES.meta); }
  const yaml = read('yaml');
  if (!PATTERNS.yamlVersion.test(yaml)) { throw new Error('build.yaml: version line not found'); }
  if (!PATTERNS.yamlChangelog.test(yaml)) { throw new Error('build.yaml: changelog line not found'); }
  const nextYaml = yaml
    .replace(PATTERNS.yamlVersion, (_, a, __, c) => `${a}${version}${c}`)
    .replace(PATTERNS.yamlChangelog, () => `changelog: "${yamlQuote(`${version}: ${line}`)}"`);
  if (nextYaml !== yaml) { write('yaml', nextYaml); changed.push(FILES.yaml); }
  return { version, summary: line, changed };
}

export function manifest(version, { summary, timestamp, dir = ROOT } = {}) {
  if (!VERSION.test(version)) { throw new Error(`"${version}" is not a.b.c.d`); }
  const { read, write, has, bytes } = files(dir);
  const found = versions(dir);
  if (found.meta !== version) { throw new Error(`meta.json is at ${found.meta}; run "bump ${version}" and package first`); }
  const zipName = `FranchiseOrganizer_${version}.zip`;
  const zipPath = `packages/${version}/${zipName}`;
  if (!has(zipPath)) { throw new Error(`${zipPath} is missing; package the release first`); }
  const entry = changelogEntry(read('changelog'), version);
  const line = plain(summary ?? entry?.summary ?? '');
  if (!line) { throw new Error(`no summary for ${version}: add a CHANGELOG.md section or pass --summary`); }
  const when = timestamp ?? new Date().toISOString().replace(/\.\d{3}Z$/, 'Z');
  if (Number.isNaN(Date.parse(when))) { throw new Error(`"${when}" is not a timestamp`); }

  const text = read('manifest');
  const eol = text.includes('\r\n') ? '\r\n' : '\n';
  const bom = text.startsWith('\uFEFF') ? '\uFEFF' : '';
  const data = JSON.parse(text.slice(bom.length));
  // Re-serialising is safe only if it reproduces the file as it is; otherwise stop rather than reformat it.
  const serialise = (value) => bom + JSON.stringify(value, null, 2).replace(/\n/g, eol) + (/\r?\n$/.test(text) ? eol : '');
  if (serialise(data) !== text) { throw new Error('manifest.json is not formatted as JSON.stringify(…, null, 2) writes it; edit it by hand'); }

  const guid = JSON.parse(read('meta')).guid;
  const plugin = data.find((p) => p.guid === guid);
  if (!plugin) { throw new Error(`manifest.json has no plugin with GUID ${guid}`); }
  const record = {
    version,
    changelog: line,
    targetAbi: JSON.parse(read('meta')).targetAbi,
    sourceUrl: `https://github.com/${REPO}/releases/download/v${version}/${zipName}`,
    checksum: createHash('md5').update(bytes(zipPath)).digest('hex').toUpperCase(),
    timestamp: when,
  };
  const at = plugin.versions.findIndex((v) => v.version === version);
  if (at > 0) { throw new Error(`manifest.json already lists ${version}, and not as its newest version`); }
  if (at < 0 && plugin.versions[0] && compareVersions(plugin.versions[0].version, version) > 0) {
    throw new Error(`manifest.json already lists ${plugin.versions[0].version}, newer than ${version}`);
  }
  if (at === 0) { plugin.versions[0] = record; } else { plugin.versions.unshift(record); }
  write('manifest', serialise(data));
  return { ...record, updated: at === 0 };
}

function option(args, name) {
  const i = args.indexOf(name);
  if (i < 0) { return undefined; }
  if (i + 1 >= args.length) { throw new Error(`${name} needs a value`); }
  return args.splice(i, 2)[1];
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const args = process.argv.slice(2);
  const usage = 'Usage: node tools/release/set-version.mjs check | bump <a.b.c.d> [--summary "..."] | manifest <a.b.c.d> [--summary "..."] [--timestamp <ISO>]';
  try {
    const summary = option(args, '--summary');
    const timestamp = option(args, '--timestamp');
    const [command, version, ...rest] = args;
    if (rest.length) { throw new Error(usage); }
    if (command === 'check' && !version) {
      const problems = check();
      if (problems.length) { for (const p of problems) { console.error(`::error::${p}`); } process.exit(1); }
      console.log(`Version files agree on ${versions().project}.`);
    } else if (command === 'bump' && version) {
      const result = bump(version, { summary });
      console.log(result.changed.length ? `Set ${version} in ${result.changed.join(', ')}.` : `Every file is already at ${version}.`);
      console.log(`build.yaml changelog: ${version}: ${result.summary}`);
      console.log(`Next: commit, build and package, then run "node tools/release/set-version.mjs manifest ${version}".`);
    } else if (command === 'manifest' && version) {
      const result = manifest(version, { summary, timestamp });
      console.log(`${result.updated ? 'Updated' : 'Added'} manifest.json entry ${version} (MD5 ${result.checksum}).`);
      console.log(`Next: node tools/release/verify-release.mjs ${version}`);
    } else {
      console.error(usage);
      process.exit(2);
    }
  } catch (e) {
    console.error(`::error::${e.message}`);
    process.exit(1);
  }
}
