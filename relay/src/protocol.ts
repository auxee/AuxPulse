export const PROTOCOL_VERSION = 1;
export const MAX_MESSAGE_BYTES = 4096;
export const CODE_LENGTH = 6;
export const CODE_ALPHABET = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
export const MAX_NAME_LENGTH = 64;
export const MAX_REASON_LENGTH = 200;
export const MAX_SESSION_LENGTH = 64;

export const MESSAGE_TYPES = [
  "host",
  "join",
  "joinPending",
  "approved",
  "denied",
  "control",
  "status",
  "end",
  "safeword",
  "ping",
  "pong",
  "error",
] as const;

export type MessageType = (typeof MESSAGE_TYPES)[number];

export const PATTERNS = ["steady", "pulse", "wave", "escalate", "tease", "heartbeat"] as const;

export const HOST_TO_PARTNER: ReadonlySet<MessageType> = new Set<MessageType>([
  "joinPending",
  "approved",
  "denied",
  "status",
  "end",
  "safeword",
  "ping",
  "pong",
]);

export const PARTNER_TO_HOST: ReadonlySet<MessageType> = new Set<MessageType>(["control", "end", "ping", "pong"]);

export const NEEDS_APPROVAL: ReadonlySet<MessageType> = new Set<MessageType>(["control", "status"]);

export interface Envelope {
  v: number;
  type: MessageType;
  session?: string;
  seq?: number;
  sentAtMs?: number;
  code?: string;
  name?: string;
  reason?: string;
  control?: Record<string, unknown>;
  status?: Record<string, unknown>;
}

export type ParseResult = { ok: true; message: Envelope } | { ok: false; error: string };

const TOP_LEVEL = new Set(["v", "type", "session", "seq", "sentAtMs", "code", "name", "reason", "control", "status"]);

const CONTROL_FIELDS: Record<string, "number" | "boolean" | "pattern"> = {
  level: "number",
  pattern: "pattern",
  holdMax: "boolean",
  takeover: "boolean",
  paused: "boolean",
  pad: "boolean",
  padX: "number",
  padDown: "boolean",
};

const STATUS_FIELDS: Record<string, "number" | "boolean"> = {
  appliedLevel: "number",
  cap: "number",
  hostPaused: "boolean",
  panic: "boolean",
  takeoverAllowed: "boolean",
  takeoverActive: "boolean",
  expiresAtMs: "number",
  toyCount: "number",
};

const textEncoder = new TextEncoder();

export function byteLength(text: string): number {
  return textEncoder.encode(text).length;
}

export function normalizeCode(input: unknown): string {
  if (typeof input !== "string") {
    return "";
  }
  return input.replace(/[^0-9A-Za-z]/g, "").toUpperCase();
}

export function isWellFormedCode(input: unknown): boolean {
  const code = normalizeCode(input);
  if (code.length !== CODE_LENGTH) {
    return false;
  }
  for (const c of code) {
    if (!CODE_ALPHABET.includes(c)) {
      return false;
    }
  }
  return true;
}

export function isSessionId(value: unknown): value is string {
  return typeof value === "string" && /^[0-9A-Fa-f]{32}$/.test(value);
}

function isPlainObject(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function isFiniteNumber(value: unknown): value is number {
  return typeof value === "number" && Number.isFinite(value);
}

function checkBody(value: unknown, fields: Record<string, string>): boolean {
  if (!isPlainObject(value)) {
    return false;
  }
  for (const [key, field] of Object.entries(value)) {
    const kind = fields[key];
    if (kind === undefined) {
      return false;
    }
    if (kind === "number" && !isFiniteNumber(field)) {
      return false;
    }
    if (kind === "boolean" && typeof field !== "boolean") {
      return false;
    }
    if (kind === "pattern" && field !== null && !(PATTERNS as readonly unknown[]).includes(field)) {
      return false;
    }
  }
  return true;
}

export function parseMessage(text: string): ParseResult {
  if (byteLength(text) > MAX_MESSAGE_BYTES) {
    return { ok: false, error: "Message too big" };
  }
  let raw: unknown;
  try {
    raw = JSON.parse(text);
  } catch {
    return { ok: false, error: "Not JSON" };
  }
  if (!isPlainObject(raw)) {
    return { ok: false, error: "Not an object" };
  }
  for (const key of Object.keys(raw)) {
    if (!TOP_LEVEL.has(key)) {
      return { ok: false, error: "Unknown field" };
    }
  }
  if (raw.v !== PROTOCOL_VERSION) {
    return { ok: false, error: "Unsupported version" };
  }
  if (typeof raw.type !== "string" || !(MESSAGE_TYPES as readonly string[]).includes(raw.type)) {
    return { ok: false, error: "Unknown type" };
  }
  if (raw.session !== undefined && (typeof raw.session !== "string" || raw.session.length > MAX_SESSION_LENGTH)) {
    return { ok: false, error: "Bad session" };
  }
  if (raw.seq !== undefined && !(Number.isSafeInteger(raw.seq) && (raw.seq as number) >= 0)) {
    return { ok: false, error: "Bad seq" };
  }
  if (raw.sentAtMs !== undefined && !(Number.isSafeInteger(raw.sentAtMs) && (raw.sentAtMs as number) >= 0)) {
    return { ok: false, error: "Bad time" };
  }
  if (raw.code !== undefined && (typeof raw.code !== "string" || raw.code.length > 16)) {
    return { ok: false, error: "Bad code" };
  }
  if (raw.name !== undefined && (typeof raw.name !== "string" || raw.name.length > MAX_NAME_LENGTH)) {
    return { ok: false, error: "Bad name" };
  }
  if (raw.reason !== undefined && (typeof raw.reason !== "string" || raw.reason.length > MAX_REASON_LENGTH)) {
    return { ok: false, error: "Bad reason" };
  }
  if (raw.control !== undefined && !checkBody(raw.control, CONTROL_FIELDS)) {
    return { ok: false, error: "Bad control" };
  }
  if (raw.status !== undefined && !checkBody(raw.status, STATUS_FIELDS)) {
    return { ok: false, error: "Bad status" };
  }
  const message = raw as unknown as Envelope;
  if ((message.type === "host" || message.type === "join") && !isWellFormedCode(message.code)) {
    return { ok: false, error: "Bad code" };
  }
  if (message.type === "control" && message.control === undefined) {
    return { ok: false, error: "Missing control" };
  }
  if (message.type === "status" && message.status === undefined) {
    return { ok: false, error: "Missing status" };
  }
  if (message.type === "approved" && !isSessionId(message.session)) {
    return { ok: false, error: "Bad session" };
  }
  return { ok: true, message };
}

export function relayMessage(type: "end" | "error", reason: string, session = ""): string {
  return JSON.stringify({ v: PROTOCOL_VERSION, type, session, seq: 0, sentAtMs: Date.now(), reason });
}
