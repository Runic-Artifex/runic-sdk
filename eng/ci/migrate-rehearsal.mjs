#!/usr/bin/env bun
// rax migrate's rehearsal (D079.10, the rename plan's §4.4): projects of the release before the rename, migrated by this
// checkout's rax migrate, build and pass their tests on the renamed packages.
//
//   bun eng/ci/migrate-rehearsal.mjs templates [<package-directory>]
//     Two outputs of the 0.24.0 templates from nuget.org (runic-app with tests, Translations, VS Code files and a
//     runic-view; and a Vue, Bun and CommunityToolkit one with a library), each committed to a Git repository of its
//     own, migrated by the packed RunicArtifex.Tool with --include-scripts, migrated again (nothing to do), then
//     restored, built and tested against the packed candidates (artifacts/packages): NuGet from the candidate feed
//     beside nuget.org, npm from tests/templates/template-npm-registry.mjs. The package-consumers job runs it. The
//     template package is unlisted (R6), so it installs from its file in nuget.org's flat container, checked against
//     nuget.org's SHA-512.
//   bun eng/ci/migrate-rehearsal.mjs examples
//     0.24.0's examples/ (the v0.24.0 tag), migrated by this checkout's tool, replace this checkout's examples/; then the
//     example suites that 0.24.0's views job ran build and pass against this checkout's packages, which the examples
//     reference as projects. It changes the checkout: the views job runs it last; run it locally in a scratch worktree.
//
// Both fail when migrate fails, exits other than 0 or 2, has something to do on its second run, or leaves a former
// package ID in a project file.
import { execFileSync, spawn, spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { root, workspace } from "../run.mjs";

const PREVIOUS = "0.24.0";
// The template package of the release before the rename, from nuget.org.
const PREVIOUS_TEMPLATES = "Runic.Application.Templates"; // rax-rename: keep
// nuget.org's flat container and SemVer 2.0.0 registration (PackageBaseAddress/3.0.0 and RegistrationsBaseUrl/3.6.0).
const FLAT = "https://api.nuget.org/v3-flatcontainer";
const REGISTRATION = "https://api.nuget.org/v3/registration5-gz-semver2";
// The suites 0.24.0's views job ran ("Run the Notes, multi-window, document tabs, hosted counter and hosted check
// example unit tests"), at their 0.24.0 paths.
export const exampleSuites = ["examples/notes-view-first/Tests", "examples/multi-window/Tests", "examples/document-tabs/Tests",
  "examples/hosted-windows/Counter/Tests", "examples/hosted-region/Check/Tests"];
// The template outputs: options of the 0.24.0 runic-app template, and a runic-view to add.
export const templateOutputs = [
  { name: "Notes", options: ["--tests", "--translations", "--editor", "vscode"], view: "Sample" },
  { name: "Board", options: ["--frontend", "vue", "--package-manager", "bun", "--view-models", "toolkit", "--tests", "--library", "Shared"] },
];

const git = (cwd, ...args) => execFileSync("git", ["-c", "core.autocrlf=false", ...args], { cwd, encoding: "utf8" });
const commit = (cwd, message) => {
  git(cwd, "add", "-A");
  git(cwd, "-c", "user.name=rax migrate rehearsal", "-c", "user.email=rehearsal@example.invalid", "-c", "commit.gpgsign=false",
    "commit", "-q", "--allow-empty", "-m", message);
};
function step(label, command, args, options = {}) {
  console.log(`\n[rehearsal] ${label}: ${command} ${args.join(" ")}`);
  const result = spawnSync(command, args, { stdio: "inherit", ...options });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`${label} failed with exit code ${result.status}.`);
}

// Runs migrate as `tool` (a command and its leading arguments) on a committed project, checks the outcome, commits it,
// and runs it again, which must have nothing to do.
export function migrate(tool, directory, env = process.env) {
  const run = () => {
    const result = spawnSync(tool[0], [...tool.slice(1), "migrate", "--include-scripts", "--format", "json", "--directory", directory],
      { encoding: "utf8", env, maxBuffer: 1 << 28 });
    if (result.error) throw result.error;
    if (![0, 2].includes(result.status)) {
      process.stderr.write(result.stdout + result.stderr);
      throw new Error(`rax migrate exited with ${result.status} in ${directory}.`);
    }
    return JSON.parse(result.stdout).payload;
  };
  const report = run();
  console.log(`\n[rehearsal] migrate ${directory}: ${report.rewritten.length} rewritten, ${report.moved.length} moved, ` +
    `${report.deleted.length} deleted, ${report.reported.length} reported`);
  for (const item of report.reported)
    console.log(`  reported ${item.path}:${item.line}: ${item.text}${item.suggestion ? ` -> ${item.suggestion}` : ""} (${item.reason})`);
  if (report.rewritten.length === 0) throw new Error(`rax migrate rewrote nothing in ${directory}.`);
  commit(directory, "rax migrate");
  const again = run();
  if (!again.nothingToDo)
    throw new Error(`rax migrate's second run in ${directory} still changed ${again.rewritten.map(file => file.path).join(", ")}.`);
  // No project file keeps a former package ID (the old-name guards would stop the build with RAXBRIDGE085).
  const former = /Include="Runic\.[A-Z]/; // rax-rename: keep
  for (const file of git(directory, "ls-files", "*.csproj", "*.props", "*.targets").split("\n").filter(Boolean)) {
    if (former.test(readFileSync(join(directory, file), "utf8"))) throw new Error(`${file} still references a former package ID.`);
  }
  return report;
}

// The manual step migrate's report names after a restore: a direct reference that this release's packages need newer
// (NU1605, a downgrade; the 0.24 templates pinned Microsoft.Extensions.DependencyInjection 10.0.14) is raised to the
// version NuGet names. Returns whether it raised one.
function raiseDowngrades(directory, project, env) {
  const result = spawnSync("dotnet", ["restore", project], { cwd: directory, env, encoding: "utf8" });
  const output = result.stdout + result.stderr;
  const raised = new Map();
  for (const [, file, id, needed] of output.matchAll(/^(\S+\.csproj) : error NU1605: Warning As Error: Detected package downgrade: (\S+) from (\S+) to \S+\./gm))
    raised.set(`${file} ${id}`, { file, id, needed });
  for (const { file, id, needed } of raised.values())
    step(`raise ${id} to ${needed} (NU1605)`, "dotnet", ["add", file, "package", id, "--version", needed, "--no-restore"], { cwd: directory, env });
  if (result.status !== 0 && raised.size === 0) {
    process.stderr.write(output);
    throw new Error(`dotnet restore ${project} failed with exit code ${result.status}.`);
  }
  return raised.size > 0;
}

// The package manager of a frontend, by its lock file, and the install that updates the lock to the migrated names.
function install(frontend, env) {
  const has = name => existsSync(join(frontend, name));
  const [command, args] = has("bun.lock") ? ["bun", ["install"]]
    : has("pnpm-lock.yaml") ? ["pnpm", ["install", "--no-frozen-lockfile"]]
    : ["npm", ["install", "--no-audit", "--no-fund"]];
  step(`install ${frontend}`, command, args, { cwd: frontend, env });
}

// The previous release's template package, downloaded into `directory`. The rename's step R6 unlisted every version of
// the former IDs (D079.34), and `dotnet new install <id>::<version>` finds a version through nuget.org's search, which
// leaves unlisted versions out. The flat container still serves the file; the registration's catalog entry holds
// nuget.org's SHA-512 of it, which the download must match.
// It retries a dropped request, a 429 and a 5xx a few times itself: importing eng/release/registry.mjs's fetchRegistry
// would make the release tooling an input of the views job, which runs this script's `examples` (eng/ci/plan.mjs).
export async function previousTemplates(directory, { fetchImpl = fetch, sleep = Bun.sleep, attempts = 5 } = {}) {
  const id = PREVIOUS_TEMPLATES.toLowerCase();
  const read = async url => {
    for (let attempt = 1; ; attempt++) {
      let response;
      try { response = await fetchImpl(url, { signal: AbortSignal.timeout(30000) }); }
      catch (error) { if (attempt >= attempts) throw error; }
      if (response && (response.ok || (response.status !== 429 && response.status < 500) || attempt >= attempts)) {
        if (!response.ok) throw new Error(`GET ${url}: HTTP ${response.status}`);
        return response;
      }
      await sleep(Math.min(15000, 1000 * 2 ** attempt));
    }
  };
  const leaf = await (await read(`${REGISTRATION}/${id}/${PREVIOUS}.json`)).json();
  const catalog = typeof leaf.catalogEntry === "string" ? leaf.catalogEntry : leaf.catalogEntry?.["@id"];
  if (!catalog) throw new Error(`nuget.org's registration of ${PREVIOUS_TEMPLATES} ${PREVIOUS} names no catalog entry.`);
  const entry = await (await read(catalog)).json();
  if (entry.packageHashAlgorithm !== "SHA512" || !entry.packageHash)
    throw new Error(`${catalog} has no SHA512 packageHash (packageHashAlgorithm ${entry.packageHashAlgorithm}).`);
  const url = `${FLAT}/${id}/${PREVIOUS}/${id}.${PREVIOUS}.nupkg`;
  const bytes = Buffer.from(await (await read(url)).arrayBuffer());
  const hash = createHash("sha512").update(bytes).digest("base64");
  if (hash !== entry.packageHash)
    throw new Error(`${url} has SHA-512 ${hash}, not nuget.org's packageHash ${entry.packageHash} (${catalog}).`);
  const file = join(directory, `${id}.${PREVIOUS}.nupkg`);
  writeFileSync(file, bytes);
  console.log(`\n[rehearsal] ${PREVIOUS_TEMPLATES} ${PREVIOUS}: ${url} (${bytes.length} bytes) matches nuget.org's SHA-512 ${hash}`);
  return file;
}

async function templates(packageDirectory) {
  const version = workspace.version;
  const nuget = resolve(packageDirectory, "nuget");
  const archive = name => resolve(packageDirectory, "npm", `${name.replace("@", "").replace("/", "-")}-${version}.tgz`);
  const archives = workspace.npm.map(entry => archive(entry.name));
  for (const required of [resolve(nuget, `RunicArtifex.Tool.${version}.nupkg`), ...archives])
    if (!existsSync(required)) throw new Error(`Missing candidate ${required}; run bun run pack first.`);
  const { trainFeedNpm } = await import("./train-feed.mjs");
  const trainArchives = Object.values(trainFeedNpm()).map(item => item.file);

  const work = mkdtempSync(join(tmpdir(), "rax-migrate-rehearsal-"));
  const env = {
    ...process.env,
    DOTNET_CLI_HOME: join(work, "dotnet-home"),
    NUGET_PACKAGES: process.env.RAX_REHEARSAL_NUGET_PACKAGES || join(work, "nuget"),
    BUN_INSTALL_CACHE_DIR: join(work, "bun-cache"),
    npm_config_cache: join(work, "npm-cache"),
    DOTNET_NOLOGO: "1",
    DOTNET_CLI_TELEMETRY_OPTOUT: "1",
  };
  let registry;
  try {
    // A NuGet.config above the projects, as a user's configuration would supply the candidate feed.
    const sources = [["rax-candidate", nuget], ...(process.env.RAX_TRAIN_FEED ? [["rax-train-feed", process.env.RAX_TRAIN_FEED]] : []),
      ["nuget.org", "https://api.nuget.org/v3/index.json"]];
    writeFileSync(join(work, "NuGet.config"), `<?xml version="1.0" encoding="utf-8"?>\n<configuration>\n  <packageSources>\n    <clear />\n${
      sources.map(([key, value]) => `    <add key="${key}" value="${value}" />\n`).join("")}  </packageSources>\n</configuration>\n`);
    const tools = join(work, "tools");
    step("install the candidate RunicArtifex.Tool", "dotnet", ["tool", "install", "RunicArtifex.Tool", "--version", version,
      "--tool-path", tools, "--configfile", join(work, "NuGet.config")], { cwd: work, env });
    const rax = [join(tools, process.platform === "win32" ? "rax.exe" : "rax")];
    const hive = join(work, "hive");
    step(`install the ${PREVIOUS} templates`, "dotnet", ["new", "install", await previousTemplates(work), "--debug:custom-hive", hive],
      { cwd: work, env });

    const ready = join(work, "registry.url");
    registry = spawn("bun", [resolve(root, "tests/templates/template-npm-registry.mjs"), ready, ...archives, ...trainArchives],
      { stdio: "inherit", env });
    for (let attempt = 0; attempt < 200 && !existsSync(ready); attempt++) await Bun.sleep(50);
    const registryUrl = readFileSync(ready, "utf8").trim();

    for (const output of templateOutputs) {
      const directory = join(work, output.name);
      step(`create ${output.name}`, "dotnet", ["new", "runic-app", "-o", directory, "-n", output.name, ...output.options,
        "--debug:custom-hive", hive], { cwd: work, env }); // rax-rename: keep
      if (output.view) {
        const app = output.options.includes("--library") ? join(directory, output.name) : directory;
        step(`add the ${output.view} view`, "dotnet", ["new", "runic-view", "-n", output.view, "--debug:custom-hive", hive], // rax-rename: keep
          { cwd: app, env });
      }
      git(directory, "init", "-q");
      commit(directory, `${PREVIOUS} template output`);
      migrate(rax, directory, env);

      const app = output.options.includes("--library") ? join(directory, output.name) : directory;
      // A library output is one JavaScript workspace at its root, which holds the lock file; otherwise the frontend is.
      const frontends = [output.options.includes("--library") ? directory : join(app, "Frontend")]
        .filter(path => existsSync(join(path, "package.json")));
      for (const frontend of frontends) {
        // The candidates' registry, which serves the independently released Runic packages (the Translations Vite
        // plugin) from npm: their tarballs are on npm's host, which npm 12 installs only with allow-remote.
        writeFileSync(join(frontend, ".npmrc"), `${existsSync(join(frontend, ".npmrc")) ? readFileSync(join(frontend, ".npmrc"), "utf8") : ""}` +
          `@runic-artifex:registry=${registryUrl}\nfetch-timeout=60000\nallow-remote=all\n`);
        install(frontend, env);
      }
      step(`tool restore ${output.name}`, "dotnet", ["tool", "restore"], { cwd: directory, env });
      const solution = readdirSync(directory).find(name => name.endsWith(".slnx"));
      const project = solution ?? join(app, `${output.name}.csproj`);
      for (let round = 0; round < 3 && raiseDowngrades(directory, project, env); round++);
      step(`build ${output.name}`, "dotnet", ["build", project, "-c", "Release"], { cwd: directory, env });
      if (output.options.includes("--tests"))
        step(`test ${output.name}`, "dotnet", ["test", "--project", `${output.name}.Tests`], { cwd: directory, env });
    }
    console.log(`\n[rehearsal] ${templateOutputs.map(output => output.name).join(" and ")} (${PREVIOUS} templates) migrated, built and passed their tests on ${version}.`);
  } finally {
    registry?.kill();
    rmSync(work, { recursive: true, force: true });
  }
}

// The examples build inside this repository, with switches of its own build that a project copied out of it does not
// have (RunicImportDesktopTargets: import the Desktop targets that a package reference would bring). They are internal
// names, which migrate rightly leaves; the rehearsal renames the ones this checkout's build reads by their new name.
function repositorySwitches(examples) {
  const build = ["Directory.Build.props", "Directory.Build.targets", ...readdirSync(resolve(root, "eng/build")).map(name => `eng/build/${name}`)]
    .filter(path => /\.(props|targets)$/.test(path)).map(path => readFileSync(resolve(root, path), "utf8")).join("\n");
  const former = /(?<![A-Za-z0-9_])(_?)Runic([A-Z][A-Za-z0-9_]*)/g; // rax-rename: keep
  for (const file of git(examples, "ls-files", "*.csproj", "*.props", "*.targets").split("\n").filter(Boolean)) {
    const path = join(examples, file);
    const text = readFileSync(path, "utf8");
    const renamed = text.replace(former, (name, underscore, rest) => {
      if (!new RegExp(`(?<![A-Za-z0-9_])${underscore}Rax${rest}(?![A-Za-z0-9_])`).test(build)) return name;
      console.log(`[rehearsal] ${file}: the repository's build switch ${name} -> ${underscore}Rax${rest}`);
      return `${underscore}Rax${rest}`;
    });
    if (renamed !== text) writeFileSync(path, renamed);
  }
}

function examples() {
  if (spawnSync("git", ["rev-parse", "-q", "--verify", `refs/tags/v${PREVIOUS}`], { cwd: root }).status !== 0)
    step(`fetch v${PREVIOUS}`, "git", ["fetch", "--no-tags", "--depth=1", "origin", `+refs/tags/v${PREVIOUS}:refs/tags/v${PREVIOUS}`], { cwd: root });
  const work = mkdtempSync(join(tmpdir(), "rax-migrate-examples-"));
  try {
    const previous = join(work, "repository");
    mkdirSync(previous);
    // The examples as 0.24.0 shipped them, in a repository of their own: migrate wants a clean Git tree.
    execFileSync("bash", ["-c", 'git -C "$1" archive "v$2" examples | tar -x -C "$3"', "_", root, PREVIOUS, previous]);
    git(previous, "init", "-q");
    commit(previous, `${PREVIOUS} examples`);
    const tool = ["dotnet", "run", "--project", resolve(root, "tools/RunicArtifex.Tool/RunicArtifex.Application.Tool.csproj"), "-c", "Release", "--"];
    migrate(tool, join(previous, "examples"));
    repositorySwitches(join(previous, "examples"));
    rmSync(resolve(root, "examples"), { recursive: true, force: true });
    cpSync(join(previous, "examples"), resolve(root, "examples"), { recursive: true });
    for (const suite of exampleSuites) {
      const frontends = readdirSync(resolve(root, suite, "..")).map(name => resolve(root, suite, "..", name, "package.json"))
        .filter(existsSync).map(path => resolve(path, ".."));
      for (const frontend of frontends) install(frontend, process.env);
      step(`test ${suite}`, "dotnet", ["run", "--project", resolve(root, suite), "-c", "Release", "-p:RestoreLockedMode=false"], { cwd: root });
    }
    console.log(`\n[rehearsal] ${PREVIOUS}'s examples migrated and their suites passed on this checkout.`);
  } finally {
    rmSync(work, { recursive: true, force: true });
  }
}

if (import.meta.main) {
  const [command, argument] = process.argv.slice(2);
  if (command === "templates") await templates(resolve(argument ?? resolve(root, "artifacts/packages")));
  else if (command === "examples") examples();
  else {
    console.error("Usage: bun eng/ci/migrate-rehearsal.mjs templates [<package-directory>] | examples");
    process.exit(2);
  }
}
