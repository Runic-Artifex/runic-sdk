// The page side of a window's page transport, for the application role (specs/desktop/host-conformance/README.md,
// "Application scenarios"): the runner loads the window's page as a browser does, opens the transport its bootstrap
// names and speaks the Views protocol over it (specs/application/README.md, "Host bridge (page)"): a request and its
// reply, and the producer's pushes. The transport is the host's private wire, which the adapter names in `describe`
// (`pageTransport`); the driver knows two:
// - `webui-compat/52f9e75`, RunicArtifex.Desktop's (specs/desktop/wire-profile.md): the bootstrap `webui.js` beside the
//   page's surface address, its `TOKEN` and `SESSION_CREDENTIAL`, the WebSocket `_webui_ws_connect`, and binary packets
//   (0xDD, the token, an id, a command): a request is a call of `__raxViews`, a push a raw send to `__raxViewsPush`;
// - `native-bridge/1`, the Rust and C++ hosts' (specs/desktop/native-bridge-wire.md): the socket `/_rax/bridge` with
//   `rax-bridge.1` and `rax-secret.<secret>`, and text frames `<tag> <message>`, `r<tag> <reply>` and `p <push>`. The
//   secret is the adapter's for a window, or serve-only's bootstrap's for the page's path.
import { randomBytes } from "node:crypto";
import { HttpExchange, header, type HttpAnswer } from "./http";
import { upgrade, type WebSocketClient } from "./socket";

// A page the runner loaded: its document's address after redirects, and the cookies its answers set, which the
// runner's later requests for the page carry, as a browser's would.
export class LoadedPage {
  readonly cookies = new Map<string, string>();
  document!: URL;

  // `address` is where the page was loaded from: the URL line's, or the adapter's for a window; `credential` the
  // adapter's, for a transport whose page does not fetch it.
  constructor(readonly address: URL, readonly credential: string | null) {}

  get origin() {
    return this.address.origin;
  }

  // The page's surface: the directory of its address.
  get surface() {
    return new URL("./", this.address);
  }

  cookieHeader(): [string, string][] {
    return this.cookies.size ? [["Cookie", [...this.cookies].map(([name, value]) => `${name}=${value}`).join("; ")]] : [];
  }

  keep(answer: HttpAnswer) {
    for (const [name, value] of answer.headers) {
      if (name !== "set-cookie") continue;
      const pair = value.split(";")[0];
      const equals = pair.indexOf("=");
      if (equals > 0) this.cookies.set(pair.slice(0, equals).trim(), pair.slice(equals + 1).trim());
    }
  }

  // A GET of the page's origin with its cookies, as a same-origin fetch of the page.
  async get(url: URL, timeoutMs: number, headers: [string, string][] = []): Promise<HttpAnswer> {
    const answer = await HttpExchange.fetch({ url, method: "GET", headers: [...this.cookieHeader(), ...headers] }, timeoutMs);
    if (!answer) throw new Error(`GET ${url.pathname} was not answered`);
    this.keep(answer);
    return answer;
  }

  // Loads the document as a browser does: follows redirects within the origin, at most five.
  async load(timeoutMs: number): Promise<HttpAnswer> {
    let url = this.address;
    for (let i = 0; i < 6; i++) {
      const answer = await this.get(url, timeoutMs, [["Sec-Fetch-Site", "none"], ["Sec-Fetch-Mode", "navigate"], ["Sec-Fetch-Dest", "document"]]);
      const location = header(answer, "location");
      if (answer.status >= 300 && answer.status < 400 && location) {
        const next = new URL(location, url);
        if (next.origin !== this.origin) throw new Error(`the page redirects to another origin, ${next.origin}`);
        url = next;
        continue;
      }
      this.document = url;
      return answer;
    }
    throw new Error("the page redirects more than five times");
  }
}

export interface PageConnection {
  // Sends a Views request and returns its reply's text.
  request(text: string, timeoutMs: number): Promise<string>;
  // The next push, or undefined when none came within timeoutMs, or null when the connection closed.
  nextPush(timeoutMs: number): Promise<string | null | undefined>;
  close(): void;
}

export type PageClientProfile = {
  // Opens the page's transport; the page was loaded.
  connect(page: LoadedPage, timeoutMs: number): Promise<PageConnection>;
};

const decoder = new TextDecoder();
const cString = (bytes: Uint8Array) => {
  const zero = bytes.indexOf(0);
  return decoder.decode(zero < 0 ? bytes : bytes.subarray(0, zero));
};

// A queue of a connection's replies and pushes, which a reader fills from the socket.
class Inbox {
  private pushes: string[] = [];
  private replies = new Map<string, string>();
  private waiters: (() => void)[] = [];
  closed = false;

  push(text: string) {
    this.pushes.push(text);
    this.wake();
  }

  reply(tag: string, text: string) {
    this.replies.set(tag, text);
    this.wake();
  }

  close() {
    this.closed = true;
    this.wake();
  }

  private wake() {
    const waiters = this.waiters;
    this.waiters = [];
    for (const waiter of waiters) waiter();
  }

  private wait(deadline: number): Promise<void> {
    return new Promise((resolve) => {
      const timer = setTimeout(resolve, Math.max(0, deadline - Date.now()));
      this.waiters.push(() => {
        clearTimeout(timer);
        resolve();
      });
    });
  }

  async takeReply(tag: string, timeoutMs: number): Promise<string> {
    const deadline = Date.now() + timeoutMs;
    for (;;) {
      const reply = this.replies.get(tag);
      if (reply !== undefined) {
        this.replies.delete(tag);
        return reply;
      }
      if (this.closed) throw new Error("the page connection closed before the reply");
      if (Date.now() >= deadline) throw new Error(`no reply within ${timeoutMs} ms`);
      await this.wait(deadline);
    }
  }

  async takePush(timeoutMs: number): Promise<string | null | undefined> {
    const deadline = Date.now() + timeoutMs;
    for (;;) {
      if (this.pushes.length) return this.pushes.shift();
      if (this.closed) return null;
      if (Date.now() >= deadline) return undefined;
      await this.wait(deadline);
    }
  }
}

// Reads every message of the socket into the inbox, with `read` deciding what each one is.
async function pump(socket: WebSocketClient, inbox: Inbox, read: (message: { kind: "text"; text: string } | { kind: "binary"; data: Uint8Array }) => void) {
  for (;;) {
    const message = await socket.next(3_600_000);
    if (message === null) return inbox.close();
    if (message === undefined) continue;
    read(message);
  }
}

// ----- webui-compat/52f9e75

const SIGNATURE = 0xdd;
const CHECK_TOKEN = 0xf5;
const CALL_FUNCTION = 0xf9;
const SEND_RAW = 0xf8;
const VIEWS_CAPABILITY = "__raxViews";
const VIEWS_PUSH = "__raxViewsPush";

function packet(token: number, id: number, command: number, payload: Uint8Array) {
  const bytes = new Uint8Array(8 + payload.length);
  const view = new DataView(bytes.buffer);
  bytes[0] = SIGNATURE;
  view.setUint32(1, token >>> 0, true);
  view.setUint16(5, id, true);
  bytes[7] = command;
  bytes.set(payload, 8);
  return bytes;
}

// A call of one capability with one argument: the name, the arguments' lengths, and each argument, each ending in 0.
function call(capability: string, argument: string) {
  const value = new TextEncoder().encode(argument);
  const parts = [new TextEncoder().encode(capability), new Uint8Array([0]), new TextEncoder().encode(String(value.length)), new Uint8Array([0]), value, new Uint8Array([0])];
  const out = new Uint8Array(parts.reduce((n, p) => n + p.length, 0));
  let at = 0;
  for (const part of parts) {
    out.set(part, at);
    at += part.length;
  }
  return out;
}

const webuiCompat: PageClientProfile = {
  async connect(page, timeoutMs) {
    // The surface serves webui.js at its own path: the page's directory, or a parent of it for a start page in a folder
    // of the surface (RunicArtifex.Desktop serves a window's surface below a path of the listener).
    let surface = page.surface;
    let bootstrap: HttpAnswer;
    for (;;) {
      bootstrap = await page.get(new URL("webui.js", surface), timeoutMs, [["Sec-Fetch-Site", "same-origin"], ["Sec-Fetch-Dest", "script"]]);
      if (bootstrap.status !== 404 || surface.pathname === "/") break;
      surface = new URL("../", surface);
    }
    if (bootstrap.status !== 200) throw new Error(`the bootstrap webui.js was answered ${bootstrap.status}`);
    const text = decoder.decode(bootstrap.body);
    const token = /const TOKEN=(\d+);/.exec(text)?.[1];
    const credential = page.credential ?? /const SESSION_CREDENTIAL="([^"]*)"/.exec(text)?.[1];
    if (token === undefined) throw new Error("the bootstrap names no TOKEN");
    const socketUrl = new URL("_webui_ws_connect", surface);
    const result = await upgrade({
      address: socketUrl.hostname,
      port: Number(socketUrl.port),
      target: socketUrl.pathname,
      host: socketUrl.host,
      headers: [["Origin", page.origin], ...page.cookieHeader(), ...(credential ? [["Sec-WebSocket-Protocol", `rax-desktop.${credential}`] as [string, string]] : [])],
      timeoutMs,
    });
    if (result.status !== 101 || !result.socket) throw new Error(`the page's WebSocket upgrade was answered ${result.status ?? "with nothing"}${result.problem ? `: ${result.problem}` : ""}`);
    const socket = result.socket;
    const check = Number(token);
    socket.sendBinary(packet(check, 0, CHECK_TOKEN, new Uint8Array([0])));
    const admitted = await socket.next(timeoutMs);
    if (!admitted || admitted.kind !== "binary") throw new Error("the token check was not answered");
    const inbox = new Inbox();
    let nextId = 0;
    void pump(socket, inbox, (message) => {
      if (message.kind !== "binary" || message.data.length < 8 || message.data[0] !== SIGNATURE) return;
      const command = message.data[7];
      const payload = message.data.subarray(8);
      if (command === CALL_FUNCTION) inbox.reply(String(new DataView(message.data.buffer, message.data.byteOffset).getUint16(5, true)), cString(payload));
      else if (command === SEND_RAW) {
        const name = new TextEncoder().encode(VIEWS_PUSH);
        if (payload.length > name.length && payload[name.length] === 0 && name.every((b, i) => payload[i] === b)) inbox.push(cString(payload.subarray(name.length + 1)));
      }
    });
    return {
      async request(text, wait) {
        nextId = (nextId % 0xffff) + 1;
        const id = nextId;
        socket.sendBinary(packet(check, id, CALL_FUNCTION, call(VIEWS_CAPABILITY, text)));
        return inbox.takeReply(String(id), wait);
      },
      nextPush: (wait) => inbox.takePush(wait),
      close: () => socket.destroy(),
    };
  },
};

// ----- native-bridge/1

// The routes before and after the 0.25 rename (native-bridge-wire.md, "Routes in the 0.25 rename").
const BRIDGE_PREFIXES = ["/_runic/", "/_rax/"]; // rax-rename: keep

// serve-only's bootstrap lists each serving window's secret under its page path; `/dir/` and `/dir/index.html` name one.
export function bootstrapSecret(script: string, pathname: string): string | undefined {
  const normal = (path: string) => (path.endsWith("/index.html") ? path.slice(0, -"index.html".length) : path);
  for (const match of script.matchAll(/"((?:[^"\\]|\\.)*)"\s*:\s*"([0-9a-f]{32})"/g)) {
    let path: string;
    try {
      path = JSON.parse(`"${match[1]}"`);
    } catch {
      continue;
    }
    if (normal(path) === normal(pathname)) return match[2];
  }
  return undefined;
}

const nativeBridge: PageClientProfile = {
  async connect(page, timeoutMs) {
    let prefix = BRIDGE_PREFIXES[0];
    let secret = page.credential ?? undefined;
    if (!secret) {
      for (const candidate of BRIDGE_PREFIXES) {
        const bootstrap = await page.get(new URL(`${candidate}bridge.js`, page.origin), timeoutMs, [["Sec-Fetch-Site", "same-origin"], ["Sec-Fetch-Dest", "script"]]);
        if (bootstrap.status === 404) continue;
        prefix = candidate;
        secret = bootstrapSecret(decoder.decode(bootstrap.body), page.document.pathname);
        break;
      }
      if (!secret) throw new Error(`no bootstrap names a secret for ${page.document.pathname}`);
    }
    let result;
    for (const candidate of page.credential ? BRIDGE_PREFIXES : [prefix]) {
      result = await upgrade({
        address: page.address.hostname,
        port: Number(page.address.port),
        target: `${candidate}bridge`,
        host: page.address.host,
        headers: [["Origin", page.origin], ...page.cookieHeader(), ["Sec-WebSocket-Protocol", `rax-bridge.1, rax-secret.${secret}`]],
        timeoutMs,
      });
      if (result.status !== 404) break;
    }
    if (result?.status !== 101 || !result.socket) throw new Error(`the bridge upgrade was answered ${result?.status ?? "with nothing"}${result?.problem ? `: ${result.problem}` : ""}`);
    const socket = result.socket;
    const inbox = new Inbox();
    let nextTag = 0;
    void pump(socket, inbox, (message) => {
      if (message.kind !== "text") return;
      const space = message.text.indexOf(" ");
      if (space < 0) return;
      const head = message.text.slice(0, space);
      const body = message.text.slice(space + 1);
      if (head === "p") inbox.push(body);
      else if (/^r[1-9][0-9]*$/.test(head)) inbox.reply(head.slice(1), body);
    });
    return {
      async request(text, wait) {
        const tag = String(++nextTag);
        socket.sendText(`${tag} ${text}`);
        return inbox.takeReply(tag, wait);
      },
      nextPush: (wait) => inbox.takePush(wait),
      close: () => socket.destroy(),
    };
  },
};

export const PAGE_CLIENTS: Record<string, PageClientProfile> = {
  "webui-compat/52f9e75": webuiCompat,
  "native-bridge/1": nativeBridge,
};

// A session id for a Views hello, as a page makes one.
export const sessionId = () => randomBytes(16).toString("hex");
