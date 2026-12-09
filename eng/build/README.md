# Managed build policies

The root `Directory.Build.props` supplies workspace identity and `RaxSdkRoot`.
Managed projects explicitly import their policy from this directory, so moving a
project does not silently change its language, analyzer or package settings.

- `application`: View runtime (`RunicArtifex.Application.Views`), CS-WebUI, Desktop, ReactiveUI and
  testing adapters, the BridgeCodegen tools, `RunicArtifex.Tool`, templates, the
  `RunicArtifex.Platform*` native-service packages and their tests.
- `assets`: archive/runtime adapters and asset packer.
- `desktop`: `RunicArtifex.Desktop`/`RunicArtifex.Desktop.Gtk4`, their tests and native smoke checks.

`application` and `assets` are thin wrappers over
`common.props`/`common.targets`. They differ only in package tags, icon and the name
of their build-mode switch (`RaxApplicationBuildMode`, `RaxAssetsBuildMode`).
`Development` is the default; CI selects `Verification`, which treats warnings as errors and enables
NuGet audit and trim/AOT analyzers for shipping projects. A shipping project sets
`Rax<Component>ShippingProject`, which also marks it trimmable and AOT-compatible
unless it sets `RaxTrimmable=false` (the test-only `RunicArtifex.Application.Testing` does);
build-time tools such as BridgeCodegen leave it unset. Package versions come
from `eng/Versions.props`: `RaxSdkVersion`, and `RaxCsWebUiPackageVersion`
for `RunicArtifex.Application.Views.CsWebUi` and `RaxSpellingPackageVersion` for
`RunicArtifex.Spelling`, which can differ (CONTRIBUTING.md, "Versions and toolchain pins"). Desktop keeps its separate policy and sets
`IsAotCompatible` and `IsTrimmable` itself. Package consumers receive
`RunicArtifex.Desktop.targets` through `buildTransitive`; repository projects that
reference `RunicArtifex.Desktop` directly or transitively set
`RaxImportDesktopTargets=true` instead, and `eng/desktop-targets.test.mjs`
keeps that list exact. `bun eng/generate-shipping-projects.mjs --check`
fails when a listed shipping project lacks its policy's flag; template packages,
which contain no assemblies, are exempt.

Props are imported before a project's property groups. Matching targets are imported
after its items. Root `Directory.Build.targets` applies Desktop's host profile
switch to source consumers. Desktop takes only WebView2's native loader assets;
its COM callbacks are generated at build time for NativeAOT. NuGet dependency
versions remain in the root `Directory.Packages.props`.

Packing pins dependencies on shipping workspace projects to exact NuGet versions.
The project inventory in `shipping-projects.props` is generated from
`eng/workspace.json`; regenerate it with `bun eng/generate-shipping-projects.mjs`
when that inventory changes. External dependency ranges are preserved. Explicit
internal `PackageReference` entries must also use exact `[version]` ranges.

## Target frameworks and runtime async

`target-frameworks.props`, which the root `Directory.Build.props` imports, holds the target frameworks of the shipping
libraries (#1460, D088.1): `RaxLibraryTargetFrameworks` (`net10.0;net11.0`) and, for the WPF packages and the
Windows build of RunicArtifex.Application.Views.Desktop, `RaxLibraryWindowsTargetFrameworks` (`net10.0-windows;net11.0-windows`).
A library sets one of them as its `TargetFrameworks`; one of the `desktop` policy sets it before importing
`desktop.props`, which sets `TargetFramework` when no `TargetFrameworks` is set. Analyzers and source generators stay
`netstandard2.0`; tools (BridgeCodegen, the assets packer, `RunicArtifex.Tool`, `rax-create`), tests and examples stay on
`RaxTargetFramework` (`net10.0`), except the suites that also run on `net11.0` (`RaxNet11TestTargetFrameworks`,
[eng/ci/README.md](../ci/README.md#net-sdks)). RunicArtifex.Desktop.NativeServer and its static packages carry no assembly
and keep their `net10.0` dependency group, which a `net11.0` application uses.

`runtime-async.targets` compiles a shipping project's `net11.0` build (any framework compatible with `net11.0`) with
`<Features>$(Features);runtime-async=on</Features>`: .NET 11's runtime suspends and resumes its async methods, so NativeAOT
compiles no state machine, box or builder per async method. `async void` methods and async iterators keep the
classic transformation; in the libraries those are only the platform services' `Watch…Async` streams and the D-Bus
signal subscriptions. `-p:RaxRuntimeAsync=false` builds without it. `aot/desktop-net11/rax-async-state-machines`
(tests/scaling/README.md) fails when a library's `net11.0` build loses it.

Both builds share one `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`, since their public API is the same; code
for one framework only (`#if NET11_0_OR_GREATER`, such as an overload that .NET 10 lacks) stays internal. Package
validation compares each framework's assets with the same framework of the baseline release, which has both since
0.25.0, and its compatible-framework check requires the `net11.0` assembly to have every API of the `net10.0` one.
An item that a multi-targeted project packs is in its outer build, which globs no default items, so pack files with
`<None Include="…" Pack="true" />`, not `Update`. A repository project that imports package targets explicitly, as a
consumer's build would through NuGet, imports them only when `TargetFramework` is set, as NuGet does.

## Release links

`release-links.targets` builds documentation links that name the release tag,
`v$(PackageVersion)`, instead of `main`. A project that sets
`RaxGenerateReleaseLinks=true` compiles an internal `RaxReleaseLinks` class
in its root namespace (or `RaxReleaseLinksNamespace`). Its
`ExperimentalUrlFormat` is the `UrlFormat` of every `[Experimental]` attribute,
pointing at the ID's entry in [docs/experimental.md](../../docs/experimental.md);
`eng/experimental.test.mjs` keeps the attributes and the page in step.
`RunicArtifex.Application.Views.Wpf` also ships `buildTransitive`
targets that suppress its experimental ID in the project's intermediate
`.g.cs` files, where the WPF markup compiler declares named controls. Root
`Directory.Build.targets` imports them for repository WPF projects.

It also keeps the other links that leave a package on the release tag:

- Packing a project with a `PackageReadmeFile` packs a copy of the README in which
  this repository's `blob/main` and `tree/main` links name the tag and relative
  links become absolute links at the tag. A remaining `main` link of any Runic Artifex
  Artifex repository fails the pack; link to the package registry or the
  documentation portal instead. Nothing else in the README changes: the copy is
  written byte for byte, so backslashes such as shell line continuations survive
  on Linux (`eng/release/readme-pack.test.mjs` packs and compares).
  `eng/release/readme-links.mjs` applies the same rules to npm packages, and
  `bun run pack` checks every staged README.
- `RaxReleaseLinks.Diagnostic(id)` is the ID's entry in
  [docs/diagnostics.md](../../docs/diagnostics.md) (`RaxDiagnosticsCatalog`) at
  the tag, so a new diagnostic needs only its catalog entry.
- `<RaxPackDiagnosticsHelpLinks>true</RaxPackDiagnosticsHelpLinks>` packs a
  `buildTransitive` props file that sets `_RaxDiagnosticsHelpLinkBase` at the tag,
  for `HelpLink="$(_RaxDiagnosticsHelpLinkBase)<lowercase ID>"` on the package's
  coded `Error` and `Warning` tasks. A package that ships its own `buildTransitive/<PackageId>.props`
  sets `RaxDiagnosticsHelpLinksPropsName` to another file name and imports that
  file from its props, as `RunicArtifex.Assets` does.

`eng/diagnostics.test.mjs` fails when a reported ID has no catalog entry, a catalog
entry is stale, or a reporting project does not link to the catalog.

## Public API

`public-api.targets` applies to every shipping library (tools and template packages
expose no referenceable assemblies). It references
`Microsoft.CodeAnalysis.PublicApiAnalyzers`, which compares the compiled public
surface with the project's `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`.
These files are analyzer inputs and are not packed. A new or changed public member
without a matching entry reports RS0016, a removed one RS0017; `Verification` builds
treat both as errors. Add new API to `PublicAPI.Unshipped.txt` (the IDE code fix does
this) and mark removals with `*REMOVED*` there.

Packing also runs package validation against `RaxPackageValidationBaselineVersion`
from `eng/Versions.props`, the last published release. An intentional binary break
is recorded in the project's `CompatibilitySuppressions.xml`; regenerate it with
`dotnet pack <project> -p:ApiCompatGenerateSuppressionFile=true`.
A package that has never been published sets `<RaxPackageValidationBaselineMissing>true</RaxPackageValidationBaselineMissing>`,
which skips the baseline comparison, and `<RaxPackageFirstReleaseVersion>` to its first release.
`eng/workspace.test.mjs` fails once the baseline reaches that release, so the opt-out cannot outlive it.

Use root commands and the artifact/component inventory in `eng/workspace.json`.
