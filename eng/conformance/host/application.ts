// The application role of the Runic Artifex host conformance corpus (specs/desktop/host-conformance/README.md, "Application
// scenarios"): a desktop host that runs an application of its own, neither hosted nor hosting. The driver plays the
// development tool (the process's environment, standard input and output), the window's page (HTTP requests and the
// page transport, as a browser's page) and the development server. The adapter only starts the test application's
// process with the environment the driver names, relays its standard input and output, reports its log and the address
// of a window it shows without a screen, and does the user's and the application's actions
// (eng/conformance/PROTOCOL.md, "Host protocol").
import { randomBytes, randomUUID } from "node:crypto";
import { AdapterError, type Adapter, type Outcome } from "../core";
import { DevServer, type DevServerRequest } from "./dev-server";
import { StepFailure, isType, deepEqual } from "./guest";
import { HttpExchange, header, type HttpAnswer } from "./http";
import { LoadedPage, PAGE_CLIENTS, type PageConnection } from "./page-client";

const check = (condition: unknown, message: string) => {
  if (!condition) throw new StepFailure(message);
};
const redact = (text: string) => text.replace(/[A-Za-z0-9_-]{32,}/g, "…");
const show = (value: unknown) => redact(JSON.stringify(value) ?? "undefined");

// The development host profile's lines (development-host-profile.md, "Lines on standard output"), in either spelling of
// the 0.25 rename.
const LINE = /^(?:RUNIC|RAX)_APPLICATION_(URL|WINDOW|OPENED|DEBUG_ENDPOINT|DEBUG_ENDPOINT_CLOSED)=(.*)$/; // rax-rename: keep

// The Runic Artifex variables of the profile, without their prefix. A scenario names a variable by its 0.25 name (RAX_); the
// driver sets it in both spellings, since a host for 0.24 reads the RAX_ name and a host for 0.25 only the RAX_ name
// (development-host-profile.md, "Names"), and removes every one the scenario does not set, so the adapter's own
// environment does not decide a case.
export const PROFILE_VARIABLES = [
  "APPLICATION_DEVELOPMENT_ASSETS",
  "APPLICATION_VITE_DEV_SERVER",
  "APPLICATION_FRONTEND_DEV_SERVER",
  "DESKTOP_DEVTOOLS_EXTENSIONS",
  "WEBUI_REMOTE_DEBUGGING_PORT",
  "APPLICATION_SERVE_ONLY",
  "APPLICATION_SERVE_ORIGIN",
  "APPLICATION_CLOSE_AFTER_OPEN",
];
// The Development test (development-host-profile.md, "The Development environment"): RAX_ENVIRONMENT, which the tool
// sets with DOTNET_ENVIRONMENT, and the .NET fallbacks.
const ENVIRONMENT_VARIABLES = ["RAX_ENVIRONMENT", "DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT"];
// The inspector variables of each web engine (development-host-profile.md, "Inspector variables").
export const INSPECTOR_VARIABLES: Record<string, string[]> = {
  webkitgtk: ["WEBKIT_INSPECTOR_SERVER", "WEBKIT_INSPECTOR_HTTP_SERVER"],
  webview2: ["WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"],
};
const OTHER_VARIABLES = [...new Set(Object.values(INSPECTOR_VARIABLES).flat())];

// The environment the adapter starts the application with: every variable of the profile, set or removed (null).
export function applicationEnvironment(scenarioEnvironment: Record<string, any>, resolve: (value: any) => string): Record<string, string | null> {
  const environment: Record<string, string | null> = {};
  for (const name of PROFILE_VARIABLES) environment[`RUNIC_${name}`] = environment[`RAX_${name}`] = null; // rax-rename: keep
  for (const name of [...ENVIRONMENT_VARIABLES, ...OTHER_VARIABLES]) environment[name] = null;
  for (const [name, raw] of Object.entries(scenarioEnvironment)) {
    const value = raw === null ? null : typeof raw === "string" ? raw : resolve(raw);
    const suffix = /^RAX_(.+)$/.exec(name)?.[1];
    if (name === "RAX_ENVIRONMENT") environment.RAX_ENVIRONMENT = environment.DOTNET_ENVIRONMENT = value;
    else if (suffix && PROFILE_VARIABLES.includes(suffix)) environment[`RUNIC_${suffix}`] = environment[name] = value; // rax-rename: keep
    else environment[name] = value;
  }
  return environment;
}

export type ApplicationContext = { receiveMs: number; pageTransport?: string; engine?: string | null };

type Held = { exchange: HttpExchange; page?: LoadedPage };

export class ApplicationRun {
  private pages = new Map<string, LoadedPage>();
  private connections = new Map<string, { page: LoadedPage; transport: PageConnection; hello: any }>();
  private held = new Map<string, Held>();
  private devServer?: DevServer;
  private pageAddress?: URL;
  private credential: string | null = null;
  private urlLine?: string;
  private environment: Record<string, string | null> = {};

  constructor(private readonly adapter: Adapter, private readonly scenario: any, private readonly context: ApplicationContext) {}

  private get process(): any {
    return this.scenario.arrange?.process ?? {};
  }

  private get limits(): Record<string, number> {
    return this.scenario.arrange?.limits ?? {};
  }

  private get waitMs() {
    return this.context.receiveMs * 2;
  }

  async run(): Promise<Outcome> {
    const steps: any[] = this.scenario.steps;
    let index = 0;
    try {
      if (this.process.devServer) {
        this.devServer = new DevServer(this.process.devServer);
        await this.devServer.start();
      }
      for (; index < steps.length; index++) await this.step(steps[index]);
      return { outcome: "pass" };
    } catch (e) {
      if (e instanceof AdapterError && e.code === "unsupported") return { outcome: "unsupported", detail: `step ${index + 1}: ${e.message}`, step: index + 1 };
      if (e instanceof AdapterError) throw e;
      const message = e instanceof Error ? e.message : String(e);
      let output = "";
      try {
        const { lines, errors } = await this.adapter.call("host.app.output", {});
        if (lines?.length) output += `\n  standard output (last lines):\n${lines.slice(-8).map((line: string) => "    " + redact(line)).join("\n")}`;
        if (errors?.length) output += `\n  standard error (last lines):\n${errors.slice(-8).map((line: string) => "    " + redact(line)).join("\n")}`;
        const records: any[] = (await this.adapter.call("host.app.log", {})).records ?? [];
        const warnings = records.filter((record) => ["warning", "error", "critical"].includes(record.level));
        if (warnings.length) output += `\n  log (last warnings and errors):\n${warnings.slice(-6).map((r) => `    ${r.level} ${r.category}[${r.id}]: ${redact(String(r.text)).split("\n")[0]}${r.exception ? `\n      ${redact(String(r.exception)).split("\n").slice(0, 4).join("\n      ")}` : ""}`).join("\n")}`;
      } catch {}
      return { outcome: "fail", step: index + 1, detail: `step ${index + 1} ${show(steps[index])}\n  ${message}${output}` };
    } finally {
      for (const { transport } of this.connections.values()) transport.close();
      for (const { exchange } of this.held.values()) exchange.destroy();
      try {
        await this.adapter.call("host.app.stop", {}, 60_000);
      } catch {}
      await this.devServer?.stop();
    }
  }

  private async step(step: any) {
    if ("start" in step) return this.start();
    if ("line" in step) return this.line(step.line);
    if ("input" in step) return this.adapter.call("host.app.input", { line: step.input });
    if ("closeInput" in step) return this.adapter.call("host.app.closeInput", {});
    if ("advance" in step) {
      const ms = this.limits[step.advance];
      check(typeof ms === "number", `arrange.limits has no ${step.advance}`);
      return Bun.sleep(ms + 500);
    }
    if ("load" in step) return step.served === false ? this.notServed(step.load) : this.load(step.load, step.status ?? 200);
    if ("connect" in step) return this.connect(step.connect, step);
    if ("send" in step) return this.send(step.connection, step.send, step.reply);
    if ("receive" in step) return this.receive(step.connection, step.receive);
    if ("request" in step) return this.request(step.request);
    if ("answer" in step) return this.answer(step.answer);
    if ("user" in step || "application" in step) return this.adapter.call("host.app.act", { action: step.user ?? step.application }, this.waitMs + 30_000);
    if ("expect" in step) return this.expect(step.expect);
    throw new StepFailure("unknown step");
  }

  // ----- The process

  private async start() {
    this.environment = applicationEnvironment(this.process.environment ?? {}, (value) => this.resolve(value));
    await this.adapter.call("host.app.start", { presentation: this.process.presentation ?? "headless", startPage: this.process.startPage ?? "index.html", environment: this.environment }, 60_000);
  }

  private async line(expected: any) {
    const deadline = Date.now() + this.waitMs;
    for (;;) {
      const left = deadline - Date.now();
      check(left > 0, `the application wrote no ${expected.application} line within ${this.waitMs} ms`);
      const { line } = await this.adapter.call("host.app.line", { waitMs: left }, left + 30_000);
      check(line !== null, `the application's output ended without a ${expected.application} line`);
      const match = LINE.exec(line);
      if (!match) continue;
      check(match[1] === expected.application, `expected a ${expected.application} line, got ${redact(line)}`);
      const fields = match[2].split(" ");
      switch (match[1]) {
        case "URL": {
          let url: URL | undefined;
          try {
            url = new URL(fields[0]);
          } catch {}
          check(url && url.protocol === "http:", `the URL line names no http address: ${redact(line)}`);
          this.urlLine = fields[0];
          this.pageAddress = url;
          break;
        }
        case "WINDOW":
          check(this.urlLine !== undefined, "a WINDOW line before any URL line");
          check(fields[0] === this.urlLine, `the WINDOW line names ${redact(fields[0])}, not the URL line's ${redact(this.urlLine!)}`);
          check(fields.length >= 2 && fields[1].length > 0, `the WINDOW line names no type: ${redact(line)}`);
          break;
        default:
          check(fields[0]?.length > 0, `the ${match[1]} line has no field: ${redact(line)}`);
      }
      return;
    }
  }

  // ----- The page

  // The page's address: the latest URL line's, or the adapter's for a window it shows without a screen.
  private async address(): Promise<URL> {
    if (this.pageAddress) return this.pageAddress;
    const { url, credential } = await this.adapter.call("host.app.page", { waitMs: this.waitMs }, this.waitMs + 30_000);
    check(typeof url === "string", `the application's window reported no page address within ${this.waitMs} ms`);
    this.pageAddress = new URL(url);
    this.credential = credential ?? null;
    return this.pageAddress;
  }

  private page(name: string): LoadedPage {
    const page = this.pages.get(name);
    check(page, `no page ${name}`);
    return page!;
  }

  private async load(name: string, status: number) {
    const page = new LoadedPage(await this.address(), this.credential);
    const answer = await page.load(this.waitMs);
    check(answer.status === status, `the page was answered ${answer.status}, not ${status}`);
    this.pages.set(name, page);
  }

  // Serving ended: a load of the page's address is refused or ends without an answer, or answers an error status,
  // within the runner's wait (the host ends serving on its own time).
  private async notServed(name: string) {
    const address = await this.address();
    const deadline = Date.now() + this.waitMs;
    let last = "";
    for (;;) {
      const page = new LoadedPage(address, this.credential);
      try {
        const answer = await page.load(this.waitMs);
        if (answer.status >= 400) break;
        last = `answered ${answer.status}`;
      } catch (e) {
        break;
      }
      check(Date.now() < deadline, `the page is still served ${this.waitMs} ms later: ${last}`);
      await Bun.sleep(100);
    }
    this.pages.delete(name);
  }

  private async connect(name: string, step: any) {
    const profile = PAGE_CLIENTS[this.context.pageTransport ?? ""];
    if (!profile) throw new AdapterError("unsupported", `the page transport ${this.context.pageTransport ?? "(none)"} is not one the driver knows`);
    const page = this.page(step.page);
    let transport: PageConnection;
    try {
      transport = await profile.connect(page, this.waitMs);
    } catch (e) {
      throw new StepFailure(`the page could not connect: ${e instanceof Error ? e.message : String(e)}`);
    }
    const features: string[] = step.features ?? [];
    const hello = JSON.parse(
      await transport.request(JSON.stringify({ kind: "hello", protocol: 5, session: randomUUID(), client: { name: "rax-conformance", version: "1.0.0" }, features }), this.waitMs),
    );
    this.connections.set(name, { page, transport, hello });
    check(hello.ok === true, `the hello was answered ${show(hello)}`);
    const missing = features.filter((feature) => !(hello.features ?? []).includes(feature));
    if (missing.length) throw new AdapterError("unsupported", `the window's producer lists no ${missing.join(", ")}`);
  }

  private connection(name: string) {
    const found = this.connections.get(name);
    check(found, `no connection ${name}`);
    return found!;
  }

  private async send(name: string, message: any, reply: any) {
    const text = await this.connection(name).transport.request(JSON.stringify(message), this.waitMs);
    let actual: any;
    try {
      actual = JSON.parse(text);
    } catch {
      throw new StepFailure(`the reply is not JSON: ${redact(text)}`);
    }
    if (reply !== undefined) this.match(reply, actual, "reply");
  }

  // The next push of the expected one's kind; pushes of other kinds come between.
  private async receive(name: string, expected: any) {
    const { transport } = this.connection(name);
    const deadline = Date.now() + this.waitMs;
    for (;;) {
      const text = await transport.nextPush(Math.max(0, deadline - Date.now()));
      check(text !== undefined, `${name} received no ${expected.kind} push within ${this.waitMs} ms`);
      check(text !== null, `${name} closed before a ${expected.kind} push`);
      const push = JSON.parse(text!);
      if (push.kind !== expected.kind) continue;
      return this.match(expected, push, "push");
    }
  }

  // ----- HTTP

  private target(request: any): URL {
    const target = request.target;
    if (target === "upload") {
      check(request.connection, "an upload names its connection");
      const grant = this.connection(request.connection).hello.blobs;
      if (!grant) throw new AdapterError("unsupported", "the window's host takes no uploads: its hello reply has no blobs grant");
      return new URL(grant.upload);
    }
    const page = this.page(request.page);
    if ("page" in target) return new URL(target.page, page.document);
    return new URL(target.origin, page.origin);
  }

  private async request(request: any) {
    const url = this.target(request);
    const page = request.page ? this.page(request.page) : request.connection ? this.connection(request.connection).page : undefined;
    const headers: [string, string][] = [...(request.cookies === false ? [] : (page?.cookieHeader() ?? []))];
    for (const [name, value] of Object.entries<any>(request.headers ?? {})) headers.push([name, this.resolve(value, request)]);
    const encode = (text: string) => new TextEncoder().encode(text);
    let contentLength: number | undefined;
    if (request.contentLength === "above-maximum") {
      const grant = this.connection(request.connection).hello.blobs;
      contentLength = Number(grant.maximumBytes) + 1;
    } else if (typeof request.contentLength === "number") contentLength = request.contentLength;
    const body = request.body !== undefined ? encode(request.body) : request.send !== undefined ? encode(request.send) : undefined;
    let exchange: HttpExchange;
    try {
      exchange = await HttpExchange.open(
        { url, method: request.method ?? "GET", host: request.host?.replaceAll("{port}", url.port), headers, body, contentLength },
        this.waitMs,
      );
    } catch (e) {
      throw new StepFailure(`the request could not connect: ${e instanceof Error ? e.message : String(e)}`);
    }
    if (request.hold) {
      this.held.set(request.hold, { exchange, page });
      return;
    }
    try {
      await this.checkAnswer(exchange, request.answer ?? {}, page);
    } finally {
      exchange.destroy();
    }
  }

  private async answer(step: any) {
    const held = this.held.get(step.request);
    check(held, `no held request ${step.request}`);
    this.held.delete(step.request);
    try {
      if (step.send !== undefined) held!.exchange.send(new TextEncoder().encode(step.send));
      await this.checkAnswer(held!.exchange, step, held!.page);
    } finally {
      held!.exchange.destroy();
    }
  }

  private async checkAnswer(exchange: HttpExchange, expected: any, page?: LoadedPage) {
    const answer = await exchange.answer(this.waitMs);
    check(answer, `the request was not answered within ${this.waitMs} ms${exchange.closed ? ": the host closed the connection" : ""}`);
    page?.keep(answer!);
    const text = new TextDecoder().decode(answer!.body);
    if (expected.status !== undefined && !deepEqual(expected.status, answer!.status) && !(expected.status?.$any && isType(answer!.status, expected.status.$any)))
      throw new StepFailure(`the answer's status is ${answer!.status}, not ${show(expected.status)}; its body: ${show(text.slice(0, 300))}`);
    for (const [name, value] of Object.entries<any>(expected.headers ?? {})) this.matchHeader(answer!, name, value);
    if (expected.json !== undefined) {
      let json: any;
      try {
        json = JSON.parse(text);
      } catch {
        throw new StepFailure(`the answer's body is not JSON: ${redact(text.slice(0, 200))}`);
      }
      this.match(expected.json, json, "body");
    }
    if (expected.body !== undefined) check(text === expected.body, `the answer's body is ${show(text.slice(0, 200))}, not ${show(expected.body)}`);
    if (expected.excludes !== undefined) check(!text.includes(expected.excludes), `the answer's body contains ${show(expected.excludes)}`);
    // The host stops reading the body and ends the connection right after its answer: within a fifth of the receive
    // timeout, while a peer that keeps sending sends more of the body the head declared.
    if (expected.closed) {
      const within = this.context.receiveMs / 5;
      const sending = setInterval(() => exchange.send(new Uint8Array(16_384)), 50);
      try {
        check(await exchange.closesWithin(within), `the host kept the connection open ${within} ms after its answer`);
      } finally {
        clearInterval(sending);
      }
    }
  }

  private matchHeader(answer: HttpAnswer, name: string, expected: any) {
    const values = answer.headers.filter(([n]) => n === name.toLowerCase()).map(([, v]) => v);
    const actual = values.length ? values.join(", ") : undefined;
    if (expected === null) return check(actual === undefined, `the answer has ${name}: ${show(actual)}`);
    check(actual !== undefined, `the answer has no ${name}`);
    if (typeof expected === "string") return check(actual === expected, `${name} is ${show(actual)}, not ${show(expected)}`);
    if ("$any" in expected) return;
    if ("$prefix" in expected) return check(actual!.toLowerCase().startsWith(expected.$prefix.toLowerCase()), `${name} is ${show(actual)}, which does not start with ${show(expected.$prefix)}`);
    if ("$contains" in expected) return check(actual!.includes(expected.$contains), `${name} is ${show(actual)}, which does not contain ${show(expected.$contains)}`);
    const resolved = this.resolve(expected);
    check(actual === resolved, `${name} is ${show(actual)}, not ${show(resolved)}`);
  }

  // ----- Expectations

  private async expect(expected: any) {
    if ("exited" in expected) {
      const result = await this.adapter.call("host.app.exit", { waitMs: this.waitMs }, this.waitMs + 30_000);
      check(result.state === "exited", `the application still runs ${this.waitMs} ms later`);
      if (expected.exited !== true) check(result.code === expected.exited, `the application exited with ${result.code}, not ${expected.exited}`);
      return;
    }
    if ("running" in expected) {
      const result = await this.adapter.call("host.app.exit", { waitMs: 0 }, 30_000);
      check(result.state === "running", `the application exited with ${result.code}`);
      return;
    }
    if ("log" in expected) return this.expectLog(expected.log);
    if ("devServer" in expected) return this.expectDevServer(expected.devServer);
    if ("inspectorVariables" in expected) return this.expectInspector(expected.inspectorVariables);
    throw new StepFailure("unknown expectation");
  }

  // A record at the level whose text contains each of `contains`, and no record of the run with any of `excludes`, or with
  // a line that starts, after its indentation, with one of `notAtLineStart`.
  private async expectLog(expected: any) {
    const deadline = Date.now() + this.waitMs;
    let records: any[] = [];
    for (;;) {
      records = (await this.adapter.call("host.app.log", {})).records ?? [];
      const found = records.find((record) => record.level === expected.level && (expected.contains ?? []).every((text: string) => String(record.text).includes(text)));
      if (found) {
        for (const record of records) {
          const text = String(record.text);
          for (const excluded of expected.excludes ?? []) check(!text.includes(excluded), `a log record contains ${show(excluded)}: ${show(text)}`);
          for (const line of text.split(/\r?\n/))
            for (const start of expected.notAtLineStart ?? []) check(!line.trimStart().startsWith(start), `a log record has a line that starts with ${show(start)}: ${show(line)}`);
        }
        return;
      }
      if (Date.now() >= deadline) break;
      await Bun.sleep(100);
    }
    throw new StepFailure(`no ${expected.level} record contains ${show(expected.contains)}; the log has ${records.length} records: ${show(records.slice(-5).map((r) => `${r.level} ${r.text}`))}`);
  }

  private async expectDevServer(expected: any[]) {
    check(this.devServer, "the scenario arranges no development server");
    // Each request the host should have forwarded arrives within the wait; then a short quiet time shows no more came.
    let requests: DevServerRequest[] = await this.devServer!.take(expected.length, this.waitMs);
    if (requests.length === expected.length) requests = [...requests, ...(await this.devServer!.take(1, 300))];
    check(requests.length === expected.length, `the development server received ${requests.length} requests, not ${expected.length}: ${show(requests.map((r) => `${r.method} ${r.target}`))}`);
    expected.forEach((want, i) => {
      const got = requests[i];
      check(got.method === want.method && got.target === want.target, `request ${i + 1} to the development server is ${got.method} ${got.target}, not ${want.method} ${want.target}`);
      for (const [name, value] of Object.entries<any>(want.headers ?? {})) {
        if (name.endsWith("*")) {
          const prefix = name.slice(0, -1);
          const present = Object.keys(got.headers).filter((h) => h.startsWith(prefix));
          check(value === null && present.length === 0, `request ${i + 1} to the development server carries ${present.join(", ")}`);
        } else if (value === null) check(got.headers[name] === undefined, `request ${i + 1} to the development server carries ${name}`);
        else check(got.headers[name] === value, `request ${i + 1} to the development server has ${name}: ${show(got.headers[name])}, not ${show(value)}`);
      }
    });
  }

  private async expectInspector(state: "removed" | "kept") {
    const names = INSPECTOR_VARIABLES[this.context.engine ?? ""] ?? [];
    if (!names.length) return;
    const { values } = await this.adapter.call("host.app.environment", { names, waitMs: this.waitMs }, this.waitMs + 30_000);
    for (const name of names) {
      const want = state === "removed" ? null : this.environment[name];
      check((values?.[name] ?? null) === want, `the application's ${name} is ${show(values?.[name] ?? null)}, not ${show(want)}`);
    }
  }

  // ----- Values

  // A header or environment value: text, or the page's origin, another origin, the connection's upload token, another
  // token, or the development server's address with a path.
  // `context` names the step's page and connection, which a value names by default.
  private resolve(value: any, context: { page?: string; connection?: string } = {}): string {
    if (typeof value === "string") return value;
    check(value && typeof value === "object", `${show(value)} is not a value`);
    if ("$devServer" in value) {
      check(this.devServer, "the scenario arranges no development server");
      return this.devServer!.origin + value.$devServer;
    }
    if ("$page" in value) {
      const page = value.page ?? context.page ? this.page(value.page ?? context.page) : context.connection ? this.connection(context.connection).page : this.page([...this.pages.keys()][0]);
      if (value.$page === "origin") return page.origin;
      const url = new URL(page.origin);
      url.port = String((Number(url.port) % 65_535) + 1);
      return url.origin;
    }
    if ("$upload" in value) {
      if (value.$upload === "other-token") return randomBytes(32).toString("base64url");
      const grant = this.connection(value.connection ?? context.connection).hello.blobs;
      if (!grant) throw new AdapterError("unsupported", "the window's host takes no uploads: its hello reply has no blobs grant");
      return String(grant.token);
    }
    throw new StepFailure(`unknown value ${show(value)}`);
  }

  // A value the host sent against the expected one, by JSON value, with `$any`.
  private match(expected: any, actual: any, path: string) {
    if (Array.isArray(expected)) {
      check(Array.isArray(actual) && actual.length === expected.length, `${path}: ${show(actual)} is not ${show(expected)}`);
      expected.forEach((item, i) => this.match(item, actual[i], `${path}/${i}`));
      return;
    }
    if (!expected || typeof expected !== "object") return check(deepEqual(expected, actual), `${path}: ${show(actual ?? null)} is not ${show(expected)}`);
    if ("$any" in expected) {
      const types = [expected.$any].flat();
      return check(types.some((type: string) => isType(actual, type)), `${path}: ${show(actual)} is not ${types.join(" or ")}`);
    }
    check(actual && typeof actual === "object" && !Array.isArray(actual), `${path}: ${show(actual)} is not an object`);
    const extra = Object.keys(actual).filter((key) => !(key in expected));
    check(!extra.length, `${path}: unexpected ${extra.join(", ")} in ${show(actual)}`);
    for (const [key, value] of Object.entries(expected)) {
      check(key in actual, `${path}: no ${key} in ${show(actual)}`);
      this.match(value, actual[key], `${path}/${key}`);
    }
  }
}
