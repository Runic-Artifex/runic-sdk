# Runic Artifex SDK 0.25.0

Install matching `0.25.0` packages from NuGet and npm;
`RunicArtifex.Application.Views.CsWebUi` is `0.25.0-preview.1` and
`RunicArtifex.Spelling` is `0.25.0-preview.1`.
Tested with Runic Artifex Translations 0.17.0 and Runic Artifex Command Line 0.16.0.

0.25.0 is the Runic Artifex rename (D079), made once before 1.0 while the users are few. Every NuGet package,
namespace and assembly is now `RunicArtifex.*`, the tool is `RunicArtifex.Tool` with the command `dotnet rax`, the
templates are `rax-app` and `rax-view`, the Vite plugin is `@runic-artifex/vite-plugin-rax` with `rax()`, and type
prefixes, build names, diagnostic codes, environment variables, files and protocol names use `Rax`, `RAX` or `rax`.
Apart from the names, the API is the one of 0.24; the Views protocol moves to 5 once with them.
The former `Runic.*` IDs, `dotnet-runic` and `@runic-artifex/vite-plugin-runic` get no 0.25.0 release; <!-- rax-rename: keep -->
their published versions still restore.

`rax migrate`, a command of the new tool, moves a 0.24 project to the new names from the rename's own map, so it renames
exactly what the release renamed and nothing of yours: package references and the tool manifest, `using` directives,
types and members, build names, diagnostic codes in `NoWarn`, `#pragma` and `.editorconfig`, Translations' catalogs,
`package.json` and the Vite configuration, and the renamed files. Run `dnx RunicArtifex.Tool@0.25.0 migrate --dry-run`
to see the plan, then `dnx RunicArtifex.Tool@0.25.0 migrate`, and review what it reports. Through 1.0.x, a package of
a former ID in the graph (`RAXBRIDGE085`) and a former build property or item (`RAXBRIDGE017`) are errors that name
the replacement; a former environment variable is `RAXBRIDGE086` for one minor.

The libraries also ship `net11.0` builds, compiled with .NET 11's runtime async, and a `net11.0` application builds,
trims and NativeAOT-publishes with the same feature switches as on .NET 10; the templates keep `net10.0`. The ReactiveUI
adapters move to ReactiveUI 28. On Windows, editing keys in a text field belong to the page instead of a menu shortcut.
0.25.0 fixes the first build of a fresh `--translations` project, the .NET SDK floor check in every feature band,
warnings for options that only a declared fallback ignores, closing a browser window whose process tree can't be
killed, drops onto a hosted window as it opens, and profile sweeps that could take a starting run's profile; generated
WebView2 and browser profiles on Windows only open for the user. See [Fixes](#fixes).

Runic Artifex Command Line 0.16.0 and Runic Artifex Translations 0.17.0 were renamed and released first; Runic
Artifex DevKit, the editor extensions, follows this release. [Upgrading from 0.24](#upgrading-from-024) lists what
an application changes, and the migration guide's
[From 0.24 to 0.25](https://github.com/Runic-Artifex/sdk/blob/v0.25.0/docs/migration-1.0.md#from-024-to-025) has the
steps, everything that was renamed, what keeps working through 1.0.x and what to do with mixed versions.
