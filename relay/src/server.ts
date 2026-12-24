import { createRelay, type RelayOptions } from "./relay.ts";

function readNumber(name: string, fallback: number): number {
  const raw = process.env[name];
  if (raw === undefined || raw.trim() === "") {
    return fallback;
  }
  const value = Number(raw);
  if (!Number.isFinite(value) || value < 0) {
    throw new Error(`${name} must be a non-negative number`);
  }
  return value;
}

function readFlag(name: string): boolean {
  return ["1", "true", "yes", "on"].includes((process.env[name] ?? "").trim().toLowerCase());
}

export function optionsFromEnv(): RelayOptions {
  const cert = process.env.RELAY_TLS_CERT?.trim();
  const key = process.env.RELAY_TLS_KEY?.trim();
  if (Boolean(cert) !== Boolean(key)) {
    throw new Error("Set both RELAY_TLS_CERT and RELAY_TLS_KEY, or neither");
  }
  return {
    hostname: process.env.RELAY_HOST?.trim() || "127.0.0.1",
    port: readNumber("RELAY_PORT", 8787),
    tls: cert && key ? { cert, key } : undefined,
    trustProxy: readFlag("RELAY_TRUST_PROXY"),
    allowedOrigins: (process.env.RELAY_ALLOWED_ORIGINS ?? "").split(",").map((o) => o.trim()).filter((o) => o.length > 0),
    codeTtlMs: readNumber("RELAY_CODE_TTL_SECONDS", 300) * 1000,
    idleTimeoutMs: readNumber("RELAY_IDLE_SECONDS", 60) * 1000,
    maxConnections: readNumber("RELAY_MAX_CONNECTIONS", 500),
    maxPerIp: readNumber("RELAY_MAX_PER_IP", 8),
    maxRooms: readNumber("RELAY_MAX_ROOMS", 200),
  };
}

if (import.meta.main) {
  const options = optionsFromEnv();
  const relay = createRelay(options);
  const mode = options.tls ? "direct TLS" : options.trustProxy ? "behind a TLS proxy" : "plain (local testing or TLS proxy)";
  console.log(`AuxPulse relay listening on ${relay.url} (${mode})`);
  let stopping = false;
  const shutdown = async (signal: string) => {
    if (stopping) {
      return;
    }
    stopping = true;
    console.log(`Stopping on ${signal}`);
    await relay.stop();
    process.exit(0);
  };
  process.on("SIGINT", () => void shutdown("SIGINT"));
  process.on("SIGTERM", () => void shutdown("SIGTERM"));
}
