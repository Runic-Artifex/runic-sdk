// The size budgets (tests/scaling/README.md, "NativeAOT size" and "Framework-dependent size"): publishes the fixtures
// for linux-x64 with NativeAOT and an mstat file — the CS-WebUI fixture (Fixture/AotSize.csproj) with no fixture
// ViewModel and at each size of its aot/ budget entries, the RunicArtifex.Desktop host (DesktopFixture) and the CS-WebUI
// fixture with Translations (TranslationsFixture) with none — reads each mstat with MstatReader, then publishes the
// CS-WebUI and Desktop fixtures framework-dependent (-r linux-x64 --self-contained false) and attributes their files,
// and checks the aot/ and fdd/ entries of tests/scaling/budgets.json.
//   bun tests/scaling/aot-size/measure.mjs [--update] [--base <revision>] [--keep] [--rid <rid>]
// --update records the results and rewrites the aot/ and fdd/ entries' measured and limit (and each fdd/ entry's bytes
// per file), as bun run scaling --update does for the managed suite. --base lists the budgets that changed against that revision. --keep keeps the published
// applications and mstat files under artifacts/scaling/aot-size/ (by default only results.json stays). --rid measures
// another runtime, such as win-x64 or osx-arm64, and only reports: the budgets gate linux-x64 (D064.5, D064.25). The
// report goes to standard output and, in GitHub Actions, to the job summary.
import { spawnSync } from "node:child_process";
import { appendFileSync, closeSync, copyFileSync, existsSync, mkdirSync, openSync, readdirSync, readFileSync, readSync, rmSync, statSync, writeFileSync } from "node:fs";
import { relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { baseBudgets, report, suiteCases } from "../report.mjs";
import { format, updatedBudgets } from "../run.mjs";
import { viewModelsSource } from "./fixture.mjs";

const root = resolve(fileURLToPath(import.meta.url), "../../../..");
const budgetsFile = resolve(root, "tests/scaling/budgets.json");
const reader = resolve(root, "tests/scaling/aot-size/MstatReader/MstatReader.csproj");
const output = resolve(root, "artifacts/scaling/aot-size");
export const resultsFile = resolve(output, "results.json");
// The budgets' runtime; another --rid only reports.
const gatedRid = "linux-x64";
const ridIndex = process.argv.indexOf("--rid");
const rid = ridIndex >= 0 ? process.argv[ridIndex + 1] : gatedRid;

// Runic Artifex's publish feature switches (#1456): every trimmed or NativeAOT publish of a RunicArtifex.Desktop application turns them
// off, in Release (RaxDevelopmentOnlyViews=auto). ILC must receive each as a --feature: line of its response file.
export const publishFeatureSwitches = [
  "RunicArtifex.Application.Views.Blobs=false",
  "RunicArtifex.Application.Views.Desktop.DevelopmentAssets=false",
  "RunicArtifex.Application.DevelopmentServerForwarding=false",
  "RunicArtifex.Desktop.WebUiRemoteDebugging=false",
  "RunicArtifex.Application.Views.DevelopmentOnlyViews=false",
];

// The published fixtures: each metric names one. All share the ViewModels that fixture.mjs writes. A fixture with
// features has its ILC response file checked for them: the Desktop fixture on net10.0 (ILC 10, whose feature settings
// PrepareForILLink computes) and on net11.0 (ILC 11, _PrepareTrimConfiguration; D088.1), whose build also checks that
// the Bridge generator, a net10.0 tool, loads a net11.0 application with the .NET 10 runtime installed too (#1457).
export const fixtures = {
  views: { directory: "Fixture", assembly: "AotSize" },
  desktop: { directory: "DesktopFixture", assembly: "AotSizeDesktop", features: publishFeatureSwitches },
  "desktop-net11": { directory: "Net11Fixture", assembly: "AotSizeNet11", targetFramework: "net11.0", features: publishFeatureSwitches, bridges: ["Shell"], beside: "10" },
  "views-translations": { directory: "TranslationsFixture", assembly: "AotSizeTranslations" },
};

// The Runic Artifex --feature: lines of an ILC response file.
export const raxFeatures = rsp => rsp.split(/\r?\n/).filter(line => line.startsWith("--feature:RunicArtifex.")).map(line => line.slice("--feature:".length));

// What a fixture's publish lacks: its features in the ILC response file, its generated Bridges, and for #1457 the
// .NET runtime that must be installed beside the one the application targets. Each problem is one message.
export function publishProblems(name, { features = [], bridges = [], beside }, { rsp, generated, runtimes }) {
  const problems = [];
  const present = new Set(raxFeatures(rsp ?? ""));
  const missing = features.filter(feature => !present.has(feature));
  if (rsp === null && features.length) problems.push(`${name}: ILC wrote no response file.`);
  else if (missing.length) problems.push(`${name}: ILC's response file lacks the feature switches ${missing.join(", ")} (#1456).`);
  for (const bridge of bridges)
    if (!generated.some(file => file.endsWith(`.${bridge}.Bridge.g.cs`)))
      problems.push(`${name}: the Bridge generator wrote no ${bridge} Bridge (#1457).`);
  if (beside && !runtimes.some(line => line.startsWith(`Microsoft.NETCore.App ${beside}.`)))
    problems.push(`${name}: the .NET ${beside} runtime is not installed, so the check does not cover a generator that runs on it (#1457).`);
  return problems;
}

// A metric is an improvement when it is below this share of its limit (as ScalingBudgets.cs).
const improvementShare = 0.75;

// The fixture's ViewModels, and the records of #901's metric: types that instantiate a type of the Bridge's
// generated-code support API over a fixture ViewModel, also inside another generic (a Dictionary of descriptors).
const viewModel = /\bAotSize\.Models\.Vm\d+(?!\w)/;
// The generated Bridge of a fixture ViewModel and its nested types (D072.15): its methods are the per-ViewModel code.
const viewModelBridge = /\bGenerated\.Bridges\.Vm\d+Bridge(?!\w)/;
const generatedGeneric = /RunicArtifex\.Application\.Views\.Generated\.[\w.+]*<[^\t]*\bAotSize\.Models\.Vm\d+(?!\w)/;

// Runic Artifex's async state machines (#1460): the compiler-generated state machine types (`<Method>d__N`) of a Runic Artifex assembly
// that an async method builder or state machine box is instantiated over. With runtime async, which the packages'
// net11.0 build uses, async methods have none; async iterators and `async void` methods keep theirs.
const stateMachineType = />d__\d+(?:<.*>)?$/;
const asyncMachinery = /AsyncStateMachineBox|Async(?:Task|ValueTask|Void|Iterator)MethodBuilder|PoolingAsyncValueTaskMethodBuilder/;

// The mstat records that an assembly owns: its code, type nodes, frozen objects (preinitialized statics and string
// literals) and RVA field data. Blobs (metadata, stack-trace mapping, hashtables) have no owner, and
// DeduplicatedMethods records carry node ids, not sizes.
const ownedKinds = new Set(["Methods", "Types", "FrozenObjects", "RvaFields"]);

// The measurements of one build from its executable size and its mstat records (MstatReader: kind, size, owner, name).
// assemblyBytes sums the owned records per owner assembly; a generic instantiation belongs to its definition's.
export function measurement(executableBytes, records) {
  const result = { executableBytes, viewModelTypes: 0, viewModelTypeBytes: 0, generatedGenericTypes: 0, viewModelMethodBytes: 0, viewModelBridgeMethods: 0, types: 0, raxAsyncStateMachines: 0, assemblyBytes: {} };
  const raxStateMachines = new Set();
  const machinery = [];
  for (const line of records.split("\n")) {
    const [kind, size, owner, name] = line.split("\t");
    if (owner && ownedKinds.has(kind)) result.assemblyBytes[owner] = (result.assemblyBytes[owner] ?? 0) + Number(size);
    if (name && asyncMachinery.test(name)) machinery.push(name);
    if (kind === "Types") {
      result.types++;
      if (owner?.startsWith("RunicArtifex.") && stateMachineType.test(name)) raxStateMachines.add(name);
      if (viewModel.test(name)) {
        result.viewModelTypes++;
        result.viewModelTypeBytes += Number(size);
      }
      if (generatedGeneric.test(name)) result.generatedGenericTypes++;
    } else if (kind === "Methods") {
      if (viewModel.test(name)) result.viewModelMethodBytes += Number(size);
      if (viewModelBridge.test(name)) result.viewModelBridgeMethods++;
    }
  }
  for (const stateMachine of raxStateMachines)
    if (machinery.some(name => name.includes(stateMachine))) result.raxAsyncStateMachines++;
  return result;
}

// Framework assemblies that a Runic Artifex application must not contain on linux-x64 (D072.2): the HTTP client and TLS chain
// that HttpListener and HttpClient brought in. Their budgets have limit 0 and name the regression at once.
export const frameworkSentinels = ["System.Net.Http", "System.Net.Security"];
// The Runic Artifex assemblies of the CS-WebUI fixture with a budget of their own, so that a regression names its package.
export const raxAssemblies = ["RunicArtifex.Application.Views", "RunicArtifex.Navigation", "RunicArtifex.Application.Views.CsWebUi", "RunicArtifex.Assets"];

const owned = assembly => build => build.assemblyBytes[assembly] ?? 0;

// The value of each aot/ metric: its fixture, and its value in a build with `count` ViewModels, where `baseline` is
// that fixture's build without any.
export const metrics = {
  // The executable bytes above the build without fixture ViewModels.
  "aot/bridge/executable-bytes": { fixture: "views", value: (build, baseline) => build.executableBytes - baseline.executableBytes },
  "aot/bridge/view-model-types": { fixture: "views", value: build => build.viewModelTypes },
  "aot/bridge/generated-generic-types": { fixture: "views", value: build => build.generatedGenericTypes },
  "aot/bridge/view-model-methods": { fixture: "views", value: build => build.viewModelBridgeMethods },
  "aot/executable-bytes": { fixture: "views", value: build => build.executableBytes },
  ...Object.fromEntries(frameworkSentinels.map(assembly => [`aot/framework/${assembly}`, { fixture: "views", value: owned(assembly) }])),
  ...Object.fromEntries(raxAssemblies.map(assembly => [`aot/assembly/${assembly}`, { fixture: "views", value: owned(assembly) }])),
  "aot/desktop/executable-bytes": { fixture: "desktop", value: build => build.executableBytes },
  "aot/desktop-net11/executable-bytes": { fixture: "desktop-net11", value: build => build.executableBytes },
  // Runic Artifex's async state machines in a net11.0 application, whose net11.0 package assets are compiled with runtime async
  // (#1460): only the async iterators' remain.
  "aot/desktop-net11/rax-async-state-machines": { fixture: "desktop-net11", value: build => build.raxAsyncStateMachines },
  ...Object.fromEntries(frameworkSentinels.map(assembly => [`aot/desktop/framework/${assembly}`, { fixture: "desktop", value: owned(assembly) }])),
  "aot/views-translations/executable-bytes": { fixture: "views-translations", value: build => build.executableBytes },
  // Framework-dependent (publish "fdd"): the files each metric counts, and their bytes are its value. The whole folder,
  // which is what a package consumer's publish holds (FD5, D072.19), and the files that belong to another operating
  // system (FD1, D072.9; for project references too, sdk#1151).
  "fdd/folder-bytes": { fixture: "views", publish: "fdd", files: build => build.files },
  "fdd/other-os-bytes": { fixture: "views", publish: "fdd", files: build => otherOsFiles(build.files) },
  "fdd/desktop/folder-bytes": { fixture: "desktop", publish: "fdd", files: build => build.files },
  "fdd/desktop/other-os-bytes": { fixture: "desktop", publish: "fdd", files: build => otherOsFiles(build.files) },
};

// The framework-dependent publish (FDD-6, fdd-size-0.22.md §7.2), from attribute.py and offos.py of that research.
// A file's category, as attribute.py has them; files: [{ path, bytes, native }], path relative with "/".
export function category(path, assembly, native = false) {
  const name = path.split("/").at(-1);
  if (/\.(pdb|dbg)$/i.test(name)) return "pdb";
  if (/\.xml$/i.test(name)) return "xml-doc";
  if (/(^|\/)(www|wwwroot)\//.test(path)) return "www";
  if (/^BridgeCodegen|\.Generators?\.dll$|\.Compiler\.dll$|\.Analyzers?\.dll$/i.test(name)) return "tool";
  if (/\.(deps|runtimeconfig)\.json$/.test(name)) return "deps-runtimeconfig";
  if (name === assembly || name === `${assembly}.exe`) return "apphost";
  if (name === `${assembly}.dll`) return "app";
  if (native || /^runtimes\//.test(path)) return "native";
  // The SDK's own assemblies (RunicArtifex.*), not the forks published under the same prefix, which count as third-party
  // as before the rename.
  if (/^RunicArtifex\.(?!DynamicData|ReactiveUI\.Validation)/.test(name)) return "rax";
  if (/^(Microsoft|System)\./.test(name)) return "ms-extensions";
  if (/\.dll$/i.test(name)) return "third-party";
  return "other";
}

// The operating system that a file belongs to, or null for a file every one needs (offos.py, narrowed to what FD1
// guarantees today). A RID-specific publish leaves out the other operating systems' RunicArtifex.Platform providers, and on
// Windows and macOS the Linux-only Tmds.DBus.Protocol and GirCore bindings (RunicArtifex.Platform.targets). RunicArtifex.Desktop.Gtk4
// is not counted as Linux-only: FD1 still copies it everywhere (sdk#1150). Native files of another runtime: those
// under runtimes/<rid>/, Mach-O libraries (.dylib), native PE images (.dll, .exe) and ELF libraries (.so).
const ridOs = rid => ({ win: "windows", osx: "macos", linux: "linux" })[rid.split(/[-.]/)[0]] ?? null;
export function fileOs(file) {
  const parts = file.path.split("/");
  const name = parts.at(-1);
  if (parts[0] === "runtimes" && parts.length > 2) return ridOs(parts[1]);
  if (/^RunicArtifex\.Platform\.Windows(\..*)?\.dll$/.test(name)) return "windows";
  if (/^RunicArtifex\.Platform\.MacOS(\..*)?\.dll$/.test(name)) return "macos";
  if (/^(RunicArtifex\.Platform\.Linux(\..*)?|Tmds\.DBus\.Protocol|GirCore\..*)\.dll$/.test(name)) return "linux";
  if (/\.dylib$/.test(name)) return "macos";
  if (/\.so(\.\d+)*$/.test(name)) return "linux";
  if (file.native === "pe") return "windows";
  return null;
}
export const otherOsFiles = (files, os = ridOs(rid)) => files.filter(file => { const owner = fileOs(file); return owner !== null && owner !== os; });
export const folderBytes = files => files.reduce((sum, file) => sum + file.bytes, 0);

// A native image's format from its first bytes: "pe" for a PE without a CLI header (not a managed assembly), "elf" or
// "macho", otherwise null.
export function nativeFormat(header) {
  if (header.length >= 4 && header[0] === 0x7f && header[1] === 0x45 && header[2] === 0x4c && header[3] === 0x46) return "elf";
  const magic = header.length >= 4 ? header.readUInt32LE(0) : 0;
  if ([0xfeedfacf, 0xfeedface, 0xbebafeca, 0xcafebabe].includes(magic)) return "macho";
  if (header.length < 0x40 || header[0] !== 0x4d || header[1] !== 0x5a) return null;
  const pe = header.readUInt32LE(0x3c);
  if (pe + 24 + 2 > header.length || header.readUInt32LE(pe) !== 0x00004550) return null;
  const optional = pe + 24;
  const cli = optional + (header.readUInt16LE(optional) === 0x10b ? 96 : 112) + 14 * 8;
  if (cli + 8 > header.length) return null;
  return header.readUInt32LE(cli + 4) ? null : "pe";
}

// Every file of a publish folder: its path relative to it, its bytes and its native format.
export function folderFiles(directory) {
  const files = [];
  const header = Buffer.alloc(4096);
  for (const entry of readdirSync(directory, { recursive: true, withFileTypes: true })) {
    if (!entry.isFile()) continue;
    const full = resolve(entry.parentPath, entry.name);
    const descriptor = openSync(full, "r");
    const read = readSync(descriptor, header, 0, header.length, 0);
    closeSync(descriptor);
    files.push({ path: relative(directory, full).split("\\").join("/"), bytes: statSync(full).size, native: nativeFormat(header.subarray(0, read)) });
  }
  return files.sort((a, b) => a.path < b.path ? -1 : a.path > b.path ? 1 : 0);
}

// The files of a failed fdd/ metric that grew against the bytes per file that --update recorded, the new ones
// included, largest growth first: what names the regression, as the aot/assembly/ budgets name a package.
export function grownFiles(files, recorded = {}) {
  const now = Object.fromEntries(files.map(file => [file.path, file.bytes]));
  return Object.entries(now).map(([path, bytes]) => ({ path, bytes, before: recorded[path] ?? null, growth: bytes - (recorded[path] ?? 0) }))
    .filter(file => file.growth > 0).sort((a, b) => b.growth - a.growth || (a.path < b.path ? -1 : 1));
}
export const describeGrowth = file => `${file.path} ${file.before === null ? `new, ${file.bytes} B` : `${file.before} → ${file.bytes} B (+${file.growth})`}`;

// Checks one metric as ScalingBudgets.Check does. A "total" has no growth class: only its limit at the larger size.
export function check(name, entry, values, updating = false) {
  const { class: growth = "", sizes, limit, margin = 0, slack = 0, noise = 0 } = entry;
  const [small, large] = values;
  const k = sizes[1] / sizes[0];
  const factor = { "O(1)": 1, "O(n)": k, "O(n²)": k * k, total: null }[growth];
  let failure = null;
  const notes = [];
  if (factor === undefined) failure = `${name}: unknown class '${growth}' in budgets.json`;
  else if (factor !== null) {
    // noise: how far each measurement may sit off the true line (section alignment); the factor amplifies it at the
    // smaller size, so it is added there before the factor applies, and once more at the larger size.
    const upper = (small + noise) * factor * (1 + margin) + slack + noise;
    if (large > upper) failure = `${name} grows faster than ${growth}: ${small} at ${sizes[0]}, ${large} at ${sizes[1]} (at most ${Math.round(upper * 100) / 100}).`;
    else if (factor > 1 && large < 0.5 * factor * small * (1 - margin)) notes.push(`grows slower than ${growth}`);
  }
  // The limit is recorded from one measurement (plus the margin), so a metric with section-alignment noise may sit one
  // alignment step above it on another build of the same code: the limit allows the same noise as the growth check.
  if (!failure && limit === undefined) failure = `${name} has no limit in budgets.json; run bun tests/scaling/aot-size/measure.mjs --update.`;
  else if (!failure && large > limit + noise) failure = `${name} is ${large} at ${sizes[1]}, over its limit ${limit}${noise ? ` (+ ${noise} noise)` : ""}.`;
  else if (limit !== undefined && large < improvementShare * limit) notes.push(`below ${improvementShare * 100} % of its limit ${limit}`);
  const status = updating ? "recorded" : failure ? "failed" : notes.length ? "improved" : "ok";
  return {
    result: { class: growth, sizes, values, limit: limit ?? null, margin: margin || null, status, message: failure ?? (notes.join("; ") || null) },
    failure: updating && factor !== undefined ? null : failure,
  };
}

// Checks an fdd/ metric, measured once (sizes [0, 0]), as check() does a total, and names the files behind a failure:
// for a folder, those that grew against the bytes per file that --update recorded; for another OS's bytes, every such
// counted file. The result carries the counted files' bytes, which --update records.
export function frameworkDependentCheck(name, entry, files, updating = false) {
  const value = files.reduce((sum, file) => sum + file.bytes, 0);
  const { result, failure } = check(name, entry, [value, value], updating);
  const recorded = files.length ? { files: Object.fromEntries(files.map(file => [file.path, file.bytes])) } : {};
  if (!failure) return { result: { ...result, ...recorded }, failure };
  const named = /other-os/.test(name) ? files.map(file => `${file.path} (${file.bytes} B)`) : grownFiles(files, entry.files).map(describeGrowth);
  const message = `${failure} ${/other-os/.test(name) ? "Files of another OS" : "Files that grew"}: ${named.join(", ") || "none against the recorded bytes per file"}.`;
  return { result: { ...result, message, ...recorded }, failure: message };
}

// The per-ViewModel table: each measurement at every size and its slope between the two largest sizes.
export function perViewModel(builds) {
  const counts = Object.keys(builds).map(Number).sort((a, b) => a - b);
  const [low, high] = counts.slice(-2);
  const rows = [
    ["Executable bytes", "executableBytes"],
    ["Type records naming a fixture ViewModel", "viewModelTypes"],
    ["`Generated.*<VM>` type records (#901's metric)", "generatedGenericTypes"],
    ["Type node bytes naming a fixture ViewModel", "viewModelTypeBytes"],
    ["Method node bytes naming a fixture ViewModel", "viewModelMethodBytes"],
    ["Method records of a fixture ViewModel's Bridge", "viewModelBridgeMethods"],
  ];
  const slope = key => Math.round((builds[high][key] - builds[low][key]) / (high - low));
  const lines = [
    "### Per bridged ViewModel", "",
    `| Measurement | ${counts.map(count => `K = ${count}`).join(" | ")} | Per ViewModel (K = ${low} → ${high}) |`,
    `| --- | ${counts.map(() => "---:").join(" | ")} | ---: |`,
    ...rows.map(([label, key]) => `| ${label} | ${counts.map(count => builds[count][key].toLocaleString("en-US")).join(" | ")} | ${slope(key).toLocaleString("en-US")} |`),
    "",
    `Executable bytes per ViewModel: ${(slope("executableBytes") / 1024).toFixed(1)} KiB. ${rid}, Release, \`PublishAot=true\`; K is the number of fixture ViewModels besides the shell.`,
  ];
  return { markdown: `${lines.join("\n")}\n`, slopes: Object.fromEntries(rows.map(([, key]) => [key, slope(key)])) };
}

// The framework-dependent publishes' bytes per category (attribute.py's).
export function frameworkDependentTable(builds) {
  const names = Object.keys(builds);
  if (!names.length) return "";
  const categories = [...new Set(names.flatMap(name => builds[name].files.map(file => file.category)))].sort();
  const sum = (name, predicate) => builds[name].files.filter(predicate).reduce((total, file) => total + file.bytes, 0).toLocaleString("en-US");
  const lines = [
    "### Framework-dependent publishes", "",
    `| Category | ${names.join(" | ")} |`, `| --- | ${names.map(() => "---:").join(" | ")} |`,
    ...categories.map(category => `| ${category} | ${names.map(name => sum(name, file => file.category === category)).join(" | ")} |`),
    `| **total** | ${names.map(name => sum(name, () => true)).join(" | ")} |`,
    `| another OS | ${names.map(name => sum(name, file => otherOsFiles([file]).length > 0)).join(" | ")} |`,
    "", `${rid}, Release, \`--self-contained false\`, K = 0; publish seconds: ${names.map(name => `${name} ${builds[name].publishSeconds}`).join(", ")}.`,
  ];
  return `${lines.join("\n")}\n`;
}

function run(command, args) {
  const started = Date.now();
  const result = spawnSync(command, args, { cwd: root, stdio: ["ignore", "inherit", "inherit"] });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`${command} ${args.join(" ")} exited with ${result.status}.`);
  return Date.now() - started;
}

// Publishes a fixture with `count` ViewModels and measures it.
function publish(name, count, keep) {
  const { directory: fixtureDirectory, assembly, targetFramework = "net10.0" } = fixtures[name];
  const project = resolve(root, "tests/scaling/aot-size", fixtureDirectory, `${assembly}.csproj`);
  const intermediate = resolve(root, "tests/scaling/aot-size", fixtureDirectory, `obj/Release/${targetFramework}/${rid}`);
  const mstat = resolve(intermediate, `native/${assembly}.mstat`);
  const rspFile = resolve(intermediate, `native/${assembly}.ilc.rsp`);
  rmSync(rspFile, { force: true });
  const executable = rid.startsWith("win-") ? `${assembly}.exe` : assembly;
  const models = resolve(output, "models");
  mkdirSync(models, { recursive: true });
  writeFileSync(resolve(models, "ViewModels.g.cs"), viewModelsSource(count));
  const directory = resolve(output, name === "views" ? `k${count}` : `${name}-k${count}`);
  rmSync(directory, { recursive: true, force: true });
  rmSync(mstat, { force: true });
  console.log(`Publishing the NativeAOT size fixture ${name} with ${count} ViewModels…`);
  const milliseconds = run("dotnet", ["publish", project, "-c", "Release", "-r", rid, "--self-contained", "true",
    "-p:PublishAot=true", "-p:IlcGenerateMstatFile=true", "-p:IlcTreatWarningsAsErrors=true", `-p:AotSizeModelsDirectory=${models}`,
    "-o", resolve(directory, "bin"), "--nologo", "-v:q"]);
  const records = spawnSync("dotnet", [resolve(root, "tests/scaling/aot-size/MstatReader/bin/Release/net10.0/MstatReader.dll"), mstat],
    { cwd: root, encoding: "utf8", maxBuffer: 1 << 28 });
  if (records.status !== 0) throw new Error(`MstatReader failed on ${mstat}: ${records.stderr}`);
  const build = { ...measurement(statSync(resolve(directory, "bin", executable)).size, records.stdout), publishSeconds: Math.round(milliseconds / 1000) };
  const generatedDirectory = resolve(intermediate, "rax-bridge");
  build.problems = publishProblems(name, fixtures[name], {
    rsp: existsSync(rspFile) ? readFileSync(rspFile, "utf8") : null,
    generated: existsSync(generatedDirectory) ? readdirSync(generatedDirectory) : [],
    runtimes: fixtures[name].beside ? spawnSync("dotnet", ["--list-runtimes"], { cwd: root, encoding: "utf8" }).stdout.split("\n") : [],
  });
  if (keep) {
    copyFileSync(mstat, resolve(directory, `${assembly}.mstat`));
    writeFileSync(resolve(directory, "records.tsv"), records.stdout);
  } else rmSync(directory, { recursive: true, force: true });
  console.log(`  ${build.executableBytes} bytes, ${build.viewModelTypes} ViewModel types, ${build.generatedGenericTypes} Generated.*<VM> types (${build.publishSeconds} s)`);
  return build;
}

// Publishes a fixture framework-dependent for the runtime, without fixture ViewModels, and lists its files.
function publishFrameworkDependent(name, keep) {
  const { directory: fixtureDirectory, assembly } = fixtures[name];
  const project = resolve(root, "tests/scaling/aot-size", fixtureDirectory, `${assembly}.csproj`);
  const models = resolve(output, "models");
  mkdirSync(models, { recursive: true });
  writeFileSync(resolve(models, "ViewModels.g.cs"), viewModelsSource(0));
  const directory = resolve(output, `fdd-${name}`);
  rmSync(directory, { recursive: true, force: true });
  console.log(`Publishing the ${name} fixture framework-dependent…`);
  const milliseconds = run("dotnet", ["publish", project, "-c", "Release", "-r", rid, "--self-contained", "false",
    `-p:AotSizeModelsDirectory=${models}`, "-o", directory, "--nologo", "-v:q"]);
  const files = folderFiles(directory).map(file => ({ ...file, category: category(file.path, assembly, file.native !== null) }));
  if (!keep) rmSync(directory, { recursive: true, force: true });
  const build = { files, publishSeconds: Math.round(milliseconds / 100) / 10 };
  console.log(`  ${folderBytes(files)} bytes, ${folderBytes(otherOsFiles(files))} of another OS (${build.publishSeconds} s)`);
  return build;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const args = process.argv.slice(2);
  const option = name => { const index = args.indexOf(name); return index >= 0 ? args[index + 1] : undefined; };
  const updating = args.includes("--update");
  const reportOnly = rid !== gatedRid;
  if (reportOnly && args.includes("--update")) throw new Error(`--update records the ${gatedRid} budgets; ${rid} only reports.`);
  const keep = args.includes("--keep");
  const revision = option("--base");

  const budgets = JSON.parse(readFileSync(budgetsFile, "utf8"));
  const allEntries = suiteCases(budgets.cases, "aot-size");
  for (const name of Object.keys(allEntries)) if (!metrics[name]) throw new Error(`budgets.json has ${name}, which measure.mjs does not measure.`);
  for (const name of Object.keys(metrics)) if (!allEntries[name]) throw new Error(`${name} has no entry in budgets.json. Add one with its class and sizes, then run --update.`);
  // Another runtime only reports the CS-WebUI fixture: the Desktop and Translations fixtures add publishes, not a gate.
  const entries = Object.fromEntries(Object.entries(allEntries).filter(([name]) => !reportOnly || metrics[name].fixture === "views"));
  // Per fixture, the build without fixture ViewModels, then every size of its entries.
  const counts = {};
  const frameworkDependent = new Set();
  for (const [name, entry] of Object.entries(entries)) {
    const { fixture, publish: kind } = metrics[name];
    if (kind === "fdd") {
      frameworkDependent.add(fixture);
      continue;
    }
    counts[fixture] = [...new Set([0, ...(counts[fixture] ?? []), ...entry.sizes])].sort((a, b) => a - b);
  }

  rmSync(resultsFile, { force: true });
  run("dotnet", ["build", reader, "-c", "Release", "--nologo", "-v:q"]);
  const builds = Object.fromEntries(Object.entries(counts).map(([fixture, sizes]) =>
    [fixture, Object.fromEntries(sizes.map(count => [count, publish(fixture, count, keep)]))]));
  const fddBuilds = Object.fromEntries([...frameworkDependent].map(fixture => [fixture, publishFrameworkDependent(fixture, keep)]));

  const results = {};
  const failures = Object.values(builds).flatMap(sizes => Object.values(sizes).flatMap(build => build.problems ?? []));
  for (const [name, entry] of Object.entries(entries)) {
    const { fixture, value, publish: kind, files } = metrics[name];
    if (kind === "fdd") {
      const { result, failure } = frameworkDependentCheck(name, entry, files(fddBuilds[fixture], entry), updating);
      results[name] = result;
      if (failure) failures.push(failure);
      continue;
    }
    const values = entry.sizes.map(size => value(builds[fixture][size], builds[fixture][0]));
    const { result, failure } = check(name, entry, values, updating);
    results[name] = result;
    if (failure) failures.push(failure);
  }
  const table = perViewModel(builds.views);
  mkdirSync(output, { recursive: true });
  const fddTable = frameworkDependentTable(fddBuilds);
  writeFileSync(resultsFile, `${JSON.stringify({ schema: 2, rid, cases: results, builds, frameworkDependent: fddBuilds, perViewModel: table.slopes }, null, 2)}\n`);

  if (reportOnly) {
    const values = ["| Metric | Values |", "| --- | ---: |",
      ...Object.entries(results).map(([name, result]) => `| \`${name}\` | ${result.values.map(value => value.toLocaleString("en-US")).join(" → ")} |`)];
    const summary = `## NativeAOT and framework-dependent size on ${rid}\n\nNot gated: the budgets gate ${gatedRid} (D064.5).\n\n${values.join("\n")}\n\n${table.markdown}\n${fddTable}`;
    console.log(summary);
    if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, summary);
    process.exit(0);
  }
  if (updating && failures.length === 0) {
    writeFileSync(budgetsFile, format(updatedBudgets(budgets, results)));
    console.log(`Updated ${budgetsFile} from ${Object.keys(results).length} results.`);
  }
  const current = suiteCases(JSON.parse(readFileSync(budgetsFile, "utf8")).cases, "aot-size");
  const base = revision ? suiteCases(baseBudgets(revision) ?? {}, "aot-size") : null;
  const { markdown, problems } = report({ results, budgets: current, base, requireAll: true, title: "NativeAOT and framework-dependent size budgets" });
  const summary = `${markdown}\n${table.markdown}\n${fddTable}`;
  console.log(summary);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, summary);
  for (const problem of [...failures, ...problems]) console.error(problem);
  process.exit(failures.length || problems.length ? 1 : 0);
}
