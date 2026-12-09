- **Nix: the flake's names are `runic-artifex-*`, and 0.24's still work with a warning (D079.32).** The modules are
  `nixosModules.runic-artifex-applications` and `homeManagerModules.runic-artifex-applications`, the builder
  `lib.buildRunicArtifexApplication` (and `pkgs.buildRunicArtifexApplication` from the overlay), its native-server
  argument `runicArtifexServer`, the package `runic-artifex-server` and the options `programs.runic-artifex.applications`.
  For one minor, 0.24's names (`nixosModules.runic-applications`, `homeManagerModules.runic-applications`, <!-- rax-rename: keep -->
  `buildRunicApplication`, `runicServer`, `packages.<system>.runic-server` and `programs.runic.applications`) <!-- rax-rename: keep -->
  evaluate to the new ones and warn. The `rax-app` template names its flake input `runic-artifex-sdk`. See
  [Nix](../../../nix/README.md).
