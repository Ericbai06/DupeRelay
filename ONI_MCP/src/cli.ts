#!/usr/bin/env node
import { writeFile } from "node:fs/promises";
import path from "node:path";
import { BridgeClient } from "./client.js";
import { isRecord } from "./config.js";
import { BridgeError, errorPayload } from "./errors.js";
import { parseOptions } from "./options.js";
import { parseScreenshot } from "./screenshot.js";

const usage = `Usage:
  oni capabilities [--runtime /path/to/runtime.json]
  oni status
  oni call <method> [--args '{"key":"value"}']
  oni screenshot --output screen.png
  oni chat read [--args '{"afterSequence":0,"limit":50}']
  oni chat send --args '{"text":"hello","requestId":"greeting-1"}'

Options: --runtime <file>, --timeout <100..30000>, --help
ONI_MCP_RUNTIME selects the runtime file when --runtime is omitted.
Discover the current operation contracts with "oni capabilities".
`;

try {
  const options = parseOptions(process.argv.slice(2));
  if (options.help || options.positionals.length === 0) {
    process.stdout.write(usage);
  } else {
    const [command, method, ...extra] = options.positionals;
    if (extra.length || (command !== "call" && command !== "chat" && method !== undefined)) {
      throw new BridgeError("INVALID_ARGUMENT", "Unexpected positional arguments. Use --help for usage.");
    }
    if (command !== "call" && command !== "chat" && options.args !== undefined) {
      throw new BridgeError("INVALID_ARGUMENT", "--args is supported only with call or chat.");
    }
    if (command !== "screenshot" && options.output !== undefined) {
      throw new BridgeError("INVALID_ARGUMENT", "--output is supported only with screenshot.");
    }
    const client = new BridgeClient(options.clientOptions);
    let operation: string;
    let args: Record<string, unknown> = {};
    switch (command) {
      case "capabilities": operation = "system.capabilities"; break;
      case "status": operation = "session.status"; break;
      case "screenshot":
        if (!options.output) throw new BridgeError("INVALID_ARGUMENT", "screenshot requires --output <file>.");
        operation = "ui.screenshot";
        break;
      case "chat":
        if (method !== "read" && method !== "send") throw new BridgeError("INVALID_ARGUMENT", "chat requires read or send.");
        operation = `chat.${method}`;
        break;
      case "call":
        if (!method) throw new BridgeError("INVALID_ARGUMENT", "call requires a method from oni capabilities.");
        operation = method;
        break;
      default: throw new BridgeError("INVALID_ARGUMENT", `Unknown command: ${command}. Use --help for usage.`);
    }
    if (options.args !== undefined) {
      let parsed: unknown;
      try { parsed = JSON.parse(options.args); }
      catch { throw new BridgeError("INVALID_ARGUMENT", "--args must contain valid JSON."); }
      if (!isRecord(parsed)) throw new BridgeError("INVALID_ARGUMENT", "--args must be a JSON object.");
      args = parsed;
    }
    const response = await client.call(operation, args);
    if (command === "screenshot") {
      const screenshot = parseScreenshot(response);
      const output = path.resolve(options.output!);
      try {
        await writeFile(output, Buffer.from(screenshot.base64, "base64"), { flag: "wx" });
      } catch (error) {
        if (isRecord(error) && error.code === "EEXIST") {
          throw new BridgeError("OUTPUT_EXISTS", `Output file already exists: ${output}. Choose a new output path.`);
        }
        throw new BridgeError("OUTPUT_WRITE_FAILED", `Unable to write screenshot to ${output}. Check the directory and permissions.`);
      }
      process.stdout.write(`${JSON.stringify({ ok: true, output, mimeType: screenshot.mimeType, sessionId: response.sessionId, worldGeneration: response.worldGeneration })}\n`);
    } else {
      process.stdout.write(`${JSON.stringify(response, null, 2)}\n`);
    }
  }
} catch (error) {
  process.stderr.write(`${JSON.stringify({ ok: false, error: errorPayload(error) })}\n`);
  process.exitCode = 1;
}
