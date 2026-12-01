import { mkdtemp, rm, writeFile } from 'node:fs/promises';
import { createServer, type IncomingMessage, type ServerResponse } from 'node:http';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

export const token = 'test-only-runtime-token';
export const sessionId = 'test-session-7';
export const pngBase64 = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRzQAAAAASUVORK5CYII=';

export interface BridgeRequest {
  id: string;
  method: string;
  args: Record<string, unknown>;
  timeoutMs: number;
}

export interface RecordedRequest {
  request: IncomingMessage;
  body: BridgeRequest;
}

export type Responder = (
  body: BridgeRequest,
  response: ServerResponse,
  request: IncomingMessage,
) => void | Promise<void>;

export function success(body: BridgeRequest, data: unknown = { accepted: true }) {
  return { id: body.id, ok: true, sessionId, worldGeneration: 2, data };
}

export function json(response: ServerResponse, body: unknown, statusCode = 200) {
  response.writeHead(statusCode, { 'Content-Type': 'application/json' });
  response.end(JSON.stringify(body));
}

export async function fakeBridge(responder?: Responder) {
  const directory = await mkdtemp(join(tmpdir(), 'oni-mcp-test-'));
  const requests: RecordedRequest[] = [];
  const errors: unknown[] = [];
  const server = createServer(async (request, response) => {
    try {
      const chunks: Buffer[] = [];
      for await (const chunk of request) chunks.push(Buffer.from(chunk));
      const body = JSON.parse(Buffer.concat(chunks).toString()) as BridgeRequest;
      requests.push({ request, body });
      if (responder) await responder(body, response, request);
      else json(response, success(body));
    } catch (error) {
      errors.push(error);
      if (!response.headersSent) response.writeHead(500);
      response.end();
    }
  });
  await new Promise<void>((resolve, reject) => {
    server.once('error', reject);
    server.listen(0, '127.0.0.1', resolve);
  });
  const address = server.address();
  if (!address || typeof address === 'string') throw new Error('Missing test bridge address');
  const url = `http://127.0.0.1:${address.port}`;
  const runtimePath = join(directory, 'runtime.json');
  const config = { url, token, sessionId, protocolVersion: 1 };
  await writeFile(runtimePath, JSON.stringify(config));
  return {
    directory,
    runtimePath,
    url,
    config,
    requests,
    errors,
    async close() {
      server.closeAllConnections();
      await new Promise<void>((resolve, reject) => server.close(error => error ? reject(error) : resolve()));
      await rm(directory, { recursive: true, force: true });
    },
  };
}
