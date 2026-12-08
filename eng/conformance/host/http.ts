// An HTTP/1.1 client over a plain TCP connection, for the application role (specs/desktop/host-conformance/README.md,
// "Application scenarios"): a runner controls every header (no `Origin` unless the step names one), can send a body
// in parts or stall it, and sees whether the host closes the connection after its answer. One exchange per connection.
import { createConnection, type Socket } from "node:net";

export type HttpAnswer = { status: number; headers: [string, string][]; body: Uint8Array };

export type HttpRequest = {
  url: URL; // the address: its host and port are where the runner connects, its path and query the request target
  method: string;
  host?: string; // the Host header, by default the URL's host
  headers?: [string, string][];
  // The body's first bytes. With `contentLength` the head names that length, whatever the runner sends.
  body?: Uint8Array;
  contentLength?: number;
};

const concat = (a: Uint8Array, b: Uint8Array) => {
  const out = new Uint8Array(a.length + b.length);
  out.set(a);
  out.set(b, a.length);
  return out;
};

export const header = (answer: HttpAnswer, name: string) => answer.headers.find(([n]) => n === name.toLowerCase())?.[1];

export class HttpExchange {
  private buffer = new Uint8Array();
  private ended = false;
  private failure?: string;
  private waiters: (() => void)[] = [];
  private answerRead?: Promise<HttpAnswer | null>;

  private constructor(private readonly socket: Socket, private readonly head: boolean) {
    socket.on("data", (chunk: Buffer) => {
      this.buffer = concat(this.buffer, new Uint8Array(chunk));
      this.wake();
    });
    socket.on("end", () => this.end());
    socket.on("close", () => this.end());
    socket.on("error", (error) => {
      this.failure ??= error.message;
      this.end();
    });
  }

  // Connects and sends the head and the body's first bytes. Fails when the connection is refused.
  static open(request: HttpRequest, timeoutMs: number): Promise<HttpExchange> {
    return new Promise((resolve, reject) => {
      const socket = createConnection({ host: request.url.hostname.replace(/^\[|\]$/g, ""), port: Number(request.url.port || 80) });
      const timer = setTimeout(() => {
        socket.destroy();
        reject(new Error(`no connection to ${request.url.host} within ${timeoutMs} ms`));
      }, timeoutMs);
      socket.once("error", (error) => {
        clearTimeout(timer);
        reject(error);
      });
      socket.once("connect", () => {
        clearTimeout(timer);
        socket.removeAllListeners("error");
        const exchange = new HttpExchange(socket, request.method === "HEAD");
        const body = request.body ?? new Uint8Array();
        const length = request.contentLength ?? (request.body !== undefined || !["GET", "HEAD"].includes(request.method) ? body.length : undefined);
        const lines = [
          `${request.method} ${request.url.pathname}${request.url.search} HTTP/1.1`,
          `Host: ${request.host ?? request.url.host}`,
          ...(request.headers ?? []).map(([name, value]) => `${name}: ${value}`),
          ...(length !== undefined ? [`Content-Length: ${length}`] : []),
        ];
        socket.write(concat(new TextEncoder().encode(lines.join("\r\n") + "\r\n\r\n"), body));
        resolve(exchange);
      });
    });
  }

  // One request and its answer, or null when the connection ended without one.
  static async fetch(request: HttpRequest, timeoutMs: number): Promise<HttpAnswer | null> {
    const exchange = await HttpExchange.open(request, timeoutMs);
    try {
      return await exchange.answer(timeoutMs);
    } finally {
      exchange.destroy();
    }
  }

  // More of the body. Whether the host still took it is not known: a host that stopped reading may have closed.
  send(bytes: Uint8Array) {
    if (!this.ended && bytes.length) this.socket.write(bytes);
  }

  get closed() {
    return this.ended;
  }

  // The host's answer: its head, and its body by Content-Length, chunks, or up to the connection's end. Null when the
  // connection ended before a complete head, or no answer came within timeoutMs.
  answer(timeoutMs: number): Promise<HttpAnswer | null> {
    this.answerRead ??= this.readAnswer(Date.now() + timeoutMs);
    return this.answerRead;
  }

  // Whether the host ends the connection within timeoutMs, without the runner sending more.
  async closesWithin(timeoutMs: number): Promise<boolean> {
    const deadline = Date.now() + timeoutMs;
    while (!this.ended && Date.now() < deadline) await this.wait(deadline);
    return this.ended;
  }

  destroy() {
    this.socket.destroy();
  }

  private end() {
    this.ended = true;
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

  // Waits until the buffer holds `count` bytes from `start`, or the connection ended or the deadline passed.
  private async have(start: number, count: number, deadline: number): Promise<boolean> {
    while (this.buffer.length < start + count) {
      if (this.ended || Date.now() >= deadline) return false;
      await this.wait(deadline);
    }
    return true;
  }

  private indexOf(text: string, from: number): number {
    return Buffer.from(this.buffer.buffer, this.buffer.byteOffset, this.buffer.length).indexOf(text, from);
  }

  private async readAnswer(deadline: number): Promise<HttpAnswer | null> {
    let end: number;
    while ((end = this.indexOf("\r\n\r\n", 0)) < 0) {
      if (this.ended || Date.now() >= deadline) return null;
      await this.wait(deadline);
    }
    const lines = new TextDecoder().decode(this.buffer.subarray(0, end)).split("\r\n");
    const status = Number(lines[0].split(" ")[1]);
    const headers = lines.slice(1).map((line): [string, string] => {
      const colon = line.indexOf(":");
      return [line.slice(0, colon).trim().toLowerCase(), line.slice(colon + 1).trim()];
    });
    const start = end + 4;
    const answer = (body: Uint8Array): HttpAnswer => ({ status, headers, body });
    if (this.head || status === 204 || status === 304 || (status >= 100 && status < 200)) return answer(new Uint8Array());
    const length = headers.find(([name]) => name === "content-length")?.[1];
    if (length !== undefined) {
      const count = Number(length);
      if (!(await this.have(start, count, deadline))) return answer(this.buffer.subarray(start));
      return answer(this.buffer.subarray(start, start + count));
    }
    if (headers.some(([name, value]) => name === "transfer-encoding" && /chunked/i.test(value))) {
      let at = start;
      let body = new Uint8Array();
      for (;;) {
        let lineEnd: number;
        while ((lineEnd = this.indexOf("\r\n", at)) < 0) {
          if (this.ended || Date.now() >= deadline) return answer(body);
          await this.wait(deadline);
        }
        const size = parseInt(new TextDecoder().decode(this.buffer.subarray(at, lineEnd)), 16);
        at = lineEnd + 2;
        if (!size) return answer(body);
        if (!(await this.have(at, size + 2, deadline))) return answer(concat(body, this.buffer.subarray(at)));
        body = concat(body, this.buffer.subarray(at, at + size));
        at += size + 2;
      }
    }
    while (!this.ended && Date.now() < deadline) await this.wait(deadline);
    return answer(this.buffer.subarray(start));
  }
}
