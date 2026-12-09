import assert from "node:assert/strict";
import { execFile as execFileCallback } from "node:child_process";
import { cp, mkdir, mkdtemp, readFile, readdir, rm, symlink, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { promisify } from "node:util";
import test from "node:test";
import { DevTools } from "@vitejs/devtools";
import { build, createServer } from "vite";
import * as pluginModule from "../dist/index.js";
import { runic, runicDevSessionProxy } from "../dist/index.js";
import { runic as experimentalRunic } from "../dist/experimental.js";
import { scaled } from "../../../../tests/support/timeouts.mjs";

const execFile = promisify(execFileCallback);

test("exposes a real virtual client and bounded diagnostics endpoint", () => {
  const plugin = runic();
  plugin.configResolved({ command: "serve", mode: "development", root: process.cwd(), plugins: [] });
  assert.equal(plugin.resolveId("virtual:runic/client"), "\0virtual:runic/client");
  assert.equal(plugin.load("\0virtual:runic/client"),
    'import "virtual:runic/client-options";\nimport "@runic-artifex/vite-plugin-runic/client";');
  // An application import of the package takes the same module; the virtual module's own import does not.
  assert.equal(plugin.resolveId("@runic-artifex/vite-plugin-runic/client", "/src/hooks.client.ts"), "\0virtual:runic/client");
  assert.equal(plugin.resolveId("@runic-artifex/vite-plugin-runic/client", "\0virtual:runic/client"), undefined);
  assert.equal(plugin.resolveId("@runic-artifex/vite-plugin-runic/client", "/src/hooks.ts", { ssr: true }),
    "\0virtual:runic/client-disabled", "the server never runs the client");
  assert.equal(plugin.load("\0virtual:runic/client-disabled"), "export {};");
  const disabled = runic({ devtools: false });
  disabled.configResolved({ command: "serve", mode: "development", root: process.cwd(), plugins: [] });
  assert.equal(disabled.resolveId("virtual:runic/client"), "\0virtual:runic/client-disabled");
  const built = runic();
  built.configResolved({ command: "build", mode: "production", root: process.cwd(), plugins: [] });
  for (const id of ["virtual:runic/client", "@runic-artifex/vite-plugin-runic/client"]) {
    assert.equal(built.resolveId(id, "/src/main.ts"), "\0virtual:runic/client-disabled", id);
  }

  const handlers = new Map();
  const middleware = [];
  plugin.configureServer({
    ws: {
      on: (event, handler) => handlers.set(event, handler),
      send: () => undefined,
    },
    middlewares: { use: (path, handler) => middleware.push([path, handler]) },
    httpServer: undefined,
  });
  assert.equal(handlers.has("runic:connection"), true);
  assert.equal(handlers.has("runic:diagnostic"), true);
  assert.equal(handlers.has("runic:state"), false, "the page no longer reports a runtime state");  // rax-rename: keep
  // The open action launches the editor itself (sources.ts, launchSourceEditor), so it is mounted at its own path.
  assert.deepEqual(middleware.map(([path]) => typeof path === "function" ? path.name : path),
    ["/__runic/state", "/__runic/diagnostics", "/__runic/sources", "/__runic/handlers", "/__runic/open"]);
  const endpoints = (options) => {
    const paths = [];
    runic(options).configureServer({
      ws: { on: () => undefined, send: () => undefined },
      middlewares: { use: (path) => paths.push(typeof path === "function" ? path.name : path) },
      httpServer: undefined,
    });
    return paths;
  };
  // Without a map /__runic/open still opens what Runic Inspect links to (frontend files, Translations sources).
  assert.deepEqual(endpoints({ sourceMap: false }), ["/__runic/state", "/__runic/diagnostics", "/__runic/handlers", "/__runic/open"],
    "sourceMap: false serves no map; Runic Inspect still opens frontend files and Translations sources");
  assert.deepEqual(endpoints({ sourceMap: false, inspect: false }), ["/__runic/state", "/__runic/diagnostics"],
    "without the map and Runic Inspect, no endpoint");
});

test("injects the Desktop bootstrap while leaving Vite and HMR ownership intact", async () => {
  const root = await fixtureRoot();
  const plugin = runic({
    devtools: false,
    desktop: { bootstrapUrl: "http://127.0.0.1:43123/runic-desktop.js" },
  });
  const server = await createServer({
    root,
    configFile: false,
    logLevel: "silent",
    plugins: [plugin],
    server: { host: "127.0.0.1", port: 0, strictPort: false },
  });
  try {
    await server.listen();
    const html = await fetch(`http://127.0.0.1:${serverPort(server)}/`).then((response) => response.text());
    assert.match(html, /<script src="http:\/\/127\.0\.0\.1:43123\/runic-desktop\.js"><\/script>/);
    assert.match(html, /@vite\/client/);
    assert.ok(html.indexOf("runic-desktop.js") < html.indexOf("@vite/client"));
  } finally {
    await server.close();
    await rm(root, { recursive: true, force: true });
  }

  assert.throws(
    () => runic({ desktop: { bootstrapUrl: "https://user@example.test/runic-desktop.js" } }),
    /desktop\.bootstrapUrl/,
  );
  assert.throws(
    () => runic({ desktop: { bootstrapUrl: "/runic-desktop.js" } }),
    /desktop\.bootstrapUrl/,
  );
});

test("emits relocatable Desktop bootstrap and asset URLs for production", async () => {
  const root = await fixtureRoot();
  try {
    await assert.rejects(
      build({
        root,
        configFile: false,
        logLevel: "silent",
        base: "/",
        plugins: [runic({ devtools: false, desktop: true })],
        build: { outDir: "invalid-dist" },
      }),
      /requires Vite base to be '\.\/'/,
    );
    await assert.rejects(
      build({
        root,
        configFile: false,
        logLevel: "silent",
        plugins: [
          runic({ devtools: false, desktop: true }),
          { name: "invalid-desktop-base", config: () => ({ base: "/later/" }) },
        ],
        build: { outDir: "overridden-dist" },
      }),
      /resolved Vite base to be '\.\/'/,
    );
    await build({
      root,
      configFile: false,
      logLevel: "silent",
      plugins: [runic({ devtools: false, desktop: true })],
      build: { outDir: "dist" },
    });
    const html = await readFile(join(root, "dist", "index.html"), "utf8");
    assert.match(html, /<script src="\.\/runic-desktop\.js"><\/script>/);
    assert.match(html, /(?:src|href)="\.\/assets\//);
    assert.doesNotMatch(html, /(?:src|href)="\/(?:runic-desktop\.js|assets\/)/);

    await build({
      root,
      configFile: false,
      logLevel: "silent",
      plugins: [runic({
        devtools: false,
        desktop: { bootstrapUrl: "http://127.0.0.1:43123/runic-desktop.js" },
      })],
      build: { outDir: "custom-development-url-dist" },
    });
    const customDevelopmentUrlHtml = await readFile(
      join(root, "custom-development-url-dist", "index.html"),
      "utf8",
    );
    assert.match(customDevelopmentUrlHtml, /<script src="\.\/runic-desktop\.js"><\/script>/);
    assert.match(customDevelopmentUrlHtml, /(?:src|href)="\.\/assets\//);
    assert.doesNotMatch(customDevelopmentUrlHtml, /127\.0\.0\.1:43123/);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("builds host scripts from the web root without bundling warnings, also for nested pages", async () => {
  const root = await fixtureRoot();
  const hostScripts = [
    `<script src="webui.js"></script>`,
    `<script src="./runic-desktop-views.js"></script>`,
    `<script src="/runic-cswebui.js"></script>`,
    `<script src="runic-views.js"></script>`,
  ].join("\n");
  // The native hosts' bootstrap (specs/desktop/native-bridge-wire.md) is a route of the origin, in any spelling.
  const page = (title, bootstrap) => `<!doctype html>
<html><head><title>${title}</title>
<script src="${bootstrap}"></script>
${hostScripts}
<script src="unrelated.js"></script>
<script src="lib/_runic/bridge.js"></script>
</head><body><script type="module" src="/src/client-entry.js"></script></body></html>
`;
  await writeFile(join(root, "index.html"), page("Main", "/_runic/bridge.js"), "utf8");
  await mkdir(join(root, "pages", "deep"), { recursive: true });
  await writeFile(join(root, "pages", "settings.html"), page("Settings", "../_runic/bridge.js"), "utf8");
  await writeFile(join(root, "pages", "deep", "about.html"), page("About", "_runic/bridge.js"), "utf8");
  const warnings = [];
  const logger = {
    hasWarned: false,
    info: () => undefined,
    warn: (message) => warnings.push(message),
    warnOnce: (message) => warnings.push(message),
    error: () => undefined,
    clearScreen: () => undefined,
    hasErrorLogged: () => false,
  };
  try {
    await build({
      root,
      configFile: false,
      customLogger: logger,
      plugins: [runic({ devtools: false, desktop: true })],
      build: {
        outDir: "dist",
        rolldownOptions: {
          input: [join(root, "index.html"), join(root, "pages", "settings.html"), join(root, "pages", "deep", "about.html")],
        },
      },
    });
    // Other classic scripts still warn, so the logger sees the build's warnings.
    assert.ok(warnings.some((message) => /unrelated\.js.*can't be bundled/.test(message)), warnings.join("\n"));
    assert.ok(warnings.some((message) => /lib\/_runic\/bridge\.js.*can't be bundled/.test(message)), warnings.join("\n"));
    assert.equal(warnings.some((message) => /(webui|runic-desktop-views|runic-cswebui|runic-views)\.js|"\.{0,2}\/?_runic\/bridge\.js/.test(message)),
      false, warnings.join("\n"));

    for (const [file, prefix] of [["index.html", "./"], ["pages/settings.html", "../"], ["pages/deep/about.html", "../../"]]) {
      const html = await readFile(join(root, "dist", file), "utf8");
      for (const script of ["runic-desktop.js", "webui.js", "runic-desktop-views.js", "runic-cswebui.js", "runic-views.js"]) {
        assert.ok(html.replace(/<script\s+/g, "<script ").includes(`<script src="${prefix}${script}"></script>`), `${file} loads ${prefix}${script}:\n${html}`);
      }
      // The bootstrap stays at the origin's root from every page, also with base './'.
      assert.ok(html.replace(/<script\s+/g, "<script ").includes(`<script src="/_runic/bridge.js"></script>`), `${file} loads /_runic/bridge.js:\n${html}`);
      assert.doesNotMatch(html, /vite-ignore/);
      assert.match(html, /<script src="unrelated\.js"><\/script>/);
      assert.match(html, /<script src="lib\/_runic\/bridge\.js"><\/script>/, "a page's own file of that name is not the bootstrap");
    }
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("serves host scripts from the web root for nested pages", async () => {
  const root = await fixtureRoot();
  await mkdir(join(root, "pages"), { recursive: true });
  await writeFile(join(root, "pages", "settings.html"),
    `<!doctype html><html><head><script src="webui.js"></script><script type="module" src="/src/client-entry.js"></script></head><body></body></html>`,
    "utf8");
  const server = await createServer({
    root,
    configFile: false,
    logLevel: "silent",
    plugins: [runic({ devtools: false, desktop: true })],
    server: { host: "127.0.0.1", port: 0, strictPort: false },
  });
  try {
    await server.listen();
    const html = await fetch(`http://127.0.0.1:${serverPort(server)}/pages/settings.html`).then((response) => response.text());
    assert.match(html, /<script src="\.\.\/webui\.js"><\/script>/);
    assert.match(html, /<script src="\.\.\/runic-desktop\.js"><\/script>/);
  } finally {
    await server.close();
    await rm(root, { recursive: true, force: true });
  }
});

test("serves the native hosts' bootstrap at the origin's root for every page", async () => {
  // A page of the Rust or C++ host (specs/desktop/native-bridge-wire.md, "The bootstrap"). Under `rax dev` the host
  // answers /_runic/bridge.js itself and forwards the page's other requests here, so the page names the route on its
  // own origin, at the root, whatever folder it is in.
  const root = await fixtureRoot();
  const page = (bootstrap) =>
    `<!doctype html><html><head><script src="${bootstrap}"></script><script type="module" src="/src/client-entry.js"></script></head><body></body></html>`;
  await mkdir(join(root, "pages", "deep"), { recursive: true });
  await writeFile(join(root, "native.html"), page("/_runic/bridge.js"), "utf8");
  await writeFile(join(root, "pages", "native.html"), page("../_runic/bridge.js"), "utf8");
  await writeFile(join(root, "pages", "deep", "native.html"), page("./_runic/bridge.js"), "utf8");
  const server = await createServer({
    root,
    configFile: false,
    logLevel: "silent",
    plugins: [runic({ devtools: false })],
    server: { host: "127.0.0.1", port: 0, strictPort: false },
  });
  try {
    await server.listen();
    for (const path of ["/native.html", "/pages/native.html", "/pages/deep/native.html"]) {
      const html = await fetch(`http://127.0.0.1:${serverPort(server)}${path}`).then((response) => response.text());
      assert.match(html, /<script src="\/_runic\/bridge\.js"><\/script>/, `${path}:\n${html}`);
      assert.doesNotMatch(html, /vite-ignore|runic-desktop\.js/, `${path}:\n${html}`);
    }
  } finally {
    await server.close();
    await rm(root, { recursive: true, force: true });
  }
});

test("runs the Vite, HMR, and SSR fixtures without browser-only state", async () => {
  const root = await fixtureRoot();
  const plugin = runic({ devtools: false });
  const server = await createServer({
    root,
    configFile: false,
    logLevel: "silent",
    plugins: [plugin],
    server: { host: "127.0.0.1", port: 0, strictPort: false },
  });
  try {
    await server.listen();
    const client = await fetch(`http://127.0.0.1:${serverPort(server)}/src/client-entry.js`);
    assert.equal(client.status, 200);
    assert.ok((await client.text()).length > 0);

    const virtual = await fetch(
      `http://127.0.0.1:${serverPort(server)}/@id/virtual:runic/client`,
    );
    assert.equal(virtual.status, 200);
    // devtools: false turns the development client off: the virtual module is empty.
    assert.match(await virtual.text(), /^export \{\s*\};?\s*$/m);

    assert.equal((await server.ssrLoadModule("/src/ssr-entry.js")).revision, 1);
    const changed = new Promise((resolve) => server.watcher.once("change", resolve));
    await writeFile(join(root, "src", "hmr-value.js"), "export const revision = 2;\n", "utf8");
    await changed;
    assert.equal(await ssrRevisionAfterUpdate(server), 2);
  } finally {
    await server.close();
    await rm(root, { recursive: true, force: true });
  }
});

test("registers the official Vite DevTools dock, shared state, and command", async () => {
  const plugin = runic({
    contract: { identity: "sample", version: "1", fingerprint: "abc" },
  });
  const docks = [];
  const commands = [];
  const specs = [];
  const view = { stateKey: "runic:test-view" };
  const actions = [];
  await plugin.devtools.setup({
    rpc: {
      sharedState: {
        get: async (_key, options) => ({
          value: () => options.initialValue,
          mutate: () => undefined,
        }),
      },
      register: (definition) => actions.push(definition),
    },
    createJsonRenderer: (spec) => {
      specs.push(spec);
      return { view, updateSpec: (next) => specs.push(next) };
    },
    docks: { register: (dock) => docks.push(dock) },
    commands: { register: (command) => commands.push(command) },
  });
  assert.equal(docks[0].id, "runic:overview");
  assert.equal(docks[0].title, "Runic");
  assert.equal(docks[0].type, "json-render");
  assert.equal(docks[0].view, view);
  assert.equal(commands[0].id, "runic:copy-diagnostic-state");
  // The open buttons' action (sources.test.mjs checks what it opens).
  assert.deepEqual(actions.map((action) => [action.name, action.type]), [["runic:open-in-editor", "action"]]);
  assert.equal(specs[0].elements.heading.props.text, "Runic");
  assert.equal(specs[0].elements.calls.props.title, "Bridge calls");
  assert.deepEqual(specs[0].elements.calls.children, ["calls-none"]);
  assert.equal(specs.length, 1);
});

test("keeps core diagnostics available without the optional dock", async () => {
  const required = runic({ devtools: true });
  assert.throws(() => required.configResolved({ command: "serve", mode: "development", root: process.cwd(), plugins: [] }), /RUNICP007.*DevTools/);
  const plugin = runic();
  const server = await createServer({ configFile: false, logLevel: "silent", plugins: [plugin],
    server: { host: "127.0.0.1", port: 0, strictPort: false } });
  try {
    await server.listen();
    assert.doesNotMatch(plugin.load("\0virtual:runic/client"), /@vitejs\/devtools\/client/);
    const address = server.httpServer.address();
    assert.equal((await fetch(`http://127.0.0.1:${address.port}/__runic/state`)).status, 200);
  } finally { await server.close(); }
});

test("/__runic/state confirms the dotnet runic dev session", async () => {
  const previous = process.env.RUNIC_APPLICATION_DEV_SESSION;
  const session = "0123456789abcdef".repeat(4);
  try {
    for (const [value, expected] of [[session, session], [undefined, null], ["not a session value", null], ["ABCDEF".repeat(8), null]]) {
      if (value === undefined) delete process.env.RUNIC_APPLICATION_DEV_SESSION;
      else process.env.RUNIC_APPLICATION_DEV_SESSION = value;
      const server = await createServer({ configFile: false, logLevel: "silent", plugins: [runic({ devtools: false })],
        server: { host: "127.0.0.1", port: 0, strictPort: false } });
      try {
        await server.listen();
        const base = `http://127.0.0.1:${serverPort(server)}`;
        const state = await fetch(`${base}/__runic/state`);
        assert.equal(state.status, 200);
        assert.equal(state.headers.get("x-runic-dev-session"), expected, String(value));
        await state.arrayBuffer();
        // Only the state endpoint answers with it, not the pages.
        const page = await fetch(`${base}/`);
        assert.equal(page.headers.get("x-runic-dev-session"), null);
        await page.arrayBuffer();
      } finally { await server.close(); }
    }
  } finally {
    if (previous === undefined) delete process.env.RUNIC_APPLICATION_DEV_SESSION;
    else process.env.RUNIC_APPLICATION_DEV_SESSION = previous;
  }
});

test("runicDevSessionProxy confirms the session without runic()", async () => {
  // runicDevSession(), deprecated in 0.14, is gone: runic({ html: false }) answers the session.
  assert.equal("runicDevSession" in pluginModule, false);
  const previous = process.env.RUNIC_APPLICATION_DEV_SESSION;
  const session = "fedcba9876543210".repeat(4);
  try {
    process.env.RUNIC_APPLICATION_DEV_SESSION = session;
    // The Angular CLI passes its proxyConfig to Vite as server.proxy and adds no Vite plugins.
    const server = await createServer({ configFile: false, logLevel: "silent", plugins: [],
      server: { host: "127.0.0.1", port: 0, strictPort: false, proxy: runicDevSessionProxy() } });
    try {
      await server.listen();
      const base = `http://127.0.0.1:${serverPort(server)}`;
      for (const path of ["/__runic/state", "/__runic/state?probe=1"]) {
        const state = await fetch(`${base}${path}`);
        assert.equal(state.status, 200, path);
        assert.equal(state.headers.get("x-runic-dev-session"), session, path);
        assert.equal(state.headers.get("cache-control"), "no-store", path);
        await state.arrayBuffer();
      }
      for (const path of ["/", "/__runic/statex"]) {
        const other = await fetch(`${base}${path}`);
        assert.equal(other.headers.get("x-runic-dev-session"), null, path);
        await other.arrayBuffer();
      }
    } finally { await server.close(); }
    // Without dotnet runic dev (or with a value of another shape) the state answers without a session.
    for (const value of [undefined, "not a session value"]) {
      if (value === undefined) delete process.env.RUNIC_APPLICATION_DEV_SESSION;
      else process.env.RUNIC_APPLICATION_DEV_SESSION = value;
      await withProxyServer({}, async (base) => {
        const state = await fetch(`${base}/__runic/state`);
        assert.equal(state.status, 200);
        assert.equal(state.headers.get("x-runic-dev-session"), null);
        assert.deepEqual((await state.json()).timeline, []);
      });
    }
  } finally {
    if (previous === undefined) delete process.env.RUNIC_APPLICATION_DEV_SESSION;
    else process.env.RUNIC_APPLICATION_DEV_SESSION = previous;
  }
});

test("runicDevSessionProxy keeps the client's diagnostics and prints failures to the terminal", async () => {
  const printed = [];
  const warn = console.warn;
  console.warn = (...values) => printed.push(values.join(" "));
  try {
    await withProxyServer({ maxTimelineEntries: 2 }, async (base) => {
      const post = (message, init = {}) => fetch(`${base}/__runic/diagnostics`, {
        method: "POST",
        headers: { "Content-Type": "application/json", Origin: base, ...init.headers },
        body: typeof message === "string" ? message : JSON.stringify(message),
      });
      const failure = {
        source: "views", kind: "error", label: "editorSave failed", detail: { code: "failed", route: "editorSave" },
        failure: { type: "System.InvalidOperationException", message: "Disk full. password=hunter2\u001b[31m",
          stack: "System.InvalidOperationException: Disk full.\n   at Notes.Editor.Save() in /src/Notes/Editor.cs:line 12" },
      };
      assert.equal((await post({ event: "runic:connection", data: { state: "connected" } })).status, 204);
      assert.equal((await post({ event: "runic:diagnostic", data: failure })).status, 204);
      let state = await fetch(`${base}/__runic/state`).then((response) => response.json());
      assert.equal(state.connection.state, "connected");
      assert.equal(state.timeline.length, 1);
      assert.equal(state.timeline[0].label, "editorSave failed");
      assert.equal("failure" in state.timeline[0], false, "the state endpoint stays path-free");
      assert.equal(printed.length, 1);
      assert.match(printed[0], /^\[runic\] views editorSave failed\n {2}System\.InvalidOperationException: Disk full\. password=\[redacted\]/u);
      assert.match(printed[0], /\n {4}at Notes\.Editor\.Save\(\) in \/src\/Notes\/Editor\.cs:line 12$/u);
      assert.doesNotMatch(printed[0], /hunter2|\u001b/u, "credentials and terminal escapes never reach the terminal");

      // Only same-origin JSON messages of a known event, within the size limit.
      const rejected = [
        [await fetch(`${base}/__runic/diagnostics`), 405],
        [await post({ event: "runic:diagnostic", data: failure }, { headers: { Origin: "http://evil.test" } }), 403],
        [await post({ event: "runic:diagnostic", data: failure }, { headers: { "Sec-Fetch-Site": "cross-site" } }), 403],
        [await post({ event: "runic:diagnostic", data: failure }, { headers: { "Content-Type": "text/plain" } }), 415],
        [await post("{", {}), 400],
        [await post({ event: "runic:state", data: {} }), 400],
        [await post({ event: "runic:diagnostic", data: { ...failure, label: "x".repeat(70_000) } }), 413],
      ];
      for (const [response, status] of rejected) {
        assert.equal(response.status, status);
        await response.arrayBuffer();
      }
      for (const label of ["first", "second", "third"]) {
        await post({ event: "runic:diagnostic", data: { source: "views", kind: "operation", label } });
      }
      state = await fetch(`${base}/__runic/state`).then((response) => response.json());
      assert.deepEqual(state.timeline.map((entry) => entry.label), ["second", "third"], "the timeline is bounded");
    });
  } finally {
    console.warn = warn;
  }
  printed.length = 0;
  await withProxyServer({ printFailures: false }, async (base) => {
    const response = await fetch(`${base}/__runic/diagnostics`, {
      method: "POST", headers: { "Content-Type": "application/json", Origin: base },
      body: JSON.stringify({ event: "runic:diagnostic", data: { source: "views", kind: "error", label: "x failed",
        failure: { type: "Error", message: "quiet" } } }),
    });
    assert.equal(response.status, 204);
  });
  assert.deepEqual(printed, []);
  assert.throws(() => runicDevSessionProxy({ printFailures: "no" }), /printFailures must be true or false/u);
});

test("runic() accepts the client's messages over HTTP, and html: false leaves HTML alone", async () => {
  assert.equal("transformIndexHtml" in runic({ html: false }), false, "SvelteKit warns about any transformIndexHtml");
  assert.equal("transformIndexHtml" in runic(), true);
  assert.throws(() => runic({ html: false, desktop: true }), /desktop requires html: true/u);
  assert.throws(() => runic({ html: "no" }), /html must be true or false/u);
  const root = await fixtureRoot();
  const server = await createServer({ root, configFile: false, logLevel: "silent", plugins: [runic({ html: false })],
    server: { host: "127.0.0.1", port: 0, strictPort: false } });
  try {
    await server.listen();
    const base = `http://127.0.0.1:${serverPort(server)}`;
    const html = await fetch(`${base}/`).then((response) => response.text());
    assert.doesNotMatch(html, /virtual:runic\/client/u, "html: false injects nothing");
    const response = await fetch(`${base}/__runic/diagnostics`, {
      method: "POST", headers: { "Content-Type": "application/json", Origin: base },
      body: JSON.stringify({ event: "runic:diagnostic", data: { source: "views", kind: "operation", label: "Saved" } }),
    });
    assert.equal(response.status, 204);
    const state = await fetch(`${base}/__runic/state`).then((answer) => answer.json());
    assert.deepEqual(state.timeline.map((entry) => entry.label), ["Saved"]);
    // An application import of the package is the virtual client while serving.
    await writeFile(join(root, "src", "hooks-client.js"), 'import "@runic-artifex/vite-plugin-runic/client";\n');
    const served = await fetch(`${base}/src/hooks-client.js`).then((answer) => answer.text());
    assert.match(served, /virtual:runic\/client/u);
  } finally {
    await server.close();
  }
  try {
    // The build replaces the client with an empty module.
    await writeFile(join(root, "index.html"),
      '<!doctype html><html><body><script type="module" src="/src/hooks-client.js"></script></body></html>');
    await build({ root, configFile: false, logLevel: "silent", plugins: [runic({ html: false })],
      build: { outDir: "html-false-dist" } });
    const assets = join(root, "html-false-dist", "assets");
    const output = (await Promise.all((await readdir(assets)).map((name) => readFile(join(assets, name), "utf8")))).join("\n");
    assert.doesNotMatch(output, /runic:diagnostic|__runic|stale-input/u);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

async function withProxyServer(options, run) {
  const server = await createServer({ configFile: false, logLevel: "silent", plugins: [],
    server: { host: "127.0.0.1", port: 0, strictPort: false, proxy: runicDevSessionProxy(options) } });
  try {
    await server.listen();
    await run(`http://127.0.0.1:${serverPort(server)}`);
  } finally { await server.close(); }
}

test("official DevTools registers a live Runic dock under Bun", { timeout: scaled(30_000) }, async () => {
  const root = await fixtureRoot();
  const plugin = runic({ devtools: true, contract: { identity: "bun-dock" } });
  let context;
  const setup = plugin.devtools.setup;
  plugin.devtools.setup = async (value) => { context = value; await setup(value); };
  const server = await createServer({ root, configFile: false, logLevel: "silent",
    plugins: [DevTools({ embeddedVisibility: "normal" }), plugin],
    server: { host: "127.0.0.1", port: 0 } });
  try {
    await server.listen();
    const base = `http://127.0.0.1:${serverPort(server)}`;
    const html = await fetch(base).then((response) => response.text());
    const proxy = html.match(/src="([^"]*html-proxy[^"]*)"/);
    // The attribute is HTML: Vite 8.4 writes the proxy URL's & as &amp;, which a browser decodes before requesting it.
    const injection = proxy ? await fetch(`${base}${proxy[1].replaceAll("&amp;", "&")}`).then((response) => response.text()) : html;
    assert.match(injection, /__devtools\/embedded\.js/);
    assert.equal((await fetch(`${base}/__devtools/embedded.js`)).status, 200);
    const dock = context.docks.views.get("runic:overview");
    assert.equal(dock.type, "json-render");
    assert.ok(dock.view);
    plugin.api.reportDiagnostic({ source: "assets", kind: "event", label: "Bun dock updated" });
    const shared = await context.rpc.sharedState.get("runic:state");
    assert.equal(shared.value().timeline.at(-1).label, "Bun dock updated");
    const copied = JSON.parse(await context.commands.execute("runic:copy-diagnostic-state"));
    assert.equal(copied.contract.identity, "bun-dock");
    assert.equal(copied.timeline.at(-1).label, "Bun dock updated");
  } finally { await server.close(); await rm(root, { recursive: true, force: true }); }
});

test("excludes the official DevTools client from production output", async () => {
  const plugin = runic();
  plugin.configResolved({ command: "build", mode: "production", root: process.cwd() });
  assert.doesNotMatch(
    plugin.load("\0virtual:runic/client"),
    /@vitejs\/devtools\/client/,
  );

  const root = await mkdtemp(join(tmpdir(), "runic-vite-production-"));
  try {
    await writeFile(
      join(root, "index.html"),
      '<!doctype html><script type="module" src="/src.js"></script>',
      "utf8",
    );
    await writeFile(join(root, "src.js"), 'import "virtual:runic/client";', "utf8");
    await build({
      root,
      configFile: false,
      logLevel: "silent",
      plugins: [DevTools({ embeddedVisibility: "passive" }), runic()],
      build: { outDir: "dist", minify: false },
    });
    const assets = await readdir(join(root, "dist", "assets"));
    const scripts = await Promise.all(
      assets.filter((file) => file.endsWith(".js"))
        .map((file) => readFile(join(root, "dist", "assets", file), "utf8")),
    );
    assert.doesNotMatch(scripts.join("\n"), /vite-devtools|@vitejs\/devtools/);
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("fails closed on hostile summaries and bounds a million-key detail object", async () => {
  const plugin = runic({ devtools: false });
  const page = serveToLoopbackClient(plugin);
  const detail = Object.create(null);
  detail.nested = { secret: "must-not-escape" };
  detail.authorization = "must-not-escape";
  detail.localPath = "/private/customer/project";
  detail.fileName = "customer.json";
  detail.cwd = "./private/customer";
  detail.message = "vscode://private/customer/project";
  detail.errorMessage = "failed: ../private/customer.json";
  for (let index = 0; index < 1_000_000; index += 1) detail[`key${index}`] = index;
  plugin.api.reportDiagnostic({
    source: "assets",
    id: "Authorization: Bearer must-not-escape",
    timestamp: "file:///private/timestamp",
    kind: "event",
    label: "Asset at /private/customer/project refreshed",
    detail,
  });
  const entry = (await page.state()).timeline[0];
  assert.equal(entry.id, "diagnostic-1");
  assert.match(entry.timestamp, /^\d{4}-\d{2}-\d{2}T/);
  assert.equal(entry.label, "[redacted]");
  assert.equal(Object.keys(entry.detail).length, 12);
  assert.equal(entry.detail.authorization, undefined);
  assert.equal(entry.detail.localPath, undefined);
  assert.equal(entry.detail.nested, undefined);
  assert.equal(entry.detail.fileName, undefined);
  assert.equal(entry.detail.cwd, undefined);
  assert.equal(entry.detail.message, "[redacted]");
  assert.equal(entry.detail.errorMessage, "[redacted]");
  assert.ok(JSON.stringify(entry).length <= 2_048);
});

test("accepts view, asset, and translation summaries through one bounded timeline", async () => {
  const plugin = runic({ devtools: false, maxTimelineEntries: 2 });
  const page = serveToLoopbackClient(plugin);
  plugin.api.reportDiagnostic({ source: "views", kind: "connection", label: "Connected" });
  plugin.api.reportDiagnostic({ source: "assets", kind: "event", label: "Asset refreshed" });
  plugin.api.reportDiagnostic({
    source: "translations",
    kind: "error",
    label: "Catalog rejected",
    detail: { key: "home.title", authorization: "must-not-escape" },
  });
  assert.deepEqual(
    (await page.state()).timeline.map((entry) => [entry.source, entry.id, entry.detail]),
    [
      ["assets", "diagnostic-2", {}],
      ["translations", "diagnostic-3", { key: "home.title" }],
    ],
  );
});

test("keeps a bounded, credential-redacted failure only on error entries", async () => {
  const plugin = runic({ devtools: false });
  const page = serveToLoopbackClient(plugin);
  const stack = [
    "System.InvalidOperationException: Disk full at /home/dev/notes.db",
    ...Array.from({ length: 200 }, (_, index) => `   at Notes.Save${index}() in /home/dev/Notes/Editor.cs:line ${index}`),
  ].join("\n");
  plugin.api.reportDiagnostic({
    source: "views",
    kind: "error",
    label: "editorSave failed",
    failure: { type: "System.InvalidOperationException", message: "Disk full. Authorization: Bearer must-not-escape", stack },
  });
  plugin.api.reportDiagnostic({
    source: "views",
    kind: "operation",
    label: "Save timed-out",
    failure: { type: "Ignored", message: "Not an error entry." },
  });
  const [error, operation] = (await page.state()).timeline;
  assert.equal(error.failure.type, "System.InvalidOperationException");
  assert.equal(error.failure.message, "Disk full. Authorization: [redacted]");
  assert.match(error.failure.stack, /^System\.InvalidOperationException: Disk full at \/home\/dev\/notes\.db\n   at Notes\.Save0\(\) in \/home\/dev\/Notes\/Editor\.cs:line 0/);
  assert.ok(error.failure.stack.length <= 8_000);
  assert.ok(error.failure.stack.split("\n").length <= 80);
  assert.equal(operation.failure, undefined);
});

test("redacts credential values in failures and leaves failures out of the state endpoint", async () => {
  const plugin = runic({ devtools: false });
  const middleware = [];
  const page = serveToLoopbackClient(plugin, { use: (path, handler) => middleware.push([path, handler]) });
  const secrets = [
    ["access_token=abc123", "access_token=[redacted]"],
    ["client_secret: s3cr3t", "client_secret: [redacted]"],
    ["refresh_token=r1", "refresh_token=[redacted]"],
    ["id_token=eyJhbGci", "id_token=[redacted]"],
    [String.raw`{"password":"hunter2","user":"ann"}`, String.raw`{"password":"[redacted]","user":"ann"}`],
    ["https://user:pa55@db.example/x", "https://user:[redacted]@db.example/x"],
    ["Server=db;Pwd=hunter2;", "Server=db;Pwd=[redacted];"],
    ["AccountKey=a+b/c==;EndpointSuffix=core", "AccountKey=[redacted];EndpointSuffix=core"],
    ["Authorization: Bearer tok", "Authorization: [redacted]"],
    ["sent Bearer tok", "sent Bearer [redacted]"],
  ];
  for (const [input, expected] of secrets) {
    plugin.api.reportDiagnostic({ source: "views", kind: "error", label: "editorSave failed",
      failure: { type: "System.Exception", message: input, stack: `System.Exception: ${input}\n   at Save()` } });
    const failure = (await page.state()).timeline.at(-1).failure;
    assert.equal(failure.message, expected, input);
    assert.equal(failure.stack.split("\n")[0], `System.Exception: ${expected}`, input);
  }
  let body = "";
  middleware[0][1]({ headers: {}, socket: { remoteAddress: "127.0.0.1" }, resume: () => undefined },
    { setHeader: () => undefined, end: (text) => { body = text; } }, (error) => { throw error; });
  await settle();
  const state = JSON.parse(body);
  assert.equal(state.timeline.length, secrets.length);
  assert.ok(state.timeline.every((entry) => entry.failure === undefined), "The state endpoint exposed a failure.");
  assert.ok((await page.state()).timeline.every((entry) => entry.failure !== undefined), "The dock state lost its failures.");
});

test("injects the Views diagnostics client only while serving with DevTools enabled", async () => {
  const root = await fixtureRoot();
  for (const [devtools, expected] of [[undefined, true], [false, false]]) {
    const server = await createServer({
      root,
      configFile: false,
      logLevel: "silent",
      plugins: [runic(devtools === undefined ? {} : { devtools })],
      server: { host: "127.0.0.1", port: 0, strictPort: false },
    });
    try {
      await server.listen();
      const html = await fetch(`http://127.0.0.1:${serverPort(server)}/`).then((response) => response.text());
      assert.equal(html.includes(`<script type="module" src="/@id/virtual:runic/client"></script>`), expected, html);
    } finally {
      await server.close();
    }
  }
  await rm(root, { recursive: true, force: true });
  const plugin = runic();
  plugin.configResolved({ command: "build", mode: "production", root: process.cwd(), plugins: [] });
  assert.deepEqual(plugin.transformIndexHtml.handler("", { path: "/index.html", filename: "index.html" }), []);
});

test("forwards a Views BridgeError with its .NET detail to the timeline", async () => {
  const sent = await executeViewsForwarding();
  assert.equal(sent.length, 3);
  assert.deepEqual(sent[0], {
    event: "runic:diagnostic",
    data: {
      source: "views",
      kind: "error",
      label: "editorSave failed",
      detail: { code: "failed", route: "editorSave" },
      failure: {
        type: "System.InvalidOperationException",
        message: "Disk full.",
        stack: "System.InvalidOperationException: Disk full.\n   at Notes.Editor.Save() in /src/Notes/Editor.cs:line 12",
      },
    },
  });
  assert.equal(sent[1].data.label, "Bridge unavailable");
  assert.match(sent[1].data.failure.message, /window\.__runicBridge/);
  assert.match(sent[1].data.failure.message, /@runic-artifex\/views\/mock/);
  // D40 a: the page's connection state reaches the dock without application code.
  assert.deepEqual(sent[2], { event: "runic:connection", data: { state: "connected" } });
});

// I-042: the client asks @runic-artifex/views for the connection from page load, before a View
// connects, whichever of the two loads first.
for (const order of ["client-first", "views-first"]) {
  test(`forwards the connection state without a View connecting (${order})`, async () => {
    assert.deepEqual(await executeConnectionForwarding(order), [{ event: "runic:connection", data: { state: "connected" } }]);
  });
}

test("the dock shows the connection state the page forwards", async () => {
  const plugin = runic({ devtools: false });
  const page = serveToLoopbackClient(plugin);
  page.send("runic:connection", { state: "reconnecting" });
  assert.deepEqual((await page.state()).connection, { state: "reconnecting" });
  // presented/1: the application closed the window.
  page.send("runic:connection", { state: "closed" });
  assert.deepEqual((await page.state()).connection, { state: "closed" });
  page.send("runic:connection", { state: "paused" });
  const latest = await page.state();
  assert.deepEqual(latest.connection, { state: "unknown" }, "an unknown state is not shown as a Views state");
  assert.equal("operations" in latest, false);
});

/** Waits until the plugin's asynchronous admission of HMR events and state broadcasts has run. */
function settle() {
  return new Promise((resolve) => setImmediate(resolve));
}

/**
 * Configures `plugin` with a stand-in for Vite's dev server that has one HMR client, connected from loopback: `send`
 * delivers an event from it, `state()` resolves to the last runic:state it received.
 */
function serveToLoopbackClient(plugin, middlewares = { use: () => undefined }) {
  const handlers = new Map();
  let latest;
  const socket = {};
  const client = { socket, send: (event, data) => { if (event === "runic:state") latest = data; } };
  plugin.configureServer({
    ws: { on: (event, handler) => handlers.set(event, handler), send: () => undefined, clients: new Set([client]) },
    middlewares,
    httpServer: undefined,
  });
  handlers.get("connection")(socket, { headers: { host: "127.0.0.1:5173" }, socket: { remoteAddress: "127.0.0.1" } });
  return {
    handlers,
    send: (event, data) => handlers.get(event)(data, client),
    state: async () => { await settle(); return latest; },
  };
}

async function fixtureRoot() {
  const root = await mkdtemp(join(tmpdir(), "runic-vite-fixture-"));
  await cp(join(process.cwd(), "test", "fixtures", "vite"), root, { recursive: true });
  const packageDirectory = join(root, "node_modules", "@runic-artifex");
  await mkdir(packageDirectory, { recursive: true });
  await symlink(process.cwd(), join(packageDirectory, "vite-plugin-runic"), "dir");
  return root;
}

function serverPort(server) {
  const address = server.httpServer?.address();
  assert.ok(address && typeof address === "object");
  return address.port;
}

// Runs the built Views runtime and this package's client in one context, as
// on a page, without either package depending on the other.
async function executeViewsForwarding() {
  const harness = String.raw`
import { readFile } from "node:fs/promises";
import { createContext, SourceTextModule } from "node:vm";

const sent = [];
const hot = { data: {}, send(event, data) { sent.push({ event, data }); }, on() {}, prune() {} };
const context = createContext({ setTimeout, clearTimeout });
// A host Bridge that is connected, so the Views runtime publishes "connected" on its channel.
context.__runicBridge = {
  isConnected: () => true,
  call: () => Promise.reject(new Error("not used")),
  onConnectionChange(listener) { listener(true); return () => {}; },
};
const modules = new Map();
async function load(path, identifier, meta) {
  const module = new SourceTextModule(await readFile(path, "utf8"), {
    context, identifier, ...(meta ? { initializeImportMeta: meta } : {}),
  });
  modules.set(identifier, module);
  return module;
}
const views = "../views/dist/";
const errors = await load(views + "errors.js", "views/errors");
await load(views + "scope.js", "views/scope");
const diagnosticsModule = await load(views + "diagnostics.js", "views/diagnostics");
const lifetime = await load(views + "lifetime.js", "views/lifetime");
const version = await load(views + "version.js", "views/version");
const transport = await load(views + "transport.js", "views/transport");
const connectionState = await load(views + "connection-state.js", "views/connection-state");
const pluginDiagnostics = await load("dist/diagnostics.js", "plugin/diagnostics");
await load("dist/stale-input.js", "plugin/stale-input");
await load("dist/channel.js", "plugin/channel");
await load("dist/calls.js", "plugin/calls");
await load("dist/inspect-data.js", "plugin/inspect-data");
await load("dist/inspect-frameworks.js", "plugin/inspect-frameworks");
await load("dist/inspect-edit.js", "plugin/inspect-edit");
await load("dist/inspect-editor.js", "plugin/inspect-editor");
await load("dist/inspect-handlers.js", "plugin/inspect-handlers");
await load("dist/inspect-snapshot.js", "plugin/inspect-snapshot");
await load("dist/inspect.js", "plugin/inspect");
// virtual:runic/client selects the HMR channel before the client evaluates.
context[Symbol.for("runic.vite.client")] = { channel: "hot" };
const client = await load("dist/client.js", "plugin/client", (meta) => { meta.hot = hot; });
const link = (from) => (specifier) => {
  const name = from + "/" + specifier.replace("./", "").replace(".js", "");
  const module = modules.get(name);
  return module ?? Promise.reject(new Error(specifier));
};
await errors.link(link("views"));
await diagnosticsModule.link(link("views"));
await lifetime.link(link("views"));
await version.link(link("views"));
await transport.link(link("views"));
await connectionState.link(link("views"));
await pluginDiagnostics.link(link("plugin"));
await client.link(link("plugin"));
await client.evaluate();
await transport.evaluate();
const { BridgeError } = errors.namespace;
diagnosticsModule.namespace.emitErrorDiagnostic(context, new BridgeError("failed", "Save failed.", {
  route: "editorSave",
  detail: {
    type: "System.InvalidOperationException",
    message: "Disk full.",
    stack: "System.InvalidOperationException: Disk full.\n   at Notes.Editor.Save() in /src/Notes/Editor.cs:line 12",
  },
}));
delete context.__runicBridge;
await transport.namespace.waitForBridge({ timeout: 0 }).catch(() => undefined);
context.__runicBridge = {
  isConnected: () => true,
  call: () => Promise.reject(new Error("not used")),
  onConnectionChange(listener) { listener(true); return () => {}; },
};
await connectionState.evaluate();
connectionState.namespace.publishConnectionState(context);
process.stdout.write(JSON.stringify(sent));
`;
  const { stdout } = await execFile(process.execPath, [
    "--experimental-vm-modules", "--input-type=module", "--eval", harness,
  ], { cwd: process.cwd() });
  return JSON.parse(stdout);
}

// Loads the built Views connection module and this package's client in one context in the given
// order, with a connected host Bridge and no View, and returns what the client sent.
async function executeConnectionForwarding(order) {
  const harness = String.raw`
import { readFile } from "node:fs/promises";
import { createContext, SourceTextModule } from "node:vm";

const sent = [];
const hot = { data: {}, send(event, data) { sent.push({ event, data }); }, on() {}, prune() {} };
const context = createContext({ setTimeout, clearTimeout });
context.__runicBridge = {
  isConnected: () => true,
  call: () => Promise.reject(new Error("not used")),
  onConnectionChange(listener) { listener(true); return () => {}; },
};
const modules = new Map();
async function load(path, identifier, meta) {
  const module = new SourceTextModule(await readFile(path, "utf8"), {
    context, identifier, ...(meta ? { initializeImportMeta: meta } : {}),
  });
  modules.set(identifier, module);
  return module;
}
const views = "../views/dist/";
const loaded = [
  await load(views + "errors.js", "views/errors"),
  await load(views + "scope.js", "views/scope"),
  await load(views + "diagnostics.js", "views/diagnostics"),
  await load(views + "lifetime.js", "views/lifetime"),
  await load(views + "version.js", "views/version"),
  await load(views + "transport.js", "views/transport"),
];
const connectionState = await load(views + "connection-state.js", "views/connection-state");
const pluginDiagnostics = await load("dist/diagnostics.js", "plugin/diagnostics");
await load("dist/stale-input.js", "plugin/stale-input");
await load("dist/channel.js", "plugin/channel");
await load("dist/calls.js", "plugin/calls");
await load("dist/inspect-data.js", "plugin/inspect-data");
await load("dist/inspect-frameworks.js", "plugin/inspect-frameworks");
await load("dist/inspect-edit.js", "plugin/inspect-edit");
await load("dist/inspect-editor.js", "plugin/inspect-editor");
await load("dist/inspect-handlers.js", "plugin/inspect-handlers");
await load("dist/inspect-snapshot.js", "plugin/inspect-snapshot");
await load("dist/inspect.js", "plugin/inspect");
// virtual:runic/client selects the HMR channel before the client evaluates.
context[Symbol.for("runic.vite.client")] = { channel: "hot" };
const client = await load("dist/client.js", "plugin/client", (meta) => { meta.hot = hot; });
const link = (from) => (specifier) => {
  const module = modules.get(from + "/" + specifier.replace("./", "").replace(".js", ""));
  return module ?? Promise.reject(new Error(specifier));
};
for (const module of [...loaded, connectionState]) await module.link(link("views"));
await pluginDiagnostics.link(link("plugin"));
await client.link(link("plugin"));
const first = ${JSON.stringify(order)} === "client-first" ? client : connectionState;
await first.evaluate();
await (first === client ? connectionState : client).evaluate();
process.stdout.write(JSON.stringify(sent));
`;
  const { stdout } = await execFile(process.execPath, [
    "--experimental-vm-modules", "--input-type=module", "--eval", harness,
  ], { cwd: process.cwd() });
  return JSON.parse(stdout);
}

async function ssrRevisionAfterUpdate(server) {
  for (let attempt = 0; attempt < 20; attempt += 1) {
    const revision = (await server.ssrLoadModule("/src/ssr-entry.js")).revision;
    if (revision === 2) return revision;
    await new Promise((resolve) => setTimeout(resolve, 25));
  }
  return (await server.ssrLoadModule("/src/ssr-entry.js")).revision;
}

test("component validates its options and needs a relocatable base", async () => {
  // The component target is experimental: the root entry's runic refuses it (0.21).
  assert.throws(() => runic({ component: { entry: "src/component.ts" } }), /vite-plugin-runic\/experimental/);
  assert.throws(() => experimentalRunic({ component: {} }), /component\.entry/);
  assert.throws(() => experimentalRunic({ component: { entry: "src/component.ts", name: "Acme" } }), /component\.name/);
  assert.throws(() => experimentalRunic({ component: { entry: "src/component.ts", name: "1acme" } }), /component\.name/);
  const plugin = experimentalRunic({ devtools: false, component: { entry: "src/component.ts", name: "acme-checks" } });
  const config = plugin.config({}, { command: "build", mode: "production" });
  assert.equal(config.base, "./");
  assert.deepEqual(config.builder, {});
  const environment = config.environments.runic_component;
  assert.equal(environment.consumer, "client");
  assert.equal(environment.build.outDir, join("dist", "_runic_component"));
  assert.equal(environment.build.cssCodeSplit, false);
  assert.equal(environment.build.rolldownOptions.output.entryFileNames, "component.js");
  // A configuration's own builder stays; an SSR build has no component.
  assert.equal(plugin.config({ builder: { sharedPlugins: true } }, { command: "build", mode: "production" }).builder, undefined);
  assert.equal(plugin.config({}, { command: "build", mode: "production", isSsrBuild: true }).environments, undefined);
  assert.throws(() => plugin.config({ base: "/app/" }, { command: "build", mode: "production" }), /component requires Vite base/);
  // Nothing of the component while serving.
  assert.equal(plugin.config({}, { command: "serve", mode: "development" }), undefined);
});
