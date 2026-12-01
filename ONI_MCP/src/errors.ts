export class BridgeError extends Error {
  constructor(
    public readonly code: string,
    message: string,
    public readonly details?: Record<string, unknown>,
  ) {
    super(message);
    this.name = "BridgeError";
  }
}

export function errorPayload(error: unknown): Record<string, unknown> {
  if (error instanceof BridgeError) {
    return { code: error.code, message: error.message, ...error.details };
  }
  return { code: "INTERNAL_ERROR", message: "Unexpected ONI MCP error." };
}
