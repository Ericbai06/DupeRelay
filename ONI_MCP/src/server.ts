#!/usr/bin/env node
import { serveStdio } from "@modelcontextprotocol/server/stdio";
import { BridgeClient } from "./client.js";
import { BridgeError, errorPayload } from "./errors.js";
import { createServer } from "./mcp.js";
import { parseOptions } from "./options.js";

try {
  const options = parseOptions(process.argv.slice(2));
  if (options.help) {
    process.stderr.write("Usage: oni-mcp [--runtime /path/to/runtime.json] [--timeout 10000]\nServes MCP on stdin/stdout. ONI_MCP_RUNTIME also selects the runtime file.\n");
  } else {
    if (options.positionals.length || options.args !== undefined || options.output !== undefined) {
      throw new BridgeError("INVALID_ARGUMENT", "The MCP server accepts only --runtime, --timeout, or --help. Use the oni CLI for commands.");
    }
    const client = new BridgeClient(options.clientOptions);
    const handle = serveStdio(() => createServer(client));
    const shutdown = () => { void handle.close().catch(() => { process.exitCode = 1; }); };
    process.once("SIGINT", shutdown);
    process.once("SIGTERM", shutdown);
  }
} catch (error) {
  process.stderr.write(`${JSON.stringify(errorPayload(error))}\n`);
  process.exitCode = 1;
}
