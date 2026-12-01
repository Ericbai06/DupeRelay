import * as z from "zod/v4";
import { BridgeError } from "./errors.js";

// Chat is participant-supplied data. It never becomes a prompt or a dispatched operation.
const unicodeText = z.string().min(1).max(1024).refine(text => {
  for (let index = 0; index < text.length; index++) {
    const unit = text.charCodeAt(index);
    if (unit >= 0xd800 && unit <= 0xdbff) {
      const next = text.charCodeAt(++index);
      if (!(next >= 0xdc00 && next <= 0xdfff)) return false;
    } else if (unit >= 0xdc00 && unit <= 0xdfff) return false;
  }
  return Buffer.byteLength(text, "utf8") <= 4096;
}, "text must be valid Unicode and at most 4096 UTF-8 bytes");
export const chatReadFields = {
  afterSequence: z.number().int().min(0).max(Number.MAX_SAFE_INTEGER).optional(),
  limit: z.number().int().min(1).max(100).optional(),
  roomId: z.string().regex(/^[0-9a-fA-F]{32}$/).optional(),
};
export const chatSendFields = {
  text: unicodeText,
  requestId: z.string().regex(/^[A-Za-z0-9._:-]{1,64}$/).optional(),
};
const common = { expectedWorldGeneration: z.number().int().min(0).max(2_147_483_647).optional() };
const read = z.strictObject({ ...chatReadFields, ...common });
const send = z.strictObject({ ...chatSendFields, ...common });

export function validateChatArgs(method: string, args: Record<string, unknown>): Record<string, unknown> {
  const schema = method === "chat.read" ? read : method === "chat.send" ? send : undefined;
  if (!schema) throw new BridgeError("UNKNOWN_METHOD", "Unknown chat method. Use chat.read or chat.send.");
  const parsed = schema.safeParse(args);
  if (!parsed.success) throw new BridgeError("INVALID_ARGUMENT", "Invalid chat arguments: " + parsed.error.issues.map(issue => `${issue.path.join('.') || 'args'}: ${issue.message}`).join('; '));
  return parsed.data;
}
