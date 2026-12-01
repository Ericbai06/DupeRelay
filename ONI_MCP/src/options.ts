import { parseArgs } from "node:util";
import { BridgeError } from "./errors.js";
import { validateTimeout, type BridgeClientOptions } from "./client.js";

export interface ParsedOptions {
  clientOptions: BridgeClientOptions;
  positionals: string[];
  args: string | undefined;
  output: string | undefined;
  help: boolean;
}

export function parseOptions(argv: string[]): ParsedOptions {
  try {
    const { values, positionals } = parseArgs({
      args: argv,
      allowPositionals: true,
      strict: true,
      options: {
        runtime: { type: "string" },
        timeout: { type: "string" },
        args: { type: "string" },
        output: { type: "string", short: "o" },
        help: { type: "boolean", short: "h" },
      },
    });
    const clientOptions: BridgeClientOptions = {};
    if (values.runtime !== undefined) clientOptions.runtimePath = values.runtime;
    if (values.timeout !== undefined) clientOptions.timeoutMs = validateTimeout(Number(values.timeout));
    return { clientOptions, positionals, args: values.args, output: values.output, help: values.help ?? false };
  } catch (error) {
    if (error instanceof BridgeError) throw error;
    throw new BridgeError("INVALID_ARGUMENT", error instanceof Error ? error.message : "Invalid command-line arguments.");
  }
}
