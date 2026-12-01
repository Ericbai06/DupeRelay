import assert from 'node:assert/strict';
import { test } from 'node:test';
import { BridgeClient } from '../src/client.js';
import { validateChatArgs } from '../src/chat.js';
import { BridgeError } from '../src/errors.js';
import { fakeBridge, json, sessionId } from './helpers.js';

test('chat arguments are bounded, valid Unicode and allowlisted for generic callers', () => {
  assert.deepEqual(validateChatArgs('chat.send', { text: '你好 🪐', requestId: 'id:1-._' }), { text: '你好 🪐', requestId: 'id:1-._' });
  assert.doesNotThrow(() => validateChatArgs('chat.send', { text: '界'.repeat(1024) }));
  assert.doesNotThrow(() => validateChatArgs('chat.read', { afterSequence: Number.MAX_SAFE_INTEGER, limit: 100, roomId: '0123456789abcdef0123456789abcdef' }));
  for (const args of [{}, { text: '' }, { text: 'x'.repeat(1025) }, { text: '\ud800' }, { text: '\udfff' }, { text: 'hi', requestId: '中文' }, { text: 'hi', requestId: 'x'.repeat(65) }, { text: 'hi', eval: 'run' }, { text: 1 }])
    assert.throws(() => validateChatArgs('chat.send', args), (error: unknown) => error instanceof BridgeError && error.code === 'INVALID_ARGUMENT');
  for (const args of [{ afterSequence: -1 }, { afterSequence: 1.5 }, { limit: 0 }, { limit: 101 }, { roomId: 'wrong' }])
    assert.throws(() => validateChatArgs('chat.read', args));
});

test('generic BridgeClient rejects chat arguments before network and preserves backend retryability', async t => {
  const bridge = await fakeBridge((body, response) => json(response, {
    id: body.id, ok: false, sessionId, worldGeneration: 2,
    error: { code: 'not_connected', message: 'Join a room first.', retryable: true, outcomeMayHaveChanged: false },
  }));
  t.after(() => bridge.close());
  const client = new BridgeClient({ runtimePath: bridge.runtimePath });
  await assert.rejects(client.call('chat.send', { text: 'x', method: 'eval' }));
  assert.equal(bridge.requests.length, 0);
  await assert.rejects(client.call('chat.read'), (error: unknown) => {
    assert.ok(error instanceof BridgeError);
    assert.equal(error.code, 'not_connected');
    assert.equal(error.details?.retryable, true);
    assert.equal(error.details?.outcomeMayHaveChanged, false);
    return true;
  });
  assert.equal(bridge.requests.length, 1);
});
