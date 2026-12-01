import { readFile, stat } from "node:fs/promises";
import { homedir } from "node:os";
import path from "node:path";
import { BridgeError } from "./errors.js";

export interface RuntimeConfig {
  url: string;
  token: string;
  sessionId: string;
  protocolVersion: 1;
}

/** Unity player data directory, distinct from ONI's save/mod directory. */
export function defaultRuntimePath(
  platform: NodeJS.Platform = process.platform,
  home: string = homedir(),
  env: NodeJS.ProcessEnv = process.env,
): string {
  if (env.ONI_MCP_RUNTIME) return path.resolve(env.ONI_MCP_RUNTIME);
  if (platform === "win32") {
    return path.win32.join(env.USERPROFILE || home, "AppData", "LocalLow", "Klei", "Oxygen Not Included", "oni-mcp", "runtime.json");
  }
  if (platform === "darwin") {
    return path.join(home, "Library", "Application Support", "unity.Klei.Oxygen Not Included", "oni-mcp", "runtime.json");
  }
  return path.join(env.XDG_CONFIG_HOME || path.join(home, ".config"), "unity3d", "Klei", "Oxygen Not Included", "oni-mcp", "runtime.json");
}

export function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function validateRuntime(value: unknown): RuntimeConfig {
  if (!isRecord(value) || value.protocolVersion !== 1 ||
      typeof value.url !== "string" || typeof value.token !== "string" ||
      !/^[\x21-\x7e]{16,4096}$/.test(value.token) ||
      typeof value.sessionId !== "string" || !value.sessionId || value.sessionId.length > 256) {
    throw new BridgeError("INVALID_RUNTIME_CONFIG", "Runtime file must contain protocolVersion 1, a URL, token, and sessionId.");
  }
  let url: URL;
  try {
    url = new URL(value.url);
  } catch {
    throw new BridgeError("INVALID_RUNTIME_CONFIG", "Runtime file contains an invalid bridge URL.");
  }
  // Literal addresses avoid DNS rebinding; redirects are also disabled in the client.
  const loopback = /^127\.(?:\d{1,3}\.){2}\d{1,3}$/.test(url.hostname) || url.hostname === "[::1]";
  if (url.protocol !== "http:" || !loopback || url.username || url.password ||
      url.pathname !== "/" || url.search || url.hash) {
    throw new BridgeError("INVALID_RUNTIME_CONFIG", "Bridge URL must be an HTTP loopback IP origin, without credentials, path, query, or fragment.");
  }
  return { url: url.origin, token: value.token, sessionId: value.sessionId, protocolVersion: 1 };
}

export async function loadRuntimeConfig(runtimePath: string): Promise<RuntimeConfig> {
  let text: string;
  try {
    const info = await stat(runtimePath);
    if (!info.isFile() || info.size > 64 * 1024) {
      throw new BridgeError("INVALID_RUNTIME_CONFIG", "Runtime file must be a regular JSON file smaller than 64 KiB.");
    }
    text = await readFile(runtimePath, "utf8");
    if (Buffer.byteLength(text, "utf8") > 64 * 1024) {
      throw new BridgeError("INVALID_RUNTIME_CONFIG", "Runtime file exceeds the 64 KiB limit.");
    }
  } catch (error) {
    if (error instanceof BridgeError) throw error;
    if (isRecord(error) && error.code === "ENOENT") {
      throw new BridgeError("RUNTIME_NOT_FOUND", `ONI runtime file not found: ${runtimePath}. Enable the bridge mod and launch the game, or set ONI_MCP_RUNTIME / --runtime.`);
    }
    throw new BridgeError("INVALID_RUNTIME_CONFIG", `Unable to read the ONI runtime file: ${runtimePath}.`);
  }
  let value: unknown;
  try {
    value = JSON.parse(text);
  } catch {
    throw new BridgeError("INVALID_RUNTIME_CONFIG", "Runtime file is not valid JSON.");
  }
  return validateRuntime(value);
}
