## `rax migrate` moves a project to the Runic Artifex names

0.25 renames every package, namespace, public type and build name, diagnostic ID, environment variable, tool command
and file of Runic (D079). `rax migrate` rewrites a 0.24 project to them from the rename's own map, embedded in the
tool, so it renames exactly the names the release renamed, and never a namespace or type of yours that merely starts
with the old prefix. A project's tool manifest still names the former tool, so run it with `dnx` the first time:

```bash
dnx RunicArtifex.Tool@0.25.0 migrate --dry-run
dnx RunicArtifex.Tool@0.25.0 migrate
```

It rewrites package references and their versions, the tool manifest (`RunicArtifex.Tool`, command `rax`), `using`
directives and qualified names, public types and members, build properties, items and targets, diagnostic IDs in
`NoWarn`, `#pragma` and `.editorconfig`, logging categories, the Translations project file, catalogs and markup
(`rax.json`, `.ramf2`, `rax:`), the npm packages and their exported names, and moves files with `git mv`. Scripts,
CI workflows, launch settings and `.env` files are reported, or rewritten with `--include-scripts`, and so is
anything it leaves for you to decide. It refuses uncommitted changes or a folder outside Git without `--force`, exits
2 when something is only reported, and writes its report as JSON with `--json` for Runic DevKit. See
[Migrate a project](../../../tools/RunicArtifex.Tool/README.md#migrate-a-project-to-the-runic-artifex-names).
