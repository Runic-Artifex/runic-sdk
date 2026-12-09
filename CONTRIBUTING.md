# Contributing to Runic Artifex SDK

Run all workspace commands from the SDK root. Install the versions in `global.json`,
`.node-version` and `package.json`, and the .NET 10 runtime and ASP.NET Core runtime
that the projects run on (or the .NET 10 SDK of `bun eng/toolchain.mjs dotnetSdk`,
which brings both); Linux developers can use `nix develop`.

```sh
bun run bootstrap
bun run build
bun run test application
```

Use `RunicArtifexSdk.Core.slnx` for libraries, tools and managed tests, or `RunicArtifexSdk.slnx`
when working on the editor. `CONFIGURATION=Release` selects release builds; CI
always uses Release.
The compiler tests require a C++20-capable `clang++`.

## Where changes belong

| Change | Location |
| --- | --- |
| Managed library, generator or adapter | `packages/dotnet/<package>` |
| npm runtime or framework integration | `packages/web/<package>` |
| CLI, compiler, packer or project template | `tools/<tool>` |
| First-party application | `apps/<app>` |
| Maintained migration or getting-started example | `examples/<scenario>` |
| Managed/native tests | `tests/dotnet`, `tests/native` |
| Cross-package consumer checks | `tests/web`, `tests/templates` |
| Required consumer inputs and invalid-data fixtures | `tests/fixtures` |
| Shared contracts, schemas and conformance data | `specs/<component>` |
| Package guidance and product specifications | Package READMEs, `specs` |
| Shared portal and portal guides | [site/docs](https://github.com/Runic-Artifex/site/tree/main/docs) |
| Build, CI and release tooling | `eng` |

Update `eng/workspace.json` when adding an artifact or changing ownership.

Shared features have one behavior implementation and idiomatic integrations.
For navigation, keep guards, history, results, cancellation and ownership in
`RunicArtifex.Navigation`. ReactiveUI can expose observable/command/scheduler APIs;
Toolkit can compose the async core with native commands and source generators.
WPF/web presentation is a separate integration choice from MVVM framework.
Verify behavioral conformance through real consumers rather than requiring
matching API signatures. Add adapters when concrete consumer friction warrants
them; native framework APIs that already compose well need no symmetry wrapper.

ReactiveUI is the primary MVVM path and CommunityToolkit is supported, but
general-purpose projects (Views and Navigation cores, Platform, Desktop, Assets
and tools) depend on neither. Core code understands `ICommand`,
`INotifyPropertyChanged`, `INotifyDataErrorInfo` and the Runic Artifex attributes; a
library's types are known only to its convention module
(`RunicArtifex.Application.Views/Conventions`, `RunicArtifex.Application.Views.Codegen/Conventions`),
its generator plug-in and its adapter package. `eng/mvvm-layering.test.mjs` fails
when a project outside its allow-list references ReactiveUI, System.Reactive or
CommunityToolkit.Mvvm, directly, through a project reference, in its packed
build files or in its locked package graph.

Use `ProjectReference` and `workspace:*` for internal development dependencies.
Published package names and dependency ranges are public contracts. A package's
shipped targets and native assets stay with it. Shared .NET build policy lives in
`eng/build`; product exceptions must be explicit rather than inherited from a
second repository root. Web packages declare their own build/test dependencies.

The root Bun lockfile and NuGet configuration own development restores. Independent
lockfiles in template and isolated consumer fixtures prove installation behavior;
they are excluded from the active workspace.

## Pull requests

`main` accepts changes only through pull requests. A ruleset requires the
always-run `verify` check from the CI workflow to pass before merging; no
approving review is required for commits attributed to a GitHub account. The
ruleset requires one approval from someone with write access when a pull request
contains commits whose author email is not linked to a GitHub account, so commit
with an email linked to your account. You cannot approve your own pull request.
Branch deletion and force pushes to `main` are
blocked. Organization administrators can bypass the ruleset, but only for
emergencies such as a broken release or a CI outage that blocks a fix; follow an
emergency push with a pull request that records why. With the merge queue enabled,
queue a pull request with `gh pr merge <number> --squash --auto` or **Merge when
ready**; its `verify` check runs again on the queued commit
([eng/ci/README.md](eng/ci/README.md#merge-queue)). Path-filtered workflows,
such as the DynamicData consumer, are not required checks because a skipped
workflow never reports.

### Release notes

A pull request with a user-facing change adds its release notes as fragments under
`eng/release/notes/<version>/`, `<version>` being the candidate on `main`: one file
per entry, in the directory of its section, named by the issue or pull request, for
example `features/951.md` (a `## Title (#951)` section), `breaking/951.md` and
`fixes/965.md` (list items). Never edit `eng/release/notes/<version>.md`: the release
pull request assembles it from the fragments. `bun eng/release/notes.mjs check`
validates them; [the release guide](eng/release/README.md#release-notes) lists the
sections, names and order.

## Verify a change

Run the relevant tests and build/type checks for your change. The focused runner
uses the current checkout and incremental builds, without containers:

```sh
bun run test --list
bun run test application
bun run test web/svelte
bun run test eng/release/contracts.test.mjs
bun run test tests/dotnet/RunicArtifex.Desktop.Tests/RunicArtifex.Desktop.Tests.csproj
```

`bun run verify <scope>` is an alias for the same focused checks. Calling either
without a scope lists the available checks and explicitly reports that no tests
ran. Managed groups build and run their test executables, and a single .NET test
project runs with `dotnet run`. Package scripts own their web tests.

GitHub CI includes package/template consumers and native checks on Linux x64,
Windows x64 and macOS arm64. Pushes to `main` run every job. Pull requests run
the jobs whose inputs changed, using component ownership in `eng/workspace.json`;
see [affected-only pull requests](eng/ci/README.md#affected-only-pull-requests).
Do not routinely duplicate the entire workflow locally. `bun run affected <base-ref>` helps select relevant components
and consumers; include consumers when changing a shared contract.

For workflow debugging, `bun run ci --job templates` or `bun run ci` can run the
GitHub workflow locally with Docker/Podman. See [local CI](eng/ci/README.md).
Keep generated contracts and locks current. Stop after relevant checks pass unless
new changes or failures justify more verification. Manual native/UI checks and
soaks are scoped to the behavior being changed, not every PR or release.

### TUnit suites

The .NET test suites in `tests/dotnet`, the ReactiveUI fixtures in `tests/fixtures`
and the examples' tests use [TUnit](https://tunit.dev) on Microsoft.Testing.Platform
(MTP). Each suite is an executable; run it with `dotnet run --project <suite>`. The
repository's `global.json` does not opt in to the MTP mode of `dotnet test`.

- **Project.** Keep `OutputType` `Exe`. Reference `TUnit.Core`, `TUnit.Engine`,
  `Microsoft.Testing.Extensions.TrxReport` and `Microsoft.Testing.Extensions.CodeCoverage`,
  pinned in `Directory.Packages.props`. The `TUnit` metapackage, which the `rax-app`
  template and the examples use, also adds TUnit's assertion library and MTP telemetry;
  the suites keep their own assertion helpers, and `RunicArtifex.Desktop.Tests` keeps
  `xunit.assert`. Set `TUnitImplicitUsings` to `false`, write `using TUnit.Core;`, and
  delete `Program.cs`: TUnit generates the entry point. A suite that also starts its own
  executable as a child process or helper, or must run inside a native event loop
  (`RunicArtifex.Platform.Runtime.Tests` on macOS), sets `GenerateTestingPlatformEntryPoint` to
  `false`, and its `Program.cs` runs that helper or loop before it builds the test application
  the way the generated entry point does. Commit the suite's `packages.lock.json`
  (`bun run lock:nuget`).
- **Cases.** Each case is a non-static `[Test]` method in a non-static class and fails when
  it throws. A case that had a name in a former runner keeps it as its `[DisplayName]`;
  otherwise it keeps its method name. A case that ran once per value has one
  `[Arguments]` row per value and a `[DisplayName]` with its parameters, such as
  `ResultRaceAsync(seed: $seed, disposeDuringRace: $disposeDuringRace)`. Where
  `System.ComponentModel` is imported, alias `DisplayNameAttribute` to
  `TUnit.Core.DisplayNameAttribute`.
- **Opt-in checks.** Checks that need a native desktop, a display or a manual step are
  `[Explicit]` cases with a `[Category]`. They are listed but run only when a filter
  selects them, for example `--treenode-filter "/*/*/*/*[Category=Native]"`. Options of
  such a check are `--test-parameter <name>=<value>` settings, which the cases read from
  `TestContext.Parameters`. The suites' READMEs list their categories.
- **Running and filtering.** `bun run test <group>` and `bun run test <suite>.csproj` pass
  arguments after the scope to every suite they run. `--list-tests` lists the cases and
  `--treenode-filter "/<assembly>/<namespace>/<class>/<method>"` selects them, with `*` as a
  wildcard, for example
  `dotnet run --project tests/dotnet/RunicArtifex.Navigation.Tests -- --treenode-filter "/*/*/NavigationTests/ResultRaceAsync"`.
  `--filter` is not supported. The exit code is 0 when all selected cases pass, 2 when one
  fails and 8 when none ran.
- **Reports.** `bun run test` and the managed CI job pass `--report-trx --coverage` and
  write `<suite>.trx` and `<suite>.cobertura.xml` to `artifacts/test-results/<suite>`
  (`artifacts/test-results/<group>/<suite>` in CI), which CI uploads as
  `managed-test-results-<group>-<run>` without the TRX attachment copies. On pull requests
  and in the merge queue the managed job writes the TRX reports only
  (`eng/ci/test-managed.mjs --no-coverage`); `main` and the scheduled run keep the coverage.
- **Projects at once in CI.** The managed job runs the planned groups' test projects
  concurrently, three at a time, the longest first (`bun eng/ci/test-managed.mjs --parallel 3
  <group>...`); each project's output is printed when it ends. A project's `[NotInParallel]`
  constraints still apply inside it, but a suite runs beside other suites' processes, so it
  must not depend on the machine being otherwise idle.
  The native job writes `RunicArtifex.Desktop.Tests`'s TRX report and MTP diagnostics to
  `artifacts/native-tests`.
- **Parallelism.** TUnit runs cases in parallel unless told otherwise. Allow it only when no
  case shares static state, `Trace.Listeners`, the current directory, environment
  variables, ports or files with another. The Navigation cases share
  `RaxModelContextRegistry.Shared`, `Trace.Listeners` and static race switches, and
  several are timing-sensitive, so its `AssemblyInfo.cs` runs the suite `[NotInParallel]`.
  Most other suites came from sequential runners and run `[NotInParallel]` too; each
  `AssemblyInfo.cs` names the shared state. `RunicArtifex.Create.Tests`, `RunicArtifex.Assets.Desktop.Tests`
  and the `notes-view-first`, `wpf-hybrid-editor` and `side-panel` example tests share no
  such state and run in parallel.
- **WPF.** The Windows WPF suites run their cases on one STA thread with a WPF `Application`, through
  the `WpfDispatcherExecutor` in each suite, and keep the former order with
  `[NotInParallel("WpfSuite", Order = n)]`.

### Public API changes

Shipping .NET libraries record their public API in `PublicAPI.Shipped.txt` and
`PublicAPI.Unshipped.txt`. Add new or changed members to `PublicAPI.Unshipped.txt`;
CI fails with RS0016 or RS0017 otherwise. See
[the build policy](eng/build/README.md#public-api).

New API follows the conventions that keep it compatible under the
[release policy](eng/release/README.md#what-counts-as-breaking):

- **Async.** An operation that is remote or I/O-bound is `…Async` and takes a
  `CancellationToken` as its last parameter (`= default` where a token is
  optional), not a separate timeout. Platform, Desktop and Views runtime paths
  return `ValueTask`/`ValueTask<T>`; administration and test APIs may return
  `Task`. No `Begin…`/`End…` pairs.
- **Failures.** A host capability (the RunicArtifex.Platform services) returns its
  outcome as a `PlatformResult<T>` (or `PickerResult<T>`, `FileCommitResult`)
  and throws only for caller mistakes, cancellation and use after disposal.
  Administration APIs and the Desktop window host throw exceptions that keep
  the native error. A `Failed` case carries a `PlatformDiagnostic` with the
  native detail when the provider observed one.
- **Records.** A positional record is fine for data Runic Artifex creates; it gains data
  later only as optional `init` properties, never through its primary
  constructor.
- **Enums and string unions.** Say in the type's documentation whether it is
  open (callers handle unknown values; a minor release may add some) or closed.
  Failure codes, rejection reasons, error kinds and diagnostic codes are open.
- **Dependencies.** A third-party type in a public signature makes its package an
  exposed dependency: reference it directly with a range bounded to its major and
  list it under [Dependencies](eng/release/README.md#dependencies). Using another
  Runic Artifex package's internals needs the exact-version reference that package
  dependencies already get.

### Regenerate checked files

When CI reports a stale generated file, run:

```sh
bun run regen
```

It runs these steps in order:

1. `bun tools/RunicArtifex.Tool/metadata/generate.mjs --write` rewrites
   `tools/RunicArtifex.Tool/metadata/rax.compatibility-set.json` from
   `eng/workspace.json`, `eng/support.json` and the toolchain pins, and the
   support table in `README.md` from `eng/support.json`. CI checks both with
   `--check`.
2. `bun eng/generate-shipping-projects.mjs` rewrites
   `eng/build/shipping-projects.props` from `eng/workspace.json`. CI checks it
   with `--check`.
3. `bun eng/run.mjs build` (the same as `bun run build`) builds the Views runtime,
   `RunicArtifexSdk.Core.slnx` and the web packages. The build rewrites the committed
   generated clients in `examples/{first-window,first-window-desktop,multi-window,notes-view-first,notes-reactive-views}/Frontend/src/generated`.
   CI's build job runs the same build and then fails on any changed tracked file.

Commit the resulting changes. `regen` does not change lockfiles or anything outside
the solution:

- Run `dotnet run --project tools/RunicArtifex.Application.Views.Codegen -- --list-diagnostics docs/raxbridge-diagnostics.json`
  after changing a `RAXBRIDGE` code, severity or title in `BridgeDiagnosticCodes.All`.
- Run `bun install` for `bun.lock`.
- Run `bun run lock:nuget` for the NuGet `packages.lock.json` files after changing
  a project or package reference, `Directory.Packages.props`, the .NET SDK pin or
  the projects in `RunicArtifexSdk.Core.slnx`. CI restores with `--locked-mode`. When a
  rebase conflicts on lock files, take either side and rerun the command.
- Run `bun eng/dependencies/update-template-locks.mjs` for the starter locks
  (see [dependency review](eng/dependencies/README.md)).
- Run `bun install` in the example's frontend directory for an example lockfile.
- Rebuild the DynamicData example with the fork to rewrite its generated client
  (see [its README](examples/dynamicdata/README.md)).

### Versions and toolchain pins

`eng/workspace.json` owns the release-train version. Change it with:

```sh
bun run version:bump 0.7.0-preview.1
```

The command rewrites `RaxSdkVersion` in `eng/Versions.props`, every npm
manifest, the native server's Cargo workspace version (`native/Cargo.toml` and
its `native/Cargo.lock` entry) and the CLI compatibility metadata. It leaves
`RaxPackageValidationBaselineVersion` at the last published release and the
independently released `RunicArtifex.CommandLine` pin in `Directory.Packages.props`.
Template locks are stamped from the packed archives. The engineering tests fail
when a copy differs.

`RunicArtifex.Application.Views.CsWebUi` and `RunicArtifex.Spelling`, the preview packages, can
ship on a version of their own: the `"version"` on their `eng/workspace.json`
entry, copied to `RaxCsWebUiPackageVersion` and `RaxSpellingPackageVersion`
in `eng/Versions.props`. Every other package uses the release-train version. `version:bump` moves the CsWebUi version with the
train while the two are equal and keeps it otherwise; set it explicitly with
`bun run version:bump 1.0.0 --cswebui 1.0.0-preview.1`. Packing, the CLI
compatibility metadata and the release scripts read each package's version from
`eng/workspace.json`.

`global.json`, `.node-version`, the `packageManager` in `package.json` and the
.NET 10 SDK and npm/pnpm installs in `.github/actions/setup-sdk/action.yml` own the toolchain pins;
`bun eng/toolchain.mjs` prints them. The repository builds with the .NET 11 SDK of
`global.json`; its projects target `net10.0` and run on the runtime of the .NET 10 SDK
installed beside it, which is also the SDK that applications are certified with
(`dotnetSdk`; see [.NET SDKs](eng/ci/README.md#net-sdks)). The engineering tests check the template
package-manager defaults, the Bun, npm and pnpm archives in `flake.nix` and the .NET 10
SDK in `nix/toolchain` against them; update those copies in the same change.

The DynamicData example and fixture fail to build when `DynamicDataForkRoot` is
not at `dynamicData.forkRevision` from `eng/workspace.json`. Pass
`-p:RaxCheckDynamicDataForkRevision=false` to try a candidate revision.

Tracked Markdown files must not contain broken relative links; the engineering
tests (`bun run test engineering`) check them. Link to files in other repositories
with absolute GitHub URLs.

Repository scripts, build tools and verification use the Bun version pinned in
`package.json`. Use `bun run --bun` when invoking package scripts so Node shebangs
also run under Bun. Node is retained for npm/pnpm package and template compatibility checks, not the default workspace
runtime. `node:` imports refer to compatible APIs and do not require launching Node.
Native CI runs on Linux (x64 and arm64, glibc and musl), Windows (x64 and arm64)
and macOS on Apple silicon; Intel macOS is not supported. `eng/support.json` and
the [README's Supported platforms](README.md#supported-platforms) give the status
of each host and RID.

The optional Vite DevTools dock supports Bun and is also exercised by an
installed npm/Node consumer. See the
[Vite plugin guide](packages/web/vite-plugin-rax/README.md).

Vue template type checking remains an explicit npm/Node compatibility check
because the pinned `vue-tsc` relies on Node behavior; the template's build is also
verified with only Bun and .NET on PATH.

## Linux embedded runtimes

The locked flake includes GTK3/WebKitGTK 4.1 and GTK4/WebKitGTK 6.0, TLS/GIO
modules, GStreamer codecs, session D-Bus tools, GTK/KDE portal backends, Xvfb
and Openbox, a window manager for checks that need one under Xvfb, such as the
GTK 4 smoke's `--placement --window-manager`.
Use `direnv exec . pkg-config --modversion gtk4 webkitgtk-6.0` to inspect the
selected native versions. The shell does not start portal daemons or select the
application's GTK backend; the desktop session owns portal service configuration.

Run isolated Xvfb checks with `GDK_BACKEND=x11` explicitly. An inherited
`WAYLAND_DISPLAY` can otherwise make GTK choose the user's Wayland session despite
Xvfb. Real Wayland and desktop chooser checks use the intended session separately.
