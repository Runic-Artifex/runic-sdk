// The development server the runner plays for the application role's forwarding scenarios
// (specs/desktop/host-conformance/README.md, "Application scenarios"; development-host-profile.md, "Development
// server"): an HTTP server on 127.0.0.1 that answers the paths a scenario arranges, 404 for others, and records every
// request it receives for an `expect` with `devServer`.
import { createServer, type IncomingMessage, type Server } from "node:http";

export type DevServerAnswer = { status: number; type?: string; body?: string; headers?: Record<string, string> };
export type DevServerRequest = { method: string; target: string; headers: Record<string, string> };

export class DevServer {
  private server?: Server;
  private requests: DevServerRequest[] = [];
  private waiters: (() => void)[] = [];
  origin = "";

  constructor(private readonly answers: Record<string, DevServerAnswer>) {}

  async start() {
    this.server = createServer((request: IncomingMessage, response) => {
      const headers: Record<string, string> = {};
      for (const [name, value] of Object.entries(request.headers)) headers[name] = Array.isArray(value) ? value.join(", ") : String(value);
      this.requests.push({ method: request.method ?? "", target: request.url ?? "", headers });
      const waiters = this.waiters;
      this.waiters = [];
      for (const waiter of waiters) waiter();
      request.resume();
      const answer = this.answers[(request.url ?? "").split("?")[0]] ?? { status: 404, type: "text/plain", body: "not found by the development server" };
      response.statusCode = answer.status;
      if (answer.type) response.setHeader("Content-Type", answer.type);
      for (const [name, value] of Object.entries(answer.headers ?? {})) response.setHeader(name, value);
      response.end(request.method === "HEAD" ? undefined : (answer.body ?? ""));
    });
    await new Promise<void>((resolve) => this.server!.listen(0, "127.0.0.1", resolve));
    const address = this.server.address();
    if (!address || typeof address === "string") throw new Error("the development server has no port");
    this.origin = `http://127.0.0.1:${address.port}`;
  }

  // The requests since the last call, waiting up to timeoutMs until there are at least `count`.
  async take(count: number, timeoutMs: number): Promise<DevServerRequest[]> {
    const deadline = Date.now() + timeoutMs;
    while (this.requests.length < count && Date.now() < deadline)
      await new Promise<void>((resolve) => {
        const timer = setTimeout(resolve, Math.max(0, deadline - Date.now()));
        this.waiters.push(() => {
          clearTimeout(timer);
          resolve();
        });
      });
    const taken = this.requests;
    this.requests = [];
    return taken;
  }

  async stop() {
    const server = this.server;
    this.server = undefined;
    if (!server) return;
    server.closeAllConnections();
    await new Promise<void>((resolve) => server.close(() => resolve()));
  }
}
