import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { Client } from '@modelcontextprotocol/client';
import { StdioClientTransport } from '@modelcontextprotocol/client/stdio';
import { BridgeClient, BridgeError } from '../src/client.js';
import { fakeBridge, json, sessionId, success, token, type BridgeRequest } from './helpers.js';

const run = promisify(execFile);
const cliPath = fileURLToPath(new URL('../dist/cli.js', import.meta.url));
const serverPath = fileURLToPath(new URL('../dist/server.js', import.meta.url));

function failure(body: BridgeRequest, metadata: Record<string, unknown>, code = 'CANCELLED') {
  return {
    id: body.id, ok: false, sessionId, worldGeneration: 2,
    error: { code, message: 'Request did not return a normal result.', ...metadata },
  };
}

function untrustedMetadata(outcomeMayHaveChanged: boolean) {
  return {
    outcomeMayHaveChanged,
    originalOk: true,
    resultRetained: false,
    id: 'spoofed-request',
    sessionId: 'spoofed-session',
    worldGeneration: 999,
    token,
    stack: 'private bridge stack',
    details: { credential: token, arbitrary: true },
  };
}

function expectedError(body: BridgeRequest, outcomeMayHaveChanged: boolean) {
  return {
    code: 'CANCELLED',
    message: 'Request did not return a normal result.',
    id: body.id,
    sessionId,
    worldGeneration: 2,
    outcomeMayHaveChanged,
  };
}

async function getBridgeError(promise: Promise<unknown>): Promise<BridgeError> {
  const result = await promise.catch((error: unknown) => error);
  assert.ok(result instanceof BridgeError, 'call must reject with a BridgeError');
  return result;
}

test('CLI preserves true and false outcome flags, excludes untrusted metadata, and never retries', async t => {
  const bridge = await fakeBridge((body, response) => json(response,
    failure(body, untrustedMetadata(body.args.outcomeMayHaveChanged === true)),
  ));
  t.after(() => bridge.close());
  for (const outcomeMayHaveChanged of [true, false]) {
    const before = bridge.requests.length;
    await assert.rejects(run(process.execPath, [
      cliPath, '--runtime', bridge.runtimePath, 'call', 'ui.action',
      '--args', JSON.stringify({ outcomeMayHaveChanged }),
    ], { timeout: 8_000 }), (error: unknown) => {
      const exited = error as Error & { code: number; stdout: string; stderr: string };
      assert.equal(exited.code, 1);
      assert.equal(exited.stdout, '');
      assert.deepEqual(JSON.parse(exited.stderr), {
        ok: false,
        error: expectedError(bridge.requests[before]!.body, outcomeMayHaveChanged),
      });
      assert.ok(!exited.stderr.includes(token));
      return true;
    });
    assert.equal(bridge.requests.length, before + 1, 'failed actions must not be retried');
  }
});

test('official MCP stdio preserves both outcome flags in text and structured errors without retrying', { timeout: 15_000 }, async t => {
  const bridge = await fakeBridge((body, response) => json(response,
    failure(body, untrustedMetadata(body.args.outcomeMayHaveChanged === true)),
  ));
  t.after(() => bridge.close());
  const transport = new StdioClientTransport({
    command: process.execPath,
    args: [serverPath, '--runtime', bridge.runtimePath],
    stderr: 'pipe',
  });
  const client = new Client({ name: 'oni-error-outcome-test', version: '1.0.0' }, {
    versionNegotiation: { mode: 'auto', probe: { timeoutMs: 4_000, maxRetries: 0 } },
  });
  t.after(() => client.close());
  await client.connect(transport);
  for (const outcomeMayHaveChanged of [true, false]) {
    const before = bridge.requests.length;
    const result = await client.callTool({
      name: 'oni_call', arguments: { method: 'ui.action', args: { outcomeMayHaveChanged } },
    });
    assert.equal(result.isError, true);
    const expected = { ok: false, error: expectedError(bridge.requests[before]!.body, outcomeMayHaveChanged) };
    assert.deepEqual(result.structuredContent, expected);
    const text = result.content.find(content => content.type === 'text');
    assert.ok(text && text.type === 'text');
    assert.deepEqual(JSON.parse(text.text), expected);
    assert.ok(!JSON.stringify(result).includes(token));
    assert.equal(bridge.requests.length, before + 1, 'MCP must not replay a failed action');
  }
});

test('receipt metadata forwards only validated booleans allowed by the error code', async t => {
  const scenarios = [
    {
      name: 'receipt booleans retain true and false',
      code: 'RESULT_NOT_RETAINED',
      metadata: { outcomeMayHaveChanged: true, originalOk: true, resultRetained: false },
      expected: { outcomeMayHaveChanged: true, originalOk: true, resultRetained: false },
    },
    {
      name: 'receipt booleans are not truthiness-coerced',
      code: 'RESULT_NOT_RETAINED',
      metadata: { outcomeMayHaveChanged: false, originalOk: false, resultRetained: true },
      expected: { outcomeMayHaveChanged: false, originalOk: false, resultRetained: true },
    },
    {
      name: 'absent optional receipt fields stay absent',
      code: 'RESULT_NOT_RETAINED',
      metadata: { outcomeMayHaveChanged: false },
      expected: { outcomeMayHaveChanged: false },
    },
    {
      name: 'malformed booleans and sensitive metadata are omitted',
      code: 'RESULT_NOT_RETAINED',
      metadata: { outcomeMayHaveChanged: 'false', originalOk: 1, resultRetained: null, token, details: { token } },
      expected: {},
    },
    {
      name: 'ordinary errors cannot introduce receipt-only metadata',
      code: 'CANCELLED',
      metadata: { outcomeMayHaveChanged: false, originalOk: true, resultRetained: false },
      expected: { outcomeMayHaveChanged: false },
    },
  ];
  for (const scenario of scenarios) {
    await t.test(scenario.name, async st => {
      const bridge = await fakeBridge((body, response) => json(response,
        failure(body, scenario.metadata, scenario.code),
      ));
      st.after(() => bridge.close());
      const client = new BridgeClient({ runtimePath: bridge.runtimePath });
      const error = await getBridgeError(client.call('ui.action'));
      assert.equal(error.code, scenario.code);
      assert.deepEqual(error.details, {
        id: bridge.requests[0]!.body.id, sessionId, worldGeneration: 2, ...scenario.expected,
      });
      assert.equal(bridge.requests.length, 1);
    });
  }
});

test('timeout and dropped connections expose a session-scoped request ID for result lookup without replay', async t => {
  for (const code of ['TIMEOUT', 'BRIDGE_UNAVAILABLE']) {
    await t.test(code, async st => {
      const ledger = new Map<string, ReturnType<typeof success>>();
      const bridge = await fakeBridge((body, response) => {
        if (body.method === 'system.request_result') {
          const result = ledger.get(String(body.args.id));
          assert.ok(result, 'result lookup must use the exact ID of the interrupted request');
          json(response, success(body, { id: body.args.id, complete: true, started: true, result }));
          return;
        }
        ledger.set(body.id, success(body, { accepted: true }));
        if (code === 'BRIDGE_UNAVAILABLE') response.destroy();
        // TIMEOUT leaves the response pending after the simulated game action completes.
      });
      st.after(() => bridge.close());
      const client = new BridgeClient({ runtimePath: bridge.runtimePath });
      const error = await getBridgeError(client.call('ui.action', { action: 'click' }, 100));
      const originalId = bridge.requests[0]!.body.id;
      assert.equal(error.code, code);
      assert.deepEqual(error.details, { id: originalId, sessionId, outcomeMayHaveChanged: true });
      assert.match(error.message, /system\.request_result/);
      assert.equal(bridge.requests.length, 1, 'transport failure must not replay the action');
      const recovered = await client.call('system.request_result', { id: error.details!.id });
      assert.deepEqual(recovered.data, {
        id: originalId, complete: true, started: true, result: ledger.get(originalId),
      });
      assert.equal(bridge.requests.length, 2);
      assert.equal(bridge.requests.filter(entry => entry.body.method === 'ui.action').length, 1);
      assert.equal(bridge.errors.length, 0);
    });
  }
});
