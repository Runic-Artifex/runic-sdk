- **`rax migrate` rewrites only what the rename changed.** Its map is now the one that the rename's last pull
  requests used. `RUNIC_APPLICATION_DEVELOPMENT_DOCUMENT`, a variable removed before 0.24, is reported instead of <!-- rax-rename: keep -->
  renamed to a variable that nothing reads. The evidence names `runic.desktop.linux-native-quality` and <!-- rax-rename: keep -->
  `runic.desktop.linux-native-quality-repeat` and the former VSIX file name `runic.vsix` are no longer read as <!-- rax-rename: keep -->
  format names. In C# files `migrate` renames the packages' public names as before, including the members that the
  Views code generation emits (`AddRunicViews()`, `AddRunicBridges()`). It no longer renames 69 internal and test <!-- rax-rename: keep -->
  names of Runic Artifex's own repositories, such as `IsRunic` and `ToRunic`, which 0.25.0 also renamed in your own <!-- rax-rename: keep -->
  code.
