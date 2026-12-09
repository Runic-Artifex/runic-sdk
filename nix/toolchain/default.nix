# The repository's pinned .NET SDK and Node for the development shell and the Nix checks that build the SDK tree
# (whose global.json disables SDK roll-forward). Applications and the template's mkDevShell keep using their own
# nixpkgs toolchain; nothing in nix/lib imports this file.
#
# The repository builds with the .NET 11 SDK (global.json, D088.1), and its projects target net10.0, so the shell's
# dotnet also has the .NET 10 SDK, whose runtime and ASP.NET Core runtime the tests and tools run on, and with which the
# consumer checks build an application that pins SDK 10 (eng/ci/README.md). Both SDKs share one dotnet root
# (`dotnetCorePackages.combinePackages`): the repository resolves global.json's SDK; a project outside it without a
# global.json resolves the newest SDK, 11.
#
# The locked nixpkgs still has .NET SDK 10.0.401 (runtime 10.0.12), SDK 11.0.100-rc.1 and Node 24.21.0, older than the
# releases the repository pins (D050; SDK 11.0.100, SDK 10.0.404 and Node 24.22.3 of 2026-11-10). Until it catches up,
# they come from the official binaries: the SDKs through nixpkgs' own binary SDK builder
# (`dotnetCorePackages.buildDotnetSdk`, the `sdk_*-bin` machinery, so `.packages`, `.runtime`, `.aspnetcore` and
# `share/dotnet` behave as for nixpkgs' SDK) with ./dotnet-11.0.nix and ./dotnet-10.0.nix, and Node from the nodejs.org
# archive (./nodejs-24.nix). Evaluation warns once nixpkgs provides the pins; then delete this directory's overrides
# and use `pkgs.dotnetCorePackages.sdk_11_0`, `sdk_10_0` and `pkgs.nodejs_24` again.
{ pkgs }:
let
  inherit (pkgs) lib;
  dotnetPin = (lib.importJSON ../../global.json).sdk.version;
  # The .NET 10 SDK that setup-sdk installs beside the pinned SDK in CI (.github/actions/setup-sdk/action.yml).
  dotnet10Pin = "10.0.404";
  nodePin = lib.fileContents ../../.node-version;
  # The native Desktop server (native/, X1) pins its Rust toolchain for rustup-based CI runners.
  rustPin = (builtins.fromTOML (builtins.readFile ../../native/rust-toolchain.toml)).toolchain.channel;
  # Fail at evaluation when the provided version differs from the repository pin.
  pinned =
    pkg: expected: label:
    assert lib.assertMsg (
      pkg.version == expected
    ) "The Runic Artifex SDK toolchain provides ${label} ${pkg.version}, but the repository pins ${expected}";
    pkg;
  untilNixpkgsHas =
    nixpkgsPkg: expected: label:
    # A prerelease (nixpkgs' SDK 11.0.100-rc.1) compares as newer than its release, so it never counts.
    lib.warnIf (!lib.hasInfix "-" nixpkgsPkg.version && lib.versionAtLeast nixpkgsPkg.version expected)
      "nixpkgs now provides ${label} ${nixpkgsPkg.version}; remove the official-binary override in nix/toolchain";
  dotnet11 = pinned (untilNixpkgsHas pkgs.dotnetCorePackages.sdk_11_0 dotnetPin ".NET SDK"
    (pkgs.dotnetCorePackages.buildDotnetSdk ./dotnet-11.0.nix).sdk_11_0
  ) dotnetPin ".NET SDK";
  dotnet10 = pinned (untilNixpkgsHas pkgs.dotnetCorePackages.sdk_10_0 dotnet10Pin ".NET 10 SDK"
    (pkgs.dotnetCorePackages.buildDotnetSdk ./dotnet-10.0.nix).sdk_10_0
  ) dotnet10Pin ".NET 10 SDK";
  # The combined root's dotnet is SDK 11's (the first package). `runtime` and `aspnetcore` are the .NET 10 runtimes,
  # which the repository's net10.0 applications run on (nix/examples.nix); `packages` are both SDKs' NuGet packs.
  # combinePackages links each SDK's directory (sdk/<version>) to its own store path, and the CLI and MSBuild take their
  # location from where dotnet.dll, MSBuild.dll and the MSBuild apphost really are: that SDK's own root, without the other
  # SDK's runtimes and packs. `dotnet run` would then start a net10.0 application on a root without .NET 10, restores
  # would download the targeting packs, and out-of-process MSBuild nodes, launched from the store path, would fail the
  # handshake with the build that started them. Each SDK directory is therefore a directory of the combined root: its
  # files (about 100 MiB per SDK) are copied, its subdirectories linked.
  combinedLinks = pkgs.dotnetCorePackages.combinePackages [ dotnet11 dotnet10 ];
  combined = (pkgs.dotnetCorePackages.callPackage (pkgs.path + "/pkgs/development/compilers/dotnet/wrapper.nix") { }) "sdk" (
    combinedLinks.unwrapped.overrideAttrs (old: {
      postBuild = old.postBuild + ''
        for sdk in "$out"/share/dotnet/sdk/*; do
          [ -L "$sdk" ] || continue
          target=$(readlink -f "$sdk")
          rm "$sdk"
          mkdir "$sdk"
          for file in "$target"/* "$target"/.[!.]*; do
            if [ -f "$file" ]; then cp -p "$file" "$sdk/"; elif [ -e "$file" ]; then ln -s "$file" "$sdk/"; fi
          done
        done
      '';
    })
  );
in
{
  dotnet-sdk = combined // {
    inherit (dotnet11) version;
    inherit (dotnet10) runtime aspnetcore;
  };
  nodejs = pinned (untilNixpkgsHas pkgs.nodejs_24 nodePin "Node" (
    pkgs.callPackage ./nodejs-24.nix { }
  )) nodePin "Node";
  # cargo, rustc, clippy and rustfmt of the pinned version, for native/ (the Rust Desktop server).
  rust = {
    rustc = pinned pkgs.rustc rustPin "rustc";
    cargo = pinned pkgs.cargo rustPin "cargo";
    inherit (pkgs) clippy rustfmt;
  };
}
