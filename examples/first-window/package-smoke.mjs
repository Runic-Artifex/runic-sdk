import { spawn } from "node:child_process";
import { access, copyFile, mkdir, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { homedir, tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("../../", import.meta.url));
const example = join(root, "examples/first-window");
const temporary = await mkdtemp(join(tmpdir(), "rax-views-package-"));
const feed = join(temporary, "feed");
const consumer = join(temporary, "consumer");
const probes = join(temporary, "probes");
const packageProjects = [
  ["RunicArtifex.Navigation", "RunicArtifex.Navigation"],
  ["RunicArtifex.Application.Views", "RunicArtifex.Application.Views"],
  // RunicArtifex.Application.Views.CsWebUi depends on RunicArtifex.Platform for its window platform services.
  ["RunicArtifex.Platform", "RunicArtifex.Platform"],
  // and on RunicArtifex.Assets for embedded frontends (RaxCsWebUiHostOptions.Assets).
  ["RunicArtifex.Assets", "RunicArtifex.Assets"],
  // and on RunicArtifex.Platform.Runtime for unowned file dialogs (AddRaxPlatformServices(unownedFileDialogs)).
  ["RunicArtifex.Platform.Runtime", "RunicArtifex.Platform.Runtime"],
  ["RunicArtifex.Application.Views.CsWebUi", "RunicArtifex.Application.Views.CsWebUi"]
];
let testVersion;

function run(command, args, cwd = root, env = process.env) {
  return new Promise((resolve, reject) => {
    const child = spawn(command, args, { cwd, env, stdio: ["ignore", "pipe", "pipe"] });
    let output = "";
    child.stdout.on("data", chunk => { output += chunk; });
    child.stderr.on("data", chunk => { output += chunk; });
    child.on("error", reject);
    child.on("close", code => code === 0
      ? resolve(output)
      : reject(new Error(`${command} ${args.join(" ")} exited ${code}:\n${output.slice(-5000)}`)));
  });
}

// The generated client imports @runic-artifex/views. Use the packed archive
// when CI produced one, otherwise the built workspace package.
async function viewsRuntimeConsumer(manifestPath) {
  const { version } = JSON.parse(await readFile(join(root, "eng/workspace.json"), "utf8"));
  const archive = join(root, "artifacts/packages/npm", `runic-artifex-views-${version}.tgz`);
  const runtime = await access(archive).then(() => archive, () => join(root, "packages/web/views"));
  const manifest = JSON.parse(await readFile(manifestPath, "utf8"));
  manifest.dependencies = { ...manifest.dependencies, "@runic-artifex/views": `file:${runtime}` };
  return JSON.stringify(manifest, null, 2);
}

try {
  const versions = await readFile(join(root, "eng/Versions.props"), "utf8");
  const packages = await readFile(join(root, "Directory.Packages.props"), "utf8");
  const baseVersion = versions.match(/<RaxSdkVersion>([^<]+)<\/RaxSdkVersion>/)?.[1];
  const toolkit = packages.match(/<PackageVersion Include="CommunityToolkit.Mvvm" Version="([^"]+)"/)?.[1];
  const dependencyInjection = packages.match(/<PackageVersion Include="Microsoft.Extensions.DependencyInjection" Version="([^"]+)"/)?.[1];
  if (!baseVersion || !toolkit || !dependencyInjection) throw new Error("SDK, CommunityToolkit or dependency injection version was not found.");
  testVersion = `${baseVersion}${baseVersion.includes("-") ? "." : "-"}packagetest${process.pid}${Date.now()}`;

  await run("dotnet", ["build", "examples/first-window/FirstWindow.csproj", "-c", "Release"]);
  // The example builds only the net10.0 assemblies; the packages also have the net11.0 ones (#1460).
  for (const [, project] of packageProjects)
    await run("dotnet", ["build", `packages/dotnet/${project}/${project}.csproj`, "-c", "Release"]);
  // RunicArtifex.Assets packs the packer tool's build output, which the example's build does not produce.
  await run("dotnet", ["build", "tools/RunicArtifex.Assets.Packer/RunicArtifex.Assets.Packer.csproj", "-c", "Release"]);
  await mkdir(feed);
  for (const [, project] of packageProjects) {
    await run("dotnet", ["pack", `packages/dotnet/${project}/${project}.csproj`,
      "-c", "Release", "--no-build", "-o", feed,
      `-p:Version=${testVersion}`, `-p:PackageVersion=${testVersion}`]);
  }

  await mkdir(join(consumer, "Frontend/src"), { recursive: true });
  for (const file of ["Program.cs", "CounterWindow.cs", "CounterViewModel.cs"])
    await copyFile(join(example, file), join(consumer, file));
  for (const file of ["tsconfig.json", "index.html", "build.mjs"])
    await copyFile(join(example, "Frontend", file), join(consumer, "Frontend", file));
  await copyFile(join(example, "Frontend/src/app.ts"), join(consumer, "Frontend/src/app.ts"));
  await writeFile(join(consumer, "Frontend/package.json"), await viewsRuntimeConsumer(join(example, "Frontend/package.json")));
  await writeFile(join(consumer, "ConsumerFirstWindow.csproj"), `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RaxApplicationFrontendCompositionType>FirstWindow.RaxViewsComposition</RaxApplicationFrontendCompositionType>
    <RestoreAdditionalProjectSources>${feed}</RestoreAdditionalProjectSources>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="CommunityToolkit.Mvvm" Version="${toolkit}" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="${dependencyInjection}" />
    <PackageReference Include="RunicArtifex.Application.Views.CsWebUi" Version="${testVersion}" />
  </ItemGroup>
</Project>
`);
  await run("bun", ["install"], join(consumer, "Frontend"));
  const build = await run("dotnet", ["build", "ConsumerFirstWindow.csproj", "-c", "Release"], consumer);
  if (!build.includes("Generated Counter bridge") || !build.includes("0 Error(s)"))
    throw new Error(`The package consumer did not generate its contract cleanly:\n${build}`);

  // The Window lifetime probes live outside the example; build them against
  // the same packages.
  await mkdir(probes);
  await copyFile(join(root, "tests/fixtures/application/cswebui-window-probes/Program.cs"), join(probes, "Program.cs"));
  await writeFile(join(probes, "CsWebUiWindowProbes.csproj"), `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RaxApplicationFrontendBuildEnabled>false</RaxApplicationFrontendBuildEnabled>
    <RaxApplicationFrontendGeneratedDirectory>$(BaseIntermediateOutputPath)rax-bridge/typescript</RaxApplicationFrontendGeneratedDirectory>
    <RestoreAdditionalProjectSources>${feed}</RestoreAdditionalProjectSources>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="CommunityToolkit.Mvvm" Version="${toolkit}" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="${dependencyInjection}" />
    <PackageReference Include="RunicArtifex.Application.Views.CsWebUi" Version="${testVersion}" />
  </ItemGroup>
</Project>
`);
  await run("dotnet", ["build", "CsWebUiWindowProbes.csproj", "-c", "Release"], probes);
  const probe = join(probes, "bin/Release/net10.0/CsWebUiWindowProbes.dll");
  const failedConstruction = await run("dotnet", [probe, "--probe-factory-failure"], probes);
  if (!failedConstruction.includes("FIRST_WINDOW_FACTORY_FAILURE_OK"))
    throw new Error(`The packaged Window factory did not release its failed construction scope:\n${failedConstruction}`);
  const closedWindow = await run("dotnet", [probe, "--probe-window-close"], probes);
  if (!closedWindow.includes("FIRST_WINDOW_CLOSE_OK"))
    throw new Error(`The packaged Window did not close its host cleanly:\n${closedWindow}`);
  const closeGuard = await run("dotnet", [probe, "--probe-close-guard"], probes);
  if (!closeGuard.includes("FIRST_WINDOW_CLOSE_GUARD_OK"))
    throw new Error(`The packaged guarded Window did not warn or guard RequestCloseAsync on CS-WebUI:\n${closeGuard}`);
  const missingBridge = await run("dotnet", [probe, "--probe-missing-bridge"], probes);
  if (!missingBridge.includes("FIRST_WINDOW_MISSING_BRIDGE_OK"))
    throw new Error(`The packaged Window did not report a missing Bridge registration:\n${missingBridge}`);
  const showFailure = await run("dotnet", [probe, "--probe-show-failure"], probes);
  if (!showFailure.includes("FIRST_WINDOW_SHOW_FAILURE_OK"))
    throw new Error(`The packaged Window did not report a browser that could not show it:\n${showFailure}`);
  const platformServices = await run("dotnet", [probe, "--probe-platform-services"], probes);
  if (!platformServices.includes("CSWEBUI_PLATFORM_SERVICES_OK"))
    throw new Error(`The packaged CS-WebUI platform services did not report their documented results:\n${platformServices}`);
  const browser = await run("node", [join(example, "browser-smoke.mjs")], root, {
    ...process.env,
    RAX_FIRST_WINDOW_DLL: join(consumer, "bin/Release/net10.0/ConsumerFirstWindow.dll")
  });
  if (!browser.includes("FIRST_WINDOW_OK")) throw new Error(`Browser journey failed:\n${browser}`);
  console.log("FIRST_WINDOW_PACKAGE_OK|pack|restore|generate|failed-construction|close|close-guard|missing-bridge|platform-services|browser");
} finally {
  await rm(temporary, { recursive: true, force: true });
  if (testVersion) {
    const cache = process.env.NUGET_PACKAGES ?? join(homedir(), ".nuget/packages");
    for (const [packageId] of packageProjects)
      await rm(join(cache, packageId.toLowerCase(), testVersion.toLowerCase()), { recursive: true, force: true });
  }
}
