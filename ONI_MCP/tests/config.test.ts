import assert from 'node:assert/strict';
import { writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { test } from 'node:test';
import { defaultRuntimePath, loadRuntimeConfig } from '../src/config.js';
import { fakeBridge } from './helpers.js';

test('explicit runtime environment path takes precedence over operating-system defaults', () => {
  assert.equal(defaultRuntimePath('darwin', '/Users/player', { ONI_MCP_RUNTIME: '/tmp/colony/runtime.json' }), '/tmp/colony/runtime.json');
});

test('uses Unity player data locations on each supported operating system', () => {
  assert.equal(defaultRuntimePath('darwin', '/Users/player', {}), '/Users/player/Library/Application Support/unity.Klei.Oxygen Not Included/oni-mcp/runtime.json');
  assert.equal(defaultRuntimePath('linux', '/home/player', {}), '/home/player/.config/unity3d/Klei/Oxygen Not Included/oni-mcp/runtime.json');
  assert.equal(defaultRuntimePath('linux', '/home/player', { XDG_CONFIG_HOME: '/tmp/player-config' }), '/tmp/player-config/unity3d/Klei/Oxygen Not Included/oni-mcp/runtime.json');
  assert.equal(defaultRuntimePath('win32', 'C:\\Users\\player', {}), 'C:\\Users\\player\\AppData\\LocalLow\\Klei\\Oxygen Not Included\\oni-mcp\\runtime.json');
});

test('loads the runtime connection contract', async t => {
  const bridge = await fakeBridge();
  t.after(() => bridge.close());
  const loaded = await loadRuntimeConfig(bridge.runtimePath);
  assert.equal(loaded.url, bridge.url);
  assert.equal(loaded.token, bridge.config.token);
  assert.equal(loaded.sessionId, bridge.config.sessionId);
  assert.equal(loaded.protocolVersion, 1);
});

test('rejects non-loopback, ambiguous, and credential-bearing URLs', async t => {
  const bridge = await fakeBridge();
  t.after(() => bridge.close());
  const forbidden = [
    'http://192.0.2.1:8790',
    'http://example.com:8790',
    'http://localhost:8790',
    'https://127.0.0.1:8790',
    'file:///tmp/runtime',
    'http://user:password@127.0.0.1:8790',
    `${bridge.url}/unexpected-path`,
    `${bridge.url}?redirect=elsewhere`,
    `${bridge.url}#fragment`,
  ];
  for (const url of forbidden) {
    await writeFile(bridge.runtimePath, JSON.stringify({ ...bridge.config, url }));
    await assert.rejects(async () => loadRuntimeConfig(bridge.runtimePath), /./, url);
  }
  assert.equal(bridge.requests.length, 0);
});

test('rejects incomplete, unsupported, and malformed runtime configurations', async t => {
  const bridge = await fakeBridge();
  t.after(() => bridge.close());
  for (const config of [
    { ...bridge.config, token: '' },
    { ...bridge.config, token: undefined },
    { ...bridge.config, sessionId: '' },
    { ...bridge.config, protocolVersion: 2 },
    null,
    [],
  ]) {
    await writeFile(bridge.runtimePath, JSON.stringify(config));
    await assert.rejects(async () => loadRuntimeConfig(bridge.runtimePath));
  }
  await writeFile(bridge.runtimePath, '{');
  await assert.rejects(async () => loadRuntimeConfig(bridge.runtimePath));
  await assert.rejects(async () => loadRuntimeConfig(join(bridge.directory, 'missing.json')));
});
