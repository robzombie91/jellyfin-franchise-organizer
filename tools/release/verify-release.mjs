// Checks a release candidate before it is published. Usage: node tools/release/verify-release.mjs <version>
// Exits non-zero, listing every problem, if any check fails. Reads only the repository; writes nothing.
//
// - build.yaml, the project file, meta.json and manifest.json agree on version, GUID and target ABI;
// - packages/<version>/ holds the zip, SHA256SUMS (matching) and release-notes.md, and CHANGELOG.md has the version;
// - the zip holds exactly the plugin DLL and meta.json, its meta.json is the repository's, and the DLL's version
//   resource names the plugin at this version;
// - the manifest entry for the version points at this release and carries the zip's MD5;
// - the DLL records the commit it was built from, and nothing but packages/ and manifest.json changed since.
import { readFileSync, existsSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { inflateRawSync } from 'node:zlib';
import { execFileSync } from 'node:child_process';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../../', import.meta.url));
const REPO = 'robzombie91/jellyfin-franchise-organizer';
const DLL = 'Jellyfin.Plugin.FranchiseOrganizer.dll';
const PROJECT = 'src/Jellyfin.Plugin.FranchiseOrganizer';

// The entries of a zip file: name -> bytes. Stored and deflated entries only, which is what zip(1) writes.
export function readZip(buffer) {
  const end = buffer.lastIndexOf(Buffer.from([0x50, 0x4b, 0x05, 0x06]));
  if (end < 0) { throw new Error('not a zip file'); }
  const count = buffer.readUInt16LE(end + 10);
  let at = buffer.readUInt32LE(end + 16);
  const files = new Map();
  for (let i = 0; i < count; i++) {
    if (buffer.readUInt32LE(at) !== 0x02014b50) { throw new Error('corrupt zip directory'); }
    const method = buffer.readUInt16LE(at + 10);
    const compressed = buffer.readUInt32LE(at + 20);
    const size = buffer.readUInt32LE(at + 24);
    const nameLength = buffer.readUInt16LE(at + 28);
    const extra = buffer.readUInt16LE(at + 30);
    const comment = buffer.readUInt16LE(at + 32);
    const local = buffer.readUInt32LE(at + 42);
    const name = buffer.toString('utf8', at + 46, at + 46 + nameLength);
    const start = local + 30 + buffer.readUInt16LE(local + 26) + buffer.readUInt16LE(local + 28);
    const raw = buffer.subarray(start, start + compressed);
    if (method !== 0 && method !== 8) { throw new Error(`${name}: unsupported compression ${method}`); }
    const data = method === 0 ? raw : inflateRawSync(raw);
    if (data.length !== size) { throw new Error(`${name}: size mismatch`); }
    files.set(name, data);
    at += 46 + nameLength + extra + comment;
  }
  return files;
}

// A string from a PE file's version resource (UTF-16LE key, then the value after its padding).
export function versionString(dll, key) {
  const text = dll.toString('utf16le');
  const m = new RegExp(`${key}\\u0000+([^\\u0000]+)\\u0000`).exec(text);
  return m ? m[1] : null;
}

export function verify(version, { dir = root, git = true } = {}) {
  const problems = [];
  const fail = (message) => problems.push(message);
  const read = (path) => readFileSync(join(dir, path));
  const text = (path) => read(path).toString('utf8');
  const has = (path) => existsSync(join(dir, path));
  const same = (what, a, b) => { if (a !== b) { fail(`${what}: "${a}" is not "${b}"`); } };

  const yaml = text('build.yaml');
  const yamlKey = (key) => new RegExp(`^${key}: "([^"]*)"`, 'm').exec(yaml)?.[1];
  const meta = JSON.parse(text(`${PROJECT}/meta.json`));
  const project = /<Version>([^<]+)<\/Version>/.exec(text(`${PROJECT}/Jellyfin.Plugin.FranchiseOrganizer.csproj`))?.[1];
  const pluginId = /public override Guid Id => new\("([0-9a-f-]+)"\)/.exec(text(`${PROJECT}/Plugin.cs`))?.[1];
  same('build.yaml version', yamlKey('version'), version);
  same('project version', project, version);
  same('meta.json version', meta.version, version);
  same('meta.json guid', meta.guid, yamlKey('guid'));
  same('Plugin.cs guid', pluginId, yamlKey('guid'));
  same('meta.json targetAbi', meta.targetAbi, yamlKey('targetAbi'));
  if (!new RegExp(`^${version.replace(/\./g, '\\.')}: `).test(/^changelog: "(.*)"$/m.exec(yaml)?.[1] ?? '')) { fail('build.yaml changelog does not start with this version'); }
  if (!new RegExp(`^## ${version.replace(/\./g, '\\.')} — \\d{4}-\\d{2}-\\d{2}$`, 'm').test(text('CHANGELOG.md'))) { fail(`CHANGELOG.md has no "## ${version} — <date>" heading`); }

  const pkg = `packages/${version}`;
  const zipName = `FranchiseOrganizer_${version}.zip`;
  for (const f of [zipName, 'SHA256SUMS', 'release-notes.md']) { if (!has(`${pkg}/${f}`)) { fail(`${pkg}/${f} is missing`); } }
  if (problems.some((p) => p.startsWith(pkg))) { return problems; }
  const zip = read(`${pkg}/${zipName}`);
  const sha256 = createHash('sha256').update(zip).digest('hex');
  const md5 = createHash('md5').update(zip).digest('hex').toUpperCase();
  same('SHA256SUMS', text(`${pkg}/SHA256SUMS`).trim(), `${sha256}  ${zipName}`);
  if (!text(`${pkg}/release-notes.md`).startsWith(`Franchise Organizer ${version} `)) { fail('release-notes.md does not start with "Franchise Organizer <version> "'); }

  let files;
  try { files = readZip(zip); } catch (e) { fail(`${zipName}: ${e.message}`); return problems; }
  same('zip contents', [...files.keys()].sort().join(', '), [DLL, 'meta.json'].sort().join(', '));
  if (files.has('meta.json')) { same('meta.json in the zip', files.get('meta.json').toString('utf8'), text(`${PROJECT}/meta.json`)); }
  const dll = files.get(DLL);
  let built = null;
  if (dll) {
    if (dll.readUInt16LE(0) !== 0x5a4d) { fail(`${DLL} is not a PE file`); }
    same('DLL assembly version', versionString(dll, 'Assembly Version'), version);
    same('DLL file version', versionString(dll, 'FileVersion'), version);
    same('DLL internal name', versionString(dll, 'InternalName'), DLL);
    const informational = versionString(dll, 'ProductVersion') ?? '';
    built = /\+([0-9a-f]{40})$/.exec(informational)?.[1] ?? null;
    if (!informational.startsWith(version)) { fail(`DLL product version "${informational}" is not ${version}`); }
  }

  const manifest = JSON.parse(text('manifest.json'));
  const plugin = manifest.find?.((p) => p.guid === yamlKey('guid'));
  const entry = plugin?.versions?.find((v) => v.version === version);
  if (!entry) { fail(`manifest.json has no entry for ${version}`); } else {
    same('manifest checksum (MD5 of the zip)', entry.checksum, md5);
    same('manifest sourceUrl', entry.sourceUrl, `https://github.com/${REPO}/releases/download/v${version}/${zipName}`);
    same('manifest targetAbi', entry.targetAbi, yamlKey('targetAbi'));
    if (plugin.versions[0] !== entry) { fail(`${version} is not the first (newest) manifest entry`); }
    if (!entry.changelog) { fail('manifest entry has no changelog'); }
  }

  if (git && dll) {
    if (!built) { fail('the DLL does not record the commit it was built from'); } else {
      const run = (...args) => execFileSync('git', args, { cwd: dir, encoding: 'utf8' }).trim();
      try { run('merge-base', '--is-ancestor', built, 'HEAD'); } catch { fail(`the DLL was built from ${built.slice(0, 7)}, which is not in this history`); return problems; }
      const changed = run('diff', '--name-only', built, 'HEAD').split('\n').filter(Boolean).filter((f) => !f.startsWith(`${pkg}/`) && f !== 'manifest.json');
      if (changed.length) { fail(`changed since the DLL was built from ${built.slice(0, 7)}: ${changed.slice(0, 10).join(', ')}`); }
    }
  }
  return problems;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const version = process.argv[2];
  if (!/^\d+\.\d+\.\d+\.\d+$/.test(version || '')) { console.error('Usage: node tools/release/verify-release.mjs <a.b.c.d>'); process.exit(2); }
  const problems = verify(version);
  if (problems.length) { for (const p of problems) { console.error(`::error::${p}`); } process.exit(1); }
  console.log(`Release ${version}: every check passed.`);
}
