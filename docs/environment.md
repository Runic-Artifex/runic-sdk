# Environment variables

The `RAX_*` environment variables that the SDK's packages and tools read, and
the ones `dotnet rax dev` and the hosts set for the processes they start. Each
name keeps its meaning once it ships. **User setting** means you may set it;
**handshake** means a Runic Artifex process sets it for another one, and an application
does not set it.

**Development** says whether the variable takes effect only during
development: under `dotnet rax dev`, a Vite or Angular development server, or
an application whose environment is `Development` (`DOTNET_ENVIRONMENT` or
`ASPNETCORE_ENVIRONMENT`).

## Settings

| Variable | Read by | Purpose | Development |
| --- | --- | --- | --- |
| `RAX_DEV_ALLOW` | `@runic-artifex/vite-plugin-rax`; Runic Artifex Translations' Vite plugin | Addresses, CIDR networks or host names, separated by commas or spaces, that may use Runic Artifex Inspect's data and the in-page translation editor from another machine. Adds to `rax({ allow })`. See [vite-plugin-rax](../packages/web/vite-plugin-rax/README.md). | Yes |
| `RAX_DEV_CDP_TRACE` | `dotnet rax dev` (Linux) | A file to write the traffic of the JavaScript debugger adapter to, for reporting a debugger that does not work with it. The file holds the page's data. JSON strings over 4096 characters, such as script sources, keep their first 200 characters. | Yes |
| `RAX_DEV_CDP_TRACE_SOURCES` | `dotnet rax dev` (Linux) | `1` keeps script sources and inline source maps whole in `RAX_DEV_CDP_TRACE`'s file. On a page with thousands of modules that writes hundreds of megabytes in minutes. | Yes |
| `RAX_TRANSLATIONS_TOOL` | `dotnet rax translations`, `dotnet rax support` | The path of a `rax-translations` program, such as a local build, that `dotnet rax` runs for `dotnet rax translations …` before it looks in the tool manifest, `node_modules/.bin` and `PATH`. A wrong path fails with `RAXTOOL1014`. See [Tool extensions](../tools/RunicArtifex.Tool/README.md#tool-extensions). | No |
| `RAX_APPLICATION_VITE_DEBUG` | `dotnet rax dev` | Passed to the Vite development server as `DEBUG`, in place of `DEBUG` itself, which `dev` keeps away from the build. | Yes |
| `RAX_DEV_STOP_ON_INPUT` | `dotnet rax dev` | `1` or `true` makes `dev` read its standard input and stop as on Ctrl+C at a line `stop` or at the end of the input; other lines are ignored. For an IDE that starts `dev` and cannot signal it (Visual Studio on Windows); the processes `dev` starts then get an empty input of their own. See [RunicArtifex.Tool](../tools/RunicArtifex.Tool/README.md). | Yes |
| `RAX_WEBUI_REMOTE_DEBUGGING_PORT` | RunicArtifex.Desktop (installed-browser windows), RunicArtifex.Application.Views.CsWebUi | `0` for a free port, or a fixed port: a Window that runs in a Chromium-based browser starts it with `--remote-debugging-port` on 127.0.0.1, for an IDE's JavaScript debugger, and announces it with `RAX_APPLICATION_DEBUG_ENDPOINT=` (below). `dotnet rax dev --debug-endpoint` sets `0`. See [debugging](debugging.md). | Yes |
| `RAX_DESKTOP_DEVTOOLS_EXTENSIONS` | RunicArtifex.Desktop (Windows, WebView2) | Folders of unpacked browser extensions, separated by `;`, that WebView2 windows load into their developer tools for one session, after `DesktopHostOptions.DevToolsExtensions`; entries that are not full paths are skipped. In Development, `dotnet rax dev` appends the Runic Artifex DevTools extension unless `--no-devtools-extension`. See [debugging](debugging.md). | Yes |
| `RAX_LOCALE` | `rax-app` template's `Program.cs` | The application's language at start (`RAX_LOCALE=de dotnet run`). Application code, which the application may change. | No |
| `RAX_APPLICATION_SERVE_ONLY` | RunicArtifex.Application.Views.Desktop, RunicArtifex.Application.Views.CsWebUi, RunicArtifex.Application.Testing | `1` serves the Window's page without opening a window, for browser tests and automation; the host announces the address on standard output. See [RunicArtifex.Application.Views.Desktop](../packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md). | No |
| `RAX_APPLICATION_CLOSE_AFTER_OPEN` | RunicArtifex.Application.Views.Desktop | `1` closes the Window as soon as it opened, after writing `RAX_APPLICATION_OPENED=<presentation>` on standard output, for smoke tests. Warns on standard error while set. | No |
| `RAX_DESKTOP_REGION_TRACE` | RunicArtifex.Desktop (Windows, WebView2) | `1` writes each frame, navigation and process event of hosted regions to standard error at once, for diagnosing a region that fails. | No |
| `RAX_BRIDGE_CODEGEN_CACHE` | Bridge generator (`RunicArtifex.Application.Views` build) | `0`, `false` or `no` turns off the generator's output cache for the build. | No |
| `RAX_BRIDGE_CODEGEN_FORCE` | Bridge generator | `1`, `true` or `yes` regenerates the client although the cache is current. | No |
| `RAX_APPIMAGE_RUNTIME` | `dotnet rax package appimage` | The AppImage runtime file (type2-runtime's `runtime-<arch>`) when it is not beside `appimagetool`. See [packaging](packaging.md). | No |
| `RAX_SIGNING_PASSWORD` | `dotnet rax package` (Windows) | The password of the signing certificate, so it stays out of the command line. See [packaging](packaging.md). | No |
| `RAX_SPELLING_DICTIONARIES` | RunicArtifex.Spelling (preview) | A directory of Hunspell dictionaries (`<name>.dic` and `<name>.aff`) that comes before every other, as the application's own (`SpellingDictionaries.DirectoryEnvironmentVariable`). See [RunicArtifex.Spelling](../packages/dotnet/RunicArtifex.Spelling/README.md#where-dictionaries-come-from). | No |
| `RAX_TEST_PLATFORM_DIRECTORY` | RunicArtifex.Application.Testing | The directory of a `RaxServeOnlyTestPlatform`, which the test sets for the application it starts (`RaxTestPlatformServiceCollectionExtensions.DirectoryEnvironmentVariable`). | No |

`dotnet rax`, `rax-create` and the Runic Artifex Assets packer are built on RunicArtifex.CommandLine,
which reads `RAX_COMMANDLINE_OUTPUT` and `RAX_COMMANDLINE_NO_INPUT`; its own
documentation describes them.

## Handshakes

`dotnet rax dev` sets these for the processes it starts; `dev -e` cannot
replace the `RAX_APPLICATION_VITE_*`, `RAX_APPLICATION_FRONTEND_*`,
`RAX_APPLICATION_DEV_PROJECT` and `RAX_APPLICATION_DEVELOPMENT_ASSETS` ones.

| Variable | Set by | Read by | Purpose | Development |
| --- | --- | --- | --- | --- |
| `RAX_APPLICATION_DEV_SESSION` | `dotnet rax dev` | vite-plugin-rax (`rax()`, `raxDevSessionProxy()`) | A random value per development server start, which the server returns from `/__rax/state` so `dev` knows the server on the port is its own. | Yes |
| `RAX_APPLICATION_DEV_PROJECT` | `dotnet rax dev` | vite-plugin-rax | The project file; the plugin looks for the Bridge generator's source map below it when `RAX_APPLICATION_DEV_SOURCE_MAP` names none. | Yes |
| `RAX_APPLICATION_DEV_SOURCE_MAP` | `dotnet rax dev` | vite-plugin-rax | The Bridge generator's development source map that `/__rax/sources` serves. | Yes |
| `RAX_APPLICATION_DEVELOPMENT_ASSETS` | `dotnet rax dev` | RunicArtifex.Application.Views.Desktop | The frontend's build directory, which a Window in the `Development` environment serves live and reloads from. A trimmed or NativeAOT publish has no live directory: it turns the `RunicArtifex.Application.Views.Desktop.DevelopmentAssets` feature switch off. | Yes |
| `RAX_APPLICATION_VITE_DEV_SERVER` | `dotnet rax dev` | RunicArtifex.Application.Views.Desktop, RunicArtifex.Application.Views.CsWebUi | The Vite development server's origin. A Window in the `Development` environment forwards (Runic Artifex Desktop) or redirects (CS-WebUI) the `GET` and `HEAD` requests that `www/` does not answer to an `http://127.0.0.1:<port>/` origin named here ([security guide](security.md#development-server)). | Yes |
| `RAX_APPLICATION_FRONTEND_DEV_SERVER` | `dotnet rax dev` | RunicArtifex.Application.Views.Desktop, RunicArtifex.Application.Views.CsWebUi | The Angular development server's origin, used like the Vite one. | Yes |
| `RAX_APPLICATION_HOST` | RunicArtifex.Application.Views build | The frontend build command | The project's `RaxApplicationHost`. | No |
| `RAX_WEBUI_ORIGIN`, `RAX_DEV_ORIGIN` | RunicArtifex.Application.Views.Dev (`rax-dev`) | The frontend development server's configuration | The serve-only backend's origin and the development coordinator's. | Yes |
| `RAX_APPLICATION_EXECUTABLE` | A package's launcher (the Nix builder's wrapper) | RunicArtifex.Platform.Linux.Portal | The wrapper that starts the program, so the portal registers it rather than the program behind it. Read once and removed from the environment. | No |
| `RAX_CALLER_UID` | RunicArtifex.Platform.MacOS | The elevated program it starts | The user ID of the application's process. Through 1.0.x also set as `RUNIC_CALLER_UID` <!-- rax-rename: keep -->, its 0.24 name, for programs written for 0.24 (D099.2). | No |
| `RAX_APPLICATION_SERVE_ORIGIN` | `dotnet rax dev --browser` | RunicArtifex.Application.Views.Desktop, RunicArtifex.Application.Views.CsWebUi | The session's own address, `http://<label>.localhost:<port>`, through which `dev` serves the Window's pages to the browser: the Window admits it as an origin of its pages, and the Desktop page's Bridge connects to its port. Read only with `RAX_APPLICATION_SERVE_ONLY=1`, and not by a hosted guest. Accepted only as `http://localhost:<port>` or `http://<label>.localhost:<port>`, where `<label>` is one DNS label (1 to 63 letters, digits and inner hyphens), with an explicit port and nothing after it: no user information, path, query or fragment. Any other value, such as an IP address, `a.b.localhost` or `localhost.example`, is ignored, and the Window serves as without it ([security guide](security.md#development-server)). | No |
| `RAX_BATCH_COMMAND_LINE` | `dotnet rax dev` (Windows) | `cmd.exe` | The command line of a batch file (`.cmd`, `.bat`) that `dev` starts, such as a package manager's, which `cmd.exe` runs as `/d /v:off /s /c "%RAX_BATCH_COMMAND_LINE%"` so its arguments are not expanded a second time. | Yes |

## Former names

0.25 renamed the `RUNIC_*` variables to `RAX_*` (D079.25) and reads only the new <!-- rax-rename: keep -->
names. For one minor, a variable of a former name that 0.24 read, set while its new
name is not, is reported as [`RAXBRIDGE086`](diagnostics.md#raxbridge086): the
build fails, `rax` fails every command but `migrate` (exit code 2), and the
Desktop and CS-WebUI hosts log it once as an error and start anyway. Rename it
where it is set; `rax migrate --include-scripts` does so in a project's scripts,
launch settings and CI workflows. The list, and the names left out of it, are in
[the old-name guards' README](../packages/dotnet/RunicArtifex.Application.Views/rename/README.md#the-environment-at-run-time).

## Names that are not environment variables

These `RAX_*` names are line prefixes on standard input or output,
compile-time symbols, or a variable of a generated build. Setting them in the
environment has no effect.

- Standard output of a serve-only Window: `RAX_APPLICATION_URL=`,
  `RAX_APPLICATION_WINDOW=`, and `RAX_APPLICATION_OPENED=` under
  `RAX_APPLICATION_CLOSE_AFTER_OPEN`.
- Standard output of a Window whose browser opened a DevTools Protocol endpoint
  under `RAX_WEBUI_REMOTE_DEBUGGING_PORT`, which `dotnet rax dev` reads:
  `RAX_APPLICATION_DEBUG_ENDPOINT=<engine> <protocol> <url>` (for example
  `chromium cdp http://127.0.0.1:<port>/`) and, when the browser exits,
  `RAX_APPLICATION_DEBUG_ENDPOINT_CLOSED=<url>`.
- The hosted guest protocol (`specs/desktop/host-protocol.md`): `RAX_HOST_OFFER=`,
  `RAX_HOST_CHANNEL=`, `RAX_HOST_REFUSED=`.
- Lines between processes during development: `RAX_VITE_INPUTS=`,
  `RAX_DEV_READY|`, `RAX_DEV_RESTARTED|`, `RAX_DEV_BUILD_FAILED|`,
  `RAX_IDE_CONTRACT_RESTART_REQUIRED|`.
- Compile-time symbols: `__RAX_DEVELOPMENT__` (the development build of the
  npm packages), `RAX_PORTABLE_PLATFORMS`, `RAX_ASSETS_PACK_SUBCOMMAND`,
  `RAX_APPLICATION_ICON_CODEC` (RunicArtifex.Platform's tests compile the
  application icon task's codec with it).
- `RAX_RUNTIME`: a variable of the Flatpak manifest that
  `dotnet rax package flathub` writes, the runtime identifier of each
  architecture's build (`linux-x64`, `linux-arm64`). It is set inside that
  build only.

## Repository build and tests

The SDK's own build and tests read these; applications do not.

| Variable | Read by | Purpose |
| --- | --- | --- |
| `RAX_TEST_TIMEOUT_SCALE` | The SDK's tests and smokes | A positive number (default 1) that multiplies the waits of tests on slow runners ([eng/ci/README.md](../eng/ci/README.md), "Test timeouts"). |
| `RAX_NATIVE_SERVER_REQUIRE_ALL_RUNTIMES` | RunicArtifex.Desktop.NativeServer's project, `eng/run.mjs` | `true` requires the native server library of every runtime when packing, as CI does. |
| `RAX_BRIDGE_CODEGEN_TEST_INTERNAL_ERROR` | Bridge generator | Makes the generator fail internally, for its tests. |
