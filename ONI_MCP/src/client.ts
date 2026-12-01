import { randomUUID } from "node:crypto";
import { defaultRuntimePath, isRecord, loadRuntimeConfig } from "./config.js";
import { BridgeError } from "./errors.js";
import { validateChatArgs } from "./chat.js";

export { BridgeError } from "./errors.js";

export const DEFAULT_TIMEOUT_MS = 10_000;
export const MAX_REQUEST_BYTES = 1024 * 1024;
export const MAX_RESPONSE_BYTES = 32 * 1024 * 1024;

export interface BridgeResponse {
  id: string;
  ok: true;
  sessionId: string;
  worldGeneration: number;
  data: Record<string, unknown>;
}

export interface BridgeClientOptions {
  runtimePath?: string;
  timeoutMs?: number;
}

export function validateTimeout(timeoutMs: number): number {
  if (!Number.isInteger(timeoutMs) || timeoutMs < 100 || timeoutMs > 30_000) {
    throw new BridgeError("INVALID_ARGUMENT", "timeoutMs must be an integer between 100 and 30000.");
  }
  return timeoutMs;
}

async function readBoundedResponse(response: Response): Promise<unknown> {
  const advertisedLength = Number(response.headers.get("content-length"));
  if (advertisedLength > MAX_RESPONSE_BYTES) {
    await response.body?.cancel();
    throw new BridgeError("INVALID_RESPONSE", "Bridge response exceeds the 32 MiB limit.");
  }
  const reader = response.body?.getReader();
  if (!reader) throw new BridgeError("INVALID_RESPONSE", "Bridge returned an empty response.");
  let size = 0;
  const chunks: Uint8Array[] = [];
  try {
    for (;;) {
      const next = await reader.read();
      if (next.done) break;
      size += next.value.byteLength;
      if (size > MAX_RESPONSE_BYTES) {
        await reader.cancel();
        throw new BridgeError("INVALID_RESPONSE", "Bridge response exceeds the 32 MiB limit.");
      }
      chunks.push(next.value);
    }
  } finally {
    reader.releaseLock();
  }
  try {
    return JSON.parse(Buffer.concat(chunks, size).toString("utf8")) as unknown;
  } catch {
    throw new BridgeError("INVALID_RESPONSE", "Bridge response is not valid JSON.");
  }
}

export class BridgeClient {
  readonly runtimePath: string;
  readonly timeoutMs: number;

  constructor(options: BridgeClientOptions = {}) {
    this.runtimePath = options.runtimePath ?? defaultRuntimePath();
    this.timeoutMs = validateTimeout(options.timeoutMs ?? DEFAULT_TIMEOUT_MS);
  }

  async call(method: string, args: Record<string, unknown> = {}, timeoutMs = this.timeoutMs): Promise<BridgeResponse> {
    validateTimeout(timeoutMs);
    if (!/^[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*$/.test(method) || method.length > 128 || !isRecord(args)) {
      throw new BridgeError("INVALID_ARGUMENT", "Use a discovered domain.method and an object for args.");
    }
    if (method.startsWith("chat.")) args = validateChatArgs(method, args);
    const id = randomUUID();
    let body: string;
    try {
      body = JSON.stringify({ id, method, args, timeoutMs });
    } catch {
      throw new BridgeError("INVALID_ARGUMENT", "Arguments must be serializable JSON.");
    }
    if (Buffer.byteLength(body, "utf8") > MAX_REQUEST_BYTES) {
      throw new BridgeError("INVALID_ARGUMENT", "Bridge request exceeds the 1 MiB limit.");
    }
    // Read for every call so a restarted game can rotate its token and session.
    const runtime = await loadRuntimeConfig(this.runtimePath);
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);
    try {
      const response = await fetch(`${runtime.url}/call`, {
        method: "POST",
        headers: { "content-type": "application/json", authorization: `Bearer ${runtime.token}` },
        body,
        signal: controller.signal,
        redirect: "error",
      });
      const payload = await readBoundedResponse(response);
      if (!isRecord(payload) || payload.id !== id || typeof payload.ok !== "boolean" ||
          typeof payload.sessionId !== "string" || !Number.isSafeInteger(payload.worldGeneration) ||
          (payload.worldGeneration as number) < 0) {
        throw new BridgeError("INVALID_RESPONSE", "Bridge response has an invalid envelope or request ID.");
      }
      if (payload.sessionId !== runtime.sessionId) {
        throw new BridgeError("SESSION_MISMATCH", "The game session changed during the call. Refresh state before taking further actions.");
      }
      if (!payload.ok) {
        if (!isRecord(payload.error) || typeof payload.error.code !== "string" || typeof payload.error.message !== "string") {
          throw new BridgeError("INVALID_RESPONSE", "Bridge error response is malformed.");
        }
        const details: Record<string, unknown> = {
          id, sessionId: payload.sessionId, worldGeneration: payload.worldGeneration,
        };
        if (typeof payload.error.retryable === "boolean") details.retryable = payload.error.retryable;
        if (typeof payload.error.outcomeMayHaveChanged === "boolean") {
          details.outcomeMayHaveChanged = payload.error.outcomeMayHaveChanged;
        }
        // Keep the receipt contract explicit; never copy arbitrary bridge metadata.
        if (payload.error.code === "RESULT_NOT_RETAINED") {
          for (const field of ["originalOk", "resultRetained"] as const) {
            if (typeof payload.error[field] === "boolean") details[field] = payload.error[field];
          }
        }
        throw new BridgeError(payload.error.code, payload.error.message, details);
      }
      if (!response.ok || !isRecord(payload.data)) {
        throw new BridgeError("INVALID_RESPONSE", "Bridge success response has invalid HTTP status or data.");
      }
      return payload as unknown as BridgeResponse;
    } catch (error) {
      if (error instanceof BridgeError) throw error;
      const code = controller.signal.aborted ? "TIMEOUT" : "BRIDGE_UNAVAILABLE";
      const recovery = "The request was not retried. Query system.request_result with this request id and inspect game state before repeating an action.";
      const message = code === "TIMEOUT"
        ? `Bridge call exceeded ${timeoutMs} ms. Execution outcome may be unknown. ${recovery}`
        : `Unable to reach the local ONI bridge. Ensure the mod is enabled and the game is running. ${recovery}`;
      throw new BridgeError(code, message, { id, sessionId: runtime.sessionId, outcomeMayHaveChanged: true });
    } finally {
      clearTimeout(timer);
    }
  }
}
