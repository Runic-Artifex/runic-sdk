# Dependency review

Run `bun run dependencies:audit > /tmp/runic-dependencies.json` in the SDK development
shell. The command reads maintained manifests, central NuGet versions, Bun lockfiles
and workflow/composite-action references, then queries npm, NuGet and GitHub release
metadata. It is read-only, bounds requests, and exits unsuccessfully if a registry
query fails. GitHub queries use the existing `gh` authentication. Review `latest`,
`rc`, `beta` and `next` separately; the command never selects or installs a candidate.
The weekly [dependency audit workflow](../../.github/workflows/dependency-audit.yml)
retains this output and fails when `bun audit` or NuGet reports a known
vulnerability; it never changes dependencies. NuGet's vulnerability data does not
cover every .NET runtime advisory for the SDK-implied packages: it reported nothing
for `Microsoft.DotNet.ILCompiler` 10.0.12 under CVE-2026-111497. Independent fixtures
also restore from their own lock files, which `bun run lock:nuget` does not rewrite.
The engineering test `tests/engineering/runtime-pack-locks.test.mjs` fails when a committed lock file pins
an SDK-implied runtime package (ILCompiler, ILLink, runtime and host packs) at a
version other than the SDK runtime in `package-downloads.json`, or in the range of a
known advisory that the test lists. After an SDK move, restore such a fixture again,
for example `dotnet restore -p:PublishAot=true --force-evaluate` in
`tests/fixtures/flathub/App`.

Workflows pin every remote action to a full commit SHA followed by its release tag
(`uses: owner/action@<sha> # vX.Y.Z`). The audit reads the tag from that comment,
and a CI contract test rejects unpinned references. Update the SHA and the comment
together, from the tag's commit. This replaces the earlier first-party major tags
in the decisions below.

NuGet lock files pin the restored package graph, but not `PackageDownload`
packages: the previous release's `Runic.*` packages that package validation
compares with, the WindowsDesktop targeting pack, and the runtime, apphost and
ILCompiler packs of RID-specific and NativeAOT publishes.
`package-downloads.json` pins their id, version and content hash (the SHA-512
that `packages.lock.json` also records). After restoring, the CI build job and
each native leg run `bun eng/dependencies/package-downloads.mjs check`, which
compares every `PackageDownload` in the checkout's `project.assets.json` files with
the `.nupkg.metadata` NuGet wrote for it, and fails for an unlisted package or a
different hash. When the SDK or the validation baseline moves, restore
`RunicSdk.Core.slnx` and the packs, then run
`bun eng/dependencies/package-downloads.mjs write`. For the packs, restore a
NativeAOT publish for each native RID, or a temporary project in the checkout
with `PackageDownload` items for them: the Nix SDK bundles the packs of its own
RID, so a restore there does not download them. It records the restored
packages and drops other versions of the same ids; review the diff. A version of
nuget.org cannot be replaced, so a changed hash means the restore came from
another source or the cache was altered.

`eng/toolchain.mjs` reads the actual maintained SDK, Node, Bun, npm and pnpm pins;
dependency audits and template lock generation use that reader, not a release receipt.

Audit output is not committed; rerun the command for current versions. Historical
imports, benchmark receipts and archived source trees are excluded from updates.
Native SDK headers, Nix inputs, runtime releases and the local container image also
need the checks below.

## December 2026 decisions

| Area | Decision and compatibility reason |
| --- | --- |
| TUnit and Playwright (D088.5, 2026-12-08) | Separate from the 0.25 dependency refresh, because both change how CI runs tests. TUnit 1.73.19 to 1.90.6 (published 2026-12-05) with Microsoft.Testing.Platform and `Microsoft.Testing.Extensions.TrxReport` 2.5.3, which TUnit 1.90 depends on (TrxReport 2.5.3 needs Platform 2.5.3). TUnit 1.79.0 lowers the default number of tests run at once to twice the processor count (thomhurst/TUnit#7354), so a parallel suite runs in other interleavings: `PathWatcherTests` on two cores takes 5.3 s instead of 3.5 s with the same time per case. Its `[NotInParallel]` scheduling (1.76.0: keyed cases by priority, synchronous keyed cases concurrently, the parallel cap applied to keyed cases) keeps an assembly-wide, ordered or unkeyed `[NotInParallel]` case alone; a probe of the repository's patterns found no overlap on either version. `playwright-core` 1.63.0 to 1.65.2 (2026-12-01): `.github/actions/install-browser` installs the browsers of the repository's `playwright-core`, so CI's Chromium moves from 153.0.8010 (revision 1243) to 159.0.8154 (1255) and WebKit from 26.6 to 27.2. Neither needs a code change. |
| .NET SDK 11 (D088.1) | The repository builds with SDK 11.0.100 (runtime 11.0.0, released 2026-11-10; no later 11.0 release yet), `rollForward: disable`. Every project still targets `net10.0`: SDK 11.0.100 resolves `net10.0`'s targeting, runtime, apphost, ILCompiler and ILLink packs at 10.0.15, so the lock files and the 10.0.15 entries of `package-downloads.json` are unchanged. The .NET 10 SDK 10.0.404 is installed beside it for the .NET 10 runtimes (`setup-sdk`, `native-musl.sh`), and stays the SDK applications are certified with (`eng/toolchain.mjs`'s `dotnetSdk`); see [.NET SDKs](../ci/README.md#net-sdks). nixpkgs packages only SDK 11.0.100-rc.1, so `nix/toolchain/dotnet-11.0.nix` was generated with `generate-dotnet-sdk 11.0.0` from the locked nixpkgs; its 33 archive hashes match `releases.json`, and `nix/toolchain` combines it with the 10.0.404 SDK. `package-downloads.json` adds the linux-x64 runtime, ASP.NET Core runtime, NativeAOT runtime and ILCompiler packs 11.0.0 of the `net11.0` NativeAOT fixture, and the 10.0.15 targeting packs, which the Nix shell's combined SDK downloads because its SDK 11 directory resolves to a store path without them. SDK 11's analyzers add CA2026 (`JsonElement.Parse` instead of `JsonDocument.Parse(…).RootElement`) and CA2027 (`Task.WhenAny` with a `Task.Delay` whose timer keeps running); both are fixed in the code, without suppressions. Since the libraries also target `net11.0` (#1460), their lock files have a `net11.0` target, which pins `Microsoft.NET.ILLink.Tasks` 11.0.0 (the SDK's runtime; `tests/engineering/runtime-pack-locks.test.mjs` expects each target's major), and `package-downloads.json` adds `Microsoft.WindowsDesktop.App.Ref` 11.0.0 for the `net11.0-windows` builds on Linux and macOS, and the 11.0.0 runtime, ASP.NET Core and Windows Desktop runtime, apphost, NativeAOT runtime and ILCompiler packs of every RID that has 10.0.15 ones: a RID-specific or NativeAOT restore in the repository passes its runtime identifier to the referenced libraries, whose `net11.0` framework then downloads them too, also for a `net10.0` application (a package consumer restores no library project). Their `net11.0` builds keep the Microsoft.Extensions 10.0.14 references: .NET 11 carries those abstractions in `Microsoft.NETCore.App`, whose newer assemblies a `net11.0` application uses. SDK 11's analyzers also report CA1830 for `StringBuilder.Append(Rune.ToString())` and SYSLIB0063 for `NamedPipeClientStream`'s `isConnected` constructor in the `net11.0` builds; each uses .NET 11's overload there (`#if NET11_0_OR_GREATER`). |

## November 2026 decisions

| Area | Decision and compatibility reason |
| --- | --- |
| ng-packagr | `@runic-artifex/angular` builds with ng-packagr 22.2.6 (published 2026-11-04), the release line of the repository's Angular 22, to ship the Angular Package Format (#945, D066.16). It peers on `@angular/compiler-cli ^22.0.0`, TypeScript `>=6.0 <6.1` and tslib, so tslib 2.8.1, already in the lockfile, is a development dependency too. Both are development dependencies only: the package's bundles import no tslib helpers (`importHelpers` stays off), and the published package keeps no runtime dependencies. |
| Analog Angular plugin | The `runic-app` template's Angular frontend built with Vite (`--angular-build vite`, #946, D066.21) uses `@analogjs/vite-plugin-angular` 2.9.7 (MIT, published 2026-11-11), whose peers admit Vite `^8` and `@angular/build` `^22`. It keeps the Angular CLI variant's versions: Angular 22.2.3, `@angular/build` 22.2.4 (which the plugin compiles through), TypeScript 6.0.3, Vitest 5.0.3, happy-dom 21.0.4, and the `vite` 8.3.4 override, because `@angular/build` still pins Vite 8.3.0. `@angular/cli` is not installed. The tests set up Angular's TestBed in their own setup file instead of `@analogjs/vitest-angular`, whose `@angular-devkit/architect` and `@angular-devkit/schematics` peers are not optional. The plugin uses the Angular compiler's internal API (`@angular/build/private`), so an Angular update moves it too. The new locks were generated with the one-day release-age cutoff; their newest packages are from 2026-11-13 (node-releases 2.0.64, `@rolldown/pluginutils` 1.1.1). |
| launch-editor and Vite DevTools (#954) | `@runic-artifex/vite-plugin-runic` depends on `launch-editor` 2.14.2 (published 2026-10-06, the release with the GHSA-587h-7wmj-h5pm fix that Vite 8.3.3 and later bundle; it brings `shell-quote` 1.12.0, 2026-10-02, and `picocolors` 1.1.1). The dock's open action calls it directly after the same source-map check as `/__runic/open`, so the dock needs no request to its own server; it is the package behind Vite's `/__open-in-editor`, so the editor is chosen the same way. The `runic-app` Vite starters add `@vitejs/devtools` 0.7.6 (2026-09-25), the version the plugin builds and tests with and within its `^0.7.6` peer range (0.8.x is outside it). Every starter lock was regenerated with `update-template-locks.mjs` and its one-day cutoff, so transitive packages also moved within their ranges (for example rolldown 1.2.19 of 2026-11-11, `devframe` and `@devframes/*` 1.3.3 of 2026-11-10); none was published on the day of the change. |
| Vue DevTools API (#1041) | The development build of `@runic-artifex/vue` adds a Vue DevTools plugin through `@vue/devtools-api` 8.2.1 (MIT, published 2026-07-25), the current major; 9.0 is a release candidate. It is an optional peer dependency (`>=8.0.0 <9`), loaded with a dynamic `import()` only when Vue DevTools is on the page, and the package's development dependency for its tests. It brings `@vue/devtools-kit` and `@vue/devtools-shared` 8.2.1 (2026-07-25), `birpc` 2.9.0 (2025-12-03), `hookable` 5.5.3 (2023-03-30) and `perfect-debounce` 2.1.0 (2026-01-21), all MIT; none was published on the day of the change. The production build neither contains nor imports it. |
| Angular 22.2.7 (D072.3) | Move `@angular/build` and `@angular/cli` from 22.2.4 to 22.2.7 (published 2026-11-12; 22.2.5 and later depend on Vite 8.3.5, which has the GHSA-587h-7wmj-h5pm fix) in the Angular CLI starter, the Notes Angular examples, the hosted-components Angular widget and the Angular packed-consumer check, and remove their `vite` 8.3.4 `overrides`: they only re-pinned a fixed Vite (the 0.21.0 recheck, #1077). The framework packages stay on 22.2.3 (`@angular/build` peers on `^22.0.0`). The Angular frontend's `pnpm-workspace.yaml` now reaches only `--angular-build vite` projects (`template.json`, `template-locks.mjs`), which keep their override and `@angular/build` 22.2.4 unchanged (see the Analog Angular plugin row). The Angular CLI starter resolves Vite 8.3.5 for `@angular/build` and, with npm, 8.3.8 (2026-11-11) for Vitest's peer; the Notes examples resolve 8.3.5; the widget keeps its direct `vite` 8.3.4 and installs `@angular/build`'s 8.3.5 beside it. The starter locks were regenerated with `update-template-locks.mjs` and its one-day cutoff (rolldown 1.2.16 and oxc-parser 0.156.0 move with `@angular/build`), the example locks updated in place with the same cutoff; the newest new package is `@tybys/wasm-util` 0.10.5 (2026-11-16). `bun audit` and `npm audit` report no advisories. |
| .NET SDK (2026-11-20) | Move SDK 10.0.403 to 10.0.404 (runtime 10.0.15, the November 10 security release with 16 CVEs). The runtime, ASP.NET Core, apphost, ILCompiler and WindowsDesktop packs in `package-downloads.json` (29 entries; the Linux ones from the repository restore, the Windows and macOS ones from a `PackageDownload` restore of nuget.org), the lock files' `Microsoft.NET.ILLink.Tasks` and the Flathub fixture's NativeAOT lock move to 10.0.15, and so does the Nix examples' WindowsDesktop targeting pack (signature-verified). The Microsoft.Extensions packages stay on 10.0.14. nixpkgs still packages SDK 10.0.401, so `nix/toolchain/dotnet-10.0.nix` was regenerated with `generate-dotnet-sdk 10.0.15`; its 32 archive hashes match `releases.json`. The CLI compatibility set follows the pins, so `dotnet runic doctor` and `RUNICBRIDGE033` now require SDK 10.0.404. |
| Node (2026-11-20) | Move Node 24.22.1 to 24.22.3 (the November 10 security release) in `.node-version` and `nix/toolchain/nodejs-24.nix`, whose hashes match the release's `SHASUMS256.txt` (its signature verified with the releaser's key from nodejs/release-keys). The compatibility set's Node baseline moves with it. The workspace `engines.node` range `>=24.18.0 <25` and the Node 26 CI lane (26.12.1) stay. |

## October 2026 security update (D050)

| Area | Decision and compatibility reason |
| --- | --- |
| .NET SDK | Move SDK 10.0.401 to 10.0.403 (runtime 10.0.14, released 2026-10-25): CVE-2026-111497 (Brotli decoder), CVE-2026-114148, and CVE-2026-70197 and CVE-2026-102870 re-released after the 10.0.13 security release of 2026-10-13. Move the runtime, ASP.NET Core, apphost, ILCompiler and WindowsDesktop packs in `package-downloads.json`, the Extensions packages and System.DirectoryServices.Protocols to 10.0.14. nixpkgs still packages 10.0.401, so `nix/toolchain` builds the official 10.0.403 binaries with nixpkgs' own binary SDK builder (`dotnetCorePackages.buildDotnetSdk` with a file generated by its `generate-dotnet-sdk`); the development shell and the Nix checks that build the SDK tree use it. Evaluation warns when nixpkgs provides the pin; then remove the override. |
| Node | Move Node 24.21.0 to 24.22.1 and the Node 26 CI lane 26.12.0 to 26.12.1 (security releases for CVE-2026-111497). The workspace `engines.node` range `>=24.18.0 <25` stays. nixpkgs still packages 24.21.0, so `nix/toolchain` uses the nodejs.org archives, checked against `SHASUMS256.txt`, with the same removal warning. |
| Bun | Move Bun 1.4.2 to 1.4.4 (CVE-2026-111497) in Nix, manifests, templates and CI; the flake hashes are of the release archives that match the release's `SHASUMS256.txt`. |

## October 2026 decisions

| Area | Decision and compatibility reason |
| --- | --- |
| .NET SDK | Move SDK 10.0.400 to 10.0.401 (runtime 10.0.12, the September security release). nixpkgs packages exactly 10.0.401, and CI's setup-dotnet installs it from `global.json`. The flake now fails evaluation when the nixpkgs SDK differs from `global.json`, which disables roll-forward. |
| Node | Move to Node 24.21.0, the latest Node 24 LTS release. nixpkgs `nodejs_24` now packages the same version, which resolves September's 24.19/24.20 mismatch. The flake asserts it matches `.node-version`. Stay on Node 24: Node 26 (26.10.0) is still Current, not LTS. Vite 8.3 and SvelteKit 3 allow both; Angular 22.2 allows `>=26`. The packages that run in Node, `@runic-artifex/sveltekit` and `@runic-artifex/vite-plugin-runic`, declare `engines.node` `^24.18.0 \|\| ^26.0.0` from 0.11 (D031.3), and the CI job `npm packages / Node 26` runs their tests on Node 26; the browser-only packages declare none. The `runic-app` starters declare the same range from 0.11, and one template verification lane builds them on Node 26; the workspace stays on `>=24.18.0 <25` until the toolchain moves. Recheck after Node 26 enters LTS. |
| Bun/npm/pnpm | Bun 1.4.2 is still the latest stable release, so it stays. Move npm 12.0.2 to 12.2.0 and pnpm 12.3.4 to 12.9.1 in the flake (verified archive hashes), CI setup and starter defaults. pnpm 12 records its own launcher in the first document of each starter's `pnpm-lock.yaml`. Regenerate that document with the pinned pnpm, because `--frozen-lockfile` rejects a different version. |
| CS-WebUI | Move `CsWebUi` 2.5.0-beta.4.5 to 2.5.0-beta.4.6. `CsWebUi.Native` is pinned to the same version so central transitive pinning applies, as in runic-translations-sdk. 4.5 did not write the terminating zero of encoded UTF-8 strings, so a large (over ~2 KB) native C-string reply, whose buffer is not zeroed, could carry stray heap bytes after its JSON. The Reactive Notes browser smoke now reads 300 large (over ~2 KB) replies: 173 were corrupt with 4.5 and none with 4.6. The public API is unchanged. 4.6 also refreshes the official WebUI 2.5.0-beta.4 native assets from upstream `52f9e75` to `f1b28ee`, with the same header and 112 exports. Upstream changed only the C++ `webui.hpp` wrapper, the Zig build and Windows WebView2 non-client region (drag) support. The Runic Desktop `webui-compat/52f9e75` wire profile is a separate retained protocol and does not change. 4.6 does not fix the event-slot race (#53), so the Bridge admission gate stays. | Then move both to 2.5.0-beta.4.7 (#265). It refreshes WebUI to upstream `efac0e24d` with the same header and 112 exports, which fixes the shutdown crash in `webui_return_string` (#239, webui-dev/webui#720, cs-webui #20) and the shared event slot (webui-dev/webui#721). `Show` now throws `WebUiShowException`, naming the browser, its path and the reason; the CS-WebUI host reports it as a Window diagnostic and event 2100, and `Run` returns 1 when the application does not handle it. Event argument getters read the received byte length and throw `InvalidDataException` for an oversized one, which the host's Bridge arguments report as an invalid request; `WebUiResult.FromString` rejects a null character, which Bridge replies, as JSON, never contain. The host calls neither `SetBrowserFolder` nor `ExecuteJavaScript`. With 4.7 as the floor, the Bridge admission gate was removed later (W130-042); an application that loads its own WebUI through `CSWEBUI_NATIVE_LIBRARY` needs upstream `efac0e24d` or later. Then move both to 2.5.0-beta.4.8 (first-party, so no release-age wait, D038). It refreshes WebUI to upstream `2b35db13f` with the same header and 112 exports and an unchanged CS-WebUI API: one stalled client no longer blocks WebSocket writes to every other window (webui-dev/webui#723, `9264f7ae9`), and a navigation event carries its URL as argument 1 (webui-dev/webui#724, `597243906`). Runic had no code workaround for either; the known-issue notes now say that only the slow client's own window waits. Then move both to 2.5.0-beta.4.9 (first-party, D038; D057). Its page server holds both loopback addresses of `localhost` on its port, so no other local process can serve or receive a window's page (cs-webui #27, #30); `SetPort` on a running server now throws and `Url` before showing holds the port first, neither of which the Runic host does. It also builds on .NET 10.0.14 (CVE-2026-111497) and refreshes WebUI to upstream `24c7d196e` with the same header and 112 exports. Then move both to 2.5.0-beta.4.10 (first-party, D038; D077.11). WebUI stays at `24c7d196e`; three additive window hooks arrive: `SetCloseHandler` lets a WebView2 or WebKitGTK window refuse the user's close (the CS-WebUI host's close guard, #1148, and its close drain, #1190), `TryGetPlacement`/`TrySetPlacement` read and set an embedded window's restored bounds and maximized state (#1149), and `WebUiTexts` translates CS-WebUI's own 404 and 500 pages and WebUI's bridge banners (cs-webui#32). Then move both to 2.5.0-beta.4.11 (first-party, D038). It refreshes WebUI to upstream `8a55352c2` with the same header and 112 exports and an unchanged CS-WebUI API: the page server's redirect from `/` or a folder to its index file keeps the query string (cs-webui#33, webui-dev/webui#729), so the Notes browser smoke opens its Angular variants at `/?mode=…` again instead of `/index.html?mode=…` (#989). The smoke helper still fails a launch whose redirect dropped a requested query parameter. |
| Actions | Move `microsoft/setup-msbuild` v2.0.0 to v3.0.0 (commit SHA). v3 only moves the action to the Node 24 runtime, and the job uses no inputs. setup-bun v2.2.0 and NuGet/login v1.2.0 are already current. First-party actions keep major tags: checkout v7, cache v6, upload-artifact v7, download-artifact v8, setup-dotnet v6 and setup-node v7 are the current majors. |
| Runners | Keep `ubuntu-24.04`. `ubuntu-26.04` is available, but `ubuntu-latest` still maps to 24.04. Moving would also change local act's 24.04 runner image, its apt package set and the native WebKit/GTK baseline. Move all three together in a separate change. `windows-latest` is Windows Server 2025 with VS 2026; `macos-26` is current. |
| Nix/local CI | Refresh nixpkgs from 2026-09-07 to 2026-09-30. The `catthehacker/ubuntu:act-24.04` index digest is unchanged, so the local runner image stays as is. Rename the deprecated `xorg.xorgserver`/`xorg.xf86videodummy` attributes in the KDE Xorg container. |
| Patches | Keep both. act 0.2.89 is still the latest release and nektos/act#6115 is still open. nixpkgs still packages AT-SPI 2.60.6. Upstream 2.60.7, 2.62.0.1 and `main` still send the `Embedded` message without releasing it. |
| NuGet | Move Extensions and System.DirectoryServices.Protocols to 10.0.12, Test SDK to 18.10.1, coverlet to 10.1.0, CsWin32 to 0.3.346 and WebView2 to 1.0.4258.31 (target product version 154.0.4258.31; its `WebView2.h` is unchanged, so the hand-written vtables and IIDs still match). Remove the unreferenced Build Locator, Roslyn Workspaces/Features, MetadataLoadContext and SourceLink pins; nothing has used them since the inspector was removed. Move ReactiveUI/ReactiveUI.Reactive to 26.0.1 and Binding to 9.1.0. The public API is unchanged; the majors drop .NET 11 runtime-async, and Primitives 9 binds a lone `SubscribeSafe` lambda to `onNext`. Runic has no such calls. The VS extension takes VSSDK.BuildTools 18.9.820, a build-only change: the in-process API stays at 17.14 and the host range stays `[17.14,19.0)`. Only the Windows CI job checks the packaged VSIX. Keep MSBuild Framework/StringTools at 18.9.6. SDK 10.0.400 ships MSBuild 18.9.6, and 10.0.401 ships 18.9.11, which is not on NuGet; 18.9.6 is the newest published reference that both hosts satisfy. 18.10.1 is the VS 18.10 / 10.0.5xx MSBuild, and no released SDK carries it yet. The translations build task runs in the host MSBuild, so move with the first 10.0.5xx SDK. Keep xUnit 2.9.3 and the runner 4.0.0, which are current. |

## September 2026 decisions

| Area | Decision and compatibility reason |
| --- | --- |
| .NET | Move SDK 10.0.302 to 10.0.400 and Extensions packages to 10.0.11; remain on the stable .NET 10 train. |
| Roslyn/MSBuild | Move Roslyn to 5.9.0 and MSBuild Framework to 18.9.6 together with the SDK. Exclude StringTools runtime assets from the inspector because MSBuildLocator must load the installed SDK's copy. |
| NuGet tooling | Update SourceLink, Test SDK, test adapter, ReactiveUI and its generator to current stable versions. Keep xUnit 2.9.3, coverlet 10.0.1, MVVM Toolkit 8.4.2, Build Locator 1.11.2 and CsWebUi beta.4.4, which are current in their package identities. |
| WebView2 | Update native SDK to 1.0.4191.47 and copy its target product version from `WebView2EnvironmentOptions.h`; validate COM vtable layout and NativeAOT on Windows. |
| Bun | Pin 1.4.2 in Nix, manifests, templates and CI; use upstream release archives with verified hashes for both Linux architectures. |
| Node/package managers | Test real Node 24.20.0 LTS, npm 12.0.2 and pnpm 12.3.4 in compatibility jobs. Nix currently packages Node 24.19.0; both satisfy the supported Node 24 range. The development shell also pins npm 12.0.2 and the native pnpm 12.3.4 launcher. |
| Actions | Upgrade cache to v6 and setup-node to v7. Checkout v7, setup-dotnet v6, upload-artifact v7, download-artifact v8 and setup-bun v2 already track current release majors. |
| Local CI | Refresh nixpkgs to its 2026-09-07 revision and the Ubuntu 24.04 runner image to the current registry digest. Keep act 0.2.89 plus the documented artifact protocol patch: upstream has no newer stable release containing that fix. |
| TypeScript | Keep native compiler packages on 7.0.2. Upgrade Angular/Svelte/lint consumers only to 6.0.3: Angular requires `<6.1` and Svelte's checker/typescript-eslint do not yet support 7. |
| Effect | Adopt the explicitly requested 4.0.0-rc.112 as a coordinated API migration, covering the runtime, schema compiler, generated facades, consumers and templates. Do not mix Effect 3/4 services or widen peers to claim untested compatibility. |
| Web/framework packages | Align current stable versions across maintained packages and template manifests, regenerate each supported package manager's locks, and test real packed consumers. Use DevTools/kit 0.5.2 with devframe 0.9.16. Vite 8.2.2 only accepts DevTools `^0.4 || ^0.5`; 0.7.3 fails clean npm peer resolution. The Bun browser check verifies the real dock renders and receives live diagnostics through the upstream SSE transport. |

The Vue checker limitation under Bun is still present; see the October notes below.
Keep the documented Node compatibility typecheck; Bun-only Vue production builds
remain required.

The September DevTools deferral (Vite 8.2 accepted only DevTools `^0.4 || ^0.5`)
is resolved by the October move to stable Vite 8.3 and DevTools 0.7.6.

Regenerate starter lockfiles after building web packages with
`bun eng/dependencies/update-template-locks.mjs`. It packs local candidates into a
temporary loopback registry, runs the authority-pinned Bun/npm/pnpm resolvers, then
removes temporary URLs and deletes its temporary workspace. No packages are published.
Third-party packages resolve with a one-day release-age cutoff (D038): Bun's
`--minimum-release-age`, npm's `--before` and pnpm's `minimumReleaseAge`; the Runic
candidates are exempt. The package checks that install without a lockfile
(`npm install --package-lock=false`) use the same cutoff, from `release-age.mjs`.
The template acceptance step rebinds hashes and npm 12 registry URLs to its own exact
candidates. pnpm 12 needs its installation script to materialize its native launcher.

The web wave passed the complete build, documentation checks, editor checks, Svelte
and SvelteKit tests, and installed npm consumers. The DevTools tests also check real
Node startup and Chromium rendering with Bun. In September `@types/cookie` stayed on
0.6.0 because SvelteKit 2 used cookie 0.6; SvelteKit 3 removed that reason (see
below).

## October 2026 decisions

| Area | Decision and compatibility reason |
| --- | --- |
| Web patch/minor | Align Angular 22.2.1, React/React DOM and their types 19.3.0, Svelte 5.57.1 with vite-plugin-svelte 7.3.1, Vue 3.5.43 with plugin-vue 6.0.9 and vue-tsc 3.3.12, Vitest 5.0.3, happy-dom 21.0.4, ESLint 10.12.0, typescript-eslint 8.71.0, Prettier 3.9.9, globals 17.13.0, bits-ui 2.19.5, shadcn-svelte 1.7.0, @lucide/svelte 1.52.0, tailwind-merge 3.7.0 and tslib 2.8.1 across workspace packages, docs, the editor, examples, starters and the packed-consumer checks. |
| Effect | Move the remaining `4.0.0-rc.112` pins (workspace root, the SvelteKit package's development dependency and the packed-consumer check) to the final 4.0.0. The Views runtime replaced the Effect-based Application Bridge, so the starters and runtime no longer pin Effect. The optional `@runic-artifex/views-effect` adapter peers on `effect` `^4.0.1`, the release it is tested with, so the workspace root and the packed-consumer check moved to 4.0.1. |
| Vite and DevTools | Adopt Vite 8.3.2 with `@vitejs/devtools` and `devtools-kit` 0.7.6 (devframe 1.2.0). Vite 8.3 accepts only DevTools `^0.7.1`; the React 6.1.1, Vue 6.0.9 and Svelte 7.3.1 Vite plugins accept `^8.0.0`. A clean `npm install --strict-peer-deps` of that stack, SvelteKit 3 and the packed Runic Vite, Svelte and SvelteKit packages resolves. The kit API used by the dock is unchanged and the Bun Chromium dock test passes. `vite-plugin-runic` raises its optional DevTools peer to `^0.7.6`. |
| SvelteKit | Adopt `@sveltejs/kit` 3.0.0, `@sveltejs/package` 3.0.0 and `adapter-static` 4.0.0. The docs, editor and fixtures were migrated with `sv migrate sveltekit-3`, keeping only its `#lib` specifier rewrites. Configuration moves into `sveltekit()` in `vite.config.ts`, and tsconfigs extend `$app/tsconfig`. No ecosystem package blocks the move: vite-plugin-svelte 7.3.1, svelte-check 4.7.6, eslint-plugin-svelte 3.23.0 and prettier-plugin-svelte 4.1.1 accept it, bits-ui does not depend on Kit, and shadcn-svelte 1.7.0 resolves `#lib` subpath aliases. `@runic-artifex/sveltekit` now peers on Kit `>=3 <4`, adapter-static `>=4 <5`, Svelte `>=5.57.1` and Vite `>=8.0.12`, matching Kit 3's requirements. Kit 2 is no longer tested. The Svelte starter uses vite-plugin-svelte without Kit. |
| TypeScript | Keep 6.0.3 everywhere; no maintained manifest still pins a 7.x compiler. TypeScript 7.0.2 is deferred because Angular 22.2.1 (`compiler-cli`, `build`) peers `>=6.0 <6.1`, typescript-eslint 8.71.0 peers `<6.1.0`, svelte-check 4.7.6 peers `^5 \|\| ^6`, and SvelteKit 3 and `@sveltejs/package` 3 peer `^6.0.0`. |
| `@types/node` | 24.19.1, the latest 24.x. The toolchain stays on Node 24 LTS; Node 26 is not LTS yet. |
| `@types/cookie` | Removed. SvelteKit 3 uses cookie 2, which ships its own types, and the locale handle now derives its options from `Cookies.set`. |
| VS Code extension | Move `vscode-languageclient` to 10.1.2, which requires VS Code `^1.91` and a `LogOutputChannel` and no longer ships `terminateProcess.sh`, and `@vscode/vsce` to 4.0.0. Keep `@types/vscode` 1.100.0 to match `engines.vscode` `^1.100.0`; types newer than the engine floor would require raising it without an API need. |
| Vue checker under Bun | Rechecked with Vue 3.5.43 and vue-tsc 3.3.12. Under Bun 1.4.2 the checker still omits `.vue` files: `--listFilesOnly` lists none and a deliberate template prop error passes, while Node reports it. Keep the Node compatibility typecheck; the template matrix runs the Vue starter's typecheck with Node in its Bun lane. |
| Security advisories | `bun audit` reported 7 advisories in two transitive packages. devalue 5.9.2 (via svelte) had GHSA-j22f-vq7h-c4qm, -hx4r-w6wj-j8fg, -mcm9-63f2-9j32, -wf3x-273g-mvxv, -x5rw-q4pp-hg5g and -4q55-j62x-fr9h. source-map-js 1.2.1 (via vue and postcss) had GHSA-68fv-2mgg-jv7q. Both moved within their declared ranges: svelte now shares the root devalue 5.9.4 that `@sveltejs/kit` already used, and source-map-js moved to 1.2.2 in the root lock and the Notes example `Frontend` and `Svelte` locks. No manifest changed. The starter locks already resolved devalue 5.9.4 and source-map-js 1.2.2. |
| Vite 8.3.4 | GHSA-587h-7wmj-h5pm (high) affects Vite 8.3.0 to 8.3.2 through its bundled launch-editor (fixed in launch-editor 2.14.2, Vite 8.3.3). Move the exact Vite pins of the web packages, starters, examples, the operations consumer fixture and the packed-consumer checks from 8.3.2 to 8.3.4; 8.3.5 was published on the day of the change and is not adopted yet. Peer ranges are unchanged (`>=8.0.12 <9` already admits the fix). Move Angular 22.2.1 to 22.2.3 in the starter, the Notes Angular examples, the Angular package's development dependencies and the packed-consumer checks; `@angular/cli` 22.2.3 depends on `@modelcontextprotocol/server` 2.3.1, which fixes GHSA-jm63-cq47-j5jp, GHSA-46jr-4wx8-v453 (high) and GHSA-rvq5-wwqv-78pq that 2.0.0 had. The `@runic-artifex/angular` peer range (`>=22.0.0 <23`) is unchanged. `@angular/build` 22.2.1 to 22.2.3 still pins Vite 8.3.0 exactly (22.3.0-next.2 moves to 8.3.4), so the Angular starter and the Notes Angular examples override `vite` to 8.3.4: `overrides` in `package.json` for npm and Bun, and the starter's `pnpm-workspace.yaml` for pnpm 12, which no longer reads the `package.json` `pnpm` field. `update-template-locks.mjs` copies that file into the pnpm resolver directory. Vite 8.3.4 needs rolldown `~1.2.12`, so Angular installs keep `@angular/build`'s rolldown 1.2.8 beside it. Remove the overrides once a stable `@angular/build` depends on Vite 8.3.3 or later. The locks were regenerated with a one-day release-age cutoff. The 0.9.0 starter ships Vite 8.3.2 (Angular: 8.3.0), so new projects get the fix only from the next starter release. |
| Vite peer floor | `@runic-artifex/vite-plugin-runic` and `@runic-artifex/sveltekit`, the packages that peer on Vite, raise their range from `>=8.0.12 <9` to `>=8.3.3 <9` in 0.10.0, so a project installing them cannot keep a Vite affected by GHSA-587h-7wmj-h5pm. `tests/web/lowest-peers` now runs both packages' tests at Vite 8.3.3 (the Vite plugin runs its plugin tests; its browser and packed-consumer tests do not depend on the Vite version), and the Angular adapter's tests at Angular 22.0.0. The starter locks record the published packages' peer and change when the starters move to 0.10.0. |
| Angular 22.2.4 | Move `@angular/build` and `@angular/cli` from 22.2.3 to 22.2.4 (bug fixes only, published 2026-10-22) in the starter, the Notes Angular examples and the Angular packed-consumer check. The framework packages (`@angular/core`, `common`, `compiler`, `compiler-cli`, `platform-browser`, `forms`, `cdk`) have no 22.2.4 and stay on 22.2.3. `@angular/build` 22.2.4 still pins Vite 8.3.0 exactly (rechecked 2026-10-25; only 22.3.0-next moves), so the `vite` 8.3.4 overrides stay (D029.24, I-075). The starter locks were updated in place with a one-day release-age cutoff, so only the Angular CLI packages and `@angular-devkit/*` move; the examples' npm re-resolution also takes fast-uri 3.1.9 (security release, 2026-10-19) under ajv. |
| Starter frontend tests | Each starter adds a `test` script on Vitest 5.0.3 (published 2026-09-30) with happy-dom 21.0.4 (2026-10-20), the versions the framework packages' own tests pin; the Angular starter runs them through `@angular/build:unit-test`, whose peer range admits `vitest ^4.0.8 \|\| ^5.0.0`. The starter locks were regenerated with the one-day cutoff that `update-template-locks.mjs` now applies, so transitive packages also moved within their ranges (for example rolldown 1.2.15, postcss 8.5.32, the `@inquirer/*` and `@babel/*` patches under the Angular CLI); none was published on the day of the change. |

## Effect 4 migration

The bridge, Desktop transport, compiler, framework consumers and starters pinned
`4.0.0-rc.112` together; the remaining pins now use 4.0.0 (see October decisions). Regenerate C#-authority facades with `contract:generate`;
they now expose `Schema.Codec` and Effect 4 checks. Effect-authority applications
use `Schema.Union([schemas])`, `Schema.Literals([values])`, `.annotate(...)`, and
`.check(Schema.isBetween({ minimum, maximum }))` in place of the Effect 3 forms.
Strict TypeScript projects using the runtime declarations need `ESNext.Disposable`
in their `compilerOptions.lib` alongside their existing platform libraries.

The runtime uses context-bound runners and `Layer.effect` with scoped finalizers.
The controller still returns an exit from `interrupt`; it waits for both
interruption and completion. Frame consumption starts immediately, and event/error
subscriptions are acquired before the merged readers start, preserving synchronous
host replies under Effect 4's scheduling. The compiler reads v4 AST checks and
keeps the existing named integer wire definition. Boilerplate descriptions supplied
implicitly by Effect 3 disappear from generated documentation; explicit descriptions
and wire identities remain supported.

## Separately maintained repositories

This SDK wave inventories the adjacent repositories without changing their release
boundaries. `cs-webui` has its own central NuGet pins, .NET SDK and Nix lock, plus an
upstream React example using react-scripts. `local-planning` maintains its SvelteKit
portal, Mermaid, Zod and YAML tooling separately. `runic-brand` owns font/image
tooling; `runic-site` owns the marketing SvelteKit app; `runic-flow` and `runic-markup`
own separate .NET/Nix toolchains, with a VS Code client in `runic-markup`. Their
updates require their own repository checks and commits. Historical SDK imports and
frozen legacy-example dependencies remain excluded; the current SDK acceptance
consumers are updated with the runtime they exercise.

Upgrade waves are reviewed by the maintainer through their commits. Validate each
wave with affected suites, then use the real SDK CI workflow for package consumers,
both-host development, NativeAOT, footprint and supported operating systems. Revert
a wave's commits as a unit, including lockfiles and generated files, if rollback is
needed. Package publication remains a separate release operation.

Sources: [Effect migration](https://github.com/Effect-TS/effect/blob/main/MIGRATION.md),
[Bun 1.4.2](https://bun.sh/blog/bun-v1.4.2),
[.NET release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json),
[cache v6.1.0](https://github.com/actions/cache/releases/tag/v6.1.0),
[setup-node v7](https://github.com/actions/setup-node/releases/tag/v7.0.0),
[act releases](https://github.com/nektos/act/releases),
[Node releases](https://nodejs.org/dist/index.json),
[setup-msbuild v3](https://github.com/microsoft/setup-msbuild/releases/tag/v3),
[runner images](https://github.com/actions/runner-images#available-images).
