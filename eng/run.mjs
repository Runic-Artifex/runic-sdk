#!/usr/bin/env bun
import { nodeCompatibility } from "./node-compatibility.mjs";
import { spawnSync, execFileSync } from "node:child_process";
import { packNpm } from "./release/pack-npm.mjs";
import { dirtyNpmInputs, npmSourceCommit } from "./release/npm-inputs.mjs";
import { authority, scan } from "./release/artifacts.mjs";
import { stageAndPromote } from "./release/stage.mjs";
import { packageVersion, separateVersions } from "./version.mjs";
import { existsSync, readFileSync, mkdirSync } from "node:fs";
import { resolve, dirname } from "node:path";
import { fileURLToPath } from "node:url";

export const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");
export const workspace = JSON.parse(
  readFileSync(resolve(root, "eng/workspace.json"), "utf8"),
);
export const configuration = process.env.CONFIGURATION ?? "Debug";
const executable = (name) =>
  process.platform === "win32" && ["npm", "pnpm"].includes(name)
    ? `${name}.cmd`
    : name;
export function run(command, args, cwd = root, extraEnv = {}) {
  console.log(
    `\n> ${command} ${args.join(" ")} (${cwd === root ? "/" : cwd.startsWith(root) ? cwd.slice(root.length) : cwd})`,
  );
  const launchArgs = command === "bun" && args[0] === "run" && !args.includes("--bun")
    ? ["run", "--bun", ...args.slice(1)] : args;
  const compatibility = ["node", "npm", "pnpm"].includes(command) ? nodeCompatibility() : null;
  const result = spawnSync(command === "node" ? compatibility.executable : executable(command), launchArgs, {
    cwd,
    stdio: "inherit",
    env: { ...(compatibility?.env ?? process.env), ...extraEnv },
  });
  if (result.error) throw result.error;
  if (result.status !== 0)
    throw new Error(`${command} exited with ${result.status ?? result.signal}`);
}
const manifest = (path) =>
  JSON.parse(readFileSync(resolve(root, path, "package.json"), "utf8"));
function orderedPackages() {
  const pending = new Map(workspace.npm.map((p) => [p.name, p]));
  const ordered = [];
  while (pending.size) {
    const ready = [...pending.values()].filter((p) => {
      const m = manifest(p.path);
      return Object.keys({
        ...m.dependencies,
        ...m.devDependencies,
        ...m.peerDependencies,
      }).every((name) => !pending.has(name));
    });
    if (!ready.length)
      throw new Error(`npm dependency cycle: ${[...pending.keys()]}`);
    for (const p of ready) {
      ordered.push(p);
      pending.delete(p.name);
    }
  }
  return ordered;
}
function web(command, built = []) {
  for (const p of orderedPackages()) {
    if (manifest(p.path).scripts?.[command] && !built.includes(p.name))
      run("bun", ["run", "--bun", command], resolve(root, p.path));
  }
  // On a clean checkout Bun cannot link workspace executables until their
  // compiled entry files exist. Refresh links before building consuming apps.
  if (command === "build") run("bun", ["install", "--frozen-lockfile"]);
}
// Examples and test projects bundle or type-check generated Views clients,
// which import the shared runtime package. Build it before managed projects.
export function viewsRuntime() {
  run("bun", ["run", "--bun", "build"], resolve(root, "packages/web/views"));
}
// The hosted components example builds its widget's component with the workspace's Vite plugin (`vite build`).
function vitePlugin() {
  run("bun", ["run", "--bun", "build"], resolve(root, "packages/web/vite-plugin-rax"));
}
function core() {
  viewsRuntime();
  vitePlugin();
  run("dotnet", [
    "build",
    "RunicArtifexSdk.Core.slnx",
    "-c",
    configuration,
    "-m:1",
    "--nologo",
  ]);
}
function build() {
  core();
  // core() has just built the Views runtime and the Vite plugin.
  web("build", ["@runic-artifex/views", "@runic-artifex/vite-plugin-rax"]);
}
export const packages = resolve(root, "artifacts/packages");
// Each NuGet package packs at its own version (eng/version.mjs packageVersion). A package
// with a version of its own gets it through its eng/Versions.props property: a global
// PackageVersion would also reach its project references and pin them to that version.
export function nugetPackArguments(workspace, p, { built, nuget, npm, selectedConfiguration = configuration }) {
  return [
    "pack",
    p.project,
    "-c",
    selectedConfiguration,
    ...(built ? ["--no-build"] : ["--no-restore"]),
    "-o",
    nuget,
    `-p:${separateVersions[p.name] ?? "PackageVersion"}=${packageVersion(workspace, p.name)}`,
    ...(p.name.endsWith(".Templates") ? [`-p:RaxTemplateNpmDirectory=${npm}`] : []),
  ];
}
// The native Desktop server's static packages, one per runtime identifier, need that identifier's library, which
// eng/native/build-rax-server.sh writes (CI: the native-libraries workflow). A local pack builds the host's and
// leaves out the static packages it has no library for; CI (RAX_NATIVE_SERVER_REQUIRE_ALL_RUNTIMES) needs all.
const nativeServerStatic = /^RunicArtifex\.Desktop\.NativeServer\.Static\.(.+)$/;
export function nativeServerLibraryMissing(name) {
  const rid = nativeServerStatic.exec(name)?.[1];
  if (!rid) return false;
  const library = rid.startsWith("win-") ? "rax_server.lib" : "librax_server.a";
  return !existsSync(resolve(root, "artifacts/native/runic-artifex-server", rid, library));
}
export const packedNuget = () => process.env.RAX_NATIVE_SERVER_REQUIRE_ALL_RUNTIMES === "true"
  ? workspace.nuget
  : workspace.nuget.filter(p => !nativeServerLibraryMissing(p.name));
function pack(built = false) {
  run("bun", ["eng/generate-shipping-projects.mjs", "--check"]);
  if (!built) build();
  if (!existsSync(resolve(root, "artifacts/native/runic-artifex-server")) && process.env.RAX_NATIVE_SERVER_REQUIRE_ALL_RUNTIMES !== "true")
    run("bash", ["eng/native/build-rax-server.sh"]);
  const nuget = packedNuget();
  for (const p of workspace.nuget.filter(p => !nuget.includes(p)))
    console.warn(`Leaving out ${p.name}: no native server library for it under artifacts/native/runic-artifex-server.`);
  const revision = execFileSync("git", ["rev-parse", "HEAD"], { cwd: root, encoding: "utf8" }).trim();
  // Build the complete candidate in a sibling directory and replace
  // artifacts/packages only after every package and check succeeds.
  stageAndPromote(packages, (staging) => {
    const nugetDirectory = resolve(staging, "nuget");
    const npm = resolve(staging, "npm");
    mkdirSync(nugetDirectory);
    mkdirSync(npm);
    // Template lock integrities must describe the final gitHead-stamped archives. Each archive's gitHead is the commit
    // that last changed its inputs (eng/release/npm-inputs.mjs), so a commit outside them keeps its bytes.
    for (const p of orderedPackages()) {
      const dirty = dirtyNpmInputs(p.name, { root, workspace });
      if (dirty.length) {
        const message = `${p.name}: uncommitted changes to its inputs, so its archive is not its gitHead's:\n${dirty.join("\n")}`;
        if (process.env.CI) throw new Error(message);
        console.warn(`warning: ${message}`);
      }
      packNpm(resolve(root, p.path), npm, npmSourceCommit(p.name, { root, workspace }));
    }
    for (const p of packedNuget())
      run("dotnet", nugetPackArguments(workspace, p, { built, nuget: nugetDirectory, npm }));
    run("bun", ["eng/release/verify-template-locks.mjs", nugetDirectory, npm]);
    const inventory = authority(workspace).filter(p => p.registry !== "nuget" || packedNuget().some(n => n.name === p.name));
    const count = scan(staging, inventory, revision).length;
    console.log(`Staged ${count} packages; promoting to ${packages}.`);
  });
}
async function verifyCandidate() {
  pack();
  await (await import("./verify-packages.mjs")).verifyPackages();
  run("bun", ["eng/verify-templates.mjs"]);
  console.log(`Candidate ${workspace.version} in ${packages} passed package and template verification.`);
}
function affected() {
  const base = process.argv[3];
  if (!base) throw new Error("Usage: bun run affected <base-ref>");
  const result = spawnSync("git", ["diff", "--name-only", base, "--"], {
    cwd: root,
    encoding: "utf8",
  });
  if (result.status !== 0) throw new Error(result.stderr);
  const untracked = spawnSync(
    "git",
    ["ls-files", "--others", "--exclude-standard"],
    { cwd: root, encoding: "utf8" },
  );
  if (untracked.status !== 0) throw new Error(untracked.stderr);
  const files = `${result.stdout}\n${untracked.stdout}`
    .trim()
    .split("\n")
    .filter(Boolean);
  console.log(JSON.stringify(affectedComponents(files), null, 2));
}

// The CI engineering job runs every *.test.mjs directly in these directories.
export const engineeringTestDirectories = ["eng", "eng/ci", "eng/release", "eng/reliability", "eng/train", "tests/engineering"];

// Files that only the always-run CI jobs (build, engineering) read: documentation
// outside packages/, tools/ and tests/ (package READMEs and fixtures are build
// inputs), the engineering tests, workflows other than ci.yml, which the
// engineering job lints, and the train gate (eng/train), which only train-compat.yml
// and the engineering tests run. They affect no component.
export function engineeringOnly(file) {
  return (file.endsWith(".md") && !/^(packages|tools|tests)\//.test(file))
    || file.startsWith("eng/train/")
    || (file.endsWith(".test.mjs") && engineeringTestDirectories.includes(file.slice(0, Math.max(0, file.lastIndexOf("/")))))
    || (/^\.github\/workflows\/[^/]+\.ya?ml$/.test(file) && file !== ".github/workflows/ci.yml");
}

export function affectedComponents(paths) {
  const files = paths.filter((file) => !engineeringOnly(file));
  const components = Object.entries(workspace.components);
  const owns = (component, file) =>
    component.paths.some(
      (path) => file === path || file.startsWith(`${path}/`),
    );
  const global = files.some(
    (file) => !components.some(([, c]) => owns(c, file)),
  );
  const selected = new Set(
    components
      .filter(([, c]) => global || files.some((file) => owns(c, file)))
      .map(([name]) => name),
  );
  let previous;
  do {
    previous = selected.size;
    for (const [name, c] of components)
      if (c.dependsOn.some((d) => selected.has(d))) selected.add(name);
  } while (selected.size !== previous);
  return [...selected];
}
async function main() {
  const command = process.argv[2];
  process.env.NUGET_PACKAGES ??= resolve(root, ".cache/nuget");
  switch (command) {
    case "bootstrap":
      run("bun", ["install", "--frozen-lockfile"]);
      run("dotnet", ["restore", "RunicArtifexSdk.Core.slnx"]);
      break;
    case "build":
      build();
      break;
    case "build-core":
      core();
      break;
    case "pack-built":
      pack(true);
      break;
    case "build-web":
      web("build");
      break;
    case "pack":
      pack();
      break;
    case "verify-packages": {
      const args = process.argv.slice(3);
      await (await import("./verify-packages.mjs")).verifyPackages(
        args.find((arg) => !arg.startsWith("--")),
        { keep: args.includes("--keep") },
      );
      break;
    }
    case "verify:candidate":
      await verifyCandidate();
      break;
    case "affected":
      affected();
      break;
    case "example:first-window":
    case "example:notes":
      core();
      web("build");
      run("dotnet", [
        "run",
        "--project",
        command === "example:notes"
          ? "examples/notes-view-first/NotesViewFirst.csproj"
          : "examples/first-window/FirstWindow.csproj",
        "-c",
        configuration,
        "--",
        ...process.argv.slice(3),
      ]);
      break;
    default:
      throw new Error(
        "Use bootstrap, build, build-core, build-web, pack, pack-built, verify-packages [--keep] [package], verify:candidate, affected, example:first-window, example:notes. Run bun run ci for workflow verification.",
      );
  }
}
if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  main().catch((error) => {
    console.error(error.message);
    process.exitCode = 1;
  });
}
