# Old-name guards

The old-name guards (D079.11) fail a build that still uses a name the rename release replaced. They ship in
`buildTransitive/RunicArtifex.Sdk.RenamedNames.targets` of `RunicArtifex.Application.Views` and `RunicArtifex.Desktop` (each package
imports it from its own targets, once even when both are referenced) through 1.0.x, and are removed in 2.0.

| Kind | Reported when | Code |
| --- | --- | --- |
| `packages` | an old package ID is in the package graph: a `PackageReference`, or a package NuGet resolved (`PackageDependencies` after `ResolvePackageAssets`) | `RAXBRIDGE085` |
| `msbuild` | the project, its imports or the command line sets an old public property or item | `RAXBRIDGE017` |
| `environment` | an old environment variable is set, and its new name is not | `RAXBRIDGE086` |

Each name is reported once, and the message names the new name; a package error also names `rax migrate`. The codes
are in [docs/diagnostics.md](../../../../docs/diagnostics.md#raxbridge085). 0.24 lists only the `RAXBRIDGE017`
names of 0.7.0-preview.6 and 0.8. 0.25, the rename release, lists 0.24's package IDs and build names too, and the 24
environment variables that 0.24's packages and tools read and 0.25 reads only by their new names (D079.25).

### The environment at run time

The environment list is also generated as `RenamedEnvironmentVariables.g.cs` (`family.environmentSource`), which
`RunicArtifex.Application.Views` compiles and the core tool links, so the tool and the hosts report the same names:

| Where | A former variable that is set, and its new name is not |
| --- | --- |
| The build | `RAXBRIDGE086`, an error |
| `rax` (every command but `migrate`; help and version still run) | `RAXBRIDGE086` fault, exit code 2; the message names the new variable and `rax migrate --include-scripts` |
| `RaxDesktopHost` (Desktop, on the native server or Kestrel) and `RaxCsWebUiHost` | Event 1240 `RenamedEnvironmentVariableSet` at `Error` level and an `error RAXBRIDGE086:` line on standard error, once per process; the application starts anyway |

A variable set beside its new name is not reported: a launcher that serves releases of both names sets both, and the
new one applies. Empty counts as unset. Not listed (the review of D079.25, with D090.1): the variable Runic DevKit 0.24
sets for every `dev` run under its former name (`RAX_DEV_STOP_ON_INPUT`), the language variable that only the
template's `Program.cs` reads (`RAX_LOCALE`, the application's own code), the tool's own handshake with `cmd.exe`
(`RAX_BATCH_COMMAND_LINE`), the five variables 0.25 removed (D085.5), which nothing read, and Command Line's and
Translations' variables, which their own lists cover.

## Changing the list

Edit [`old-names.json`](old-names.json), then regenerate both copies and run the tests:

```sh
node packages/dotnet/RunicArtifex.Application.Views/rename/old-names.mjs          # or bun
node packages/dotnet/RunicArtifex.Application.Views/rename/old-names.mjs --check  # what the test checks
bun test tests/engineering/old-name-guards.test.mjs
```

The input, version 1:

```jsonc
{
  "version": 1,
  "family": {
    "token": "RaxSdk",                 // prefix of the private items and the guard targets (RaxSdkReportRenamedNames)
    "buildName": "Runic Artifex",        // "The Runic Artifex build property X is renamed to Y."
    "helpLinkBase": "$(_RaxDiagnosticsHelpLinkBase)",
    "diagnostics": { "packages": "RAXBRIDGE085", "msbuild": "RAXBRIDGE017", "environment": "RAXBRIDGE086" },
    "skipCondition": "…",                // optional: more conditions under which the guards stay quiet
    "root": "../../../..",               // the repository root, relative to this file; outputs are relative to it
    "outputs": [ "…/RunicArtifex.Sdk.RenamedNames.targets" ],
    // optional: the environment list as C# too, for the family's tools and hosts
    "environmentSource": { "path": "…/RenamedEnvironmentVariables.g.cs", "namespace": "RunicArtifex.Application.Views",
                           "class": "RenamedEnvironmentVariables" }
  },
  // The entries take the shape of the rename plan's rax-map.json names: old, new and (msbuild) kind.
  "packages":    [ { "old": "Runic.Desktop", "new": "RunicArtifex.Desktop" } ],
  "msbuild":     [ { "old": "RunicDesktopServer", "new": "RaxDesktopServer", "kind": "property" },
                   { "old": "RunicApplicationId", "new": "ApplicationId", "kind": "property",
                     "whenNewUnset": true,       // stays quiet when the project also sets the new name
                     "note": "…" } ],            // optional: a comment above the item
  "environment": [ { "old": "RUNIC_APPLICATION_SERVE_ONLY", "new": "RAX_APPLICATION_SERVE_ONLY" } ]
}
```

Package IDs compare without case. A family may list the old IDs of another family's
packages that its own packages cannot work beside.

The same `old-names.mjs` is in Translations and Command Line (`eng/rename/`), with each repository's family
settings in its input; keep the copies identical. 0.25 added `environmentSource` and the quiet case of a variable set
beside its new name; the other copies, whose environment lists are empty, take them with their next change.
