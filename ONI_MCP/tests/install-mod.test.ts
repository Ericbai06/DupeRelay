import assert from 'node:assert/strict';
import { copyFile, mkdir, mkdtemp, readFile, readdir, rm, stat, utimes, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { test, type TestContext } from 'node:test';

const nativeVersion = 585548591; // Observed KMod.Local label for OniAgentMcp in ONI build 744825.

async function fixture(t: TestContext, mods: unknown[] = []) {
  const root = await mkdtemp(join(tmpdir(), 'oni-mod-install-'));
  t.after(() => rm(root, { recursive: true, force: true }));
  const profile = join(root, 'profile');
  const destination = join(profile, 'mods/dev/OniAgentMcp');
  const configPath = join(profile, 'mods/mods.json');
  await mkdir(join(root, 'scripts'), { recursive: true });
  await mkdir(join(root, 'dist/mod'), { recursive: true });
  await mkdir(join(profile, 'mods'), { recursive: true });
  await copyFile(new URL('../scripts/install-mod.mjs', import.meta.url), join(root, 'scripts/install-mod.mjs'));
  for (const file of ['OniAgentMcp.dll', 'mod.yaml', 'mod_info.yaml']) {
    await writeFile(join(root, 'dist/mod', file), `fixture ${file}`);
  }
  await writeFile(configPath, JSON.stringify({ version: 1, mod_load_in_progress: false, mods }));
  return {
    root, profile, destination, configPath,
    run(enable = true) {
      const result = spawnSync(process.execPath, [join(root, 'scripts/install-mod.mjs'), '--profile', profile, ...(enable ? ['--enable'] : [])], { encoding: 'utf8' });
      assert.equal(result.status, 0, result.stderr);
      return result.stdout;
    },
    async config() { return JSON.parse(await readFile(configPath, 'utf8')); },
  };
}

test('first enable uses the native local-mod version and both game modes', async t => {
  const f = await fixture(t);
  f.run();
  const config = await f.config();
  assert.equal(config.mods.length, 1);
  assert.deepEqual(config.mods[0].label, { distribution_platform: 4, id: 'OniAgentMcp', title: 'ONI Agent MCP', version: nativeVersion });
  assert.equal(config.mods[0].status, 1);
  assert.equal(config.mods[0].reinstall_path, null);
  assert.deepEqual(config.mods[0].enabledForDlc, ['', 'EXPANSION1_ID']);
});

test('repairs this dev mod pending reinstall while preserving other mods and DLC choices', async t => {
  const other = { label: { distribution_platform: 1, id: 'workshop', version: 12 }, staticID: 'OniAgentMcp', status: 3, enabledForDlc: ['EXPANSION1_ID'], reinstall_path: '/other.zip' };
  const own = { label: { distribution_platform: 4, id: 'OniAgentMcp', version: 0 }, staticID: 'OniAgentMcp', status: 3, enabled: false, enabledForDlc: ['', 'FUTURE_DLC'], reinstall_path: '/a/directory', crash_count: 2 };
  const f = await fixture(t, [other, own]);
  f.run();
  const config = await f.config();
  assert.deepEqual(config.mods[0], other);
  assert.equal(config.mods.length, 2);
  assert.equal(config.mods[1].label.version, nativeVersion);
  assert.equal(config.mods[1].status, 1);
  assert.equal(config.mods[1].reinstall_path, null);
  assert.equal(config.mods[1].crash_count, 2);
  assert.deepEqual(config.mods[1].enabledForDlc, ['', 'FUTURE_DLC', 'EXPANSION1_ID']);
  const backups = await readdir(join(f.root, 'work/backups'));
  const original = JSON.parse(await readFile(join(f.root, 'work/backups', backups[0]!, 'mods.json'), 'utf8'));
  assert.deepEqual(original.mods, [other, own]);
});

test('identical reinstall preserves file timestamps and does not rewrite configuration', async t => {
  const f = await fixture(t);
  f.run();
  const files = [f.configPath, ...['OniAgentMcp.dll', 'mod.yaml', 'mod_info.yaml'].map(name => join(f.destination, name))];
  const oldTime = new Date('2020-01-02T03:04:05Z');
  for (const file of files) await utimes(file, oldTime, oldTime);
  const before = await Promise.all(files.map(file => stat(file)));
  const backupsBefore = await readdir(join(f.root, 'work/backups'));
  assert.match(f.run(), /0 files updated/);
  for (let index = 0; index < files.length; index++) {
    assert.equal((await stat(files[index]!)).mtimeMs, before[index]!.mtimeMs);
  }
  assert.deepEqual(await readdir(join(f.root, 'work/backups')), backupsBefore);
});

test('copy-only update preserves enablement and backs up replaced bytes', async t => {
  const f = await fixture(t, [{ label: { distribution_platform: 4, id: 'OniAgentMcp', version: nativeVersion }, status: 1, enabledForDlc: [] }]);
  f.run(false);
  const configBefore = await readFile(f.configPath, 'utf8');
  await writeFile(join(f.root, 'dist/mod/OniAgentMcp.dll'), 'new dll');
  f.run(false);
  assert.equal(await readFile(f.configPath, 'utf8'), configBefore);
  assert.equal(await readFile(join(f.destination, 'OniAgentMcp.dll'), 'utf8'), 'new dll');
  const backups = await readdir(join(f.root, 'work/backups'));
  assert.equal(await readFile(join(f.root, 'work/backups', backups[0]!, 'mod/OniAgentMcp.dll'), 'utf8'), 'fixture OniAgentMcp.dll');
});

test('invalid enablement database fails before replacing mod files', async t => {
  const f = await fixture(t);
  await writeFile(f.configPath, 'null');
  const result = spawnSync(process.execPath, [join(f.root, 'scripts/install-mod.mjs'), '--profile', f.profile, '--enable'], { encoding: 'utf8' });
  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /mods.json has no mods array/);
  await assert.rejects(stat(f.destination), { code: 'ENOENT' });
});
