import assert from 'node:assert/strict';
import { test } from 'node:test';
import { BridgeError, type BridgeResponse } from '../src/client.js';
import { parseScreenshot } from '../src/screenshot.js';
import { pngBase64, sessionId } from './helpers.js';

function response(data: Record<string, unknown>): BridgeResponse {
  return { id: 'screenshot-test', ok: true, sessionId, worldGeneration: 2, data };
}

test('valid screenshot content retains its MIME type and base64 data', () => {
  for (const mimeType of ['image/png', 'image/jpeg', 'image/webp']) {
    assert.deepEqual(parseScreenshot(response({ mimeType, base64: pngBase64 })), { mimeType, base64: pngBase64 });
  }
});

test('large screenshot base64 validates without exhausting the regular-expression stack', () => {
  const base64 = 'A'.repeat(16_000_000);
  const screenshot = parseScreenshot(response({ mimeType: 'image/png', base64 }));
  assert.equal(screenshot.base64, base64);
});

test('malformed base64 and unsupported screenshot MIME types are rejected', () => {
  for (const base64 of ['', 'abc', 'A===', 'AA=A', 'AAAA\n', '????', 'Zh==', null, 42]) {
    assert.throws(() => parseScreenshot(response({ mimeType: 'image/png', base64 })), (error: unknown) =>
      error instanceof BridgeError && error.code === 'INVALID_RESPONSE');
  }
  for (const mimeType of ['text/html', 'image/svg+xml', '', null]) {
    assert.throws(() => parseScreenshot(response({ mimeType, base64: pngBase64 })), BridgeError);
  }
});
