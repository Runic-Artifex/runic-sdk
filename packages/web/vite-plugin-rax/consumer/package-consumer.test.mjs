import assert from "node:assert/strict";
import { execFile as execFileCallback } from "node:child_process";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { promisify } from "node:util";
import test from "node:test";
import { nodeCompatibility } from "../../../../eng/node-compatibility.mjs";
import { npmReleaseAgeArguments } from "../../../../eng/dependencies/release-age.mjs";
import { scaled } from "../../../../tests/support/timeouts.mjs";

const execute = promisify(execFileCallback);
const execFile = (command, args, options) => {
  if (["node", "npm", "pnpm"].includes(command)) {
    const compatibility = nodeCompatibility();
    return execute(command === "node" ? compatibility.executable : command, args,
      { ...options, env: { ...compatibility.env, ...options?.env } });
  }
  return execute(command, args, options);
};

// The consumer installs its dependencies from the public npm registry, so this is not a unit test: `bun run test:consumer`
// packs the built package, and eng/verify-packages.mjs runs it on the release archive (RAX_VITE_PLUGIN_ARCHIVE).
test("packed package is source-free and works from an isolated consumer", { timeout: scaled(120000) }, async () => {
  const root = await mkdtemp(join(tmpdir(), "rax-vite-package-"));
  try {
    let tarball = process.env.RAX_VITE_PLUGIN_ARCHIVE;
    if (!tarball) {
      const packed = await execFile("npm", ["pack", "--json", "--pack-destination", root], { cwd: process.cwd() });
      const result = JSON.parse(packed.stdout);
      const [{ filename }] = Array.isArray(result) ? result : Object.values(result);
      tarball = join(root, filename);
    }
    const files = (await execFile("tar", ["-tf", tarball])).stdout.split("\n").filter(Boolean);
    assert.ok(files.includes("package/package.json"));
    assert.ok(files.includes("package/dist/index.js"));
    assert.equal(files.includes("package/virtual.d.ts"), false);
    assert.equal(files.some((file) => file.startsWith("package/src/") || file.startsWith("package/test/")), false);

    await writeFile(
      join(root, "package.json"),
      JSON.stringify({
        name: "rax-vite-package-consumer",
        version: "0.0.0",
        private: true,
        type: "module",
        dependencies: {
          "@runic-artifex/vite-plugin-rax": `file:${tarball}`,
          vite: "8.4.1",
          "@vitejs/devtools": "0.7.6",
          typescript: "6.0.3",
          "@types/node": "24.19.4",
        },
      }),
      "utf8",
    );
    await execFile("npm", [
      "install", "--ignore-scripts", "--no-audit", "--no-fund", "--package-lock=false", "--omit=peer", ...npmReleaseAgeArguments(),
    ], { cwd: root });
    await writeFile(join(root, "index.html"), '<script type="module" src="/entry.js"></script>', "utf8");
    await writeFile(
      join(root, "tsconfig.json"),
      JSON.stringify({
        compilerOptions: {
          target: "ES2022",
          module: "NodeNext",
          moduleResolution: "NodeNext",
          strict: true,
          noEmit: true,
          lib: ["ES2022", "ESNext.Disposable", "DOM"],
          types: ["node"],
          skipLibCheck: true,
        },
        include: ["consumer.ts"],
      }),
      "utf8",
    );
    await writeFile(
      join(root, "consumer.ts"),
      [
        'import { rax, type RaxDevelopmentState, type RaxDiagnosticDetail, type RaxDiagnosticDetailValue,',
        '  type RaxDiagnosticEntry, type RaxDiagnosticSource, type RaxTraceKind, type RaxVitePluginApi } from "@runic-artifex/vite-plugin-rax";',
        'const value: RaxDiagnosticDetailValue = true;',
        'const detail: RaxDiagnosticDetail = { value };',
        'const source: RaxDiagnosticSource = "my-plugin";',
        'const kind: RaxTraceKind = "event";',
        'const diagnostic: RaxDiagnosticEntry = { source, kind, label: "ready", detail };',
        'const api: RaxVitePluginApi = rax().api;',
        'api.reportDiagnostic(diagnostic);',
        'const state: RaxDevelopmentState["connection"]["state"] = "reconnecting";',
        'void state;',
      ].join("\n"),
      "utf8",
    );
    await execFile(process.execPath, ["node_modules/typescript/bin/tsc", "--noEmit"], { cwd: root });
    await writeFile(
      join(root, "entry.js"),
      'import "virtual:rax/client";',
      "utf8",
    );
    await writeFile(
      join(root, "build.mjs"),
      'import { build } from "vite"; import { rax } from "@runic-artifex/vite-plugin-rax"; await build({ configFile: false, logLevel: "silent", plugins: [rax({ devtools: false })] });',
      "utf8",
    );
    await execFile(process.execPath, ["build.mjs"], { cwd: root });
    // Exercise the installed dock under both supported development runtimes.
    await writeFile(join(root, "devtools.mjs"), "import assert from \"node:assert/strict\";\nimport { createServer } from \"vite\";\nimport { DevTools } from \"@vitejs/devtools\";\nimport { rax } from \"@runic-artifex/vite-plugin-rax\";\nconst server = await createServer({ configFile: false, logLevel: \"silent\",\n  plugins: [DevTools({ embeddedVisibility: \"passive\" }), rax({ devtools: true,\n    contract: { identity: \"sample\", version: \"1\", fingerprint: \"abc\" } })],\n  server: { host: \"127.0.0.1\", port: 0, strictPort: false } });\ntry {\n  await server.listen();\n  const address = server.httpServer.address();\n  const response = await fetch(`http://127.0.0.1:${address.port}/__rax/state`);\n  assert.equal(response.status, 200);\n  assert.equal((await response.json()).contract.identity, \"sample\");\n} finally { await server.close(); }\n");
    await execFile(process.execPath, ["devtools.mjs"], { cwd: root, timeout: scaled(30_000) });
    await execFile("node", ["devtools.mjs"], { cwd: root, timeout: scaled(30_000) });
    const manifest = JSON.parse(await readFile(join(root, "node_modules", "@runic-artifex", "vite-plugin-rax", "package.json"), "utf8"));
    // VITE-08: the manifest is an export, and every entry has a default condition.
    await execFile("node", ["--input-type=module", "--eval",
      'import { createRequire } from "node:module"; const require = createRequire(import.meta.url); require.resolve("@runic-artifex/vite-plugin-rax/package.json"); require.resolve("@runic-artifex/vite-plugin-rax");'],
      { cwd: root });
    assert.equal(manifest.name, "@runic-artifex/vite-plugin-rax");

  } finally {
    await rm(root, { recursive: true, force: true });
  }
});
