import assert from "node:assert/strict";
import { test } from "node:test";
import { checkToolchainCopies, parseToolchain, readToolchain } from "./toolchain.mjs";
const inputs = () => ({global:{sdk:{version:"11.0.100"}},node:"24.20.0\n",workspace:{packageManager:"bun@1.4.2"},setup:"        global-json-file: global.json\n        dotnet-version: 10.0.400\nbun-version: 1.4.2\nrun: npm install --global npm@12.0.2 pnpm@12.3.4 --allow-scripts=pnpm\n",
  downloads:[{id:"Microsoft.NETCore.App.Runtime.linux-x64",version:"10.0.12"},{id:"Microsoft.NETCore.App.Runtime.NativeAOT.linux-x64",version:"10.0.12"},
    {id:"Microsoft.NETCore.App.Runtime.win-x64",version:"10.0.12"},{id:"Microsoft.NETCore.App.Runtime.win-x64",version:"11.0.0"},{id:"RunicArtifex.Assets",version:"0.24.0"}]});
test("toolchain reads maintained pins without a historical authority", () => {
  assert.deepEqual(parseToolchain(inputs()),{dotnetSdk:"10.0.400",dotnetRuntime:"10.0.12",node:"24.20.0",bun:"1.4.2",npm:"12.0.2",pnpm:"12.3.4",additionalDotnetSdks:["11.0.100"]});
  assert.equal(Object.keys(readToolchain()).length,7);
  assert.equal(readToolchain().dotnetRuntime,"10.0.15");
});
// D088.1: the repository builds with global.json's .NET 11 SDK; the .NET 10 SDK that setup-sdk installs beside it is the
// certified baseline (dotnetSdk), and the newer-major repository SDK is certified too (D059.17).
test("the SDK installed beside global.json's is the baseline, and a newer-major global.json SDK is certified too", () => {
  assert.deepEqual(readToolchain().dotnetSdk, "10.0.404");
  assert.deepEqual(readToolchain().additionalDotnetSdks, ["11.0.100"]);
  const same = inputs(); same.global.sdk.version = "10.0.401";
  assert.deepEqual(parseToolchain(same).additionalDotnetSdks, []);
  for (const edit of [
    x => x.setup = x.setup.replace("dotnet-version: 10.0.400\n", ""),
    x => x.setup += "        dotnet-version: 10.0.500\n",
    x => x.setup = x.setup.replace("dotnet-version: 10.0.400", "dotnet-version: 12.0.100"),
    x => x.global.sdk.version = "11",
  ]) {
    const invalid = inputs(); edit(invalid);
    assert.throws(() => parseToolchain(invalid));
  }
  // The retry of a failed install lists the same SDK again.
  const retried = inputs(); retried.setup += "        dotnet-version: 10.0.400\n";
  assert.equal(parseToolchain(retried).dotnetSdk, "10.0.400");
});
test("missing or ambiguous pins and differing Bun setup fail", () => {
  for(const edit of [x=>x.setup=x.setup.replace("npm@12.0.2", "npm@latest"), x=>x.setup+="npm@12.0.3\n", x=>x.setup=x.setup.replace("bun-version: 1.4.2", "bun-version: 1.4.1"),x=>x.node="24", x=>delete x.global.sdk, x=>x.workspace.packageManager="pnpm@12.3.4",
    x=>x.downloads=[], x=>x.downloads.push({id:"Microsoft.NETCore.App.Runtime.osx-arm64",version:"10.0.13"})]) {
    const value=inputs();edit(value);assert.throws(()=>parseToolchain(value));
  }
});
const copies = () => ({
  workspace: { engines: { bun: "1.4.2" } },
  templates: "<BunTemplateVersion Condition=\"x\">1.4.2</BunTemplateVersion>\n<NpmTemplateVersion Condition=\"x\">12.0.2</NpmTemplateVersion>\n<PnpmTemplateVersion Condition=\"x\">12.3.4</PnpmTemplateVersion>\n",
  flake: [
    'url = "https://github.com/oven-sh/bun/releases/download/bun-v1.4.2/bun-${bunArchive.platform}.zip";',
    'pname = "bun";\n  version = "1.4.2";',
    'url = "https://registry.npmjs.org/npm/-/npm-12.0.2.tgz";',
    'npmForCompatibility = pkgs.runCommand "npm-12.0.2" {',
    'pname = "pnpm";\n  version = "12.3.4";',
    'url = "https://registry.npmjs.org/@pnpm/exe.${pnpmArchive.platform}/-/exe.${pnpmArchive.platform}-12.3.4.tgz";',
  ].join("\n"),
});
test("template defaults, the workspace Bun engine and the Nix shell follow the pins", () => {
  const pins = parseToolchain(inputs());
  checkToolchainCopies(pins, copies());
  const edits = [
    x => x.workspace.engines.bun = "1.4.1",
    x => x.templates = x.templates.replace(">12.0.2<", ">12.0.3<"),
    x => x.templates = x.templates.replace(/<PnpmTemplateVersion.*\n/, ""),
    x => x.flake = x.flake.replace("bun-v1.4.2", "bun-v1.4.3"),
    x => x.flake = x.flake.replace('version = "1.4.2"', 'version = "1.4.3"'),
    x => x.flake = x.flake.replace("npm-12.0.2.tgz", "npm-12.0.3.tgz"),
    x => x.flake = x.flake.replace('"npm-12.0.2"', '"npm-12.0.3"'),
    x => x.flake = x.flake.replace('version = "12.3.4"', 'version = "12.3.5"'),
    x => x.flake = x.flake.replace("-12.3.4.tgz", "-12.3.5.tgz"),
    x => x.nixToolchain = 'dotnet10Pin = "10.0.401";',
  ];
  for (const edit of edits) {
    const value = copies(); edit(value);
    assert.throws(() => checkToolchainCopies(pins, value));
  }
});
// A Roslyn component (an analyzer, code fix or source generator, IsRoslynComponent) runs inside the consumer's
// compiler. One built against a newer Roslyn than that compiler's does not load (CS9057), so analyzers go silent and
// generated code is missing. The oldest supported SDK, any 10.0 feature band at the runtime floor (#1454), includes
// 10.0.1xx, whose compiler is Roslyn 5.0: every component locks Microsoft.CodeAnalysis at 5.0 or older (each one's
// Directory.Packages.props pins it below the repository's own).
test("Roslyn components build against the Roslyn of the oldest supported SDK band", async () => {
  const { readdirSync, readFileSync: read, existsSync } = await import("node:fs");
  const { join } = await import("node:path");
  const packages = join(new URL("..", import.meta.url).pathname, "packages/dotnet");
  const components = readdirSync(packages).filter(name => existsSync(join(packages, name, `${name}.csproj`))
    && /<IsRoslynComponent>true<\/IsRoslynComponent>/.test(read(join(packages, name, `${name}.csproj`), "utf8")));
  assert.ok(components.length >= 5, components.join(", "));
  const newer = (a, b) => { const x = a.split(/[.-]/).map(Number), y = b.split(/[.-]/).map(Number);
    for (let i = 0; i < 3; i++) if (x[i] !== y[i]) return x[i] > y[i]; return false; };
  for (const name of components) {
    const lock = JSON.parse(read(join(packages, name, "packages.lock.json"), "utf8"));
    const roslyn = Object.values(lock.dependencies).flatMap(framework => Object.entries(framework))
      .filter(([id]) => /^Microsoft\.CodeAnalysis(\.CSharp)?(\.Workspaces)?(\.Common)?$/.test(id));
    assert.ok(roslyn.length > 0, `${name} locks no Microsoft.CodeAnalysis package`);
    for (const [id, entry] of roslyn)
      assert.ok(!newer(entry.resolved, "5.0.0"), `${name} locks ${id} ${entry.resolved}, newer than Roslyn 5.0 of the .NET SDK 10.0.1xx band`);
  }
});
