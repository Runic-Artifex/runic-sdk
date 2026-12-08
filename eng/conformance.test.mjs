// Unit tests of the conformance driver (eng/conformance): the status comparison and lint, message writing and
// matching, the generators, the corpus loader and the adapter client. They run no implementation; running a corpus
// against one is `bun run conformance <implementation>`, and its CI gate is a later slice (R6 section 4).
import assert from "node:assert/strict";
import { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, posix, resolve, win32 } from "node:path";
import test from "node:test";
import { createHmac } from "node:crypto";
import { root } from "./run.mjs";
import { Adapter, AdapterError } from "./conformance/core/adapter.ts";
import { names, sameFormat } from "./conformance/core/names.ts";
import { compare, formatStatus, lintStatus, statusFromReceipt } from "./conformance/core/results.ts";
import { createDriver } from "./conformance/core/driver.ts";
import { formatCases as coreFormatCases, slashPath } from "./conformance/core/cases.ts";
import { formatCases, loadViewsCorpus } from "./conformance/views/corpus.ts";
import { Messages, ScenarioFailure, expand, valueEqual } from "./conformance/views/messages.ts";
import { anchorExists, corpora } from "./conformance/cli.ts";
import { runVector } from "./conformance/views/vectors.ts";
import { runScenario } from "./conformance/views/scenarios.ts";
import { loadAssetsCorpus } from "./conformance/assets/corpus.ts";
import { runAssetsVector } from "./conformance/assets/read.ts";
import { loadServerCorpus } from "./conformance/server/corpus.ts";
import { encodeFrame, expandText, runServerCase } from "./conformance/server/run.ts";
import { createServer } from "node:net";
import { loadHostCorpus } from "./conformance/host/corpus.ts";
import { GuestRun, StepFailure, proof } from "./conformance/host/guest.ts";
import { runHostCase } from "./conformance/host/run.ts";
import { PAGE_TRANSPORTS } from "./conformance/host/page-transport.ts";
import { HostRun } from "./conformance/host/host.ts";
import { loadPresentationCorpus } from "./conformance/presentation/corpus.ts";
import { compareObservation, runPresentationCase } from "./conformance/presentation/run.ts";
import { Listener, upgrade } from "./conformance/host/socket.ts";
import { ApplicationRun, applicationEnvironment } from "./conformance/host/application.ts";
import { HttpExchange } from "./conformance/host/http.ts";
import { LoadedPage, PAGE_CLIENTS, bootstrapSecret } from "./conformance/host/page-client.ts";
import { createServer as createHttpServer } from "node:http";
import { createConnection } from "node:net";

const receipt = (results) => ({
  format: names.receipt,
  corpus: { id: "views/4", root: "." },
  implementation: { id: "demo" },
  adapter: { protocol: names.adapterProtocol, command: [] },
  run: { started: "", durationMs: 0 },
  results: Object.fromEntries(Object.entries(results).map(([id, outcome]) => [id, typeof outcome === "string" ? { outcome } : outcome])),
});
const status = (cases, maturity = "stable") => ({
  format: names.status,
  corpus: { id: "views/4" },
  implementation: { id: "demo", roles: ["producer"], maturity },
  cases,
});
const kinds = (findings) => findings.map((f) => `${f.kind} ${f.id}`).sort();

test("compare reports regressions, new cases, stale statuses, mismatches and fixed cases", () => {
  const findings = compare(
    receipt({ a: "fail", b: "pass", c: "pass", d: "excluded", e: "pass", f: "fail", g: "unsupported" }),
    status({
      a: { status: "pass" },
      c: { status: "known-failure", issue: "#1" },
      d: { status: "unsupported", requires: ["x/1"] },
      e: { status: "unsupported", requires: ["x/1"] },
      f: { status: "excluded", reason: "role:client" },
      g: { status: "known-failure", issue: "#1" },
      gone: { status: "pass" },
    }),
    ["a", "b", "c", "d", "e", "f", "g"],
  );
  assert.deepEqual(kinds(findings), [
    "fixed c", "fixed e", "mismatch d", "mismatch f", "mismatch g", "new-case b", "regression a", "stale-status gone",
  ]);
});

test("a deviation may pass or fail, but nothing else", () => {
  const entry = { status: "deviation", deviation: "specs/application/language-mappings.md#date-time-offset" };
  assert.deepEqual(compare(receipt({ a: "pass", b: "fail", c: "unsupported" }), status({ a: entry, b: entry, c: entry }), ["a", "b", "c"]).map((f) => `${f.kind} ${f.id}`), ["mismatch c"]);
});

test("a filtered run checks only the cases it ran", () => {
  const findings = compare(receipt({ a: "pass" }), status({ a: { status: "pass" }, b: { status: "pass" }, gone: { status: "pass" } }), ["a", "b", "c"], true);
  assert.deepEqual(findings, []);
});

test("the lint enforces the status rules of R7 T1-13", () => {
  const problems = lintStatus(
    status({
      a: { status: "known-failure", issue: "#12" },
      b: { status: "known-failure" },
      c: { status: "unsupported" },
      d: { status: "excluded" },
      e: { status: "deviation" },
      f: { status: "deviation", deviation: "specs/application/language-mappings.md#no-such-row" },
      g: { status: "unsupported", issue: "TODO" },
      h: { status: "unsupported", issue: "Runic-Artifex/runic-sdk#1350" },
      i: { status: "deviation", deviation: "specs/application/language-mappings.md#date-time-offset" },
    }),
    anchorExists,
  );
  assert.deepEqual(problems.map((p) => p.split(":")[0]).sort(), ["a", "b", "b", "c", "d", "e", "f", "g"]);
  // A development implementation may carry known failures and TODO issues while it is on a local branch (D075.16).
  assert.deepEqual(lintStatus(status({ a: { status: "known-failure", issue: "TODO" } }, "development")), []);
  assert.match(lintStatus(status({}, "beta")).join(), /maturity/);
});

test("a corpus-level unsupported status has one reason and no cases, and expects every case unsupported or excluded (D089.13)", () => {
  const unsupported = { ...status({}, "development"), corpus: { id: "views/4", unsupported: "no runic-host/1" } };
  assert.deepEqual(lintStatus(unsupported), []);
  assert.match(lintStatus({ ...unsupported, corpus: { id: "views/4", unsupported: " " } }).join(), /one reason/);
  assert.match(lintStatus({ ...unsupported, cases: { a: { status: "pass" } } }).join(), /lists no cases/);
  assert.deepEqual(kinds(compare(receipt({ a: "unsupported", b: "excluded", c: "pass", d: "fail" }), unsupported, ["a", "b", "c", "d"])), ["fixed c", "mismatch d"]);
  // --write-status keeps it while nothing runs, and lists the cases once something does.
  assert.deepEqual(statusFromReceipt(receipt({ a: "unsupported", b: "excluded" }), ["host"], "development", unsupported).corpus, unsupported.corpus);
  const listed = statusFromReceipt(receipt({ a: "pass", b: "unsupported" }), ["host"], "development", unsupported);
  assert.equal(listed.corpus.unsupported, undefined);
  assert.deepEqual(Object.keys(listed.cases), ["a", "b"]);
});

test("--write-status keeps deviations and known failures that still fail", () => {
  const previous = status({
    a: { status: "deviation", deviation: "x.md#a" },
    b: { status: "known-failure", issue: "#5" },
    c: { status: "known-failure", issue: "#5" },
  });
  const written = statusFromReceipt(receipt({ a: "fail", b: "fail", c: "pass", d: "fail", e: { outcome: "unsupported", requires: ["x/1"] } }), ["producer"], "preview", previous);
  assert.deepEqual(written.cases, {
    a: previous.cases.a,
    b: previous.cases.b,
    c: { status: "pass" },
    d: { status: "known-failure", issue: "TODO", reason: "" },
    e: { status: "unsupported", requires: ["x/1"] },
  });
  assert.deepEqual(JSON.parse(formatStatus(written)), written);
});

test("format names accept both spellings (D079.27)", () => {
  assert.ok(sameFormat("runic.conformance-status/1", "rax.conformance-status/1"));  // rax-rename: keep
  assert.ok(!sameFormat("rax.conformance-receipt/1", "rax.conformance-status/1"));
});

test("message matching maps revisions in order and epochs one to one", () => {
  const messages = new Messages({}, async () => null);
  messages.match({ kind: "frame", revision: 1, epoch: 1 }, { kind: "frame", revision: 7, epoch: 40 }, "notes");
  messages.match({ kind: "frame", revision: 2, epoch: 1 }, { kind: "frame", revision: 9, epoch: 40 }, "notes");
  assert.throws(() => messages.match({ revision: 3 }, { revision: 8 }, "notes"), ScenarioFailure);
  assert.throws(() => messages.match({ revision: 1 }, { revision: 8 }, "notes"), ScenarioFailure);
  assert.throws(() => messages.match({ epoch: 2 }, { epoch: 40 }, "notes"), ScenarioFailure);
  // Epochs are per route.
  messages.match({ epoch: 1 }, { epoch: 3 }, "other");
});

test("in an unordered group, revisions first seen on different routes may map in either order", () => {
  const messages = new Messages({}, async () => null);
  messages.match({ revision: 0 }, { revision: 0 }, "notes");
  messages.beginGroup();
  // The producer published the second route's frame first.
  messages.match({ kind: "frame", route: "detail", revision: 2 }, { kind: "frame", route: "detail", revision: 1 }, null);
  messages.match({ kind: "frame", route: "notes", revision: 1 }, { kind: "frame", route: "notes", revision: 2 }, null);
  messages.endGroup();
  messages.match({ revision: 3 }, { revision: 5 }, "notes");
  assert.throws(() => messages.match({ revision: 4 }, { revision: 2 }, "notes"), ScenarioFailure);
  // They still differ, and the same route stays ordered.
  const shared = new Messages({}, async () => null);
  shared.beginGroup();
  shared.match({ kind: "frame", route: "a", revision: 1 }, { kind: "frame", route: "a", revision: 4 }, null);
  assert.throws(() => shared.match({ kind: "frame", route: "b", revision: 2 }, { kind: "frame", route: "b", revision: 4 }, null), ScenarioFailure);
  assert.throws(() => shared.match({ kind: "frame", route: "a", revision: 2 }, { kind: "frame", route: "a", revision: 3 }, null), ScenarioFailure);
});

test("in the client role a wire id binds what the client sends first, and the runner writes the bound value", async () => {
  const ids = { session: { kind: "wire", value: "s-1" }, token: { kind: "provided" } };
  const messages = new Messages(ids, async (name) => (ids[name].kind === "wire" ? ids[name].value : `provided:${name}`), true);
  messages.match({ kind: "hello", session: { $id: "session" } }, { kind: "hello", session: "random" }, null);
  assert.throws(() => messages.match({ session: { $id: "session" } }, { session: "other" }, null), ScenarioFailure);
  assert.equal(await messages.write({ session: { $id: "session" }, token: { $id: "token" } }), '{"session":"random","token":"provided:token"}');
  // The producer role still requires a wire id's value.
  assert.throws(() => new Messages(ids, async () => null).match({ session: { $id: "session" } }, { session: "random" }, null), ScenarioFailure);
});

// A fake client adapter: the client sends `requests` in order, and every call resolves with null.
function fakeClient(requests) {
  const ops = [];
  const queue = [...requests];
  return {
    ops,
    alive: true,
    call: async (op, args) => {
      ops.push([op, args]);
      if (op === "client.nextRequest") {
        const text = queue.shift();
        return { request: text === undefined ? null : { tag: `t${ops.length}`, text: JSON.stringify(text) } };
      }
      if (op === "client.callResult") return { state: "resolved", value: null };
      return {};
    },
  };
}

test("a client scenario checks the client's requests with the session and languages rules and runs its calls", async () => {
  const scenario = {
    id: "demo.client.v1", roles: ["client"], view: "notes", requires: ["held-delivery"],
    ids: { c1: { kind: "connection" }, hello: { kind: "request" }, open: { kind: "request" }, session: { kind: "wire", value: "s-1" }, o: { kind: "call" } },
    steps: [
      { connect: "c1" },
      { send: { kind: "hello", session: { $id: "session" }, features: { $any: "array" } }, id: "hello" },
      { receive: { ok: true }, replyTo: "hello" },
      { mutate: [], role: "producer" },
      { call: { id: "o", op: "open", route: "notes" } },
      { send: { kind: "open", route: "notes" }, id: "open" },
      { receive: { ok: true, revision: 1 }, replyTo: "open" },
      { expect: { call: { id: "o", resolved: null }, model: { title: "ignored" } } },
    ],
  };
  const hello = { kind: "hello", session: "abc", features: ["text-splice/1"], languages: ["en-US"] };
  const pass = fakeClient([hello, { kind: "open", route: "notes", session: "abc" }]);
  assert.deepEqual(await runScenario(pass, scenario, new Set(), { receiveMs: 50 }, new Set(["client"])), { outcome: "pass" });
  assert.deepEqual(pass.ops.map(([op]) => op), [
    "client.begin", "client.connect", "client.nextRequest", "client.deliver", "client.call", "client.nextRequest", "client.deliver",
    "client.callResult", "client.nextRequest", "client.end",
  ]);
  assert.deepEqual(pass.ops[6][1], { conn: "c1", replyTo: "t6", text: '{"ok":true,"revision":1}' });
  // A request that names another session than its hello fails, and so does a request no send step matched.
  const other = await runScenario(fakeClient([hello, { kind: "open", route: "notes", session: "xyz" }]), scenario, new Set(), { receiveMs: 50 }, new Set(["client"]));
  assert.equal(other.outcome, "fail");
  assert.match(other.detail, /session/);
  const extra = await runScenario(fakeClient([hello, { kind: "open", route: "notes" }, { kind: "snapshot", route: "notes" }]), scenario, new Set(), { receiveMs: 50 }, new Set(["client"]));
  assert.equal(extra.outcome, "fail");
  assert.match(extra.detail, /no send step matched/);
  // A requirement of the client itself is the adapter's to list.
  const clock = await runScenario(fakeClient([]), { ...scenario, requires: ["virtual-clock"] }, new Set(), { receiveMs: 50 }, new Set(["client"]));
  assert.equal(clock.outcome, "unsupported");
});

test("a vector case whose requirement the implementation does not list is unsupported, before the adapter is asked", async () => {
  const adapter = { call: async () => { throw new Error("the adapter was asked"); } };
  const item = { id: "messages.requests.region", operation: "read-request", requires: ["region-collections/1"], input: { encoding: "json", value: {} }, expect: { result: "valid" } };
  const outcome = await runVector(adapter, item, new Set(["producer"]), ["producer"], new Set(["text-splice/1"]));
  assert.deepEqual(outcome, { outcome: "unsupported", detail: "requires region-collections/1", requires: ["region-collections/1"] });
  assert.equal((await runVector(adapter, item, new Set(["client"]), ["producer"], new Set())).outcome, "excluded");
});

test("the Assets corpus loads every vector file's cases, and its case list and status file are current", async () => {
  const corpus = resolve(root, "specs/assets/vectors");
  const cases = loadAssetsCorpus(corpus);
  assert.equal(new Set(cases.map((c) => c.id)).size, cases.length);
  assert.deepEqual([...new Set(cases.map((c) => c.set))], ["assets.crafted", "assets.packer"]);
  for (const c of cases) {
    assert.ok(c.id.startsWith(`${c.set}.`) && c.file === `${c.set.slice("assets.".length)}.json`, c.id);
    assert.deepEqual(c.roles, ["reader"]);
  }
  assert.equal(readFileSync(join(corpus, "cases.json"), "utf8"), coreFormatCases(names.cases, "assets/2", cases), "run bun run conformance cases --write");
  const status = JSON.parse(readFileSync(join(corpus, "status/dotnet-assets.json"), "utf8"));
  assert.deepEqual(lintStatus(status, anchorExists), []);
  assert.deepEqual(Object.keys(status.cases), cases.map((c) => c.id));
});

// A fake adapter that answers assets.read with `reply(mode)` and records the calls.
const assetsAdapter = (reply) => {
  const calls = [];
  return { calls, call: async (op, args) => (calls.push(`${op} ${args.mode}`), reply(args.mode)) };
};
const assetRow = { path: "a.txt", mediaType: "text/plain", length: 2, sha256: "ab", entryPoint: true, cacheMode: "Revalidate" };
const validCase = { input: { value: "" }, expect: { result: "valid", assets: [assetRow] } };
const invalidCase = { input: { value: "" }, expect: { result: "invalid", error: "crc-mismatch" } };
const bothModes = new Set(["eager-reading", "lazy-reading"]);

test("an Assets vector runs in every mode the adapter lists and compares what each read and served", async () => {
  const served = (sha256) => () => ({ result: "valid", assets: [{ ...assetRow, served: { length: 2, sha256 } }] });
  const good = assetsAdapter(served("ab"));
  assert.deepEqual(await runAssetsVector(good, validCase, bothModes), { outcome: "pass" });
  assert.deepEqual(good.calls, ["assets.read eager", "assets.read lazy"]);
  // A lazy reader does not check digests, an eager one does.
  const outcome = await runAssetsVector(assetsAdapter(served("cd")), validCase, bothModes);
  assert.equal(outcome.outcome, "fail");
  assert.match(outcome.detail, /^eager: served a.txt with the digest cd/);
  assert.doesNotMatch(outcome.detail, /lazy/);
  const short = await runAssetsVector(assetsAdapter(() => ({ result: "valid", assets: [{ ...assetRow, served: { length: 1, sha256: "ab" } }] })), validCase, new Set(["lazy-reading"]));
  assert.match(short.detail, /^lazy: served 1 bytes of a.txt/);
  const other = await runAssetsVector(assetsAdapter(() => ({ result: "valid", assets: [{ ...assetRow, cacheMode: "Immutable", served: { length: 2, sha256: "ab" } }] })), validCase, bothModes);
  assert.match(other.detail, /reported .*Immutable.*expected .*Revalidate/);
  // expectLazy replaces expect in lazy reading.
  const lazyValid = { ...invalidCase, expectLazy: validCase.expect };
  const modes = assetsAdapter((mode) => (mode === "eager" ? { result: "invalid", stage: "read" } : served("zz")()));
  assert.deepEqual(await runAssetsVector(modes, lazyValid, bothModes), { outcome: "pass" });
  // With neither mode the case is unsupported, before the adapter is asked.
  const none = assetsAdapter(() => { throw new Error("the adapter was asked"); });
  assert.equal((await runAssetsVector(none, validCase, new Set(["error-codes"]))).outcome, "unsupported");
});

test("an invalid Assets vector compares codes only for an implementation with error-codes", async () => {
  const run = (reply, supports = bothModes) => runAssetsVector(assetsAdapter(() => reply), invalidCase, supports);
  assert.deepEqual(await run({ result: "invalid", stage: "read" }), { outcome: "pass" });
  assert.deepEqual(await run({ result: "invalid", stage: "read", error: "zip-invalid" }), { outcome: "pass" });
  assert.match((await run({ result: "invalid", stage: "read", error: "zip-invalid" }, new Set([...bothModes, "error-codes"]))).detail, /zip-invalid.*expected crc-mismatch/);
  assert.deepEqual(await run({ result: "invalid", stage: "read", error: "crc-mismatch" }, new Set([...bothModes, "error-codes"])), { outcome: "pass" });
  assert.match((await run({ result: "invalid", stage: "read", error: "unmapped:InvalidOperationException" })).detail, /unmapped/);
  assert.match((await run({ result: "valid", assets: [] })).detail, /accepted, expected crc-mismatch/);
  // An eager read checks every rule before it returns; a lazy one may fail when it opens an asset.
  const late = await run({ result: "invalid", stage: "open" });
  assert.match(late.detail, /^eager: the read returned and an asset then failed to open/);
  assert.doesNotMatch(late.detail, /lazy/);
});

test("message matching compares members exactly, $any by type, and frame changes per field", () => {
  const messages = new Messages({}, async () => null);
  assert.equal(messages.tryMatch({ a: { $any: "string", default: "x" } }, { a: "y" }, null), null);
  assert.match(messages.tryMatch({ a: { $any: "integer" } }, { a: 1.5 }, null), /expected/);
  assert.match(messages.tryMatch({ a: 1 }, { a: 1, b: 2 }, null), /unexpected \[b\]/);
  const frame = (changes) => ({ kind: "frame", changes });
  assert.equal(messages.tryMatch(frame([{ field: "a", v: 1 }, { field: "b", v: 2 }]), frame([{ field: "b", v: 2 }, { field: "a", v: 1 }]), null), null);
  assert.match(messages.tryMatch(frame([{ field: "a", v: 1 }, { field: "a", v: 2 }]), frame([{ field: "a", v: 2 }, { field: "a", v: 1 }]), null), /expected/);
});

test("ids: wire ids are written as declared, provided ids come from the adapter once", async () => {
  let asked = 0;
  const messages = new Messages({ w: { kind: "wire", value: "w-1" }, p: { kind: "provided" }, c: { kind: "connection" } }, async () => (asked++, "p-1"));
  assert.equal(await messages.write({ a: { $id: "w" }, b: { $id: "p" }, c: { $id: "p" }, d: { $json: "[1]" } }), '{"a":"w-1","b":"p-1","c":"p-1","d":[1]}');
  assert.equal(asked, 1);
  await assert.rejects(messages.write({ a: { $id: "c" } }), ScenarioFailure);
  await assert.rejects(messages.write({ a: { $id: "undeclared" } }), ScenarioFailure);
  assert.equal(messages.tryMatch({ a: { $id: "p" } }, { a: "p-2" }, null) !== null, true);
});

test("the generators expand rows and adds", () => {
  assert.deepEqual(expand([{ $rows: [3, 2] }, 9]), [{ id: 3, label: "row 3" }, { id: 4, label: "row 4" }, 9]);
  assert.deepEqual(expand({ changes: [{ $adds: [1, 1, 8] }] }), {
    changes: [{ field: "rows", kind: "add", index: 1, oldIndex: -1, keys: ["1"], items: [{ id: 1, label: "row 1..." }] }],
  });
  assert.ok(valueEqual({ a: [1, { b: 2 }] }, { a: [1, { b: 2 }] }) && !valueEqual({ a: 1 }, { a: 1, b: 1 }));
});

test("the Views corpus loads with unique ids, and its case list is stable", () => {
  const corpus = resolve(root, "specs/application/conformance");
  const cases = loadViewsCorpus(corpus);
  assert.ok(cases.length > 500);
  assert.equal(new Set(cases.map((c) => c.id)).size, cases.length);
  for (const c of cases) assert.match(c.sha256, /^[0-9a-f]{64}$/, c.id);
  // Vector cases have their file's roles; read-request cases carry the file's hello (README "Messages").
  const byId = new Map(cases.map((c) => [c.id, c]));
  assert.deepEqual(cases.find((c) => c.set === "canonical.syntax").roles, ["producer"]);
  assert.deepEqual(byId.get("messages.requests.hello").roles, ["producer"]);
  assert.equal(byId.get("messages.requests.hello").body.hello.kind, "hello");
  assert.deepEqual(cases.find((c) => c.set === "values.integers").roles, ["producer", "client"]);
  assert.deepEqual(cases.find((c) => c.set === "messages.pushes").roles, ["client"]);
  const text = formatCases(names.cases, "views/4", cases);
  assert.equal(text, formatCases(names.cases, "views/4", loadViewsCorpus(corpus)));
  assert.equal(coreFormatCases(names.cases, "views/4", cases), text, "the core writes the Views case list unchanged");
  assert.equal(JSON.parse(text).cases.length, cases.length);
});

test("no read-request case names the list route, at which a window that always has a root View roots it", () => {
  // README "Messages": the fresh window serves no route that a case names.
  const cases = loadViewsCorpus(resolve(root, "specs/application/conformance")).filter((c) => c.body.operation === "read-request");
  assert.ok(cases.length > 50);
  const routes = (value) => typeof value !== "object" || value === null ? []
    : [...(typeof value.route === "string" ? [value.route] : []), ...Object.values(value).flatMap(routes)];
  for (const c of cases) {
    const { encoding, value } = c.body.input;
    let parsed = value;
    // A utf8 input is text, which may or may not be JSON.
    if (encoding !== "json") try { parsed = JSON.parse(value); } catch { parsed = value; }
    assert.ok(!routes(parsed).includes("list") && !/"route"\s*:\s*"list"/.test(JSON.stringify(value)), `${c.id} names the list route`);
  }
});

test("the adapter client speaks JSON lines, reports errors and survives a hang", async () => {
  const dir = mkdtempSync(join(tmpdir(), "rax-conformance-adapter-"));
  try {
    const script = join(dir, "adapter.ts");
    writeFileSync(script, `
      import { createInterface } from "node:readline";
      for await (const line of createInterface({ input: process.stdin })) {
        const { seq, op, args } = JSON.parse(line);
        if (op === "hang") continue;
        if (op === "noise") process.stdout.write("not protocol\\n");
        const reply = op === "describe" ? { seq, ok: { protocol: "${names.adapterProtocol}" } }
          : op === "missing" ? { seq, error: { code: "unsupported", message: "no such op" } }
          : { seq, ok: { echo: args } };
        process.stdout.write(JSON.stringify(reply) + "\\n");
        if (op === "shutdown") break;
      }`);
    const adapter = new Adapter({ command: ["bun", script] });
    assert.equal((await adapter.start()).protocol, names.adapterProtocol);
    assert.deepEqual(await adapter.call("noise", { a: 1 }), { echo: { a: 1 } });
    await assert.rejects(adapter.call("missing", {}), (e) => e instanceof AdapterError && e.code === "unsupported");
    await assert.rejects(adapter.call("hang", {}, 200), (e) => e instanceof AdapterError && e.code === "timeout");
    await Bun.sleep(50);
    assert.equal(adapter.alive, false);
    await adapter.stop();
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

// runic-cli-sdk and runic-translations-sdk vendor eng/conformance/core unchanged (core/README.md, R7 G11).
test("the driver core imports only its own files, node:* and bun", () => {
  const dir = resolve(root, "eng/conformance/core");
  const files = readdirSync(dir).filter((f) => f.endsWith(".ts"));
  assert.ok(files.includes("driver.ts") && files.includes("index.ts"));
  for (const file of files) {
    const text = readFileSync(join(dir, file), "utf8");
    for (const [, specifier] of text.matchAll(/\bfrom\s+["']([^"']+)["']|\bimport\s*\(\s*["']([^"']+)["']/g)) {
      const ok = /^\.\/[\w-]+$/.test(specifier) ? existsSync(join(dir, `${specifier.slice(2)}.ts`)) : specifier === "bun" || specifier.startsWith("node:");
      assert.ok(ok, `${file} imports ${specifier}`);
    }
  }
});

// Case files, cases.json and receipts name paths with `/` on every platform, so a Windows run matches the committed
// case lists and status files.
test("slashPath names a path with / under both path.win32 and path.posix", () => {
  assert.equal(slashPath("C:\\repo", "C:\\repo\\specs\\desktop\\conformance", win32), "specs/desktop/conformance");
  assert.equal(slashPath("C:\\repo\\specs\\host", "C:\\repo\\specs\\host\\scenarios\\handshake\\offer.json", win32), "scenarios/handshake/offer.json");
  assert.equal(slashPath("C:\\repo", "C:\\repo\\artifacts\\conformance\\demo.receipt.json", win32), "artifacts/conformance/demo.receipt.json");
  assert.equal(slashPath("C:\\repo", "C:\\repo", win32), ".");
  assert.equal(slashPath("/repo", "/repo/specs/assets/vectors/cases.json", posix), "specs/assets/vectors/cases.json");
  assert.equal(slashPath("/repo", "/repo", posix), ".");
});

test("every corpus names its case files and sets with /, and no module builds them with node:path's relative", () => {
  for (const [id, corpus] of Object.entries(corpora))
    for (const c of corpus.load(resolve(root, corpus.root))) assert.ok(!c.file.includes("\\") && !c.set.includes("\\"), `${id} ${c.id}: ${c.file} ${c.set}`);
  const dir = resolve(root, "eng/conformance");
  for (const file of readdirSync(dir, { recursive: true }).filter((f) => f.endsWith(".ts"))) {
    const text = readFileSync(join(dir, file), "utf8");
    for (const [, names] of text.matchAll(/import\s*\{([^}]*)\}\s*from\s*["']node:path["']/g))
      assert.ok(!/\brelative\b/.test(names), `${file} imports relative from node:path; use slashPath (core/cases.ts)`);
  }
});

test("a driver without corpus modules runs and reports that it has none", async () => {
  const dir = mkdtempSync(join(tmpdir(), "rax-conformance-empty-"));
  const log = console.log;
  const lines = [];
  console.log = (line) => lines.push(String(line));
  try {
    const driver = createDriver({ root: dir, dir, corpora: {}, command: "bun eng/conformance/cli.ts" });
    assert.equal(await driver.main([]), 0);
    assert.equal(await driver.main(["list"]), 0);
    assert.equal(await driver.main(["cases"]), 0);
    assert.equal(await driver.main(["lint"]), 0);
    assert.equal(await driver.main(["dotnet-commandline"]), 2);
  } finally {
    console.log = log;
    rmSync(dir, { recursive: true, force: true });
  }
  assert.match(lines.join("\n"), /no corpus modules yet/);
  assert.match(lines.join("\n"), /no implementations yet/);
  assert.match(lines.join("\n"), /usage: bun eng\/conformance\/cli\.ts <implementation>/, "the messages name the repository's command");
  assert.match(lines.join("\n"), /unknown implementation dotnet-commandline \(this repository has no corpus modules yet\)/);
});

test("the Desktop server corpus loads, names a stated rule and level for every case, and its case list and status file are current", () => {
  const corpus = resolve(root, "specs/desktop/server");
  const cases = loadServerCorpus(corpus);
  assert.deepEqual([...new Set(cases.map((c) => c.set))], ["server.close", "server.files", "server.frames", "server.handshake", "server.http"]);
  const readme = readFileSync(join(corpus, "README.md"), "utf8");
  for (const c of cases) {
    assert.deepEqual(c.roles, ["server"]);
    assert.ok(readme.includes(`<a id="${c.body.rule}"></a>`), `${c.id}: the README states no rule ${c.body.rule}`);
  }
  assert.equal(readFileSync(join(corpus, "cases.json"), "utf8"), coreFormatCases(names.cases, "desktop-server/1", cases), "run bun run conformance cases --write");
  const level = new Map(cases.map((c) => [c.id, c.body.level]));
  for (const file of readdirSync(join(corpus, "status"))) {
    const status = JSON.parse(readFileSync(join(corpus, "status", file), "utf8"));
    assert.deepEqual(lintStatus(status, anchorExists), [], file);
    assert.deepEqual(Object.keys(status.cases), cases.map((c) => c.id), file);
    for (const [id, entry] of Object.entries(status.cases)) {
      // A MUST is met or tracked as a failure; only a SHOULD or MAY may be an intended difference (README "Requirement levels").
      if (entry.status === "deviation") assert.notEqual(level.get(id), "must", `${file}: ${id} is a must case`);
      if (entry.deviation) assert.match(entry.deviation, /^specs\/desktop\/server\/README\.md#/, `${file}: ${id}`);
    }
  }
});

test("server client frames are masked, use the shortest length unless told otherwise, and can be cut short", () => {
  const hex = (bytes) => Buffer.from(bytes).toString("hex");
  assert.equal(hex(encodeFrame({ opcode: "text", payload: { text: "ab" } })), "8182" + "37fa213d" + hex([0x61 ^ 0x37, 0x62 ^ 0xfa]));
  assert.equal(hex(encodeFrame({ opcode: "binary", mask: false, payload: { text: "x" } })), "820178");
  assert.equal(hex(encodeFrame({ opcode: "binary", fin: false, rsv: 4, mask: false })), "4200");
  assert.equal(hex(encodeFrame({ opcode: "binary", mask: false, lengthForm: "16", payload: { text: "x" } })), "827e000178");
  assert.equal(hex(encodeFrame({ opcode: "binary", mask: false, payload: { repeat: { byte: 0, count: 70000 } } }).subarray(0, 10)), "827f0000000000011170");
  assert.equal(hex(encodeFrame({ opcode: 2, mask: false, lengthForm: "64", length: 2 ** 63 })), "827f8000000000000000");
  assert.equal(hex(encodeFrame({ opcode: "close", mask: false, close: { code: 1002, reason: "x" } })), "880303ea78");
  assert.equal(encodeFrame({ opcode: "binary", payload: { text: "abc" }, truncate: 3 }).length, 3);
  assert.equal(expandText("{authority} {port+1}", { address: "::1", port: 8080 }), "[::1]:8080 8081");
});

// A fake server that answers every connection with `answer`, and a fake adapter that reports it and `events`.
async function fakeServer(answer, events = []) {
  const server = createServer((socket) => socket.once("data", () => socket.end(answer)));
  await new Promise((done) => server.listen(0, "127.0.0.1", done));
  const calls = [];
  const adapter = {
    calls,
    call: async (op) => {
      calls.push(op);
      if (op === "server.start") return { address: "127.0.0.1", port: server.address().port };
      if (op === "server.events") return { events: events.splice(0) };
      return {};
    },
  };
  return { adapter, close: () => server.close() };
}

test("a server case compares the response and the host's events, and fails on a difference", async () => {
  const timing = { receiveMs: 2000 };
  const steps = (body, target) => [
    { connect: "a" },
    { send: "a", request: { target: "/text" } },
    { response: "a", expect: { status: 200, headers: { "x-content-type-options": "nosniff", "x-frame-options": null }, body: { text: body } } },
    { host: "a", expect: [{ type: "request", method: "GET", target }] },
  ];
  const answer = "HTTP/1.1 200 OK\r\nContent-Length: 5\r\nX-Content-Type-Options: nosniff\r\n\r\nhello";
  const request = () => [{ type: "request", conn: "a", method: "GET", target: "/text", websocket: false, headers: [] }];
  let fake = await fakeServer(answer, request());
  assert.deepEqual(await runServerCase(fake.adapter, { steps: steps("hello", "/text") }, new Set(), timing), { outcome: "pass" });
  assert.deepEqual(fake.adapter.calls.at(-1), "server.stop");
  fake.close();
  fake = await fakeServer(answer, request());
  const body = await runServerCase(fake.adapter, { steps: steps("hellp", "/text") }, new Set(), timing);
  assert.equal(body.outcome, "fail");
  assert.match(body.detail, /^step 3 \(response, expect\): HTTP 200 OK: body: "hello", expected "hellp"/);
  fake.close();
  fake = await fakeServer(answer, request());
  const target = await runServerCase(fake.adapter, { steps: steps("hello", "/other") }, new Set(), timing);
  assert.match(target.detail, /^step 4 \(host, expect\): host event 1: .*expected the target "\/other"/);
  fake.close();
  fake = await fakeServer(answer, request());
  const none = await runServerCase(fake.adapter, { steps: [...steps("hello", "/text").slice(0, 3), { host: "a", expect: [] }] }, new Set(), timing);
  assert.match(none.detail, /the host saw request \/text for a, expected nothing/);
  fake.close();
  // A server frame that breaks RFC 6455's rules for servers fails whatever the case expects.
  fake = await fakeServer(Buffer.from("82810000000078", "hex"));
  const masked = await runServerCase(fake.adapter, { steps: [{ connect: "a" }, { send: "a", frames: [{ opcode: "ping" }] }, { frame: "a", expect: {} }] }, new Set(), timing);
  assert.match(masked.detail, /the server masked a frame/);
  fake.close();
  const unsupported = await runServerCase({ call: () => assert.fail("the adapter was asked") }, { requires: ["stop"], steps: [] }, new Set(), timing);
  assert.equal(unsupported.outcome, "unsupported");
});

test("the host protocol corpus loads every scenario, and its case list and status files are current", () => {
  const corpus = resolve(root, "specs/desktop/host-conformance");
  const cases = loadHostCorpus(corpus);
  assert.equal(cases.length, 200);
  for (const c of cases) assert.ok(c.id.startsWith(`${c.set}.`) && c.roles.length === 1, c.id);
  assert.equal(readFileSync(join(corpus, "cases.json"), "utf8"), coreFormatCases(names.cases, "host/1", cases), "run bun run conformance cases --write");
  for (const file of readdirSync(join(corpus, "status"))) {
    const status = JSON.parse(readFileSync(join(corpus, "status", file), "utf8"));
    assert.deepEqual(lintStatus(status, anchorExists), [], file);
    assert.deepEqual(Object.keys(status.cases), cases.map((c) => c.id), file);
    // runic-host/1 is experimental: no implementation of it is stable.
    assert.notEqual(status.implementation.maturity, "stable", file);
  }
});

test("a host protocol scenario of another role is excluded, and one needing an unlisted feature unsupported, before the adapter is asked", async () => {
  const adapter = { call: () => assert.fail("the adapter was asked"), describe: {} };
  const scenario = (roles, requires) => ({ roles, requires, steps: [] });
  assert.deepEqual(await runHostCase(adapter, scenario(["host"], []), new Set(), new Set(["guest"]), { receiveMs: 1 }), { outcome: "excluded", detail: "role:host" });
  // A host's features are describe's hostFeatures when it names them.
  const host = { ...adapter, describe: { hostFeatures: ["menus/1"] } };
  assert.deepEqual((await runHostCase(host, scenario(["host"], ["region/1"]), new Set(["region/1"]), new Set(["host"]), { receiveMs: 1 })).requires, ["region/1"]);
  const unsupported = await runHostCase(adapter, scenario(["guest"], ["region/1", "menus/1"]), new Set(["menus/1"]), new Set(["guest"]), { receiveMs: 1 });
  assert.equal(unsupported.outcome, "unsupported");
  assert.deepEqual(unsupported.requires, ["region/1"]);
});

test("the guest runner matches by JSON value, binds ids once, and computes the proofs of host-protocol.md", () => {
  const run = new GuestRun(null, { ids: { r: { kind: "request" }, w: { kind: "window" }, fixed: { kind: "wire", value: "x" } } }, { receiveMs: 1 });
  run.match({ id: { $id: "w" }, n: { $any: ["integer", "null"] } }, { n: 3, id: "abc" }, "m");
  run.match({ id: { $id: "w" } }, { id: "abc" }, "m");
  assert.throws(() => run.match({ id: { $id: "w" } }, { id: "other" }, "m"), StepFailure);
  assert.throws(() => run.match({ a: 1 }, { a: 1, b: 2 }, "m"), /members/);
  assert.throws(() => run.match({ n: { $any: "integer" } }, { n: 1.5 }, "m"), StepFailure);
  assert.deepEqual(run.resolve({ id: { $id: "r" }, v: { $id: "fixed" }, d: { $any: "string", default: "z" } }), { id: 1, v: "x", d: "z" });
  assert.deepEqual(run.resolve({ id: { $id: "r" } }), { id: 1 });
  // HMAC-SHA256 keyed with the nonce over "<label> <key>", base64url without padding.
  const nonce = new Uint8Array(32).fill(1);
  assert.equal(proof(nonce, "runic-host/1 host", "k"), Buffer.from(createHmac("sha256", nonce).update("runic-host/1 host k").digest()).toString("base64url"));
  assert.equal(proof(nonce, "runic-host/1 host", "k").length, 43);
});

test("the webui-compat page transport admits a page with the bootstrap's token check", () => {
  const sent = [];
  const socket = { sendBinary: (data) => sent.push([...data]) };
  PAGE_TRANSPORTS["webui-compat/52f9e75"].admitFrame(socket, "const TOKEN=16909060;");
  PAGE_TRANSPORTS["webui-compat/52f9e75"].admitComponent(socket);
  assert.deepEqual(sent, [[0xdd, 4, 3, 2, 1, 0, 0, 0xf5, 0], [0xdd, 0, 0, 0, 0, 0, 0, 0xf5, 0]]);
});

test("an application's environment sets each RAX_ variable in both spellings, RAX_ENVIRONMENT also as DOTNET_ENVIRONMENT, and removes the rest", () => {
  const environment = applicationEnvironment({
    RAX_ENVIRONMENT: "Development",
    RAX_APPLICATION_SERVE_ONLY: "1",
    RAX_APPLICATION_VITE_DEV_SERVER: { $devServer: "/" },
    WEBKIT_INSPECTOR_SERVER: "127.0.0.1:9",
  }, (value) => `http://127.0.0.1:5173${value.$devServer}`);
  assert.equal(environment.RAX_ENVIRONMENT, "Development");
  assert.equal(environment.DOTNET_ENVIRONMENT, "Development");
  assert.equal(environment.ASPNETCORE_ENVIRONMENT, null);
  assert.equal(environment.RUNIC_APPLICATION_SERVE_ONLY, "1"); // rax-rename: keep
  assert.equal(environment.RAX_APPLICATION_SERVE_ONLY, "1");
  assert.equal(environment.RUNIC_APPLICATION_VITE_DEV_SERVER, "http://127.0.0.1:5173/"); // rax-rename: keep
  assert.equal(environment.RAX_APPLICATION_DEVELOPMENT_ASSETS, null);
  assert.equal(environment.RUNIC_APPLICATION_CLOSE_AFTER_OPEN, null); // rax-rename: keep
  assert.equal(environment.WEBKIT_INSPECTOR_SERVER, "127.0.0.1:9");
  assert.equal(environment.WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS, null);
});

test("serve-only's native bootstrap names the secret of the page's path, /dir/ and /dir/index.html alike", () => {
  const script = 'const o=["http://127.0.0.1:1"];const s={"/":"' + "a".repeat(32) + '","/app/index.html":"' + "b".repeat(32) + '"};';
  assert.equal(bootstrapSecret(script, "/index.html"), "a".repeat(32));
  assert.equal(bootstrapSecret(script, "/app/"), "b".repeat(32));
  assert.equal(bootstrapSecret(script, "/other/"), undefined);
});

test("the HTTP client reads answers by length and by chunks, and sees whether the host ends the connection after its answer", async () => {
  const server = createHttpServer((request, response) => {
    request.resume();
    if (request.url === "/chunked") {
      response.write("ab");
      response.end("cd");
    } else if (request.url === "/close") {
      response.writeHead(413, { "Content-Type": "application/json", Connection: "close" });
      response.end('{"ok":false}', () => request.socket.destroy());
    } else response.end("plain");
  });
  await new Promise((done) => server.listen(0, "127.0.0.1", done));
  const url = (path) => new URL(path, `http://127.0.0.1:${server.address().port}`);
  try {
    const plain = await HttpExchange.open({ url: url("/"), method: "GET" }, 2000);
    assert.equal(new TextDecoder().decode((await plain.answer(2000)).body), "plain");
    assert.equal(await plain.closesWithin(200), false, "a keep-alive connection stays open");
    plain.destroy();
    const chunked = await HttpExchange.fetch({ url: url("/chunked"), method: "GET" }, 2000);
    assert.equal(new TextDecoder().decode(chunked.body), "abcd");
    const refused = await HttpExchange.open({ url: url("/close"), method: "POST", body: new TextEncoder().encode("x"), contentLength: 1000 }, 2000);
    const answer = await refused.answer(2000);
    assert.deepEqual([answer.status, new TextDecoder().decode(answer.body)], [413, '{"ok":false}']);
    assert.equal(await refused.closesWithin(2000), true);
  } finally {
    server.closeAllConnections();
    server.close();
  }
});

test("the native-bridge page client sends tagged requests, takes the reply of its tag and keeps pushes in order", async () => {
  const listener = await Listener.open();
  try {
    const page = new LoadedPage(new URL(`http://127.0.0.1:${listener.port}/index.html`), "c".repeat(32));
    page.document = page.address;
    const connecting = PAGE_CLIENTS["native-bridge/1"].connect(page, 2000);
    const host = await listener.accept(2000);
    const connection = await connecting;
    const reply = connection.request('{"kind":"hello"}', 2000);
    assert.deepEqual(await host.next(2000), { kind: "text", text: '1 {"kind":"hello"}' });
    host.sendText('p {"kind":"appearance"}');
    host.sendText("r2 not this one");
    host.sendText('r1 {"ok":true}');
    assert.equal(await reply, '{"ok":true}');
    assert.equal(await connection.nextPush(2000), '{"kind":"appearance"}');
    assert.equal(await connection.nextPush(50), undefined);
    connection.close();
  } finally {
    listener.close();
  }
});

// A host in the test's own process for the application role: its "process" serves a page and forwards one path to the
// development server named in its environment, as a host in Development does.
test("the application runner starts the application with its environment, reads its URL line, loads the page and checks a forwarded request", async () => {
  let environment;
  const host = createHttpServer(async (request, response) => {
    request.resume();
    if (request.url === "/") return response.writeHead(302, { Location: "/index.html", "Set-Cookie": "page=1; path=/" }).end();
    if (request.url === "/index.html") return response.end("<!doctype html>");
    if (request.url === "/missing.js" && request.headers.cookie === "page=1") {
      const forwarded = await fetch(new URL("missing.js", environment.RAX_APPLICATION_VITE_DEV_SERVER));
      return response.writeHead(forwarded.status, { "Content-Type": "text/javascript" }).end(await forwarded.text());
    }
    response.writeHead(404).end();
  });
  await new Promise((done) => host.listen(0, "127.0.0.1", done));
  const lines = [`RUNIC_APPLICATION_URL=http://127.0.0.1:${host.address().port}/`]; // rax-rename: keep
  const calls = [];
  const adapter = {
    describe: { pageTransport: "webui-compat/52f9e75" },
    async call(op, args) {
      calls.push(op);
      if (op === "host.app.start") environment = args.environment;
      if (op === "host.app.line") return { line: lines.shift() ?? null };
      if (op === "host.app.output") return { lines: [], errors: [] };
      if (op === "host.app.log") return { records: [] };
      return {};
    },
  };
  const scenario = {
    roles: ["application"],
    arrange: { process: { environment: { RAX_ENVIRONMENT: "Development", RAX_APPLICATION_VITE_DEV_SERVER: { $devServer: "/" } },
      devServer: { "/missing.js": { status: 200, type: "text/javascript", body: "export {};" } } } },
    steps: [
      { start: { application: true } },
      { line: { application: "URL" } },
      { load: "p1" },
      { request: { page: "p1", method: "GET", target: { page: "missing.js" }, answer: { status: 200, body: "export {};", headers: { "content-type": { $prefix: "text/javascript" } } } } },
      { expect: { devServer: [{ method: "GET", target: "/missing.js", headers: { cookie: null } }] } },
      { request: { page: "p1", method: "GET", target: { origin: "/gone" }, answer: { status: 404 } } },
      { expect: { devServer: [] } },
    ],
  };
  try {
    const outcome = await new ApplicationRun(adapter, scenario, { receiveMs: 1000, pageTransport: "webui-compat/52f9e75" }).run();
    assert.deepEqual(outcome, { outcome: "pass" });
    assert.match(environment.DOTNET_ENVIRONMENT, /Development/);
    assert.deepEqual([calls[0], calls.at(-1)], ["host.app.start", "host.app.stop"]);
    lines.push(`RUNIC_APPLICATION_URL=http://127.0.0.1:${host.address().port}/`); // rax-rename: keep
    const failing = { ...scenario, steps: [...scenario.steps.slice(0, 3), { request: { page: "p1", method: "GET", target: { origin: "/gone" }, answer: { status: 200 } } }] };
    const failed = await new ApplicationRun(adapter, failing, { receiveMs: 1000 }).run();
    assert.equal(failed.outcome, "fail");
    assert.match(failed.detail, /status is 404, not 200/);
  } finally {
    host.closeAllConnections();
    host.close();
  }
});

test("the host runner writes new request ids, matches a left-out member as null, and refuses members the scenario does not name", () => {
  const run = new HostRun(null, { ids: { r: { kind: "request" } } }, { receiveMs: 1, guestActivationMs: 0 });
  assert.deepEqual(run.resolve({ id: { $id: "r" } }), { id: 1001 });
  run.match({ id: { $id: "r" }, role: null }, { id: 1001 }, "m");
  assert.throws(() => run.match({ a: 1 }, { a: 1, b: null }, "m"), /members b/);
  assert.throws(() => run.match({ id: { $id: "r" } }, { id: 7 }, "m"), StepFailure);
});

// A host in the test's own process: it starts the relay guest, which here only connects to the relay port, writes the
// offer and reads the channel line, then connects to the driver's channel and sends its hello.
test("the host runner reads the offer from the relay, writes the channel line, accepts the host's connection and checks the start", async () => {
  const nonce = Buffer.alloc(32, 7).toString("base64url");
  let started;
  const adapter = {
    describe: {},
    call: async (op, args) => {
      if (op === "host.host.start") {
        const relay = createConnection({ host: "127.0.0.1", port: args.relayPort });
        relay.write(`RUNIC_HOST_OFFER=${JSON.stringify({ protocols: [1], nonce, host: args.host })}\n`);
        started = new Promise((resolve) => {
          let text = "";
          relay.on("data", async (chunk) => {
            text += chunk;
            const line = /^RUNIC_HOST_CHANNEL=(.*)$/m.exec(text);
            if (!line) return;
            const channel = JSON.parse(line[1]);
            const url = new URL(channel.url);
            const result = await upgrade({ address: url.hostname, port: Number(url.port), target: url.pathname, host: url.host, timeoutMs: 2000 });
            result.socket.sendText(JSON.stringify({ id: 1, kind: "hello", key: channel.key }));
            const reply = JSON.parse((await result.socket.next(2000)).text);
            relay.destroy();
            result.socket.destroy();
            resolve(reply);
          });
        });
        return {};
      }
      if (op === "host.host.wait") {
        const reply = await started;
        return { state: "started", applicationId: reply.guest.applicationId };
      }
      return {};
    },
  };
  const host = { name: "Fake Host", version: "1.0.0" };
  const scenario = {
    ids: { hello: { kind: "request" } },
    arrange: { host },
    steps: [
      { start: { host: true } },
      { offer: { protocols: [1], nonce: { $secret: "nonce" }, host } },
      { line: { channel: { url: { $any: "string" }, key: { $any: "string" }, protocol: 1 } } },
      { accept: "c1" },
      { receive: { id: { $id: "hello" }, kind: "hello", key: { $secret: "key" } }, connection: "c1" },
      { send: { id: { $id: "hello" }, ok: true, guest: { name: "G", version: "1", applicationId: "dev.example.guest" } }, connection: "c1" },
      { expect: { started: true } },
    ],
  };
  assert.deepEqual(await new HostRun(adapter, scenario, { receiveMs: 2000, guestActivationMs: 0 }).run(), { outcome: "pass" });
});

test("the presentation corpus loads its scenarios and vectors, and its case list and status files are current", () => {
  const corpus = resolve(root, "specs/desktop/conformance");
  const cases = loadPresentationCorpus(corpus);
  assert.deepEqual(cases.map((c) => c.kind), [...Array(9).fill("scenario"), ...Array(3).fill("vector")]);
  assert.equal(readFileSync(join(corpus, "cases.json"), "utf8"), coreFormatCases(names.cases, "desktop.presentation/1", cases), "run bun run conformance cases --write");
  for (const file of readdirSync(join(corpus, "status"))) {
    const status = JSON.parse(readFileSync(join(corpus, "status", file), "utf8"));
    assert.deepEqual(lintStatus(status, anchorExists), [], file);
    assert.deepEqual(Object.keys(status.cases), cases.map((c) => c.id), file);
  }
});

test("a presentation scenario matches events in order by type, subject and expected data, and its absent events, states and outcomes exactly", () => {
  const expect = {
    events: [{ type: "request.started", subject: "r" }, { type: "response.committed", subject: "r", data: { status: 200 } }],
    absentEvents: [{ type: "stream.chunkAccepted", subject: "s" }],
    states: [{ subject: "r", state: "succeeded" }],
    outcomes: [],
  };
  const events = [{ type: "request.started", subject: "r" }, { type: "response.committed", subject: "r", data: { status: 200, contentLength: 6 } }];
  assert.equal(compareObservation(expect, { events, states: { r: "succeeded" }, outcomes: [] }), null);
  assert.match(compareObservation(expect, { events: [...events].reverse(), states: { r: "succeeded" }, outcomes: [] }), /event 1/);
  assert.match(compareObservation(expect, { events: [...events, { type: "stream.chunkAccepted", subject: "s" }], states: { r: "succeeded" }, outcomes: [] }), /after the expected events/);
  assert.match(compareObservation(expect, { events, states: { r: "cancelled" }, outcomes: [] }), /r is cancelled/);
  assert.match(compareObservation(expect, { events, states: { r: "succeeded" }, outcomes: [{ subject: "r", terminal: "failed" }] }), /does not expect/);
  assert.match(compareObservation({ ...expect, events: [], absentEvents: [{ type: "x", subject: "y" }] }, { events: [{ type: "x", subject: "y", data: { n: 1 } }], states: { r: "succeeded" }, outcomes: [] }), /after the expected|absent/);
});

test("a presentation outcome is compared by its terminal, category and code, never by the host's message or retryability (D089.8)", () => {
  const expected = { subject: "s", terminal: "failed", category: "authenticationDenied", code: "credential-required" };
  const expect = { events: [], states: [], outcomes: [expected] };
  const observe = (outcome) => compareObservation(expect, { events: [], states: {}, outcomes: [outcome] });
  assert.equal(observe({ ...expected, message: "A host's own words.", retryable: true }), null);
  assert.equal(observe(expected), null);
  assert.equal(compareObservation({ ...expect, outcomes: [{ ...expected, message: ".NET's words.", retryable: false }] }, { events: [], states: {}, outcomes: [{ ...expected, message: "Other words." }] }), null);
  assert.match(observe({ ...expected, code: "credential-invalid", message: "x" }), /the outcome of s is .*credential-invalid/);
  assert.doesNotMatch(observe({ ...expected, code: "credential-invalid", message: "x" }), /"message"/);
  assert.match(observe({ ...expected, category: "originDenied" }), /the outcome of s/);
  assert.match(observe({ ...expected, terminal: "cancelled" }), /the outcome of s/);
  assert.match(compareObservation({ ...expect, outcomes: [{ ...expected, reason: "r" }] }, { events: [], states: {}, outcomes: [expected] }), /the outcome of s/);
});

test("a presentation vector of a profile the adapter does not list is excluded, and a scenario needing an unlisted feature unsupported", async () => {
  const adapter = { call: () => assert.fail("the adapter was asked"), describe: { profiles: [] } };
  assert.deepEqual(await runPresentationCase(adapter, { kind: "vector", body: { profile: "p/1" } }, new Set(), { receiveMs: 1 }), { outcome: "excluded", detail: "profile:p/1" });
  assert.equal((await runPresentationCase(adapter, { kind: "scenario", body: { requires: ["reconnect"] } }, new Set(), { receiveMs: 1 })).outcome, "unsupported");
});
