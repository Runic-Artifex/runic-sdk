import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("..", import.meta.url));
const semver = String.raw`\d+\.\d+\.\d+(?:-[\w.-]+)?`;
function uniquePin(text, pattern, label) {
  const values = [...text.matchAll(pattern)].map(match => match[1]);
  assert.equal(values.length, 1, `Expected one maintained ${label} pin`);
  return values[0];
}
// package.json, global.json, .node-version and the setup-sdk action own the pins. The repository builds with global.json's
// SDK, the .NET 11 SDK since 0.25 (D088.1), whose projects target net10.0 and run on the runtime of the .NET 10 SDK that
// setup-sdk installs beside it: the dotnet-version of its install step. That .NET 10 SDK is dotnetSdk, the baseline that
// applications are certified with (the compatibility set, `dotnet rax doctor`, RAXBRIDGE033), and the Templates lane
// that builds the generated projects with it alone certifies it. A global.json SDK of a newer major version is
// additionalDotnetSdks: applications may build with it too, as every other Templates lane does (D059.17).
// dotnetRuntime is the runtime that the dotnetSdk pin bundles: the version of the runtime packs of its major version that
// restores download (eng/dependencies/package-downloads.json). It is the floor that RAXBRIDGE033 and `dotnet rax doctor`
// check, in every feature band: SDK 10.0.115 (1xx) and 10.0.404 (4xx) bundle the same runtime 10.0.15 (#1454).
export function parseToolchain({ global, node, workspace, setup, downloads = [] }) {
  const version = new RegExp(`^${semver}$`);
  const repositoryDotnetSdk = global.sdk?.version;
  assert(typeof repositoryDotnetSdk === "string" && version.test(repositoryDotnetSdk), "Invalid global.json SDK pin");
  // setup-sdk tries an install a second time after a failure (eng/ci/README.md, "Flakes"): the same SDK, listed twice.
  const installedDotnetSdks = [...new Set([...setup.matchAll(new RegExp(String.raw`^\s*dotnet-version:\s*["']?(${semver})["']?\s*$`, "gm"))].map(match => match[1]))];
  const major = value => Number(value.split(".")[0]);
  assert.equal(installedDotnetSdks.length, 1, `Expected one .NET SDK that setup-sdk installs beside global.json's ${repositoryDotnetSdk}, found ${installedDotnetSdks.join(", ") || "none"}`);
  const [baselineDotnetSdk] = installedDotnetSdks;
  assert(major(baselineDotnetSdk) <= major(repositoryDotnetSdk), `The .NET SDK ${baselineDotnetSdk} that setup-sdk installs beside global.json's ${repositoryDotnetSdk} must not have a newer major version`);
  const additionalDotnetSdks = major(repositoryDotnetSdk) > major(baselineDotnetSdk) ? [repositoryDotnetSdk] : [];
  const runtimes = [...new Set(downloads.filter(entry => /^Microsoft\.NETCore\.App\.Runtime\.[^.]+$/.test(entry.id))
    .map(entry => entry.version).filter(value => major(value) === major(baselineDotnetSdk)))];
  assert.equal(runtimes.length, 1, `Expected one Microsoft.NETCore.App.Runtime version of the .NET SDK pin's major version in package-downloads.json, found ${runtimes.join(", ") || "none"}`);
  const pins = {
    dotnetSdk: baselineDotnetSdk,
    dotnetRuntime: runtimes[0],
    node: node.trim(),
    bun: uniquePin(workspace.packageManager ?? "", /^bun@(\S+)$/g, "Bun packageManager"),
    npm: uniquePin(setup, new RegExp(String.raw`\bnpm@(${semver})(?=\s|$)`, "g"), "npm CI install"),
    pnpm: uniquePin(setup, new RegExp(String.raw`\bpnpm@(${semver})(?=\s|$)`, "g"), "pnpm CI install"),
  };
  for (const [name, value] of Object.entries(pins)) assert(typeof value === "string" && version.test(value), `Invalid ${name} pin`);
  assert.equal(uniquePin(setup, new RegExp(String.raw`bun-version:\s*["']?(${semver})["']?(?=\s|$)`, "g"), "Bun CI setup"), pins.bun, "CI Bun differs from workspace packageManager");
  return { ...pins, additionalDotnetSdks };
}
// Every other copy must match the pins: the workspace Bun engine, the template
// package-manager defaults, the Nix shell's Bun, npm and pnpm archives and its .NET 10 SDK (nix/toolchain).
// The flake derives the repository's .NET SDK and Node from global.json and .node-version itself.
export function checkToolchainCopies(pins, { workspace, templates, flake, nixToolchain }) {
  if (nixToolchain !== undefined)
    assert.equal(uniquePin(nixToolchain, /\bdotnet10Pin = "([^"]+)";/g, "nix/toolchain .NET 10 SDK"), pins.dotnetSdk, "nix/toolchain's .NET 10 SDK differs from the dotnetSdk pin");
  assert.equal(workspace.engines?.bun, pins.bun, "package.json engines.bun differs from packageManager");
  for (const [property, name] of [["BunTemplateVersion", "bun"], ["NpmTemplateVersion", "npm"], ["PnpmTemplateVersion", "pnpm"]]) {
    const pattern = new RegExp(String.raw`<${property}\b[^>]*>(${semver})</${property}>`, "g");
    assert.equal(uniquePin(templates, pattern, `template ${property}`), pins[name], `Template ${property} differs from the ${name} pin`);
  }
  const flakePins = {
    bun: [/releases\/download\/bun-v([^/]+)\/bun-/g, /pname = "bun";\s*version = "([^"]+)";/g],
    npm: [/registry\.npmjs\.org\/npm\/-\/npm-([^"]+)\.tgz/g, /runCommand "npm-([^"]+)"/g],
    pnpm: [/pname = "pnpm";\s*version = "([^"]+)";/g, /\/-\/exe\.\$\{pnpmArchive\.platform\}-([^"]+)\.tgz/g],
  };
  for (const [name, patterns] of Object.entries(flakePins))
    for (const pattern of patterns)
      assert.equal(uniquePin(flake, pattern, `flake.nix ${name}`), pins[name], `flake.nix ${name} differs from the ${name} pin (${pattern.source})`);
}
export function readToolchain(base = root) {
  const read = path => readFileSync(resolve(base, path), "utf8");
  const workspace = JSON.parse(read("package.json"));
  const pins = parseToolchain({
    global: JSON.parse(read("global.json")),
    node: read(".node-version"),
    workspace,
    setup: read(".github/actions/setup-sdk/action.yml"),
    downloads: JSON.parse(read("eng/dependencies/package-downloads.json")),
  });
  checkToolchainCopies(pins, {
    workspace,
    templates: read("tools/RunicArtifex.Application.Templates/RunicArtifex.Application.Templates.csproj"),
    flake: read("flake.nix"),
    nixToolchain: read("nix/toolchain/default.nix"),
  });
  return pins;
}
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const pins = readToolchain();
  const key = process.argv[2];
  if (key === undefined) console.log(JSON.stringify(pins, null, 2));
  else { assert(Object.hasOwn(pins, key), `Unknown toolchain pin: ${key}`); console.log(pins[key]); }
}
