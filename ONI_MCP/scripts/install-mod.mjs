#!/usr/bin/env node
import { copyFile, mkdir, readFile, writeFile, access, rename, rm } from 'node:fs/promises';
import { homedir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
if (args.some(arg => !['--enable', '--profile'].includes(arg) && args[args.indexOf(arg) - 1] !== '--profile')) {
  throw new Error('Usage: node scripts/install-mod.mjs [--profile GAME_DATA_DIR] [--enable]');
}
const profileIndex = args.indexOf('--profile');
if (profileIndex >= 0 && (!args[profileIndex + 1] || args[profileIndex + 1].startsWith('--'))) throw new Error('--profile needs a directory');
const defaultProfile = process.platform === 'darwin'
  ? path.join(homedir(), 'Library/Application Support/unity.Klei.Oxygen Not Included')
  : process.platform === 'win32'
    ? path.join(homedir(), 'Documents/Klei/OxygenNotIncluded')
    : path.join(homedir(), '.config/unity3d/Klei/Oxygen Not Included');
const profile = path.resolve(profileIndex >= 0 ? args[profileIndex + 1] : defaultProfile);
const modId = 'OniAgentMcp';
const destination = path.join(profile, 'mods/dev', modId);
const stamp = new Date().toISOString().replace(/[:.]/g, '-');
const backup = path.join(root, 'work/backups', stamp);
const files = ['OniAgentMcp.dll', 'mod.yaml', 'mod_info.yaml'];
for (const name of files) await access(path.join(root, 'dist/mod', name));
const configPath = path.join(profile, 'mods/mods.json');
const configContent = args.includes('--enable') ? await readFile(configPath, 'utf8') : null;
const config = configContent === null ? null : JSON.parse(configContent);
if (configContent !== null && !Array.isArray(config?.mods)) throw new Error('mods.json has no mods array; enable manually in game.');

// KMod.Local uses the directory name's Mono String.GetHashCode(), not the
// package version or its timestamp. A mismatch schedules a latent reinstall;
// on the next boot a directory is not an installable zip and ONI disables it.
function nativeDirectoryVersion(name) {
  let first = 5381;
  let second = 5381;
  for (let index = 0; index < name.length; index += 2) {
    first = (Math.imul(first, 33) ^ name.charCodeAt(index)) | 0;
    if (index + 1 < name.length) second = (Math.imul(second, 33) ^ name.charCodeAt(index + 1)) | 0;
  }
  return (first + Math.imul(second, 1566083941)) | 0;
}

async function atomicWrite(filename, content, mode) {
  const temporary = `${filename}.${process.pid}.tmp`;
  try {
    await writeFile(temporary, content, mode === undefined ? undefined : { mode });
    await rename(temporary, filename);
  } finally {
    await rm(temporary, { force: true });
  }
}

await mkdir(destination, { recursive: true });
let updatedFiles = 0;
for (const name of files) {
  const existing = path.join(destination, name);
  const content = await readFile(path.join(root, 'dist/mod', name));
  try {
    if ((await readFile(existing)).equals(content)) continue;
    await mkdir(path.join(backup, 'mod'), { recursive: true });
    await copyFile(existing, path.join(backup, 'mod', name));
  } catch (error) { if (error.code !== 'ENOENT') throw error; }
  await atomicWrite(existing, content);
  updatedFiles++;
}
console.log(`Installed: ${destination} (${updatedFiles} files updated)`);
if (config !== null) {
  const before = JSON.stringify(config);
  let mod = config.mods.find(item => item.label?.distribution_platform === 4 && item.label?.id === modId);
  if (!mod) {
    mod = { label: { distribution_platform: 4, id: modId, title: 'ONI Agent MCP' }, crash_count: 0, staticID: modId };
    config.mods.push(mod);
  }
  mod.label.version = nativeDirectoryVersion(modId);
  mod.status = 1;
  mod.reinstall_path = null;
  mod.enabled = true;
  mod.enabledForDlc = [...new Set([...(mod.enabledForDlc ?? []), '', 'EXPANSION1_ID'])];
  if (JSON.stringify(config) !== before) {
    await mkdir(backup, { recursive: true });
    await writeFile(path.join(backup, 'mods.json'), configContent, { mode: 0o600 });
    await atomicWrite(configPath, JSON.stringify(config, null, 2), 0o600);
    console.log(`Enabled. Previous config: ${path.join(backup, 'mods.json')}`);
  } else {
    console.log('Already enabled; configuration unchanged.');
  }
}
console.log('Launch or restart ONI; credentials appear only after the mod starts.');
