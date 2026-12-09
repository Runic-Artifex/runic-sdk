# The Runic Artifex SDK's Nix library, exported by the flake as `lib`. Each function takes the consumer's nixpkgs first:
#
#   runic-artifex-sdk.lib.buildRunicArtifexApplication pkgs { pname = "my-app"; ... }
#   runic-artifex-sdk.lib.mkDevShell pkgs { hosts = [ "desktop" ]; }
#
# The overlay (overlays.default) adds pkgs.buildRunicArtifexApplication for callPackage-style package files.
let
  buildRunicArtifexApplication = pkgs: pkgs.callPackage ./build-rax-application.nix { };
in
{
  inherit buildRunicArtifexApplication;
  # D079.32: 0.24's name, for one minor, with a warning when it is called.
  "buildRunicApplication" = pkgs: pkgs.lib.warn "lib.buildRunicApplication is renamed to lib.buildRunicArtifexApplication (D079.32); the former name is removed after 0.25." (buildRunicArtifexApplication pkgs); # rax-rename: keep
  nugetDepsFromLockFiles =
    pkgs: lockFiles:
    (pkgs.callPackage ./nuget-lock-deps.nix { inherit (pkgs.dotnetCorePackages) fetchNupkg; } { inherit lockFiles; })
    .packages;
  frontendNodeModules = pkgs: pkgs.callPackage ./frontend-node-modules.nix { nodejs = pkgs.nodejs_24; };
  mkDevShell = pkgs: pkgs.callPackage ./dev-shell.nix { };
}
