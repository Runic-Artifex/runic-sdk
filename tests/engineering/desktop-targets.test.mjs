import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { after, before, test } from "node:test";
import { root } from "../../eng/run.mjs";

// RaxDesktopMinimalHost is a documented MSBuild property of RunicArtifex.Desktop.Kestrel (packages/dotnet/RunicArtifex.Desktop/pack/README.md):
// it becomes the RunicArtifex.Desktop.MinimalHost runtime switch, which NativeAOT trims on, and a value other than true or
// false fails the build with RAXDESK001. RaxDesktopServer selects the presentation server from the server packages
// a project references (X2): RAXDESK003 for an unknown value, RAXDESK004 for an executable without a server.
const targets = resolve(root, "packages/dotnet/RunicArtifex.Desktop/buildTransitive/RunicArtifex.Desktop.targets");
const kestrelProps = resolve(root, "packages/dotnet/RunicArtifex.Desktop.Kestrel/buildTransitive/RunicArtifex.Desktop.Kestrel.props");
const kestrelTargets = resolve(root, "packages/dotnet/RunicArtifex.Desktop.Kestrel/buildTransitive/RunicArtifex.Desktop.Kestrel.targets");
const nativeProps = resolve(root, "packages/dotnet/RunicArtifex.Desktop.NativeServer/buildTransitive/RunicArtifex.Desktop.NativeServer.props");
const nativeTargets = resolve(root, "packages/dotnet/RunicArtifex.Desktop.NativeServer/buildTransitive/RunicArtifex.Desktop.NativeServer.targets");
let directory;

before(() => {
  directory = mkdtempSync(join(tmpdir(), "rax-desktop-targets-"));
});

after(() => {
  rmSync(directory, { recursive: true, force: true });
});

// servers: the server packages the project references, "kestrel" (the default) and "native".
function project(name, properties, servers = ["kestrel"]) {
  const folder = join(directory, name);
  mkdirSync(folder, { recursive: true });
  const props = [servers.includes("kestrel") && kestrelProps, servers.includes("native") && nativeProps].filter(Boolean);
  const after = [targets, servers.includes("kestrel") && kestrelTargets, servers.includes("native") && nativeTargets].filter(Boolean);
  // As NuGet does: the packages' props before the project's properties, their targets after them.
  writeFileSync(join(folder, "App.proj"), `<Project>
${props.map(file => `  <Import Project="${file}" />`).join("\n")}
  <PropertyGroup>
${properties}
  </PropertyGroup>
  <Target Name="PrepareForBuild" />
  <Target Name="PrepareForILLink" />
${after.map(file => `  <Import Project="${file}" />`).join("\n")}
</Project>
`);
  return join(folder, "App.proj");
}

function switchOf(name, properties) {
  const result = spawnSync("dotnet", ["msbuild", project(name, properties), "-getItem:RuntimeHostConfigurationOption",
    "-nologo", "-noAutoResponse", "-nodeReuse:false"], { encoding: "utf8" });
  assert.equal(result.status, 0, result.stdout + result.stderr);
  const items = JSON.parse(result.stdout).Items.RuntimeHostConfigurationOption ?? [];
  return items.filter(item => item.Identity === "RunicArtifex.Desktop.MinimalHost").map(item => ({ value: item.Value, trim: item.Trim }));
}

test("RaxDesktopMinimalHost writes the trimmable runtime switch, false by default", () => {
  assert.deepEqual(switchOf("default", ""), [{ value: "false", trim: "true" }]);
  assert.deepEqual(switchOf("enabled", "<RaxDesktopMinimalHost>true</RaxDesktopMinimalHost>"), [{ value: "true", trim: "true" }]);
  assert.deepEqual(switchOf("disabled", "<RaxDesktopMinimalHost>false</RaxDesktopMinimalHost>"), [{ value: "false", trim: "true" }]);
});

// The CS-WebUI Window's Development DevTools Protocol endpoint (WebUiRemoteDebugging, D072.2 S2): a trimmed or NativeAOT
// publish turns its feature switch off, so the trimmer removes it and its HTTP client. Only the publish does, in
// PrepareForILLink (before ILLink and ILC): a build of a project that sets PublishAot or PublishTrimmed keeps the endpoint,
// and its runtimeconfig.json has no switch. The fixture's PrepareForILLink is the SDK target's stand-in.
const publishProperties = ["", "<PublishAot>true</PublishAot>", "<PublishTrimmed>true</PublishTrimmed>"];

function remoteDebuggingSwitch(name, properties, { publish = false } = {}) {
  const result = spawnSync("dotnet", ["msbuild", project(name, properties, []), "-getItem:RuntimeHostConfigurationOption",
    ...(publish ? ["-t:PrepareForILLink"] : []), "-nologo", "-noAutoResponse", "-nodeReuse:false"], { encoding: "utf8" });
  assert.equal(result.status, 0, result.stdout + result.stderr);
  const items = JSON.parse(result.stdout).Items.RuntimeHostConfigurationOption ?? [];
  return items.filter(item => item.Identity === "RunicArtifex.Desktop.WebUiRemoteDebugging").map(item => ({ value: item.Value, trim: item.Trim }));
}

test("a build keeps the WebUI remote-debugging endpoint, also with PublishAot or PublishTrimmed in the project", () => {
  publishProperties.forEach((properties, index) =>
    assert.deepEqual(remoteDebuggingSwitch(`debugging-build-${index}`, properties), [], properties));
});

test("a trimmed or NativeAOT publish turns the WebUI remote-debugging switch off", () => {
  publishProperties.forEach((properties, index) =>
    assert.deepEqual(remoteDebuggingSwitch(`debugging-publish-${index}`, properties, { publish: true }),
      [{ value: "false", trim: "true" }], properties));
});

// dotnet rax dev's live frontend directory (DevelopmentAssets in RunicArtifex.Application.Views.Desktop, D072.2 S4): a trimmed
// or NativeAOT publish turns its feature switch off, so the trimmer removes it and its file watcher; a build keeps it, as
// for WebUiRemoteDebugging above.
const viewsDesktopTargets = resolve(root, "packages/dotnet/RunicArtifex.Application.Views.Desktop/build/RunicArtifex.Application.Views.Desktop.targets");

function viewsDesktopSwitches(name, properties, { publish = false } = {}) {
  const folder = join(directory, name);
  mkdirSync(folder, { recursive: true });
  writeFileSync(join(folder, "App.proj"), `<Project>
  <PropertyGroup>
${properties}
  </PropertyGroup>
  <Target Name="PrepareForILLink" />
  <Import Project="${viewsDesktopTargets}" />
</Project>
`);
  const result = spawnSync("dotnet", ["msbuild", join(folder, "App.proj"), "-getItem:RuntimeHostConfigurationOption",
    ...(publish ? ["-t:PrepareForILLink"] : []), "-nologo", "-noAutoResponse", "-nodeReuse:false"], { encoding: "utf8" });
  assert.equal(result.status, 0, result.stdout + result.stderr);
  return JSON.parse(result.stdout).Items.RuntimeHostConfigurationOption ?? [];
}

function developmentAssetsSwitch(name, properties, options) {
  return viewsDesktopSwitches(name, properties, options).filter(item => item.Identity === "RunicArtifex.Application.Views.Desktop.DevelopmentAssets")
    .map(item => ({ value: item.Value, trim: item.Trim }));
}

// RaxDesktopRegionHost=false (sdk#1109): the application's pages declare no hosted regions; its choice, so the
// switch applies to every build. The default keeps the region host.
test("RaxDesktopRegionHost=false turns the region host off in every build", () => {
  const regionHost = (name, properties, options) => viewsDesktopSwitches(name, properties, options)
    .filter(item => item.Identity === "RunicArtifex.Application.Views.Desktop.RegionHost").map(item => ({ value: item.Value, trim: item.Trim }));
  assert.deepEqual(regionHost("region-default", ""), []);
  assert.deepEqual(regionHost("region-true", "<RaxDesktopRegionHost>true</RaxDesktopRegionHost>"), []);
  assert.deepEqual(regionHost("region-off", "<RaxDesktopRegionHost>false</RaxDesktopRegionHost>"), [{ value: "false", trim: "true" }]);
  assert.deepEqual(regionHost("region-off-publish", "<RaxDesktopRegionHost>false</RaxDesktopRegionHost>", { publish: true }),
    [{ value: "false", trim: "true" }]);
});

test("a build keeps the development assets, also with PublishAot or PublishTrimmed in the project", () => {
  publishProperties.forEach((properties, index) =>
    assert.deepEqual(developmentAssetsSwitch(`assets-build-${index}`, properties), [], properties));
});

test("a trimmed or NativeAOT publish turns the development assets switch off", () => {
  publishProperties.forEach((properties, index) =>
    assert.deepEqual(developmentAssetsSwitch(`assets-publish-${index}`, properties, { publish: true }),
      [{ value: "false", trim: "true" }], properties));
});

function validate(name, value) {
  return spawnSync("dotnet", ["msbuild", project(name, `<RaxDesktopMinimalHost>${value}</RaxDesktopMinimalHost>`),
    "-t:RaxDesktopValidateHostProfile", "-nologo", "-noAutoResponse", "-nodeReuse:false", "-v:m", "-tl:off"], { encoding: "utf8" });
}

// MSBuild compares yes, on, no and off as Booleans; the runtime switch reads only true and false, so they are errors.
for (const value of ["maybe", "yes", "on", "no", "off", "1"]) {
  test(`RaxDesktopMinimalHost=${value} fails with RAXDESK001`, () => {
    const result = validate(`invalid-${value}`, value);
    assert.notEqual(result.status, 0, result.stdout);
    assert.match(result.stdout, new RegExp(`error RAXDESK001: RaxDesktopMinimalHost is '${value}'; it must be true or false\\.`));
  });
}

for (const value of ["true", "false", "True", "FALSE"]) {
  test(`RaxDesktopMinimalHost=${value} is accepted`, () => {
    const result = validate(`valid-${value}`, value);
    assert.equal(result.status, 0, result.stdout + result.stderr);
  });
}

function switches(name, properties, servers) {
  const result = spawnSync("dotnet", ["msbuild", project(name, properties, servers), "-getItem:RuntimeHostConfigurationOption",
    "-getProperty:RaxDesktopServer", "-nologo", "-noAutoResponse", "-nodeReuse:false"], { encoding: "utf8" });
  assert.equal(result.status, 0, result.stdout + result.stderr);
  const output = JSON.parse(result.stdout);
  const items = output.Items.RuntimeHostConfigurationOption ?? [];
  return {
    server: output.Properties.RaxDesktopServer,
    native: items.filter(item => item.Identity === "RunicArtifex.Desktop.NativeServer").map(item => `${item.Value}/${item.Trim}`),
    minimal: items.some(item => item.Identity === "RunicArtifex.Desktop.MinimalHost"),
  };
}

test("the referenced server package selects the server and writes the trimmable switch", () => {
  assert.deepEqual(switches("kestrel", ""), { server: "Kestrel", native: ["false/true"], minimal: true });
  assert.deepEqual(switches("native", "", ["native"]), { server: "Native", native: ["true/true"], minimal: false });
  assert.deepEqual(switches("both", "", ["kestrel", "native"]), { server: "Native", native: ["true/true"], minimal: false });
  assert.deepEqual(switches("both-kestrel", "<RaxDesktopServer>Kestrel</RaxDesktopServer>", ["kestrel", "native"]),
    { server: "Kestrel", native: ["false/true"], minimal: true });
  assert.deepEqual(switches("none", "", []), { server: "", native: [], minimal: false });
});

// RaxDesktopServer=None declares an executable that opens no window (sdk#1109): RunicArtifex.Desktop.PresentationServer
// is off in every build, so a trimmed or NativeAOT one keeps neither server, also with a server package referenced.
function presentationServerSwitch(name, properties, servers) {
  const result = spawnSync("dotnet", ["msbuild", project(name, properties, servers), "-getItem:RuntimeHostConfigurationOption",
    "-nologo", "-noAutoResponse", "-nodeReuse:false"], { encoding: "utf8" });
  assert.equal(result.status, 0, result.stdout + result.stderr);
  const items = JSON.parse(result.stdout).Items.RuntimeHostConfigurationOption ?? [];
  return items.filter(item => item.Identity === "RunicArtifex.Desktop.PresentationServer").map(item => ({ value: item.Value, trim: item.Trim }));
}

test("RaxDesktopServer=None turns the presentation server off, also with a server package", () => {
  assert.deepEqual(presentationServerSwitch("server-none", "<RaxDesktopServer>None</RaxDesktopServer>", []), [{ value: "false", trim: "true" }]);
  assert.deepEqual(presentationServerSwitch("server-none-kestrel", "<RaxDesktopServer>None</RaxDesktopServer>", ["kestrel"]),
    [{ value: "false", trim: "true" }]);
  assert.deepEqual(presentationServerSwitch("server-kestrel", "", ["kestrel"]), []);
  assert.deepEqual(presentationServerSwitch("server-native", "", ["native"]), []);
});

function validateServer(name, properties, servers) {
  return spawnSync("dotnet", ["msbuild", project(name, properties, servers), "-t:_RaxDesktopValidateServer", "-nologo",
    "-noAutoResponse", "-nodeReuse:false", "-v:m", "-tl:off"], { encoding: "utf8" });
}

test("an executable without a server package fails with RAXDESK004", () => {
  const result = validateServer("no-server", "<OutputType>Exe</OutputType>", []);
  assert.notEqual(result.status, 0, result.stdout);
  assert.match(result.stdout, /error RAXDESK004: Runic Artifex Desktop has no presentation server since 0\.15\./);
  for (const [name, properties] of [["library", "<OutputType>Library</OutputType>"],
    ["test", "<OutputType>Exe</OutputType><IsTestProject>true</IsTestProject>"],
    ["opted-out", "<OutputType>Exe</OutputType><RaxDesktopServer>None</RaxDesktopServer>"]]) {
    const accepted = validateServer(name, properties, []);
    assert.equal(accepted.status, 0, `${name}: ${accepted.stdout}`);
  }
});

// RaxDesktopServer=None keeps neither server (sdk#1109), so a referenced server package is unused: RAXDESK007
// warns, and NoWarn suppresses it. Without a server package, None is quiet.
test("RaxDesktopServer=None with a server package warns with RAXDESK007", () => {
  const none = "<OutputType>Exe</OutputType><RaxDesktopServer>None</RaxDesktopServer>";
  for (const servers of [["kestrel"], ["native"], ["kestrel", "native"]]) {
    const result = validateServer(`none-with-${servers.join("-")}`, none, servers);
    assert.equal(result.status, 0, result.stdout);
    assert.match(result.stdout, /warning RAXDESK007: RaxDesktopServer is None, but the project references a presentation server package/);
  }
  const quiet = validateServer("none-without-server", none, []);
  assert.equal(quiet.status, 0, quiet.stdout);
  assert.doesNotMatch(quiet.stdout, /RAXDESK007/);
  // The fixture is not an SDK project: it maps NoWarn to MSBuildWarningsAsMessages as Microsoft.Common.CurrentVersion.targets does.
  const suppressed = validateServer("none-suppressed",
    `${none}<NoWarn>$(NoWarn);RAXDESK007</NoWarn><MSBuildWarningsAsMessages>$(MSBuildWarningsAsMessages);$(NoWarn)</MSBuildWarningsAsMessages>`,
    ["kestrel"]);
  assert.equal(suppressed.status, 0, suppressed.stdout);
  assert.doesNotMatch(suppressed.stdout, /warning RAXDESK007/);
});

test("a server whose package is missing fails with RAXDESK004, an unknown one with RAXDESK003", () => {
  const kestrel = validateServer("missing-kestrel", "<OutputType>Exe</OutputType><RaxDesktopServer>Kestrel</RaxDesktopServer>", ["native"]);
  assert.match(kestrel.stdout, /error RAXDESK004: RaxDesktopServer is Kestrel, but the project does not reference RunicArtifex\.Desktop\.Kestrel\./);
  const native = validateServer("missing-native", "<OutputType>Exe</OutputType><RaxDesktopServer>Native</RaxDesktopServer>");
  assert.match(native.stdout, /error RAXDESK004: RaxDesktopServer is Native, but the project does not reference RunicArtifex\.Desktop\.NativeServer\./);
  const unknown = validateServer("unknown", "<RaxDesktopServer>Axum</RaxDesktopServer>");
  assert.match(unknown.stdout, /error RAXDESK003: RaxDesktopServer is 'Axum'; it must be Native, Kestrel or None\./);
});

// RaxDesktopNativeServerLinkage (#859): how a NativeAOT publish gets the native server. Static links the package's (or
// RaxDesktopNativeServerLibraryDirectory's) static library, Shared leaves the shared library beside the executable,
// Application binds the C functions from the application's own library with the runic-artifex-server crate in it.
// eng/native/verify-native-server-package.mjs publishes and runs each.
function nativeLinkage(name, properties, { rid = "linux-x64", libraries = ["librax_server.a", "librax_server.so"] } = {}) {
  const library = join(directory, `${name}-library`);
  mkdirSync(library, { recursive: true });
  for (const file of libraries) writeFileSync(join(library, file), "");
  const result = spawnSync("dotnet", ["msbuild", project(name, `<OutputType>Exe</OutputType><PublishAot>true</PublishAot>
<RuntimeIdentifier>${rid}</RuntimeIdentifier><RaxDesktopNativeServerLibraryDirectory>${library}</RaxDesktopNativeServerLibraryDirectory>
${properties}`, ["native"]), "-t:_RaxDesktopValidateNativeServer;_RaxDesktopLinkNativeServer", "-getItem:NativeLibrary",
  "-getItem:DirectPInvoke", "-getItem:None", "-getProperty:_RaxDesktopNativeServerLinked", "-nologo", "-noAutoResponse",
  "-nodeReuse:false"], { encoding: "utf8" });
  if (result.status !== 0) return { error: result.stdout + result.stderr };
  const output = JSON.parse(result.stdout);
  const names = items => (items ?? []).map(item => item.Identity.startsWith(library) ? item.Identity.slice(library.length + 1) : item.Identity);
  return {
    linked: output.Properties._RaxDesktopNativeServerLinked === "true",
    directPInvoke: names(output.Items.DirectPInvoke),
    nativeLibrary: names(output.Items.NativeLibrary),
    none: names(output.Items.None),
  };
}

test("RaxDesktopNativeServerLinkage Static, the default, links the static library", () => {
  const expected = { linked: true, directPInvoke: ["rax_server"], nativeLibrary: ["librax_server.a"], none: ["librax_server.so"] };
  assert.deepEqual(nativeLinkage("linkage-default", ""), expected);
  assert.deepEqual(nativeLinkage("linkage-static", "<RaxDesktopNativeServerLinkage>Static</RaxDesktopNativeServerLinkage>"), expected);
  const missing = nativeLinkage("linkage-static-missing", "", { libraries: ["librax_server.so"] });
  assert.match(missing.error, /error RAXDESK005: A NativeAOT publish for linux-x64 links the native Desktop server statically/);
});

test("RaxDesktopNativeServerLinkage Shared links nothing and keeps the shared library", () => {
  assert.deepEqual(nativeLinkage("linkage-shared", "<RaxDesktopNativeServerLinkage>Shared</RaxDesktopNativeServerLinkage>",
    { libraries: ["librax_server.so"] }),
  { linked: false, directPInvoke: [], nativeLibrary: [], none: ["librax_server.so"] });
});

test("RaxDesktopNativeServerLinkage Application binds the C functions without a library of Runic's", () => {
  assert.deepEqual(nativeLinkage("linkage-application", "<RaxDesktopNativeServerLinkage>Application</RaxDesktopNativeServerLinkage>",
    { libraries: ["librax_server.so"] }),
  { linked: true, directPInvoke: ["rax_server"], nativeLibrary: [], none: ["librax_server.so"] });
  // Rust's standard library needs the same system libraries on Windows wherever the crate is linked.
  assert.deepEqual(nativeLinkage("linkage-application-win", "<RaxDesktopNativeServerLinkage>application</RaxDesktopNativeServerLinkage>",
    { rid: "win-x64", libraries: ["rax_server.dll"] }),
  { linked: true, directPInvoke: ["rax_server"], nativeLibrary: ["ntdll.lib", "ws2_32.lib", "userenv.lib", "bcrypt.lib"], none: ["rax_server.dll"] });
});

test("an unknown RaxDesktopNativeServerLinkage fails with RAXDESK006", () => {
  const result = nativeLinkage("linkage-unknown", "<RaxDesktopNativeServerLinkage>Dynamic</RaxDesktopNativeServerLinkage>");
  assert.match(result.error, /error RAXDESK006: RaxDesktopNativeServerLinkage is 'Dynamic'; it must be Static, Shared or Application\./);
});

// #1456: the trimmer's feature settings, which ILC receives as --feature: lines, come from PrepareForILLink in ILLink 10
// (and ILC 10 runs it), but from _PrepareTrimConfiguration in ILLink 11, which PrepareForILLink depends on and ILC 11 runs
// alone. The stand-ins compute _TrimmerFeatureSettings where each version does; every publish switch of RunicArtifex.Desktop,
// RunicArtifex.Application.Views.Desktop and RunicArtifex.Application.Views.CsWebUi must be in it, once, in each of the three orders.
const csWebUiTargets = resolve(root, "packages/dotnet/RunicArtifex.Application.Views.CsWebUi/build/RunicArtifex.Application.Views.CsWebUi.targets");
const featureSettings = `<ItemGroup><_TrimmerFeatureSettings Include="@(RuntimeHostConfigurationOption)" Condition="'%(RuntimeHostConfigurationOption.Trim)' == 'true'" /></ItemGroup>`;
const trimmerStandIns = {
  "ILLink 10": `  <Target Name="PrepareForILLink">${featureSettings}</Target>`,
  "ILLink 11": `  <Target Name="_PrepareTrimConfiguration">${featureSettings}</Target>\n  <Target Name="PrepareForILLink" DependsOnTargets="_PrepareTrimConfiguration" />`,
};

test("each publish switch reaches the trimmer's feature settings of ILLink and ILC 10 and 11 once (#1456)", () => {
  const runs = [["ILLink 10", "PrepareForILLink"], ["ILLink 11", "PrepareForILLink"], ["ILLink 11", "_PrepareTrimConfiguration"]];
  for (const [index, [version, target]] of runs.entries()) {
    const folder = join(directory, `feature-settings-${index}`);
    mkdirSync(folder, { recursive: true });
    writeFileSync(join(folder, "App.proj"), `<Project>
  <PropertyGroup><PublishAot>true</PublishAot></PropertyGroup>
${trimmerStandIns[version]}
  <Import Project="${targets}" />
  <Import Project="${viewsDesktopTargets}" />
  <Import Project="${csWebUiTargets}" />
</Project>
`);
    const result = spawnSync("dotnet", ["msbuild", join(folder, "App.proj"), `-t:${target}`, "-getItem:_TrimmerFeatureSettings",
      "-nologo", "-noAutoResponse", "-nodeReuse:false"], { encoding: "utf8" });
    assert.equal(result.status, 0, result.stdout + result.stderr);
    const settings = (JSON.parse(result.stdout).Items._TrimmerFeatureSettings ?? []).map(item => `${item.Identity}=${item.Value}`).sort();
    assert.deepEqual(settings, ["RunicArtifex.Application.Views.Desktop.DevelopmentAssets=false", "RunicArtifex.Desktop.WebUiRemoteDebugging=false"],
      `${version}, ${target}`);
  }
});
