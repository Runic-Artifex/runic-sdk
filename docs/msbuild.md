# MSBuild properties and items

Every MSBuild property and item that a Runic Artifex SDK package or tool reads from an
application's project, by package. Each row links to the section that describes
it in full; the defaults there are the reference. The
[release policy](../eng/release/README.md#what-counts-as-breaking) covers the
names on this page: a removed or renamed one, or a changed default that breaks a
build, is a breaking change.

Not on this page, and not settings: names that start with `_Rax`, the
targets of the Runic Artifex packages, the Bridge generator's command line and the files
it writes under `obj/`. A target's name and order are internal, so run your own
targets around MSBuild's (`AfterTargets="Build"`), except for the three extension
points that RunicArtifex.Application.Views documents, `RaxViewsGenerateBridge`,
`RaxViewsBuildFrontend` and `RaxViewsCopyFrontend`
([Build properties](../packages/dotnet/RunicArtifex.Application.Views/README.md#build-properties)).
Internal properties and items start with `_Rax`. Two exceptions predate that rule:
RunicArtifex.Desktop still reads `RaxDesktopKestrelReferenced` and `RaxDesktopNativeServerReferenced`, the markers
that the server packages of 0.20 and earlier set (since 0.21 they set `_RaxDesktopKestrelReferenced` and
`_RaxDesktopNativeServerReferenced`); they are internal, not settings. The `RaxTranslationsGeneratedFile` item is
the handshake between Runic Artifex Translations' build, which adds the files it
generates, and RunicArtifex.Application.Views, which mirrors them into the frontend
(`RaxApplicationFrontendTranslations`); it is not a setting either, and the
two packages change it together. Likewise `RaxPrivilegedActionsDependsOn`, to which each platform package appends its
own target (which depends on `RaxValidatePrivilegedActions`) so that it runs before the `PrivilegedActions` class is
written, and the read-only `RaxPrivilegedActionsReservedNames` (`All`, `MacOSDaemon`, `WindowsElevation`, the names
an action cannot have): they are the protocol between RunicArtifex.Platform and the platform packages, not application
settings.

Runtime feature-switch names are not settings either: the `RunicArtifex.*` `RuntimeHostConfigurationOption` items that the
Runic Artifex targets add, such as `RunicArtifex.Application.Views.Blobs`, `RunicArtifex.Application.Views.DevelopmentOnlyViews` or
`RunicArtifex.Desktop.WebUiRemoteDebugging`. Set the MSBuild property on this page instead (`RaxBridgeBlobs`,
`RaxDevelopmentOnlyViews`, `RaxDesktopRegionHost`, `RaxDesktopServer`); a name, value or meaning of a
feature switch can change in any release. `RaxDevelopmentOnly.FeatureSwitch` is public, for `AppContext` checks
in application code ([Development-only views and members](packaging.md#development-only-views-and-members)).

A renamed setting keeps its old name working with a warning; the former
names are listed in
[Moved and renamed since 0.7.0-preview.6](../packages/dotnet/RunicArtifex.Application.Views/README.md#moved-and-renamed-since-070-preview6)
and the [migration guide](migration-1.0.md).

The .NET SDK's own `EnableWindowsTargeting` is not on this page, but a Windows
target framework (WPF on `net10.0-windows`) needs it to restore and build on
Linux and macOS. Set it in the application's `Directory.Build.props`, since no
package can set it before the restore; see
[Building a Windows application on Linux or macOS](packaging.md#building-a-windows-application-on-linux-or-macos).

## RunicArtifex.Application.Views

See [Build properties](../packages/dotnet/RunicArtifex.Application.Views/README.md#build-properties).
The host adapters (Desktop, CS-WebUI, WPF) bring these targets in.

| Name | Kind | Default | Purpose |
| --- | --- | --- | --- |
| `RaxApplicationFrontendDirectory` | property | `Frontend` | The frontend's `package.json` directory. |
| `RaxApplicationFrontendGeneratedDirectory` | property | `<frontend>/src/generated` | Where the generated TypeScript clients go. |
| `RaxApplicationFrontendPackageManager` | property | from `package.json` or the lock file, else `npm` | `npm`, `pnpm` or `bun`. |
| `RaxApplicationFrontendCodegenRuntime` | property | the first of `node` and `bun` on `PATH` (`bun` first with the `bun` package manager) | The Node.js or Bun command that runs the TypeScript emitter, which writes the generated clients (since 0.24; [RAXBRIDGE084](diagnostics.md#raxbridge084)). |
| `RaxApplicationFrontendBuildCommand` | property | the package manager's `run build` | The production frontend build. An optimized build (`Optimize=true`: Release, `dotnet publish`) runs it with `NODE_ENV=production` unless the environment sets `NODE_ENV`, so Bun's bundler resolves the production build of `@runic-artifex/views`; a Debug build leaves `NODE_ENV` unset. |
| `RaxApplicationFrontendInstallCommand` | property | the package manager's locked install | The install before the build. |
| `RaxApplicationFrontendAllowUnlockedInstall` | property | `false` | Install without a lock file. |
| `RaxApplicationFrontendInstallEnabled` | property | `true` | `false` when something else installs the packages, the same as `RaxApplicationFrontendInstallMode=Never`. A member of a JavaScript workspace installs once at the workspace root (0.24). |
| `RaxApplicationFrontendInstallMode` | property | `Auto` | `Auto` installs the frontend packages when the lock file, a `package.json` or the package manager changed, or `node_modules` is incomplete; `Always` on every build; `Never` leaves it to you (0.24). |
| `RaxApplicationFrontendWorkspaceRoot` | property | the nearest folder above the frontend with `workspaces` in its `package.json` or a `pnpm-workspace.yaml` | The JavaScript workspace root where a frontend without its own lock file installs (0.24); `none` installs the frontend on its own. |
| `RaxApplicationFrontendNodeModulesDirectory` | property | none | A `node_modules` installed elsewhere, such as by the Nix builder. |
| `RaxApplicationFrontendBuildEnabled` | property | `true`, `auto` in a client library | `false` when another tool builds the frontend; `auto` builds it when its `package.json` has a `build` script (0.24). |
| `RaxApplicationFrontendBundleDirectory` | property | none | A folder where every project that declares Views writes its built page, generated clients and its entry of `web-bundle.json` (`rax.web-bundle/1`) after its build, for a publish on another machine (0.24, D082). A relative path is relative to the directory the build starts in. |
| `RaxApplicationFrontendPrebuiltDirectory` | property | none | A web bundle that a build with `RaxApplicationFrontendBundleDirectory` wrote: every project that declares Views takes its page from its entry, after checking the entry's View fingerprints and host against this build, and runs no install, frontend build or client emission, so no Node.js or Bun (0.24, D082). Also read from the environment. |
| `RaxApplicationFrontendPrebuiltCheck` | property | `error` | `warning` publishes a prebuilt frontend whose Views or host differ from the build's, with a warning (`RAXBRIDGE094`, `RAXBRIDGE095`). |
| `RaxApplicationFrontendCopyEnabled` | property | `true`, `false` in a client library | Mirror the frontend output to the web root. |
| `RaxApplicationFrontendDevSessionEnabled` | property | `true` | `false` makes a build ignore a running `dotnet rax dev` session, which otherwise skips the frontend build and keeps dev's development pages in the web root (since 0.20). |
| `RaxApplicationFrontendOutputDirectory` | property | `dist` | The frontend build's output, relative to the frontend directory. |
| `RaxApplicationFrontendWebRoot` | property | `www` | The web root below the build and publish output. |
| `RaxApplicationFrontendTranslations` | property | `false` | `true` mirrors the Translations ESM of the project's catalog into the frontend before it builds, for a page that imports it without the Translations Vite plugin. Needs `RaxTranslationsEmitEsm=true`. |
| `RaxApplicationFrontendTranslationsDirectory` | property | `<frontend>/.rax/translations` | Where `RaxApplicationFrontendTranslations` mirrors the ESM. |
| `RaxApplicationToolRestoreEnabled` | property | `true` | `false` keeps the build from running `dotnet tool restore` for a project that declares a `RaxTranslationProject` and whose tool manifest lists `RunicArtifex.Translations.Tool` (since 0.25). A failed restore is [`RAXBRIDGE097`](diagnostics.md#raxbridge097). |
| `RaxApplicationFrontendDelivery` | property | `Files` | `Files` or `Embedded`. |
| `RaxApplicationHost` | property | the only host adapter referenced | `desktop` or `cswebui`, when a project references both. |
| `RaxApplicationFrontendCompositionType` | property | `<RootNamespace>.RaxViewsComposition` | The generated composition class. |
| `RaxApplicationFrontendModelAssembly` | property | the project itself | A separately built ViewModel assembly. |
| `RaxApplicationFrontendClientLibrary` | property | `false` | `true` generates the project's Views' TypeScript as a module that other frontends import: `rax-clients.ts` (clients, named types and `raxClientContracts`) and `rax-mocks.ts` in the generated directory. Its Views are required, it builds and copies no frontend by default, and applications that reference it do not copy its frontend (since 0.24). |
| `RaxApplicationFrontendGenerationEnabled` | property | inferred | `true` requires Bridge generation, `false` turns it off. |
| `RaxApplicationFrontendDocumentationEnabled` | property | `true` | XML documentation for comments in the generated TypeScript. |
| `RaxApplicationFrontendWindowProject` | property | `false` | Marks the Window project that `dotnet rax dev` and `doctor` run. |
| `RaxApplicationFrontendBootstrap` | property (read-only) | set by the targets | `true` only in the bootstrap pass. |
| `RaxDevelopmentOnlyViews` | property | `auto` | `auto` leaves [development-only views and members](packaging.md#development-only-views-and-members) (`[RaxDevelopmentOnly]`) out of optimized trimmed and NativeAOT publishes (`Optimize` `true`, as in Release; since 0.25, before every trimmed or NativeAOT publish); `true` keeps them in every publish (since 0.22). Builds, `dotnet run`, untrimmed publishes and unoptimized publishes, such as Debug ones, always keep them. Another value, such as `false`, is warning [`RAXBRIDGE075`](diagnostics.md#raxbridge075) and builds as `auto` (since 0.23). |
| `RaxBridgeBlobs` | property | `auto` | `auto` turns Bridge blobs and uploads (`blobs/1`) off in a trimmed or NativeAOT publish when no assembly's generated Bridges hold a `RaxBlob` or take a `RaxUpload` and no referenced assembly names either type, so the executable leaves the blob store and the hosts' blob endpoints out (since 0.23); `true` keeps them in every publish. Builds, `dotnet run` and untrimmed publishes always keep them. Another value, such as `false`, is warning [`RAXBRIDGE075`](diagnostics.md#raxbridge075) and builds as `auto` (since 0.23). |
| `RaxApplicationFrontendInput` | item | none | An input outside the frontend directory that rebuilds it. |
| `RaxApplicationFrontendBuildEnvironment` | item | none | An environment variable that changes the built frontend. |
| `RaxApplicationFrontendClientModule` | item | none | On an application: `Include` is the simple name of a referenced assembly built with `RaxApplicationFrontendClientLibrary=true`, and `Specifier` (required) the module specifier of its generated `rax-clients.ts`, such as `@acme/shared-ui/generated`. The application generates the Bridges of the library's Views and imports their clients from the specifier instead of generating copies, and `rax-client-modules.ts` makes a package generated from another build of the library a TypeScript error (since 0.24). A malformed item is [`RAXBRIDGE082`](diagnostics.md#raxbridge082). |

## dotnet rax

[`dotnet rax dev`](../tools/RunicArtifex.Tool/README.md#project-properties) also reads
`RaxApplicationFrontendDirectory`, `RaxApplicationFrontendOutputDirectory` and
`RaxApplicationFrontendWebRoot`, and:

| Property | Default | Purpose |
| --- | --- | --- |
| `RaxApplicationFrontendDevServerKind` | `angular` or `vite` from the frontend's files | The development server to start. |
| `RaxApplicationFrontendViteDevServerEntry` | the first `src/main.*`, or the SvelteKit root route, below Vite's root | The module that confirms the Vite server, as its path below Vite's root (`/main.ts` for `<root>/main.ts`). |
| `RaxApplicationFrontendViteConfiguration` | the frontend's `vite.config.*` | The Vite configuration. |
| `RaxApplicationFrontendViteRoot` | the frontend directory | Vite's `root`, relative to the frontend directory, against which `doctor` checks the entry module; set it when `vite.config.*` sets `root`. |
| `RaxApplicationFrontendDevServerDocument` | per development server | The HTML documents the server renders, separated by `;`. |
| `RaxApplicationFrontendDevWatchTarget` | none | An MSBuild target that watches the frontend without a development server. |
| `RaxApplicationFrontendDevSessionProject` | none (set by `dev`) | The project whose frontend `dev`'s development server serves, a global property that `dev` passes to its builds (0.24). Only that project skips its production frontend build and copy; referenced projects, such as a client library, build their frontend packages. |

[`dotnet rax package`](../tools/RunicArtifex.Tool/README.md#package-the-application)
reads the SDK's `ApplicationId`, `ApplicationTitle`, `Version`, `Description`,
`PackageProjectUrl` and `PackageLicenseExpression`, and (see also the
[packaging guide](packaging.md#the-manifests)):

| Property | Default | Purpose |
| --- | --- | --- |
| `RaxApplicationPublisher` | none | The MSIX `Publisher`; `--publisher` overrides it. |
| `RaxApplicationUrlSchemes` | none | The URL schemes the packages declare. |
| `RaxApplicationFileTypes` | none | The file types the packages declare. |
| `RaxApplicationWebLinkHosts` | none | The web link hosts the packages declare. |
| `RaxApplicationDBusActivatable` | none | D-Bus activation of the Linux packages. |
| `RaxPackageIcon` | `icons/icon.png` | The 512 px PNG icon, the application's only icon: the build derives the Windows `.ico` and the macOS development bundle's icon from it too ([the application icon](packaging.md#the-application-icon)). |
| `RaxPackageName` | the lower-cased assembly name | The deb and rpm package name. |
| `RaxPackageFormerNames` | none | The deb and rpm package's former names, separated by `;`, whose earlier versions the package replaces (since 0.26). See [Renaming the deb or rpm package](packaging.md#renaming-the-deb-or-rpm-package). |
| `RaxPackagingDirectory` | `packaging/` | Manifest overrides. |
| `RaxMacSandbox` | `false` | Sign the macOS bundle for the App Sandbox. |
| `RaxMacApplicationCategory` | none | The macOS `LSApplicationCategoryType`. |
| `RaxMacFileTypeIdentifiers` | none | Uniform type identifiers of file types the application does not own. |
| `RaxMacFileTypeHandlerRank` | `Alternate` | The macOS handler rank of those types: `Alternate` or `Default`. |
| `RaxMacCameraUsageDescription` | none | `NSCameraUsageDescription` and the camera entitlement. |
| `RaxMacMicrophoneUsageDescription` | none | `NSMicrophoneUsageDescription` and the audio-input entitlement. |
| `RaxApplicationLocales` | none | The languages the packages declare, the first being the development language: `en;de;pt-BR`. See [Languages](packaging.md#languages). |

The `RaxApplicationLocale` item adds a language too, with the application's
name and description in it: `<RaxApplicationLocale Include="de" Name="Notizen" Description="Notizen für alle" />`.

## RunicArtifex.Assets

See [Embed a Vite build](../packages/dotnet/RunicArtifex.Assets/README.md#embed-a-vite-build).

| Property | Default | Purpose |
| --- | --- | --- |
| `RaxAssetsDist` | none | The directory to pack and embed. |
| `RaxAssetsEmbeddedArchive` | none | An existing canonical archive to embed instead. |
| `RaxAssetsEntryPoint` | `index.html` | The archive's entry file. |
| `RaxAssetsDistExclude` | `rax-assets.zip` | Files to leave out; the value replaces the default. |
| `RaxAssetsDefaultExcludes` | `true` | `false` packs `.git` directories and `.env*` files too. |
| `RaxAssetsEmbeddedResourceName` | `RunicArtifex.Assets.StaticFiles` | The manifest resource name. |
| `RaxAssetsPackerPath` | the packer in the package | The asset packer the build runs ([`RAXAS2003`](diagnostics.md#raxas2003)). |

## RunicArtifex.Application.Views.Desktop

| Property | Default | Purpose |
| --- | --- | --- |
| `RaxDesktopRegionHost` | `true` | `false` for an application whose pages declare no [hosted regions](hosted-regions.md): the host no longer follows its pages' regions, and a trimmed or NativeAOT build leaves the region host out. Guests can still show their windows in native windows. Applies to every build. |

## RunicArtifex.Desktop

See [MSBuild properties](../packages/dotnet/RunicArtifex.Desktop/README.md#msbuild-properties).

| Property | Default | Purpose |
| --- | --- | --- |
| `RaxDesktopServer` | the referenced server package: `Native` with `RunicArtifex.Desktop.NativeServer` (also when both are referenced), else `Kestrel` with `RunicArtifex.Desktop.Kestrel` | The presentation server: `Native`, `Kestrel`, or `None` for an executable that opens no Runic Artifex Desktop window. A trimmed or NativeAOT build keeps only the selected server, and none for `None`. Diagnostics [`RAXDESK003`](diagnostics.md#raxdesk003), [`RAXDESK004`](diagnostics.md#raxdesk004) and [`RAXDESK007`](diagnostics.md#raxdesk007) report a wrong value or a missing or unused server package. |
| `RaxDesktopMinimalHost` | `false` | Build each surface's listener from an empty ASP.NET Core builder. |

## RunicArtifex.Desktop.NativeServer

See [NativeAOT and an application's own Rust library](../packages/dotnet/RunicArtifex.Desktop.NativeServer/README.md#nativeaot-and-an-applications-own-rust-library).

| Property | Default | Purpose |
| --- | --- | --- |
| `RaxDesktopNativeServerLinkage` | `Static` | How a NativeAOT publish gets the server: `Static` links the static library of `RunicArtifex.Desktop.NativeServer.Static.<rid>` into the executable, `Shared` puts the shared library beside it, and `Application` leaves the server to the application's own Rust library, which links the `runic-artifex-server` crate. Other builds always use the shared library. |
| `RaxDesktopNativeServerLibraryDirectory` | none | A directory whose `librax_server.so`, `.dylib` or `.a`, or `rax_server.dll` or `.lib`, replaces the package's, such as a library built from source ([Nix builder](../nix/README.md)). |

## RunicArtifex.Spelling

See [Build](../packages/dotnet/RunicArtifex.Spelling/README.md#build). RunicArtifex.Spelling is a preview package, outside the 1.0
promise.

| Property | Default | Purpose |
| --- | --- | --- |
| `RaxSpellingBundledDictionaries` | `true` | `false` leaves the bundled English dictionaries out of the build and publish output (`dictionaries/`). |

## RunicArtifex.Platform and the privileged-action packages

See [Declare privileged actions](../packages/dotnet/RunicArtifex.Platform/README.md#declare-privileged-actions).

| Name | Kind | Default | Purpose |
| --- | --- | --- | --- |
| `RaxPrivilegedAction` | item | none | A privileged action. |
| `RaxPrivilegedCommand` | item | none | A command under one action. |
| `RaxPrivilegedActionsClassName` | property | `PrivilegedActions` | The generated class. |
| `RaxPrivilegedActionsNamespace` | property | `$(RootNamespace)` | Its namespace. |
| `RaxApplicationIconGenerationEnabled` | property | `true` | `false` turns off the icons the build derives from `RaxPackageIcon` (since 0.23): the `.ico` it uses as `ApplicationIcon` when the project sets none, the PNG beside the executable that a Desktop window shows on macOS outside a bundle, and the macOS development bundle's `icon.icns`. A project with its own `ApplicationIcon` (or `Win32Resource`) keeps it either way. See [the application icon](packaging.md#the-application-icon). |
| `RaxPublishAllPlatformAssemblies` | property | `false` | `true` keeps every operating system's `RunicArtifex.Platform` providers and Linux-only libraries in a `dotnet publish -r` for a Windows, macOS or Linux RuntimeIdentifier. By default (since 0.22) such a publish, framework-dependent or self-contained without trimming, with or without ReadyToRun or single-file, ships only its own operating system's (`RunicArtifex.Desktop.Gtk4`, whose `WithGtk4()` runs on every operating system, stays; its GirCore bindings ship only for Linux), and code that calls another operating system's provider from a method that also runs on this one gets `FileNotFoundException`. Builds, `dotnet run`, publishes without `-r`, trimmed and NativeAOT publishes, and so every `dotnet rax package` output (NativeAOT), are not affected. |

[RunicArtifex.Platform.Linux.Polkit](../packages/dotnet/RunicArtifex.Platform.Linux.Polkit/README.md#declare-actions):

| Property | Default | Purpose |
| --- | --- | --- |
| `RaxPolkitPolicyName` | `$(ApplicationId)`, else `$(AssemblyName)` | The policy file's name. |
| `RaxPolkitPolicyOutputPath` | `share/polkit-1/actions/` | Where the policy goes in the output. |
| `RaxPolkitPolicyCopyEnabled` | `true`, except for `win-*` and `osx-*` | Copy the policy to the output and publish directories. |
| `RaxApplicationInstallPrefix` | `/usr` | The install prefix an action's `Program` can name; the [Nix builder](../nix/README.md) sets it to `$out`. |

[RunicArtifex.Platform.MacOS](../packages/dotnet/RunicArtifex.Platform.MacOS/README.md#build):

| Property | Default | Purpose |
| --- | --- | --- |
| `RaxMacPrivilegedDaemonLabel` | none | The launchd label and XPC Mach service name. |
| `RaxMacBundleIdentifier` | `$(ApplicationId)` | The application's bundle and code-signing identifier. |
| `RaxMacTeamIdentifier` | none | The signing Team ID. |
| `RaxMacPrivilegedDaemonProgram` | none | The daemon executable's path in the bundle. |
| `RaxMacPrivilegedDaemonIdentifier` | the label | The daemon's code-signing identifier. |
| `RaxMacLaunchDaemonOutputPath` | `Library/LaunchDaemons/` | Where the property list goes in the output. |
| `RaxMacLaunchDaemonPlistCopyEnabled` | `true` | Copy the property list to the output and publish directories. |
| `RaxMacPrivilegedDaemon` | `false` | `true` in the daemon's project. |
| `RaxMacPrivilegedDevelopmentSigning` | `false` | Accept development-signed code; local development only. |
| `RaxMacDevelopmentBundle` | `true` | On macOS, `dotnet run` starts the application from a development bundle ([details](../packages/dotnet/RunicArtifex.Platform.MacOS/README.md#development-bundle)). |

[RunicArtifex.Platform.Windows.Elevation](../packages/dotnet/RunicArtifex.Platform.Windows.Elevation/README.md#write-the-helper):

| Property | Default | Purpose |
| --- | --- | --- |
| `RaxWindowsElevatedHelper` | `false` | `true` in the elevated helper's project. |

## RunicArtifex.Platform.Linux.DBus

See [Generate proxies and services](../packages/dotnet/RunicArtifex.Platform.Linux.DBus/README.md#generate-proxies-and-services).
These are metadata of an `AdditionalFiles` item, not properties.

| Metadata | Default | Purpose |
| --- | --- | --- |
| `RaxDBusMode` | required | `Proxy`, `Service` or `Proxy,Service`. |
| `RaxDBusNamespace` | required | The generated types' namespace. |
| `RaxDBusVisibility` | `internal` | `internal` or `public`. |
| `RaxDBusClassName` | derived from the interface | The generated class's name. |
