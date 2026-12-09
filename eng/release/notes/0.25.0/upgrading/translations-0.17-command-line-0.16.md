- **Runic Artifex Translations 0.17 and Command Line 0.16.** `RunicArtifex.Application.Views.Translations` requires
  `RunicArtifex.Translations` `[0.17.0, 0.18.0)`, Translations' own rename release, so an application that uses it
  moves every Translations package, NuGet and npm, to the `RunicArtifex.Translations*` IDs and
  `@runic-artifex/vite-plugin-rax-translations` 0.17.0, which `rax migrate` does. The template pins Translations
  0.17.0, and `dotnet rax doctor` checks for Translations 0.17.0 and Command Line 0.16.0. `RunicArtifex.Tool`,
  `RunicArtifex.Create` and the `RunicArtifex.Assets` packer bundle Command Line 0.16.0; an application that uses
  Command Line itself moves to `RunicArtifex.CommandLine` 0.16.0. See the
  [Translations 0.17.0 notes](https://github.com/Runic-Artifex/translations/blob/v0.17.0/eng/release/notes/0.17.0.md#upgrading-from-016)
  and the [Command Line 0.16.0 release](https://github.com/Runic-Artifex/command-line/releases/tag/v0.16.0).
