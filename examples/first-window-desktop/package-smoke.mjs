import { spawn } from "node:child_process";
import { access, copyFile, mkdir, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { homedir, tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("../../", import.meta.url));
const sample = join(root, "examples/first-window-desktop");
const temporary = await mkdtemp(join(tmpdir(), "runic-desktop-views-package-"));
const feed = join(temporary, "feed");
const consumer = join(temporary, "consumer");
const projects = [
  ["Runic.Desktop", "Runic.Desktop"],
  ["Runic.Navigation", "Runic.Navigation"],
  ["Runic.Application.Views", "Runic.Application.Views"],
  ["Runic.Application.Views.ReactiveUI", "Runic.Application.Views.ReactiveUI"],
  // Runic.Application.Views.Desktop depends on Runic.Platform.Runtime (DesktopNativeOwner) and on every platform provider
  // package, which AddRunicPlatformServices selects from at run time.
  ["Runic.Platform", "Runic.Platform"],
  ["Runic.Platform.Runtime", "Runic.Platform.Runtime"],
  ["Runic.Platform.Windows", "Runic.Platform.Windows"],
  ["Runic.Platform.MacOS", "Runic.Platform.MacOS"],
  ["Runic.Platform.Linux.DBus", "Runic.Platform.Linux.DBus"],
  ["Runic.Platform.Linux.Portal", "Runic.Platform.Linux.Portal"],
  ["Runic.Platform.Linux", "Runic.Platform.Linux"],
  ["Runic.Platform.Linux.Gtk4", "Runic.Platform.Linux.Gtk4"],
  // dotnet runic dev without a development server serves the frontend output through Runic.Assets.Desktop.
  ["Runic.Assets", "Runic.Assets"],
  ["Runic.Assets.Desktop", "Runic.Assets.Desktop"],
  ["Runic.Application.Views.Desktop", "Runic.Application.Views.Desktop"],
  // The presentation server (since 0.15).
  ["Runic.Desktop.Kestrel", "Runic.Desktop.Kestrel"],
];
const version = JSON.parse(await readFile(join(root, "eng/workspace.json"), "utf8")).version;
// A unique package version keeps restore from resolving the published release of the
// same version from nuget.org or the global packages folder; a stable version gets a
// prerelease label, a prerelease one an extra identifier.
const testVersion = `${version}${version.includes("-") ? "." : "-"}packagetest${process.pid}${Date.now()}`;
const dependencyInjection = (await readFile(join(root, "Directory.Packages.props"), "utf8"))
  .match(/<PackageVersion Include="Microsoft.Extensions.DependencyInjection" Version="([^"]+)"/)?.[1];
if (!dependencyInjection) throw new Error("The dependency injection version was not found.");

function run(command, args, cwd = root, env = process.env) {
  return new Promise((resolve, reject) => {
    const child = spawn(command, args, { cwd, env, stdio: ["ignore", "pipe", "pipe"] });
    let output = "";
    child.stdout.on("data", chunk => { output += chunk; });
    child.stderr.on("data", chunk => { output += chunk; });
    child.on("error", reject);
    child.on("close", code => code === 0 ? resolve(output)
      : reject(new Error(`${command} ${args.join(" ")} exited ${code}:\n${output.slice(-5000)}`)));
  });
}

try {
  await run("dotnet", ["build", "examples/first-window-desktop/FirstWindowDesktop.csproj", "-c", "Release"]);
  // The example builds only the net10.0 assemblies; the packages also have the net11.0 ones (#1460) and
  // Runic.Application.Views.Desktop the -windows ones.
  for (const [, project] of projects)
    await run("dotnet", ["build", `packages/dotnet/${project}/${project}.csproj`, "-c", "Release"]);
  // The Runic.Assets package carries the packer, which packing with --no-build does not build.
  await run("dotnet", ["build", "tools/Runic.Assets.Packer/Runic.Assets.Packer.csproj", "-c", "Release"]);
  await mkdir(feed);
  for (const [identity, project] of projects) {
    await run("dotnet", ["pack", `packages/dotnet/${project}/${project}.csproj`,
      "-c", "Release", "--no-build", "-o", feed, `-p:Version=${testVersion}`, `-p:PackageVersion=${testVersion}`]);
    if (identity === "Runic.Application.Views.Desktop")
      await readFile(join(feed, `${identity}.${testVersion}.nupkg`));
  }
  await mkdir(join(consumer, "Frontend/src"), { recursive: true });
  for (const file of ["Program.cs", "CounterWindow.cs", "CounterViewModel.cs"])
    await copyFile(join(sample, file), join(consumer, file));
  for (const file of ["build.mjs", "index.html"])
    await copyFile(join(sample, "Frontend", file), join(consumer, "Frontend", file));
  await copyFile(join(sample, "Frontend/src/app.ts"), join(consumer, "Frontend/src/app.ts"));
  // The generated client imports @runic-artifex/views. Use the packed archive
  // when CI produced one, otherwise the built workspace package.
  const archive = join(root, "artifacts/packages/npm", `runic-artifex-views-${version}.tgz`);
  const runtime = await access(archive).then(() => archive, () => join(root, "packages/web/views"));
  const manifest = JSON.parse(await readFile(join(sample, "Frontend/package.json"), "utf8"));
  manifest.dependencies = { ...manifest.dependencies, "@runic-artifex/views": `file:${runtime}` };
  await writeFile(join(consumer, "Frontend/package.json"), JSON.stringify(manifest, null, 2));
  await run("bun", ["install"], join(consumer, "Frontend"));
  await writeFile(join(consumer, "FirstWindowDesktop.csproj"), `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
    <RunicApplicationFrontendCompositionType>FirstWindowDesktop.RunicViewsComposition</RunicApplicationFrontendCompositionType>
    <RunicApplicationFrontendBuildCommand>bun run --bun build</RunicApplicationFrontendBuildCommand>
    <RestoreAdditionalProjectSources>${feed}</RestoreAdditionalProjectSources>
  </PropertyGroup>
  <PropertyGroup Condition="'$(RunicApplicationFrontendBootstrap)' == 'true'"><OutputType>Library</OutputType></PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="${dependencyInjection}" />
    <PackageReference Include="Runic.Application.Views.Desktop" Version="${testVersion}" />
    <PackageReference Include="Runic.Desktop.Kestrel" Version="${testVersion}" />
    <PackageReference Include="Runic.Application.Views.ReactiveUI" Version="${testVersion}" />
  </ItemGroup>
  <ItemGroup Condition="'$(RunicApplicationFrontendBootstrap)' == 'true'"><Compile Remove="Program.cs" /></ItemGroup>
</Project>
`);
  await run("dotnet", ["build", "FirstWindowDesktop.csproj", "-c", "Release"], consumer);
  const dll = join(consumer, "bin/Release/net10.0/FirstWindowDesktop.dll");
  const owner = await run("xvfb-run", ["-a", "dotnet", dll, "--probe-owner"], consumer);
  if (!owner.includes("DESKTOP_VIEWS_OWNER_OK")) throw new Error(`Packaged Desktop owner failed:\n${owner}`);
  const browser = await run("node", [join(sample, "browser-smoke.mjs")], root,
    { ...process.env, RUNIC_DESKTOP_VIEWS_DLL: dll });
  if (!browser.includes("DESKTOP_VIEWS_BROWSER_OK")) throw new Error(`Packaged Desktop browser failed:\n${browser}`);
  console.log("DESKTOP_VIEWS_PACKAGE_OK|restore|generate|owner|browser");
} finally {
  await rm(temporary, { recursive: true, force: true });
  const cache = process.env.NUGET_PACKAGES ?? join(homedir(), ".nuget/packages");
  for (const [identity] of projects)
    await rm(join(cache, identity.toLowerCase(), testVersion.toLowerCase()), { recursive: true, force: true });
}
