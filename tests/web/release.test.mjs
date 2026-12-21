// tools/release/verify-release.mjs against a synthetic release candidate.
import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, mkdirSync, writeFileSync, readFileSync, rmSync, cpSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { verify, readZip, versionString } from '../../tools/release/verify-release.mjs';

const V = '9.8.7.6';
const GUID = 'c0f4c2a7-5d0e-4a53-9a63-1f6b7a9d2e48';
const utf16 = (s) => Buffer.from(s, 'utf16le');
// Enough of a PE file for the checks: the MZ signature and a version resource's strings.
const dll = (version = V) => Buffer.concat([Buffer.from('MZ'), Buffer.alloc(62), ...[['FileVersion', version], ['InternalName', 'Jellyfin.Plugin.FranchiseOrganizer.dll'], ['ProductVersion', `${version}+${'a'.repeat(40)}`], ['Assembly Version', version]].map(([k, v]) => Buffer.concat([utf16(`${k}\0\0`), utf16(`${v}\0`), Buffer.alloc(4)]))]);

function candidate({ change = () => {}, files = ['Jellyfin.Plugin.FranchiseOrganizer.dll', 'meta.json'], binary = dll() } = {}) {
  const dir = mkdtempSync(join(tmpdir(), 'fo-release-'));
  const project = join(dir, 'src/Jellyfin.Plugin.FranchiseOrganizer');
  mkdirSync(project, { recursive: true });
  const meta = `${JSON.stringify({ guid: GUID, name: 'Franchise Organizer', targetAbi: '12.4.0.0', version: V }, null, 2)}\n`;
  writeFileSync(join(dir, 'build.yaml'), `---\nname: "Franchise Organizer"\nguid: "${GUID}"\nversion: "${V}"\ntargetAbi: "12.4.0.0"\nchangelog: "${V}: fixes."\n`);
  writeFileSync(join(project, 'meta.json'), meta);
  writeFileSync(join(project, 'Jellyfin.Plugin.FranchiseOrganizer.csproj'), `<Project><PropertyGroup><Version>${V}</Version></PropertyGroup></Project>`);
  writeFileSync(join(project, 'Plugin.cs'), `public override Guid Id => new("${GUID}");`);
  writeFileSync(join(dir, 'CHANGELOG.md'), `# Changelog\n\n## ${V} — 2026-12-17\n\n- Fixes.\n`);
  const work = join(dir, 'zipwork');
  mkdirSync(work);
  writeFileSync(join(work, 'Jellyfin.Plugin.FranchiseOrganizer.dll'), binary);
  writeFileSync(join(work, 'meta.json'), meta);
  writeFileSync(join(work, 'extra.txt'), 'extra');
  const pkg = join(dir, 'packages', V);
  mkdirSync(pkg, { recursive: true });
  const zip = join(pkg, `FranchiseOrganizer_${V}.zip`);
  execFileSync('zip', ['-X', '-q', zip, ...files], { cwd: work });
  const bytes = readFileSync(zip);
  writeFileSync(join(pkg, 'SHA256SUMS'), `${createHash('sha256').update(bytes).digest('hex')}  FranchiseOrganizer_${V}.zip\n`);
  writeFileSync(join(pkg, 'release-notes.md'), `Franchise Organizer ${V} is a test.\n`);
  writeFileSync(join(dir, 'manifest.json'), JSON.stringify([{ guid: GUID, versions: [{ version: V, changelog: 'Fixes.', targetAbi: '12.4.0.0', sourceUrl: `https://github.com/robzombie91/jellyfin-franchise-organizer/releases/download/v${V}/FranchiseOrganizer_${V}.zip`, checksum: createHash('md5').update(bytes).digest('hex').toUpperCase(), timestamp: '2026-12-17T00:00:00Z' }] }]));
  change(dir);
  return dir;
}

const check = (options) => { const dir = candidate(options); try { return verify(V, { dir, git: false }); } finally { rmSync(dir, { recursive: true, force: true }); } };
const edit = (path, f) => (dir) => writeFileSync(join(dir, path), f(readFileSync(join(dir, path), 'utf8')));

test('a consistent release candidate passes', () => assert.deepEqual(check(), []));

test('the zip reader and the version resource reader read what zip(1) and the SDK write', () => {
  const dir = candidate();
  try {
    const files = readZip(readFileSync(join(dir, 'packages', V, `FranchiseOrganizer_${V}.zip`)));
    assert.deepEqual([...files.keys()].sort(), ['Jellyfin.Plugin.FranchiseOrganizer.dll', 'meta.json']);
    assert.equal(versionString(files.get('Jellyfin.Plugin.FranchiseOrganizer.dll'), 'Assembly Version'), V);
  } finally { rmSync(dir, { recursive: true, force: true }); }
  const real = readZip(readFileSync(new URL('../../packages/1.0.0.0/FranchiseOrganizer_1.0.0.0.zip', import.meta.url)));
  assert.equal(versionString(real.get('Jellyfin.Plugin.FranchiseOrganizer.dll'), 'Assembly Version'), '1.0.0.0');
});

test('every disagreement is reported', () => {
  const cases = [
    [{ change: edit('build.yaml', (s) => s.replace(`version: "${V}"`, 'version: "1.0.0.0"')) }, /build.yaml version/],
    [{ change: edit('src/Jellyfin.Plugin.FranchiseOrganizer/Plugin.cs', (s) => s.replace('c0f4', 'ffff')) }, /Plugin.cs guid/],
    [{ change: edit('CHANGELOG.md', (s) => s.replace(`## ${V}`, '## Unreleased')) }, /CHANGELOG/],
    [{ change: edit(`packages/${V}/SHA256SUMS`, (s) => `${s[0] === '0' ? '1' : '0'}${s.slice(1)}`) }, /SHA256SUMS/], // always a different first digit (the fixture's hash changes each run)
    [{ change: edit('manifest.json', (s) => s.replace(/"checksum":"[0-9A-F]+"/, '"checksum":"00"')) }, /manifest checksum/],
    [{ change: edit('manifest.json', (s) => s.replace(`/v${V}/`, '/v1.0.0.0/')) }, /manifest sourceUrl/],
    [{ change: edit('manifest.json', (s) => s.replace(`"version":"${V}"`, '"version":"1.0.0.0"')) }, /no entry/],
    [{ files: ['Jellyfin.Plugin.FranchiseOrganizer.dll', 'meta.json', 'extra.txt'] }, /zip contents/],
    [{ binary: dll('1.0.0.0') }, /DLL assembly version/],
    [{ change: (dir) => rmSync(join(dir, 'packages', V, 'release-notes.md')) }, /release-notes.md is missing/]
  ];
  for (const [options, expected] of cases) {
    const problems = check(options);
    assert.ok(problems.some((p) => expected.test(p)), `${expected}: ${JSON.stringify(problems)}`);
  }
});

test('the current version in the repository passes every check but the history one', () => {
  const root = new URL('../../', import.meta.url).pathname;
  const version = JSON.parse(readFileSync(join(root, 'src/Jellyfin.Plugin.FranchiseOrganizer/meta.json'), 'utf8')).version;
  const dir = mkdtempSync(join(tmpdir(), 'fo-release-real-'));
  try {
    for (const p of ['build.yaml', 'CHANGELOG.md', 'manifest.json', 'src/Jellyfin.Plugin.FranchiseOrganizer/meta.json', 'src/Jellyfin.Plugin.FranchiseOrganizer/Jellyfin.Plugin.FranchiseOrganizer.csproj', 'src/Jellyfin.Plugin.FranchiseOrganizer/Plugin.cs']) { cpSync(join(root, p), join(dir, p), { recursive: true }); }
    try { cpSync(join(root, 'packages', version), join(dir, 'packages', version), { recursive: true }); } catch { return; } // not packaged yet
    assert.deepEqual(verify(version, { dir, git: false }), []);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});
