// Proves that the packed RunicArtifex.Navigation.ReactiveUI and RunicArtifex.Navigation.ReactiveUI.Reactive
// install and run without RunicArtifex.Application.Views (W240-001 §9, §11). For each flavor it checks the
// package layout, restores the consumer in a temporary copy from the packed feed, asserts that
// the restored graph holds RunicArtifex.Navigation and the adapter and no RunicArtifex.Application.Views* package,
// that NuGet imports no Runic Artifex build assets, and runs the scenario.
// Usage: bun tests/fixtures/navigation/reactiveui-consumer/package-smoke.mjs [nuget-feed] [--keep]
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { copyFileSync, existsSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { delimiter, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { nupkgDependencies } from "../../../../eng/nupkg.mjs";
import { verifyPackageLayout } from "../../../../eng/verify-packages.mjs";

const root = fileURLToPath(new URL("../../../../", import.meta.url));
const fixture = fileURLToPath(new URL(".", import.meta.url));
const args = process.argv.slice(2);
const keep = args.includes("--keep");
const feed = resolve(args.find(arg => !arg.startsWith("--")) ?? join(root, "artifacts/packages/nuget"));
const { version } = JSON.parse(readFileSync(join(root, "eng/workspace.json"), "utf8"));
const flavors = [
  { id: "RunicArtifex.Navigation.ReactiveUI", property: "Primitives" },
  { id: "RunicArtifex.Navigation.ReactiveUI.Reactive", property: "Reactive" },
];

function onPath(command) {
  for (const directory of (process.env.PATH ?? "").split(delimiter).filter(Boolean)) {
    const candidate = join(directory, command);
    if (existsSync(candidate)) return candidate;
  }
  return undefined;
}
const dotnet = onPath(process.platform === "win32" ? "dotnet.exe" : "dotnet");
assert.ok(dotnet, "dotnet is not on PATH.");

for (const flavor of flavors) {
  const nupkg = join(feed, `${flavor.id}.${version}.nupkg`);
  assert.ok(existsSync(nupkg), `Pack ${flavor.id} ${version} into ${feed} first.`);
  // 1. Layout, and a dependency list without any RunicArtifex.Application.Views package.
  verifyPackageLayout(nupkg, flavor.id, version);
  const dependencies = nupkgDependencies(nupkg);
  assert.ok(!dependencies.some(id => /^runicartifex\.application/i.test(id)), `${flavor.id} depends on ${dependencies.join(", ")}`);

  const directory = mkdtempSync(join(tmpdir(), "rax-navigation-reactiveui-"));
  const properties = [`-p:RaxPackageVersion=${version}`, `-p:RaxNavigationFlavor=${flavor.property}`];
  const env = {
    ...process.env,
    NUGET_PACKAGES: join(directory, "nuget-cache"),
    DOTNET_CLI_HOME: join(directory, "dotnet-home"),
  };
  const run = (commandArgs) => {
    console.log(`> dotnet ${commandArgs.join(" ")}`);
    const output = execFileSync(dotnet, commandArgs, { cwd: directory, env, encoding: "utf8", stdio: ["ignore", "pipe", "inherit"] });
    process.stdout.write(output);
    return output;
  };
  try {
    for (const file of ["ReactiveUiConsumer.csproj", "Program.cs"]) copyFileSync(join(fixture, file), join(directory, file));
    // The repository's global.json pins the SDK; the temporary tree must use it too.
    copyFileSync(join(root, "global.json"), join(directory, "global.json"));
    writeFileSync(join(directory, "NuGet.config"), `<?xml version="1.0" encoding="utf-8"?>
<configuration><packageSources><clear/><add key="candidate" value="${feed}"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources>
<packageSourceMapping><clear/><packageSource key="candidate"><package pattern="RunicArtifex.*"/></packageSource><packageSource key="nuget.org"><package pattern="*"/></packageSource></packageSourceMapping>
</configuration>`);
    run(["restore", "ReactiveUiConsumer.csproj", ...properties]);

    // 2. Only RunicArtifex.Navigation and the adapter are Runic Artifex libraries in the restored graph.
    const assets = JSON.parse(readFileSync(join(directory, "obj/project.assets.json"), "utf8"));
    const rax = Object.keys(assets.libraries).filter(library => /^runicartifex\.(?!dynamicdata|reactiveui\.validation)/i.test(library)).sort();
    assert.deepEqual(rax, [`RunicArtifex.Navigation/${version}`, `${flavor.id}/${version}`].sort(),
      `Unexpected Runic libraries for ${flavor.id}: ${rax.join(", ")}`);

    // 3. NuGet imports no Runic Artifex build assets except the adapter's own: its RAXNAV002 flavor check and help link.
    const own = new RegExp(`/${flavor.id.toLowerCase().replaceAll(".", "\\.")}/[^/]+/buildTransitive/${flavor.id.replaceAll(".", "\\.")}\\.(props|targets)$`);
    const adapterImports = [];
    for (const file of readdirSync(join(directory, "obj")).filter(name => /\.nuget\.g\.(props|targets)$/.test(name))) {
      const imports = [...readFileSync(join(directory, "obj", file), "utf8").matchAll(/<Import\s+Project="([^"]+)"/g)].map(([, path]) => path);
      const raxImports = imports.filter(path => /runicartifex\.(?!dynamicdata|reactiveui\.validation)/i.test(path));
      assert.ok(raxImports.every(path => own.test(path)), `${file} imports another Runic package's build assets: ${raxImports.join(", ")}`);
      adapterImports.push(...raxImports);
    }
    assert.equal(adapterImports.length, 2, `The ${flavor.id} build assets were not imported: ${adapterImports.join(", ")}`);

    // 4. The scenario runs.
    const output = run(["run", "--no-restore", "--project", "ReactiveUiConsumer.csproj", "-c", "Release", ...properties]);
    assert.ok(output.includes("NAVIGATION_REACTIVEUI_CONSUMER_OK"), `The ${flavor.id} consumer did not pass.`);
    console.log(`NAVIGATION_REACTIVEUI_PACKAGE_OK|${flavor.id}|layout|no-application|jit`);
  } finally {
    if (keep) console.log(`Kept ${directory}`);
    else rmSync(directory, { recursive: true, force: true, maxRetries: 5 });
  }
}
