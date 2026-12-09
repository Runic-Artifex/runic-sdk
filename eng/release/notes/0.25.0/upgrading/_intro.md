## Upgrading from 0.24

Run `rax migrate` first: `dnx RunicArtifex.Tool@0.25.0 migrate --dry-run` shows the plan,
`dnx RunicArtifex.Tool@0.25.0 migrate` rewrites the project, and its report lists what it left to you. Every NuGet and
npm package moves to 0.25.0 together under its new name: Views protocol 5 is a strict match, so a page built with
0.24's npm packages doesn't connect to a 0.25 host. Raise `Microsoft.Extensions.DependencyInjection` to 10.0.15 or
later where the restore reports `NU1605` (the 0.24 template pins 10.0.14), install the frontend once without a
frozen lock file, rebuild, and commit the regenerated clients and lock files with the rewritten sources.

Rename what the report lists in scripts, CI and the machine's environment: a `RUNIC_*` variable that 0.24 read is <!-- rax-rename: keep -->
`RAXBRIDGE086` while its `RAX_*` name is unset. An application that uses the ReactiveUI adapters moves to ReactiveUI
28 with them ([Breaking changes](#breaking-changes)). The migration guide's
[From 0.24 to 0.25](../../../docs/migration-1.0.md#from-024-to-025) has every step.
