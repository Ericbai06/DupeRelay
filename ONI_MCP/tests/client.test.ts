import assert from 'node:assert/strict';
import { writeFile } from 'node:fs/promises';
import { setTimeout as delay } from 'node:timers/promises';
import { test } from 'node:test';
import { BridgeClient, BridgeError, MAX_RESPONSE_BYTES } from '../src/client.js';
import { fakeBridge, json, sessionId, success, token } from './helpers.js';

function errorCode(code: string) {
  return (error: unknown) => error instanceof BridgeError && error.code === code;
}

test('sends authenticated POST /call with a correlated request and returns its envelope', async t => {
  const bridge = await fakeBridge((body, response) => json(response, success(body, { paused: true })));
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath, timeoutMs: 900 });
  const result = await client.call('game.pause', { paused: true });
  assert.equal(bridge.requests.length, 1);
  const { request, body } = bridge.requests[0]!;
  assert.equal(request.method, 'POST');
  assert.equal(request.url, '/call');
  assert.equal(request.headers.authorization, `Bearer ${token}`);
  assert.match(String(request.headers['content-type']), /application\/json/);
  assert.equal(typeof body.id, 'string');
  assert.ok(body.id.length > 0);
  assert.equal(body.method, 'game.pause');
  assert.deepEqual(body.args, { paused: true });
  assert.equal(body.timeoutMs, 900);
  assert.deepEqual(result, success(body, { paused: true }));
});

test('per-call timeout overrides the default and distinct requests have distinct IDs', async t => {
  const bridge = await fakeBridge();
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath, timeoutMs: 900 });
  await client.call('session.status', {}, 700);
  await client.call('session.status');
  assert.equal(bridge.requests[0]!.body.timeoutMs, 700);
  assert.equal(bridge.requests[1]!.body.timeoutMs, 900);
  assert.notEqual(bridge.requests[0]!.body.id, bridge.requests[1]!.body.id);
});

test('preserves expected bridge errors without retrying a gameplay action', async t => {
  const bridge = await fakeBridge((body, response) => json(response, {
    id: body.id, ok: false, sessionId, worldGeneration: 2,
    error: { code: 'WORLD_REQUIRED', message: 'Open a colony before selecting a tool.' },
  }));
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath });
  await assert.rejects(client.call('game.tool', { tool: 'dig' }), (error: unknown) => {
    assert.ok(error instanceof BridgeError);
    assert.equal(error.code, 'WORLD_REQUIRED');
    assert.match(error.message, /Open a colony/);
    return true;
  });
  assert.equal(bridge.requests.length, 1);
});

test('aborts an expired call and never retries a possibly executed mutation', async t => {
  const bridge = await fakeBridge(() => { /* Simulate a bridge that never responds. */ });
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath });
  const started = performance.now();
  await assert.rejects(client.call('game.tool', { tool: 'dig' }, 100), errorCode('TIMEOUT'));
  assert.ok(performance.now() - started < 1_000, 'transport must enforce the requested timeout');
  await delay(150);
  assert.equal(bridge.requests.length, 1);
});

test('enforces the same deadline while waiting for a partially streamed response body', async t => {
  const bridge = await fakeBridge((_body, response) => {
    response.writeHead(200, { 'Content-Type': 'application/json' });
    response.write('{"id":');
  });
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath });
  await assert.rejects(client.call('session.status', {}, 100), errorCode('TIMEOUT'));
  assert.equal(bridge.requests.length, 1);
});

test('rejects an advertised oversized response before buffering its body', async t => {
  const bridge = await fakeBridge((_body, response) => {
    response.writeHead(200, { 'Content-Type': 'application/json', 'Content-Length': MAX_RESPONSE_BYTES + 1 });
    response.write('{');
  });
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath });
  await assert.rejects(client.call('session.status'), errorCode('INVALID_RESPONSE'));
});

test('validates correlation IDs, session, and response shape', async t => {
  const cases = [
    { name: 'wrong request id', patch: { id: 'wrong-id' }, code: 'INVALID_RESPONSE' },
    { name: 'wrong game session', patch: { sessionId: 'old-session' }, code: 'SESSION_MISMATCH' },
    { name: 'non-boolean status', patch: { ok: 'true' }, code: 'INVALID_RESPONSE' },
    { name: 'invalid world generation', patch: { worldGeneration: -1 }, code: 'INVALID_RESPONSE' },
    { name: 'missing result data', patch: { data: undefined }, code: 'INVALID_RESPONSE' },
  ];
  for (const sample of cases) {
    await t.test(sample.name, async st => {
      const bridge = await fakeBridge((body, response) => json(response, { ...success(body), ...sample.patch }));
      st.after(() => bridge.close());
      const client = new BridgeClient({ runtimePath: bridge.runtimePath });
      await assert.rejects(client.call('session.status'), errorCode(sample.code));
      assert.equal(bridge.requests.length, 1);
    });
  }
});

test('rejects malformed JSON responses', async t => {
  const bridge = await fakeBridge((_body, response) => {
    response.writeHead(200, { 'Content-Type': 'application/json' });
    response.end('{not-json');
  });
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath });
  await assert.rejects(client.call('session.status'), errorCode('INVALID_RESPONSE'));
});

test('refuses HTTP redirects so runtime credentials cannot be forwarded', async t => {
  const target = await fakeBridge();
  t.after(() => target.close());
  const bridge = await fakeBridge((_body, response) => {
    response.writeHead(307, { Location: `${target.url}/call` });
    response.end();
  });
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath });
  await assert.rejects(client.call('game.pause', { paused: true }), BridgeError);
  assert.equal(bridge.requests.length, 1);
  assert.equal(target.requests.length, 0);
});

test('reloads the runtime file for each call after the game restarts', async t => {
  const first = await fakeBridge();
  const second = await fakeBridge();
  t.after(() => first.close());
  t.after(() => second.close());
  const client = new BridgeClient({ runtimePath: first.runtimePath });
  await client.call('session.status');
  await writeFile(first.runtimePath, JSON.stringify(second.config));
  await client.call('session.status');
  assert.equal(first.requests.length, 1);
  assert.equal(second.requests.length, 1);
});

test('invalid deadlines are rejected before issuing gameplay actions', async t => {
  const bridge = await fakeBridge();
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath });
  for (const timeout of [0, 99, 30_001, NaN, Infinity]) {
    await assert.rejects(client.call('game.pause', {}, timeout), errorCode('INVALID_ARGUMENT'));
  }
  assert.equal(bridge.requests.length, 0);
});

test('rejects invalid methods and oversized gameplay requests locally', async t => {
  const bridge = await fakeBridge();
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath });
  for (const method of ['', '/call', 'game.pause\n', 'game.pause.extra']) {
    await assert.rejects(client.call(method), errorCode('INVALID_ARGUMENT'));
  }
  await assert.rejects(client.call('ui.action', { value: 'x'.repeat(1024 * 1024) }), errorCode('INVALID_ARGUMENT'));
  assert.equal(bridge.requests.length, 0);
});
