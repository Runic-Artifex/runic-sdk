import { emitBridgeDiagnostic, emitErrorDiagnostic, suppressErrorDiagnostic } from "./diagnostics.js";
import { BridgeError } from "./errors.js";
import { abortable, throwIfAborted } from "./lifetime.js";
import { bridgeProtocol } from "./version.js";
import { bridgeOf, currentSlots, isDisposedSlots, type Slots } from "./scope.js";

/**
 * The host bridge a host script installs as `globalThis.__raxBridge` (Views protocol 5, specs/application,
 * "Host bridge"), or that `createRaxInstance` is given. Messages cross it as JSON text; the Views runtime parses each
 * one once.
 */
export interface RaxBridgeClient {
  /** Whether the host connection is open and authenticated. */
  isConnected(): boolean;
  /**
   * Sends one request as JSON text and resolves with the reply as JSON text. Rejects when the transport fails
   * before a reply arrives.
   */
  request(message: string): Promise<string>;
  /**
   * Calls `listener` with the JSON text of each push, in order, until the returned function is called. Pushes
   * received while no listener exists are dropped. The page's Views runtime is the only listener.
   */
  onMessage(listener: (message: string) => void): () => void;
  /**
   * Calls `listener(connected)` at once and after each change, until the returned function is called. A host reports
   * `false` before the `true` of a new connection, so each `true` after `false` is a new connection, which needs its
   * own `hello`. It has none of the side effects that `isConnected()` may have.
   */
  onConnectionChange(listener: (connected: boolean) => void): () => void;
}

export interface WaitForBridgeOptions {
  /** Milliseconds to wait for the host Bridge to connect. Defaults to 5000. */
  readonly timeout?: number;
  /**
   * Stops waiting when it aborts: the wait rejects with `signal.reason`, an
   * `AbortError` DOMException unless `abort(reason)` gave another one. An
   * already aborted signal rejects at once. The wait removes its abort listener
   * when it settles.
   */
  readonly signal?: AbortSignal | undefined;
}

const defaultTimeout = 5_000;
const unavailableReported = Symbol.for("rax.views.unavailableReported");

// The message of an `unavailable` BridgeError, with the usual remediation.
const missingBridgeMessage =
  "No Runic Artifex Bridge is installed: window.__raxBridge is undefined. Open this page through its .NET host " +
  "(`dotnet rax dev` or the running application) instead of a plain Vite server, or install a mock with " +
  "installMockBridge() from @runic-artifex/views/mock before the first connect call.";

/**
 * Waits for the current instance's host Bridge (the installed `__raxBridge` on the page) to report a connection to .NET.
 * Rejects with an `unavailable` BridgeError when no host installed
 * `window.__raxBridge`, with a `timeout` BridgeError when it did not connect in time,
 * with a `failed` BridgeError (and a `protocol` diagnostic) when the host implements Views protocol 3 or
 * earlier, and with the abort reason when `options.signal` aborts first.
 */
export function waitForBridge(options: WaitForBridgeOptions = {}): Promise<RaxBridgeClient> {
  return waitForBridgeIn(currentSlots(), options);
}

/** @internal `waitForBridge` in the instance with `slots`. */
export async function waitForBridgeIn(slots: Slots, options: WaitForBridgeOptions = {}): Promise<RaxBridgeClient> {
  const timeout = options.timeout ?? defaultTimeout;
  if (!Number.isFinite(timeout) || timeout < 0) throw new RangeError("The Bridge timeout must be a non-negative number of milliseconds.");
  const { signal } = options;
  throwIfAborted(signal);
  if (isDisposedSlots(slots)) throw new BridgeError("unavailable", "This Runic Artifex instance was disposed.");
  const deadline = Date.now() + timeout;
  while (!bridgeOf(slots)?.isConnected()) {
    if (Date.now() >= deadline) {
      const error = bridgeOf(slots) === undefined
        ? new BridgeError("unavailable", missingBridgeMessage)
        : new BridgeError("timeout", `The Runic Artifex Bridge is installed but did not connect to .NET within ${timeout} ms. ` +
          "Check that the .NET host is running and that its output shows no startup error.");
      // Every connect call fails the same way on a page without a Bridge;
      // DevTools gets the missing Bridge once per page.
      if (error.kind !== "unavailable" || slots[unavailableReported] !== true) emitErrorDiagnostic(slots, error);
      if (error.kind === "unavailable") slots[unavailableReported] = true;
      throw error;
    }
    const wait = nextCheck(bridgeOf(slots));
    try { await abortable(wait.promise, signal); }
    finally { wait.cancel(); }
    if (isDisposedSlots(slots)) throw new BridgeError("unavailable", "This Runic Artifex instance was disposed.");
  }
  const bridge = bridgeOf(slots)!;
  assertMessageBridge(slots, bridge);
  return bridge;
}

// How often `waitForBridge` looks for a Bridge, and checks an installed one that reports no connection change.
const checkInterval = 50;

/**
 * Resolves when an installed Bridge reports a connection, so a page connects as soon as its host does, or after
 * `checkInterval` to look again, as for a Bridge that is not installed yet.
 */
function nextCheck(bridge: RaxBridgeClient | undefined): { readonly promise: Promise<void>; cancel(): void } {
  let timer: ReturnType<typeof setTimeout> | undefined;
  let stop: (() => void) | undefined;
  const promise = new Promise<void>(resolve => {
    timer = setTimeout(resolve, checkInterval);
    if (typeof bridge?.onConnectionChange !== "function") return;
    // The first report is the state `isConnected()` just returned; a later `true` is the connection.
    let initial = true;
    try { stop = bridge.onConnectionChange(connected => { if (connected && !initial) resolve(); }); }
    catch { stop = undefined; }
    initial = false;
  });
  return { promise, cancel() { clearTimeout(timer); stop?.(); } };
}

// Bridges whose protocol mismatch was reported: once per page and Bridge.
const protocolReported = new WeakSet<object>();

/**
 * Reports a host of another protocol: one `protocol` diagnostic per Bridge, and every error that reports it
 * is marked as reported, so it is the only report.
 */
export function reportProtocolMismatch(slots: Slots, error: BridgeError, bridge: object): void {
  if (protocolReported.has(bridge)) { suppressErrorDiagnostic(error); return; }
  protocolReported.add(bridge);
  emitBridgeDiagnostic(slots, { kind: "error", code: "protocol", message: error.message, error, ...(error.route === undefined ? {} : { route: error.route }) });
}

/** The error of a host that speaks another protocol. `host` describes it, such as "uses Views protocol 6". */
export function protocolMismatchError(host: string): BridgeError {
  return new BridgeError("failed", `The .NET host ${host}, but this client implements protocol ${bridgeProtocol}, so the View ` +
    "cannot connect. Use RunicArtifex.Application.Views and @runic-artifex/views of one release, rebuild so the generated clients " +
    "are regenerated, and reload the page.", { reason: "protocol-mismatch" });
}

// A host script of protocol 3 or earlier installs `call(name, …args)` instead of `request(message)`.
function assertMessageBridge(slots: Slots, bridge: RaxBridgeClient): void {
  if (typeof (bridge as Partial<RaxBridgeClient>).request === "function") return;
  const error = protocolMismatchError("implements Views protocol 3 or earlier (its host bridge has no `request`)");
  reportProtocolMismatch(slots, error, bridge);
  throw error;
}

// A View the page or .NET released, as `released` while the Bridge is connected
// and as `disconnected` when it is not.
export function notConnectedError(bridge: RaxBridgeClient, message: string, route?: string): BridgeError {
  return bridge.isConnected()
    ? new BridgeError("released", message, route === undefined ? {} : { route })
    : new BridgeError("disconnected", "The Bridge is disconnected.", route === undefined ? {} : { route });
}

/**
 * client-errors/1: the reporter of `installErrorReporting` (error-reporting.ts), in a slot of the instance that every
 * copy of this package shares, so the runtime of one copy reports to the reporter another copy installed.
 */
export const clientErrorObserverKey = Symbol.for("rax.views.client-error-observer");
export type RuntimeErrorObserver = (error: unknown, route?: string) => void;

// A throwing subscriber or an undecodable push must not stop delivery to
// other subscribers or unwind into the host script that pushed it.
// A released View is expected after navigation and is not reported. `slots` are those of the instance the error belongs to.
export function reportBridgeError(slots: Slots, error: unknown, route?: string): void {
  if (error instanceof BridgeError && error.kind === "released") return;
  const observer = slots[clientErrorObserverKey] as RuntimeErrorObserver | undefined;
  if (typeof observer === "function") {
    try { observer(error, route); } catch { /* A reporter never fails the runtime. */ }
  }
  emitErrorDiagnostic(slots, error, route);
  const report = (globalThis as { reportError?: (error: unknown) => void }).reportError;
  if (typeof report === "function") report(error); else console.error(error);
}
