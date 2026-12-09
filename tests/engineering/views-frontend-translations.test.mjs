import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { homedir, tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { after, before, test } from "node:test";
import { root } from "../../eng/run.mjs";

// RaxApplicationFrontendTranslations mirrors Runic Artifex Translations' ESM into the frontend for a page that imports it
// without the Vite plugin (the rax-app template's --translations option, the multi-window example). These tests run
// the real RunicArtifex.Translations.Build targets and RunicArtifex.Translations.Tool tool of the repository's pins.
const viewsTargets = resolve(root, "packages/dotnet/RunicArtifex.Application.Views/build/RunicArtifex.Application.Views.targets");
const version = readFileSync(resolve(root, "Directory.Packages.props"), "utf8")
  .match(/<PackageVersion Include="RunicArtifex\.Translations\.Build" Version="([^"]+)"/)[1];
let directory;
let buildPackage;

function run(command, args, cwd) {
  const result = spawnSync(command, args, { cwd, encoding: "utf8" });
  return { status: result.status, output: `${result.stdout}${result.stderr}` };
}

before(() => {
  directory = mkdtempSync(join(tmpdir(), "rax-views-translations-"));
  mkdirSync(join(directory, ".config"));
  cpSync(resolve(root, ".config/dotnet-tools.json"), join(directory, ".config/dotnet-tools.json"));
  // During a train, Translations' release comes from the train feed (eng/ci/train-feed.mjs).
  const feed = process.env.RAX_TRAIN_FEED ? ["--add-source", process.env.RAX_TRAIN_FEED] : [];
  const restoredTool = run("dotnet", ["tool", "restore", ...feed], directory);
  assert.equal(restoredTool.status, 0, restoredTool.output);
  const packages = process.env.NUGET_PACKAGES || join(homedir(), ".nuget/packages");
  buildPackage = join(packages, "runicartifex.translations.build", version);
  if (!existsSync(buildPackage)) {
    // A cold NuGet cache: restore the package the targets come from.
    const restore = join(directory, "restore");
    mkdirSync(restore);
    writeFileSync(join(restore, "Restore.csproj"), `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><PackageReference Include="RunicArtifex.Translations.Build" Version="${version}" /></ItemGroup>
</Project>
`);
    const restored = run("dotnet", ["restore", "Restore.csproj", ...feed.map(item => item === "--add-source" ? "--source" : item),
      ...(feed.length ? ["--source", "https://api.nuget.org/v3/index.json"] : [])], restore);
    assert.equal(restored.status, 0, restored.output);
  }
  assert.ok(existsSync(buildPackage), `RunicArtifex.Translations.Build ${version} is in ${packages}`);
});

after(() => {
  rmSync(directory, { recursive: true, force: true });
});

function fixture(name, { catalog = "app", messages = "hello = Hello.\ngoodbye = Goodbye.\n", properties = "" } = {}) {
  const project = join(directory, name);
  const translations = join(project, "frontend/translations");
  mkdirSync(translations, { recursive: true });
  const app = {
    project,
    page: join(project, "frontend/.rax/translations"),
    catalog(name) {
      writeFileSync(join(translations, "rax.json"), JSON.stringify({
        schemaVersion: 1, catalog: name, code: { namespace: "App", className: "AppText" }, baseLocale: "en", locales: ["en"],
      }));
    },
    messages(text) {
      writeFileSync(join(translations, "en.ramf2"), text);
    },
  };
  app.catalog(catalog);
  app.messages(messages);
  const build = join(buildPackage, "build");
  writeFileSync(join(project, "App.proj"), `<Project>
  <Import Project="${build}/RunicArtifex.Translations.Build.props" />
  <PropertyGroup>
    <Configuration>Release</Configuration>
    <IntermediateOutputPath>obj/</IntermediateOutputPath>
    <RaxApplicationFrontendDirectory>$(MSBuildProjectDirectory)/frontend</RaxApplicationFrontendDirectory>
    <RaxTranslationsEmitEsm>true</RaxTranslationsEmitEsm>
    <RaxApplicationFrontendTranslations>true</RaxApplicationFrontendTranslations>
${properties}  </PropertyGroup>
  <ItemGroup>
    <RaxTranslationProject Include="frontend/translations/rax.json" />
  </ItemGroup>
  <Import Project="${viewsTargets}" />
  <Import Project="${build}/RunicArtifex.Translations.Build.targets" />
</Project>
`);
  return app;
}

function build({ project }, properties = []) {
  const result = run("dotnet", ["msbuild", join(project, "App.proj"), "-t:RaxTranslationsGenerateTranslationArtifacts",
    ...properties.map(property => `-p:${property}`), "-nologo", "-noAutoResponse", "-nodeReuse:false", "-v:m", "-clp:NoSummary"], project);
  const errors = [...new Set(result.output.split("\n").filter(line => / error [A-Z]+\d+:/.test(line))
    .map(line => line.replace(/\s*\[[^\]]*\]\s*$/, "").trim()))];
  return { ...result, errors };
}

const files = directory => existsSync(directory)
  ? readdirSync(directory, { recursive: true, withFileTypes: true }).filter(entry => entry.isFile())
    .map(entry => join(entry.parentPath, entry.name).slice(directory.length + 1).replaceAll("\\", "/")).sort()
  : [];
const messageModules = app => files(app.page).filter(file => file.startsWith("messages/r_"));
const moduleOf = key => `messages/r_${Buffer.from(key).toString("hex")}.js`;
const pageText = app => files(app.page).filter(file => file.endsWith(".js"))
  .map(file => readFileSync(join(app.page, file), "utf8")).join("\n");

test("the page's ESM follows a removed and a renamed message", () => {
  const app = fixture("follows");
  let result = build(app);
  assert.equal(result.status, 0, result.output);
  assert.deepEqual(messageModules(app), [moduleOf("goodbye"), moduleOf("hello")].sort());
  assert.ok(files(app.page).includes("web-module-manifest-v3.json"), files(app.page).join(", "));
  assert.match(pageText(app), /Goodbye\./);

  // Renamed: the old key's module goes, the new one comes.
  app.messages("hello = Hello.\nfarewell = Goodbye.\n");
  result = build(app);
  assert.equal(result.status, 0, result.output);
  assert.deepEqual(messageModules(app), [moduleOf("farewell"), moduleOf("hello")].sort());
  assert.doesNotMatch(readFileSync(join(app.page, "messages.d.ts"), "utf8"), /goodbye/);

  // Removed.
  app.messages("hello = Hello.\n");
  result = build(app);
  assert.equal(result.status, 0, result.output);
  assert.deepEqual(messageModules(app), [moduleOf("hello")]);
  assert.doesNotMatch(pageText(app), /Goodbye\./);

  // An up-to-date build, where the Translations tool does not run, keeps the mirror as it is.
  result = build(app);
  assert.equal(result.status, 0, result.output);
  assert.deepEqual(messageModules(app), [moduleOf("hello")]);
});

test("a renamed catalog's ESM folder replaces the old one", () => {
  const app = fixture("renamed-catalog");
  assert.equal(build(app).status, 0);
  const before = JSON.parse(readFileSync(join(app.page, "web-module-manifest-v3.json"), "utf8"));
  assert.equal(before.catalog, "app");
  app.catalog("notes");
  const result = build(app);
  assert.equal(result.status, 0, result.output);
  assert.equal(JSON.parse(readFileSync(join(app.page, "web-module-manifest-v3.json"), "utf8")).catalog, "notes");
  assert.deepEqual(messageModules(app), [moduleOf("goodbye"), moduleOf("hello")].sort());
});

test("RAXBRIDGE037: no ESM to copy, and a directory with other files", () => {
  const noEsm = fixture("no-esm");
  let result = build(noEsm, ["RaxTranslationsEmitEsm=false", "RaxTranslationsEmitJson=true"]);
  assert.notEqual(result.status, 0);
  assert.equal(result.errors.length, 1, result.output);
  assert.match(result.errors[0], /error RAXBRIDGE037: RaxApplicationFrontendTranslations is true, but the build wrote no Runic Artifex Translations ESM/);
  assert.deepEqual(files(noEsm.page), []);

  const occupied = fixture("occupied", { properties: "    <RaxApplicationFrontendTranslationsDirectory>frontend/src</RaxApplicationFrontendTranslationsDirectory>\n" });
  mkdirSync(join(occupied.project, "frontend/src"), { recursive: true });
  writeFileSync(join(occupied.project, "frontend/src/main.ts"), "export {};");
  result = build(occupied);
  assert.notEqual(result.status, 0);
  assert.match(result.errors.join("\n"), /error RAXBRIDGE037: RaxApplicationFrontendTranslationsDirectory .*frontend\/src\/ holds files but no Runic Artifex Translations ESM/);
  assert.equal(readFileSync(join(occupied.project, "frontend/src/main.ts"), "utf8"), "export {};", "Nothing is deleted.");
});

test("a catalog with errors leaves the mirror alone and reports only the catalog's errors", () => {
  const app = fixture("catalog-errors");
  assert.equal(build(app).status, 0);
  const mirrored = files(app.page);
  const manifest = readFileSync(join(app.page, "web-module-manifest-v3.json"), "utf8");
  app.messages("hello = {$\n");
  // In a C# project CoreCompile fails on these errors; this project has no compilation.
  const result = build(app);
  assert.match(result.output, /error RAXTR0066:/);
  assert.doesNotMatch(result.output, /RAXBRIDGE037/);
  assert.deepEqual(files(app.page), mirrored);
  assert.equal(readFileSync(join(app.page, "web-module-manifest-v3.json"), "utf8"), manifest);
});

// #1451: the Translations build and Vite plugin run 'dotnet tool run rax-translations', so the Views targets run
// 'dotnet tool restore' first (RaxViewsRestoreTranslationsTool, before PrepareForBuild) when the nearest tool manifest
// lists the tool. restore.mjs stands in for the command and records that it ran.
function restore({ project }, properties = []) {
  const result = run("dotnet", ["msbuild", join(project, "App.proj"), "-t:RaxViewsRestoreTranslationsTool",
    ...properties.map(property => `-p:${property}`), "-nologo", "-noAutoResponse", "-nodeReuse:false", "-v:m", "-clp:NoSummary"], project);
  const errors = [...new Set(result.output.split("\n").filter(line => / error [A-Z]+\d+:/.test(line))
    .map(line => line.replace(/\s*\[[^\]]*\]\s*$/, "").trim()))];
  return { ...result, errors };
}

function fakeRestore(app, exitCode) {
  writeFileSync(join(app.project, "restore.mjs"), `import { writeFileSync } from "node:fs";
writeFileSync("restored", "");
if (${exitCode}) { console.error("Version 0.0.999 of package RunicArtifex.Translations.Tool is not found in NuGet feeds."); process.exit(${exitCode}); }
`);
  return ["_RaxToolRestoreCommand=node restore.mjs"];
}

test("the build restores the Translations tool of the tool manifest", () => {
  // The real command: the tool is restored already (before()), so it succeeds without the network.
  const app = fixture("tool-restore");
  let result = restore(app);
  assert.equal(result.status, 0, result.output);

  result = restore(app, fakeRestore(app, 0));
  assert.equal(result.status, 0, result.output);
  assert.ok(existsSync(join(app.project, "restored")), "The restore ran.");

  rmSync(join(app.project, "restored"));
  result = restore(app, [...fakeRestore(app, 0), "RaxApplicationToolRestoreEnabled=false"]);
  assert.equal(result.status, 0, result.output);
  assert.ok(!existsSync(join(app.project, "restored")), "RaxApplicationToolRestoreEnabled=false skips the restore.");

  // A nearer manifest without the Translations tool: nothing to restore for it.
  const other = fixture("tool-restore-other-manifest");
  mkdirSync(join(other.project, ".config"));
  writeFileSync(join(other.project, ".config/dotnet-tools.json"),
    JSON.stringify({ version: 1, isRoot: true, tools: { "RunicArtifex.Tool": { version: "1.0.0", commands: ["rax"] } } }));
  result = restore(other, fakeRestore(other, 0));
  assert.equal(result.status, 0, result.output);
  assert.ok(!existsSync(join(other.project, "restored")), "A manifest without the tool is not restored.");
});

test("RAXBRIDGE097: a failed restore of the Translations tool names dotnet tool restore", () => {
  const app = fixture("tool-restore-fails");
  const result = restore(app, fakeRestore(app, 1));
  assert.notEqual(result.status, 0);
  assert.match(result.output, /Version 0\.0\.999 of package RunicArtifex.Translations.Tool is not found/);
  assert.equal(result.errors.length, 1, result.output);
  assert.match(result.errors[0], /error RAXBRIDGE097: The Runic Artifex Translations build runs the RunicArtifex.Translations.Tool tool of .*dotnet-tools\.json, and 'dotnet tool restore', which installs it, exited with code 1\. .*Run 'dotnet tool restore' in /);
});
