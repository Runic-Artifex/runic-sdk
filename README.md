# Runic Artifex SDK

Build native desktop applications with C# logic and React, Vue, Svelte or Angular.
Adopt Application Views, Desktop and Assets independently. Command Line and
Translations are independently released SDKs.

## Start building an application

Create an app with the guided creator, then run it:

```sh
dnx RunicArtifex.Create@<VERSION>
cd MyApp
dotnet tool restore
dotnet rax dev
```

The creator asks for the frontend (React, Vue, Svelte, SvelteKit or Angular), package
manager (npm, pnpm or Bun), Window host (the default Runic Artifex Desktop opens a
native window, CS-WebUI opens a browser window) and ViewModel library
(ReactiveUI by default, or CommunityToolkit.Mvvm), then prints a command
that recreates the project without questions. The
[project creator](https://docs.runic-artifex.eu/create/) builds the same command
in the browser, and `dotnet new rax-app --help` lists the template options.
The [getting-started guide](https://docs.runic-artifex.eu/getting-started/)
lists the prerequisites and the current version. For an existing project, copy
the install command for the capability you need from the
[package catalog](https://docs.runic-artifex.eu/packages/).

Explore the [first Window](examples/first-window/README.md),
[Reactive Notes](examples/notes-reactive-views/README.md), and
[CommunityToolkit Notes](examples/notes-view-first/README.md) for the current
Window and View model. The instructions below are for contributing to the SDK itself.

## Supported platforms

Support per Window host and runtime identifier (RID). Runtime identifiers that
are not listed are unsupported. `dotnet rax doctor --rid <rid>` reports the
same status for your project. The table is generated from `eng/support.json`;
edit that file and run `bun tools/RunicArtifex.Tool/metadata/generate.mjs --write`.

<!-- support-matrix:begin (generated from eng/support.json) -->
| RID | Runic Artifex Desktop | CS-WebUI |
| --- | --- | --- |
| `linux-x64` | CI-verified | CI-verified |
| `win-x64` | CI-verified | CI-verified |
| `osx-arm64` | CI-verified | CI-verified |
| `linux-arm64` | CI-verified | CI-verified |
| `linux-musl-x64` | CI-verified, with limits | Unsupported |
| `linux-musl-arm64` | CI-verified, with limits | Unsupported |
| `win-arm64` | CI-verified, with limits | Unsupported |
| `osx-x64` | Unsupported | Unsupported |

- CI-verified: Runic Artifex CI builds and runs the host's native window layer on this RID for changes that affect it.
- Packaged, not CI-verified: The packages ship native assets for it, but Runic Artifex CI does not run it. Test the published application on a real target machine.
- Unsupported: Runic Artifex does not support the host on this RID: it ships no native assets for it, or the platform is not a Runic Artifex target.

| OS | Host | Requirement | Notes |
| --- | --- | --- | --- |
| Windows | Runic Artifex Desktop, CS-WebUI | Windows 11, or a Windows 10 release that .NET 10 supports | The .NET 10 supported-OS policy. |
| Windows | Runic Artifex Desktop, CS-WebUI | Microsoft Edge WebView2 Runtime | Evergreen runtime; Windows 11 includes it. CS-WebUI uses it only when no Chromium-family browser is installed. |
| macOS | Runic Artifex Desktop | macOS 15 or newer | The documented minimum stays macOS 15, the oldest macOS in the .NET 10 supported-OS policy; CI tests only the latest macOS on Apple silicon. WKWebView is part of macOS. |
| macOS | CS-WebUI | macOS 15 or newer | The bundled native library loads on macOS 15 (cs-webui package smoke on macos-15). |
| Linux | CS-WebUI | glibc 2.34 or newer | The CsWebUi.Native Linux library; musl distributions are unsupported. |
| Linux | Runic Artifex Desktop, CS-WebUI | GTK 3 and WebKitGTK 4.1 | Runic Artifex Desktop's default Linux host, and CS-WebUI's fallback when no Chromium-family browser is installed. |
| Linux | Runic Artifex Desktop | Alpine Linux (musl), an Alpine release that .NET 10 supports | For the linux-musl RIDs, with Alpine's gtk+3.0 and webkit2gtk-4.1 packages. CI runs Alpine 3.22 with WebKit's sandbox enabled; RunicArtifex.Desktop.Gtk4 is not CI-verified on musl. |
| Linux | Runic Artifex Desktop | GTK 4.12 or newer | With RunicArtifex.Desktop.Gtk4. |
| Linux | Runic Artifex Desktop | WebKitGTK 6.0 or newer | With RunicArtifex.Desktop.Gtk4. |

Notes on targets that CI does not verify:

- Runic Artifex Desktop, `osx-x64`: Intel Macs are not a Runic Artifex target; Runic Artifex supports macOS on Apple silicon only.
- CS-WebUI, `linux-musl-x64`: CS-WebUI ships no native library for linux-musl-x64; its Linux library needs glibc 2.34 or newer.
- CS-WebUI, `linux-musl-arm64`: CS-WebUI ships no native library for linux-musl-arm64; its Linux library needs glibc 2.34 or newer.
- CS-WebUI, `win-arm64`: CS-WebUI ships no native library for win-arm64.
- CS-WebUI, `osx-x64`: Intel Macs are not a Runic Artifex target; Runic Artifex supports macOS on Apple silicon only, although CsWebUi.Native ships an osx-x64 library.

Limits of CI-verified targets (CI-verified, with limits):

- Runic Artifex Desktop, `linux-musl-x64`: `RunicArtifex.Desktop.Gtk4` (GTK 4 and WebKitGTK 6.0) is not CI-verified on musl: CI runs Alpine with GTK 3 and WebKitGTK 4.1, the default Linux host. Accepted for 1.0.
- Runic Artifex Desktop, `linux-musl-arm64`: `RunicArtifex.Desktop.Gtk4` (GTK 4 and WebKitGTK 6.0) is not CI-verified on musl: CI runs Alpine with GTK 3 and WebKitGTK 4.1, the default Linux host. Accepted for 1.0.
- Runic Artifex Desktop, `win-arm64`: Drag-and-drop with WebView2 ([#391](https://github.com/Runic-Artifex/sdk/issues/391)) and the side panel's frame capture and Tab between its views are not CI-verified: the hosted Arm runner delivers no input to WebView2 and captures no frames. Everything else runs in CI. Accepted for 1.0.
<!-- support-matrix:end -->

## Start developing

Install the .NET SDK in `global.json` with the .NET 10 runtime beside it (or the .NET 10 SDK, which
brings it), Node in `.node-version`, and the Bun version in `package.json`
(`bun eng/toolchain.mjs` prints every toolchain pin).
On Linux with Nix, `nix develop` provides the SDK, Node, Bun, C++ compiler, and
webview dependencies from the shared flake. Run these commands from this directory:

See [NixOS development and native shutdown](https://docs.runic-artifex.eu/guides/desktop/nixos-development/)
for the environment requirements and regression checks.

```sh
nix develop             # Linux: use the complete pinned environment
bun run bootstrap       # One frozen npm workspace install and .NET restore
bun run build           # SDK libraries and web packages
bun run test application # Focused checks in the current checkout
```

Open `RunicArtifexSdk.Core.slnx` for the SDK and test work. Builds use Debug by default;
set `CONFIGURATION=Release` for release builds.

## Layout

| Directory | Ownership |
| --- | --- |
| `packages/dotnet`, `packages/web` | Published libraries, generators and framework integrations |
| `tools` | Application tooling, bridge inspector and asset packer |
| `examples` | First Window and Notes application examples |
| `tests` | Managed/native suites, package/template consumers and required fixtures |
| `specs` | Shared protocols, schemas and conformance corpora |
| `docs` | Link to the shared portal in the site repository |
| `eng` | Shared build policy, focused checks, package inventory and release tooling |

Source dependencies use explicit `ProjectReference` and `workspace:*` links.
They never fall back to a published Runic Artifex package when a sibling project is missing.
The root Bun lockfile and NuGet configuration own active workspace restores.
Root `Directory.Packages.props` centralizes shared .NET dependencies; a documented
translation compiler pin remains local. Product-specific analyzer/build policies
are explicitly imported from `eng/build`. Template lockfiles and isolated fixtures are independent
consumer evidence, not additional development workspaces.

See [CONTRIBUTING.md](CONTRIBUTING.md) for ownership, development and verification guidance.

## Migrating existing applications

Start with the [first Window](examples/first-window/README.md), then compare the
[Reactive Notes](examples/notes-reactive-views/README.md) and
[CommunityToolkit Notes](examples/notes-view-first/README.md) examples. They use
explicit .NET Window and View types, generated TypeScript clients, and ordinary
frontend components. See the [Views guide](https://docs.runic-artifex.eu/guides/application/)
and [host selection](https://docs.runic-artifex.eu/guides/desktop/host-selection/).
The [host-choice and footprint assessment](https://docs.runic-artifex.eu/guides/desktop/host-choice-and-footprint/)
retains the historical Linux measurement and links to current size guidance.

## Verify packages and releases

```sh
bun run verify:candidate # Pack, then run the package and template checks below once
bun run pack             # Materialize the current workspace NuGet and npm inventory
bun run verify-packages  # Install archives into isolated consumers outside this checkout
bun run verify:templates # Packed React/Vue/Svelte/Angular apps with npm, pnpm, and Bun
bun run ci               # Optional: debug the GitHub workflow locally
bun run affected main    # Changed components plus their dependent components
```

Package consumers use a fresh NuGet cache and map Runic Artifex identities to the local
candidate feed. npm consumers install tarballs outside the workspace and reject
source links or unpublished dependency specifiers. Template acceptance additionally
requires Bash and the npm and pnpm versions from `bun eng/toolchain.mjs`. Artifacts are written to
`artifacts/packages`; these commands never publish packages. Packing builds the
whole set in a staging directory and replaces `artifacts/packages` only when every
package succeeded, so a failed or interrupted pack keeps the previous set. It does
not modify tracked files. Consumer trees are deleted afterwards; pass `--keep`
(`bun run verify-packages --keep`) to retain them for diagnosis.

`eng/workspace.json` lists maintained artifacts and component dependencies.
Its `version` is the release-train version. `eng/Versions.props` and every npm
manifest carry checked copies; `bun run version:bump <version>` rewrites them and
the CLI compatibility metadata together. `eng/toolchain.mjs` owns the .NET, Node,
Bun, npm and pnpm pins and checks the template defaults and the Nix shell against
them.
CI uses separate jobs for managed suites, web packages, browser/HMR
checks, packages and template consumers. Managed desktop, native window/close,
NativeAOT and footprint checks target Linux x64, Windows x64 and macOS Apple Silicon. Broader native UI certification remains
a separate platform test concern.

Published versions and migration notes are linked from the
[release page](https://docs.runic-artifex.eu/releases/). Maintainers follow the
[current release guide](eng/release/README.md): run the preview
workflow on main to test, package, publish and create the GitHub release.

Use `bun run test <scope>` or `bun run verify <scope>` for focused local checks;
`--list` shows the available scopes. Full CI runs on GitHub. The [local CI
tooling](eng/ci/README.md) remains available for workflow debugging with Docker/Podman.
