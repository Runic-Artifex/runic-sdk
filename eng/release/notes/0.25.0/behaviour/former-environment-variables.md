- **A variable of a former name is reported as an error (D079.25).** 0.25 reads the `RAX_*` variables only. For one
  minor, one that 0.24 read under its `RUNIC_*` name and that is set while its new name is not is <!-- rax-rename: keep -->
  [`RAXBRIDGE086`](../../../docs/diagnostics.md#raxbridge086): the build fails, `rax` fails every command but
  `migrate` with exit code 2 (help and version still run), and `RaxDesktopHost` and `RaxCsWebUiHost` log it once at
  startup as an error (event 1240, and on standard error) and start anyway. The message names the new variable;
  `rax migrate --include-scripts` renames it in a project's scripts, launch settings and CI workflows. A variable set
  beside its new name, as by a launcher for both releases, is not reported. The 24 names are the old-name guards'
  list ([environment](../../../docs/environment.md#former-names)).
