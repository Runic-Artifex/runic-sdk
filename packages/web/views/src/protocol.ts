// Reading the messages of Views protocol 5 (specs/application/README.md, "Message catalogue"). The runtime parses
// each reply and push once here; members a message does not need are ignored, so producers may add members.
import { BridgeError, decodeFailureDetail, type BridgeErrorKind, type BridgeErrorReason } from "./errors.js";
import { hostedRegionPushKinds, invalidHostedRegionPush, type HostedRegionPush } from "./hosted-region-wire.js";
import { bridgeProtocol } from "./version.js";

export type Message = Readonly<Record<string, unknown>>;

/**
 * `presentation-epoch/1` (specs/application/README.md, "Presentation epochs"): `open` and `snapshot` replies and `state` pushes carry the
 * route's epoch, and a `command` may carry the epoch it was issued for; a stale one is `superseded`.
 */
export const presentationEpochFeature = "presentation-epoch/1";
/**
 * request-session/1 (specs/application/README.md, "Request sessions"): every request names the session of its
 * connection's `hello`, so a request of another page never acts for this connection.
 */
export const requestSessionFeature = "request-session/1";
/** `presented/1` (specs/application/README.md, "Presented states and window close"): `present` asks the page to report a painted revision; `closing` a close. */
export const presentedFeature = "presented/1";
/** `view-requests/1` (specs/application/README.md, "View requests"): the producer pushes one-way `view-request`s to presentations that registered handlers. */
export const viewRequestsFeature = "view-requests/1";
/** `client-errors/1` (specs/application/README.md, "Page errors"): the page reports its errors with `client-error` requests. */
export const clientErrorsFeature = "client-errors/1";
/**
 * `query-collections/1` (specs/application/README.md, "Query collections"): a page reads the rows of a query collection
 * for its own range (`query-rows`), changes its query (`query-set`) and finds a key's position (`query-index`).
 */
export const queryCollectionsFeature = "query-collections/1";
/** `field-flush/1` (specs/application/README.md, "Field flush"): `flush` asks the page to write its field drafts before a departure is decided. */
export const fieldFlushFeature = "field-flush/1";
/** `field-paths/1` (specs/application/README.md, "Field paths"): a checked write names a path below its member. */
export const fieldPathsFeature = "field-paths/1";
/**
 * `open-ended-interactions/1` (specs/application/README.md, "Interactions"): an `interaction` push without `expiresAt`
 * has no deadline; its handler runs until it answers or the producer cancels the request.
 */
export const openEndedInteractionsFeature = "open-ended-interactions/1";
/**
 * `view-contract/1` (specs/application/README.md, "Presentations"): an `open` reply names the route's generated
 * contract, `"{ViewModel}:{fingerprint}"`, which the page compares with its own. Only the development build lists it.
 */
export const viewContractFeature = "view-contract/1";

/** A reply as the runtime reads it. Members beyond `ok`, `error`, `revision` and `released` depend on the request. */
export type Reply = Message & {
  readonly ok: boolean;
  readonly error?: ReplyError;
  readonly revision?: number;
  readonly released?: boolean;
};

export interface ReplyError {
  readonly kind: string;
  readonly message: string;
  readonly reason?: string;
  readonly failure?: unknown;
  readonly detail?: unknown;
}

/** A frame change as the runtime reads it; members depend on `kind`. */
export type Change = Message & { readonly field: string; readonly kind: string };

export type Push =
  | Message & { readonly kind: "state"; readonly route: string; readonly revision: number; readonly state: Message; readonly fields?: Message;
    /** presentation-epoch/1; a client without the feature ignores it. */
    readonly epoch?: unknown }
  | Message & { readonly kind: "frame"; readonly route: string; readonly baseRevision: number; readonly revision: number; readonly changes: readonly Change[] }
  | Message & { readonly kind: "failure"; readonly route: string; readonly revision: number; readonly error: ReplyError }
  | Message & { readonly kind: "operation"; readonly route: string; readonly member: string; readonly operation: string; readonly contract: string; readonly status: Message }
  | Message & { readonly kind: "interaction"; readonly route: string; readonly presentation: string; readonly requestId: string; readonly ownerSequence: number;
    /** Absent, with open-ended-interactions/1, for a request without a deadline. */
    readonly name: string; readonly contract: string; readonly expiresAt?: string; readonly input: unknown }
  | Message & { readonly kind: "interaction-cancelled"; readonly route: string; readonly presentation: string; readonly requestId: string;
    readonly ownerSequence: number; readonly message?: string }
  | Message & { readonly kind: "menu-bar"; readonly route: string; readonly state: Message }
  /** view-requests/1: a one-way request for a presentation, handled once the page painted `route` at `revision`. */
  | Message & { readonly kind: "view-request"; readonly route: string; readonly presentation: string; readonly revision: number;
    readonly name: string; readonly contract: string; readonly input: unknown }
  /** presented/1: report `presented` once the page painted `route` at `revision` or later. */
  | Message & { readonly kind: "present"; readonly route: string; readonly revision: number }
  /**
   * presented/1: the application closes the window; the only push without a route, for window-level handlers.
   * `draining: true` (0.19): the window stays visible and connected while its accepted work drains (close drain).
   */
  | Message & { readonly kind: "closing"; readonly route?: undefined; readonly draining?: boolean }
  /** field-flush/1: write the page's field drafts, then answer `flush-reply` with `id`; a window-level push. */
  | Message & { readonly kind: "flush"; readonly id: string; readonly route?: undefined }
  /** translation-text/1: the window's locale, or null when the application sets none; a window-level push. */
  | Message & { readonly kind: "locale"; readonly route?: undefined; readonly locale: string | null }
  /**
   * appearance/1: the window's appearance, the desktop preferences the host read; a window-level push. The client reads
   * each member with `readHostAppearance`, a malformed one as `null`.
   */
  | Message & { readonly kind: "appearance"; readonly route?: undefined }
  /** navigation-path/1: the window's route path changed; a window push. */
  | Message & { readonly kind: "navigation-path"; readonly route?: undefined; readonly path: string | null;
    readonly operation: "push" | "back" | "replace" }
  /** hosted-regions/1: what a region of the page shows; a window push for the connection that declared the region. */
  | HostedRegionPush;

/** The kinds of {@link Push}; a client ignores other kinds. */
export type PushKind = Push["kind"];

export type PushReading =
  | { readonly result: "valid"; readonly push: Push }
  | { readonly result: "ignored" }
  /** `route` and `kind` when the message named them, so a state or frame of an open route can recover. */
  | { readonly result: "invalid"; readonly route?: string; readonly kind?: string; readonly reason: string };

export const isObject = (value: unknown): value is Message =>
  value !== null && typeof value === "object" && !Array.isArray(value);
const isSafe = (value: unknown): value is number => typeof value === "number" && Number.isSafeInteger(value) && value >= 0;
const isString = (value: unknown): value is string => typeof value === "string";
const has = (message: Message, member: string) => Object.hasOwn(message, member);

/** Parses one message: a JSON object. Returns undefined for anything else. */
export function parseMessage(text: unknown): Message | undefined {
  if (typeof text !== "string" || text.length === 0) return undefined;
  try {
    const value = JSON.parse(text) as unknown;
    return isObject(value) ? value : undefined;
  } catch { return undefined; }
}

function validFields(value: unknown): boolean {
  if (value === undefined) return true;
  if (!isObject(value)) return false;
  return Object.values(value).every(field => isObject(field) && isSafe(field["version"]));
}

const terminalKinds = new Set(["succeeded", "failed", "domain-failed", "cancelled"]);

/** Whether an operation status object is well formed (specs/application, "Status"). */
export function validStatus(status: unknown): status is Message & { readonly kind: string } {
  if (!isObject(status) || !isString(status["kind"])) return false;
  if (status["kind"] === "running")
    return status["progress"] === undefined || typeof status["progress"] === "number" && status["progress"] >= 0 && status["progress"] <= 1;
  if (terminalKinds.has(status["kind"])) return isSafe(status["revision"]);
  return true;
}

function validError(value: unknown): value is ReplyError {
  return isObject(value) && isString(value["kind"]) && isString(value["message"]) && (value["reason"] === undefined || isString(value["reason"]));
}

const replyMembers: Readonly<Record<string, (reply: Message) => boolean>> = {
  hello: reply => reply["protocol"] !== bridgeProtocol || isObject(reply["implementation"]) && isString(reply["implementation"]["name"])
    && isString(reply["implementation"]["version"])
    // `release` (since 0.24): the producer's Runic Artifex release, which the runtime compares with its own.
    && (reply["release"] === undefined || isString(reply["release"]))
    && (reply["features"] === undefined || Array.isArray(reply["features"]) && reply["features"].every(isString)),
  open: reply => isSafe(reply["revision"]) && isObject(reply["state"]) && validFields(reply["fields"]) && isString(reply["presentation"]),
  snapshot: reply => isSafe(reply["revision"]) && isObject(reply["state"]) && validFields(reply["fields"]),
  close: () => true,
  set: reply => isSafe(reply["revision"]) && (reply["superseded"] === undefined || typeof reply["superseded"] === "boolean"),
  write: reply => isSafe(reply["revision"]) && isObject(reply["receipt"]),
  command: reply => isSafe(reply["revision"]) && (reply["superseded"] === undefined || typeof reply["superseded"] === "boolean"),
  can: reply => typeof reply["value"] === "boolean",
  // region-collections/1: a region request that settled carries its outcome.
  region: reply => isSafe(reply["revision"]) && isObject(reply["outcome"]) && isString(reply["outcome"]["kind"]),
  start: reply => isSafe(reply["revision"]) && isString(reply["admission"])
    && (reply["admission"] !== "accepted" && reply["admission"] !== "duplicate" || validStatus(reply["status"]))
    && (reply["status"] === undefined || validStatus(reply["status"])),
  status: reply => validStatus(reply["status"]),
  watch: reply => validStatus(reply["status"]),
  unwatch: () => true,
  cancel: reply => isString(reply["cancellation"]),
  stream: reply => isObject(reply["page"]),
  interactions: reply => isString(reply["registration"]),
  "interaction-reply": reply => isString(reply["result"]),
  "view-requests": reply => isString(reply["registration"]),
  receive: reply => Array.isArray(reply["messages"]),
  "menu-bar-watch": reply => isObject(reply["state"]),
  "menu-bar-shortcuts": reply => isObject(reply["state"]),
  "menu-bar-invoke": reply => isString(reply["result"]),
  "menu-bar-unwatch": () => true,
  presented: () => true,
  "closing-reply": () => true,
  // navigation-path/1: the outcome, null when no route matched, and the window's path after the request.
  navigation: reply => (reply["outcome"] === null || isObject(reply["outcome"]) && isString(reply["outcome"]["kind"]))
    && (reply["path"] === undefined || reply["path"] === null || isString(reply["path"])),
  "flush-reply": () => true,
  "query-rows": reply => isSafe(reply["version"]) && (reply["total"] === null || isSafe(reply["total"])) && isSafe(reply["start"])
    && Array.isArray(reply["keys"]) && Array.isArray(reply["rows"]) && reply["keys"].length === reply["rows"].length
    && reply["keys"].every(key => isString(key) && key.length > 0),
  "query-set": reply => isSafe(reply["revision"]),
  "query-index": reply => isSafe(reply["version"]) && Number.isSafeInteger(reply["index"]) && (reply["index"] as number) >= -1,
};

/**
 * Reads the reply to a request of `kind`. Returns undefined for an invalid response: not a JSON object, a failure
 * without a well-formed `error`, or a success without the members its request kind defines.
 */
export function readReply(kind: string, text: unknown): Reply | undefined {
  const reply = parseMessage(text);
  if (!reply || typeof reply["ok"] !== "boolean") return undefined;
  if (reply["revision"] !== undefined && !isSafe(reply["revision"])) return undefined;
  if (reply["released"] !== undefined && typeof reply["released"] !== "boolean") return undefined;
  if (reply["ok"] === false) return validError(reply["error"]) ? reply as Reply : undefined;
  // A call that released its own route replies without the members of its kind.
  if (reply["released"] === true && kind !== "hello") return reply as Reply;
  const members = replyMembers[kind];
  return members === undefined || members(reply) ? reply as Reply : undefined;
}

const changeKinds = new Set(["set", "add", "remove", "replace", "move", "text", "splice"]);

/** Checks a frame's changes against the shape and ordering rules of state-changes.md; returns a reason or undefined. */
function invalidChanges(changes: unknown): string | undefined {
  if (!Array.isArray(changes) || changes.length === 0 || changes.length > 4096) return "The frame has no changes or more than 4,096.";
  const sets = new Set<string>();
  const others = new Set<string>();
  for (const change of changes as unknown[]) {
    if (!isObject(change) || !isString(change["field"]) || !isString(change["kind"])) return "A change is not an object with a field and a kind.";
    const field = change["field"];
    const kind = change["kind"];
    if (!changeKinds.has(kind)) return `The change kind ${kind} is unknown.`;
    if (kind === "set") {
      if (sets.has(field) || others.has(field)) return `The field ${field} has a set and another change.`;
      sets.add(field);
      if (!has(change, "value")) return `The set of ${field} has no value.`;
      if (change["version"] !== undefined && !isSafe(change["version"])) return `The set of ${field} has an invalid version.`;
      continue;
    }
    if (sets.has(field)) return `The field ${field} has a set and another change.`;
    others.add(field);
    if (kind === "text") {
      const { length, trim, text } = change as Record<string, unknown>;
      if (!isSafe(length) || !isSafe(trim) || trim > length || !isString(text)) return `The text change of ${field} is invalid.`;
      continue;
    }
    if (kind === "splice") {
      const { length, index, delete: removed, text, version } = change as Record<string, unknown>;
      if (!isSafe(length) || !isSafe(index) || !isSafe(removed) || index > length || removed > length - index || !isString(text)
        || version !== undefined && !isSafe(version)) return `The splice of ${field} is invalid.`;
      continue;
    }
    const { index, oldIndex, keys, items } = change as Record<string, unknown>;
    if (!isSafe(index) || !Array.isArray(keys) || !Array.isArray(items) || keys.length === 0
      || keys.some(key => !isString(key) || key.length === 0)) return `The ${kind} change of ${field} is invalid.`;
    if (kind === "add" ? oldIndex !== -1 : !isSafe(oldIndex)) return `The ${kind} change of ${field} has an invalid oldIndex.`;
    if ((kind === "remove" || kind === "replace") && oldIndex !== index) return `The ${kind} change of ${field} has an invalid oldIndex.`;
    if ((kind === "add" || kind === "replace") ? items.length !== keys.length : items.length !== 0)
      return `The ${kind} change of ${field} has items that do not match its keys.`;
  }
  return undefined;
}

const pushKinds = new Set(["state", "frame", "failure", "operation", "interaction", "interaction-cancelled", "menu-bar", "present", "closing",
  "view-request", "flush", "locale", "navigation-path", "appearance", ...hostedRegionPushKinds]);

// A locale tag the producer may push: letters, digits and '-', starting with a letter, at most 64 characters.
const localeTag = /^[A-Za-z][A-Za-z0-9]*(?:-[A-Za-z0-9]+)*$/;

/** The epoch of a reply or `state` push, when it carries one that is a safe integer (presentation-epoch/1). */
export function epochOf(message: Message): number | undefined {
  const epoch = message["epoch"];
  return isSafe(epoch) ? epoch : undefined;
}

const offsetDateTime = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/;

/** Reads one push (specs/application, "Publication", "Operations", "Interactions", "View requests"). */
export function readPush(text: unknown): PushReading {
  const push = parseMessage(text);
  if (!push || !isString(push["kind"])) return { result: "invalid", reason: "The push is not a JSON object with a kind." };
  const kind = push["kind"];
  const route = isString(push["route"]) ? push["route"] : undefined;
  const invalid = (reason: string): PushReading => ({ result: "invalid", kind, ...(route === undefined ? {} : { route }), reason });
  if (!pushKinds.has(kind)) return { result: "ignored" };
  // `closing` is about the window: a route it names is ignored, like any member a client does not need.
  if (kind === "closing") return { result: "valid", push: push as Push };
  // navigation-path/1: about the window too.
  if (kind === "navigation-path") {
    const operation = push["operation"];
    if (!(push["path"] === null || isString(push["path"])) || !(operation === "push" || operation === "back" || operation === "replace"))
      return invalid("The navigation-path push is invalid.");
    return { result: "valid", push: { ...push, route: undefined } as Push };
  }
  // appearance/1: about the window; a member of the wrong type or value is read as null, so every push applies.
  if (kind === "appearance") return { result: "valid", push: { ...push, route: undefined } as Push };
  // hosted-regions/1: about a region of the page, which names no route.
  if ((hostedRegionPushKinds as readonly string[]).includes(kind)) {
    const reason = invalidHostedRegionPush(push);
    return reason === undefined ? { result: "valid", push: { ...push, route: undefined } as Push } : { result: "invalid", kind, reason };
  }
  if (kind === "flush") return isString(push["id"]) ? { result: "valid", push: push as Push } : invalid("The flush push has no id.");
  if (kind === "locale") {
    const locale = push["locale"];
    if (locale !== null && !(isString(locale) && locale.length <= 64 && localeTag.test(locale)))
      return { result: "invalid", kind, reason: "The locale push has no locale tag." };
    return { result: "valid", push: { kind: "locale", locale } as Push };
  }
  if (route === undefined) return invalid("The push has no route.");
  switch (kind) {
    case "state":
      if (!isSafe(push["revision"]) || !isObject(push["state"]) || !validFields(push["fields"])) return invalid("The state push is invalid.");
      break;
    case "frame": {
      if (!isSafe(push["baseRevision"]) || !isSafe(push["revision"])) return invalid("The frame's revisions are not safe integers.");
      const reason = invalidChanges(push["changes"]);
      if (reason !== undefined) return invalid(reason);
      break;
    }
    case "failure":
      if (!isSafe(push["revision"]) || !validError(push["error"])) return invalid("The failure push is invalid.");
      break;
    case "operation":
      if (!isString(push["member"]) || !isString(push["operation"]) || !isString(push["contract"]) || !validStatus(push["status"]))
        return invalid("The operation push is invalid.");
      break;
    case "interaction":
      if (!isString(push["presentation"]) || !isString(push["requestId"]) || !isSafe(push["ownerSequence"]) || !isString(push["name"])
        || !isString(push["contract"]) || push["expiresAt"] !== undefined && (!isString(push["expiresAt"]) || !offsetDateTime.test(push["expiresAt"]))
        || !has(push, "input"))
        return invalid("The interaction push is invalid.");
      break;
    case "interaction-cancelled":
      if (!isString(push["presentation"]) || !isString(push["requestId"]) || !isSafe(push["ownerSequence"])
        || push["message"] !== undefined && !isString(push["message"])) return invalid("The interaction cancellation is invalid.");
      break;
    case "menu-bar":
      if (!isObject(push["state"])) return invalid("The menu bar push is invalid.");
      break;
    case "present":
      if (!isSafe(push["revision"])) return invalid("The present push has no revision.");
      break;
    case "view-request":
      if (!isString(push["presentation"]) || !isSafe(push["revision"]) || !isString(push["name"]) || !isString(push["contract"]) || !has(push, "input"))
        return invalid("The view request push is invalid.");
      break;
  }
  return { result: "valid", push: push as Push };
}

// The reply error kinds a client accepts from the wire. `disconnected` is client-only (the Bridge is not
// connected) and a producer never sends it, so like any kind this client does not know it is `failed`.
const replyErrorKinds: readonly string[] = ["rejected", "cancelled", "failed", "released"] satisfies readonly BridgeErrorKind[];

/** The BridgeError of a failed reply. `domain-failed` is `failed` here; callers that declare a failure decode it first. */
export function replyError(error: ReplyError | undefined, route: string | undefined, fallback = "The call failed."): BridgeError {
  const detail = decodeFailureDetail(error?.detail);
  const kind = typeof error?.kind === "string" && replyErrorKinds.includes(error.kind) ? error.kind as BridgeErrorKind : "failed";
  // `reason` is an open vocabulary; an unknown reason is kept as sent.
  const reason = typeof error?.reason === "string" ? error.reason as BridgeErrorReason : undefined;
  const message = kind === "released" && typeof error?.message !== "string" ? "This View was released." : error?.message ?? fallback;
  return new BridgeError(kind, message, {
    ...(route === undefined ? {} : { route }), ...(detail === undefined ? {} : { detail }), ...(reason === undefined ? {} : { reason }),
  });
}

/** A reply that is not a message of the protocol. */
export function invalidResponse(route: string | undefined, cause?: unknown): BridgeError {
  return new BridgeError("failed", "The Bridge returned an invalid response.", {
    ...(route === undefined ? {} : { route }), ...(cause === undefined ? {} : { cause }),
  });
}
