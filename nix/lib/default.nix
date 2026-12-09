# The Runic Artifex SDK's Nix library, exported by the flake as `lib`. Each function takes the consumer's nixpkgs first:
#
#   rax-sdk.lib.buildRunicArtifexApplication pkgs { pname = "my-app"; ... }
#   rax-sdk.lib.mkDevShell pkgs { hosts = [ "desktop" ]; }
#
# The overlay (overlays.default) adds pkgs.buildRunicArtifexApplication for callPackage-style package files.
{
  buildRunicArtifexApplication = pkgs: pkgs.callPackage ./build-rax-application.nix { };
  nugetDepsFromLockFiles =
    pkgs: lockFiles:
    (pkgs.callPackage ./nuget-lock-deps.nix { inherit (pkgs.dotnetCorePackages) fetchNupkg; } { inherit lockFiles; })
    .packages;
  frontendNodeModules = pkgs: pkgs.callPackage ./frontend-node-modules.nix { nodejs = pkgs.nodejs_24; };
  mkDevShell = pkgs: pkgs.callPackage ./dev-shell.nix { };
}
