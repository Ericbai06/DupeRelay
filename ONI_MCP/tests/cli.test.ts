import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { readFile } from 'node:fs/promises';
import { join } from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { fakeBridge, json, pngBase64, success } from './helpers.js';

const run = promisify(execFile);
const cliPath = fileURLToPath(new URL('../dist/cli.js', import.meta.url));

test('CLI shares authenticated calls and saves screenshot bytes', async t => {
  const bridge = await fakeBridge((body, response) => json(response, success(body,
    body.method === 'ui.screenshot' ? { mimeType: 'image/png', base64: pngBase64 } : { paused: true },
  )));
  t.after(() => bridge.close());
  const result = await run(process.execPath, [cliPath, '--runtime', bridge.runtimePath, 'call', 'game.pause', '--args', '{"paused":true}'], { timeout: 8_000 });
  assert.doesNotThrow(() => JSON.parse(result.stdout));
  assert.equal(bridge.requests[0]!.body.method, 'game.pause');
  assert.deepEqual(bridge.requests[0]!.body.args, { paused: true });
  const output = join(bridge.directory, 'screenshot.png');
  await run(process.execPath, [cliPath, '--runtime', bridge.runtimePath, 'screenshot', '--output', output], { timeout: 8_000 });
  assert.equal(bridge.requests[1]!.body.method, 'ui.screenshot');
  assert.deepEqual(await readFile(output), Buffer.from(pngBase64, 'base64'));
  await assert.rejects(
    run(process.execPath, [cliPath, '--runtime', bridge.runtimePath, 'screenshot', '--output', output], { timeout: 8_000 }),
    (error: unknown) => {
      const failure = error as Error & { code: number; stdout: string; stderr: string };
      assert.equal(failure.code, 1);
      assert.equal(failure.stdout, '');
      const message = JSON.parse(failure.stderr) as { ok: boolean; error: { code: string } };
      assert.equal(message.ok, false);
      assert.equal(typeof message.error.code, 'string');
      assert.ok(!failure.stderr.includes(bridge.config.token));
      return true;
    },
  );
  assert.deepEqual(await readFile(output), Buffer.from(pngBase64, 'base64'), 'existing user output must be preserved');
});

test('CLI reports invalid JSON arguments without invoking the game', async t => {
  const bridge = await fakeBridge();
  t.after(() => bridge.close());
  for (const args of ['{', '[]', 'null']) {
    await assert.rejects(
      run(process.execPath, [cliPath, '--runtime', bridge.runtimePath, 'call', 'ui.action', '--args', args], { timeout: 8_000 }),
      (error: unknown) => {
        const failure = error as Error & { code: number; stdout: string; stderr: string };
        assert.equal(failure.code, 1);
        assert.equal(failure.stdout, '');
        assert.match(failure.stderr, /INVALID_ARGUMENT/);
        return true;
      },
    );
  }
  assert.equal(bridge.requests.length, 0);
});

test('CLI chat read/send and generic chat call share validation and requestId', async t => {
  const bridge = await fakeBridge((body, response) => json(response, success(body, body.method === 'chat.send' ? { status: 'queued', requestId: body.args.requestId } : { messages: [] })));
  t.after(() => bridge.close());
  for (const args of [
    ['chat', 'read', '--args', '{"afterSequence":0,"limit":10}'],
    ['chat', 'send', '--args', '{"text":"你好 🪐","requestId":"same-1"}'],
    ['call', 'chat.send', '--args', '{"text":"你好 🪐","requestId":"same-1"}'],
  ]) {
    const result = await run(process.execPath, [cliPath, '--runtime', bridge.runtimePath, ...args], { timeout: 8_000 });
    assert.equal(JSON.parse(result.stdout).ok, true);
  }
  assert.deepEqual(bridge.requests.map(item => item.body.method), ['chat.read', 'chat.send', 'chat.send']);
  assert.deepEqual(bridge.requests[1]!.body.args, bridge.requests[2]!.body.args);
  for (const args of [['chat', 'send'], ['chat', 'send', '--args', '{"text":"x","requestId":"中文"}'], ['chat', 'read', '--args', '{"limit":101}'], ['chat', 'other']])
    await assert.rejects(run(process.execPath, [cliPath, '--runtime', bridge.runtimePath, ...args], { timeout: 8_000 }), /INVALID_ARGUMENT/);
  assert.equal(bridge.requests.length, 3);
});
