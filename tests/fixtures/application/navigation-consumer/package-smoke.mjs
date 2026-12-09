// Restores the navigation consumer from packed packages in a temporary copy, builds and runs
// it with JIT and warnings as errors, then publishes and runs it with NativeAOT on Linux.
// Usage: bun tests/fixtures/application/navigation-consumer/package-smoke.mjs [nuget-feed] [--keep]
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { copyFileSync, existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { packageVersion } from "../../../../eng/version.mjs";

const root = fileURLToPath(new URL("../../../../", import.meta.url));
const fixture = fileURLToPath(new URL(".", import.meta.url));
const args = process.argv.slice(2);
const keep = args.includes("--keep");
const feed = resolve(args.find(arg => !arg.startsWith("--")) ?? join(root, "artifacts/packages/nuget"));
const workspace = JSON.parse(readFileSync(join(root, "eng/workspace.json"), "utf8"));
// RunicArtifex.Application.Views.CsWebUi may ship on a version of its own (eng/workspace.json).
const version = packageVersion(workspace, "RunicArtifex.Application.Views.CsWebUi");
const packages = readFileSync(join(root, "Directory.Packages.props"), "utf8");
const dependencyInjection = packages.match(/<PackageVersion Include="Microsoft.Extensions.DependencyInjection" Version="([^"]+)"/)?.[1];
assert.ok(dependencyInjection, "The Microsoft.Extensions.DependencyInjection version was not found.");
for (const id of ["RunicArtifex.Application.Views", "RunicArtifex.Application.Views.CsWebUi"])
  assert.ok(existsSync(join(feed, `${id}.${packageVersion(workspace, id)}.nupkg`)), `Pack ${id} ${packageVersion(workspace, id)} into ${feed} first.`);

// The temporary tree has no parent workspace and its own package cache, so
// only the packed Runic Artifex packages can satisfy the references.
const directory = mkdtempSync(join(tmpdir(), "rax-navigation-consumer-"));
const env = { ...process.env, NUGET_PACKAGES: join(directory, "nuget-cache"), DOTNET_CLI_HOME: join(directory, "dotnet-home") };
const properties = [`-p:RaxPackageVersion=${version}`, `-p:DependencyInjectionVersion=${dependencyInjection}`];

function run(command, commandArgs) {
  console.log(`> ${command} ${commandArgs.join(" ")}`);
  const output = execFileSync(command, commandArgs, { cwd: directory, env, encoding: "utf8", stdio: ["ignore", "pipe", "inherit"] });
  process.stdout.write(output);
  return output;
}

try {
  for (const file of ["NavigationConsumer.csproj", "Program.cs", "Shell.cs"])
    copyFileSync(join(fixture, file), join(directory, file));
  // The repository's global.json pins the SDK; the temporary tree must use it too.
  copyFileSync(join(root, "global.json"), join(directory, "global.json"));
  writeFileSync(join(directory, "NuGet.config"), `<?xml version="1.0" encoding="utf-8"?>
<configuration><packageSources><clear/><add key="candidate" value="${feed}"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources>
<packageSourceMapping><clear/><packageSource key="candidate"><package pattern="RunicArtifex.*"/></packageSource><packageSource key="nuget.org"><package pattern="*"/></packageSource></packageSourceMapping>
</configuration>`);

  const jit = run("dotnet", ["run", "--project", "NavigationConsumer.csproj", "-c", "Release", ...properties]);
  assert.ok(jit.includes("NAVIGATION_CONSUMER_OK"), "The JIT navigation consumer did not pass.");
  if (process.platform === "linux") {
    const output = join(directory, "aot");
    const rid = `linux-${process.arch}`;
    run("dotnet", ["publish", "NavigationConsumer.csproj", "-c", "Release", "-r", rid, "--self-contained", "true",
      "-p:PublishAot=true", "-p:IlcTreatWarningsAsErrors=true", ...properties, "-o", output]);
    const aot = run(join(output, "NavigationConsumer"), []);
    assert.ok(aot.includes("NAVIGATION_CONSUMER_OK"), "The NativeAOT navigation consumer did not pass.");
  } else console.log("NativeAOT publish runs on Linux only.");
  console.log("NAVIGATION_PACKAGE_OK|restore|generate|jit" + (process.platform === "linux" ? "|nativeaot" : ""));
} finally {
  if (keep) console.log(`Kept ${directory}`);
  else rmSync(directory, { recursive: true, force: true, maxRetries: 5 });
}
