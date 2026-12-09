# RaxWindowApp

A .NET 10 desktop application with a __FRONTEND_NAME__ frontend, and a library
beside it, RaxCoreLibrary, created from the Runic Artifex application template with
`--library RaxCoreLibrary`. The library holds ViewModels and Views that more
than one application can present. Its build generates their TypeScript clients
into the library's own frontend package, which the application's page imports
instead of generating copies.

## Run it

```sh
dotnet tool restore
dotnet rax dev
```

On a fresh clone nothing else is needed. `dotnet rax dev` and
`dotnet build` restore the NuGet packages and install the JavaScript workspace
once, at this folder, with __PACKAGE_MANAGER_NAME__ from its lock file. Then the
library's build generates its clients into `RaxCoreLibrary/Frontend` and builds
that package, before the application's frontend, which imports it, builds or
is served. In this folder, `dotnet rax dev` takes the solution's Window
project, the application, and serves its frontend from the
__DEVELOPMENT_SERVER_NAME__ development server and opens the Window.
`dotnet build` builds the whole solution, `RaxWindowApp.slnx`. Visual Studio
and Rider open it and start the application, its first project.

The application's README, `RaxWindowApp/README.md`, describes the application:
its Window, debugging in your IDE, tests, publishing and packaging. Run its
commands in `RaxWindowApp/`, or pass `--project RaxWindowApp` to
`dotnet rax`.

## Solution layout

| Path | Purpose |
| --- | --- |
| `RaxWindowApp.slnx` | The solution: the application first, so Visual Studio starts it, then the library. |
| `RaxWindowApp/` | The application project and its frontend, `RaxWindowApp/Frontend`. |
| `RaxCoreLibrary/RaxCoreLibrary.csproj` | The library. `RaxApplicationFrontendClientLibrary` makes it a client library: its build writes the clients of its Views into `Frontend/src/generated` and builds its frontend package; it builds no page of its own. |
| `RaxCoreLibrary/AboutViewModel.cs`, `RaxCoreLibrary/Views.cs` | `AboutViewModel` and its View, `AboutView`. The application shows it as `WorkspaceViewModel.About`. |
| `RaxCoreLibrary/Frontend/package.json` | The library's frontend package, `rax-library-starter`. Its `build` script compiles `src/` into `dist/`, which its exports name: `rax-library-starter` for the code every page shares, `rax-library-starter/generated` for the clients, and `rax-library-starter/generated/mocks` for their mocks. |
| `package.json` | The JavaScript workspace: the two frontend packages and the package manager, __PACKAGE_MANAGER_NAME__. |
<!--#if (packageManager == "npm") -->
| `package-lock.json` | The workspace's lock file, for both frontends. Commit it. |
<!--#elif (packageManager == "pnpm") -->
| `pnpm-lock.yaml`, `pnpm-workspace.yaml` | The workspace's lock file, for both frontends, and pnpm's list of its packages. Commit both. |
<!--#else -->
| `bun.lock` | The workspace's lock file, for both frontends. Commit it. |
<!--#endif -->
| `.config/dotnet-tools.json` | The `dotnet rax` tool, for every project of the solution. |
| `.vsconfig` | The Visual Studio components the application's launch profiles need. |
<!--#if (editor == "vscode") -->
| `.vscode/` | VS Code tasks for `dotnet rax dev` and debug configurations for the application, from this folder. |
<!--#endif -->
<!--#if (tests) -->
| `RaxWindowApp.Tests/WorkspaceWindowTests.cs` | TUnit tests that drive the application's Window through `RunicArtifex.Application.Testing`. |
| `global.json` | Runs `dotnet test` on Microsoft.Testing.Platform, which TUnit uses. |
<!--#endif -->

The generated clients and the compiled package are not committed:
`.gitignore` excludes `Frontend/src/generated` and `Frontend/dist` in both
projects, and the next build writes them again.

## How the application uses the library

- `RaxWindowApp/RaxWindowApp.csproj` references the library project and maps
  it with `RaxApplicationFrontendClientModule`: the application's generated
  clients import the library's from `rax-library-starter/generated`. The
  application's build still generates the C# Bridges of the library's
  ViewModels, and `AddRaxViews()` registers the library's Views.
- `WorkspaceViewModel.About` presents an `AboutViewModel`, which
  `AddWorkspace()` registers.
- The page's about panel, in `RaxWindowApp/Frontend/src`, connects to it with
  the library's `AboutPageReference` and calls `aboutHeading` from the package.
- `RaxWindowApp/Frontend/package.json` depends on `rax-library-starter`,
  which the workspace links to `RaxCoreLibrary/Frontend`.

A change to the library's C# or to its package rebuilds both on the next
`dotnet build`. When the package was built from another build of the library
than the application compiles against, the application's type check fails with
`TS2344`, naming both contracts: build the solution again.

To share the library with a second application, add the application to the
solution and to the workspace's packages, reference the library from it, and
map it with `RaxApplicationFrontendClientModule` in the same way.
