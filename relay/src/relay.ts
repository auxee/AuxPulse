import type { Server, ServerWebSocket } from "bun";
import {
  HOST_TO_PARTNER,
  MAX_MESSAGE_BYTES,
  NEEDS_APPROVAL,
  PARTNER_TO_HOST,
  normalizeCode,
  parseMessage,
  relayMessage,
} from "./protocol.ts";

export interface RelayOptions {
  hostname?: string;
  port?: number;
  tls?: { cert: string; key: string };
  trustProxy?: boolean;
  allowedOrigins?: string[];
  codeTtlMs?: number;
  helloTimeoutMs?: number;
  idleTimeoutMs?: number;
  maxRoomMs?: number;
  sweepMs?: number;
  maxConnections?: number;
  maxPerIp?: number;
  maxRooms?: number;
  ratePerSecond?: number;
  rateBurst?: number;
  failedJoinLimit?: number;
  failedJoinWindowMs?: number;
  log?: (line: string) => void;
}

export interface RelayStats {
  ok: true;
  rooms: number;
  waiting: number;
  connections: number;
}

export interface Relay {
  readonly port: number;
  readonly url: string;
  stats(): RelayStats;
  stop(): Promise<void>;
}

type Role = "none" | "host" | "partner";

interface Room {
  code: string;
  host: Socket;
  partner?: Socket;
  approved: boolean;
  session: string;
  createdAt: number;
  lastActivity: number;
  closed: boolean;
}

interface Connection {
  ip: string;
  role: Role;
  room?: Room;
  openedAt: number;
  tokens: number;
  refilledAt: number;
  closing: boolean;
}

type Socket = ServerWebSocket<Connection>;

const CLOSE_NORMAL = 1000;
const CLOSE_GOING_AWAY = 1001;
const CLOSE_UNSUPPORTED = 1003;
const CLOSE_POLICY = 1008;
const CLOSE_TOO_BIG = 1009;
const CLOSE_TRY_LATER = 1013;

function forwardedIp(header: string | null): string | undefined {
  if (!header) {
    return undefined;
  }
  const parts = header.split(",").map((part) => part.trim()).filter((part) => part.length > 0);
  return parts.at(-1);
}

export function createRelay(options: RelayOptions = {}): Relay {
  const codeTtlMs = options.codeTtlMs ?? 5 * 60_000;
  const helloTimeoutMs = options.helloTimeoutMs ?? 10_000;
  const idleTimeoutMs = options.idleTimeoutMs ?? 60_000;
  const maxRoomMs = options.maxRoomMs ?? 250 * 60_000;
  const sweepMs = options.sweepMs ?? 1000;
  const maxConnections = options.maxConnections ?? 500;
  const maxPerIp = options.maxPerIp ?? 8;
  const maxRooms = options.maxRooms ?? 200;
  const ratePerSecond = options.ratePerSecond ?? 40;
  const rateBurst = options.rateBurst ?? 80;
  const failedJoinLimit = options.failedJoinLimit ?? 10;
  const failedJoinWindowMs = options.failedJoinWindowMs ?? 60_000;
  const allowedOrigins = new Set(options.allowedOrigins ?? []);
  const log = options.log ?? ((line: string) => console.log(line));

  const codes = new Map<string, Room>();
  const rooms = new Set<Room>();
  const connections = new Set<Socket>();
  const perIp = new Map<string, number>();
  const failedJoins = new Map<string, { count: number; since: number }>();
  let stopping = false;

  function releaseIp(ip: string): void {
    const count = (perIp.get(ip) ?? 1) - 1;
    if (count <= 0) {
      perIp.delete(ip);
    } else {
      perIp.set(ip, count);
    }
  }

  function closeSocket(ws: Socket, code: number, reason: string): void {
    if (ws.data.closing) {
      return;
    }
    ws.data.closing = true;
    try {
      ws.close(code, reason);
    } catch {
      return;
    }
  }

  function reject(ws: Socket, reason: string, code = CLOSE_POLICY): void {
    if (!ws.data.closing) {
      try {
        ws.send(relayMessage("error", reason));
      } catch {
        return;
      }
    }
    closeSocket(ws, code, reason);
  }

  function endRoom(room: Room, reason: string, code: number, except?: Socket): void {
    if (room.closed) {
      return;
    }
    room.closed = true;
    rooms.delete(room);
    if (codes.get(room.code) === room) {
      codes.delete(room.code);
    }
    for (const peer of [room.host, room.partner]) {
      if (!peer || peer === except || peer.data.closing) {
        continue;
      }
      try {
        peer.send(relayMessage("end", reason, room.session));
      } catch {
        continue;
      }
      peer.data.room = undefined;
      closeSocket(peer, code, reason);
    }
  }

  function allowMessage(connection: Connection, now: number): boolean {
    const elapsed = (now - connection.refilledAt) / 1000;
    connection.tokens = Math.min(rateBurst, connection.tokens + elapsed * ratePerSecond);
    connection.refilledAt = now;
    if (connection.tokens < 1) {
      return false;
    }
    connection.tokens -= 1;
    return true;
  }

  function joinBlocked(ip: string, now: number): boolean {
    const entry = failedJoins.get(ip);
    if (!entry) {
      return false;
    }
    if (now - entry.since > failedJoinWindowMs) {
      failedJoins.delete(ip);
      return false;
    }
    return entry.count >= failedJoinLimit;
  }

  function noteFailedJoin(ip: string, now: number): void {
    const entry = failedJoins.get(ip);
    if (!entry || now - entry.since > failedJoinWindowMs) {
      failedJoins.set(ip, { count: 1, since: now });
    } else {
      entry.count += 1;
    }
  }

  function hello(ws: Socket, text: string, type: string, rawCode: unknown, now: number): void {
    const code = normalizeCode(rawCode);
    if (type === "host") {
      if (rooms.size >= maxRooms) {
        reject(ws, "Relay is full", CLOSE_TRY_LATER);
        return;
      }
      if (codes.has(code)) {
        reject(ws, "Code already in use");
        return;
      }
      const room: Room = { code, host: ws, approved: false, session: "", createdAt: now, lastActivity: now, closed: false };
      codes.set(code, room);
      rooms.add(room);
      ws.data.role = "host";
      ws.data.room = room;
      return;
    }
    if (type === "join") {
      if (joinBlocked(ws.data.ip, now)) {
        reject(ws, "Too many failed joins, wait a minute", CLOSE_TRY_LATER);
        return;
      }
      const room = codes.get(code);
      if (!room || room.partner || room.closed) {
        noteFailedJoin(ws.data.ip, now);
        reject(ws, "Unknown or used code");
        return;
      }
      codes.delete(code);
      room.partner = ws;
      room.lastActivity = now;
      ws.data.role = "partner";
      ws.data.room = room;
      room.host.send(text);
      return;
    }
    reject(ws, "Send host or join first");
  }

  function relay(ws: Socket, text: string, type: string, session: unknown, now: number): void {
    const room = ws.data.room;
    if (!room || room.closed) {
      reject(ws, "No room");
      return;
    }
    const fromHost = ws.data.role === "host";
    const allowed = fromHost ? HOST_TO_PARTNER : PARTNER_TO_HOST;
    if (type === "host" || type === "join") {
      reject(ws, "Already paired");
      return;
    }
    if (!allowed.has(type as never)) {
      reject(ws, "Message not allowed");
      return;
    }
    if (fromHost && !room.partner) {
      if (type === "end") {
        endRoom(room, "Host ended", CLOSE_NORMAL);
        closeSocket(ws, CLOSE_NORMAL, "Host ended");
      }
      return;
    }
    if (NEEDS_APPROVAL.has(type as never) && !room.approved) {
      return;
    }
    if (fromHost && type === "approved" && !room.approved) {
      room.approved = true;
      room.session = typeof session === "string" ? session : "";
    }
    room.lastActivity = now;
    const peer = fromHost ? room.partner : room.host;
    if (peer && !peer.data.closing) {
      peer.send(text);
    }
  }

  function sweep(): void {
    const now = Date.now();
    for (const room of [...rooms]) {
      if (!room.approved && now - room.createdAt > codeTtlMs) {
        endRoom(room, "Code expired", CLOSE_NORMAL);
      } else if (room.approved && now - room.lastActivity > idleTimeoutMs) {
        endRoom(room, "Session idle", CLOSE_NORMAL);
      } else if (now - room.createdAt > maxRoomMs) {
        endRoom(room, "Session time limit", CLOSE_NORMAL);
      }
    }
    for (const ws of connections) {
      if (ws.data.role === "none" && now - ws.data.openedAt > helloTimeoutMs) {
        reject(ws, "No hello");
      }
    }
    for (const [ip, entry] of failedJoins) {
      if (now - entry.since > failedJoinWindowMs) {
        failedJoins.delete(ip);
      }
    }
  }

  function stats(): RelayStats {
    return { ok: true, rooms: rooms.size, waiting: codes.size, connections: connections.size };
  }

  const server: Server<Connection> = Bun.serve<Connection>({
    hostname: options.hostname ?? "127.0.0.1",
    port: options.port ?? 8787,
    tls: options.tls ? { cert: Bun.file(options.tls.cert), key: Bun.file(options.tls.key) } : undefined,
    fetch(request, srv) {
      const url = new URL(request.url);
      if (url.pathname === "/healthz" && request.method === "GET") {
        return Response.json(stats(), { headers: { "cache-control": "no-store" } });
      }
      if (request.headers.get("upgrade")?.toLowerCase() !== "websocket") {
        return new Response("AuxPulse relay\n", { status: 404 });
      }
      if (stopping) {
        return new Response("Shutting down\n", { status: 503 });
      }
      const origin = request.headers.get("origin");
      if (origin !== null && !allowedOrigins.has(origin)) {
        return new Response("Origin not allowed\n", { status: 403 });
      }
      const ip = (options.trustProxy ? forwardedIp(request.headers.get("x-forwarded-for")) : undefined) ?? srv.requestIP(request)?.address ?? "unknown";
      if (connections.size >= maxConnections) {
        return new Response("Relay is full\n", { status: 503 });
      }
      if ((perIp.get(ip) ?? 0) >= maxPerIp) {
        return new Response("Too many connections\n", { status: 429 });
      }
      const now = Date.now();
      perIp.set(ip, (perIp.get(ip) ?? 0) + 1);
      const data: Connection = { ip, role: "none", openedAt: now, tokens: rateBurst, refilledAt: now, closing: false };
      if (srv.upgrade(request, { data })) {
        return undefined;
      }
      releaseIp(ip);
      return new Response("Upgrade failed\n", { status: 400 });
    },
    websocket: {
      maxPayloadLength: MAX_MESSAGE_BYTES,
      idleTimeout: 120,
      sendPings: true,
      perMessageDeflate: false,
      backpressureLimit: 64 * 1024,
      closeOnBackpressureLimit: true,
      open(ws) {
        connections.add(ws);
      },
      message(ws, raw) {
        if (ws.data.closing) {
          return;
        }
        if (typeof raw !== "string") {
          reject(ws, "Text frames only", CLOSE_UNSUPPORTED);
          return;
        }
        const now = Date.now();
        if (!allowMessage(ws.data, now)) {
          reject(ws, "Too many messages");
          return;
        }
        const parsed = parseMessage(raw);
        if (!parsed.ok) {
          reject(ws, parsed.error, parsed.error === "Message too big" ? CLOSE_TOO_BIG : CLOSE_POLICY);
          return;
        }
        const { type, code, session } = parsed.message;
        if (ws.data.role === "none") {
          hello(ws, raw, type, code, now);
        } else {
          relay(ws, raw, type, session, now);
        }
      },
      close(ws) {
        connections.delete(ws);
        releaseIp(ws.data.ip);
        ws.data.closing = true;
        const room = ws.data.room;
        ws.data.room = undefined;
        if (room && !room.closed) {
          endRoom(room, ws.data.role === "host" ? "Host disconnected" : "Partner disconnected", CLOSE_NORMAL, ws);
        }
      },
    },
    error(error) {
      log(`relay error: ${error.name}`);
      return new Response("Error\n", { status: 500 });
    },
  });

  const timer = setInterval(sweep, sweepMs);
  const port = server.port ?? 0;
  const scheme = options.tls ? "wss" : "ws";

  async function stop(): Promise<void> {
    if (stopping) {
      return;
    }
    stopping = true;
    clearInterval(timer);
    for (const room of [...rooms]) {
      endRoom(room, "Relay shutting down", CLOSE_GOING_AWAY);
    }
    for (const ws of [...connections]) {
      if (!ws.data.closing) {
        try {
          ws.send(relayMessage("end", "Relay shutting down"));
        } catch {
          continue;
        }
        closeSocket(ws, CLOSE_GOING_AWAY, "Relay shutting down");
      }
    }
    await Bun.sleep(100);
    await server.stop(true);
  }

  return {
    port,
    url: `${scheme}://${server.hostname}:${port}/`,
    stats,
    stop,
  };
}
