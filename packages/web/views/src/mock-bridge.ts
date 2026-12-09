import type { BridgeErrorKind, BridgeErrorReason, BridgeFailureDetail } from "./errors.js";
import type { RaxBridgeClient } from "./transport.js";
import { bridgeProtocol, viewsVersion } from "./version.js";
import { applySplice, producerSplices, textSpliceFeature } from "./text.js";
import { insertRows } from "./collections.js";
import { flushNotifications } from "./notifications.js";
import { translationTextFeature, validationPendingFeature } from "./validation.js";
import { canonicalLanguageCase, clientLanguagesFeature, isClientLanguageTag } from "./client-languages.js";
import {
  clientErrorsFeature, fieldFlushFeature, fieldPathsFeature, openEndedInteractionsFeature, presentationEpochFeature, presentedFeature, queryCollectionsFeature,
  requestSessionFeature, viewRequestsFeature,
} from "./protocol.js";
import { regionCollectionsFeature, type RegionOutcome } from "./regions.js";
import { navigationPathFeature } from "./navigation-feature.js";
import { appearanceFeature } from "./appearance-push.js";
import type { HostAppearance } from "./appearance.js";
import { evaluateMockQuery, type MockQueryCollection, type MockQueryLoad, type MockQuerySource } from "./mock-query.js";
import { normalizeQuery, type QueryCollectionQuery } from "./query.js";
import { blobsFeature, type BlobRef } from "./blob-wire.js";
import type { HostUploadRequest } from "./blobs.js";
import { releaseKeptConnections } from "./keep-alive.js";
import { currentSlots, type Slots } from "./scope.js";

/** A View's wire state: one member per state member, by wire name, encoded as on the wire. */
export type MockState = Record<string, unknown>;

/**
 * Runs before a `set` applies `value` (a wire value) to its member. Return more state changes, which are merged
 * after the value, so returning the member itself normalizes it; throw to reject the value. A thrown error becomes
 * a failed reply with its type, message and stack as `detail`; an error with a `kind` (and `reason`) keeps them.
 */
export type MockSetter = (state: MockState, value: unknown) => MockState | void | Promise<MockState | void>;

/**
 * Runs a command with its wire input (`undefined` for a command without input) and returns the state changes it
 * makes. A thrown error becomes a failed reply, an error with a `kind` (and `reason`) keeps them, and
 * `throw mockFailure(failure)` replies with the declared failure (`domain-failed`).
 */
export type MockCommand = (state: MockState, input: unknown) => MockState | void | Promise<MockState | void>;

/**
 * Whether a command is available for a wire input (`can`, and the check before the command runs). A thrown error
 * with a `kind` and `reason`, such as `{ kind: "rejected", reason: "unresolved-key" }`, rejects the command and
 * its start with them, and `can` answers `false`.
 */
export type MockAvailability = (state: MockState, input: unknown) => boolean;

/**
 * When the mock delivers replies and pushes. `immediate` (the default)
 * answers each request as soon as its handler returns and pushes at once.
 * `manual` queues requests, replies and pushes until `flush()`, `flushUntil()` or `advance()`,
 * so a test decides exactly when the client observes each one.
 */
export type MockScheduling = "immediate" | "manual";

/**
 * How long each request, reply and push travels: a number of milliseconds, a range `{ min, max }` from which each
 * message draws its own delay, or `"slow"` (30 to 120 ms), which makes key-by-key typing race its echoes.
 */
export type MockLatency = number | { readonly min: number; readonly max: number } | "slow";

export interface MockBridgeOptions {
  readonly scheduling?: MockScheduling;
  /**
   * Delays every request, reply and push. Replies and pushes stay in the order the mock sent them, as the
   * transports guarantee. Real timers measure it with `immediate` scheduling, and the virtual clock (`advance()`)
   * with `manual`.
   */
  readonly latency?: MockLatency;
  /**
   * Processes requests out of order: each request is admitted when its own delay ends, and requests due together
   * are admitted newest first, as a producer that does not keep a connection's admission order. Setter edits that
   * arrive after a newer edit of their member then answer `superseded`, as a producer does. Requests that change
   * state (`set`, `write`, `command`, `start`) run one at a time in the order they are admitted, as a window's turns:
   * a command handler that awaits holds the next one until it returns.
   */
  readonly reorderRequests?: boolean;
  /**
   * navigation-path/1: the window's Back and route path. `path` is the window's route path, which the `hello` reply of a
   * connection that uses the feature carries; without it the window has no path region. `handle` answers `navigation`
   * requests; without it they are `unavailable`. Use {@link MockBridge.pushNavigationPath} for a change the application makes.
   */
  readonly navigation?: MockNavigation;
  /**
   * blobs/1: whether the mock takes uploads, and its per-upload limit in bytes. By default it takes uploads of up to
   * 256 MiB; `false` grants none, so `upload()` rejects with `unavailable`.
   */
  readonly uploads?: false | { readonly maximumBytes?: number };
}

/** An upload the mock received (blobs/1). */
export interface MockUpload {
  /** The reference `upload()` resolved with, which a command input carries. */
  readonly ref: BlobRef;
  /** The uploaded content. */
  readonly content: Blob;
}

/** How the mock answers the next upload instead of storing it ({@link MockBridge.failNextUpload}). */
export interface MockUploadFailure {
  /** The HTTP status: 413 for too large, 507 or 429 for capacity, another one for a failure. */
  readonly status: number;
  readonly reason?: string;
  readonly message?: string;
}

/** A `navigation` request (navigation-path/1): the window's Back, or a route path to open. */
export type MockNavigationRequest = { readonly action: "back" } | { readonly action: "open"; readonly path: string };

/** The answer to a {@link MockNavigationRequest}: the outcome (`null` when no route matched) and the path after it. */
export interface MockNavigationResult {
  readonly outcome: RegionOutcome | null;
  readonly path?: string | null;
}

/** The window's navigation in a mock (navigation-path/1). */
export interface MockNavigation {
  readonly path?: string | null;
  handle?(request: MockNavigationRequest): MockNavigationResult | Promise<MockNavigationResult>;
}

/** An unexpected failure the mock answers instead of running a handler. */
export interface MockErrorFailure {
  /**
   * The BridgeError kind of the reply. `transport` makes the request itself reject,
   * like a dropped host connection; the client reports it as `failed`, or as
   * `disconnected` after `disconnect()`. `disconnected` is not a reply kind: a producer
   * never sends it, so use `disconnect()` for a lost connection. `released` is how
   * a producer answers a released View.
   */
  readonly kind: Exclude<BridgeErrorKind, "disconnected"> | "transport";
  readonly message?: string;
  /** Development-only failure detail, as `BridgeError.detail` exposes it. */
  readonly detail?: BridgeFailureDetail;
  /** What refines `kind`, as `BridgeError.reason` exposes it, such as `unresolved-key` for `rejected`. */
  readonly reason?: BridgeErrorReason;
}

/**
 * A declared failure (`domain-failed`) the mock answers instead of running a
 * handler. A command replies with it; a `start` admits an operation
 * that has already failed with it.
 */
export interface MockDomainFailure<TFailure = unknown> {
  readonly kind: "domain-failed";
  /** The failure; the wire value for the untyped mock, the typed value for a generated mock. */
  readonly failure: TFailure;
  readonly message?: string;
}

/** A failure the mock answers instead of running a handler. */
export type MockFailure = MockErrorFailure | MockDomainFailure;

const domainFailureKey = Symbol.for("rax.views.mockFailure");

/**
 * An error that a mock command or operation handler throws to fail with its
 * declared failure: `throw mockFailure({ $case: "titleRequired" })`.
 */
export function mockFailure<TFailure>(failure: TFailure, message = "The command failed with its declared failure."): Error {
  return Object.assign(new Error(message), { kind: "domain-failed", [domainFailureKey]: { failure } });
}

/** @internal The failure carried by a `mockFailure` error, if `error` is one. */
export function mockFailureOf(error: unknown): { readonly failure: unknown } | undefined {
  return typeof error === "object" && error !== null
    ? (error as Record<symbol, { readonly failure: unknown } | undefined>)[domainFailureKey] : undefined;
}

/** One keyed collection change of a frame (specs/application/state-changes.md). */
export interface MockCollectionChange {
  readonly field: string;
  readonly kind: "add" | "remove" | "replace" | "move";
  readonly index: number;
  readonly oldIndex: number;
  readonly keys: readonly string[];
  readonly items: readonly unknown[];
}

/**
 * Edits one keyed collection of a mock View and pushes each edit as a frame with
 * indexed changes, like a producer's keyed collection. Inside `MockView.batch` the edits
 * share one frame.
 */
export interface MockCollection<TItem = unknown> {
  readonly items: readonly TItem[];
  readonly keys: readonly string[];
  /** Inserts rows at `index`, by default at the end. */
  add(items: TItem | readonly TItem[], index?: number): void;
  remove(key: string): void;
  replace(key: string, item: TItem): void;
  move(key: string, index: number): void;
}

/**
 * An operation's status kind, as the protocol names it. `expired`: the window no longer retains the finished
 * operation's outcome (`MockOperation.expire()`). `unknown`: the window does not know the operation id, for
 * example after a restart (`MockOperation.forget()`). The set is open: a minor release may add statuses, so code
 * that switches over it handles an unknown value.
 */
export type MockOperationKind = "running" | "succeeded" | "domain-failed" | "failed" | "cancelled" | "expired" | "unknown";

/** An operation a client started with `start{Command}()`. */
export interface MockOperation<TInput = unknown, TResult = unknown> {
  /** The command's wire name. */
  readonly member: string;
  /** The operation id. */
  readonly requestId: string;
  readonly input: TInput;
  readonly kind: MockOperationKind;
  /** Aborts when the client cancels the operation or the wait times out. */
  readonly signal: AbortSignal;
  /** The stream values emitted so far. */
  readonly items: readonly TResult[];
  /** The latest progress the operation reported, from 0 to 1, or undefined. */
  readonly progress: number | undefined;
  /** Reports progress, clamped to 0 to 1; watching clients receive it as `running` with `progress`. */
  reportProgress(value: number): void;
  succeed(result?: TResult): void;
  fail(message?: string, detail?: BridgeFailureDetail): void;
  /** Ends the operation with its declared failure (`domain-failed`), as a wire value. */
  failWith(failure: unknown): void;
  cancel(): void;
  /**
   * Drops the finished operation's outcome, as a producer does when its retention runs out: its status, watch,
   * stream and cancel then answer `expired`, and a `start` that repeats its id and input answers `expired`. Throws
   * for a running operation, which a producer does not expire.
   */
  expire(): void;
  /**
   * Forgets the operation id, as a restarted window has: its status, watch, stream and cancel then answer
   * `unknown`, and a `start` with the id starts a new operation. A running operation's signal
   * aborts, and a later outcome of its handler is ignored.
   */
  forget(): void;
  /** Appends values to a stream operation. */
  emit(...items: TResult[]): void;
}

/** What an operation handler's completion means. */
export interface MockOperationOutcome {
  /** Merged into the state before the operation succeeds. */
  readonly state?: MockState;
  /** The wire result of the operation. */
  readonly result?: unknown;
}

/**
 * Runs a started operation with its wire input. When the returned promise resolves, a still running
 * operation succeeds with its outcome; a throw fails it, or cancels it after the client
 * asked to cancel, and `throw mockFailure(failure)` ends it `domain-failed`. Cancellation is cooperative: a cancel
 * request aborts `operation.signal`, and the operation keeps running until its handler stops.
 * `"manual"` leaves every operation running until the test settles it through
 * `MockView.operations()`.
 */
export type MockOperationHandler = (state: MockState, input: unknown, operation: MockOperation) =>
  MockOperationOutcome | void | Promise<MockOperationOutcome | void>;

export interface MockViewDefinition {
  readonly state: MockState;
  /**
   * Setter handlers by member wire name, such as `{ set: { title: (state, value) => … } }`. A `set` of a state
   * member without a handler applies its value.
   */
  readonly set?: Readonly<Record<string, MockSetter>>;
  /** Command handlers by member wire name, such as `{ commands: { save: state => … } }`. */
  readonly commands?: Readonly<Record<string, MockCommand>>;
  /**
   * Command availability by member wire name. Without one, a command is available unless the state has its
   * availability member `can{Name}` set to `false`.
   */
  readonly can?: Readonly<Record<string, MockAvailability>>;
  /** Row keys of each keyed collection field, which `collection(field)` edits with indexed changes. */
  readonly collections?: Readonly<Record<string, (item: unknown) => string>>;
  /**
   * Query collections by member wire name (query-collections/1): their rows, which the mock filters, sorts and serves
   * by range like a .NET row source, optionally with latency. The mock keeps the member's state (`query`, `total`,
   * `version`); `query(member)` changes its rows and shows the loads it served.
   */
  readonly queries?: Readonly<Record<string, MockQuerySource>>;
  /** Wire names of checked fields (`write` and their `fields` versions). */
  readonly checkedFields?: readonly string[];
  /**
   * Field paths by member (`field-paths/1`): the member names below an object member, or below a row of a keyed
   * collection (whose `collections` entry gives the rows' keys), such as `{ lines: [["quantity"]] }`. A write of a
   * field path rebuilds the object or the row and applies it with `rows` or `set`, or by replacing it.
   */
  readonly fieldPaths?: Readonly<Record<string, readonly (readonly string[])[]>>;
  /**
   * Row editors by keyed collection, such as `{ lines: (state, key, row) => … }`: they receive a row with one cell
   * changed and return a state patch, or throw to reject it. Without one, the row replaces the row with its key.
   */
  readonly rows?: Readonly<Record<string, (state: MockState, key: string, row: unknown) => Partial<MockState> | void | Promise<Partial<MockState> | void>>>;
  /**
   * Wire names of text members (string members other than append-only text fields). On a connection that uses
   * `text-splice/1`, frames change them with splices, and setters accept splices, as a producer does.
   */
  readonly texts?: readonly string[];
  /**
   * Operation handlers by command member, such as `save`. Without one, an
   * operation runs the command's handler, if any, and succeeds.
   */
  readonly operations?: Readonly<Record<string, MockOperationHandler | "manual">>;
  /** Command members whose operations yield a stream. */
  readonly streams?: readonly string[];
  /** The View's operation contract, `{view}:{fingerprint}`. Defaults to `mock.{route}:mock`. */
  readonly contract?: string;
  /**
   * The View's view requests by name (view-requests/1), such as `{ focus: {} }`. A registration that names another
   * request, or a contract other than a `contract` given here, is `unsupported`, as a producer answers it. Generated
   * typed mocks fill it in.
   */
  readonly requests?: Readonly<Record<string, { readonly contract?: string }>>;
  /**
   * Region collections by member wire name (region-collections/1). The member's state value is
   * `{ regions: [{ key, content }], selected }`; `region` requests select or close its regions by key.
   */
  readonly regions?: Readonly<Record<string, MockRegionDefinition>>;
}

/**
 * A page's request to select or close the region with `key`; `index` is its position in the collection. `signal`
 * aborts when a later request of the collection supersedes this one while it is decided.
 */
export interface MockRegionRequest {
  readonly action: "select" | "close";
  readonly key: string;
  readonly index: number;
  readonly signal: AbortSignal;
}

/**
 * What a region collection decides about a request: its `outcome` (`Committed` by default) and more state changes.
 * Without `outcome`, or with a `Committed` one, the mock applies the selection or close itself; with another outcome,
 * such as a departure guard's veto, it changes only `state`.
 */
export interface MockRegionDecision {
  readonly outcome?: RegionOutcome;
  readonly state?: MockState;
}

/** A region collection of a mock View (region-collections/1). */
export interface MockRegionDefinition {
  /** Whether the page can close a region; a `close` of a collection without it is `unavailable`. */
  readonly close: boolean;
  /**
   * Decides a request whose key names a region, standing in for the departure guards. Without it, every request
   * commits. A thrown error answers the request `failed`. While a decision is pending, a `close` of the same region
   * joins it and is answered with its outcome, and any other request of the collection supersedes it: the pending
   * request, and the closes that joined it, answer `Superseded`, and their decision is ignored.
   */
  readonly decide?: (state: MockState, request: MockRegionRequest) => MockRegionDecision | void | Promise<MockRegionDecision | void>;
}

/** How the browser answered an interaction request. */
export type MockInteractionReply =
  | { readonly kind: "answered"; readonly output: unknown }
  | { readonly kind: "cancelled" }
  | { readonly kind: "failed" }
  /** No mounted client handles the interaction, so .NET would use its fallback. */
  | { readonly kind: "unhandled" };

export interface MockInteractionOptions {
  /** Cancels the request, as .NET does when its interaction is cancelled. */
  readonly signal?: AbortSignal;
  /**
   * How long the page may take to answer, in milliseconds, as the .NET interaction's lifetime (`[RaxInteractionTimeout]`):
   * by default two minutes, `Infinity` for none. The push carries it as `expiresAt`; a request without a deadline has none
   * (open-ended-interactions/1). The mock does not time the request out itself.
   */
  readonly timeout?: number;
}

/** Which requests `failNext` answers: a request kind of a route, optionally of one member. */
export interface MockRequestMatch {
  readonly route: string;
  /** The request kind, such as `set`, `command`, `can`, `write` or `start`. */
  readonly kind: string;
  readonly member?: string;
}

export interface MockView {
  /** The route, such as `counter` or `content1`. */
  readonly route: string;
  /** The current wire state. */
  readonly state: MockState;
  /** The revision of the current state. */
  readonly revision: number;
  /**
   * Merges a patch and publishes it like a producer: a frame with a `set` change for each member whose value
   * changed, at the window's next revision.
   */
  update(patch: MockState | ((state: MockState) => MockState)): void;
  /** Pushes a raw message to the client, such as a stale or malformed frame. `route` defaults to this route. */
  push(message: Readonly<Record<string, unknown>>): void;
  /**
   * Pushes a `failure`: the producer cannot publish this route for now, so the
   * client keeps its last state and reports the error.
   */
  pushFailure(failure: { readonly kind?: BridgeErrorKind; readonly message: string; readonly detail?: BridgeFailureDetail }): void;
  /** Edits a field declared in `collections`. */
  collection(field: string): MockCollection;
  /** A query collection declared in `queries`. */
  query(member: string): MockQueryCollection;
  /** Publishes the collection edits and updates made by `edit` as one frame. */
  batch(edit: () => void): void;
  /** Answers the next `times` requests of `kind` (and `member`) of this route with `failure`. */
  failNext(match: { readonly kind: string; readonly member?: string }, failure: MockFailure, times?: number): void;
  /** Operations started on this View, oldest first, optionally of one command member. */
  operations(member?: string): readonly MockOperation[];
  /** Interaction names that an open presentation currently handles. */
  readonly interactionHandlers: readonly string[];
  /** Pushes an interaction request to the presentation that handles it, as a producer does. */
  interact(name: string, input: unknown, options?: MockInteractionOptions): Promise<MockInteractionReply>;
  /** View request names (view-requests/1) that an open presentation of this route on the connection registered. */
  readonly requestHandlers: readonly string[];
  /**
   * Raises a view request (view-requests/1), as a ViewModel's `ViewRequest.Raise` does: pushes `view-request` with
   * the route's current revision and `input` (the wire value) to every presentation of this route on the connection
   * that registered `name`, and returns how many it pushed to. 0 means that no presentation handles it; the request is
   * not kept for a later registration. The mock runs no command scope or delivery rule: every registered
   * presentation of the route receives it.
   */
  raise(name: string, input: unknown): number;
  /**
   * The route's presentation epoch (presentation-epoch/1): the revision of its first state, then of each renewal. On a
   * connection that uses the feature, `open` and `snapshot` replies and `state` pushes carry it, and a `command` that
   * carries another epoch answers `superseded` without running.
   */
  readonly epoch: number;
  /**
   * Begins a new epoch, as `RaxPresentation.Renew(viewModel)` does: the next publication is a `state` push at a new
   * revision with the new epoch, also when no member changed. Called from a command handler, it is published with the
   * command's changes; inside `batch`, when the batch ends; otherwise at once.
   */
  renew(): void;
  /**
   * Asks the page to report that it painted this route (presented/1), as `RaxPresentation.WaitForPresentedAsync`
   * does: pushes `present` with the route's revision to a connection that uses the feature and has an open
   * presentation of the route (or opens one while the wait is pending), and resolves `true` when the page reports
   * `presented` at that revision or later, `false` after `timeout` milliseconds (default 5000; virtual time with
   * `manual` scheduling).
   */
  waitPresented(timeout?: number): Promise<boolean>;
}

/** One request the client sent, in order. */
export interface MockCall {
  readonly kind: string;
  readonly route?: string;
  readonly member?: string;
  /** The whole request. */
  readonly message: Readonly<Record<string, unknown>>;
}

/**
 * Answers a request before the mock does: return a reply object to answer it (as `{ ok: true, … }` or
 * `{ ok: false, error }`), or `undefined` to let the mock answer. A throw makes the request reject, like a dropped
 * transport.
 */
export type MockInterceptor = (request: MockCall) =>
  Readonly<Record<string, unknown>> | undefined | Promise<Readonly<Record<string, unknown>> | undefined>;

/** An in-memory `__raxBridge`: a Views protocol 5 producer for generated clients without .NET. */
export interface MockBridge extends RaxBridgeClient {
  /** Every request in order, including `hello` and rejected ones. */
  readonly calls: readonly MockCall[];
  /** client-errors/1: the error reports the page sent with `installErrorReporting`, in order. */
  readonly clientErrors: readonly MockClientError[];
  /** The virtual time in milliseconds, which only `advance()` moves. */
  readonly now: number;
  /** Queued requests, replies, pushes and timers that are due now or later. */
  readonly pending: number;
  /** Serves a View on `route`: `open`, `close`, `snapshot`, `set`, `write`, `command`, `can` and operations. */
  view(route: string, definition: MockViewDefinition): MockView;
  /** Answers requests before the mock does, until the returned function is called. */
  intercept(handler: MockInterceptor): () => void;
  /** Pushes a message to the connected page, such as a `menu-bar` push. */
  push(message: Readonly<Record<string, unknown>>): void;
  /** Answers the next `times` requests that match with `failure`. */
  failNext(match: MockRequestMatch, failure: MockFailure, times?: number): void;
  /**
   * Rejects further requests until `reconnect()` and reports the loss to `onConnectionChange` listeners. Like a
   * producer when a connection closes, it closes the connection's presentations and watches, and a later `hello`
   * with its session answers `released`.
   */
  disconnect(): void;
  /** Reports a new connection to `onConnectionChange` listeners, as a host transport does after a reconnect. */
  reconnect(): void;
  /**
   * Closes the window as the application does (presented/1): pushes `closing` to the connection when it uses the
   * feature and resolves with whether the page answered `closing-reply` within `timeout` milliseconds (default 5000;
   * virtual time with `manual` scheduling). `false` also when the connection closes first; `true` at once when the
   * connection does not use the feature, as `RaxWindowCloseResult.PagesAcknowledged`. A second call on the same
   * connection returns the first result. The connection stays open: call `disconnect()` to end it as a host does.
   * `{ draining: true }` closes it with a close drain (experimental, 0.19): the push says `draining: true`, and the
   * window keeps pushing its state until `disconnect()`.
   */
  closeWindow(timeout?: number, options?: { readonly draining?: boolean }): Promise<boolean>;
  /**
   * Pushes the window's route path to the connection when it uses navigation-path/1, as the application's navigation of
   * the path region does, and makes it the path of later `hello` replies.
   */
  pushNavigationPath(path: string | null, operation: "push" | "back" | "replace"): void;
  /**
   * Asks the page to write its field drafts before a departure, as the application does before it asks a departure
   * guard (field-flush/1): pushes `flush` and resolves with whether the page answered `flush-reply` within `timeout`
   * milliseconds (default 1000; virtual time with `manual` scheduling). `true` at once when the connection does not
   * use the feature, which the application then skips.
   */
  flushFields(timeout?: number): Promise<boolean>;
  /**
   * Sets the window's locale as the application does with `IRaxWindowLocale` (translation-text/1): pushes `locale` to
   * the connection when it uses the feature, and again after the `hello` of each later connection. `null` stops pushing
   * it; the page keeps the language it shows.
   */
  setWindowLocale(locale: string | null): void;
  /** The window's locale that {@link MockBridge.setWindowLocale} set, or `null`. */
  readonly windowLocale: string | null;
  /**
   * Sets the window's appearance as a desktop host does from the desktop's settings (appearance/1,
   * `WindowContentSession.Appearance` in .NET): pushes `appearance` with every member to the connection when it uses the
   * feature, and again after the `hello` of each later connection, which gets every member `null` before the first
   * call. A member left out is `null`; `null` makes every member `null`. Setting an equal appearance pushes nothing.
   * `options.override` lists the members the host decided for the window rather than read from the desktop, as for a
   * guest's page in a hosted region: the push carries them as `override`, without members whose value is `null`, and the
   * page's appearance prefers them over its engine's media queries.
   */
  setAppearance(appearance: Partial<HostAppearance> | null, options?: { readonly override?: readonly ("colorScheme" | "contrast" | "reducedMotion")[] }): void;
  /** The window's appearance that {@link MockBridge.setAppearance} set, every member present, or `null`. */
  readonly appearance: HostAppearance | null;
  /**
   * client-languages/1: the languages the page's last `hello` reported (its browser's `navigator.languages`), as a .NET
   * producer reports them on `RaxConnection.Languages`: in BCP 47 case, each once. `[]` before a `hello` that uses
   * the feature.
   */
  readonly clientLanguages: readonly string[];
  /** Resolves after `milliseconds` of virtual time, for handlers that model latency. */
  sleep(milliseconds: number): Promise<void>;
  /**
   * Delivers every queued request, reply and push that is due, until the client is idle, and the client's pending
   * subscriber notifications.
   */
  flush(): Promise<void>;
  /** Flushes until `promise` settles, then returns its result. Fails when it cannot settle without time passing. */
  flushUntil<T>(promise: Promise<T>): Promise<T>;
  /** Moves the virtual clock, delivering timed work in order. */
  advance(milliseconds: number): Promise<void>;
  /** blobs/1: every upload the mock stored, in order. */
  readonly uploads: readonly MockUpload[];
  /** blobs/1: the content of an upload, by its reference or id; undefined for one the mock did not store. */
  uploadContent(upload: BlobRef | string): Blob | undefined;
  /** blobs/1: answers the next upload with an HTTP failure instead of storing it. */
  failNextUpload(failure: MockUploadFailure): void;
  /**
   * blobs/1: receives an upload as a host does (the host bridge's `upload`, which `upload()` calls). It reports
   * progress at half and at the end of the content, one latency apart, and stops when the request's signal aborts.
   */
  upload(request: HostUploadRequest): Promise<{ readonly status: number; readonly body: string }>;
}

/** A `client-error` request the mock producer received (client-errors/1). */
export interface MockClientError {
  readonly kind: "client-error";
  readonly source: string;
  readonly message: string;
  readonly name?: string;
  readonly stack?: string;
  readonly url?: string;
  readonly route?: string;
  /** Reports the page counted but did not send since the previous one. */
  readonly dropped?: number;
}

/** Creates a mock producer. Install it with {@link installMockBridge}. */
/* ------------------------------------------------------------------ internals */

// Captured before a test can install fake timers, so flush() still yields.
const realSetTimeout = globalThis.setTimeout.bind(globalThis);
const yieldToEventLoop = () => new Promise<void>(resolve => { realSetTimeout(resolve, 0); });
const maximumRounds = 10_000;
const mockImplementation = { name: "@runic-artifex/views/mock", version: viewsVersion };
const mockFeatures: readonly string[] = [
  textSpliceFeature, presentationEpochFeature, presentedFeature, viewRequestsFeature, requestSessionFeature, regionCollectionsFeature,
  clientErrorsFeature, queryCollectionsFeature, blobsFeature, validationPendingFeature, fieldFlushFeature, fieldPathsFeature,
  translationTextFeature, navigationPathFeature, appearanceFeature, clientLanguagesFeature, openEndedInteractionsFeature,
];
// A .NET interaction's default lifetime, and the deadline a request without one names to a page without
// open-ended-interactions/1: the latest a finite timeout reaches (specs/application/README.md, "Interactions").
const defaultInteractionTimeout = 120_000;
const maximumInteractionTimeout = 86_400_000;
const defaultUploadBytes = 256 * 1_048_576;

const upperFirst = (value: string) => value.charAt(0).toUpperCase() + value.slice(1);
const isRecord = (value: unknown): value is Record<string, unknown> => value !== null && typeof value === "object" && !Array.isArray(value);
const isSafe = (value: unknown): value is number => typeof value === "number" && Number.isSafeInteger(value) && value >= 0;

interface RegionCollectionValue { readonly regions: readonly { readonly key: string; readonly content: unknown }[]; readonly selected: number | null }

/** The regions of a region collection member's state value; none when it is not one. */
const regionsOf = (value: unknown): RegionCollectionValue["regions"] =>
  isRecord(value) && Array.isArray(value["regions"]) ? value["regions"] as RegionCollectionValue["regions"] : [];

/**
 * A committed region request (README "Region collections"): a select changes `selected`; a close removes the region,
 * and when it was selected, the next region becomes selected, or the previous one when it was the last, or none.
 */
function regionCommitted(value: unknown, action: "select" | "close", key: string): unknown {
  const regions = regionsOf(value);
  const index = regions.findIndex(region => region.key === key);
  if (index < 0) return value;
  if (action === "select") return { ...(value as object), selected: index };
  const selected = (value as RegionCollectionValue).selected;
  const kept = regions.filter((_, at) => at !== index);
  const next = kept.length === 0 || selected === null ? null
    : selected === index ? Math.min(index, kept.length - 1) : selected > index ? selected - 1 : selected;
  return { ...(value as object), regions: kept, selected: next };
}

/**
 * The canonical form of a JSON value (RFC 8785) in JavaScript: scalars and member names as `JSON.stringify` writes
 * them, members sorted by UTF-16 code units. Sorting a plain object's keys and stringifying it is not enough,
 * because JavaScript enumerates integer-like keys first.
 */
export function canonicalJson(value: unknown): string {
  if (value === null || typeof value !== "object") return JSON.stringify(value) ?? "null";
  if (Array.isArray(value)) return `[${value.map(item => item === undefined ? "null" : canonicalJson(item)).join(",")}]`;
  const record = value as Record<string, unknown>;
  const keys = Object.keys(record).filter(key => record[key] !== undefined).sort();
  return `{${keys.map(key => `${JSON.stringify(key)}:${canonicalJson(record[key])}`).join(",")}}`;
}
const sameJson = (left: unknown, right: unknown) => canonicalJson(left) === canonicalJson(right);

function failureFromError(error: unknown): { kind: string; message: string; detail?: BridgeFailureDetail; reason?: string } {
  const kind = typeof (error as { kind?: unknown })?.kind === "string" ? (error as { kind: string }).kind : "failed";
  const reason = (error as { reason?: unknown } | null | undefined)?.reason;
  // Like a producer in development, the reply carries the thrown error's detail.
  const detail = error instanceof Error
    ? { type: error.name, message: error.message, ...(typeof error.stack === "string" ? { stack: error.stack } : {}) }
    : undefined;
  return { kind, message: error instanceof Error ? error.message : String(error), ...(detail ? { detail } : {}),
    ...(typeof reason === "string" ? { reason } : {}) };
}

interface Deferred<T> { readonly promise: Promise<T>; resolve(value: T): void }
function deferred<T>(): Deferred<T> {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>(done => { resolve = done; });
  return { promise, resolve };
}

type Reply = Readonly<Record<string, unknown>>;
const ok = (members: Record<string, unknown> = {}): Reply => ({ ok: true, ...members });
// A checked write's splice (README "Text splices in write"): no base, safe integers and a string text.
const isWriteSplice = (value: unknown): value is Readonly<Record<string, unknown>> => isRecord(value)
  && !Object.hasOwn(value, "baseEdit") && !Object.hasOwn(value, "baseRevision") && isSafe(value["length"])
  && isSafe(value["index"]) && isSafe(value["delete"]) && typeof value["text"] === "string";
const failed = (kind: string, message: string, members: Record<string, unknown> = {}): Reply => ({ ok: false, error: { kind, message, ...members } });
const invalidRequest = (message: string) => failed("rejected", message, { reason: "invalid-request" });
const released = () => failed("released", "This View was released.");

interface OperationRecord {
  readonly member: string;
  readonly operation: string;
  readonly key: string;
  readonly input: unknown;
  readonly inputJson: string;
  readonly view: MockRegisteredView;
  readonly stream: boolean;
  readonly controller: AbortController;
  readonly items: unknown[];
  /** Connections that watch it. */
  readonly watchers: Set<number>;
  kind: MockOperationKind;
  progress?: number;
  revision?: number;
  result?: unknown;
  failure?: unknown;
  error?: { readonly message: string; readonly detail?: BridgeFailureDetail };
  handle: MockOperation;
}

interface InteractionRequestRecord {
  readonly requestId: string;
  readonly name: string;
  readonly contract: string;
  readonly presentation: Presentation;
  readonly reply: Deferred<MockInteractionReply>;
}

interface Presentation {
  readonly id: string;
  readonly connection: number;
  handlers: { readonly name: string; readonly contract: string }[];
  generation: number;
  /** view-requests/1: the registered view requests and their generation (0 before the first registration). */
  requests: { readonly name: string; readonly contract: string }[];
  requestGeneration: number;
}

/** The mock's state of one View route. */
interface MockRegisteredView {
  readonly route: string;
  readonly definition: MockViewDefinition;
  readonly contract: string;
  readonly fieldVersions: Map<string, number>;
  readonly presentations: Map<string, Presentation>;
  readonly requests: Map<string, InteractionRequestRecord>;
  /** Checked-write receipts by request id, for idempotent retries. */
  readonly writes: Map<string, { readonly request: string; readonly receipt: Record<string, unknown> }>;
  /** Indexed changes of the publication unit in progress. */
  readonly pending: MockCollectionChange[];
  /** Inside `batch`: publication waits until it ends. */
  batching: boolean;
  state: MockState;
  /** The state as last published, which the next publication compares members with. */
  published: MockState;
  revision: number;
  /** The revision of the last publication that changed each text member. */
  readonly textChanged: Map<string, number>;
  /** field-paths/1: the revision of the last publication that changed each field path, by container and path. */
  readonly pathChanged: Map<string, number>;
  /** presentation-epoch/1: the current epoch, and whether a renewal waits for its publication. */
  epoch: number;
  renewing: boolean;
  /** Command handlers that run now: a renewal they request is published with their changes. */
  running: number;
  /** presented/1: the pending waits of `waitPresented`. */
  readonly presentWaits: Set<PresentWait>;
  /** view-requests/1: requests raised inside `batch` or a command handler, pushed after its changes. */
  readonly raised: { readonly name: string; readonly input: unknown }[];
  /** region-collections/1: the request of each region collection whose decision is pending. */
  readonly regionRequests: Map<string, PendingRegionRequest>;
  /** The query collections (query-collections/1): rows, loads, and the ordered rows of the current version. */
  readonly queries: Map<string, MockQueryRecord>;
  handle: MockView;
}

interface PendingRegionRequest {
  readonly action: "select" | "close";
  readonly key: string;
  supersede(): void;
  /** Settles once the request's effects are published. */
  readonly result: Promise<{ readonly outcome: RegionOutcome } | { readonly error: unknown }>;
}

interface MockQueryRecord {
  readonly source: MockQuerySource;
  rows: readonly unknown[];
  readonly loads: MockQueryLoad[];
  ordered: { readonly version: number; readonly rows: readonly unknown[] } | undefined;
  handle: MockQueryCollection;
}

interface PresentWait {
  readonly revision: number;
  /** Connections it was pushed to. */
  readonly pushed: Set<number>;
  finish(presented: boolean): void;
}

interface Connection {
  readonly id: number;
  session: string | undefined;
  /** The highest admitted edit per route and member. */
  readonly edits: Map<string, number>;
  /** The text value of the highest admitted edit of a text member, on a connection that uses text-splice/1. */
  readonly editTexts: Map<string, string | undefined>;
  /** The features in use on the connection. */
  features: ReadonlySet<string>;
  /** Requests that wait for the connection's hello, in arrival order: each resolves with whether it succeeded. */
  readonly held: ((succeeded: boolean) => void)[];
  readonly pending: Set<(error: Error) => void>;
  /** presented/1: the window's close on this connection, and how it ends. */
  closing?: { readonly result: Promise<boolean>; finish(acknowledged: boolean): void };
  /** field-flush/1: the flushes waiting for flush-reply, by id. */
  flushes: Map<string, (answered: boolean) => void>;
}

interface Task { readonly due: number; readonly sequence: number; readonly run: () => void }

const newConnection = (id: number): Connection =>
  ({ id, session: undefined, edits: new Map(), editTexts: new Map(), features: new Set(), held: [], pending: new Set(), flushes: new Map() });

export function createMockBridge(options: MockBridgeOptions = {}): MockBridge {
  const manual = options.scheduling === "manual";
  const reorder = options.reorderRequests === true;
  const latency = options.latency;
  // navigation-path/1: the window's route path, undefined without a path region.
  let navigationPath = options.navigation?.path;
  if (typeof latency === "number" && (!Number.isFinite(latency) || latency < 0) || typeof latency === "object"
    && (!Number.isFinite(latency.min) || !Number.isFinite(latency.max) || latency.min < 0 || latency.max < latency.min))
    throw new RangeError("The mock latency must be non-negative milliseconds, a { min, max } range or \"slow\".");
  const sample = (): number => {
    if (latency === undefined) return 0;
    if (typeof latency === "number") return latency;
    const { min, max } = latency === "slow" ? { min: 30, max: 120 } : latency;
    return min + Math.random() * (max - min);
  };
  const views = new Map<string, MockRegisteredView>();
  const operations = new Map<string, OperationRecord>();
  const interceptors = new Set<MockInterceptor>();
  const failures: { readonly match: MockRequestMatch; readonly failure: MockFailure }[] = [];
  const connectionListeners = new Set<(connected: boolean) => void>();
  const messageListeners = new Set<(message: string) => void>();
  const closedSessions = new Set<string>();
  const calls: MockCall[] = [];
  const clientErrors: MockClientError[] = [];
  // Pushes that follow a request's reply, such as the `present` of a wait to a presentation that just opened.
  const afterReply = new WeakMap<MockCall, () => void>();
  const tasks: Task[] = [];
  let connected = true;
  let connectionCount = 1;
  let connection: Connection = newConnection(1);
  let revision = 0;
  let now = 0;
  let sequence = 0;
  let interactionSequence = 0;
  // The page channel is FIFO: a reply or push is never delivered before one sent earlier.
  let outboundDue = 0;
  let inboundDue = 0;
  let outboundChain: Promise<void> = Promise.resolve();
  let inboundChain: Promise<void> = Promise.resolve();
  let reorderQueue: (() => void)[] | undefined;
  // blobs/1: the per-upload limit, or undefined when the mock takes no uploads; stored uploads; the next failure.
  const uploadLimit = options.uploads === false ? undefined : options.uploads?.maximumBytes ?? defaultUploadBytes;
  const uploads: MockUpload[] = [];
  const uploadFailures: MockUploadFailure[] = [];

  const schedule = (due: number, run: () => void, order = sequence++) => {
    const task = { due, sequence: order, run };
    tasks.push(task);
    return task;
  };
  function takeDue(): Task | undefined {
    let best = -1;
    for (let index = 0; index < tasks.length; index++) {
      const task = tasks[index]!;
      if (task.due > now) continue;
      const current = best < 0 ? undefined : tasks[best]!;
      if (!current || task.due < current.due || task.due === current.due && task.sequence < current.sequence) best = index;
    }
    return best < 0 ? undefined : tasks.splice(best, 1)[0];
  }
  const realDelay = (milliseconds: number) => new Promise<void>(resolve => { realSetTimeout(resolve, Math.max(0, milliseconds)); });

  /** Sends a reply or push to the page over the FIFO channel; dropped when its connection closed meanwhile. */
  function toPage(run: () => void): void {
    const owner = connection.id;
    // A real host's pushes reach subscribers once per animation frame; the mock delivers each one at once, so a test
    // reads the state a push produced right after it.
    const send = () => { if (connected && connection.id === owner) { run(); flushNotifications(); } };
    if (manual) {
      outboundDue = Math.max(now + sample(), outboundDue);
      schedule(outboundDue, send);
    } else if (latency === undefined) send();
    else {
      const wait = sample();
      outboundChain = outboundChain.then(() => realDelay(wait)).then(send);
    }
  }

  /** Admits a request at the producer: in order, or out of order with `reorderRequests`. */
  function toProducer(run: () => void): void {
    if (manual) {
      const due = reorder ? now + sample() : (inboundDue = Math.max(now + sample(), inboundDue));
      // Requests due together are admitted newest first.
      schedule(due, run, reorder ? -sequence++ : sequence++);
    } else if (reorder) {
      if (latency !== undefined) { void realDelay(sample()).then(run); return; }
      if (reorderQueue) { reorderQueue.push(run); return; }
      reorderQueue = [run];
      realSetTimeout(() => {
        const queued = reorderQueue!;
        reorderQueue = undefined;
        for (const next of queued.reverse()) next();
      }, 0);
    } else if (latency === undefined) run();
    else {
      const wait = sample();
      inboundChain = inboundChain.then(() => realDelay(wait)).then(run);
    }
  }

  function pushMessage(message: Readonly<Record<string, unknown>>, requiresHello = true): void {
    if (requiresHello && connection.session === undefined) return;
    const text = JSON.stringify(message);
    toPage(() => { for (const listener of [...messageListeners]) listener(text); });
  }

  /* --------------------------------------------------------------- publication */

  const fieldsOf = (view: MockRegisteredView) => view.definition.checkedFields?.length
    ? { fields: Object.fromEntries(view.definition.checkedFields.map(field => [field, { version: view.fieldVersions.get(field) ?? 0 }])) }
    : {};

  /** Publishes what changed since the last publication as one frame at the window's next revision. */
  function publish(view: MockRegisteredView): void {
    if (view.batching) return;
    const indexed = view.pending.splice(0);
    const indexedFields = new Set(indexed.map(change => change.field));
    const changes: Record<string, unknown>[] = [];
    const splicing = connection.features.has(textSpliceFeature);
    const texts: string[] = [];
    for (const field of new Set([...Object.keys(view.published), ...Object.keys(view.state)])) {
      if (indexedFields.has(field) || sameJson(view.published[field], view.state[field])) continue;
      const checked = view.definition.checkedFields?.includes(field) === true;
      if (checked) view.fieldVersions.set(field, (view.fieldVersions.get(field) ?? 0) + 1);
      const version = checked ? { version: view.fieldVersions.get(field) } : {};
      const previous = view.published[field];
      const value = view.state[field];
      const text = view.definition.texts?.includes(field) === true;
      if (text) texts.push(field);
      // text-splice/1: a text member changes by splices when they keep enough of its value.
      const splices = text && splicing && typeof previous === "string" && typeof value === "string"
        ? producerSplices(previous, value) : undefined;
      if (splices === undefined) {
        changes.push({ field, kind: "set", value: value ?? null, ...version });
        continue;
      }
      let length = (previous as string).length;
      for (const splice of splices) {
        changes.push({ field, kind: "splice", length, index: splice.index, delete: splice.delete, text: splice.text, ...version });
        length += splice.text.length - splice.delete;
      }
    }
    // A unit of more than 4,096 changes publishes the collections as sets of their fields.
    if (changes.length + indexed.length > 4096) {
      for (const field of indexedFields) changes.push({ field, kind: "set", value: view.state[field] as unknown });
      indexed.length = 0;
    }
    const before = view.published;
    view.published = view.state;
    if (view.renewing) {
      // presentation-epoch/1: a renewal is published as a full state at a new revision, also when nothing changed.
      view.renewing = false;
      view.revision = ++revision;
      view.epoch = view.revision;
      for (const field of texts) view.textChanged.set(field, view.revision);
      trackPaths(view, before);
      pushMessage({ kind: "state", route: view.route, revision: view.revision, ...epochOf(view), state: view.state, ...fieldsOf(view) });
      return;
    }
    if (changes.length + indexed.length === 0) return;
    const base = view.revision;
    view.revision = ++revision;
    for (const field of texts) view.textChanged.set(field, view.revision);
    trackPaths(view, before);
    pushMessage({ kind: "frame", route: view.route, baseRevision: base, revision: view.revision, changes: [...indexed, ...changes] });
  }

  // field-paths/1: the containers of a member with field paths, by container key: the object, or each row by its key.
  function containersOf(view: MockRegisteredView, state: MockState, member: string): Map<string, unknown> {
    const containers = new Map<string, unknown>();
    const keyOf = view.definition.collections?.[member];
    const value = state[member];
    if (keyOf === undefined) { if (value !== null && value !== undefined) containers.set(member, value); }
    else if (Array.isArray(value)) for (const row of value) containers.set(`${member}\u0000${keyOf(row)}`, row);
    return containers;
  }

  function leafOf(container: unknown, path: readonly string[]): { readonly value: unknown } | undefined {
    let value = container;
    for (const segment of path) {
      if (value === null || typeof value !== "object" || Array.isArray(value) || !Object.hasOwn(value, segment)) return undefined;
      value = (value as Record<string, unknown>)[segment];
    }
    return { value };
  }

  // Each field path that a publication changed, or whose row it added, takes the publication's revision.
  function trackPaths(view: MockRegisteredView, before: MockState): void {
    for (const [member, paths] of Object.entries(view.definition.fieldPaths ?? {})) {
      if (sameJson(before[member], view.state[member])) continue;
      const old = containersOf(view, before, member);
      const now = containersOf(view, view.state, member);
      // A removed row is forgotten: added again under its key, it starts at its new revision.
      for (const key of old.keys()) {
        if (now.has(key)) continue;
        for (const changed of [...view.pathChanged.keys()]) if (changed.startsWith(`${key}\u0000`)) view.pathChanged.delete(changed);
      }
      for (const [key, container] of now) {
        const previous = old.get(key);
        for (const path of paths)
          if (previous === undefined || !sameJson(leafOf(previous, path)?.value, leafOf(container, path)?.value))
            view.pathChanged.set(`${key}\u0000${path.join("\u0000")}`, view.revision);
      }
    }
  }

  async function writePath(view: MockRegisteredView, message: Record<string, unknown>): Promise<Reply> {
    const member = message["member"] as string;
    const segments = message["path"];
    if (!Array.isArray(segments) || segments.length === 0 || segments.some(segment => typeof segment !== "string" || segment.length === 0)
      || typeof message["requestId"] !== "string" || !isSafe(message["expectedVersion"]) || Object.hasOwn(message, "splice")
      || !Object.hasOwn(message, "value") || !Object.hasOwn(message, "expectedValue"))
      return invalidRequest(`${member} has an invalid path write.`);
    const keyOf = view.definition.collections?.[member];
    const key = keyOf === undefined ? undefined : segments[0] as string;
    const path = (keyOf === undefined ? segments : segments.slice(1)) as string[];
    if (!view.definition.fieldPaths?.[member]?.some(declared => sameJson(declared, path)))
      return invalidRequest(`${member} has no field ${path.join(".")}.`);
    const reply = (receipt: Record<string, unknown>) => ok({ revision: view.revision, receipt });
    const id = `${member}\u0000${message["requestId"]}`;
    const request = canonicalJson([segments, message["expectedVersion"], message["expectedValue"], message["value"]]);
    const container = () => containersOf(view, view.state, member).get(key === undefined ? member : `${member}\u0000${key}`);
    const current = () => leafOf(container(), path);
    const previous = view.writes.get(id);
    const gone = key === undefined ? `${member} is null.` : `${member} has no row ${key}.`;
    if (previous) {
      if (previous.request === request) return reply(previous.receipt);
      const now = current();
      return reply(now === undefined ? { kind: "rejected", message: gone }
        : { kind: "conflict", incoming: { value: now.value, version: view.revision }, message: "The request identity was already used with a different checked write." });
    }
    const retain = (receipt: Record<string, unknown>) => { view.writes.set(id, { request, receipt }); return reply(receipt); };
    const target = container();
    const leaf = current();
    if (target === undefined || leaf === undefined) return retain({ kind: "rejected", message: gone });
    const changed = view.pathChanged.get(`${key === undefined ? member : `${member}\u0000${key}`}\u0000${path.join("\u0000")}`) ?? 0;
    if (changed > (message["expectedVersion"] as number) || !sameJson(leaf.value, message["expectedValue"]))
      return retain({ kind: "conflict", incoming: { value: leaf.value, version: view.revision }, message: "The field baseline no longer matches." });
    const rebuild = (value: unknown, at: number): unknown => at === path.length ? message["value"]
      : { ...(value as Record<string, unknown>), [path[at]!]: rebuild((value as Record<string, unknown>)[path[at]!], at + 1) };
    const updated = rebuild(target, 0);
    try {
      if (key === undefined) {
        const patch = await view.definition.set?.[member]?.(view.state, updated);
        commit(view, { ...view.state, [member]: updated, ...(patch ?? {}) });
      } else {
        const editor = view.definition.rows?.[member];
        const patch = editor === undefined
          ? { [member]: (view.state[member] as unknown[]).map(row => keyOf!(row) === key ? updated : row) }
          : await editor(view.state, key, updated);
        commit(view, { ...view.state, ...(patch ?? {}) });
      }
    } catch (error) {
      // A handler that changed the object or row before it failed committed that change.
      const after = container();
      const failure = failureFromError(error).message;
      if (after === undefined) return retain({ kind: "rejected", message: gone });
      return retain(sameJson(after, target) ? { kind: "rejected", message: failure }
        : { kind: "committed-with-error", snapshot: { value: current()?.value ?? null, version: view.revision }, message: failure });
    }
    const applied = current();
    return retain(applied === undefined ? { kind: "rejected", message: gone } : { kind: "applied", snapshot: { value: applied.value, version: view.revision } });
  }

  /** The `epoch` member of a reply or state on a connection that uses presentation-epoch/1. */
  const epochOf = (view: MockRegisteredView) => connection.features.has(presentationEpochFeature) ? { epoch: view.epoch } : {};

  /** Publishes a renewal that waits, unless a batch or a command handler still runs. */
  function publishRenewal(view: MockRegisteredView): void {
    if (view.renewing && !view.batching && view.running === 0) publish(view);
  }

  /* --------------------------------------------------------------- presented/1 */

  /** Pushes `present` of each pending wait to the connection, once, when it can report it. */
  function offerPresent(view: MockRegisteredView): void {
    if (!connected || connection.session === undefined || !connection.features.has(presentedFeature)) return;
    if (![...view.presentations.values()].some(item => item.connection === connection.id)) return;
    for (const wait of view.presentWaits) {
      if (wait.pushed.has(connection.id)) continue;
      wait.pushed.add(connection.id);
      pushMessage({ kind: "present", route: view.route, revision: wait.revision });
    }
  }

  /** Ends after `timeout` milliseconds of virtual time with `manual` scheduling, of real time otherwise. */
  function timeoutAfter(timeout: number, expire: () => void): () => void {
    if (!Number.isFinite(timeout) || timeout < 0) throw new RangeError("The timeout must be a non-negative number of milliseconds.");
    if (manual) {
      const task = schedule(now + timeout, expire);
      return () => { const at = tasks.indexOf(task); if (at >= 0) tasks.splice(at, 1); };
    }
    const timer = realSetTimeout(expire, timeout);
    return () => clearTimeout(timer);
  }

  function waitPresented(view: MockRegisteredView, timeout: number): Promise<boolean> {
    // The wait is for what the application changed before it, as a producer publishes before it takes the revision.
    publishRenewal(view);
    return new Promise<boolean>(resolve => {
      let stop = () => {};
      const wait: PresentWait = {
        revision: view.revision, pushed: new Set(),
        finish(presented) {
          if (!view.presentWaits.delete(wait)) return;
          stop();
          resolve(presented);
        },
      };
      view.presentWaits.add(wait);
      stop = timeoutAfter(timeout, () => wait.finish(false));
      offerPresent(view);
    });
  }

  // translation-text/1: the window's locale (setWindowLocale).
  let windowLocale: string | null = null;
  // appearance/1: the window's appearance (setAppearance).
  let windowAppearance: HostAppearance | null = null;
  // The members the host decided for the window (`override`), only ones with a value.
  let windowOverride: readonly ("colorScheme" | "contrast" | "reducedMotion")[] = [];
  const appearancePush = (value: HostAppearance | null) => ({
    kind: "appearance",
    colorScheme: value?.colorScheme ?? null,
    contrast: value?.contrast ?? null,
    reducedMotion: value?.reducedMotion ?? null,
    textScale: value?.textScale ?? null,
    accentColor: value?.accentColor ?? null,
    systemColors: value?.systemColors ?? null,
    ...windowOverride.length > 0 ? { override: windowOverride } : {},
  });
  // client-languages/1: the languages of the last hello that used the feature.
  let reportedLanguages: readonly string[] = [];

  function closeWindow(timeout: number, draining: boolean): Promise<boolean> {
    const owner = connection;
    if (owner.closing) return owner.closing.result;
    if (!connected || owner.session === undefined || !owner.features.has(presentedFeature)) return Promise.resolve(true);
    let finish!: (acknowledged: boolean) => void;
    const result = new Promise<boolean>(resolve => {
      let stop = () => {};
      let done = false;
      finish = acknowledged => {
        if (done) return;
        done = true;
        stop();
        resolve(acknowledged);
      };
      stop = timeoutAfter(timeout, () => finish(false));
    });
    owner.closing = { result, finish };
    pushMessage(draining ? { kind: "closing", draining: true } : { kind: "closing" });
    return result;
  }

  let flushes = 0;
  function flushFields(timeout: number): Promise<boolean> {
    const owner = connection;
    if (!connected || owner.session === undefined || !owner.features.has(fieldFlushFeature)) return Promise.resolve(true);
    const id = `flush-${++flushes}`;
    const result = new Promise<boolean>(resolve => {
      let stop = () => {};
      const finish = (answered: boolean) => {
        if (!owner.flushes.delete(id)) return;
        stop();
        resolve(answered);
      };
      owner.flushes.set(id, finish);
      stop = timeoutAfter(timeout, () => finish(false));
    });
    pushMessage({ kind: "flush", id });
    return result;
  }

  function commit(view: MockRegisteredView, next: MockState): void {
    view.state = next;
    publish(view);
  }

  // query-collections/1: the member's published state, and its rows in the query's order.
  const queryState = (view: MockRegisteredView, member: string) =>
    view.state[member] as { readonly query: QueryCollectionQuery; readonly total: number | null; readonly version: number };
  function orderedRows(view: MockRegisteredView, member: string): readonly unknown[] {
    const record = view.queries.get(member)!;
    const state = queryState(view, member);
    if (record.ordered?.version !== state.version)
      record.ordered = { version: state.version, rows: evaluateMockQuery(record.rows, state.query, record.source) };
    return record.ordered.rows;
  }
  // A new version of the member: its query, rows or a refresh. Publishes the state with its new total.
  function bumpQuery(view: MockRegisteredView, member: string, query: QueryCollectionQuery): void {
    const record = view.queries.get(member)!;
    const state = queryState(view, member);
    const version = state.version + 1;
    const rows = evaluateMockQuery(record.rows, query, record.source);
    record.ordered = { version, rows };
    commit(view, { ...view.state, [member]: { query, total: rows.length, version } });
  }
  function registerQuery(view: MockRegisteredView, member: string, source: MockQuerySource, state: Record<string, unknown>): void {
    const query = normalizeQuery(source.query ?? {});
    const record: MockQueryRecord = { source, rows: [...source.rows], loads: [], ordered: undefined, handle: undefined as unknown as MockQueryCollection };
    record.handle = {
      get query() { return queryState(view, member).query; },
      get version() { return queryState(view, member).version; },
      get total() { return orderedRows(view, member).length; },
      get rows() { return record.rows; },
      get loads() { return record.loads; },
      view: () => orderedRows(view, member),
      setRows(rows) {
        record.rows = [...rows];
        bumpQuery(view, member, queryState(view, member).query);
      },
      invalidate() { bumpQuery(view, member, queryState(view, member).query); },
    };
    view.queries.set(member, record);
    if (state[member] === undefined)
      state[member] = { query, total: evaluateMockQuery(record.rows, query, source).length, version: 1 };
  }
  // Waits for a query source's latency.
  const queryLatency = (source: MockQuerySource) => source.latency ? bridge.sleep(source.latency) : Promise.resolve();

  async function queryRequest(view: MockRegisteredView, kind: string, member: string | undefined, message: Record<string, unknown>): Promise<Reply> {
    if (!connection.features.has(queryCollectionsFeature)) return invalidRequest(`${kind} needs the feature ${queryCollectionsFeature}.`);
    const record = member === undefined ? undefined : view.queries.get(member);
    if (member === undefined || !record) return invalidRequest(`${view.route} has no query collection ${String(member)}.`);
    switch (kind) {
      case "query-rows": {
        const start = message["start"];
        const count = message["count"];
        if (!isSafe(start) || !isSafe(count)) return invalidRequest("The query-rows request has no start and count.");
        if (count > 1_000) return failed("rejected", "A query-rows request reads at most 1000 rows.", { reason: "invalid-input" });
        const version = queryState(view, member).version;
        const rows = orderedRows(view, member);
        record.loads.push({ start, count, version });
        await queryLatency(record.source);
        const page = rows.slice(start, start + count);
        return ok({ version, total: rows.length, start, keys: page.map(record.source.key), rows: page });
      }
      case "query-set": {
        let query: QueryCollectionQuery;
        try {
          query = normalizeQuery(message["query"] as never);
          evaluateMockQuery([], query, record.source);
          for (const filter of query.filters)
            if (filter.op === "custom" && !record.source.custom?.[filter.field]) throw new RangeError(`No custom filter '${filter.field}'.`);
        } catch (error) {
          return failed("rejected", `The query of ${member} is not valid: ${error instanceof Error ? error.message : String(error)}`, { reason: "invalid-input" });
        }
        if (JSON.stringify(query) !== JSON.stringify(queryState(view, member).query)) bumpQuery(view, member, query);
        return ok({ revision: view.revision });
      }
      default: {
        const key = message["key"];
        if (typeof key !== "string") return invalidRequest("The query-index request has no key.");
        const version = queryState(view, member).version;
        const index = orderedRows(view, member).findIndex(row => record.source.key(row) === key);
        await queryLatency(record.source);
        return ok({ version, index });
      }
    }
  }

  function collectionOf(view: MockRegisteredView, field: string): MockCollection {
    const key = view.definition.collections?.[field];
    if (!key) throw new RangeError(`The mock View ${view.route} declares no collection ${field}.`);
    const rows = () => {
      const value = view.state[field];
      if (!Array.isArray(value)) throw new TypeError(`The mock View ${view.route} field ${field} is not an array.`);
      return value as unknown[];
    };
    const indexOf = (target: string) => {
      const at = rows().findIndex(item => key(item) === target);
      if (at < 0) throw new RangeError(`The mock collection ${field} has no row with key ${target}.`);
      return at;
    };
    // An edit changes the state and publishes the indexed change instead of a set of the field.
    const edit = (next: unknown[], change: MockCollectionChange) => {
      view.state = { ...view.state, [field]: next };
      view.pending.push(change);
      publish(view);
    };
    return {
      get items() { return rows(); },
      get keys() { return rows().map(key); },
      add(items, index) {
        const added = (Array.isArray(items) ? [...items] : [items]) as unknown[];
        if (added.length === 0) return;
        const next = [...rows()];
        const at = index ?? next.length;
        if (!Number.isSafeInteger(at) || at < 0 || at > next.length) throw new RangeError("The insert index is outside the collection.");
        insertRows(next, at, added);
        const keys = next.map(key);
        if (new Set(keys).size !== keys.length) throw new RangeError(`The mock collection ${field} would contain a duplicate key.`);
        edit(next, { field, kind: "add", index: at, oldIndex: -1, keys: added.map(key), items: added });
      },
      remove(target) {
        const at = indexOf(target);
        const next = [...rows()];
        next.splice(at, 1);
        edit(next, { field, kind: "remove", index: at, oldIndex: at, keys: [target], items: [] });
      },
      replace(target, item) {
        const at = indexOf(target);
        if (key(item) !== target && rows().some(row => key(row) === key(item)))
          throw new RangeError(`The mock collection ${field} would contain a duplicate key.`);
        const next = [...rows()];
        next[at] = item;
        edit(next, { field, kind: "replace", index: at, oldIndex: at, keys: [target], items: [item] });
      },
      move(target, index) {
        const from = indexOf(target);
        const next = [...rows()];
        if (!Number.isSafeInteger(index) || index < 0 || index >= next.length) throw new RangeError("The move index is outside the collection.");
        const [moved] = next.splice(from, 1);
        next.splice(index, 0, moved);
        edit(next, { field, kind: "move", index, oldIndex: from, keys: [target], items: [] });
      },
    };
  }

  /* --------------------------------------------------------------- operations */

  function statusOf(record: OperationRecord | undefined): Record<string, unknown> {
    if (!record) return { kind: "unknown" };
    if (record.kind === "running") return { kind: "running", ...(record.progress === undefined ? {} : { progress: record.progress }) };
    if (record.kind === "expired" || record.kind === "unknown") return { kind: record.kind };
    return {
      kind: record.kind, revision: record.revision ?? record.view.revision,
      ...(record.kind === "failed" ? { error: { kind: "failed", message: record.error?.message ?? "The operation failed.",
        ...(record.error?.detail ? { detail: record.error.detail } : {}) } } : {}),
      ...(record.kind === "succeeded" && record.result !== undefined ? { result: record.result } : {}),
      ...(record.kind === "domain-failed" ? { failure: record.failure } : {}),
      ...(record.stream && record.kind !== "cancelled" ? { stream: true } : {}),
    };
  }

  function notifyWatchers(record: OperationRecord): void {
    if (!record.watchers.has(connection.id)) return;
    pushMessage({ kind: "operation", route: record.view.route, member: record.member, operation: record.operation,
      contract: record.view.contract, status: statusOf(record) });
  }

  const executing = (member: string) => `is${upperFirst(member)}Executing`;

  function settle(record: OperationRecord, kind: Exclude<MockOperationKind, "running">, result?: unknown, error?: OperationRecord["error"]): void {
    if (record.kind !== "running") return;
    const view = record.view;
    record.kind = kind;
    if (kind === "domain-failed") record.failure = result;
    else if (result !== undefined) record.result = result;
    if (error) record.error = error;
    if (kind === "cancelled") record.controller.abort();
    const flag = executing(record.member);
    if (Object.hasOwn(view.state, flag) && view.state[flag] === true &&
      ![...operations.values()].some(other => other !== record && other.view === view && other.member === record.member && other.kind === "running"))
      commit(view, { ...view.state, [flag]: false });
    record.revision = view.revision;
    notifyWatchers(record);
    record.watchers.clear();
  }

  function admit(view: MockRegisteredView, member: string, operation: string, input: unknown, declared?: { readonly failure: unknown }): Reply {
    const key = `${view.contract}\u0000${view.route}\u0000${operation}`;
    const inputJson = canonicalJson(input ?? null);
    const existing = operations.get(key);
    if (existing) {
      // An operation id names one operation: repeating it observes that operation, reusing it for other work conflicts.
      if (existing.member !== member || existing.inputJson !== inputJson)
        return ok({ revision: view.revision, admission: "rejected", reason: "identity-conflict" });
      if (existing.kind === "expired") return ok({ revision: view.revision, admission: "expired" });
      return ok({ revision: view.revision, admission: "duplicate", status: statusOf(existing) });
    }
    const refusal = unavailable(view, member, input);
    if (refusal) return ok({ revision: view.revision, admission: "rejected", reason: refusal.reason });
    const handler = view.definition.operations?.[member];
    const record: OperationRecord = {
      member, operation, key, input, inputJson, view, stream: view.definition.streams?.includes(member) ?? false,
      controller: new AbortController(), items: [], watchers: new Set(), kind: "running", handle: undefined as unknown as MockOperation,
    };
    record.handle = {
      get member() { return record.member; },
      get requestId() { return record.operation; },
      get input() { return record.input; },
      get kind() { return record.kind; },
      get signal() { return record.controller.signal; },
      get items() { return record.items; },
      get progress() { return record.progress; },
      reportProgress(value) {
        if (record.kind !== "running" || typeof value !== "number" || Number.isNaN(value)) return;
        record.progress = Math.min(1, Math.max(0, value));
        notifyWatchers(record);
      },
      succeed: result => settle(record, "succeeded", result),
      fail: (message, detail) => settle(record, "failed", undefined, { message: message ?? "The operation failed.", ...(detail ? { detail } : {}) }),
      failWith: failure => settle(record, "domain-failed", failure),
      cancel: () => settle(record, "cancelled"),
      expire: () => {
        if (record.kind === "running") throw new TypeError(`The operation ${member} is running; only a finished operation expires.`);
        if (record.kind === "expired" || record.kind === "unknown") return;
        record.kind = "expired";
        delete record.result;
        delete record.failure;
        delete record.error;
        record.items.length = 0;
      },
      forget: () => {
        if (record.kind === "unknown") return;
        if (record.kind === "running") settle(record, "unknown");
        else record.kind = "unknown";
        record.controller.abort();
        if (operations.get(key) === record) operations.delete(key);
      },
      emit: (...items) => {
        if (!record.stream) throw new TypeError(`The operation ${member} is not a stream.`);
        if (record.kind !== "running") throw new TypeError(`The operation ${member} has finished.`);
        record.items.push(...items);
      },
    };
    operations.set(key, record);
    const flag = executing(member);
    // The admission reply follows the publication of the command's execution state.
    if (Object.hasOwn(view.state, flag) && view.state[flag] !== true) commit(view, { ...view.state, [flag]: true });
    if (declared) settle(record, "domain-failed", declared.failure);
    else if (handler !== "manual") {
      const command = view.definition.commands?.[member];
      void (async () => {
        try {
          let outcome: MockOperationOutcome | void = undefined;
          if (handler) outcome = await handler(view.state, record.input, record.handle);
          else if (command) {
            const patch = await command(view.state, record.input);
            outcome = isRecord(patch) ? { state: patch } : undefined;
          }
          if (record.kind !== "running") return;
          if (outcome?.state) commit(view, { ...view.state, ...outcome.state });
          settle(record, "succeeded", outcome?.result);
        } catch (error) {
          // A declared failure is classified by its type, also after a cancel request.
          const declaredFailure = mockFailureOf(error);
          if (declaredFailure) { settle(record, "domain-failed", declaredFailure.failure); return; }
          const failure = failureFromError(error);
          // Cancellation is cooperative: a handler that stops by throwing after the request ends cancelled.
          const cancelled = failure.kind === "cancelled" || record.controller.signal.aborted;
          settle(record, cancelled ? "cancelled" : "failed", undefined,
            { message: failure.message, ...(failure.detail ? { detail: failure.detail } : {}) });
        }
      })();
    }
    return ok({ revision: view.revision, admission: "accepted", status: statusOf(record) });
  }

  function operationRequest(view: MockRegisteredView, kind: string, message: Record<string, unknown>): Reply {
    const operation = message["operation"];
    const member = message["member"];
    if (typeof operation !== "string" || typeof member !== "string") return invalidRequest("The operation request has no operation or member.");
    const found = operations.get(`${view.contract}\u0000${view.route}\u0000${operation}`);
    // An operation started for another member is unknown to this one.
    const record = found?.member === member && found.kind !== "unknown" ? found : undefined;
    switch (kind) {
      case "status": return ok({ status: statusOf(record) });
      case "watch":
        if (record?.kind === "running") record.watchers.add(connection.id);
        return ok({ status: statusOf(record) });
      case "unwatch":
        record?.watchers.delete(connection.id);
        return ok({ status: statusOf(record) });
      case "cancel": {
        if (!record) return ok({ cancellation: "unknown" });
        if (record.kind === "expired") return ok({ cancellation: "expired" });
        if (record.kind !== "running") return ok({ cancellation: "not-running" });
        // The operation sees the request through its signal and decides how it ends.
        record.controller.abort();
        return ok({ cancellation: "cancellation-requested" });
      }
      default: {
        const cursor = isSafe(message["cursor"]) ? message["cursor"] : 0;
        if (!record || record.kind === "expired") return ok({ page: { kind: record ? "expired" : "unknown", cursor, completed: true, items: [] } });
        return ok({ page: {
          kind: record.kind, cursor: record.items.length, completed: record.kind !== "running",
          items: record.items.map((value, index) => ({ sequence: index + 1, value })).filter(item => item.sequence > cursor),
        } });
      }
    }
  }

  /* ------------------------------------------------------------- interactions */

  function endPresentation(view: MockRegisteredView, presentation: Presentation): void {
    if (view.presentations.get(presentation.id) === presentation) view.presentations.delete(presentation.id);
    for (const request of [...view.requests.values()]) {
      if (request.presentation !== presentation) continue;
      view.requests.delete(request.requestId);
      request.reply.resolve({ kind: "cancelled" });
    }
  }

  function interact(view: MockRegisteredView, name: string, input: unknown, options: MockInteractionOptions = {}): Promise<MockInteractionReply> {
    const presentation = [...view.presentations.values()].find(item => item.connection === connection.id && connected
      && item.handlers.some(handler => handler.name === name));
    if (!presentation || options.signal?.aborted) return Promise.resolve({ kind: presentation ? "cancelled" : "unhandled" });
    const handler = presentation.handlers.find(item => item.name === name)!;
    const request: InteractionRequestRecord = {
      requestId: `interaction-${++interactionSequence}`, name, contract: handler.contract, presentation, reply: deferred<MockInteractionReply>(),
    };
    view.requests.set(request.requestId, request);
    options.signal?.addEventListener("abort", () => {
      if (!view.requests.delete(request.requestId)) return;
      pushMessage({ kind: "interaction-cancelled", route: view.route, presentation: presentation.id, requestId: request.requestId, ownerSequence: 1,
        message: "The interaction was cancelled." });
      request.reply.resolve({ kind: "cancelled" });
    }, { once: true });
    const timeout = options.timeout ?? defaultInteractionTimeout;
    const lifetime = Number.isFinite(timeout) ? timeout : connection.features.has(openEndedInteractionsFeature) ? undefined : maximumInteractionTimeout;
    pushMessage({
      kind: "interaction", route: view.route, presentation: presentation.id, requestId: request.requestId, ownerSequence: 1, name,
      contract: handler.contract, ...(lifetime === undefined ? {} : { expiresAt: new Date(Date.now() + lifetime).toISOString().replace(/\.\d{3}Z$/, "Z") }),
      input,
    });
    return request.reply.promise;
  }

  /* ------------------------------------------------------------- view requests */

  /** A `view-requests` registration, with the outcomes of a producer (specs/application/README.md, "View requests"). */
  function registerRequests(view: MockRegisteredView, message: Record<string, unknown>): Reply {
    const listed = message["requests"];
    const generation = message["generation"];
    if (typeof message["presentation"] !== "string" || !isSafe(generation) || generation === 0 || !Array.isArray(listed) || listed.length > 64
      || listed.some(item => !isRecord(item) || typeof item["name"] !== "string" || item["name"].length === 0 || typeof item["contract"] !== "string"))
      return invalidRequest("The view-requests request is invalid.");
    const requests = listed as Presentation["requests"];
    const presentation = view.presentations.get(message["presentation"]);
    if (!presentation || presentation.connection !== connection.id) return ok({ registration: "ignored" });
    const known = view.definition.requests ?? {};
    if (requests.some(request => !Object.hasOwn(known, request.name)
      || known[request.name]!.contract !== undefined && known[request.name]!.contract !== request.contract))
      return ok({ registration: "unsupported" });
    const identities = (items: Presentation["requests"]) => new Set(items.map(item => canonicalJson([item.name, item.contract])));
    const next = identities(requests);
    const current = identities(presentation.requests);
    if (generation < presentation.requestGeneration || generation === presentation.requestGeneration
      && (next.size !== current.size || [...next].some(item => !current.has(item))))
      return ok({ registration: "stale" });
    presentation.requestGeneration = generation;
    presentation.requests = requests.map(request => ({ name: request.name, contract: request.contract }));
    return ok({ registration: "ok" });
  }

  /** The presentations of the route on the connection that registered `name`, with the contract they registered. */
  function requestTargets(view: MockRegisteredView, name: string): { readonly presentation: string; readonly contract: string }[] {
    if (!connected || connection.session === undefined || !connection.features.has(viewRequestsFeature)) return [];
    return [...view.presentations.values()].filter(item => item.connection === connection.id).flatMap(item => {
      const request = item.requests.find(entry => entry.name === name);
      return request ? [{ presentation: item.id, contract: request.contract }] : [];
    });
  }

  /**
   * Raises a view request. Inside `batch` or a command handler it is pushed after their changes are published, so its
   * revision includes them, as a producer publishes what is pending before it pushes the request.
   */
  function raise(view: MockRegisteredView, name: string, input: unknown): number {
    const targets = requestTargets(view, name);
    if (targets.length === 0) return 0;
    if (view.batching || view.running > 0) view.raised.push({ name, input });
    else pushRequest(view, name, input);
    return targets.length;
  }

  function pushRequest(view: MockRegisteredView, name: string, input: unknown): void {
    for (const target of requestTargets(view, name))
      pushMessage({ kind: "view-request", route: view.route, presentation: target.presentation, revision: view.revision, name, contract: target.contract, input });
  }

  /** Pushes the requests raised inside a batch or command handler, once it published its changes. */
  function pushRaised(view: MockRegisteredView): void {
    if (view.batching || view.running > 0) return;
    for (const request of view.raised.splice(0)) pushRequest(view, request.name, request.input);
  }

  /* ------------------------------------------------------------ requests */

  function available(view: MockRegisteredView, member: string, input: unknown): boolean {
    const check = view.definition.can?.[member];
    if (check) return check(view.state, input);
    return view.state[`can${upperFirst(member)}`] !== false;
  }

  /** Why a command cannot run now, as the reason of a rejection, or undefined when it can. */
  function unavailable(view: MockRegisteredView, member: string, input: unknown): { readonly message: string; readonly reason: string } | undefined {
    try { return available(view, member, input) ? undefined : { message: `${member} is unavailable.`, reason: "unavailable" }; }
    catch (error) {
      const failure = failureFromError(error);
      return { message: failure.message, reason: failure.reason ?? "unavailable" };
    }
  }

  function errorReply(view: MockRegisteredView, error: unknown, ran: boolean): Reply {
    const declared = mockFailureOf(error);
    if (declared) return { ok: false, revision: view.revision, error: { kind: "domain-failed", message: (error as Error).message, failure: declared.failure } };
    const failure = failureFromError(error);
    // A request that ran names its revision; a rejected one ran nothing.
    return { ok: false, ...(ran && failure.kind !== "rejected" ? { revision: view.revision } : {}), error: failure };
  }

  async function writeChecked(view: MockRegisteredView, message: Record<string, unknown>, splicing: boolean): Promise<Reply> {
    const field = message["member"] as string;
    if (!view.definition.checkedFields?.includes(field)) return invalidRequest(`${field} is not a checked field.`);
    // text-splice/1: a checked text member's write may carry a splice of the field's value at expectedVersion instead
    // of expectedValue and value.
    const splice = message["splice"];
    const spliced = Object.hasOwn(message, "splice");
    if (typeof message["requestId"] !== "string" || !isSafe(message["expectedVersion"])
      || (spliced ? Object.hasOwn(message, "value") || Object.hasOwn(message, "expectedValue") || !isWriteSplice(splice)
        : !Object.hasOwn(message, "value")))
      return invalidRequest(`${field} has an invalid checked write.`);
    if (spliced && (!splicing || view.definition.texts?.includes(field) !== true))
      return invalidRequest(`${field} is not a checked text member that accepts splices.`);
    const reply = (receipt: Record<string, unknown>) => ok({ revision: view.revision, receipt });
    // A retried request id returns its first receipt, and reusing it for another write, or the same write in the other
    // form, is a conflict.
    const key = `${field}\u0000${message["requestId"]}`;
    const request = isWriteSplice(splice)
      ? canonicalJson(["splice", message["expectedVersion"], splice["length"], splice["index"], splice["delete"], splice["text"]])
      : canonicalJson([message["expectedVersion"], message["expectedValue"], message["value"]]);
    const previous = view.writes.get(key);
    const version = () => view.fieldVersions.get(field) ?? 0;
    if (previous) return reply(previous.request === request ? previous.receipt
      : { kind: "conflict", incoming: { value: view.state[field], version: version() },
        message: "The request identity was already used with a different checked write." });
    const retain = (receipt: Record<string, unknown>) => { view.writes.set(key, { request, receipt }); return reply(receipt); };
    if (message["expectedVersion"] !== version() || (!spliced && !sameJson(message["expectedValue"], view.state[field])))
      return retain({ kind: "conflict", incoming: { value: view.state[field], version: version() }, message: "The field baseline no longer matches." });
    let value = message["value"];
    if (isWriteSplice(splice)) {
      // The base is the field's current value; a splice that does not fit it writes and retains nothing.
      try { value = applySplice(view.state[field], splice); }
      catch { return failed("rejected", `The splice of ${field} does not fit its value; send the write in full.`, { reason: "splice-base" }); }
    }
    try {
      const patch = await view.definition.set?.[field]?.(view.state, value);
      commit(view, { ...view.state, [field]: value, ...(patch ?? {}) });
    } catch (error) {
      const failure = failureFromError(error);
      // A handler error with kind "committed-with-error" keeps the value, as a setter that ran before its validation failed does.
      if (failure.kind !== "committed-with-error") return retain({ kind: "rejected", message: failure.message });
      commit(view, { ...view.state, [field]: value });
      return retain({ kind: "committed-with-error", snapshot: { value: view.state[field], version: version() }, message: failure.message });
    }
    return retain({ kind: "applied", snapshot: { value: view.state[field], version: version() } });
  }

  function injected(view: MockRegisteredView, kind: string, message: Record<string, unknown>, failure: MockFailure): Reply {
    if (failure.kind === "domain-failed") {
      if (kind === "start")
        return admit(view, message["member"] as string, message["operation"] as string, message["input"], { failure: failure.failure });
      return { ok: false, revision: view.revision, error: { kind: "domain-failed", message: failure.message ?? `${String(message["member"])} failed.`, failure: failure.failure } };
    }
    const text = failure.message ?? `The mock failed ${kind} ${String(message["member"] ?? "")} of ${view.route}.`;
    if (failure.kind === "transport") throw new Error(text);
    if (kind === "start" && failure.kind === "rejected")
      return ok({ revision: view.revision, admission: "rejected", reason: failure.reason ?? "unavailable" });
    return failed(failure.kind, text, { ...(failure.detail ? { detail: failure.detail } : {}), ...(failure.reason === undefined ? {} : { reason: failure.reason }) });
  }

  /** Resolves with whether the connection's hello succeeded, or false after 5 seconds without one. */
  function helloOf(owner: Connection): Promise<boolean> {
    return new Promise<boolean>(resolve => {
      let done = false;
      let stop = () => {};
      const settle = (succeeded: boolean) => {
        if (done) return;
        done = true;
        stop();
        resolve(succeeded);
      };
      owner.held.push(settle);
      const expire = () => {
        const at = owner.held.indexOf(settle);
        if (at >= 0) owner.held.splice(at, 1);
        settle(false);
      };
      if (manual) {
        const task = schedule(now + 5_000, expire);
        stop = () => { const at = tasks.indexOf(task); if (at >= 0) tasks.splice(at, 1); };
      } else {
        const timer = realSetTimeout(expire, 5_000);
        stop = () => clearTimeout(timer);
      }
    });
  }

  const noHello = () => failed("rejected", "The connection has not completed hello.", { reason: "no-hello" });

  /** A hello that failed: the requests that waited for it answer no-hello. */
  function refuseHeld(reply: Reply): Reply {
    for (const resume of connection.held.splice(0)) resume(false);
    return reply;
  }

  async function answer(message: Record<string, unknown>, call: MockCall, session: unknown): Promise<Reply> {
    for (const interceptor of [...interceptors]) {
      const reply = await interceptor(call);
      if (reply === undefined) continue;
      // An intercepted hello ends the wait of the requests sent with it.
      if (call.kind === "hello" && reply["ok"] !== true) refuseHeld(reply as Reply);
      else if (call.kind === "hello" && connection.session === undefined && typeof message["session"] === "string") {
        connection.session = message["session"];
        for (const resume of connection.held.splice(0)) resume(true);
      }
      return reply;
    }
    const kind = call.kind;
    if (kind === "hello") {
      const identity = { protocol: bridgeProtocol, implementation: mockImplementation };
      if (message["protocol"] !== bridgeProtocol) return refuseHeld({ ok: false, ...identity, error: { kind: "failed", reason: "protocol-mismatch",
        message: `The mock implements Views protocol ${String(bridgeProtocol)}, but the client sent protocol ${String(message["protocol"])}.` } });
      const client = message["client"];
      if (connection.session !== undefined || typeof message["session"] !== "string" || !isRecord(client)
        || typeof client["name"] !== "string" || client["name"].length < 1 || client["name"].length > 128
        || typeof client["version"] !== "string" || client["version"].length < 1 || client["version"].length > 64)
        return refuseHeld({ ...invalidRequest("A second or invalid hello."), ...identity });
      const listed = message["features"];
      if (listed !== undefined && (!Array.isArray(listed) || listed.length > 64
        || listed.some(feature => typeof feature !== "string" || feature.length > 64)))
        return refuseHeld({ ...invalidRequest("The hello's features are not an array of at most 64 strings."), ...identity });
      const usesLanguages = (listed as string[] | undefined ?? []).includes(clientLanguagesFeature);
      const languages = message["languages"];
      if (usesLanguages && languages !== undefined && (!Array.isArray(languages) || languages.length > 16
        || languages.some(language => typeof language !== "string")))
        return refuseHeld({ ...invalidRequest("The hello's languages are not an array of at most 16 strings."), ...identity });
      if (closedSessions.has(message["session"])) return refuseHeld({ ...released(), ...identity });
      connection.session = message["session"];
      connection.features = new Set((listed as string[] | undefined ?? []).filter(feature => mockFeatures.includes(feature)));
      if (usesLanguages) {
        const tags: string[] = [];
        // As a producer keeps them: the language tags in BCP 47 case, each once.
        for (const language of (languages as string[] | undefined) ?? []) {
          if (!isClientLanguageTag(language)) continue;
          const tag = canonicalLanguageCase(language);
          if (!tags.includes(tag)) tags.push(tag);
        }
        reportedLanguages = Object.freeze(tags);
      }
      // translation-text/1: a page that connects to a window with a locale is told it.
      if (windowLocale !== null && connection.features.has(translationTextFeature)) pushMessage({ kind: "locale", locale: windowLocale });
      // appearance/1: likewise the window's appearance, every member null while it has none.
      if (connection.features.has(appearanceFeature)) pushMessage(appearancePush(windowAppearance));
      // Requests that waited for the hello are admitted in the order they arrived.
      for (const resume of connection.held.splice(0)) resume(true);
      // blobs/1: the connection's upload grant.
      const grant = connection.features.has(blobsFeature) && uploadLimit !== undefined
        ? { blobs: { upload: "mock:upload", token: `mock-upload-token-${connection.id}`, maximumBytes: uploadLimit } } : {};
      return ok({ ...identity, features: mockFeatures, ...grant,
        ...(connection.features.has(navigationPathFeature) && navigationPath !== undefined ? { navigationPath } : {}) });
    }
    if (connection.session === undefined) return noHello();
    // request-session/1: a request of another page, which names another session or none, never acts for this one.
    if (connection.features.has(requestSessionFeature) && session !== connection.session) return noHello();
    if (kind === "receive") return ok({ messages: [] });
    if (kind === "closing-reply") {
      if (!connection.features.has(presentedFeature)) return invalidRequest("closing-reply needs the feature presented/1.");
      // Without a pending close it changes nothing.
      connection.closing?.finish(true);
      return ok();
    }
    if (kind === "flush-reply") {
      if (!connection.features.has(fieldFlushFeature)) return invalidRequest("flush-reply needs the feature field-flush/1.");
      if (typeof message["id"] !== "string") return invalidRequest("The flush-reply has no id.");
      connection.flushes.get(message["id"])?.(true);
      return ok();
    }
    if (kind === "view-requests" && !connection.features.has(viewRequestsFeature))
      return invalidRequest("view-requests needs the feature view-requests/1.");
    if (kind === "client-error") {
      // client-errors/1: the producer logs the report; the mock records it in clientErrors.
      if (!connection.features.has(clientErrorsFeature) || typeof message["source"] !== "string" || typeof message["message"] !== "string")
        return invalidRequest("client-error needs the feature client-errors/1, a source and a message.");
      clientErrors.push(message as unknown as MockClientError);
      return ok();
    }
    if (kind === "presented" && (!connection.features.has(presentedFeature) || !isSafe(message["revision"])))
      return invalidRequest("presented needs the feature presented/1 and a revision.");
    if (kind === "command" && connection.features.has(presentationEpochFeature) && Object.hasOwn(message, "epoch") && !isSafe(message["epoch"]))
      return invalidRequest("The command's epoch is not a non-negative safe integer.");
    // navigation-path/1: the window's Back and route path; no route.
    if (kind === "navigation") {
      const action = message["action"];
      if (!connection.features.has(navigationPathFeature) || Object.hasOwn(message, "route")
        || !(action === "back" || action === "open" && typeof message["path"] === "string" && message["path"].length <= 2048))
        return invalidRequest("A navigation request needs the feature navigation-path/1, no route, and the action back or open with a path.");
      const handler = options.navigation?.handle;
      if (!handler || action === "open" && navigationPath === undefined)
        return failed("rejected", "The mock window has no navigation.", { reason: "unavailable" });
      const result = await handler(action === "back" ? { action } : { action: "open", path: message["path"] as string });
      if (result.path !== undefined) navigationPath = result.path;
      return ok({ outcome: result.outcome, ...(navigationPath === undefined ? {} : { path: navigationPath }) });
    }
    // region-collections/1: a region request is a request kind only on a connection that uses the feature.
    if (kind === "region" && (typeof message["member"] !== "string" || typeof message["key"] !== "string"
      || (message["action"] !== "select" && message["action"] !== "close") || !connection.features.has(regionCollectionsFeature)))
      return invalidRequest("A region request needs the feature region-collections/1, a member, a key and the action select or close.");
    const route = message["route"];
    if (typeof route !== "string") return invalidRequest("The request has no route.");
    const view = views.get(route);
    if (!view) return released();
    const member = typeof message["member"] === "string" ? message["member"] : undefined;
    const failureIndex = failures.findIndex(item => item.match.route === route && item.match.kind === kind
      && (item.match.member === undefined || item.match.member === member));
    if (failureIndex >= 0) return injected(view, kind, message, failures.splice(failureIndex, 1)[0]!.failure);
    const state = () => ({ revision: view.revision, ...epochOf(view), state: view.state, ...fieldsOf(view) });
    switch (kind) {
      case "open": case "close": {
        const id = message["presentation"];
        if (typeof id !== "string") return invalidRequest("The request has no presentation.");
        const existing = view.presentations.get(id);
        if (kind === "close") {
          if (existing && existing.connection !== connection.id) return ok({ presentation: "ignored" });
          if (existing) endPresentation(view, existing);
          return ok({ presentation: "ok" });
        }
        if (existing && existing.connection !== connection.id) return ok({ ...state(), presentation: "ignored" });
        const handlers = Array.isArray(message["handlers"]) ? message["handlers"] as Presentation["handlers"] : undefined;
        view.presentations.set(id, existing ?? { id, connection: connection.id, handlers: handlers ?? [], generation: 0, requests: [], requestGeneration: 0 });
        // presented/1: a wait that is pending reaches a presentation that opens, after the open reply.
        if (view.presentWaits.size !== 0) afterReply.set(call, () => offerPresent(view));
        return ok({ ...state(), presentation: "ok", ...(handlers === undefined ? {} : { registration: "ok" }) });
      }
      case "snapshot": return ok(state());
      case "set": {
        const splice = message["splice"];
        if (member === undefined || Object.hasOwn(message, "value") === (splice !== undefined) || !isSafe(message["edit"]) || message["edit"] === 0)
          return invalidRequest("The set request is invalid.");
        const handler = view.definition.set?.[member];
        if (!handler && !Object.hasOwn(view.state, member)) return invalidRequest(`${route} has no member ${member}.`);
        const text = view.definition.texts?.includes(member) === true && connection.features.has(textSpliceFeature);
        if (splice !== undefined && (!text || !isRecord(splice))) return invalidRequest(`${route} has no text member ${member} that accepts splices.`);
        const key = `${route}\u0000${member}`;
        if (message["edit"] <= (connection.edits.get(key) ?? 0)) return ok({ revision: view.revision, superseded: true });
        let value = message["value"];
        if (isRecord(splice)) {
          // The base is the connection's latest admitted edit, or the published value at a revision no later
          // publication changed; without it, nothing is admitted and the client sends the value in full.
          const baseEdit = splice["baseEdit"];
          const baseRevision = splice["baseRevision"];
          const base = isSafe(baseEdit) ? (connection.edits.get(key) === baseEdit ? connection.editTexts.get(key) : undefined)
            : isSafe(baseRevision) && baseRevision <= view.revision && baseRevision >= (view.textChanged.get(member) ?? 0) ? view.published[member]
            : undefined;
          try { value = applySplice(base, splice); }
          catch { return failed("rejected", `The base of the splice of ${member} is not the mock's value; send the value.`, { reason: "splice-base" }); }
        }
        connection.edits.set(key, message["edit"]);
        if (text) connection.editTexts.set(key, typeof value === "string" ? value : undefined);
        try {
          const patch = await handler?.(view.state, value);
          commit(view, { ...view.state, [member]: value, ...(patch ?? {}) });
        } catch (error) { return errorReply(view, error, true); }
        return ok({ revision: view.revision });
      }
      case "write":
        if (Object.hasOwn(message, "path"))
          return connection.features.has(fieldPathsFeature) ? writePath(view, message) : invalidRequest("A write with a path needs the feature field-paths/1.");
        return writeChecked(view, message, connection.features.has(textSpliceFeature));
      case "command": case "can": {
        if (member === undefined) return invalidRequest("The request has no member.");
        const handler = view.definition.commands?.[member];
        if (!handler && !view.definition.can?.[member]) return invalidRequest(`${route} has no command ${member}.`);
        const input = message["input"];
        // presentation-epoch/1: a command issued for an earlier epoch, or across a renewal that is still to be
        // published, runs nothing.
        if (kind === "command" && connection.features.has(presentationEpochFeature) && isSafe(message["epoch"])
          && (message["epoch"] !== view.epoch || view.renewing)) {
          publishRenewal(view);
          return ok({ revision: view.revision, superseded: true });
        }
        const refusal = unavailable(view, member, input);
        if (kind === "can") return ok({ value: refusal === undefined });
        if (refusal) return failed("rejected", refusal.message, { reason: refusal.reason });
        view.running++;
        try {
          const patch = await handler?.(view.state, input);
          view.running--;
          if (isRecord(patch)) commit(view, { ...view.state, ...patch });
          else publishRenewal(view);
          pushRaised(view);
        } catch (error) {
          view.running--;
          publishRenewal(view);
          pushRaised(view);
          return errorReply(view, error, true);
        }
        return ok({ revision: view.revision });
      }
      case "region": {
        const action = message["action"] as "select" | "close";
        const key = message["key"] as string;
        const collection = view.definition.regions?.[member!];
        if (!collection) return invalidRequest(`${route} has no region collection ${member!}.`);
        if (action === "close" && !collection.close)
          return failed("rejected", `${member!} does not let the page close a region.`, { reason: "unavailable" });
        const index = regionsOf(view.state[member!]).findIndex(region => region.key === key);
        if (index < 0) return failed("rejected", `${member!} has no region with this key.`, { reason: "unresolved-key" });
        const settled = (result: Awaited<PendingRegionRequest["result"]>) =>
          "error" in result ? errorReply(view, result.error, true) : ok({ revision: view.revision, outcome: result.outcome });
        const pending = view.regionRequests.get(member!);
        // A close of a region whose close is pending joins it, without asking again.
        if (pending && action === "close" && pending.action === "close" && pending.key === key) return settled(await pending.result);
        pending?.supersede();
        const controller = new AbortController();
        let supersede = () => {};
        const superseded = new Promise<"superseded">(resolve => { supersede = () => { controller.abort(); resolve("superseded"); }; });
        const decide = async (): Promise<Awaited<PendingRegionRequest["result"]>> => {
          let decision: MockRegionDecision | void | "superseded";
          try { decision = await Promise.race([collection.decide?.(view.state, { action, key, index, signal: controller.signal }), superseded]); }
          catch (error) { return { error }; }
          finally { if (view.regionRequests.get(member!) === entry) view.regionRequests.delete(member!); }
          if (decision === "superseded") return { outcome: { kind: "Superseded", rejection: null, arrival: "None" } };
          const outcome: RegionOutcome = decision?.outcome ?? { kind: "Committed", rejection: null, arrival: "None" };
          const next = { ...view.state, ...(decision?.state ?? {}) };
          if (outcome.kind === "Committed") next[member!] = regionCommitted(next[member!], action, key);
          commit(view, next);
          return { outcome };
        };
        const entry: PendingRegionRequest = { action, key, supersede: () => supersede(), result: Promise.resolve().then(decide) };
        view.regionRequests.set(member!, entry);
        return settled(await entry.result);
      }
      case "presented": {
        const reported = message["revision"] as number;
        for (const wait of [...view.presentWaits]) if (reported >= wait.revision) wait.finish(true);
        return ok();
      }
      case "start":
        if (member === undefined || typeof message["operation"] !== "string") return invalidRequest("The start request is invalid.");
        return admit(view, member, message["operation"], message["input"]);
      case "status": case "watch": case "unwatch": case "cancel": case "stream":
        return operationRequest(view, kind, message);
      case "interactions": {
        const presentation = typeof message["presentation"] === "string" ? view.presentations.get(message["presentation"]) : undefined;
        if (!presentation || presentation.connection !== connection.id) return ok({ registration: "ignored" });
        const generation = isSafe(message["generation"]) ? message["generation"] : -1;
        if (generation < presentation.generation) return ok({ registration: "stale" });
        presentation.generation = generation;
        presentation.handlers = Array.isArray(message["handlers"]) ? message["handlers"] as Presentation["handlers"] : [];
        // Requests of handlers that are gone end.
        for (const request of [...view.requests.values()])
          if (request.presentation === presentation && !presentation.handlers.some(handler => handler.name === request.name)) {
            view.requests.delete(request.requestId);
            request.reply.resolve({ kind: "cancelled" });
          }
        return ok({ registration: "ok" });
      }
      case "view-requests": return registerRequests(view, message);
      case "query-rows": case "query-set": case "query-index":
        return queryRequest(view, kind, member, message);
      case "interaction-reply": {
        const request = typeof message["requestId"] === "string" ? view.requests.get(message["requestId"]) : undefined;
        if (!request || request.presentation.id !== message["presentation"]) return ok({ result: "stale" });
        view.requests.delete(request.requestId);
        const outcome = message["outcome"];
        request.reply.resolve(outcome === "answered" ? { kind: "answered", output: message["output"] }
          : outcome === "failed" ? { kind: "failed" } : { kind: "cancelled" });
        return ok({ result: "ok" });
      }
      default: return invalidRequest(`The request kind ${kind} is unknown.`);
    }
  }

  // Requests that change state are admitted one at a time, as a window's turns: each runs once the previous one
  // has answered. Reads, operation observation and interaction replies are not held, so a command that waits for
  // an interaction can receive its reply. Region requests are not held either: a later one joins or supersedes the
  // pending one of its collection.
  let turn: Promise<unknown> = Promise.resolve();
  const turnKinds = new Set(["set", "write", "command", "start"]);
  function admitted(kind: string, run: () => Promise<Reply>): Promise<Reply> {
    if (!turnKinds.has(kind)) return run();
    const next = turn.then(run, run);
    turn = next.catch(() => undefined);
    return next;
  }

  async function flush(): Promise<void> {
    for (let round = 0; round < maximumRounds; round++) {
      for (let task = takeDue(); task; task = takeDue()) task.run();
      await yieldToEventLoop();
      // The states the client produced reach its subscribers without waiting for an animation frame.
      flushNotifications();
      if (!tasks.some(task => task.due <= now)) return;
    }
    throw new Error("The mock Bridge did not become idle: the client keeps requesting or the mock keeps pushing.");
  }

  function notifyConnection(value: boolean): void {
    for (const listener of [...connectionListeners]) listener(value);
  }

  async function receiveUpload(request: HostUploadRequest): Promise<{ readonly status: number; readonly body: string }> {
    const answer = (status: number, value: unknown) => ({ status, body: JSON.stringify(value) });
    const failure = (status: number, reason: string, message: string) =>
      answer(status, { ok: false, error: { kind: reason === "released" ? "released" : reason === "failed" ? "failed" : "rejected", reason, message } });
    const aborted = () => request.signal?.reason ?? new DOMException("The upload was aborted.", "AbortError");
    if (request.signal?.aborted) throw aborted();
    if (!connected || request.token !== `mock-upload-token-${connection.id}` || uploadLimit === undefined)
      return failure(403, "forbidden", "The upload token is not valid for an open connection of this window.");
    const total = request.content.size;
    // One step of the transfer, paced as the mock's replies are: virtual time with manual scheduling, otherwise at
    // once or after the latency.
    const step = () => new Promise<void>((resolve, reject) => {
      const stop = () => reject(aborted());
      if (request.signal?.aborted) { stop(); return; }
      request.signal?.addEventListener("abort", stop, { once: true });
      const done = () => { request.signal?.removeEventListener("abort", stop); resolve(); };
      if (manual) schedule(now + sample(), done);
      else if (latency === undefined) queueMicrotask(done);
      else void realDelay(sample()).then(done);
    });
    await step();
    request.onProgress?.({ loaded: Math.floor(total / 2), total });
    await step();
    if (total > uploadLimit) return failure(413, "too-large", `The upload is larger than the window's limit of ${uploadLimit} bytes.`);
    const next = uploadFailures.shift();
    if (next) return failure(next.status, next.reason ?? (next.status === 413 ? "too-large" : "failed"), next.message ?? "The mock refused the upload.");
    request.onProgress?.({ loaded: total, total });
    // An id of the spec's form (16 to 64 characters).
    const ref: BlobRef = { id: `mock-upload-${String(uploads.length + 1).padStart(8, "0")}`, name: request.name, type: request.type, size: total };
    uploads.push({ ref, content: request.content });
    return answer(201, { ok: true, upload: ref });
  }

  const bridge: MockBridge = {
    calls,
    clientErrors,
    uploads,
    uploadContent: upload => uploads.find(entry => entry.ref.id === (typeof upload === "string" ? upload : upload.id))?.content,
    failNextUpload(failure) { uploadFailures.push(failure); },
    upload: receiveUpload,
    get now() { return now; },
    get pending() { return tasks.length; },
    isConnected: () => connected,
    request(text) {
      let message: Record<string, unknown>;
      try {
        const parsed = JSON.parse(text) as unknown;
        if (!isRecord(parsed)) throw new TypeError("A request is a JSON object.");
        message = parsed;
      } catch (error) { return Promise.reject(error); }
      // The session a request names (request-session/1) is checked against its connection's hello, and is not part of
      // the recorded message, which tests compare with the request they expect.
      const session = message["kind"] === "hello" ? undefined : message["session"];
      if (message["kind"] !== "hello" && "session" in message) {
        const { session: _, ...rest } = message;
        message = rest;
      }
      const call: MockCall = {
        kind: typeof message["kind"] === "string" ? message["kind"] : "",
        ...(typeof message["route"] === "string" ? { route: message["route"] } : {}),
        ...(typeof message["member"] === "string" ? { member: message["member"] } : {}),
        message,
      };
      calls.push(call);
      if (!connected) return Promise.reject(new Error("The mock Bridge is disconnected."));
      const owner = connection;
      return new Promise<string>((resolve, reject) => {
        const drop = (error: Error) => reject(error);
        owner.pending.add(drop);
        const settle = (run: () => void) => toPage(() => { owner.pending.delete(drop); run(); });
        toProducer(() => {
          if (connection !== owner) return;
          const run = () => admitted(call.kind, () => answer(message, call, session)).then(
            reply => { settle(() => resolve(JSON.stringify(reply))); afterReply.get(call)?.(); },
            error => settle(() => reject(error)));
          // A request that arrives before the hello waits for it, up to 5 seconds, and is then admitted in arrival
          // order; a receive never waits.
          if (call.kind === "hello" || call.kind === "receive" || owner.session !== undefined) { run(); return; }
          void helloOf(owner).then(succeeded => {
            if (connection !== owner) return;
            if (succeeded) run();
            else settle(() => resolve(JSON.stringify(noHello())));
          });
        });
      });
    },
    onMessage(listener) {
      messageListeners.add(listener);
      return () => { messageListeners.delete(listener); };
    },
    onConnectionChange(listener) {
      connectionListeners.add(listener);
      listener(connected);
      return () => { connectionListeners.delete(listener); };
    },
    view(route, definition) {
      if (!/^[A-Za-z0-9_-]{1,128}$/.test(route)) throw new RangeError("A mock route has 1 to 128 letters, digits, '_' or '-'.");
      const state = { ...definition.state };
      const view: MockRegisteredView = {
        route, definition, contract: definition.contract ?? `mock.${route}:mock`, fieldVersions: new Map(), pathChanged: new Map(), presentations: new Map(),
        requests: new Map(), writes: new Map(), batching: false, pending: [], state, published: state, revision, textChanged: new Map(),
        // The first state begins the route's first epoch.
        epoch: revision, renewing: false, running: 0, presentWaits: new Set(), raised: [], regionRequests: new Map(), queries: new Map(),
        handle: undefined as unknown as MockView,
      };
      for (const [member, source] of Object.entries(definition.queries ?? {})) registerQuery(view, member, source, state);
      view.published = view.state = { ...state };
      view.handle = {
        route,
        get state() { return view.state; },
        get revision() { return view.revision; },
        update(patch) { commit(view, typeof patch === "function" ? patch(view.state) : { ...view.state, ...patch }); },
        push(message) { pushMessage({ route, ...message }); },
        pushFailure(failure) {
          pushMessage({ kind: "failure", route, revision,
            error: { kind: failure.kind ?? "failed", message: failure.message, ...(failure.detail ? { detail: failure.detail } : {}) } });
        },
        collection: field => collectionOf(view, field),
        query(member) {
          const record = view.queries.get(member);
          if (!record) throw new RangeError(`The mock View ${view.route} declares no query collection ${member}.`);
          return record.handle;
        },
        batch(edit) {
          if (view.batching) { edit(); return; }
          view.batching = true;
          try { edit(); }
          finally {
            view.batching = false;
            publish(view);
            pushRaised(view);
          }
        },
        failNext(match, failure, times = 1) { bridge.failNext({ route, ...match }, failure, times); },
        operations: member => [...operations.values()].filter(item => item.view === view && (member === undefined || item.member === member))
          .map(item => item.handle),
        get interactionHandlers() {
          return [...new Set([...view.presentations.values()].filter(item => item.connection === connection.id)
            .flatMap(item => item.handlers.map(handler => handler.name)))];
        },
        interact: (name, input, options) => interact(view, name, input, options),
        get requestHandlers() {
          return [...new Set([...view.presentations.values()].filter(item => item.connection === connection.id)
            .flatMap(item => item.requests.map(request => request.name)))];
        },
        raise: (name, input) => raise(view, name, input),
        get epoch() { return view.epoch; },
        renew() {
          view.renewing = true;
          publishRenewal(view);
        },
        waitPresented: (timeout = 5_000) => waitPresented(view, timeout),
      };
      views.set(route, view);
      return view.handle;
    },
    intercept(handler) {
      interceptors.add(handler);
      return () => { interceptors.delete(handler); };
    },
    push(message) { pushMessage(message); },
    failNext(match, failure, times = 1) {
      if (!Number.isSafeInteger(times) || times < 1) throw new RangeError("times must be a positive integer.");
      for (let index = 0; index < times; index++) failures.push({ match, failure });
    },
    disconnect() {
      if (!connected) return;
      connected = false;
      const closed = connection;
      if (closed.session !== undefined) closedSessions.add(closed.session);
      for (const view of views.values())
        for (const presentation of [...view.presentations.values()]) if (presentation.connection === closed.id) endPresentation(view, presentation);
      for (const record of operations.values()) record.watchers.delete(closed.id);
      for (const drop of [...closed.pending]) drop(new Error("The mock Bridge is disconnected."));
      closed.closing?.finish(false);
      connection = newConnection(++connectionCount);
      notifyConnection(false);
    },
    reconnect() {
      if (connected) return;
      connected = true;
      notifyConnection(true);
    },
    sleep(milliseconds) {
      if (!Number.isFinite(milliseconds) || milliseconds < 0) throw new RangeError("The delay must be a non-negative number of milliseconds.");
      return new Promise<void>(resolve => { schedule(now + milliseconds, resolve); });
    },
    closeWindow: (timeout = 5_000, options) => closeWindow(timeout, options?.draining === true),
    pushNavigationPath(path, operation) {
      navigationPath = path;
      if (connected && connection.features.has(navigationPathFeature)) pushMessage({ kind: "navigation-path", path, operation });
    },
    flushFields: (timeout = 1_000) => flushFields(timeout),
    setWindowLocale(locale) {
      if (locale !== null && !(typeof locale === "string" && locale.length <= 64 && /^[A-Za-z][A-Za-z0-9]*(?:-[A-Za-z0-9]+)*$/.test(locale)))
        throw new RangeError("The window's locale is a tag such as \"de\" or \"pt-BR\", or null.");
      if (windowLocale === locale) return;
      windowLocale = locale;
      if (connected && connection.session !== undefined && connection.features.has(translationTextFeature))
        pushMessage({ kind: "locale", locale });
    },
    get windowLocale() { return windowLocale; },
    setAppearance(value, options) {
      const next: HostAppearance | null = value === null ? null : Object.freeze({
        colorScheme: value.colorScheme ?? null,
        contrast: value.contrast ?? null,
        reducedMotion: value.reducedMotion ?? null,
        textScale: value.textScale ?? null,
        accentColor: value.accentColor ?? null,
        systemColors: value.systemColors ?? null,
      });
      const decided = next === null ? [] : (["colorScheme", "contrast", "reducedMotion"] as const)
        .filter(member => options?.override?.includes(member) === true && next[member] !== null);
      if (JSON.stringify(next) === JSON.stringify(windowAppearance) && JSON.stringify(decided) === JSON.stringify(windowOverride)) return;
      windowAppearance = next;
      windowOverride = Object.freeze(decided);
      if (connected && connection.session !== undefined && connection.features.has(appearanceFeature)) pushMessage(appearancePush(next));
    },
    get appearance() { return windowAppearance; },
    get clientLanguages() { return reportedLanguages; },
    flush,
    async flushUntil<T>(promise: Promise<T>): Promise<T> {
      let settled = false;
      const observed = promise.then(value => { settled = true; return value; }, error => { settled = true; throw error; });
      void observed.catch(() => undefined);
      await flush();
      if (!settled) throw new Error("The promise did not settle after the mock Bridge became idle. Advance the virtual clock or settle the pending work.");
      return observed;
    },
    async advance(milliseconds) {
      if (!Number.isFinite(milliseconds) || milliseconds < 0) throw new RangeError("The delay must be a non-negative number of milliseconds.");
      const target = now + milliseconds;
      for (;;) {
        await flush();
        const next = tasks.reduce((earliest, task) => Math.min(earliest, task.due), Number.POSITIVE_INFINITY);
        if (next > target) break;
        now = Math.max(now, next);
      }
      now = target;
      await flush();
    },
  };
  internals.set(bridge, { registered: route => views.get(route)?.handle, contract: route => views.get(route)?.contract });
  return bridge;
}

/** @internal What the typed mocks (mock-typed.ts) read of a mock Bridge. Not part of the public API. */
export interface MockBridgeInternals {
  readonly registered: (route: string) => MockView | undefined;
  readonly contract: (route: string) => string | undefined;
}

const internals = new WeakMap<MockBridge, MockBridgeInternals>();
/** @internal Used by the typed mocks (mock-typed.ts). */
export function mockBridgeInternals(bridge: MockBridge): MockBridgeInternals {
  const value = internals.get(bridge);
  if (!value) throw new TypeError("The value is not a mock Bridge from createMockBridge().");
  return value;
}

/**
 * Installs a mock as `window.__raxBridge`, so generated clients connect to it
 * instead of waiting for a .NET host. Call it before the first `connect*()`.
 *
 * The clients that framework bindings keep after their component went away (README, "Client lifetime") belong to
 * the Bridge they connected over: installing another Bridge releases them, so the next test's bindings connect to the
 * new mock instead of taking over a client of the previous one.
 */
export function installMockBridge(bridge: MockBridge = createMockBridge()): MockBridge {
  (globalThis as unknown as { __raxBridge?: RaxBridgeClient }).__raxBridge = bridge;
  releaseKeptConnections(globalThis as unknown as Slots, true);
  return bridge;
}

/**
 * Releases at once the clients that framework bindings (`useView`, `injectView`, `createViewController`,
 * `preloadView`) keep for their `keepAlive` period in the current instance (the page's, or that of the
 * `RaxInstance.run` it is called in), and returns how many it released. For a suite that keeps one Bridge across
 * tests: call it after each test, so the next test's bindings connect again instead of taking over a client of the
 * previous one. A suite that installs a new mock Bridge per test does not need it.
 */
export function releaseKeptViews(): number {
  return releaseKeptConnections(currentSlots());
}
