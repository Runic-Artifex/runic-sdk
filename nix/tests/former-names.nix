# D079.32: the flake's 0.24 names, which 0.25 keeps for one minor with a warning, still evaluate to the new ones: the
# NixOS and Home Manager modules and their option path, the builder in lib and the overlay, the builder's native-server
# argument and the native server package. Evaluating them prints their warnings (lib.warn), and the option path adds one
# to the configuration's `warnings`. The modules run against stand-ins for the options they set. Nothing is built.
{ pkgs, self }:
let
  inherit (pkgs) lib;
  package = pkgs.writeShellScriptBin "my-app" "" // {
    meta.mainProgram = "my-app";
  };
  # The former module name beside the new one (one configuration may import both), and the former option path.
  home = lib.evalModules {
    modules = [
      self.homeManagerModules."runic-applications" # rax-rename: keep
      self.homeManagerModules.runic-artifex-applications
      {
        options.home.packages = lib.mkOption { type = lib.types.listOf lib.types.package; };
        options.systemd.user.services = lib.mkOption { type = lib.types.attrsOf lib.types.attrs; };
        options.warnings = lib.mkOption {
          type = lib.types.listOf lib.types.str;
          default = [ ];
        };
        config.programs."runic".applications.my-app = { # rax-rename: keep
          inherit package;
          userService.enable = true;
        };
      }
    ];
  };
  # The same for the NixOS module.
  system = lib.evalModules {
    modules = [
      self.nixosModules."runic-applications" # rax-rename: keep
      self.nixosModules.runic-artifex-applications
      {
        options.environment.systemPackages = lib.mkOption { type = lib.types.listOf lib.types.package; };
        options.security.polkit.enable = lib.mkOption { type = lib.types.bool; };
        options.security.polkit.enablePkexecWrapper = lib.mkOption { type = lib.types.bool; };
        options.systemd.user.services = lib.mkOption { type = lib.types.attrsOf lib.types.attrs; };
        options.warnings = lib.mkOption {
          type = lib.types.listOf lib.types.str;
          default = [ ];
        };
        config.programs."runic".applications.my-app.package = package; # rax-rename: keep
      }
    ];
  };
  fixture = ../../tests/fixtures/nix/test-runner;
  server = pkgs.emptyDirectory;
  # The former builder name with the former native-server argument; only evaluated.
  application = self.lib."buildRunicApplication" pkgs { # rax-rename: keep
    pname = "runic-artifex-former-names-fixture";
    version = "0.0.0";
    src = fixture;
    projectFile = "Fixture/Fixture.csproj";
    nugetLockFiles = [ (fixture + "/Fixture/packages.lock.json") ];
    host = null;
    nativeServer = true;
    "runicServer" = server; # rax-rename: keep
  };
  overlaid = self.overlays.default pkgs pkgs;
  renamed = configuration: lib.filter (lib.hasInfix "programs.runic-artifex.applications") configuration.config.warnings;
in
assert lib.assertMsg (home.config.home.packages == [ package ]) "the former option path installs the application";
assert lib.assertMsg (lib.attrNames home.config.systemd.user.services == [ "my-app" ]) "one user service";
assert lib.assertMsg (lib.length (renamed home) == 1) "the former option path warns once: ${toString home.config.warnings}";
assert lib.assertMsg (system.config.environment.systemPackages == [ package ]) "the former NixOS names install the application";
assert lib.assertMsg (lib.length (renamed system) == 1) "the former NixOS option path warns once: ${toString system.config.warnings}";
assert lib.assertMsg (lib.elem "-p:RaxDesktopNativeServerLibraryDirectory=${server}/lib" application.dotnetFlags) "the former runicServer argument is the native server"; # rax-rename: keep
assert lib.assertMsg (!(application.drvAttrs ? "runicServer")) "the former argument does not reach buildDotnetModule"; # rax-rename: keep
assert lib.assertMsg (lib.isFunction overlaid."buildRunicApplication") "the overlay keeps the former builder name"; # rax-rename: keep
assert lib.assertMsg (lib.isDerivation self.packages.x86_64-linux."runic-server") "the former package name is the native server"; # rax-rename: keep
pkgs.writeText "runic-artifex-former-names" (builtins.toJSON { home = home.config.warnings; system = system.config.warnings; })
