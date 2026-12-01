#!/usr/bin/env node
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { mkdir, readdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';
import { Client } from '@modelcontextprotocol/client';
import { StdioClientTransport } from '@modelcontextprotocol/client/stdio';

const root = fileURLToPath(new URL('../', import.meta.url));
const usage = `Usage: node scripts/live-smoke.mjs [--out DIRECTORY] [--runtime FILE] [--timeout 10000]
Runs only reads through a real MCP stdio server and the running ONI bridge.
Exit codes: 0 = menu/UI and loaded-colony checks passed; 1 = failure; 2 = menu/UI passed, no colony loaded.
The output directory must be empty. No simulated bridge or gameplay mutations are used.
`;

function record(value) {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function safeError(error) {
  return {
    code: typeof error?.code === 'string' ? error.code : 'CHECK_FAILED',
    message: error instanceof Error ? error.message : String(error),
  };
}

// All JSON artifacts exclude raw image payloads; the native image is saved separately.
function jsonWithoutImages(value) {
  return JSON.stringify(value, (key, child) => {
    if (key === 'base64') return undefined;
    if (record(child) && child.type === 'image') {
      return { type: 'image', mimeType: child.mimeType, dataOmitted: true };
    }
    return child;
  }, 2) + '\n';
}

function envelopeFrom(result) {
  let envelope = result.structuredContent;
  if (!record(envelope)) {
    const text = result.content?.find(item => item.type === 'text')?.text;
    if (typeof text === 'string') {
      try { envelope = JSON.parse(text); } catch { /* The assertion below explains the invalid response. */ }
    }
  }
  if (result.isError || envelope?.ok === false) {
    const failure = envelope?.error;
    const error = new Error(typeof failure?.message === 'string' ? failure.message : 'MCP tool returned isError.');
    error.code = typeof failure?.code === 'string' ? failure.code : 'MCP_TOOL_ERROR';
    throw error;
  }
  assert.ok(record(envelope) && envelope.ok === true && record(envelope.data), 'MCP tool must return a successful bridge envelope.');
  assert.equal(typeof envelope.sessionId, 'string');
  assert.ok(Number.isInteger(envelope.worldGeneration), 'Bridge worldGeneration must be an integer.');
  return envelope;
}

function pngMetadata(bytes) {
  const signature = Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]);
  assert.ok(bytes.length >= 33 && bytes.subarray(0, 8).equals(signature), 'Native screenshot must contain a PNG signature and IHDR.');
  assert.equal(bytes.toString('ascii', 12, 16), 'IHDR', 'PNG first chunk must be IHDR.');
  assert.equal(bytes.readUInt32BE(8), 13, 'PNG IHDR must be 13 bytes.');
  const width = bytes.readUInt32BE(16);
  const height = bytes.readUInt32BE(20);
  assert.ok(width > 0 && height > 0, 'PNG dimensions must be positive.');
  return { width, height, bytes: bytes.length, sha256: createHash('sha256').update(bytes).digest('hex') };
}

async function main() {
  const { values, positionals } = parseArgs({
    options: {
      out: { type: 'string' }, runtime: { type: 'string' }, timeout: { type: 'string' },
      help: { type: 'boolean', short: 'h' },
    },
    allowPositionals: false,
  });
  if (values.help) { process.stdout.write(usage); return; }
  assert.equal(positionals.length, 0);
  const timeoutMs = values.timeout === undefined ? 10_000 : Number(values.timeout);
  assert.ok(Number.isInteger(timeoutMs) && timeoutMs >= 100 && timeoutMs <= 30_000, '--timeout must be an integer from 100 to 30000.');
  const startedAtUtc = new Date().toISOString();
  const output = path.resolve(values.out ?? path.join(root, 'work/live-smoke', startedAtUtc.replace(/[:.]/g, '-')));
  await mkdir(output, { recursive: true });
  assert.equal((await readdir(output)).length, 0, `Output directory is not empty: ${output}`);
  const saveJson = (name, data) => writeFile(path.join(output, `${name}.json`), jsonWithoutImages(data), { flag: 'wx' });
  const report = {
    startedAtUtc,
    outcome: 'failed',
    readOnly: true,
    transport: 'official MCP Client -> stdio server -> real HTTP bridge -> Unity main thread',
    output,
    gameLoaded: null,
    sessionId: null,
    worldGeneration: null,
    groups: { mcp: 'not_run', liveGame: 'not_run', menuUi: 'not_run', colony: 'not_run' },
    checks: [],
    limitations: [
      'Read-only smoke checks validate observable responses, not gameplay mutation coverage.',
      'Menu/UI checks do not establish loaded-colony support.',
      'Screenshots are checked for PNG signature and dimensions; semantic visual correctness requires inspection.',
    ],
  };
  let baseline;
  let stderr = '';
  const serverArgs = [path.join(root, 'dist/server.js'), '--timeout', String(timeoutMs)];
  const runtimePath = values.runtime || process.env.ONI_MCP_RUNTIME;
  if (runtimePath) serverArgs.push('--runtime', runtimePath);
  const transport = new StdioClientTransport({
    command: process.execPath, args: serverArgs, stderr: 'pipe', maxBufferSize: 40 * 1024 * 1024,
  });
  const client = new Client({ name: 'oni-live-smoke', version: '0.1.0' }, {
    versionNegotiation: { mode: 'auto', probe: { timeoutMs: Math.min(timeoutMs, 4_000), maxRetries: 0 } },
  });
  transport.stderr?.on('data', chunk => { stderr = (stderr + chunk.toString()).slice(-16_384); });

  async function check(name, group, operation) {
    const began = performance.now();
    try {
      const detail = await operation();
      report.checks.push({ name, group, status: 'pass', elapsedMs: Math.round(performance.now() - began), ...detail });
      process.stdout.write(`PASS ${name}\n`);
      return detail;
    } catch (error) {
      const failure = safeError(error);
      report.checks.push({ name, group, status: 'fail', elapsedMs: Math.round(performance.now() - began), error: failure });
      process.stderr.write(`FAIL ${name}: ${failure.code}: ${failure.message}\n`);
      return undefined;
    }
  }

  async function read(name, method, args = {}, validate = () => {}) {
    const result = await client.callTool({ name: 'oni_call', arguments: { method, args, timeoutMs } });
    await saveJson(name, { observedAtUtc: new Date().toISOString(), method, args, result });
    const envelope = envelopeFrom(result);
    if (baseline) {
      assert.equal(envelope.sessionId, baseline.sessionId, 'Game session changed during smoke checks.');
      assert.equal(envelope.worldGeneration, baseline.worldGeneration, 'Loaded world changed during smoke checks.');
    }
    validate(envelope.data);
    return envelope;
  }

  try {
    const connection = await check('mcp.handshake_and_tools', 'mcp', async () => {
      await client.connect(transport);
      const listed = await client.listTools();
      for (const name of ['oni_call', 'oni_capabilities', 'oni_screenshot']) {
        assert.ok(listed.tools.some(tool => tool.name === name), `Missing MCP tool: ${name}`);
      }
      const detail = { protocolEra: client.getProtocolEra(), protocolVersion: client.getNegotiatedProtocolVersion(), tools: listed.tools.map(tool => tool.name) };
      await saveJson('mcp', detail);
      return detail;
    });
    if (connection) {
      await check('session.status', 'liveGame', async () => {
        const status = await read('status', 'session.status', {}, data => {
          assert.equal(typeof data.gameLoaded, 'boolean', 'Live game status must report gameLoaded.');
          assert.equal(typeof data.unityVersion, 'string', 'Status must identify a running Unity game.');
          assert.equal(data.executionThread, 'Unity main thread', 'Bridge must execute on the game thread.');
        });
        baseline = status;
        report.gameLoaded = status.data.gameLoaded;
        report.sessionId = status.sessionId;
        report.worldGeneration = status.worldGeneration;
        return { gameLoaded: status.data.gameLoaded, sessionId: status.sessionId, worldGeneration: status.worldGeneration, unityVersion: status.data.unityVersion };
      });
      await check('system.capabilities', 'menuUi', async () => {
        const result = await client.callTool({ name: 'oni_capabilities', arguments: { timeoutMs } });
        await saveJson('capabilities', { observedAtUtc: new Date().toISOString(), result });
        const envelope = envelopeFrom(result);
        assert.ok(Array.isArray(envelope.data.session), 'Capabilities must include session operations.');
        assert.ok(record(envelope.data.ui) && record(envelope.data.game), 'Capabilities must describe UI and game operations.');
        if (baseline) assert.equal(envelope.sessionId, baseline.sessionId, 'Capabilities came from a different game session.');
        return { version: envelope.data.version };
      });
      await check('ui.snapshot', 'menuUi', async () => {
        const snapshot = await read('ui.snapshot', 'ui.snapshot', { limit: 200 }, data => {
          assert.equal(typeof data.snapshotId, 'string');
          assert.ok(Array.isArray(data.elements), 'UI snapshot must include an elements array.');
          assert.ok(data.screen?.width > 0 && data.screen?.height > 0, 'UI snapshot must report positive screen dimensions.');
        });
        return { visibleElements: snapshot.data.elements.length, totalElements: snapshot.data.total, screen: snapshot.data.screen };
      });
      await check('ui.screenshot_native_image', 'menuUi', async () => {
        const result = await client.callTool({ name: 'oni_screenshot', arguments: { timeoutMs } });
        const envelope = envelopeFrom(result);
        if (baseline) {
          assert.equal(envelope.sessionId, baseline.sessionId, 'Screenshot came from a different game session.');
          assert.equal(envelope.worldGeneration, baseline.worldGeneration, 'Loaded world changed before screenshot capture.');
        }
        const image = result.content?.find(item => item.type === 'image' && item.mimeType === 'image/png');
        assert.ok(image && typeof image.data === 'string', 'Screenshot must arrive as native MCP image content.');
        const bytes = Buffer.from(image.data, 'base64');
        const metadata = pngMetadata(bytes);
        await writeFile(path.join(output, 'screenshot.png'), bytes, { flag: 'wx' });
        await saveJson('screenshot.metadata', { observedAtUtc: new Date().toISOString(), mimeType: image.mimeType, ...metadata, bridge: envelope, file: 'screenshot.png' });
        return metadata;
      });
      if (report.gameLoaded === true) {
        await check('state.overview', 'colony', async () => {
          const overview = await read('state.overview', 'state.overview', {}, data => {
            assert.ok(data.grid?.width > 0 && data.grid?.height > 0, 'Loaded colony must have positive grid dimensions.');
            assert.ok(Number.isInteger(data.livingDuplicants) && data.livingDuplicants >= 0);
            assert.equal(typeof data.paused, 'boolean');
          });
          return { cycle: overview.data.cycle, livingDuplicants: overview.data.livingDuplicants, paused: overview.data.paused, grid: overview.data.grid };
        });
        await check('state.objects_duplicants', 'colony', async () => {
          const objects = await read('state.objects.duplicants', 'state.objects', { kind: 'duplicant', limit: 100 }, data => {
            assert.ok(Array.isArray(data.objects), 'Duplicant response must include objects.');
            assert.ok(Number.isInteger(data.total) && data.total >= data.objects.length);
            assert.ok(data.objects.every(object => typeof object.objectRef === 'string'), 'Observed duplicants must have scoped references.');
          });
          return { returned: objects.data.objects.length, total: objects.data.total };
        });
        await check('game.research_list', 'colony', async () => {
          const research = await read('game.research.list', 'game.research', { action: 'list', limit: 100 }, data => {
            assert.ok(Array.isArray(data.technologies), 'Research list must include technologies.');
            assert.ok(Number.isInteger(data.total) && data.total >= data.technologies.length);
          });
          return { returned: research.data.technologies.length, total: research.data.total };
        });
      }
      if (baseline) {
        await check('session.stable_after_reads', 'liveGame', async () => {
          const final = await read('status.final', 'session.status');
          assert.equal(final.data.gameLoaded, report.gameLoaded, 'Game-loaded state changed during checks.');
          return { sessionId: final.sessionId, worldGeneration: final.worldGeneration };
        });
      }
    }
  } finally {
    await client.close().catch(error => { report.closeError = safeError(error); });
    for (const group of Object.keys(report.groups)) {
      const checks = report.checks.filter(item => item.group === group);
      report.groups[group] = checks.length === 0 ? 'not_run' : checks.every(item => item.status === 'pass') ? 'pass' : 'fail';
    }
    const basePassed = ['mcp', 'liveGame', 'menuUi'].every(group => report.groups[group] === 'pass');
    report.outcome = basePassed && report.gameLoaded === true && report.groups.colony === 'pass'
      ? 'complete_pass' : basePassed && report.gameLoaded === false ? 'menu_only' : 'failed';
    report.finishedAtUtc = new Date().toISOString();
    if (stderr.trim()) await writeFile(path.join(output, 'server.stderr.log'), stderr, { flag: 'wx' });
    await saveJson('summary', report);
    process.stdout.write(`${report.outcome.toUpperCase()}: ${output}\n`);
    if (report.outcome === 'menu_only') process.stdout.write('Menu/UI checks passed. Colony checks were not run because no colony was loaded.\n');
    process.exitCode = report.outcome === 'complete_pass' ? 0 : report.outcome === 'menu_only' ? 2 : 1;
  }
}

main().catch(error => {
  const failure = safeError(error);
  process.stderr.write(`${failure.code}: ${failure.message}\n`);
  process.exitCode = 1;
});
