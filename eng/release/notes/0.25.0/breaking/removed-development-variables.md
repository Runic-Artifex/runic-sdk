- **`dotnet rax dev` no longer sets five variables that nothing read (D085.5).** The Window process got
  `RUNIC_APPLICATION_VITE_ENTRY`, `RUNIC_APPLICATION_VITE_PACKAGE_DIRECTORY`,
  `RUNIC_APPLICATION_FRONTEND_DEV_SERVER_KIND`, `RUNIC_APPLICATION_FRONTEND_COMPILER_DIAGNOSTICS` and
  `RUNIC_APPLICATION_FRONTEND_COMPILER_HOT_RELOAD`, which no package read; the rename removes them instead of renaming
  them. Code of your own that read one of them takes the value from the project instead.
