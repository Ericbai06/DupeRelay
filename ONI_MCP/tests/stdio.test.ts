import assert from 'node:assert/strict';
import { spawn, type ChildProcessWithoutNullStreams } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { test } from 'node:test';
import { fakeBridge, json, pngBase64, sessionId, success } from './helpers.js';

type RpcResponse = {
  id: number;
  result?: Record<string, unknown>;
  error?: { code: number; message: string };
};

class StdioPeer {
  private nextId = 1;
  private buffer = '';
  private stderr = '';
  private failure: Error | undefined;
  private pending = new Map<number, { resolve: (message: RpcResponse) => void; reject: (error: Error) => void }>();
  private process: ChildProcessWithoutNullStreams;

  constructor(runtimePath: string) {
    this.process = spawn(process.execPath, [fileURLToPath(new URL('../dist/server.js', import.meta.url)), '--runtime', runtimePath], {
      stdio: ['pipe', 'pipe', 'pipe'],
      env: { ...process.env, ONI_MCP_RUNTIME: runtimePath },
    });
    this.process.stderr.setEncoding('utf8');
    this.process.stderr.on('data', (chunk: string) => { this.stderr += chunk; });
    this.process.stdout.setEncoding('utf8');
    this.process.stdout.on('data', (chunk: string) => {
      this.buffer += chunk;
      for (;;) {
        const newline = this.buffer.indexOf('\n');
        if (newline < 0) break;
        const line = this.buffer.slice(0, newline);
        this.buffer = this.buffer.slice(newline + 1);
        if (!line.trim()) continue;
        try {
          const message = JSON.parse(line) as RpcResponse;
          if (message.id === undefined) continue;
          const waiting = this.pending.get(message.id);
          this.pending.delete(message.id);
          if (message.error) waiting?.reject(new Error(`RPC ${message.error.code}: ${message.error.message}`));
          else waiting?.resolve(message);
        } catch {
          this.fail(new Error(`Server emitted non-protocol stdout: ${line}`));
        }
      }
    });
    this.process.on('error', error => this.fail(error));
    this.process.on('exit', (code, signal) => this.fail(new Error(`MCP server exited (${code ?? signal}): ${this.stderr}`)));
  }

  private fail(error: Error) {
    this.failure = error;
    for (const waiting of this.pending.values()) waiting.reject(error);
    this.pending.clear();
  }

  async request(method: string, params: Record<string, unknown> = {}): Promise<Record<string, unknown>> {
    if (this.failure) throw this.failure;
    const id = this.nextId++;
    let timer: NodeJS.Timeout | undefined;
    try {
      const response = await new Promise<RpcResponse>((resolve, reject) => {
        this.pending.set(id, { resolve, reject });
        timer = setTimeout(() => {
          this.pending.delete(id);
          reject(new Error(`Timed out waiting for ${method}: ${this.stderr}`));
        }, 8_000);
        this.process.stdin.write(`${JSON.stringify({ jsonrpc: '2.0', id, method, params })}\n`);
      });
      assert.ok(response.result, `${method} must return a result`);
      return response.result;
    } finally {
      clearTimeout(timer);
    }
  }

  notify(method: string) {
    this.process.stdin.write(`${JSON.stringify({ jsonrpc: '2.0', method })}\n`);
  }

  async close() {
    if (this.process.exitCode !== null || this.process.signalCode !== null) return;
    this.process.stdin.end();
    this.process.kill('SIGTERM');
    await new Promise<void>(resolve => this.process.once('exit', () => resolve()));
  }
}

test('real stdio MCP session lists tools, returns native screenshots, and surfaces bridge errors', async t => {
  const bridge = await fakeBridge((body, response) => {
    if (body.method === 'ui.screenshot') {
      json(response, success(body, { mimeType: 'image/png', base64: pngBase64 }));
    } else if (body.method === 'system.capabilities') {
      json(response, success(body, { operations: ['session.status', 'ui.screenshot'] }));
    } else {
      json(response, {
        id: body.id, ok: false, sessionId, worldGeneration: 2,
        error: { code: 'UNSUPPORTED_METHOD', message: 'This operation is not supported by this bridge.' },
      });
    }
  });
  t.after(() => bridge.close());
  const peer = new StdioPeer(bridge.runtimePath);
  t.after(() => peer.close());
  const initialized = await peer.request('initialize', {
    protocolVersion: '2025-06-18',
    capabilities: {},
    clientInfo: { name: 'oni-mcp-integration-test', version: '1.0.0' },
  });
  assert.equal(typeof initialized.protocolVersion, 'string');
  assert.ok(initialized.serverInfo);
  peer.notify('notifications/initialized');
  const listed = await peer.request('tools/list');
  const tools = listed.tools as Array<{ name: string; inputSchema: Record<string, unknown> }>;
  assert.ok(Array.isArray(tools));
  for (const name of ['oni_call', 'oni_capabilities', 'oni_screenshot']) {
    assert.ok(tools.some(tool => tool.name === name && tool.inputSchema), `Missing ${name} tool`);
  }

  const beforeInvalid = bridge.requests.length;
  for (const args of [{ args: {} }, { method: 'game.pause', args: {}, timeoutMs: 1 }]) {
    let result: Record<string, unknown> | undefined;
    try {
      result = await peer.request('tools/call', { name: 'oni_call', arguments: args });
    } catch (error) {
      assert.match(String(error), /RPC -32602|invalid/i);
    }
    if (result) assert.equal(result.isError, true, 'invalid tool input must produce an error');
  }
  assert.equal(bridge.requests.length, beforeInvalid, 'invalid MCP inputs must never reach the game bridge');

  const capabilities = await peer.request('tools/call', { name: 'oni_capabilities', arguments: {} });
  assert.notEqual(capabilities.isError, true);
  assert.match(JSON.stringify(capabilities.content), /session\.status/);

  const screenshot = await peer.request('tools/call', { name: 'oni_screenshot', arguments: {} });
  assert.notEqual(screenshot.isError, true);
  const content = screenshot.content as Array<Record<string, unknown>>;
  assert.ok(content.some(block => block.type === 'image' && block.mimeType === 'image/png' && block.data === pngBase64),
    'screenshot must be native MCP image content, not a JSON/base64 text blob');

  const failure = await peer.request('tools/call', {
    name: 'oni_call', arguments: { method: 'unsupported.action', args: {} },
  });
  assert.equal(failure.isError, true);
  assert.match(JSON.stringify(failure.content), /UNSUPPORTED_METHOD/);
  assert.equal(bridge.requests.filter(entry => entry.body.method === 'unsupported.action').length, 1);
  assert.equal(bridge.errors.length, 0);
});
