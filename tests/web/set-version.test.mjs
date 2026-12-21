import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, mkdirSync, writeFileSync, readFileSync, rmSync, cpSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { FILES, check, bump, manifest, versions, changelogEntry, compareVersions, plain } from '../../tools/release/set-version.mjs';

const GUID = 'c0f4c2a7-5d0e-4a53-9a63-1f6b7a9d2e48';
const OLD = '1.0.0.4';
const NEW = '1.0.0.5';

function repo({ changelogVersion = NEW } = {}) {
  const dir = mkdtempSync(join(tmpdir(), 'fo-set-version-'));
  mkdirSync(join(dir, 'src/Jellyfin.Plugin.FranchiseOrganizer'), { recursive: true });
  writeFileSync(join(dir, FILES.project), `<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <Version>${OLD}</Version>\n  </PropertyGroup>\n</Project>\n`);
  writeFileSync(join(dir, FILES.meta), `{\n  "guid": "${GUID}",\n  "targetAbi": "12.4.0.0",\n  "version": "${OLD}",\n  "status": "Active"\n}\n`);
  writeFileSync(join(dir, FILES.yaml), `---\nname: "Franchise Organizer"\nguid: "${GUID}"\nversion: "${OLD}"\ntargetAbi: "12.4.0.0"\nchangelog: "${OLD}: older notes. 1.0.0.3: even older."\n`);
  writeFileSync(join(dir, FILES.changelog), `# Changelog\n\n## ${changelogVersion} — 2026-12-21\n\nA **small** fix with \`code\`\nover two lines.\n\n- Detail.\n\n## ${OLD} — 2026-12-17\n\nOlder notes.\n`);
  const manifestData = [{ guid: GUID, name: 'Franchise Organizer', versions: [{ version: OLD, changelog: 'Older notes.', targetAbi: '12.4.0.0', sourceUrl: 'x', checksum: 'AB', timestamp: '2026-12-17T18:00:00Z' }] }];
  writeFileSync(join(dir, FILES.manifest), `${JSON.stringify(manifestData, null, 2)}\n`);
  return dir;
}

const read = (dir, key) => readFileSync(join(dir, FILES[key]), 'utf8');

test('compareVersions and plain', () => {
  assert.equal(compareVersions('1.0.0.10', '1.0.0.9'), 1);
  assert.equal(compareVersions('1.0.0.4', '1.0.0.4'), 0);
  assert.equal(compareVersions('0.9.9.9', '1.0.0.0'), -1);
  assert.equal(plain('A **bold** `x` [link](http://e)\n line'), 'A bold x link line');
});

test('changelogEntry reads the date and the first paragraph only', () => {
  const dir = repo();
  try {
    assert.deepEqual(changelogEntry(read(dir, 'changelog'), NEW), { date: '2026-12-21', summary: 'A small fix with code over two lines.' });
    assert.equal(changelogEntry(read(dir, 'changelog'), '9.9.9.9'), null);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('bump sets every version line and leaves the rest of each file alone', () => {
  const dir = repo();
  try {
    assert.deepEqual(check(dir), []);
    const before = { project: read(dir, 'project'), meta: read(dir, 'meta'), yaml: read(dir, 'yaml') };
    const result = bump(NEW, { dir });
    assert.equal(result.changed.length, 3);
    assert.deepEqual(versions(dir), { project: NEW, meta: NEW, yaml: NEW });
    assert.equal(read(dir, 'project'), before.project.replace(OLD, NEW));
    assert.equal(read(dir, 'meta'), before.meta.replace(`"version": "${OLD}"`, `"version": "${NEW}"`));
    assert.match(read(dir, 'yaml'), new RegExp(`^changelog: "${NEW.replace(/\./g, '\\.')}: A small fix with code over two lines\\."$`, 'm'));
    assert.deepEqual(check(dir), []);
    assert.deepEqual(bump(NEW, { dir }).changed, []); // running it again changes nothing
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('bump escapes quotes for YAML and refuses what it cannot do', () => {
  const dir = repo();
  try {
    bump(NEW, { dir, summary: 'Say "hi" \\ there' });
    assert.match(read(dir, 'yaml'), /^changelog: "1\.0\.0\.5: Say \\"hi\\" \\\\ there"$/m);
    assert.throws(() => bump('1.0.0.1', { dir }), /older/);
    assert.throws(() => bump('1.0.0.6', { dir }), /CHANGELOG/);
    assert.throws(() => bump('1.0.5', { dir }), /a\.b\.c\.d/);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('check reports disagreeing files', () => {
  const dir = repo();
  try {
    writeFileSync(join(dir, FILES.meta), read(dir, 'meta').replace(OLD, NEW));
    assert.match(check(dir).join('\n'), /disagree/);
  } finally { rmSync(dir, { recursive: true, force: true }); }
  const missing = repo({ changelogVersion: '1.0.0.0' });
  try {
    // The 1.0.0.4 heading is still there, so only a version without one fails.
    assert.deepEqual(check(missing), []);
    writeFileSync(join(missing, FILES.changelog), '# Changelog\n');
    assert.match(check(missing).join('\n'), /CHANGELOG/);
  } finally { rmSync(missing, { recursive: true, force: true }); }
});

test('manifest adds the newest entry with the zip MD5, then updates it after a rebuild', () => {
  const dir = repo();
  try {
    bump(NEW, { dir });
    assert.throws(() => manifest(NEW, { dir }), /missing/);
    mkdirSync(join(dir, `packages/${NEW}`), { recursive: true });
    const zip = join(dir, `packages/${NEW}/FranchiseOrganizer_${NEW}.zip`);
    writeFileSync(zip, 'first build');
    const added = manifest(NEW, { dir, timestamp: '2026-12-21T18:00:00Z' });
    assert.equal(added.updated, false);
    let data = JSON.parse(read(dir, 'manifest'));
    assert.equal(data[0].versions.length, 2);
    assert.deepEqual(data[0].versions[0], {
      version: NEW,
      changelog: 'A small fix with code over two lines.',
      targetAbi: '12.4.0.0',
      sourceUrl: `https://github.com/robzombie91/jellyfin-franchise-organizer/releases/download/v${NEW}/FranchiseOrganizer_${NEW}.zip`,
      checksum: createHash('md5').update('first build').digest('hex').toUpperCase(),
      timestamp: '2026-12-21T18:00:00Z',
    });
    writeFileSync(zip, 'second build');
    assert.equal(manifest(NEW, { dir, timestamp: '2026-12-21T18:00:00Z' }).updated, true);
    data = JSON.parse(read(dir, 'manifest'));
    assert.equal(data[0].versions.length, 2);
    assert.equal(data[0].versions[0].checksum, createHash('md5').update('second build').digest('hex').toUpperCase());
    assert.ok(read(dir, 'manifest').endsWith('}\n]\n'));
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('manifest refuses to reformat a hand-formatted file', () => {
  const dir = repo();
  try {
    bump(NEW, { dir });
    mkdirSync(join(dir, `packages/${NEW}`), { recursive: true });
    writeFileSync(join(dir, `packages/${NEW}/FranchiseOrganizer_${NEW}.zip`), 'zip');
    writeFileSync(join(dir, FILES.manifest), JSON.stringify(JSON.parse(read(dir, 'manifest'))));
    assert.throws(() => manifest(NEW, { dir }), /formatted/);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('the repository itself passes check', () => {
  const root = fileURLToPath(new URL('../../', import.meta.url));
  const dir = mkdtempSync(join(tmpdir(), 'fo-set-version-real-'));
  try {
    for (const key of Object.keys(FILES)) { cpSync(join(root, FILES[key]), join(dir, FILES[key]), { recursive: true }); }
    assert.deepEqual(check(dir), []);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});
