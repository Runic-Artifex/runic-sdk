# `nix run github:Runic-Artifex/sdk/v<version>#create -- MyApp --nix`: RunicArtifex.Create of this checkout's version
# (eng/Versions.props), run with `dotnet dnx` from the .NET SDK, Node and package managers that mkDevShell gives a
# project, so a machine without a .NET 10 SDK can create the project whose flake then provides one. dnx downloads
# RunicArtifex.Create, and the creator the matching RunicArtifex.Application.Templates, from nuget.org, as `dnx RunicArtifex.Create` does.
{ pkgs }:
let
  inherit (pkgs) lib;
  version = lib.head (
    builtins.match ".*<RaxSdkVersion>([^<]+)</RaxSdkVersion>.*" (builtins.readFile ../eng/Versions.props)
  );
  dotnet-sdk = pkgs.dotnetCorePackages.sdk_10_0;
in
pkgs.writeShellApplication {
  name = "rax-create";
  runtimeInputs = [
    dotnet-sdk
    pkgs.nodejs_24
    pkgs.pnpm
    pkgs.bun
  ];
  runtimeEnv = {
    DOTNET_ROOT = "${dotnet-sdk}/share/dotnet";
    DOTNET_CLI_TELEMETRY_OPTOUT = "1";
    DOTNET_NOLOGO = "1";
  };
  # The creator's arguments follow --, as with dnx RunicArtifex.Create@<version> -- <arguments>.
  text = ''
    exec dotnet dnx --yes "RunicArtifex.Create@${version}" -- "$@"
  '';
  meta = {
    description = "Create a Runic Artifex application with RunicArtifex.Create ${version}";
    mainProgram = "rax-create";
    platforms = lib.platforms.linux;
  };
}
