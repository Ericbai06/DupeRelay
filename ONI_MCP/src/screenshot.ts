import type { BridgeResponse } from "./client.js";
import { BridgeError } from "./errors.js";

export interface Screenshot {
  mimeType: "image/png" | "image/jpeg" | "image/webp";
  base64: string;
}

export function parseScreenshot(response: BridgeResponse): Screenshot {
  const { mimeType, base64 } = response.data;
  if ((mimeType !== "image/png" && mimeType !== "image/jpeg" && mimeType !== "image/webp") ||
      typeof base64 !== "string" || !base64 ||
      base64.length % 4 !== 0 || !/^[A-Za-z0-9+/]*={0,2}$/.test(base64) ||
      Buffer.from(base64, "base64").toString("base64") !== base64) {
    throw new BridgeError("INVALID_RESPONSE", "Screenshot response must contain an image MIME type and valid base64 image data.");
  }
  return { mimeType, base64 };
}
