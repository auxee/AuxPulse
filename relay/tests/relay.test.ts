import { afterEach, describe, expect, test } from "bun:test";
import { createRelay, type Relay, type RelayOptions } from "../src/relay.ts";
import { parseMessage } from "../src/protocol.ts";

const SESSION = "0123456789ABCDEF0123456789ABCDEF";

interface Received {
  type: string;
  session?: string;
  reason?: string;
  [key: string]: unknown;
}

class Client {
  readonly ws: WebSocket;
  readonly inbox: Received[] = [];
  readonly raw: string[] = [];
  readonly opened: Promise<void>;
  readonly closed: Promise<number>;
  private waiters: Array<() => void> = [];

  constructor(url: string, headers?: Record<string, string>) {
    this.ws = new WebSocket(url, headers ? ({ headers } as unknown as string[]) : undefined);
    this.opened = new Promise((resolve, reject) => {
      this.ws.addEventListener("open", () => resolve());
      this.ws.addEventListener("error", () => reject(new Error("socket error")));
    });
    this.closed = new Promise((resolve) => {
      this.ws.addEventListener("close", (event) => {
        resolve(event.code);
        this.wake();
      });
    });
    this.ws.addEventListener("message", (event) => {
      const text = String(event.data);
      this.raw.push(text);
      this.inbox.push(JSON.parse(text) as Received);
      this.wake();
    });
  }

  private wake(): void {
    const waiters = this.waiters;
    this.waiters = [];
    for (const waiter of waiters) {
      waiter();
    }
  }

  send(message: Record<string, unknown> | string): void {
    this.ws.send(typeof message === "string" ? message : JSON.stringify(message));
  }

  async next(type: string, timeoutMs = 2000): Promise<Received> {
    const deadline = Date.now() + timeoutMs;
    for (;;) {
      const index = this.inbox.findIndex((m) => m.type === type);
      if (index >= 0) {
        return this.inbox.splice(index, 1)[0]!;
      }
      const left = deadline - Date.now();
      if (left <= 0) {
        throw new Error(`no ${type} message, got ${JSON.stringify(this.inbox)}`);
      }
      await new Promise<void>((resolve) => {
        const timer = setTimeout(resolve, left);
        this.waiters.push(() => {
          clearTimeout(timer);
          resolve();
        });
      });
    }
  }

  async closeCode(timeoutMs = 2000): Promise<number> {
    return Promise.race([this.closed, Bun.sleep(timeoutMs).then(() => -1)]);
  }
}

let relays: Relay[] = [];
let clients: Client[] = [];

afterEach(async () => {
  for (const client of clients) {
    try {
      client.ws.close();
    } catch {
      continue;
    }
  }
  clients = [];
  for (const relay of relays) {
    await relay.stop();
  }
  relays = [];
});

function start(options: RelayOptions = {}): Relay {
  const relay = createRelay({ port: 0, log: () => {}, ...options });
  relays.push(relay);
  return relay;
}

async function connect(relay: Relay, headers?: Record<string, string>): Promise<Client> {
  const client = new Client(relay.url, headers);
  clients.push(client);
  await client.opened;
  return client;
}

const host = (code: string) => ({ v: 1, type: "host", session: "", seq: 0, sentAtMs: Date.now(), code });
const join = (code: string, name = "Partner") => ({ v: 1, type: "join", session: "", seq: 0, sentAtMs: Date.now(), code, name });
const pending = () => ({ v: 1, type: "joinPending", session: "", seq: 0, sentAtMs: Date.now() });
const approved = (session = SESSION) => ({
  v: 1,
  type: "approved",
  session,
  seq: 1,
  sentAtMs: Date.now(),
  status: { appliedLevel: 0, cap: 0.5, hostPaused: false, panic: false, takeoverAllowed: false, takeoverActive: false, expiresAtMs: Date.now() + 60_000, toyCount: 1 },
});
const control = (seq: number, level = 0.4, session = SESSION) => ({
  v: 1,
  type: "control",
  session,
  seq,
  sentAtMs: Date.now(),
  control: { level, pattern: "pulse", holdMax: false, takeover: false, paused: false },
});
const status = (seq: number, session = SESSION) => ({
  v: 1,
  type: "status",
  session,
  seq,
  sentAtMs: Date.now(),
  status: { appliedLevel: 0.2, cap: 0.5, hostPaused: false, panic: false, takeoverAllowed: false, takeoverActive: false, expiresAtMs: Date.now() + 60_000, toyCount: 1 },
});

async function pair(relay: Relay, code = "ABC234"): Promise<{ h: Client; p: Client }> {
  const h = await connect(relay);
  h.send(host(code));
  await Bun.sleep(20);
  const p = await connect(relay);
  p.send(join(code));
  await h.next("join");
  return { h, p };
}

async function approvedPair(relay: Relay, code = "ABC234"): Promise<{ h: Client; p: Client }> {
  const pairResult = await pair(relay, code);
  pairResult.h.send(pending());
  await pairResult.p.next("joinPending");
  pairResult.h.send(approved());
  await pairResult.p.next("approved");
  return pairResult;
}

describe("pairing", () => {
  test("host and partner pair by code and the join reaches the host unchanged", async () => {
    const relay = start();
    const h = await connect(relay);
    h.send(host("ABC234"));
    await Bun.sleep(20);
    expect(relay.stats().waiting).toBe(1);
    const p = await connect(relay);
    const frame = JSON.stringify(join("abc-234", "Kiri"));
    p.send(frame);
    const received = await h.next("join");
    expect(received.name).toBe("Kiri");
    expect(h.raw).toContain(frame);
    expect(relay.stats()).toEqual({ ok: true, rooms: 1, waiting: 0, connections: 2 });
  });

  test("health endpoint reports counts", async () => {
    const relay = start();
    const response = await fetch(relay.url.replace("ws://", "http://") + "healthz");
    expect(response.status).toBe(200);
    expect(await response.json()).toEqual({ ok: true, rooms: 0, waiting: 0, connections: 0 });
    const other = await fetch(relay.url.replace("ws://", "http://"));
    expect(other.status).toBe(404);
  });

  test("a code can only be hosted once at a time", async () => {
    const relay = start();
    const first = await connect(relay);
    first.send(host("ABC234"));
    await Bun.sleep(20);
    const second = await connect(relay);
    second.send(host("ABC234"));
    expect((await second.next("error")).reason).toBe("Code already in use");
    expect(await second.closeCode()).toBe(1008);
    expect(relay.stats().waiting).toBe(1);
  });

  test("unknown code is rejected", async () => {
    const relay = start();
    const p = await connect(relay);
    p.send(join("ZZZ999"));
    expect((await p.next("error")).reason).toBe("Unknown or used code");
    expect(await p.closeCode()).toBe(1008);
  });

  test("first message must be host or join", async () => {
    const relay = start();
    const c = await connect(relay);
    c.send(control(1));
    expect((await c.next("error")).reason).toBe("Send host or join first");
    expect(await c.closeCode()).toBe(1008);
  });

  test("no hello in time closes the connection", async () => {
    const relay = start({ helloTimeoutMs: 100, sweepMs: 20 });
    const c = await connect(relay);
    expect((await c.next("error")).reason).toBe("No hello");
    expect(await c.closeCode()).toBe(1008);
  });
});

describe("duplicate join", () => {
  test("second join with the same code is rejected and the first pair keeps working", async () => {
    const relay = start();
    const { h, p } = await approvedPair(relay);
    const intruder = await connect(relay);
    intruder.send(join("ABC234", "Intruder"));
    expect((await intruder.next("error")).reason).toBe("Unknown or used code");
    expect(await intruder.closeCode()).toBe(1008);
    p.send(control(2));
    expect((await h.next("control")).seq).toBe(2);
    expect(h.inbox.some((m) => m.type === "join")).toBe(false);
  });

  test("a second hello on a paired connection is rejected", async () => {
    const relay = start();
    const { h, p } = await pair(relay);
    p.send(join("ABC234"));
    expect((await p.next("error")).reason).toBe("Already paired");
    expect((await h.next("end")).reason).toBe("Partner disconnected");
  });

  test("repeated failed joins from one address are throttled", async () => {
    const relay = start({ failedJoinLimit: 3 });
    for (let i = 0; i < 3; i++) {
      const c = await connect(relay);
      c.send(join("ZZZ999"));
      await c.closeCode();
    }
    const h = await connect(relay);
    h.send(host("ABC234"));
    await Bun.sleep(20);
    const p = await connect(relay);
    p.send(join("ABC234"));
    expect((await p.next("error")).reason).toBe("Too many failed joins, wait a minute");
    expect(await p.closeCode()).toBe(1013);
  });
});

describe("room isolation", () => {
  test("two rooms never see each other's messages", async () => {
    const relay = start();
    const a = await approvedPair(relay, "AAA222");
    const b = await approvedPair(relay, "BBB333");
    a.p.send(control(5, 0.1));
    b.p.send(control(6, 0.9));
    expect((await a.h.next("control")).seq).toBe(5);
    expect((await b.h.next("control")).seq).toBe(6);
    a.h.send(status(7));
    expect((await a.p.next("status")).seq).toBe(7);
    await Bun.sleep(50);
    expect(a.h.inbox.length).toBe(0);
    expect(b.h.inbox.length).toBe(0);
    expect(b.p.inbox.length).toBe(0);
  });
});

describe("forwarding after approval", () => {
  test("control and status are held back until the host approves", async () => {
    const relay = start();
    const { h, p } = await pair(relay);
    p.send(control(1));
    h.send(status(1));
    await Bun.sleep(50);
    expect(h.inbox.length).toBe(0);
    expect(p.inbox.length).toBe(0);
    h.send(pending());
    await p.next("joinPending");
    h.send(approved());
    expect((await p.next("approved")).session).toBe(SESSION);
    const frame = JSON.stringify(control(2, 0.33));
    p.send(frame);
    await h.next("control");
    expect(h.raw).toContain(frame);
    h.send(status(2));
    expect((await p.next("status")).seq).toBe(2);
  });

  test("denied is forwarded to the partner", async () => {
    const relay = start();
    const { h, p } = await pair(relay);
    h.send({ v: 1, type: "denied", session: "", seq: 0, sentAtMs: Date.now(), reason: "Busy" });
    expect((await p.next("denied")).reason).toBe("Busy");
  });

  test("safeword and end pass through", async () => {
    const relay = start();
    const { h, p } = await approvedPair(relay);
    h.send({ v: 1, type: "safeword", session: SESSION, seq: 9, sentAtMs: Date.now() });
    expect((await p.next("safeword")).seq).toBe(9);
    p.send({ v: 1, type: "end", session: SESSION, seq: 3, sentAtMs: Date.now(), reason: "Bye" });
    expect((await h.next("end")).reason).toBe("Bye");
  });

  test("messages a role may not send close the connection", async () => {
    const relay = start();
    const { h, p } = await approvedPair(relay);
    p.send(status(3));
    expect((await p.next("error")).reason).toBe("Message not allowed");
    expect(await p.closeCode()).toBe(1008);
    expect((await h.next("end")).reason).toBe("Partner disconnected");
  });

  test("host messages before a partner joins are dropped", async () => {
    const relay = start();
    const h = await connect(relay);
    h.send(host("ABC234"));
    h.send(pending());
    await Bun.sleep(20);
    const p = await connect(relay);
    p.send(join("ABC234"));
    await h.next("join");
    await Bun.sleep(30);
    expect(p.inbox.length).toBe(0);
  });
});

describe("message checks", () => {
  test("oversized messages are refused", async () => {
    const relay = start();
    const { h, p } = await approvedPair(relay);
    p.send(JSON.stringify({ ...control(2), reason: "x".repeat(5000) }));
    expect(await p.closeCode()).toBe(1009);
    expect((await h.next("end")).reason).toBe("Partner disconnected");
  });

  test("binary frames are refused", async () => {
    const relay = start();
    const c = await connect(relay);
    c.ws.send(new Uint8Array([1, 2, 3]));
    expect(await c.closeCode()).toBe(1003);
  });

  test("wrong shapes are refused", async () => {
    const bad = [
      "not json",
      "[1,2]",
      JSON.stringify({ v: 2, type: "host", code: "ABC234" }),
      JSON.stringify({ v: 1, type: "nope" }),
      JSON.stringify({ v: 1, type: "host", code: "ABC23" }),
      JSON.stringify({ v: 1, type: "host", code: "ABCDE1" }),
      JSON.stringify({ v: 1, type: "host", code: "ABC234", extra: true }),
      JSON.stringify({ v: 1, type: "control", session: SESSION, seq: 1 }),
      JSON.stringify({ v: 1, type: "control", control: { level: "high" } }),
      JSON.stringify({ v: 1, type: "control", control: { level: 0.5, pattern: "spin" } }),
      JSON.stringify({ v: 1, type: "control", control: { level: 0.5, other: 1 } }),
      JSON.stringify({ v: 1, type: "status", status: { cap: true } }),
      JSON.stringify({ v: 1, type: "approved", session: "short" }),
      JSON.stringify({ v: 1, type: "join", code: "ABC234", name: "n".repeat(65) }),
      JSON.stringify({ v: 1, type: "ping", seq: -1 }),
      JSON.stringify({ v: 1, type: "ping", sentAtMs: 1.5 }),
    ];
    for (const text of bad) {
      expect(parseMessage(text).ok).toBe(false);
    }
    for (const good of [host("ABC234"), join("abc 234"), control(1), status(1), approved(), pending()]) {
      expect(parseMessage(JSON.stringify(good)).ok).toBe(true);
    }
    const relay = start();
    const c = await connect(relay);
    c.send(JSON.stringify({ v: 1, type: "host", code: "ABC234", extra: true }));
    expect((await c.next("error")).reason).toBe("Unknown field");
    expect(await c.closeCode()).toBe(1008);
  });

  test("plugin-style messages with omitted nulls pass", () => {
    const fromPlugin = '{"v":1,"type":"control","session":"0123456789ABCDEF0123456789ABCDEF","seq":4,"sentAtMs":1798086816000,"control":{"level":0.5,"holdMax":false,"takeover":false,"paused":false}}';
    expect(parseMessage(fromPlugin).ok).toBe(true);
  });

  test("drag pad fields pass and keep their types", () => {
    const withPad = '{"v":1,"type":"control","session":"0123456789ABCDEF0123456789ABCDEF","seq":5,"sentAtMs":1798086816000,"control":{"level":0.7,"holdMax":false,"takeover":false,"paused":false,"pad":true,"padX":0.25,"padDown":true}}';
    expect(parseMessage(withPad).ok).toBe(true);
    expect(parseMessage(JSON.stringify({ v: 1, type: "control", control: { level: 0.5, pad: "yes" } })).ok).toBe(false);
    expect(parseMessage(JSON.stringify({ v: 1, type: "control", control: { level: 0.5, padX: "left" } })).ok).toBe(false);
  });
});

describe("limits", () => {
  test("a flood of messages closes the connection", async () => {
    const relay = start({ ratePerSecond: 10, rateBurst: 20 });
    const { h, p } = await approvedPair(relay);
    for (let i = 0; i < 60; i++) {
      p.send(control(10 + i));
    }
    expect((await p.next("error")).reason).toBe("Too many messages");
    expect(await p.closeCode()).toBe(1008);
    expect((await h.next("end")).reason).toBe("Partner disconnected");
  });

  test("normal partner rate is fine", async () => {
    const relay = start();
    const { h, p } = await approvedPair(relay);
    for (let i = 0; i < 30; i++) {
      p.send(control(10 + i));
      await Bun.sleep(50);
    }
    await Bun.sleep(50);
    expect(h.inbox.filter((m) => m.type === "control").length).toBe(30);
    expect(p.ws.readyState).toBe(WebSocket.OPEN);
  });

  test("connections per address are capped", async () => {
    const relay = start({ maxPerIp: 2 });
    await connect(relay);
    await connect(relay);
    const third = new Client(relay.url);
    clients.push(third);
    await expect(third.opened).rejects.toThrow();
    const response = await fetch(relay.url.replace("ws://", "http://"), { headers: { upgrade: "websocket", connection: "upgrade", "sec-websocket-version": "13", "sec-websocket-key": "dGhlIHNhbXBsZSBub25jZQ==" } });
    expect(response.status).toBe(429);
  });

  test("total connections are capped", async () => {
    const relay = start({ maxConnections: 1 });
    await connect(relay);
    const second = new Client(relay.url);
    clients.push(second);
    await expect(second.opened).rejects.toThrow();
  });

  test("rooms are capped", async () => {
    const relay = start({ maxRooms: 1 });
    const a = await connect(relay);
    a.send(host("AAA222"));
    await Bun.sleep(20);
    const b = await connect(relay);
    b.send(host("BBB333"));
    expect((await b.next("error")).reason).toBe("Relay is full");
    expect(await b.closeCode()).toBe(1013);
  });

  test("browser origins are refused unless allowed", async () => {
    const relay = start();
    const c = new Client(relay.url, { origin: "https://evil.example" });
    clients.push(c);
    await expect(c.opened).rejects.toThrow();
    const allowedRelay = start({ allowedOrigins: ["https://ok.example"] });
    const ok = await connect(allowedRelay, { origin: "https://ok.example" });
    expect(ok.ws.readyState).toBe(WebSocket.OPEN);
  });
});

describe("expiry", () => {
  test("an unused code expires", async () => {
    const relay = start({ codeTtlMs: 150, sweepMs: 20 });
    const h = await connect(relay);
    h.send(host("ABC234"));
    expect((await h.next("end")).reason).toBe("Code expired");
    expect(await h.closeCode()).toBe(1000);
    expect(relay.stats().waiting).toBe(0);
    const p = await connect(relay);
    p.send(join("ABC234"));
    expect((await p.next("error")).reason).toBe("Unknown or used code");
  });

  test("a join that is never approved expires too", async () => {
    const relay = start({ codeTtlMs: 200, sweepMs: 20 });
    const { h, p } = await pair(relay);
    expect((await p.next("end")).reason).toBe("Code expired");
    expect((await h.next("end")).reason).toBe("Code expired");
    expect(relay.stats().rooms).toBe(0);
  });

  test("an approved session does not expire with the code", async () => {
    const relay = start({ codeTtlMs: 150, idleTimeoutMs: 5000, sweepMs: 20 });
    const { h, p } = await approvedPair(relay);
    await Bun.sleep(250);
    p.send(control(2));
    expect((await h.next("control")).seq).toBe(2);
  });

  test("an idle approved session is closed", async () => {
    const relay = start({ idleTimeoutMs: 150, sweepMs: 20 });
    const { h, p } = await approvedPair(relay);
    expect((await p.next("end", 3000)).reason).toBe("Session idle");
    expect((await h.next("end")).session).toBe(SESSION);
  });

  test("a session over the time limit is closed", async () => {
    const relay = start({ maxRoomMs: 200, sweepMs: 20 });
    const { h, p } = await approvedPair(relay);
    const keepAlive = setInterval(() => p.send(control(Date.now())), 30);
    try {
      expect((await h.next("end", 3000)).reason).toBe("Session time limit");
    } finally {
      clearInterval(keepAlive);
    }
  });
});

describe("disconnect cleanup", () => {
  test("partner leaving ends the room and tells the host with the session id", async () => {
    const relay = start();
    const { h, p } = await approvedPair(relay);
    p.ws.close();
    const end = await h.next("end");
    expect(end.reason).toBe("Partner disconnected");
    expect(end.session).toBe(SESSION);
    expect(await h.closeCode()).toBe(1000);
    await Bun.sleep(20);
    expect(relay.stats()).toEqual({ ok: true, rooms: 0, waiting: 0, connections: 0 });
  });

  test("host leaving ends the room and tells the partner", async () => {
    const relay = start();
    const { h, p } = await approvedPair(relay);
    h.ws.close();
    expect((await p.next("end")).reason).toBe("Host disconnected");
    expect(await p.closeCode()).toBe(1000);
    await Bun.sleep(20);
    expect(relay.stats().rooms).toBe(0);
  });

  test("host leaving before anyone joins frees the code", async () => {
    const relay = start();
    const h = await connect(relay);
    h.send(host("ABC234"));
    await Bun.sleep(20);
    h.ws.close();
    await h.closed;
    await Bun.sleep(20);
    expect(relay.stats()).toEqual({ ok: true, rooms: 0, waiting: 0, connections: 0 });
    const again = await connect(relay);
    again.send(host("ABC234"));
    await Bun.sleep(20);
    expect(relay.stats().waiting).toBe(1);
  });
});

describe("shutdown and privacy", () => {
  test("stopping the relay ends every session first", async () => {
    const relay = start();
    const { h, p } = await approvedPair(relay);
    const lonely = await connect(relay);
    await relay.stop();
    relays = [];
    expect((await h.next("end")).reason).toBe("Relay shutting down");
    expect((await p.next("end")).session).toBe(SESSION);
    expect((await lonely.next("end")).reason).toBe("Relay shutting down");
    expect(await h.closeCode()).toBe(1001);
    expect(await lonely.closeCode()).toBe(1001);
  });

  test("the relay never logs codes, names, payloads or addresses", async () => {
    const lines: string[] = [];
    const relay = start({ log: (line) => lines.push(line) });
    const { h, p } = await approvedPair(relay, "QWE789");
    p.send(control(2, 0.77));
    await h.next("control");
    const bad = await connect(relay);
    bad.send("garbage");
    await bad.closeCode();
    p.ws.close();
    await h.closeCode();
    const text = lines.join("\n");
    for (const secret of ["QWE789", "Partner", SESSION, "0.77", "127.0.0.1", "garbage"]) {
      expect(text).not.toContain(secret);
    }
  });
});
